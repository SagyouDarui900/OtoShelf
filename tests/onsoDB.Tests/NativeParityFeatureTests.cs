using System.Buffers.Binary;
using System.Text;
using OnsoDb.Audio;
using OnsoDb.Models;

namespace onsoDB.Tests;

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
    public void ExportsNativeProjectJsonWithoutOverwritingImportSource()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"otoshelf-native-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var importPath = Path.Combine(directory, "source_native.json");
        var exportPath = Path.Combine(directory, "exported_native.json");
        var wavPath = Path.Combine(directory, "vocal.wav");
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
                using var dialog = new OnsoDb.SettingsDialog(new AppSettings());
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
        thread.Join();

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
