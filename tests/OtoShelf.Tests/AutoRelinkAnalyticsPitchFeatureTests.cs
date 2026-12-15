using System.Buffers.Binary;
using System.Text;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// B範囲の機能追加テスト: 自動再リンク、他キャラクター比較（KDEキャッシュ含む）、
/// ピッチ推定のオクターブ誤り修正。
///
/// ピッチ推定の期待値の根拠: C#実装と同じ計算（窓付きフレームのCMND・自己相関、
/// ラグ選択、低域通過フレームの分数ラグ相関によるサブハーモニック確認）を
/// Pythonで再現し、純音・倍音構成の合成信号100〜1200Hz（20周波数×5構成、
/// 輪郭条件と単区間条件、16bit量子化とクリッピング込み）で
/// 新実装100/100件（許容誤差50セント）を確認した。旧実装は浮動小数点信号の
/// 同格子で64〜66/100件で、880Hz付近の輪郭と1000Hz付近の単区間推定で
/// オクターブ誤りがあった。ここではその代表ケースを固定する。
/// </summary>
public sealed class AutoRelinkAnalyticsPitchFeatureTests
{
    // ---------- 自動再リンク ----------

    [Fact]
    public void AutoRelinkRelinksWhenExactlyOneCandidateMatches()
    {
        var directory = CreateTempDirectory();
        try
        {
            var oldPath = Path.Combine(directory, "old", "voice.wav");
            var newPath = Path.Combine(directory, "new", "voice.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(newPath)!);
            File.WriteAllBytes(newPath, []);

            var source = new AudioSourceInfo
            {
                OriginalPath = oldPath,
                ResolvedPath = oldPath,
                FileName = "voice",
                DurationSeconds = 2.0,
                SampleRate = 48000,
                Channels = 1,
                IsBookmarked = true,
                Tags = ["main"]
            };
            var phoneme = new PhonemeEntry { SourceAudioPath = oldPath, Pronunciation = "あ" };
            var assignment = new LyricAssignment { AudioSourcePath = oldPath, Position = 0 };
            var project = new OnsoProject
            {
                AudioFilePath = oldPath,
                AudioSources = [source],
                Phonemes = [phoneme],
                LyricAssignments = [assignment]
            };
            var candidate = new AudioSourceInfo
            {
                ResolvedPath = newPath,
                FileName = "voice",
                DurationSeconds = 2.001,
                SampleRate = 48000,
                BitsPerSample = 16,
                Channels = 1,
                IsSupported = true,
                StatusMessage = "利用可能"
            };

            var result = AudioSourceAutoRelinker.TryAutoRelink(project, [candidate]);

            var entry = Assert.Single(result.Entries);
            Assert.Equal(AutoRelinkOutcome.Relinked, entry.Outcome);
            Assert.Equal(1, entry.CandidateCount);
            Assert.True(result.HasChanges);
            Assert.Equal(1, result.RelinkedCount);
            Assert.Equal(newPath, source.ResolvedPath);
            Assert.Equal(2.001, source.DurationSeconds);
            Assert.Equal(16, source.BitsPerSample);
            Assert.True(source.IsSupported);
            Assert.True(source.IsBookmarked);
            Assert.Equal(["main"], source.Tags);
            // 音素・歌詞との関連付けが維持されること
            Assert.Equal(newPath, phoneme.SourceAudioPath);
            Assert.Equal(newPath, assignment.AudioSourcePath);
            Assert.Equal(newPath, project.AudioFilePath);
            Assert.Equal(newPath, result.PathRemap[oldPath]);
            Assert.False(result.CandidateCounts.ContainsKey(oldPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void AutoRelinkKeepsMissingWhenNoCandidateMatches()
    {
        var directory = CreateTempDirectory();
        try
        {
            var oldPath = Path.Combine(directory, "old", "voice.wav");
            var otherNamePath = Path.Combine(directory, "new", "other.wav");
            var wrongDurationPath = Path.Combine(directory, "new2", "voice.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(otherNamePath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(wrongDurationPath)!);
            File.WriteAllBytes(otherNamePath, []);
            File.WriteAllBytes(wrongDurationPath, []);

            var source = CreateMissingSource(oldPath);
            var project = new OnsoProject { AudioSources = [source] };
            var candidates = new[]
            {
                new AudioSourceInfo
                {
                    ResolvedPath = otherNamePath,
                    FileName = "other",
                    DurationSeconds = 2.0,
                    SampleRate = 48000,
                    Channels = 1,
                    IsSupported = true
                },
                // 長さが許容差（max(0.05, 2.0*0.001)=0.05秒）を超えるため候補にならない
                new AudioSourceInfo
                {
                    ResolvedPath = wrongDurationPath,
                    FileName = "voice",
                    DurationSeconds = 2.5,
                    SampleRate = 48000,
                    Channels = 1,
                    IsSupported = true
                }
            };

            var result = AudioSourceAutoRelinker.TryAutoRelink(project, candidates);

            var entry = Assert.Single(result.Entries);
            Assert.Equal(AutoRelinkOutcome.NoCandidate, entry.Outcome);
            Assert.Equal(0, entry.CandidateCount);
            Assert.False(result.HasChanges);
            Assert.Equal(oldPath, source.ResolvedPath);
            Assert.Equal(0, result.CandidateCounts[oldPath]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void AutoRelinkKeepsMissingAndReportsCountWhenMultipleCandidatesMatch()
    {
        var directory = CreateTempDirectory();
        try
        {
            var oldPath = Path.Combine(directory, "old", "voice.wav");
            var firstPath = Path.Combine(directory, "a", "voice.wav");
            var secondPath = Path.Combine(directory, "b", "voice.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(firstPath)!);
            Directory.CreateDirectory(Path.GetDirectoryName(secondPath)!);
            File.WriteAllBytes(firstPath, []);
            File.WriteAllBytes(secondPath, []);

            var source = CreateMissingSource(oldPath);
            var phoneme = new PhonemeEntry { SourceAudioPath = oldPath };
            var project = new OnsoProject { AudioSources = [source], Phonemes = [phoneme] };
            var candidates = new[]
            {
                CreateCandidate(firstPath),
                CreateCandidate(secondPath)
            };

            var counts = AudioSourceAutoRelinker.CountCandidatesForMissing(project, candidates);
            Assert.Equal(2, counts[oldPath]);
            Assert.Equal(oldPath, source.ResolvedPath);

            var result = AudioSourceAutoRelinker.TryAutoRelink(project, candidates);

            var entry = Assert.Single(result.Entries);
            Assert.Equal(AutoRelinkOutcome.MultipleCandidates, entry.Outcome);
            Assert.Equal(2, entry.CandidateCount);
            Assert.False(result.HasChanges);
            Assert.Equal(oldPath, source.ResolvedPath);
            Assert.Equal(oldPath, phoneme.SourceAudioPath);
            Assert.Equal(2, result.CandidateCounts[oldPath]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void AutoRelinkDoesNotAssignOneCandidateToTwoMissingSources()
    {
        var directory = CreateTempDirectory();
        try
        {
            var firstOldPath = Path.Combine(directory, "old1", "voice.wav");
            var secondOldPath = Path.Combine(directory, "old2", "voice.wav");
            var candidatePath = Path.Combine(directory, "new", "voice.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(candidatePath)!);
            File.WriteAllBytes(candidatePath, []);

            var first = CreateMissingSource(firstOldPath);
            var second = CreateMissingSource(secondOldPath);
            var project = new OnsoProject { AudioSources = [first, second] };

            var result = AudioSourceAutoRelinker.TryAutoRelink(project, [CreateCandidate(candidatePath)]);

            Assert.Equal(2, result.Entries.Count);
            Assert.All(result.Entries, entry => Assert.Equal(AutoRelinkOutcome.AmbiguousCandidate, entry.Outcome));
            Assert.False(result.HasChanges);
            Assert.Equal(firstOldPath, first.ResolvedPath);
            Assert.Equal(secondOldPath, second.ResolvedPath);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void AutoRelinkExcludesCandidateAlreadyRegisteredAsAnotherSource()
    {
        var directory = CreateTempDirectory();
        try
        {
            var oldPath = Path.Combine(directory, "old", "voice.wav");
            var registeredPath = Path.Combine(directory, "new", "voice.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(registeredPath)!);
            File.WriteAllBytes(registeredPath, []);

            var missing = CreateMissingSource(oldPath);
            var registered = new AudioSourceInfo
            {
                ResolvedPath = registeredPath,
                FileName = "voice",
                DurationSeconds = 2.0,
                SampleRate = 48000,
                Channels = 1,
                IsSupported = true
            };
            var project = new OnsoProject { AudioSources = [missing, registered] };

            var result = AudioSourceAutoRelinker.TryAutoRelink(project, [CreateCandidate(registeredPath)]);

            var entry = Assert.Single(result.Entries);
            Assert.Equal(AutoRelinkOutcome.NoCandidate, entry.Outcome);
            Assert.Equal(oldPath, missing.ResolvedPath);
            Assert.Equal(registeredPath, registered.ResolvedPath);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ScanAndTryAutoRelinkFindsMovedFileInRegisteredFolder()
    {
        var directory = CreateTempDirectory();
        try
        {
            var libraryFolder = Path.Combine(directory, "library");
            Directory.CreateDirectory(libraryFolder);
            var movedPath = Path.Combine(libraryFolder, "voice.wav");
            // 0.5秒・48000Hz・モノラル・16bitの有効なWAV（スキャナーが対応形式と判定する）
            File.WriteAllBytes(movedPath, CreateToneWave(48000, 0.5, _ => 0));

            var oldPath = Path.Combine(directory, "old", "voice.wav");
            var source = new AudioSourceInfo
            {
                OriginalPath = oldPath,
                ResolvedPath = oldPath,
                FileName = "voice",
                DurationSeconds = 0.5,
                SampleRate = 48000,
                Channels = 1
            };
            var project = new OnsoProject
            {
                AudioSources = [source],
                AudioFolders = [libraryFolder, Path.Combine(directory, "missing-folder")]
            };

            var result = AudioSourceAutoRelinker.ScanAndTryAutoRelink(project);

            var entry = Assert.Single(result.Entries);
            Assert.Equal(AutoRelinkOutcome.Relinked, entry.Outcome);
            Assert.Equal(movedPath, source.ResolvedPath);
            Assert.Contains(result.Warnings, warning => warning.Contains("素材フォルダーが見つかりません"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // ---------- 他キャラクター比較 ----------

    [Fact]
    public void CompareComputesSharedRangeMediansAndBpmRows()
    {
        var primary = new[]
        {
            CreateEntry(midi: 60, durationMs: 100),
            CreateEntry(midi: 62, durationMs: 200),
            CreateEntry(midi: 64, durationMs: 300)
        };
        var comparison = new[]
        {
            CreateEntry(midi: 65, durationMs: 250),
            CreateEntry(midi: 67, durationMs: 500)
        };

        var result = CharacterAnalytics.Compare(primary, comparison);

        // 中央値: 本プロジェクト [6000,6200,6400] -> 6200、比較 [6500,6700] -> 6600、差は +400c
        Assert.Equal(6200, result.Primary.Pitch.MedianMidicent);
        Assert.Equal(6600, result.Comparison.Pitch.MedianMidicent);
        Assert.Equal(400, result.MedianDifferenceMidicent);
        // 共通範囲: floor(6000/100)*100-50=5950 から ceil(6700/100)*100+50=6750
        Assert.Equal(5950, result.SharedRangeMinMidicent);
        Assert.Equal(6750, result.SharedRangeMaxMidicent);
        Assert.Equal(120, result.PrimaryKdeOnSharedRange.Count);
        Assert.Equal(5950, result.PrimaryKdeOnSharedRange[0].Midicent);
        Assert.Equal(6750, result.PrimaryKdeOnSharedRange[^1].Midicent);
        Assert.Equal(120, result.ComparisonKdeOnSharedRange.Count);
        Assert.Equal(5950, result.ComparisonKdeOnSharedRange[0].Midicent);
        Assert.Equal(6750, result.ComparisonKdeOnSharedRange[^1].Midicent);
        // 実用音域: 本 [6020,6380]、比較 [6510,6690] で重なりなし
        Assert.Equal(0.0, result.PracticalRangeOverlapPercent);

        // BPM120: 4分音符=500ms、8分音符=250ms
        var quarter = Assert.Single(result.BpmRows, row => row.NoteName == "4分音符");
        Assert.Equal(500.0, quarter.RequiredMs, precision: 3);
        Assert.Equal(0, quarter.PrimaryCoveredCount);
        Assert.Equal(0.0, quarter.PrimaryCoveragePercent);
        Assert.Equal(1, quarter.ComparisonCoveredCount);
        Assert.Equal(50.0, quarter.ComparisonCoveragePercent);

        var eighth = Assert.Single(result.BpmRows, row => row.NoteName == "8分音符");
        Assert.Equal(250.0, eighth.RequiredMs, precision: 3);
        Assert.Equal(1, eighth.PrimaryCoveredCount);
        Assert.Equal(100.0 / 3, eighth.PrimaryCoveragePercent, precision: 3);
        Assert.Equal(2, eighth.ComparisonCoveredCount);
        Assert.Equal(100.0, eighth.ComparisonCoveragePercent);
    }

    [Fact]
    public void CompareComputesPracticalRangeOverlapPercent()
    {
        var primary = new[]
        {
            CreateEntry(midi: 60, durationMs: 100),
            CreateEntry(midi: 62, durationMs: 100),
            CreateEntry(midi: 64, durationMs: 100)
        };
        var comparison = new[]
        {
            CreateEntry(midi: 62, durationMs: 100),
            CreateEntry(midi: 64, durationMs: 100),
            CreateEntry(midi: 66, durationMs: 100)
        };

        var result = CharacterAnalytics.Compare(primary, comparison);

        // 実用音域（線形補間の5-95%点）: 本 [6020,6380]、比較 [6220,6580]
        // 重なり 6380-6220=160、和集合 6580-6020=560、160/560*100=28.571%
        Assert.Equal(160.0 / 560 * 100, result.PracticalRangeOverlapPercent!.Value, precision: 3);
        Assert.Equal(200, result.MedianDifferenceMidicent);
    }

    [Fact]
    public void CompareAppliesSourceFilterOnlyToPrimary()
    {
        var primaryPath = Path.Combine(Path.GetTempPath(), "primary-voice.wav");
        var otherPath = Path.Combine(Path.GetTempPath(), "other-voice.wav");
        var primary = new[]
        {
            CreateEntry(midi: 60, durationMs: 100, sourcePath: primaryPath),
            CreateEntry(midi: 62, durationMs: 100, sourcePath: primaryPath),
            CreateEntry(midi: 64, durationMs: 100, sourcePath: otherPath)
        };
        var comparison = new[]
        {
            CreateEntry(midi: 65, durationMs: 100, sourcePath: otherPath),
            CreateEntry(midi: 67, durationMs: 100, sourcePath: otherPath)
        };

        var result = CharacterAnalytics.Compare(
            primary,
            comparison,
            new CharacterAnalyticsFilter(SourceAudioPath: primaryPath));

        Assert.Equal(2, result.Primary.FilteredEntriesCount);
        Assert.Equal(2, result.Comparison.FilteredEntriesCount);
        Assert.Equal(6600, result.Comparison.Pitch.MedianMidicent);
    }

    [Fact]
    public void CompareDoesNotMutateEntries()
    {
        var primary = new[] { CreateEntry(midi: 60, durationMs: 100), CreateEntry(midi: 62, durationMs: 200) };
        var comparison = new[] { CreateEntry(midi: 65, durationMs: 250) };
        var snapshot = comparison
            .Select(entry => (entry.PitchMidi, entry.StartSeconds, entry.EndSeconds, entry.SourceAudioPath, entry.IsFavorite))
            .ToArray();

        _ = CharacterAnalytics.Compare(primary, comparison);

        Assert.Equal(snapshot.Length, comparison.Length);
        for (var i = 0; i < comparison.Length; i++)
        {
            Assert.Equal(snapshot[i].PitchMidi, comparison[i].PitchMidi);
            Assert.Equal(snapshot[i].StartSeconds, comparison[i].StartSeconds);
            Assert.Equal(snapshot[i].EndSeconds, comparison[i].EndSeconds);
            Assert.Equal(snapshot[i].SourceAudioPath, comparison[i].SourceAudioPath);
            Assert.Equal(snapshot[i].IsFavorite, comparison[i].IsFavorite);
        }
    }

    [Fact]
    public void KdeCacheReturnsSameInstanceForSameInput()
    {
        var values = new List<double> { 6000, 6200, 6400 };

        var first = CharacterAnalytics.ComputePitchKde(values, 5950, 6450);
        var second = CharacterAnalytics.ComputePitchKde(new List<double> { 6000, 6200, 6400 }, 5950, 6450);
        var differentRange = CharacterAnalytics.ComputePitchKde(values, 5900, 6500);
        var differentValues = CharacterAnalytics.ComputePitchKde(new List<double> { 6100, 6200, 6400 }, 5950, 6450);

        // 入力が同じなら再計算せず同じ結果を返す
        Assert.Same(first, second);
        Assert.NotSame(first, differentRange);
        Assert.NotSame(first, differentValues);

        // 対称な3点 [6000,6200,6400] のKDEは中央値付近で最大になる
        var peak = first.MaxBy(point => point.Density);
        Assert.NotNull(peak);
        Assert.InRange(peak.Midicent, 6100, 6300);
        Assert.True(first[0].Density < peak.Density);
    }

    // ---------- ピッチ推定のオクターブ誤り修正 ----------

    [Theory]
    [InlineData(100)]
    [InlineData(150)]
    [InlineData(220)]
    [InlineData(330)]
    [InlineData(440)]
    [InlineData(523)]
    [InlineData(660)]
    [InlineData(880)]
    [InlineData(932)]
    [InlineData(1000)]
    [InlineData(1100)]
    [InlineData(1200)]
    public void EstimatesPureToneFrom100To1200Hz(double expectedHz)
    {
        const int sampleRate = 44100;
        var wave = LoadTemporaryWave(CreateToneWave(sampleRate, 0.4, index =>
            Math.Sin(2 * Math.PI * expectedHz * index / sampleRate)));

        var pitch = PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds);

        Assert.NotNull(pitch);
        AssertWithinCents(expectedHz, pitch.Value, 50);
    }

    [Theory]
    // 第2倍音が強い構成（基本波0.18・第2倍音0.9・第3倍音0.45）
    [InlineData(180, "harm2strong")]
    [InlineData(440, "harm2strong")]
    [InlineData(880, "harm2strong")]
    // 基本波が弱い構成（基本波0.05・第2倍音1.0・第3倍音0.1）。τ/2へ寄る誤りが起きやすい
    [InlineData(220, "harm2weak")]
    [InlineData(440, "harm2weak")]
    [InlineData(880, "harm2weak")]
    // のこぎり波状の構成。分数周期でYINが2τへ落ちる誤りが起きやすい
    [InlineData(880, "saw")]
    [InlineData(1047, "saw")]
    [InlineData(1000, "harm-mix")]
    public void EstimatesFundamentalOfHarmonicStacks(double expectedHz, string stackName)
    {
        const int sampleRate = 44100;
        var harmonics = HarmonicStack(stackName);
        var wave = LoadTemporaryWave(CreateToneWave(sampleRate, 0.4, index =>
        {
            var time = index / (double)sampleRate;
            return harmonics.Sum(harmonic => harmonic.Amplitude * Math.Sin(2 * Math.PI * expectedHz * harmonic.Order * time));
        }));

        var pitch = PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds);

        Assert.NotNull(pitch);
        AssertWithinCents(expectedHz, pitch.Value, 50);
    }

    [Theory]
    [InlineData(880, "pure")]
    [InlineData(1000, "pure")]
    [InlineData(880, "harm2strong")]
    [InlineData(1047, "saw")]
    public void EstimatesPitchContourAtHighFrequencies(double expectedHz, string stackName)
    {
        const int sampleRate = 44100;
        var harmonics = HarmonicStack(stackName);
        var wave = LoadTemporaryWave(CreateToneWave(sampleRate, 0.5, index =>
        {
            var time = index / (double)sampleRate;
            return harmonics.Sum(harmonic => harmonic.Amplitude * Math.Sin(2 * Math.PI * expectedHz * harmonic.Order * time));
        }));

        var contour = PitchEstimator.EstimatePitchContour(wave);

        Assert.NotEmpty(contour);
        Assert.All(contour, point => AssertWithinCents(expectedHz, point.FrequencyHz, 50));
    }

    [Fact]
    public void PitchAccuracyGridMatchesReproductionCalculation()
    {
        // 再現計算（Python、16bit量子化・クリッピング込み）で新実装が
        // 100/100件だった格子の代表60件。
        const int sampleRate = 44100;
        double[] frequencies = [100, 120, 150, 180, 220, 261, 330, 392, 440, 523, 587, 660, 740, 880, 932, 988, 1000, 1047, 1100, 1200];
        string[] stacks = ["pure", "harm2strong", "saw"];
        var correct = 0;
        var total = 0;
        var failures = new List<string>();

        foreach (var stackName in stacks)
        {
            var harmonics = HarmonicStack(stackName);
            foreach (var frequency in frequencies)
            {
                total++;
                var wave = LoadTemporaryWave(CreateToneWave(sampleRate, 0.4, index =>
                {
                    var time = index / (double)sampleRate;
                    return harmonics.Sum(harmonic => harmonic.Amplitude * Math.Sin(2 * Math.PI * frequency * harmonic.Order * time));
                }));
                var pitch = PitchEstimator.EstimatePitchHz(wave, 0, wave.DurationSeconds);
                if (pitch.HasValue && Math.Abs(1200 * Math.Log2(pitch.Value / frequency)) <= 50)
                    correct++;
                else
                    failures.Add($"{stackName} {frequency}Hz -> {(pitch.HasValue ? $"{pitch.Value:F1}Hz" : "null")}");
            }
        }

        Assert.True(correct == total, $"Correct {correct}/{total}. Failures: {string.Join(", ", failures)}");
    }

    // ---------- ヘルパー ----------

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"onsoDB-feature-b-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static AudioSourceInfo CreateMissingSource(string oldPath) => new()
    {
        OriginalPath = oldPath,
        ResolvedPath = oldPath,
        FileName = "voice",
        DurationSeconds = 2.0,
        SampleRate = 48000,
        Channels = 1,
        IsSupported = false
    };

    private static AudioSourceInfo CreateCandidate(string path) => new()
    {
        ResolvedPath = path,
        FileName = "voice",
        DurationSeconds = 2.001,
        SampleRate = 48000,
        BitsPerSample = 16,
        Channels = 1,
        IsSupported = true,
        StatusMessage = "利用可能"
    };

    private static PhonemeEntry CreateEntry(double midi, double durationMs, string sourcePath = "") => new()
    {
        Pronunciation = "あ",
        Vowel = "a",
        PitchMidi = midi,
        StartSeconds = 0.0,
        EndSeconds = durationMs / 1000.0,
        SourceAudioPath = sourcePath
    };

    private static (int Order, double Amplitude)[] HarmonicStack(string name) => name switch
    {
        "pure" => [(1, 1.0)],
        "harm2strong" => [(1, 0.18), (2, 0.9), (3, 0.45)],
        "harm2weak" => [(1, 0.05), (2, 1.0), (3, 0.1)],
        "harm-mix" => [(1, 0.5), (2, 1.0), (3, 0.3), (4, 0.2)],
        "saw" => [(1, 1.0), (2, 0.5), (3, 0.33), (4, 0.25), (5, 0.2)],
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null)
    };

    private static void AssertWithinCents(double expectedHz, double actualHz, double toleranceCents)
    {
        var cents = Math.Abs(1200 * Math.Log2(actualHz / expectedHz));
        Assert.True(cents <= toleranceCents, $"Expected {expectedHz} Hz ± {toleranceCents} cents, got {actualHz} Hz ({cents:F1} cents).");
    }

    private static byte[] CreateToneWave(int sampleRate, double durationSeconds, Func<int, double> sampleAt)
    {
        var sampleCount = (int)(sampleRate * durationSeconds);
        var data = new byte[sampleCount * sizeof(short)];
        for (var i = 0; i < sampleCount; i++)
        {
            var value = Math.Clamp(sampleAt(i), -1, 1);
            BinaryPrimitives.WriteInt16LittleEndian(
                data.AsSpan(i * sizeof(short), sizeof(short)),
                (short)(value * 24000));
        }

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
            writer.Write((uint)data.Length);
            writer.Write(data);
            if ((data.Length & 1) != 0)
                writer.Write((byte)0);
        }

        var result = stream.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4, sizeof(uint)), (uint)(result.Length - 8));
        return result;
    }

    private static WaveFile LoadTemporaryWave(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), $"onsoDB-{Guid.NewGuid():N}.wav");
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
}
