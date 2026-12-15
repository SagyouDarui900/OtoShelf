using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

public sealed class WorkflowTests
{
    [Fact]
    public void SearchesAudioSourcesAcrossNameMetadataLyricsAndBookmarkState()
    {
        var source = new AudioSourceInfo
        {
            OriginalPath = @"C:\voice-library\lead.wav",
            ResolvedPath = @"C:\voice-library\lead.wav",
            FileName = "Lead Vocal",
            Lyrics = "きゃりー",
            DurationSeconds = 12.5,
            SampleRate = 48000,
            BitsPerSample = 16,
            Channels = 1,
            IsBookmarked = true,
            StatusMessage = "利用可能"
        };

        Assert.True(AudioSourceSearch.Matches(source, "lead vocal"));
        Assert.True(AudioSourceSearch.Matches(source, "48000 きゃりー"));
        Assert.True(AudioSourceSearch.Matches(source, "favorite"));
        Assert.False(AudioSourceSearch.Matches(source, "lead 44100"));
        Assert.True(AudioSourceSearch.Matches(source, "  "));
    }

    [Fact]
    public void SearchesPhonemeFieldsTogetherWithAudioSourceMetadata()
    {
        var source = new AudioSourceInfo
        {
            FileName = "voice-main",
            ResolvedPath = @"C:\voice-library\voice-main.wav"
        };
        var phoneme = new PhonemeEntry
        {
            SourceAudioPath = source.ResolvedPath,
            Pronunciation = "きゃ",
            Kind = VoiceUnitKind.VCV,
            PreviousVowel = "あ",
            NextConsonant = "k",
            Memo = "clear onset"
        };

        Assert.True(AudioSourceSearch.Matches(source, phoneme, "voice VCV きゃ"));
        Assert.True(AudioSourceSearch.Matches(source, phoneme, "あ k clear"));
        Assert.False(AudioSourceSearch.Matches(source, "voice きゃ"));
        Assert.False(AudioSourceSearch.ContainsPhonemeSearchTerm(phoneme, "voice-main"));
        Assert.True(AudioSourceSearch.ContainsPhonemeSearchTerm(phoneme, "きゃ"));
    }

    [Fact]
    public void UndoRedoHistoryRestoresStatesAndDropsRedoAfterNewEdit()
    {
        var history = new UndoRedoHistory<int>();
        history.Push(1);
        history.Push(2);

        Assert.True(history.TryUndo(3, out var undone));
        Assert.Equal(2, undone);
        Assert.True(history.TryRedo(undone, out var redone));
        Assert.Equal(3, redone);
        Assert.True(history.TryUndo(redone, out undone));
        Assert.Equal(2, undone);

        history.Push(undone);

        Assert.False(history.TryRedo(4, out _));
    }

    [Fact]
    public void UndoRedoHistoryRetainsOnlyTheNewestStatesWithinCapacity()
    {
        var history = new UndoRedoHistory<int>(2);
        history.Push(1);
        history.Push(2);
        history.Push(3);

        Assert.True(history.TryUndo(4, out var first));
        Assert.Equal(3, first);
        Assert.True(history.TryUndo(first, out var second));
        Assert.Equal(2, second);
        Assert.False(history.TryUndo(second, out _));
    }

    [Fact]
    public void ClonesWaveformThumbnailCellsWithTheirWaveProvider()
    {
        Func<PhonemeEntry, WaveFile?> provider = _ => null;
        var cell = new WaveformThumbnailCell(provider);

        var clonedCell = Assert.IsType<WaveformThumbnailCell>(cell.Clone());
        var column = new WaveformThumbnailColumn(provider);
        var clonedColumn = Assert.IsType<WaveformThumbnailColumn>(column.Clone());
        var clonedTemplate = Assert.IsType<WaveformThumbnailCell>(clonedColumn.CellTemplate);

        Assert.Same(provider, clonedCell.WaveProvider);
        Assert.Same(provider, clonedTemplate.WaveProvider);
    }

    [Fact]
    public void DataGridViewCanCreateRowsWithWaveformThumbnailColumn()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var grid = new DataGridView();
                grid.Columns.Add(new WaveformThumbnailColumn(_ => null));
                grid.Size = new Size(400, 200);
                grid.Rows.Add();
                if (grid.Columns[0].CellTemplate.FormattedValueType != typeof(string))
                    throw new InvalidOperationException("The waveform cell must expose a formatted value type.");
                grid.CreateControl();
                using var bitmap = new Bitmap(grid.Size.Width, grid.Size.Height);
                grid.DrawToBitmap(bitmap, new Rectangle(Point.Empty, grid.Size));
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "The STA test thread did not finish within 30 seconds.");

        Assert.Null(failure);
    }

    [Fact]
    public void PersistsAudioSourceTagsAndNotesAndLoadsOlderProjects()
    {
        var source = new AudioSourceInfo
        {
            Tags = ["bright", "chorus"],
            Memo = "Use for high notes"
        };
        var serialized = JsonSerializer.Serialize(source);
        var loaded = JsonSerializer.Deserialize<AudioSourceInfo>(serialized);
        var legacy = JsonSerializer.Deserialize<AudioSourceInfo>("""{"FileName":"legacy"}""");

        Assert.NotNull(loaded);
        Assert.Equal(source.Tags, loaded.Tags);
        Assert.Equal(source.Memo, loaded.Memo);
        Assert.NotNull(legacy);
        Assert.Empty(legacy.Tags);
        Assert.Equal(string.Empty, legacy.Memo);
    }

    [Fact]
    public void RelinksAudioWithoutLosingPhonemeOrLyricReferences()
    {
        var oldPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "old-voice.wav"));
        var originalPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "original-voice.wav"));
        var newPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "moved", "voice.wav"));
        var source = new AudioSourceInfo
        {
            OriginalPath = originalPath,
            ResolvedPath = oldPath,
            FileName = "old-voice",
            Lyrics = "あ",
            IsBookmarked = true,
            Tags = ["main"],
            Memo = "keep"
        };
        var phoneme = new PhonemeEntry { SourceAudioPath = originalPath, Pronunciation = "あ" };
        var assignment = new LyricAssignment { AudioSourcePath = oldPath, Position = 0 };
        var project = new OnsoProject
        {
            AudioFilePath = oldPath,
            AudioSources = [source],
            Phonemes = [phoneme],
            LyricAssignments = [assignment]
        };

        Assert.True(AudioSourceRelinker.Relink(project, source, newPath));

        Assert.Equal(newPath, source.ResolvedPath);
        Assert.Equal("voice", source.FileName);
        Assert.True(source.IsBookmarked);
        Assert.Equal(["main"], source.Tags);
        Assert.Equal("keep", source.Memo);
        Assert.Equal(newPath, project.AudioFilePath);
        Assert.Equal(newPath, phoneme.SourceAudioPath);
        Assert.Equal(newPath, assignment.AudioSourcePath);
        Assert.True(AudioSourceRelinker.Relink(project, source, originalPath));
        Assert.Equal(originalPath, source.ResolvedPath);
        Assert.Equal(originalPath, project.AudioFilePath);
        Assert.Equal(originalPath, phoneme.SourceAudioPath);
        Assert.Equal(originalPath, assignment.AudioSourcePath);
        Assert.False(AudioSourceRelinker.Relink(project, source, originalPath));
    }

    [Fact]
    public void PreventsRelinkingOntoAnotherRegisteredAudioSource()
    {
        var targetPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "target.wav"));
        var first = new AudioSourceInfo { ResolvedPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "missing.wav")) };
        var second = new AudioSourceInfo { ResolvedPath = targetPath };
        var project = new OnsoProject { AudioSources = [first, second] };

        Assert.Throws<InvalidOperationException>(() => AudioSourceRelinker.Relink(project, first, targetPath));
    }

    [Fact]
    public void RelinkCandidatesRequireCompatibleMetadataAndDoNotChangeProjectReferences()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"onsoDB-relink-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var originalPath = Path.Combine(directory, "voice.wav");
        var rejectedPath = Path.Combine(directory, "other", "voice.wav");
        Directory.CreateDirectory(Path.GetDirectoryName(rejectedPath)!);
        File.WriteAllBytes(originalPath, []);
        File.WriteAllBytes(rejectedPath, []);
        var missing = new AudioSourceInfo
        {
            OriginalPath = Path.Combine(directory, "old", "voice.wav"),
            ResolvedPath = Path.Combine(directory, "old", "voice.wav"),
            FileName = "voice",
            DurationSeconds = 2,
            SampleRate = 48000,
            Channels = 1,
            IsSupported = false
        };
        var project = new OnsoProject { AudioSources = [missing] };
        var candidates = new[]
        {
            new AudioSourceInfo
            {
                ResolvedPath = originalPath,
                FileName = "VOICE",
                DurationSeconds = 2.001,
                SampleRate = 48000,
                Channels = 1,
                IsSupported = true
            },
            new AudioSourceInfo
            {
                ResolvedPath = rejectedPath,
                FileName = "voice",
                DurationSeconds = 2.5,
                SampleRate = 48000,
                Channels = 1,
                IsSupported = true
            }
        };

        try
        {
            var matches = AudioSourceRelinker.FindCandidates(project, missing, candidates);

            var candidate = Assert.Single(matches);
            Assert.Equal(originalPath, candidate.ResolvedPath);
            Assert.Equal(Path.Combine(directory, "old", "voice.wav"), missing.ResolvedPath);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ProjectFileStoreKeepsThePreviousProjectAsABackup()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"onsoDB-project-save-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "character.json");
        try
        {
            ProjectFileStore.Save(path, """{"Version":1}""");
            ProjectFileStore.Save(path, """{"Version":2}""");

            Assert.Equal("""{"Version":2}""", File.ReadAllText(path));
            Assert.Equal("""{"Version":1}""", File.ReadAllText(path + ".bak"));
            Assert.Equal(2, Directory.GetFiles(directory).Length);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ParsesMoraeAndBreathsIncludingSmallKanaAndLongVowels()
    {
        var units = JapaneseMoraParser.Parse("キャっンコー、ブレス");

        Assert.Equal(["きゃ", "っ", "ん", "こ", "ー", "息"], units.Select(unit => unit.Text));
        Assert.Equal("a", units[0].Vowel);
        Assert.Equal("o", units[4].Vowel);
        Assert.True(units[^1].IsBreath);
    }

    [Fact]
    public void CandidateFinderPrefersMatchingContinuousVowelContext()
    {
        var units = JapaneseMoraParser.Parse("あきゃん");
        var context = JapaneseMoraParser.CreateContexts(units)[1];
        var entries = new[]
        {
            new PhonemeEntry
            {
                Pronunciation = "あきゃ",
                Kind = VoiceUnitKind.VCV,
                PreviousVowel = "あ",
                NextConsonant = "ん"
            },
            new PhonemeEntry
            {
                Pronunciation = "きゃ",
                Kind = VoiceUnitKind.CV,
                PreviousVowel = "あ",
                NextConsonant = "ん"
            }
        };

        var candidates = PhonemeCandidateFinder.Find(entries, context);

        Assert.Same(entries[0], candidates[0].Entry);
        Assert.Contains("前母音一致", candidates[0].Reason);
        Assert.Contains("次子音一致", candidates[0].Reason);
    }

    [Fact]
    public void ImportsNativeJsonWithoutChangingItAndMapsMetadata()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"onsoDB-import-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var jsonPath = Path.Combine(directory, "native.json");
        const string json = """
            {
              "Version": "1.3.1",
              "Name": "fixture",
              "SongData": [
                {
                  "Path": "voice.wav",
                  "PlayTime": 2000,
                  "SamplingRate": 48000,
                  "Lyric": "きゃ",
                  "Children": [
                    {
                      "Name": "きゃ",
                      "Pitch": "A4",
                      "Midicent": 6900,
                      "PrevWord": "a",
                      "NextWord": "k",
                      "Favorite": true,
                      "UseCount": 4,
                      "Memo": "keep",
                      "StartTime": 125,
                      "EndTime": 250,
                      "Path": "cuts\\kya.wav"
                    }
                  ]
                },
                {
                  "Path": "other.wav",
                  "PlayTime": 1000,
                  "SamplingRate": 44100,
                  "Lyric": "あ",
                  "Children": [
                    {
                      "Name": "あ",
                      "StartTime": 0,
                      "EndTime": 250
                    }
                  ]
                }
              ]
            }
            """;

        try
        {
            File.WriteAllText(jsonPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            var originalBytes = File.ReadAllBytes(jsonPath);

            var project = NativeProjectImporter.Import(jsonPath);
            Assert.Equal(2, project.Phonemes.Count);
            var entry = project.Phonemes[0];

            Assert.Equal("1.3.1", project.NativeFormatVersion);
            Assert.Equal(Path.GetFullPath(jsonPath), project.NativeSourceJsonPath);
            Assert.Equal("fixture", project.Name);
            Assert.Equal(Path.Combine(directory, "voice.wav"), project.AudioFilePath);
            Assert.Equal("きゃ", project.Lyrics);
            Assert.Equal(Path.Combine(directory, "voice.wav"), entry.SourceAudioPath);
            Assert.Equal(Path.GetFullPath(Path.Combine(directory, "cuts\\kya.wav")), entry.ExportedAudioPath);
            Assert.Equal(0.125, entry.StartSeconds, 10);
            Assert.Equal(0.25, entry.EndSeconds, 10);
            Assert.Equal(69d, entry.PitchMidi!.Value, 8);
            Assert.Equal(440d, entry.PitchHz!.Value, 8);
            Assert.True(entry.IsFavorite);
            Assert.Equal(4, entry.UseCount);
            Assert.Equal("keep", entry.Memo);
            Assert.Equal(0, entry.LyricPosition!.Value);
            Assert.Equal(originalBytes, File.ReadAllBytes(jsonPath));
            Assert.Equal(2, project.AudioSources.Count);
            Assert.Equal("あ", project.AudioSources[1].Lyrics);
            Assert.Equal(
                new[] { Path.Combine(directory, "voice.wav"), Path.Combine(directory, "other.wav") },
                project.LyricAssignments.Select(assignment => assignment.AudioSourcePath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void RejectsMalformedNativeJsonWithoutProducingAProject()
    {
        var path = Path.Combine(Path.GetTempPath(), $"onsoDB-invalid-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{"Version":"1.3.1","Name":"missing songs"}""");

            Assert.Throws<InvalidDataException>(() => NativeProjectImporter.Import(path));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void ExportsOnlySelectedPcmFramesAndKeepsSourceUntouched()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"onsoDB-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "source.wav");
        var exportPath = Path.Combine(directory, "range.wav");
        var samples = Enumerable.Range(0, 8000)
            .Select(index => (short)(Math.Sin(2 * Math.PI * 220 * index / 8000) * 20000))
            .ToArray();
        File.WriteAllBytes(sourcePath, CreateWave(samples, 8000));
        var originalBytes = File.ReadAllBytes(sourcePath);

        try
        {
            AudioRangeExporter.ExportPcm16(sourcePath, exportPath, 0.25, 0.75);
            var exported = WaveFile.Load(exportPath);

            Assert.Equal(4000, exported.Samples.Length);
            Assert.Equal(0.5, exported.DurationSeconds, 8);
            Assert.Equal((short)16, exported.BitsPerSample);
            Assert.Equal(originalBytes, File.ReadAllBytes(sourcePath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ExportPcm16ToleratesEndSlightlyBeyondActualDuration()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"onsoDB-export-end-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "source.wav");
        const int sampleRate = 48000;
        const int totalFrames = sampleRate;
        const int firstFrame = 43200;
        var samples = Enumerable.Range(0, totalFrames)
            .Select(index => (short)(Math.Sin(2 * Math.PI * 220 * index / sampleRate) * 20000))
            .ToArray();
        File.WriteAllBytes(sourcePath, CreateWave(samples, sampleRate));

        try
        {
            var startSeconds = firstFrame / (double)sampleRate;

            var fewFramesPath = Path.Combine(directory, "few-frames.wav");
            AudioRangeExporter.ExportPcm16(sourcePath, fewFramesPath, startSeconds, (totalFrames + 3) / (double)sampleRate);
            Assert.Equal(totalFrames - firstFrame, WaveFile.Load(fewFramesPath).Samples.Length);

            // EndToleranceFrames (8192) ちょうどの超過も切り詰めて成功する。
            var boundaryPath = Path.Combine(directory, "boundary.wav");
            AudioRangeExporter.ExportPcm16(sourcePath, boundaryPath, startSeconds, (totalFrames + 8192) / (double)sampleRate);
            var boundaryExported = WaveFile.Load(boundaryPath);
            Assert.Equal(totalFrames - firstFrame, boundaryExported.Samples.Length);
            Assert.Equal((totalFrames - firstFrame) / (double)sampleRate, boundaryExported.DurationSeconds, 8);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ExportPcm16RejectsEndBeyondToleranceAndRangeStartingAtEnd()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"onsoDB-export-end-reject-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourcePath = Path.Combine(directory, "source.wav");
        var exportPath = Path.Combine(directory, "range.wav");
        const int sampleRate = 48000;
        const int totalFrames = sampleRate;
        File.WriteAllBytes(sourcePath, CreateWave(new short[totalFrames], sampleRate));

        try
        {
            // EndToleranceFrames (8192) を1フレーム超える終了時刻は従来どおり例外になる。
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                AudioRangeExporter.ExportPcm16(sourcePath, exportPath, 0.9, (totalFrames + 8193) / (double)sampleRate));
            Assert.False(File.Exists(exportPath));

            // 切り詰め後に開始フレーム以降が残らない範囲も例外になる。
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                AudioRangeExporter.ExportPcm16(sourcePath, exportPath, 1.0, (totalFrames + 100) / (double)sampleRate));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                AudioRangeExporter.ExportPcm16(
                    sourcePath,
                    exportPath,
                    (totalFrames + 10) / (double)sampleRate,
                    (totalFrames + 100) / (double)sampleRate));
            Assert.False(File.Exists(exportPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ExportPcm16ToleratesShortReadAtEndWithinTolerance()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"onsoDB-export-shortread-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        const int sampleRate = 48000;
        const int totalFrames = sampleRate;
        var samples = Enumerable.Range(0, totalFrames)
            .Select(index => (short)(Math.Sin(2 * Math.PI * 220 * index / sampleRate) * 20000))
            .ToArray();

        try
        {
            // ヘッダーが実データより100フレーム長く申告するWAVでは、終端で残り100フレームを
            // 読めなくても許容範囲内（8192フレーム）として書き出しが完了する。
            var withinPath = Path.Combine(directory, "truncated-within.wav");
            var withinExportPath = Path.Combine(directory, "within.wav");
            File.WriteAllBytes(withinPath, CreateTruncatedWave(samples, sampleRate, extraFrames: 100));
            AudioRangeExporter.ExportPcm16(withinPath, withinExportPath, 43200 / (double)sampleRate, (totalFrames + 100) / (double)sampleRate);
            Assert.Equal(totalFrames - 43200, WaveFile.Load(withinExportPath).Samples.Length);

            var beyondPath = Path.Combine(directory, "truncated-beyond.wav");
            var beyondExportPath = Path.Combine(directory, "beyond.wav");
            File.WriteAllBytes(beyondPath, CreateTruncatedWave(samples, sampleRate, extraFrames: 9000));
            Assert.Throws<EndOfStreamException>(() =>
                AudioRangeExporter.ExportPcm16(beyondPath, beyondExportPath, 43200 / (double)sampleRate, (totalFrames + 9000) / (double)sampleRate));
            Assert.False(File.Exists(beyondExportPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void EstimatesFundamentalInHarmonicAndNoisyAudio()
    {
        const int sampleRate = 48000;
        const double expectedHz = 180;
        var samples = Enumerable.Range(0, sampleRate / 5)
            .Select(index =>
            {
                var time = index / (double)sampleRate;
                var fundamental = Math.Sin(2 * Math.PI * expectedHz * time);
                var secondHarmonic = 0.65 * Math.Sin(2 * Math.PI * expectedHz * 2 * time);
                var thirdHarmonic = 0.3 * Math.Sin(2 * Math.PI * expectedHz * 3 * time);
                var deterministicNoise = 0.025 * Math.Sin(2 * Math.PI * 1171 * time);
                var envelope = 0.65 + 0.3 * Math.Sin(2 * Math.PI * 3 * time);
                return (short)((fundamental + secondHarmonic + thirdHarmonic + deterministicNoise) * envelope * 15000);
            })
            .ToArray();
        var wave = LoadTemporaryWave(CreateWave(samples, sampleRate));

        var pitch = PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds);

        Assert.NotNull(pitch);
        Assert.InRange(pitch.Value, expectedHz - 3, expectedHz + 3);
    }

    [Fact]
    public void EstimatesFundamentalWhenSecondHarmonicIsStronger()
    {
        const int sampleRate = 48000;
        const double expectedHz = 180;
        var samples = Enumerable.Range(0, sampleRate / 5)
            .Select(index =>
            {
                var time = index / (double)sampleRate;
                var fundamental = 0.18 * Math.Sin(2 * Math.PI * expectedHz * time);
                var secondHarmonic = 0.9 * Math.Sin(2 * Math.PI * expectedHz * 2 * time);
                var thirdHarmonic = 0.45 * Math.Sin(2 * Math.PI * expectedHz * 3 * time);
                return (short)((fundamental + secondHarmonic + thirdHarmonic) * 12000);
            })
            .ToArray();
        var wave = LoadTemporaryWave(CreateWave(samples, sampleRate));

        var pitch = PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds);

        Assert.NotNull(pitch);
        Assert.InRange(pitch.Value, expectedHz - 3, expectedHz + 3);
    }

    [Theory]
    [InlineData(82.41)]
    [InlineData(110)]
    [InlineData(440)]
    [InlineData(880)]
    public void EstimatesFundamentalAcrossVocalFrequencyRange(double expectedHz)
    {
        const int sampleRate = 48000;
        var samples = Enumerable.Range(0, sampleRate / 5)
            .Select(index => (short)(Math.Sin(2 * Math.PI * expectedHz * index / sampleRate) * 24000))
            .ToArray();
        var wave = LoadTemporaryWave(CreateWave(samples, sampleRate));

        var pitch = PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds);

        Assert.NotNull(pitch);
        Assert.InRange(Math.Abs(pitch.Value - expectedHz) / expectedHz, 0, 0.01);
    }

    [Fact]
    public void EstimatesTimeAlignedPitchContourForVocalAudio()
    {
        const int sampleRate = 48000;
        const double expectedHz = 220;
        var samples = Enumerable.Range(0, sampleRate / 2)
            .Select(index => (short)(Math.Sin(2 * Math.PI * expectedHz * index / sampleRate) * 22000))
            .ToArray();
        var wave = LoadTemporaryWave(CreateWave(samples, sampleRate));

        var contour = PitchEstimator.EstimatePitchContour(wave);

        Assert.NotEmpty(contour);
        Assert.All(contour, point =>
        {
            Assert.InRange(point.TimeSeconds, 0, wave.DurationSeconds);
            Assert.InRange(point.FrequencyHz, expectedHz - 3, expectedHz + 3);
        });
    }

    [Fact]
    public void ProjectFileStoreLoadsBothNativeAndOtoShelfProjectJson()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"onsoDB-load-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var nativePath = Path.Combine(directory, "native.json");
        var projectPath = Path.Combine(directory, "otoshelf.json");
        try
        {
            File.WriteAllText(
                nativePath,
                """
                {
                  "Version": "1.3.1",
                  "Name": "chiyoko-test",
                  "SongData": [
                    {
                      "Path": "voice.wav",
                      "PlayTime": 1500,
                      "SamplingRate": 48000,
                      "Lyric": "あ",
                      "Children": [
                        {
                          "Name": "あ",
                          "StartTime": 100,
                          "EndTime": 400
                        }
                      ]
                    }
                  ]
                }
                """);

            var nativeLoaded = ProjectFileStore.Load(nativePath);
            Assert.True(nativeLoaded.ImportedFromNativeJson);
            Assert.Equal("chiyoko-test", nativeLoaded.Project.Name);
            Assert.Equal(Path.GetFullPath(nativePath), nativeLoaded.Project.NativeSourceJsonPath);
            Assert.Single(nativeLoaded.Project.Phonemes);

            File.WriteAllText(
                projectPath,
                """
                {
                  "Version": 2,
                  "Name": "otoshelf-test",
                  "AudioFilePath": "voice.wav",
                  "Lyrics": "あ",
                  "Phonemes": [
                    {
                      "Pronunciation": "あ",
                      "StartSeconds": 0.1,
                      "EndSeconds": 0.4
                    }
                  ]
                }
                """);

            var otoshelfLoaded = ProjectFileStore.Load(projectPath);
            Assert.False(otoshelfLoaded.ImportedFromNativeJson);
            Assert.Equal("otoshelf-test", otoshelfLoaded.Project.Name);
            Assert.Single(otoshelfLoaded.Project.Phonemes);
            Assert.Equal(Path.Combine(directory, "voice.wav"), otoshelfLoaded.Project.Phonemes[0].SourceAudioPath);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static WaveFile LoadTemporaryWave(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), $"onsoDB-pitch-{Guid.NewGuid():N}.wav");
        try
        {
            File.WriteAllBytes(path, bytes);
            return WaveFile.Load(path);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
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

    private static byte[] CreateTruncatedWave(short[] samples, int sampleRate, int extraFrames)
    {
        var bytes = CreateWave(samples, sampleRate);
        var extraBytes = (uint)(extraFrames * sizeof(short));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, sizeof(uint)), (uint)(bytes.Length - 8) + extraBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40, sizeof(uint)), (uint)(samples.Length * sizeof(short)) + extraBytes);
        return bytes;
    }
}
