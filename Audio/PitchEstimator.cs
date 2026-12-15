using System.Buffers;
using System.Collections.Concurrent;

namespace OnsoDb.Audio;

public sealed record PitchPoint(double TimeSeconds, double FrequencyHz);

public static class PitchEstimator
{
    private const int MaximumFrames = 8;
    private const int MaximumContourPoints = 2400;
    private const double YinThreshold = 0.10;
    private const double MaximumNormalizedDifference = 0.45;
    private const int MaximumCachedHannWindows = 64;

    private static readonly ConcurrentDictionary<int, double[]> HannWindows = new();

    public static double? EstimatePitchHz(WaveFile wave, double startSeconds, double endSeconds)
    {
        ArgumentNullException.ThrowIfNull(wave);
        if (!double.IsFinite(startSeconds) || !double.IsFinite(endSeconds) || startSeconds < 0 || endSeconds <= startSeconds)
            return null;

        var firstSourceSample = Math.Clamp((int)(startSeconds * wave.SampleRate), 0, wave.Samples.Length);
        var lastSourceSample = Math.Clamp((int)(endSeconds * wave.SampleRate), firstSourceSample, wave.Samples.Length);
        // 16kHz程度へ間引く。F0の上限1000Hzに対して十分な分解能を保ちつつ、
        // フレーム長とラグ数がともに約1/3になるため内側ループは約1/9になる。
        var stride = Math.Max(1, (int)Math.Ceiling(wave.SampleRate / 16000d));
        var pitchSampleRate = wave.SampleRate / (double)stride;
        var availableSamples = (lastSourceSample - firstSourceSample) / stride;
        var frameLength = Math.Min(availableSamples, (int)(pitchSampleRate / 10));
        if (frameLength < pitchSampleRate / 50)
            return null;

        var minimumLag = Math.Max(1, (int)(pitchSampleRate / 1000));
        var maximumLag = Math.Min((int)(pitchSampleRate / 50), frameLength / 2);
        if (maximumLag <= minimumLag)
            return null;

        var frameStarts = SelectFrameStarts(availableSamples, frameLength);
        var yinEstimates = new List<double>(frameStarts.Count);
        var correlationEstimates = new List<double>(frameStarts.Count);
        using var buffers = new FrameBuffers(frameLength, maximumLag);
        foreach (var frameStart in frameStarts)
        {
            var (yinEstimate, correlationEstimate) = EstimateFrame(
                wave.Samples,
                firstSourceSample,
                frameStart,
                stride,
                frameLength,
                pitchSampleRate,
                minimumLag,
                maximumLag,
                buffers);
            if (yinEstimate.HasValue)
                yinEstimates.Add(yinEstimate.Value);
            if (correlationEstimate.HasValue)
                correlationEstimates.Add(correlationEstimate.Value);
        }

        var yinMedian = Median(yinEstimates);
        var correlationMedian = Median(correlationEstimates);
        return SelectFrameEstimate(yinMedian, correlationMedian);
    }

    public static IReadOnlyList<PitchPoint> EstimatePitchContour(
        WaveFile wave,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wave);

        var stride = Math.Max(1, (int)Math.Ceiling(wave.SampleRate / 12000d));
        var pitchSampleRate = wave.SampleRate / (double)stride;
        var availableSamples = wave.Samples.Length / stride;
        var frameLength = Math.Min(availableSamples, (int)(pitchSampleRate * 0.08));
        if (frameLength < pitchSampleRate / 50)
            return [];

        var minimumLag = Math.Max(1, (int)(pitchSampleRate / 1000));
        var maximumLag = Math.Min((int)(pitchSampleRate / 50), frameLength / 2);
        if (maximumLag <= minimumLag)
            return [];

        var lastStart = availableSamples - frameLength;
        var hopLength = Math.Max(1, (int)(pitchSampleRate * 0.05));
        var frameCount = 1 + lastStart / hopLength;
        if (frameCount > MaximumContourPoints)
            hopLength = Math.Max(hopLength, (int)Math.Ceiling(lastStart / (double)(MaximumContourPoints - 1)));

        var points = new List<PitchPoint>(Math.Min(frameCount, MaximumContourPoints));
        using var buffers = new FrameBuffers(frameLength, maximumLag);
        for (var frameStart = 0; frameStart <= lastStart; frameStart += hopLength)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (yinEstimate, correlationEstimate) = EstimateFrame(
                wave.Samples, 0, frameStart, stride, frameLength, pitchSampleRate, minimumLag, maximumLag, buffers);
            var frequency = SelectFrameEstimate(yinEstimate, correlationEstimate);
            if (frequency.HasValue)
                points.Add(new PitchPoint((frameStart + frameLength / 2d) / pitchSampleRate, frequency.Value));
        }

        return points;
    }

    private static double? SelectFrameEstimate(double? yinEstimate, double? correlationEstimate)
    {
        if (yinEstimate is null)
            return correlationEstimate;
        if (correlationEstimate is null)
            return yinEstimate;

        var octaveDifference = 12 * Math.Log2(correlationEstimate.Value / yinEstimate.Value);
        // A strong second harmonic can make autocorrelation lock one octave too high.
        return octaveDifference is >= 11.5 and <= 12.5
            ? yinEstimate
            : correlationEstimate;
    }

    private static double? Median(List<double> estimates)
    {
        if (estimates.Count == 0)
            return null;

        estimates.Sort();
        var middle = estimates.Count / 2;
        return estimates.Count % 2 == 0
            ? (estimates[middle - 1] + estimates[middle]) / 2
            : estimates[middle];
    }

    private static List<int> SelectFrameStarts(int availableSamples, int frameLength)
    {
        var lastStart = availableSamples - frameLength;
        if (lastStart <= 0)
            return [0];

        var possibleCount = 1 + (lastStart + frameLength / 2 - 1) / Math.Max(1, frameLength / 2);
        var frameCount = Math.Min(MaximumFrames, possibleCount);
        if (frameCount == 1)
            return [0];

        var starts = new List<int>(frameCount);
        for (var index = 0; index < frameCount; index++)
            starts.Add((int)Math.Round(index * (double)lastStart / (frameCount - 1)));
        return starts;
    }

    /// <summary>
    /// 1フレーム分のYIN推定と自己相関推定を1回の走査で求める。
    /// Hann窓を掛けたフレームについてラグごとの積和 cross(τ) を計算し、
    /// 二乗和の累積（prefix）から E_left(τ)、E_right(τ) を得る。
    /// YINの差分関数は恒等式 d(τ) = E_left(τ) + E_right(τ) − 2·cross(τ) で導出し、
    /// 自己相関係数は cross(τ) / sqrt(E_left(τ)·E_right(τ)) とする。
    /// 自己相関側は従来と同じ窓付きフレームの積和を使うため推定値は実質変わらず
    /// （二乗和を累積から得ることによる浮動小数点の加算順序の差のみ）、
    /// YIN側は窓付きフレームに対する差分関数になる（境界事例でわずかに変わり得る）。
    /// </summary>
    private static (double? Yin, double? Correlation) EstimateFrame(
        float[] samples,
        int firstSourceSample,
        int frameStart,
        int stride,
        int frameLength,
        double sampleRate,
        int minimumLag,
        int maximumLag,
        FrameBuffers buffers)
    {
        var mean = 0d;
        for (var i = 0; i < frameLength; i++)
            mean += samples[firstSourceSample + (frameStart + i) * stride];
        mean /= frameLength;

        var window = GetHannWindow(frameLength);
        var frame = buffers.Frame;
        var prefixEnergies = buffers.PrefixEnergies;
        prefixEnergies[0] = 0;
        for (var i = 0; i < frameLength; i++)
        {
            frame[i] = (samples[firstSourceSample + (frameStart + i) * stride] - mean) * window[i];
            prefixEnergies[i + 1] = prefixEnergies[i] + frame[i] * frame[i];
        }

        var totalEnergy = prefixEnergies[frameLength];
        if (totalEnergy <= double.Epsilon)
            return (null, null);

        var normalizedDifference = buffers.NormalizedDifferences;
        var correlations = buffers.Correlations;
        var cumulativeDifference = 0d;
        for (var lag = 1; lag <= maximumLag; lag++)
        {
            var cross = 0d;
            for (var i = 0; i < frameLength - lag; i++)
                cross += frame[i] * frame[i + lag];

            var leftEnergy = prefixEnergies[frameLength - lag];
            var rightEnergy = totalEnergy - prefixEnergies[lag];

            var difference = leftEnergy + rightEnergy - 2 * cross;
            if (difference < 0)
                difference = 0;
            cumulativeDifference += difference;
            normalizedDifference[lag] = cumulativeDifference <= double.Epsilon
                ? 1
                : difference * lag / cumulativeDifference;

            var energy = Math.Sqrt(leftEnergy * rightEnergy);
            correlations[lag] = energy <= double.Epsilon ? 0 : cross / energy;
        }

        var yinEstimate = SelectYinEstimate(normalizedDifference, sampleRate, minimumLag, maximumLag);
        var correlationEstimate = SelectCorrelationEstimate(correlations, sampleRate, minimumLag, maximumLag);
        return (yinEstimate, correlationEstimate);
    }

    private static double? SelectYinEstimate(
        double[] normalizedDifference,
        double sampleRate,
        int minimumLag,
        int maximumLag)
    {
        var bestLag = -1;
        for (var lag = minimumLag; lag < maximumLag; lag++)
        {
            if (normalizedDifference[lag] >= YinThreshold)
                continue;

            bestLag = lag;
            while (bestLag + 1 < maximumLag
                   && normalizedDifference[bestLag + 1] < normalizedDifference[bestLag])
                bestLag++;
            break;
        }

        if (bestLag < 0)
        {
            bestLag = minimumLag;
            for (var lag = minimumLag + 1; lag <= maximumLag; lag++)
            {
                if (normalizedDifference[lag] < normalizedDifference[bestLag])
                    bestLag = lag;
            }

            if (normalizedDifference[bestLag] > MaximumNormalizedDifference)
                return null;
        }

        var previous = normalizedDifference[Math.Max(1, bestLag - 1)];
        var current = normalizedDifference[bestLag];
        var next = normalizedDifference[Math.Min(maximumLag, bestLag + 1)];
        var curvature = previous - 2 * current + next;
        var adjustment = Math.Abs(curvature) < 1e-12
            ? 0
            : Math.Clamp(0.5 * (previous - next) / curvature, -1, 1);
        var frequency = sampleRate / (bestLag + adjustment);
        return frequency is >= 50 and <= 1000 ? frequency : null;
    }

    private static double? SelectCorrelationEstimate(
        double[] correlations,
        double sampleRate,
        int minimumLag,
        int maximumLag)
    {
        var bestLag = -1;
        var bestCorrelation = 0.45;
        for (var lag = minimumLag + 1; lag < maximumLag; lag++)
        {
            if (correlations[lag] >= bestCorrelation
                && correlations[lag] >= correlations[lag - 1]
                && correlations[lag] >= correlations[lag + 1])
            {
                bestLag = lag;
                bestCorrelation = correlations[lag];
            }
        }

        if (bestLag < 0)
            return null;

        var peakCurvature = correlations[bestLag - 1] - 2 * correlations[bestLag] + correlations[bestLag + 1];
        var adjustment = Math.Abs(peakCurvature) < 1e-12
            ? 0
            : Math.Clamp(0.5 * (correlations[bestLag - 1] - correlations[bestLag + 1]) / peakCurvature, -1, 1);
        var frequency = sampleRate / (bestLag + adjustment);
        return frequency is >= 50 and <= 1000 ? frequency : null;
    }

    private static double[] GetHannWindow(int frameLength)
    {
        if (HannWindows.TryGetValue(frameLength, out var cached))
            return cached;

        var window = new double[frameLength];
        var denominator = Math.Max(1, frameLength - 1);
        for (var i = 0; i < frameLength; i++)
            window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / denominator);

        // フレーム長は選択長で変わるため、キャッシュ件数に上限を設ける。
        // 上限を超えた場合はキャッシュせず、この呼び出し内でのみ使う。
        if (HannWindows.Count < MaximumCachedHannWindows)
            HannWindows.TryAdd(frameLength, window);
        return window;
    }

    /// <summary>フレーム処理で使う作業配列をArrayPoolから借り、呼び出し単位で再利用する。</summary>
    private sealed class FrameBuffers : IDisposable
    {
        public FrameBuffers(int frameLength, int maximumLag)
        {
            Frame = ArrayPool<double>.Shared.Rent(frameLength);
            PrefixEnergies = ArrayPool<double>.Shared.Rent(frameLength + 1);
            NormalizedDifferences = ArrayPool<double>.Shared.Rent(maximumLag + 1);
            Correlations = ArrayPool<double>.Shared.Rent(maximumLag + 1);
        }

        public double[] Frame { get; }
        public double[] PrefixEnergies { get; }
        public double[] NormalizedDifferences { get; }
        public double[] Correlations { get; }

        public void Dispose()
        {
            ArrayPool<double>.Shared.Return(Frame);
            ArrayPool<double>.Shared.Return(PrefixEnergies);
            ArrayPool<double>.Shared.Return(NormalizedDifferences);
            ArrayPool<double>.Shared.Return(Correlations);
        }
    }
}
