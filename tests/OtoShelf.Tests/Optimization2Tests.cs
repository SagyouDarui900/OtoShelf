using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using OtoShelf;
using OtoShelf.Audio;
using OtoShelf.Models;

namespace OtoShelf.Tests;

/// <summary>
/// 最適化残作業（D1〜D9）の等価性・挙動テスト。期待値はコードからの手計算による。
/// </summary>
public sealed class Optimization2Tests
{
    // ---------- D5: ローマ字読みの上限 ----------

    [Theory]
    [InlineData("か", new[] { "ka" })]
    [InlineData("し", new[] { "shi", "si" })]
    [InlineData("きゃ", new[] { "ka", "kya" })]
    [InlineData("かん", new[] { "kan", "kann" })]
    [InlineData("ず", new[] { "zu", "dzu" })]
    [InlineData("づ", new[] { "zu", "du", "dzu" })]
    [InlineData("を", new[] { "wo", "o" })]
    [InlineData("っ", new[] { "q", "ltu", "xtu" })]
    public void RomajiReadingsForNormalPronunciationsAreUnchanged(string pronunciation, string[] expected)
    {
        Assert.Equal(expected, JapaneseMoraParser.GetRomajiReadings(pronunciation));
    }

    [Fact]
    public void RomajiReadingsBelowCapKeepAllCombinations()
    {
        // っ×3 は3候補^3=27通りで上限64未満。生成順は接頭辞×候補の辞書式。
        var readings = JapaneseMoraParser.GetRomajiReadings("っっっ");

        Assert.Equal(27, readings.Count);
        Assert.Equal("qqq", readings[0]);
        Assert.Equal("qqltu", readings[1]);
        Assert.Equal("xtuxtuxtu", readings[^1]);
    }

    [Fact]
    public void RomajiReadingsAreCappedDeterministicallyForExplosiveInput()
    {
        // っ×10 は従来 3^10=59,049通り。上限64で決定的に打ち切る。
        var readings = JapaneseMoraParser.GetRomajiReadings("っっっっっっっっっっ");

        Assert.Equal(JapaneseMoraParser.MaxRomajiReadings, readings.Count);
        Assert.Equal("qqqqqqqqqq", readings[0]);
        Assert.Equal("qqqqqqqqqltu", readings[1]);
        Assert.Equal("qqqqqqqqqxtu", readings[2]);
        Assert.DoesNotContain("xtuxtuxtuxtuxtuxtuxtuxtuxtuxtu", readings);
        // 決定的であること（2回呼んで同じ結果）。
        Assert.Equal(readings, JapaneseMoraParser.GetRomajiReadings("っっっっっっっっっっ"));
    }

    [Fact]
    public void PhonemeSearchStillMatchesNormalRomajiAndCapsExplosiveEntry()
    {
        var normal = new PhonemeEntry { Pronunciation = "きゃ", Consonant = "k", Vowel = "a" };
        Assert.True(PhonemeSearch.Matches(normal, new PhonemeFilterCriteria(FreeText: "kya")));

        var explosive = new PhonemeEntry { Pronunciation = "っっっっっっっっっっ", Consonant = "q", Vowel = "" };
        // 先頭側の読み（qの連続）は保持されるため一致する。
        Assert.True(PhonemeSearch.Matches(explosive, new PhonemeFilterCriteria(FreeText: "qqqq")));
        // 打ち切りで落ちた読み（xtu×4を含む組合せは64件の外）にだけ一致する語は一致しない。
        Assert.False(PhonemeSearch.Matches(explosive, new PhonemeFilterCriteria(FreeText: "xtuxtuxtuxtu")));
    }

    // ---------- D7: 候補推薦の等価性 ----------

    [Fact]
    public void CandidateFinderScoresMatchHandCalculation()
    {
        var context = new MoraContext(0, new MoraUnit("か", "k", "a"), "a", "s");
        var e1 = new PhonemeEntry { Pronunciation = "か", Kind = VoiceUnitKind.VCV, PreviousVowel = "a", NextConsonant = "s", UseCount = 3, IsFavorite = true, StartSeconds = 0, EndSeconds = 0.5 };
        var e2 = new PhonemeEntry { Pronunciation = "あか", Kind = VoiceUnitKind.CV, PreviousVowel = "", NextConsonant = "", UseCount = 0 };
        var e3 = new PhonemeEntry { Pronunciation = "き", Label = "か", Kind = VoiceUnitKind.VCV, PreviousVowel = "i", NextConsonant = "t", UseCount = 1 };
        var e4 = new PhonemeEntry { Pronunciation = "さ", Kind = VoiceUnitKind.VCV, PreviousVowel = "a", NextConsonant = "s" };
        var e5 = new PhonemeEntry { Pronunciation = "か", Kind = VoiceUnitKind.CV, PreviousVowel = "あ", NextConsonant = "さ", UseCount = 0 };

        var candidates = PhonemeCandidateFinder.Find([e1, e2, e3, e4, e5], context);

        // 手計算: e1=60+40+30+25+5+3=163, e5=60+0+30+25=115（かな表記の前母音・次子音も正規化で一致）,
        // e3=60+40+1=101, e2=45（末尾一致のみ）。e4は不一致で除外。
        Assert.Equal([e1.Id, e5.Id, e3.Id, e2.Id], candidates.Select(c => c.Entry.Id).ToArray());
        Assert.Equal([163, 115, 101, 45], candidates.Select(c => c.Score).ToArray());
        Assert.Equal("発音一致・VCV一致・前母音一致・次子音一致・★お気に入り", candidates[0].Reason);
        Assert.Equal("発音一致・前母音一致・次子音一致", candidates[1].Reason);
        Assert.Equal("末尾モーラ一致", candidates[3].Reason);
    }

    [Fact]
    public void CandidateFinderKeepsEquivalentAndDevoicedAndBreathScoring()
    {
        var vowelContext = new MoraContext(0, new MoraUnit("お", "", "o"), "", "");
        var wo = new PhonemeEntry { Pronunciation = "を", Kind = VoiceUnitKind.V };
        var o = new PhonemeEntry { Pronunciation = "お", Kind = VoiceUnitKind.V };
        var vowelCandidates = PhonemeCandidateFinder.Find([wo, o], vowelContext);
        Assert.Equal([o.Id, wo.Id], vowelCandidates.Select(c => c.Entry.Id).ToArray());
        Assert.Equal([100, 75], vowelCandidates.Select(c => c.Score).ToArray());
        Assert.Equal("発音近似・V一致", vowelCandidates[1].Reason);

        var devoicedContext = new MoraContext(0, new MoraUnit("k", "k", ""), "a", "");
        var devoiced = new PhonemeEntry { Pronunciation = "か", Consonant = "か", Vowel = "", Kind = VoiceUnitKind.VC };
        var devoicedCandidates = PhonemeCandidateFinder.Find([devoiced], devoicedContext);
        Assert.Single(devoicedCandidates);
        Assert.Equal(90, devoicedCandidates[0].Score);
        Assert.Equal("無声子音一致・VC一致", devoicedCandidates[0].Reason);

        var breathContext = new MoraContext(0, new MoraUnit("息", "", "", true), "", "");
        var breath = new PhonemeEntry { Pronunciation = "か", IsBreath = true };
        var breathByPronunciation = new PhonemeEntry { Pronunciation = "息" };
        var notBreath = new PhonemeEntry { Pronunciation = "か" };
        var breathCandidates = PhonemeCandidateFinder.Find([breath, breathByPronunciation, notBreath], breathContext);
        Assert.Equal(2, breathCandidates.Count);
        Assert.All(breathCandidates, c => Assert.Equal(100, c.Score));
    }

    [Fact]
    public void CandidateFinderTieBreaksByUseCountThenDuration()
    {
        var context = new MoraContext(0, new MoraUnit("か", "k", "a"), "", "");
        // 使用回数の加算は10で頭打ちのため、15回と20回は同点110になる。
        var used20 = new PhonemeEntry { Pronunciation = "か", Kind = VoiceUnitKind.CV, UseCount = 20, StartSeconds = 0, EndSeconds = 0.1 };
        var used15 = new PhonemeEntry { Pronunciation = "か", Kind = VoiceUnitKind.CV, UseCount = 15, StartSeconds = 0, EndSeconds = 0.9 };

        var candidates = PhonemeCandidateFinder.Find([used20, used15], context);

        Assert.Equal([used15.Id, used20.Id], candidates.Select(c => c.Entry.Id).ToArray());
        Assert.All(candidates, c => Assert.Equal(110, c.Score));
    }

    // ---------- D6: パス比較の等価性 ----------

    private static bool ReferenceSame(string? left, string? right) =>
        string.Equals(
            string.IsNullOrWhiteSpace(left) ? string.Empty : Path.GetFullPath(left),
            string.IsNullOrWhiteSpace(right) ? string.Empty : Path.GetFullPath(right),
            StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("a.wav", "a.wav")]
    [InlineData("a.wav", "b.wav")]
    [InlineData("dir/./a.wav", "dir/a.wav")]
    [InlineData("dir/sub/../a.wav", "dir/a.wav")]
    [InlineData("A.WAV", "a.wav")]
    [InlineData("dir/", "dir")]
    [InlineData("", "a.wav")]
    public void AudioPathsSameMatchesReferenceImplementation(string? left, string? right)
    {
        Assert.Equal(ReferenceSame(left, right), AudioPaths.Same(left, right));
    }

    [Fact]
    public void AudioPathsSameAsNormalizedAndCacheAgreeWithSame()
    {
        var absolute = Path.GetFullPath("dir/a.wav");
        Assert.True(AudioPaths.Same(absolute, "dir/a.wav"));
        Assert.True(AudioPaths.SameAsNormalized("dir/./a.wav", AudioPaths.Normalize("dir/a.wav")));
        Assert.False(AudioPaths.SameAsNormalized("dir/b.wav", AudioPaths.Normalize("dir/a.wav")));

        // 正規化キャッシュ経由でも結果はGetFullPathと一致する。
        var rootedWithDot = Path.Combine(Path.GetTempPath(), ".", "otoshelf-normalize-test.wav");
        Assert.Equal(Path.GetFullPath(rootedWithDot), AudioPaths.Normalize(rootedWithDot));
        Assert.Equal(Path.GetFullPath(rootedWithDot), AudioPaths.Normalize(rootedWithDot));
        Assert.Equal(string.Empty, AudioPaths.Normalize(null));
        Assert.Equal(string.Empty, AudioPaths.Normalize("  "));
    }

    // ---------- D3: 読込キャンセル ----------

    [Fact]
    public void WaveFileLoadWithCancelledTokenThrowsOperationCanceled()
    {
        var path = WriteTemporaryWav(CreateWav16([1000, -1000, 2000], sampleRate: 48000, channels: 1));
        try
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => WaveFile.Load(path, cancellation.Token));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WaveFileLoadWithTokenMatchesLegacyLoad()
    {
        var samples = Enumerable.Range(0, 5000).Select(i => (short)(i * 7 % 20000 - 10000)).ToArray();
        var path = WriteTemporaryWav(CreateWav16(samples, sampleRate: 44100, channels: 1));
        try
        {
            var legacy = WaveFile.Load(path);
            var withToken = WaveFile.Load(path, CancellationToken.None);
            Assert.Equal(legacy.Samples, withToken.Samples);
            Assert.Equal(legacy.PreviewPeaks, withToken.PreviewPeaks);
            Assert.Equal(legacy.DetailedPreviewPeaks, withToken.DetailedPreviewPeaks);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---------- D4: 背景処理の同時実行上限 ----------

    [Fact]
    public async Task BackgroundWorkLimitsConcurrencyAndLowersPriority()
    {
        var current = 0;
        var maximum = 0;
        var priorities = new System.Collections.Concurrent.ConcurrentBag<ThreadPriority>();

        var tasks = Enumerable.Range(0, 12).Select(_ => BackgroundWork.RunAsync(_ =>
        {
            priorities.Add(Thread.CurrentThread.Priority);
            var running = Interlocked.Increment(ref current);
            int observed;
            do
            {
                observed = Volatile.Read(ref maximum);
            }
            while (running > observed && Interlocked.CompareExchange(ref maximum, running, observed) != observed);

            Thread.Sleep(50);
            Interlocked.Decrement(ref current);
            return running;
        })).ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.Equal(12, results.Length);
        // 既定レーンは Interactive のため、施行される上限は MaxInteractiveConcurrent である。
        // MaxConcurrent は両レーン合計の参考値であり、ここでは使わない。
        Assert.True(maximum <= BackgroundWork.MaxInteractiveConcurrent, $"同時実行数が上限を超えた: {maximum}");
        Assert.True(maximum >= 2, $"並行実行されていない: {maximum}");
        if (OperatingSystem.IsWindows())
            Assert.All(priorities, priority => Assert.Equal(ThreadPriority.BelowNormal, priority));
    }

    [Fact]
    public async Task BackgroundWorkCancelledTokenDoesNotRunWork()
    {
        var ran = false;
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BackgroundWork.RunAsync(_ =>
            {
                ran = true;
                return 1;
            }, cancellation.Token));
        Assert.False(ran);
    }

    // ---------- D2: 再試行と繰り延べ ----------

    [Fact]
    public void FileReadRetrySucceedsAfterTransientIoFailures()
    {
        var attempts = 0;
        var delays = new List<TimeSpan>();
        var result = AudioFileReadRetry.Execute(
            () =>
            {
                attempts++;
                if (attempts < 3)
                    throw new IOException("使用中");
                return 42;
            },
            sleep: delays.Add);

        Assert.Equal(42, result);
        Assert.Equal(3, attempts);
        Assert.Equal([TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500)], delays);
    }

    [Fact]
    public void FileReadRetryStopsAfterMaxAttemptsAndSkipsNonRetryable()
    {
        var attempts = 0;
        Assert.Throws<IOException>(() => AudioFileReadRetry.Execute<int>(
            () =>
            {
                attempts++;
                throw new IOException("使用中");
            },
            sleep: _ => { }));
        Assert.Equal(AudioFileReadRetry.MaxAttempts, attempts);

        attempts = 0;
        Assert.Throws<InvalidDataException>(() => AudioFileReadRetry.Execute<int>(
            () =>
            {
                attempts++;
                throw new InvalidDataException("形式不正");
            },
            sleep: _ => { }));
        Assert.Equal(1, attempts);

        Assert.True(AudioFileReadRetry.IsRetryable(new IOException()));
        Assert.False(AudioFileReadRetry.IsRetryable(new FileNotFoundException()));
        Assert.False(AudioFileReadRetry.IsRetryable(new DirectoryNotFoundException()));
        Assert.False(AudioFileReadRetry.IsRetryable(new InvalidDataException()));
    }

    [Fact]
    public void ScannerDefersLockedFileInsteadOfMarkingMissingOrUnsupported()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"otoshelf-scan-{Guid.NewGuid():N}"));
        var lockedPath = Path.Combine(directory.FullName, "locked.wav");
        var normalPath = Path.Combine(directory.FullName, "normal.wav");
        File.WriteAllBytes(lockedPath, CreateWav16([100, -100, 200], sampleRate: 48000, channels: 1));
        File.WriteAllBytes(normalPath, CreateWav16([100, -100, 200], sampleRate: 48000, channels: 1));
        try
        {
            using var lockStream = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var result = AudioLibraryScanner.Scan(directory.FullName);

            var locked = Assert.Single(result.Sources, source => source.ResolvedPath == lockedPath);
            // 使用中ファイルは存在するものとして含まれ、対応可否は未確定（null）のまま次回へ回る。
            Assert.Null(locked.IsSupported);
            Assert.Contains("次回スキャンで再確認", locked.StatusMessage);
            Assert.Contains(result.Warnings, warning => warning.Contains("再確認"));

            var normal = Assert.Single(result.Sources, source => source.ResolvedPath == normalPath);
            Assert.True(normal.IsSupported);
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    // ---------- D1: 自動保存の合流とフラッシュ ----------

    [Fact]
    public async Task DebouncedSaveCoalescesRapidRequests()
    {
        var saveCount = 0;
        using var coordinator = new DebouncedSaveCoordinator(
            _ =>
            {
                Interlocked.Increment(ref saveCount);
                return Task.CompletedTask;
            },
            TimeSpan.FromMilliseconds(50));

        for (var i = 0; i < 5; i++)
            coordinator.RequestSave();

        await WaitUntilAsync(() => Volatile.Read(ref saveCount) == 1);
        await Task.Delay(150);
        Assert.Equal(1, Volatile.Read(ref saveCount));
        Assert.False(coordinator.HasPendingSave);
    }

    [Fact]
    public async Task DebouncedSaveRerunsWhenRequestedDuringSave()
    {
        var saveCount = 0;
        var firstSaveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var coordinator = new DebouncedSaveCoordinator(
            async _ =>
            {
                if (Interlocked.Increment(ref saveCount) == 1)
                {
                    firstSaveStarted.SetResult();
                    await releaseFirstSave.Task;
                }
            },
            TimeSpan.FromMilliseconds(10));

        coordinator.RequestSave();
        await firstSaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        coordinator.RequestSave();
        releaseFirstSave.SetResult();

        await WaitUntilAsync(() => Volatile.Read(ref saveCount) == 2 && !coordinator.HasPendingSave);
    }

    [Fact]
    public async Task DebouncedSaveFlushWritesPendingImmediatelyAndFailureStaysPending()
    {
        var saveCount = 0;
        var failed = 0;
        using var coordinator = new DebouncedSaveCoordinator(
            _ =>
            {
                if (Interlocked.Increment(ref saveCount) == 1)
                    throw new IOException("書き込み失敗");
                return Task.CompletedTask;
            },
            TimeSpan.FromSeconds(30),
            delayAsync: (_, token) => Task.Delay(Timeout.Infinite, token));
        coordinator.SaveFailed += _ => Interlocked.Increment(ref failed);

        coordinator.RequestSave();
        Assert.False(await coordinator.FlushAsync());
        Assert.True(coordinator.HasPendingSave);
        Assert.Equal(1, Volatile.Read(ref failed));

        Assert.True(await coordinator.FlushAsync());
        Assert.False(coordinator.HasPendingSave);
        Assert.Equal(2, Volatile.Read(ref saveCount));
    }

    [Fact]
    public async Task DebouncedSaveMarkSatisfiedDropsPendingSave()
    {
        var saveCount = 0;
        using var coordinator = new DebouncedSaveCoordinator(
            _ =>
            {
                Interlocked.Increment(ref saveCount);
                return Task.CompletedTask;
            },
            TimeSpan.FromSeconds(30),
            delayAsync: (_, token) => Task.Delay(Timeout.Infinite, token));

        coordinator.RequestSave();
        coordinator.MarkSatisfied();

        Assert.True(await coordinator.FlushAsync());
        Assert.Equal(0, Volatile.Read(ref saveCount));
    }

    [Fact]
    public void NormalizeCacheEvictsOldestHalfInsteadOfClearingAll()
    {
        var cacheField = typeof(AudioPaths).GetField("NormalizeCache", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(cacheField);
        var cache = Assert.IsType<ConcurrentDictionary<string, string>>(cacheField!.GetValue(null));
        var orderField = typeof(AudioPaths).GetField("NormalizeCacheOrder", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(orderField);
        var order = Assert.IsType<ConcurrentQueue<string>>(orderField!.GetValue(null));

        cache.Clear();
        while (order.TryDequeue(out _))
        {
        }

        try
        {
            // 上限8192を超える9000件を入れる。全消去なら件数は807件程度になるが、
            // 古い半分の追い出しでは上限以下に収まり、直近の項目は残る。
            for (var i = 0; i < 9000; i++)
                AudioPaths.Normalize($@"C:\otoshelf-cache-test\file{i}.wav");

            Assert.True(cache.Count <= 8192, $"NormalizeCache count was {cache.Count}.");
            Assert.True(cache.ContainsKey(@"C:\otoshelf-cache-test\file8999.wav"));
            Assert.False(cache.ContainsKey(@"C:\otoshelf-cache-test\file0.wav"));
        }
        finally
        {
            cache.Clear();
            while (order.TryDequeue(out _))
            {
            }
        }
    }

    [Fact]
    public void MetadataCacheTrimEvictsOldestHalf()
    {
        var cacheField = typeof(AudioLibraryScanner).GetField("MetadataCache", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(cacheField);
        var cache = Assert.IsAssignableFrom<System.Collections.IDictionary>(cacheField!.GetValue(null));
        var orderField = typeof(AudioLibraryScanner).GetField("MetadataCacheOrder", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(orderField);
        var order = Assert.IsType<ConcurrentQueue<string>>(orderField!.GetValue(null));
        var metadataType = typeof(AudioLibraryScanner).GetNestedType("CachedMetadata", BindingFlags.NonPublic);
        Assert.NotNull(metadataType);
        var metadata = Activator.CreateInstance(
            metadataType!,
            DateTime.UnixEpoch, 1L, null, null, null, null, null, null);
        var trim = typeof(AudioLibraryScanner).GetMethod("TrimMetadataCache", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(trim);

        cache.Clear();
        while (order.TryDequeue(out _))
        {
        }

        try
        {
            for (var i = 0; i < 9000; i++)
            {
                var path = $@"C:\otoshelf-meta-test\file{i}.wav";
                cache[path] = metadata;
                order.Enqueue(path);
            }

            trim!.Invoke(null, null);

            // 9000件から古い半分を除き、4096件になる。
            Assert.Equal(4096, cache.Count);
            Assert.False(cache.Contains(@"C:\otoshelf-meta-test\file0.wav"));
            Assert.True(cache.Contains(@"C:\otoshelf-meta-test\file8999.wav"));
        }
        finally
        {
            cache.Clear();
            while (order.TryDequeue(out _))
            {
            }
        }
    }

    [Fact]
    public async Task ProjectSessionAutoSaveWritesProjectOnFlush()
    {
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"otoshelf-autosave-{Guid.NewGuid():N}"));
        var projectPath = Path.Combine(directory.FullName, "project.json");
        try
        {
            var session = new ProjectSession
            {
                Settings = new AppSettings { AutoSaveProject = true },
                ProjectPath = projectPath
            };
            session.Project.Phonemes.Add(new PhonemeEntry { Pronunciation = "か" });

            session.RequestAutoSave();
            session.RequestAutoSave();
            session.RequestAutoSave();
            Assert.True(await session.FlushAutoSaveAsync());

            var saved = JsonSerializer.Deserialize<OnsoProject>(await File.ReadAllTextAsync(projectPath));
            Assert.NotNull(saved);
            Assert.Equal(2, saved!.Version);
            Assert.Single(saved.Phonemes);
            Assert.Equal("か", saved.Phonemes[0].Pronunciation);
            Assert.False(session.HasPendingAutoSave);

            session.Project.Phonemes.Add(new PhonemeEntry { Pronunciation = "さ" });
            session.RequestAutoSave();
            Assert.True(session.FlushAutoSave());
            saved = JsonSerializer.Deserialize<OnsoProject>(await File.ReadAllTextAsync(projectPath));
            Assert.Equal(2, saved!.Phonemes.Count);

            session.Settings.AutoSaveProject = false;
            session.Project.Phonemes.Add(new PhonemeEntry { Pronunciation = "た" });
            session.RequestAutoSave();
            Assert.False(session.HasPendingAutoSave);
            Assert.True(await session.FlushAutoSaveAsync());
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    // ---------- D8: クリップ書き出しの等価性 ----------

    private static short ExpectedPcm16(short source)
    {
        // NAudioの16bit→float変換（/32768）と書き出し側の丸め（×32767、AwayFromZero、-1は-32768）。
        var sample = source / 32768f;
        return sample <= -1f
            ? short.MinValue
            : (short)Math.Round(sample * short.MaxValue, MidpointRounding.AwayFromZero);
    }

    [Fact]
    public void ExportPcm16MatchesHandCalculatedSamplesAcrossBuffers()
    {
        // 40,000フレームは書き出しバッファ（16,384フレーム）を複数回またぐ。
        var frames = 40000;
        var interleaved = new short[frames * 2];
        for (var frame = 0; frame < frames; frame++)
        {
            interleaved[frame * 2] = (short)(frame % 7 * 1000 - 3000);
            interleaved[frame * 2 + 1] = (short)(3000 - frame % 5 * 1500);
        }
        interleaved[0] = 16384;
        interleaved[1] = -16384;
        interleaved[2] = 32767;
        interleaved[3] = -32768;

        var sourcePath = WriteTemporaryWav(CreateWav16(interleaved, sampleRate: 8000, channels: 2));
        var destinationPath = Path.Combine(Path.GetTempPath(), $"otoshelf-export-{Guid.NewGuid():N}.wav");
        try
        {
            AudioRangeExporter.ExportPcm16(sourcePath, destinationPath, 0, frames / 8000d);
            var exported = ReadWavPcm16Data(destinationPath);

            Assert.Equal(interleaved.Length, exported.Length);
            for (var i = 0; i < interleaved.Length; i++)
                Assert.Equal(ExpectedPcm16(interleaved[i]), exported[i]);
            // 手計算の代表値: 16384→16384, -16384→-16384, 32767→32766, -32768→-32768。
            Assert.Equal(16384, exported[0]);
            Assert.Equal(-16384, exported[1]);
            Assert.Equal(32766, exported[2]);
            Assert.Equal(-32768, exported[3]);
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(destinationPath);
        }
    }

    [Fact]
    public void ExportPcm16SubrangeMatchesExpectedSlice()
    {
        var frames = 8000;
        var samples = Enumerable.Range(0, frames).Select(i => (short)(i % 11 * 2000 - 10000)).ToArray();
        var sourcePath = WriteTemporaryWav(CreateWav16(samples, sampleRate: 8000, channels: 1));
        var destinationPath = Path.Combine(Path.GetTempPath(), $"otoshelf-export-{Guid.NewGuid():N}.wav");
        try
        {
            AudioRangeExporter.ExportPcm16(sourcePath, destinationPath, 0.25, 0.5);
            var exported = ReadWavPcm16Data(destinationPath);

            // 0.25秒=2000フレーム目から0.5秒=4000フレーム目まで（2000フレーム）。
            Assert.Equal(2000, exported.Length);
            for (var i = 0; i < exported.Length; i++)
                Assert.Equal(ExpectedPcm16(samples[2000 + i]), exported[i]);
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(destinationPath);
        }
    }

    // ---------- D9: Undo履歴の意味論（現行維持の確認） ----------

    [Fact]
    public void UndoRedoHistoryKeepsExistingSemantics()
    {
        var history = new UndoRedoHistory<string>(capacity: 2);
        history.Push("a");
        history.Push("b");
        history.Push("c");

        // 容量2のため最古の"a"は捨てられる。
        Assert.True(history.TryUndo("current", out var first));
        Assert.Equal("c", first);
        Assert.True(history.TryUndo("c", out var second));
        Assert.Equal("b", second);
        Assert.False(history.TryUndo("b", out _));

        Assert.True(history.TryRedo("b", out var redo));
        Assert.Equal("c", redo);

        // 新しいPushでRedoは消える。
        history.Push("d");
        Assert.False(history.CanRedo);
        Assert.True(history.TryUndo("d", out var afterPush));
        Assert.Equal("d", afterPush);
    }

    // ---------- 補助 ----------

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("条件が時間内に満たされなかった。");
            await Task.Delay(10);
        }
    }

    private static string WriteTemporaryWav(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), $"otoshelf-opt2-{Guid.NewGuid():N}.wav");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] CreateWav16(short[] interleavedSamples, int sampleRate, int channels)
    {
        var dataLength = interleavedSamples.Length * sizeof(short);
        var bytes = new byte[44 + dataLength];
        var span = bytes.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(36 + dataLength));
        "WAVE"u8.CopyTo(span[8..]);
        "fmt "u8.CopyTo(span[12..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)channels);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], sampleRate * channels * sizeof(short));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)(channels * sizeof(short)));
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)dataLength);
        for (var i = 0; i < interleavedSamples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(span[(44 + i * sizeof(short))..], interleavedSamples[i]);
        return bytes;
    }

    private static short[] ReadWavPcm16Data(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var offset = 12;
        while (offset + 8 <= bytes.Length)
        {
            var chunkId = System.Text.Encoding.ASCII.GetString(bytes, offset, 4);
            var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset + 4));
            if (chunkId == "data")
            {
                var result = new short[chunkSize / sizeof(short)];
                for (var i = 0; i < result.Length; i++)
                    result[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(offset + 8 + i * sizeof(short)));
                return result;
            }

            offset += 8 + (int)chunkSize + ((chunkSize & 1) != 0 ? 1 : 0);
        }

        throw new InvalidDataException("dataチャンクが見つからない。");
    }
}
