using OnsoDb.Audio;

namespace OnsoDb.Models;

public sealed record CharacterAnalyticsFilter(
    bool FavoritesOnly = false,
    string VowelFilter = "",
    string? SourceAudioPath = null,
    double? MaxDurationMs = 800.0,
    int PitchBinCount = 24,
    int DurationBinCount = 20,
    double TargetBpm = 120.0);

public sealed record PitchHistogramBin(
    double StartMidicent,
    double EndMidicent,
    string Label,
    int Count);

public sealed record KdePoint(double Midicent, double Density);

public sealed record SemitonePitchBucket(int MidiNote, string NoteName, int Count);

public sealed record PitchDistributionStats(
    int AnalyzedCount,
    double? MinMidicent,
    double? MaxMidicent,
    double? MedianMidicent,
    double? PracticalLowMidicent,
    double? PracticalHighMidicent,
    IReadOnlyList<PitchHistogramBin> HistogramBins,
    IReadOnlyList<KdePoint> KdeCurve,
    IReadOnlyList<SemitonePitchBucket> SemitoneBuckets);

public sealed record DurationHistogramBin(double StartMs, double EndMs, int Count);

public sealed record BpmNoteCoverage(
    string NoteName,
    double RequiredMs,
    int CoveredCount,
    double CoveragePercent);

public sealed record DurationDistributionStats(
    int AnalyzedCount,
    double? MinMs,
    double? MedianMs,
    double? AverageMs,
    double? Percentile90Ms,
    double? MaxMs,
    double DisplayMaxMs,
    int AboveDisplayMaxCount,
    IReadOnlyList<DurationHistogramBin> HistogramBins,
    IReadOnlyList<BpmNoteCoverage> BpmCoverages);

public sealed record CharacterAnalyticsResult(
    int TotalEntries,
    int FilteredEntriesCount,
    int FavoriteCount,
    PitchDistributionStats Pitch,
    DurationDistributionStats Duration);

public static class CharacterAnalytics
{
    private const double MinValidMidicent = 1200.0;  // C0
    private const double MaxValidMidicent = 11900.0; // B8

    public static double? ResolveMidicent(PhonemeEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.NativeMidicent is > MinValidMidicent and < MaxValidMidicent
            && double.IsFinite(entry.NativeMidicent.Value))
        {
            return entry.NativeMidicent.Value;
        }

        if (entry.PitchMidi is > 12 and < 120 && double.IsFinite(entry.PitchMidi.Value))
            return entry.PitchMidi.Value * 100.0;

        if (entry.PitchHz is > 20 and < 4000 && double.IsFinite(entry.PitchHz.Value))
            return (69.0 + 12.0 * Math.Log2(entry.PitchHz.Value / 440.0)) * 100.0;

        return null;
    }

    public static string FormatMidicentLabel(double midicent)
    {
        if (!double.IsFinite(midicent))
            return "-";
        var midi = (int)Math.Round(midicent / 100.0);
        return $"{WaveformTimelineLayout.FormatMidiNoteName(midi)} ({Math.Round(midicent):0}c)";
    }

    public static CharacterAnalyticsResult Analyze(
        IEnumerable<PhonemeEntry> entries,
        CharacterAnalyticsFilter? filter = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        filter ??= new CharacterAnalyticsFilter();

        var all = entries.Where(entry => entry is not null).ToList();
        var filtered = all.Where(entry => MatchesFilter(entry, filter)).ToList();
        var favoriteCount = filtered.Count(entry => entry.IsFavorite);

        var pitchStats = AnalyzePitch(filtered, Math.Clamp(filter.PitchBinCount, 4, 200));
        var durationStats = AnalyzeDuration(
            filtered,
            filter.MaxDurationMs,
            Math.Clamp(filter.DurationBinCount, 4, 80),
            Math.Clamp(filter.TargetBpm, 30.0, 300.0));

        return new CharacterAnalyticsResult(
            all.Count,
            filtered.Count,
            favoriteCount,
            pitchStats,
            durationStats);
    }

    public static IReadOnlyList<KdePoint> ComputePitchKde(
        IReadOnlyList<double> sortedMidicents,
        double rangeMin,
        double rangeMax,
        int sampleCount = 120)
    {
        if (sortedMidicents.Count == 0 || sampleCount < 2)
            return [];

        var span = Math.Max(100.0, rangeMax - rangeMin);
        var stdDev = ComputeStdDev(sortedMidicents);
        var bandwidth = stdDev > 1.0
            ? Math.Clamp(1.06 * stdDev * Math.Pow(sortedMidicents.Count, -0.2), 45.0, 220.0)
            : 80.0;
        var invNorm = 1.0 / (sortedMidicents.Count * bandwidth * Math.Sqrt(2.0 * Math.PI));

        var points = new List<KdePoint>(sampleCount);
        for (var i = 0; i < sampleCount; i++)
        {
            var x = rangeMin + span * i / (sampleCount - 1);
            var sum = 0.0;
            for (var j = 0; j < sortedMidicents.Count; j++)
            {
                var z = (x - sortedMidicents[j]) / bandwidth;
                sum += Math.Exp(-0.5 * z * z);
            }
            points.Add(new KdePoint(x, sum * invNorm));
        }

        return points;
    }

    public static IReadOnlyList<BpmNoteCoverage> EstimateBpmCoverage(
        IReadOnlyList<double> durationsMs,
        double bpm)
    {
        var safeBpm = Math.Clamp(bpm, 30.0, 300.0);
        var quarterMs = 60000.0 / safeBpm;
        var definitions = new (string Name, double Factor)[]
        {
            ("16分音符", 0.25),
            ("8分音符", 0.5),
            ("付点8分", 0.75),
            ("4分音符", 1.0),
            ("付点4分", 1.5),
            ("2分音符", 2.0)
        };

        var total = durationsMs.Count;
        var rows = new List<BpmNoteCoverage>(definitions.Length);
        foreach (var (name, factor) in definitions)
        {
            var requiredMs = quarterMs * factor;
            var covered = total == 0 ? 0 : durationsMs.Count(ms => ms >= requiredMs);
            var percent = total == 0 ? 0.0 : covered * 100.0 / total;
            rows.Add(new BpmNoteCoverage(name, requiredMs, covered, percent));
        }

        return rows;
    }

    private static bool MatchesFilter(PhonemeEntry entry, CharacterAnalyticsFilter filter)
    {
        if (filter.FavoritesOnly && !entry.IsFavorite)
            return false;

        if (!string.IsNullOrWhiteSpace(filter.SourceAudioPath))
        {
            if (string.IsNullOrWhiteSpace(entry.SourceAudioPath))
                return false;
            if (!string.Equals(
                    Path.GetFullPath(entry.SourceAudioPath),
                    Path.GetFullPath(filter.SourceAudioPath),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (!string.IsNullOrWhiteSpace(filter.VowelFilter)
            && !filter.VowelFilter.Equals("すべて", StringComparison.OrdinalIgnoreCase))
        {
            var normalizedFilter = filter.VowelFilter.Trim().ToLowerInvariant();
            var entryVowel = NormalizeVowel(entry.Vowel);
            if (normalizedFilter is "other" or "その他" or "ん/他")
                return entryVowel.Length == 0;
            return string.Equals(entryVowel, normalizedFilter, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private static PitchDistributionStats AnalyzePitch(IReadOnlyList<PhonemeEntry> entries, int binCount)
    {
        var values = entries
            .Select(ResolveMidicent)
            .Where(value => value.HasValue)
            .Select(value => value!.Value)
            .OrderBy(value => value)
            .ToList();

        if (values.Count == 0)
            return new PitchDistributionStats(0, null, null, null, null, null, [], [], []);

        var rawMin = values[0];
        var rawMax = values[^1];
        var gridMin = Math.Floor(rawMin / 100.0) * 100.0 - 50.0;
        var gridMax = Math.Ceiling(rawMax / 100.0) * 100.0 + 50.0;
        if (gridMax - gridMin < 200.0)
        {
            gridMin -= 100.0;
            gridMax += 100.0;
        }

        var counts = BuildHistogramCounts(values, gridMin, gridMax, binCount);
        var binWidth = (gridMax - gridMin) / binCount;
        var bins = new List<PitchHistogramBin>(binCount);
        for (var i = 0; i < binCount; i++)
        {
            var start = gridMin + i * binWidth;
            var end = start + binWidth;
            var mid = (start + end) * 0.5;
            var midi = (int)Math.Round(mid / 100.0);
            bins.Add(new PitchHistogramBin(start, end, WaveformTimelineLayout.FormatMidiNoteName(midi), counts[i]));
        }

        var kde = ComputePitchKde(values, gridMin, gridMax);

        var semitoneCounts = values
            .Select(cent => (int)Math.Round(cent / 100.0))
            .GroupBy(midi => midi)
            .ToDictionary(group => group.Key, group => group.Count());
        var minMidi = (int)Math.Round(rawMin / 100.0);
        var maxMidi = (int)Math.Round(rawMax / 100.0);
        var semitones = new List<SemitonePitchBucket>(maxMidi - minMidi + 1);
        for (var midi = minMidi; midi <= maxMidi; midi++)
        {
            semitones.Add(new SemitonePitchBucket(
                midi,
                WaveformTimelineLayout.FormatMidiNoteName(midi),
                semitoneCounts.GetValueOrDefault(midi)));
        }

        return new PitchDistributionStats(
            values.Count,
            rawMin,
            rawMax,
            Percentile(values, 0.50),
            Percentile(values, 0.05),
            Percentile(values, 0.95),
            bins,
            kde,
            semitones);
    }

    private static DurationDistributionStats AnalyzeDuration(
        IReadOnlyList<PhonemeEntry> entries,
        double? maxDurationMs,
        int binCount,
        double targetBpm)
    {
        var durations = entries
            .Select(entry => entry.DurationSeconds * 1000.0)
            .Where(ms => double.IsFinite(ms) && ms > 0)
            .OrderBy(ms => ms)
            .ToList();

        if (durations.Count == 0)
        {
            return new DurationDistributionStats(
                0, null, null, null, null, null,
                maxDurationMs ?? 800.0,
                0,
                [],
                EstimateBpmCoverage(durations, targetBpm));
        }

        var actualMax = durations[^1];
        var displayMax = maxDurationMs is > 50.0 ? maxDurationMs.Value : Math.Max(200.0, Math.Ceiling(actualMax / 50.0) * 50.0);
        var inRange = durations.Where(ms => ms <= displayMax).ToList();
        var aboveCount = durations.Count - inRange.Count;

        var counts = BuildHistogramCounts(inRange, 0.0, displayMax, binCount);
        var binWidth = displayMax / binCount;
        var bins = new List<DurationHistogramBin>(binCount);
        for (var i = 0; i < binCount; i++)
        {
            var start = i * binWidth;
            bins.Add(new DurationHistogramBin(start, start + binWidth, counts[i]));
        }

        return new DurationDistributionStats(
            durations.Count,
            durations[0],
            Percentile(durations, 0.50),
            durations.Average(),
            Percentile(durations, 0.90),
            actualMax,
            displayMax,
            aboveCount,
            bins,
            EstimateBpmCoverage(durations, targetBpm));
    }

    private static int[] BuildHistogramCounts(IReadOnlyList<double> values, double min, double max, int binCount)
    {
        var counts = new int[binCount];
        var span = max - min;
        if (values.Count == 0 || span <= 0)
            return counts;

        foreach (var value in values)
        {
            if (value < min || value > max)
                continue;
            var index = (int)Math.Floor((value - min) / span * binCount);
            if (index >= binCount)
                index = binCount - 1;
            if (index < 0)
                index = 0;
            counts[index]++;
        }

        return counts;
    }

    private static double Percentile(IReadOnlyList<double> sorted, double quantile)
    {
        if (sorted.Count == 0)
            return 0;
        if (sorted.Count == 1)
            return sorted[0];

        var position = quantile * (sorted.Count - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        if (lower == upper)
            return sorted[lower];
        return sorted[lower] + (sorted[upper] - sorted[lower]) * (position - lower);
    }

    private static double ComputeStdDev(IReadOnlyList<double> values)
    {
        if (values.Count <= 1)
            return 0;
        var mean = values.Average();
        var variance = values.Sum(value => (value - mean) * (value - mean)) / values.Count;
        return Math.Sqrt(variance);
    }

    private static string NormalizeVowel(string? value)
    {
        var normalized = JapaneseMoraParser.NormalizePhoneme(value);
        if (normalized is "a" or "i" or "u" or "e" or "o")
            return normalized;
        var unit = JapaneseMoraParser.Parse(normalized).LastOrDefault();
        return unit is not null && unit.Vowel.Length > 0 ? unit.Vowel : string.Empty;
    }
}
