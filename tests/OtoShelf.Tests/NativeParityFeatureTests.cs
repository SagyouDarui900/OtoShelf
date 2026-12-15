using System.Buffers.Binary;
using System.Text;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

public sealed class NativeParityFeatureTests
{
    [Fact]
    public void SavesAndLoadsAppSettingsRoundTrip()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"otoshelf-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "settings.json");
        try
        {
            var settings = new AppSettings
            {
                AutoSaveProject = true,
                RegisterAllCharacters = true,
                GenerateTableOnTabSwitch = false,
                ShowSingleConsonant = false,
                ShowAllRowsWhenSearchEmpty = false,
                WaveOutputPath = Path.Combine(directory, "custom-waves"),
                OrganizeClipsByProject = false,
                ClipMarginMilliseconds = 150,
                AutoGeneratePhonemeWav = false,
                AutoPlayOnTableSelect = true,
                CollapseAudioPitchGraph = true,
                CollapseAudioPreviewPane = true
            };
            AppSettingsStore.Save(settings, path);

            var loaded = AppSettingsStore.Load(path);
            Assert.True(loaded.AutoSaveProject);
            Assert.True(loaded.RegisterAllCharacters);
            Assert.False(loaded.GenerateTableOnTabSwitch);
            Assert.False(loaded.ShowSingleConsonant);
            Assert.False(loaded.ShowAllRowsWhenSearchEmpty);
            Assert.Equal(Path.Combine(directory, "custom-waves"), loaded.WaveOutputPath);
            Assert.False(loaded.OrganizeClipsByProject);
            Assert.Equal(150, loaded.ClipMarginMilliseconds);
            Assert.False(loaded.AutoGeneratePhonemeWav);
            Assert.True(loaded.AutoPlayOnTableSelect);
            Assert.True(loaded.CollapseAudioPitchGraph);
            Assert.True(loaded.CollapseAudioPreviewPane);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ParsesAllCharactersWhenEnabledAndFindsExactMoraSpans()
    {
        var standard = JapaneseMoraParser.Parse("歌！は", includeAllCharacters: false);
        Assert.Equal(["歌", "は"], standard.Select(unit => unit.Text));

        var allChars = JapaneseMoraParser.Parse("歌！きゃは", includeAllCharacters: true);
        Assert.Equal(["歌", "！", "きゃ", "は"], allChars.Select(unit => unit.Text));

        var raw = "  きょはを ";
        var span = JapaneseMoraParser.FindMoraTextSpan(raw, moraIndex: 1, includeAllCharacters: false);
        Assert.NotNull(span);
        Assert.Equal("は", raw.Substring(span.Value.StartIndex, span.Value.Length));
    }

    [Fact]
    public void SearchesPhonemesWithOrSyntaxRomajiAndExactMatch()
    {
        var phonemes = new[]
        {
            new PhonemeEntry { FileName = "song1", Pronunciation = "さ", Consonant = "s", Vowel = "a", PreviousVowel = "a", NextConsonant = "t" },
            new PhonemeEntry { FileName = "song1", Pronunciation = "た", Consonant = "t", Vowel = "a", PreviousVowel = "a", NextConsonant = "d" },
            new PhonemeEntry { FileName = "song2", Pronunciation = "だ", Consonant = "d", Vowel = "a", PreviousVowel = "a", NextConsonant = "k" },
            new PhonemeEntry { FileName = "song2", Pronunciation = "つ", Consonant = "ts", Vowel = "u", PreviousVowel = "a", NextConsonant = "n" },
            new PhonemeEntry { FileName = "song2", Pronunciation = "きゃ", Consonant = "k", Vowel = "a", PreviousVowel = "i", NextConsonant = "n" }
        };

        var orResult = phonemes.Where(entry => PhonemeSearch.Matches(entry, new PhonemeFilterCriteria(FreeText: "sa || ta || da"))).ToList();
        Assert.Equal(["さ", "た", "だ"], orResult.Select(entry => entry.Pronunciation));

        var partialYa = phonemes.Where(entry => PhonemeSearch.Matches(entry, new PhonemeFilterCriteria(FreeText: "ya", ExactMatch: false))).ToList();
        Assert.Equal(["きゃ"], partialYa.Select(entry => entry.Pronunciation));

        var exactConsonantS = phonemes.Where(entry => PhonemeSearch.Matches(entry, new PhonemeFilterCriteria(Consonant: "s", ExactMatch: true))).ToList();
        Assert.Equal(["さ"], exactConsonantS.Select(entry => entry.Pronunciation));

        var twoTier = phonemes.Where(entry => PhonemeSearch.Matches(entry, new PhonemeFilterCriteria(
            FileName: "song1",
            PreviousVowel: "a",
            NextConsonant: "d"))).ToList();
        Assert.Equal(["た"], twoTier.Select(entry => entry.Pronunciation));
    }

    [Fact]
    public void GeneratesPhonemeClipWithClampedMarginAndExpectedNaming()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"otoshelf-clip-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "voice.wav");
        var outputRoot = Path.Combine(directory, "waves");
        const int sampleRate = 8000;
        var samples = Enumerable.Range(0, sampleRate) // 1.0s
            .Select(i => (short)(Math.Sin(2 * Math.PI * 220 * i / sampleRate) * 16000))
            .ToArray();
        File.WriteAllBytes(sourcePath, CreateWave(samples, sampleRate));

        try
        {
            var entry = new PhonemeEntry
            {
                FileName = "voice",
                SourceAudioPath = sourcePath,
                Pronunciation = "こ",
                PitchMidi = 74, // D5
                StartSeconds = 0.05,
                EndSeconds = 0.25
            };

            var clipPath = PhonemeClipGenerator.GenerateClip(entry, sequenceNumber: 0, sourceDurationSeconds: 1.0, outputRoot, marginMilliseconds: 100);

            Assert.NotNull(clipPath);
            Assert.Equal(Path.Combine(outputRoot, "voice", "こ_D5_0.wav"), clipPath);
            Assert.True(File.Exists(clipPath));

            var projectClipPath = PhonemeClipGenerator.GenerateClip(entry, sequenceNumber: 0, sourceDurationSeconds: 1.0, outputRoot, marginMilliseconds: 100, projectFolderName: "chiyoko");
            Assert.Equal(Path.Combine(outputRoot, "chiyoko", "voice", "こ_D5_0.wav"), projectClipPath);
            Assert.True(File.Exists(projectClipPath));

            var exported = WaveFile.Load(clipPath!);
            // Start clamped at 0.0 (0.05 - 0.1 -> 0.0), End at 0.35 (0.25 + 0.1) => 0.35s
            Assert.InRange(Math.Abs(exported.DurationSeconds - 0.35), 0, 1d / sampleRate);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ResolveExpectedClipPathKeepsDotDotProjectFolderInsideOutputRoot()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"otoshelf-clip-dotdot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var outputRoot = Path.Combine(directory, "waves");
        try
        {
            var entry = new PhonemeEntry
            {
                FileName = "voice",
                SourceAudioPath = Path.Combine(directory, "voice.wav"),
                Pronunciation = "こ",
                PitchMidi = 74
            };

            foreach (var projectFolderName in new[] { "..", ".", "...", "  ..  " })
            {
                var resolved = PhonemeClipGenerator.ResolveExpectedClipPath(entry, sequenceNumber: 0, outputRoot, projectFolderName);

                Assert.Equal(Path.Combine(outputRoot, "default", "voice", "こ_D5_0.wav"), resolved);
                Assert.StartsWith(Path.GetFullPath(outputRoot) + Path.DirectorySeparatorChar, resolved);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ResolveExpectedClipPathReplacesReservedAndDotOnlySegments()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"otoshelf-clip-sanitize-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var outputRoot = Path.Combine(directory, "waves");
        try
        {
            var entry = new PhonemeEntry
            {
                FileName = "voice",
                SourceAudioPath = Path.Combine(directory, "voice.wav"),
                Pronunciation = "こ",
                PitchMidi = 74
            };

            Assert.Equal(
                Path.Combine(outputRoot, "CON_", "voice", "こ_D5_0.wav"),
                PhonemeClipGenerator.ResolveExpectedClipPath(entry, sequenceNumber: 0, outputRoot, "CON"));
            Assert.Equal(
                Path.Combine(outputRoot, "con_.txt", "voice", "こ_D5_0.wav"),
                PhonemeClipGenerator.ResolveExpectedClipPath(entry, sequenceNumber: 0, outputRoot, "con.txt"));
            Assert.Equal(
                Path.Combine(outputRoot, "COM1_", "voice", "こ_D5_0.wav"),
                PhonemeClipGenerator.ResolveExpectedClipPath(entry, sequenceNumber: 0, outputRoot, "COM1"));
            Assert.Equal(
                Path.Combine(outputRoot, "myproj", "voice", "こ_D5_0.wav"),
                PhonemeClipGenerator.ResolveExpectedClipPath(entry, sequenceNumber: 0, outputRoot, "myproj... "));

            entry.FileName = "NUL";
            Assert.Equal(
                Path.Combine(outputRoot, "NUL_", "こ_D5_0.wav"),
                PhonemeClipGenerator.ResolveExpectedClipPath(entry, sequenceNumber: 0, outputRoot));

            entry.FileName = "...";
            Assert.Equal(
                Path.Combine(outputRoot, "audio", "こ_D5_0.wav"),
                PhonemeClipGenerator.ResolveExpectedClipPath(entry, sequenceNumber: 0, outputRoot));

            entry.FileName = "voice. ";
            Assert.Equal(
                Path.Combine(outputRoot, "voice", "こ_D5_0.wav"),
                PhonemeClipGenerator.ResolveExpectedClipPath(entry, sequenceNumber: 0, outputRoot));

            var dotPronunciation = new PhonemeEntry
            {
                FileName = "voice",
                SourceAudioPath = Path.Combine(directory, "voice.wav"),
                Pronunciation = "..",
                Label = "あ"
            };
            Assert.Equal("phoneme_0.wav", PhonemeClipGenerator.BuildClipFileName(dotPronunciation, sequenceNumber: 0));

            var request = new PhonemeClipRequest(
                Path.Combine(directory, "voice.wav"), 0.05, 0.25, "voice", "こ", "こ", "..");
            Assert.Equal("こ_0.wav", PhonemeClipGenerator.BuildClipFileName(request, sequenceNumber: 0));
            Assert.Equal(
                "こ_A4_0.wav",
                PhonemeClipGenerator.BuildClipFileName(request with { NoteName = "A4." }, sequenceNumber: 0));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void GenerateClipWithDotDotAndReservedProjectFoldersWritesInsideOutputRoot()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"otoshelf-clip-write-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "voice.wav");
        var outputRoot = Path.Combine(directory, "waves");
        const int sampleRate = 8000;
        var samples = Enumerable.Range(0, sampleRate)
            .Select(i => (short)(Math.Sin(2 * Math.PI * 220 * i / sampleRate) * 16000))
            .ToArray();
        File.WriteAllBytes(sourcePath, CreateWave(samples, sampleRate));

        try
        {
            var entry = new PhonemeEntry
            {
                FileName = "voice",
                SourceAudioPath = sourcePath,
                Pronunciation = "こ",
                PitchMidi = 74,
                StartSeconds = 0.05,
                EndSeconds = 0.25
            };

            var dotDotClipPath = PhonemeClipGenerator.GenerateClip(entry, sequenceNumber: 0, sourceDurationSeconds: 1.0, outputRoot, marginMilliseconds: 100, projectFolderName: "..");
            Assert.Equal(Path.Combine(outputRoot, "default", "voice", "こ_D5_0.wav"), dotDotClipPath);
            Assert.True(File.Exists(dotDotClipPath));
            Assert.False(Directory.Exists(Path.Combine(directory, "voice")));

            var reservedClipPath = PhonemeClipGenerator.GenerateClip(entry, sequenceNumber: 0, sourceDurationSeconds: 1.0, outputRoot, marginMilliseconds: 100, projectFolderName: "CON");
            Assert.Equal(Path.Combine(outputRoot, "CON_", "voice", "こ_D5_0.wav"), reservedClipPath);
            Assert.True(File.Exists(reservedClipPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void PhonemeClipRequestOverloadsMatchEntryOverloads()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"otoshelf-clip-request-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "voice.wav");
        var outputRoot = Path.Combine(directory, "waves");
        const int sampleRate = 8000;
        var samples = Enumerable.Range(0, sampleRate)
            .Select(i => (short)(Math.Sin(2 * Math.PI * 220 * i / sampleRate) * 16000))
            .ToArray();
        File.WriteAllBytes(sourcePath, CreateWave(samples, sampleRate));

        try
        {
            var entry = new PhonemeEntry
            {
                FileName = "voice",
                SourceAudioPath = sourcePath,
                Pronunciation = "こ",
                Label = "こ",
                PitchMidi = 74,
                StartSeconds = 0.05,
                EndSeconds = 0.25
            };
            var request = new PhonemeClipRequest(sourcePath, 0.05, 0.25, "voice", "こ", "こ", "D5");

            Assert.Equal(
                PhonemeClipGenerator.BuildClipFileName(entry, sequenceNumber: 3),
                PhonemeClipGenerator.BuildClipFileName(request, sequenceNumber: 3));
            Assert.Equal(
                PhonemeClipGenerator.ResolveExpectedClipPath(entry, sequenceNumber: 3, outputRoot, "chiyoko"),
                PhonemeClipGenerator.ResolveExpectedClipPath(request, sequenceNumber: 3, outputRoot, "chiyoko"));

            var clipPath = PhonemeClipGenerator.GenerateClip(request, sequenceNumber: 3, sourceDurationSeconds: 1.0, outputRoot, marginMilliseconds: 100, projectFolderName: "chiyoko");
            Assert.Equal(Path.Combine(outputRoot, "chiyoko", "voice", "こ_D5_3.wav"), clipPath);
            Assert.True(File.Exists(clipPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ExportsNativeProjectJsonWithoutOverwritingImportSource()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"otoshelf-native-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var importPath = Path.Combine(directory, "source_native.json");
        var exportPath = Path.Combine(directory, "exported_native.json");
        var wavPath = Path.Combine(directory, "vocal.wav");
        var clipPath = Path.Combine(directory, "cuts", "a.wav");
        File.WriteAllBytes(wavPath, CreateWave(new short[800], 8000));

        try
        {
            var project = new OnsoProject
            {
                Name = "chiyoko",
                NativeFormatVersion = "1.3.1",
                NativeSourceJsonPath = importPath,
                AudioFilePath = wavPath,
                Lyrics = "あか",
                AudioSources =
                [
                    new AudioSourceInfo
                    {
                        OriginalPath = wavPath,
                        ResolvedPath = wavPath,
                        FileName = "vocal",
                        DurationSeconds = 0.1,
                        SampleRate = 8000,
                        Lyrics = "あか"
                    }
                ],
                Phonemes =
                [
                    new PhonemeEntry
                    {
                        Pronunciation = "あ",
                        SourceAudioPath = wavPath,
                        ExportedAudioPath = clipPath,
                        StartSeconds = 0.01,
                        EndSeconds = 0.04,
                        PitchMidi = 69,
                        NativeMidicent = 6900,
                        IsFavorite = true,
                        UseCount = 3,
                        Memo = "memo1"
                    }
                ]
            };

            Assert.Throws<InvalidOperationException>(() => NativeProjectExporter.Export(project, importPath));

            NativeProjectExporter.Export(project, exportPath);
            var reimported = NativeProjectImporter.Import(exportPath);

            Assert.Equal("chiyoko", reimported.Name);
            var item = Assert.Single(reimported.Phonemes);
            Assert.Equal(clipPath, item.ExportedAudioPath);
            Assert.True(Path.IsPathRooted(item.ExportedAudioPath));
            Assert.Equal("あ", item.Pronunciation);
            Assert.Equal(0.01, item.StartSeconds, 6);
            Assert.Equal(0.04, item.EndSeconds, 6);
            Assert.Equal(6900, item.NativeMidicent);
            Assert.True(item.IsFavorite);
            Assert.Equal(3, item.UseCount);
            Assert.Equal("memo1", item.Memo);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void BuildsSettingsDialogWithoutErrors()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var dialog = new OtoShelf.SettingsDialog(new AppSettings());
                dialog.CreateControl();
                dialog.PerformLayout();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread did not finish within 30 seconds.");

        Assert.Null(failure);
    }

    private static byte[] CreateWave(short[] samples, int sampleRate)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(0u);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16u);
            writer.Write((ushort)1);
            writer.Write((ushort)1);
            writer.Write(sampleRate);
            writer.Write(sampleRate * sizeof(short));
            writer.Write((ushort)sizeof(short));
            writer.Write((ushort)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write((uint)(samples.Length * sizeof(short)));
            foreach (var sample in samples)
                writer.Write(sample);
        }

        var bytes = stream.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, sizeof(uint)), (uint)(bytes.Length - 8));
        return bytes;
    }
}
