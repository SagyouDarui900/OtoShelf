using System.Buffers;
using System.Collections.Concurrent;

namespace OtoShelf.Audio;

public sealed record PitchPoint(double TimeSeconds, double FrequencyHz);

public static class PitchEstimator
{
    private const int MaximumFrames = 8;
    private const int MaximumContourPoints = 2400;
    private const double YinThreshold = 0.10;
    private const double MaximumNormalizedDifference = 0.45;
    private const int MaximumCachedHannWindows = 64;

    // F0の探索上限。従来は1000Hzで、1000Hz付近の推定値が上限を超えて
    // 棄却され、自己相関のサブマルチプル（1/2・1/3）へ落ちる誤りがあったため1200Hzへ広げる。
    private const double MaximumFrequencyHz = 1200.0;
    // 推定値の受理上限。探索上限ちょうどの信号でも補間誤差でわずかに超えるため、
    // 50セント（テスト許容誤差と同じ幅）まで受理する。
    private const double MaximumAcceptedFrequencyHz = MaximumFrequencyHz * 1.029302236643492; // 1200 * 2^(50/1200)
    private const double MinimumFrequencyHz = 50.0;
    // 自己相関ピークのうち、最大ピーク（頂点補間値）からこの幅以内にある
    // 最も小さいラグを選ぶ。等しいピークが周期の倍数に並ぶため、最大値そのものを
    // 選ぶと大きいラグ（低い周波数）へ寄る。
    private const double CorrelationPeakTolerance = 0.02;
    // サブハーモニック確認: 2τ側の分数ラグ相関がτ側よりこの幅以上良い場合だけ
    // 低い方（2τ）へ切り替える。半分化（τ側へ戻す）も同じ幅で対称に判定する。
    // 基本波が第2倍音の1/20程度でも相関差は約0.019になるため、幅は0.01とする。
    private const double SubharmonicCorrelationMargin = 0.01;
    private const double MinimumSubharmonicCorrelation = 0.90;
    private const double MinimumHalfLagCorrelation = 0.85;
    // 半分化を許す条件: 半分ラグのCMND頂点値がYIN閾値以下で、整数ラグのCMNDも
    // この値以下であること（分数周期で整数ラグの値が膨らむ場合の許容）。
    private const double MaximumHalfLagRawDifference = 0.25;

    private static readonly ConcurrentDictionary<int, double[]> HannWindows = new();

    /// <summary>単区間の音程を推定する。キャンセルには対応しない呼び出し用の互換オーバーロード。</summary>
    public static double? EstimatePitchHz(WaveFile wave, double startSeconds, double endSeconds) =>
        EstimatePitchHz(wave, startSeconds, endSeconds, CancellationToken.None);

    public static double? EstimatePitchHz(WaveFile wave, double startSeconds, double endSeconds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wave);
        if (!double.IsFinite(startSeconds) || !double.IsFinite(endSeconds) || startSeconds < 0 || endSeconds <= startSeconds)
            return null;

        var firstSourceSample = Math.Clamp((int)(startSeconds * wave.SampleRate), 0, wave.Samples.Length);
        var lastSourceSample = Math.Clamp((int)(endSeconds * wave.SampleRate), firstSourceSample, wave.Samples.Length);
        // 16kHz程度へ間引く。F0の上限1200Hzに対して十分な分解能を保ちつつ、
        // フレーム長とラグ数がともに約1/3になるため内側ループは約1/9になる。
        var stride = Math.Max(1, (int)Math.Ceiling(wave.SampleRate / 16000d));
        var pitchSampleRate = wave.SampleRate / (double)stride;
        var availableSamples = (lastSourceSample - firstSourceSample) / stride;
        var frameLength = Math.Min(availableSamples, (int)(pitchSampleRate / 10));
        if (frameLength < pitchSampleRate / 50)
            return null;

        var minimumLag = Math.Max(1, (int)(pitchSampleRate / MaximumFrequencyHz));
        var maximumLag = Math.Min((int)(pitchSampleRate / MinimumFrequencyHz), frameLength / 2);
        if (maximumLag <= minimumLag)
            return null;

        var frameStarts = SelectFrameStarts(availableSamples, frameLength);
        var estimates = new List<double>(frameStarts.Count);
        using var buffers = new FrameBuffers(frameLength, maximumLag);
        foreach (var frameStart in frameStarts)
        {
            // フレームは最大8件のため、フレーム単位での確認で十分に早く止まる。
            // 1フレーム内の EstimateFrame は同期処理のため、途中でのキャンセルは次のフレーム境界まで待つ。
            cancellationToken.ThrowIfCancellationRequested();
            var estimate = EstimateFrame(
                wave.Samples,
                firstSourceSample,
                frameStart,
                stride,
                frameLength,
                pitchSampleRate,
                minimumLag,
                maximumLag,
                buffers);
            if (estimate.HasValue)
                estimates.Add(estimate.Value);
        }

        return Median(estimates);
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

        var minimumLag = Math.Max(1, (int)(pitchSampleRate / MaximumFrequencyHz));
        var maximumLag = Math.Min((int)(pitchSampleRate / MinimumFrequencyHz), frameLength / 2);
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
            var frequency = EstimateFrame(
                wave.Samples, 0, frameStart, stride, frameLength, pitchSampleRate, minimumLag, maximumLag, buffers);
            if (frequency.HasValue)
                points.Add(new PitchPoint((frameStart + frameLength / 2d) / pitchSampleRate, frequency.Value));
        }

        return SmoothContourOutliers(points);
    }

    /// <summary>
    /// 隣接フレーム（150ms以内）が連続している区間で、孤立した1フレームの
    /// オクターブ跳び・ノイズを3点中央値フィルタで抑止する。
    /// 無声区間をまたぐ点や先頭・末尾の点はそのまま保持する。
    /// </summary>
    internal static IReadOnlyList<PitchPoint> SmoothContourOutliers(IReadOnlyList<PitchPoint> rawPoints)
    {
        if (rawPoints.Count < 3)
            return rawPoints;

        const double maxNeighborGapSeconds = 0.15;
        var smoothed = new List<PitchPoint>(rawPoints.Count) { rawPoints[0] };
        for (var i = 1; i < rawPoints.Count - 1; i++)
        {
            var prev = rawPoints[i - 1];
            var current = rawPoints[i];
            var next = rawPoints[i + 1];
            if (current.TimeSeconds - prev.TimeSeconds <= maxNeighborGapSeconds
                && next.TimeSeconds - current.TimeSeconds <= maxNeighborGapSeconds)
            {
                var medianHz = MedianOfThree(prev.FrequencyHz, current.FrequencyHz, next.FrequencyHz);
                smoothed.Add(current with { FrequencyHz = medianHz });
            }
            else
            {
                smoothed.Add(current);
            }
        }

        smoothed.Add(rawPoints[^1]);
        return smoothed;
    }

    private static double MedianOfThree(double a, double b, double c)
    {
        if (a > b) (a, b) = (b, a);
        if (b > c) (b, c) = (c, b);
        if (a > b) (a, b) = (b, a);
        return b;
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
    /// 1フレーム分の推定を1回の走査で求める。
    /// Hann窓を掛けたフレームについてラグごとの積和 cross(τ) を計算し、
    /// 二乗和の累積（prefix）から E_left(τ)、E_right(τ) を得る。
    /// YINの差分関数は恒等式 d(τ) = E_left(τ) + E_right(τ) − 2·cross(τ) で導出し、
    /// 自己相関係数は cross(τ) / sqrt(E_left(τ)·E_right(τ)) とする。
    ///
    /// ラグ選択は次の順序で行う（オクターブ誤りの対策）。
    /// 1. YIN候補（CMNDが閾値を下回る最初の谷）と自己相関候補（最大ピークに近い
    ///    最も小さいラグのピーク）を求め、小さい方を初期ラグとする。
    /// 2. 半分化: 初期ラグの半分の近傍にCMNDの谷があり、窓なしフレームの
    ///    分数ラグ相関が初期ラグ側と同等以上なら、真の周期は半分側として戻す。
    ///    分数周期では整数ラグのCMNDが閾値を超え、YINが2τへ落ちる場合の救済である。
    /// 3. サブハーモニック確認: 2τ側の分数ラグ相関がτ側より十分良い場合だけ
    ///    低い方（2τ）へ切り替える。第2倍音が強い信号でτ/2へ寄る誤りの救済である。
    /// 分数ラグ相関は窓なしフレームを低域通過させて評価する。窓付きでは
    /// 大きいラグほど窓形状のずれで相関が下がり、τと2τの比較が小さいラグへ偏る。
    /// 低域通過は、ナイキスト付近の高調波に対する分数補間誤差と
    /// 量子化・クリッピングによる折り返し成分の影響を抑えるためである。
    /// </summary>
    private static double? EstimateFrame(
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
        var rawFrame = buffers.RawFrame;
        var lowpassFrame = buffers.LowpassFrame;
        var prefixEnergies = buffers.PrefixEnergies;
        var lowpassPrefixEnergies = buffers.LowpassPrefixEnergies;
        prefixEnergies[0] = 0;
        for (var i = 0; i < frameLength; i++)
        {
            var raw = samples[firstSourceSample + (frameStart + i) * stride] - mean;
            rawFrame[i] = raw;
            frame[i] = raw * window[i];
            prefixEnergies[i + 1] = prefixEnergies[i] + frame[i] * frame[i];
        }

        // 分数ラグ相関用の低域通過フレーム。二項係数 [1,4,6,4,1]/16 の
        // 5タップフィルタで、ナイキスト周波数で応答が0になる。
        lowpassPrefixEnergies[0] = 0;
        for (var i = 0; i < frameLength; i++)
        {
            var lowpassed = (RawAt(rawFrame, frameLength, i - 2)
                + 4 * RawAt(rawFrame, frameLength, i - 1)
                + 6 * rawFrame[i]
                + 4 * RawAt(rawFrame, frameLength, i + 1)
                + RawAt(rawFrame, frameLength, i + 2)) / 16.0;
            lowpassFrame[i] = lowpassed;
            lowpassPrefixEnergies[i + 1] = lowpassPrefixEnergies[i] + lowpassed * lowpassed;
        }

        var totalEnergy = prefixEnergies[frameLength];
        if (!double.IsFinite(totalEnergy) || totalEnergy <= double.Epsilon)
            return null;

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

        var yinLag = SelectYinLag(normalizedDifference, minimumLag, maximumLag);
        var correlationLag = SelectCorrelationLag(correlations, minimumLag, maximumLag);
        if (yinLag is null && correlationLag is null)
            return null;

        var selectedLag = Math.Min(yinLag ?? int.MaxValue, correlationLag ?? int.MaxValue);

        // 半分化: 選択ラグが真の周期の2倍になっている場合に戻す。
        for (var iteration = 0; iteration < 3; iteration++)
        {
            var halfLag = FindLocalDifferenceMinimum(normalizedDifference, selectedLag / 2.0, minimumLag, maximumLag);
            if (halfLag is null || halfLag.Value >= selectedLag)
                break;

            var (halfVertexValue, halfVertexLag) = DifferenceVertex(normalizedDifference, halfLag.Value, maximumLag);
            var (_, currentVertexLag) = DifferenceVertex(normalizedDifference, selectedLag, maximumLag);
            var halfCorrelation = FractionalCorrelation(lowpassFrame, lowpassPrefixEnergies, frameLength, halfVertexLag);
            var currentCorrelation = FractionalCorrelation(lowpassFrame, lowpassPrefixEnergies, frameLength, currentVertexLag);
            // 頂点ラグが最小ラグ未満（探索上限を超える周波数）の場合は半分化しない。
            if (halfVertexLag >= minimumLag
                && halfVertexValue <= YinThreshold
                && normalizedDifference[halfLag.Value] <= MaximumHalfLagRawDifference
                && halfCorrelation >= MinimumHalfLagCorrelation
                && halfCorrelation >= currentCorrelation - SubharmonicCorrelationMargin)
            {
                selectedLag = halfLag.Value;
            }
            else
            {
                break;
            }
        }

        // サブハーモニック確認: 2τ側が十分良い場合だけ低い方へ切り替える。
        for (var iteration = 0; iteration < 3; iteration++)
        {
            var doubleLag = FindLocalDifferenceMinimum(normalizedDifference, selectedLag * 2.0, minimumLag, maximumLag);
            if (doubleLag is null || doubleLag.Value <= selectedLag)
                break;

            var (_, doubleVertexLag) = DifferenceVertex(normalizedDifference, doubleLag.Value, maximumLag);
            var (_, currentVertexLag) = DifferenceVertex(normalizedDifference, selectedLag, maximumLag);
            var doubleCorrelation = FractionalCorrelation(lowpassFrame, lowpassPrefixEnergies, frameLength, doubleVertexLag);
            var currentCorrelation = FractionalCorrelation(lowpassFrame, lowpassPrefixEnergies, frameLength, currentVertexLag);
            if (doubleCorrelation >= MinimumSubharmonicCorrelation
                && doubleCorrelation >= currentCorrelation + SubharmonicCorrelationMargin)
            {
                selectedLag = doubleLag.Value;
            }
            else
            {
                break;
            }
        }

        // 最終周波数: 自己相関のピーク上ならその放物線補間、そうでなければCMNDの放物線補間を使う。
        double interpolatedLag;
        if (correlations[selectedLag] >= 0.45
            && correlations[selectedLag] >= correlations[Math.Max(1, selectedLag - 1)]
            && correlations[selectedLag] >= correlations[Math.Min(maximumLag, selectedLag + 1)])
        {
            (_, interpolatedLag) = CorrelationVertex(correlations, selectedLag, maximumLag);
        }
        else
        {
            (_, interpolatedLag) = DifferenceVertex(normalizedDifference, selectedLag, maximumLag);
        }

        if (interpolatedLag <= 0)
            return null;
        var frequency = sampleRate / interpolatedLag;
        return frequency is >= MinimumFrequencyHz and <= MaximumAcceptedFrequencyHz ? frequency : null;
    }

    private static int? SelectYinLag(double[] normalizedDifference, int minimumLag, int maximumLag)
    {
        for (var lag = minimumLag; lag < maximumLag; lag++)
        {
            if (normalizedDifference[lag] >= YinThreshold)
                continue;

            var bestLag = lag;
            while (bestLag + 1 < maximumLag
                   && normalizedDifference[bestLag + 1] < normalizedDifference[bestLag])
                bestLag++;
            return bestLag;
        }

        var fallbackLag = minimumLag;
        for (var lag = minimumLag + 1; lag <= maximumLag; lag++)
        {
            if (normalizedDifference[lag] < normalizedDifference[fallbackLag])
                fallbackLag = lag;
        }

        return normalizedDifference[fallbackLag] > MaximumNormalizedDifference ? null : fallbackLag;
    }

    private static int? SelectCorrelationLag(double[] correlations, int minimumLag, int maximumLag)
    {
        // 周期の倍数に等しいピークが並ぶため、最大ピークそのものではなく、
        // 最大ピーク（頂点補間値）に近い最も小さいラグのピークを選ぶ。
        var maximumVertex = double.NegativeInfinity;
        for (var lag = Math.Max(2, minimumLag); lag < maximumLag; lag++)
        {
            if (!IsCorrelationPeak(correlations, lag))
                continue;
            var (vertexValue, _) = CorrelationVertex(correlations, lag, maximumLag);
            if (vertexValue > maximumVertex)
                maximumVertex = vertexValue;
        }

        if (double.IsNegativeInfinity(maximumVertex))
            return null;

        for (var lag = Math.Max(2, minimumLag); lag < maximumLag; lag++)
        {
            if (!IsCorrelationPeak(correlations, lag))
                continue;
            var (vertexValue, _) = CorrelationVertex(correlations, lag, maximumLag);
            if (vertexValue >= maximumVertex - CorrelationPeakTolerance)
                return lag;
        }

        return null;
    }

    private static bool IsCorrelationPeak(double[] correlations, int lag) =>
        correlations[lag] >= 0.45
        && correlations[lag] >= correlations[lag - 1]
        && correlations[lag] >= correlations[lag + 1];

    private static int? FindLocalDifferenceMinimum(
        double[] normalizedDifference,
        double targetLag,
        int minimumLag,
        int maximumLag)
    {
        var radius = Math.Max(2, (int)Math.Round(targetLag / 6.0));
        var low = Math.Max(minimumLag, (int)Math.Floor(targetLag) - radius);
        var high = Math.Min(maximumLag, (int)Math.Ceiling(targetLag) + radius);
        if (low > high)
            return null;

        var bestLag = low;
        for (var lag = low + 1; lag <= high; lag++)
        {
            if (normalizedDifference[lag] < normalizedDifference[bestLag])
                bestLag = lag;
        }

        return bestLag;
    }

    /// <summary>CMNDの谷に対する放物線補間。頂点値（0以上に丸める）と頂点ラグを返す。</summary>
    private static (double Value, double Lag) DifferenceVertex(double[] normalizedDifference, int lag, int maximumLag)
    {
        var previous = normalizedDifference[Math.Max(1, lag - 1)];
        var current = normalizedDifference[lag];
        var next = normalizedDifference[Math.Min(maximumLag, lag + 1)];
        var curvature = previous - 2 * current + next;
        if (curvature <= 1e-12)
            return (current, lag);
        var adjustment = Math.Clamp(0.5 * (previous - next) / curvature, -1, 1);
        var vertexValue = Math.Max(0, current - (previous - next) * (previous - next) / (8 * curvature));
        return (vertexValue, lag + adjustment);
    }

    /// <summary>自己相関のピークに対する放物線補間。頂点値（1以下に丸める）と頂点ラグを返す。</summary>
    private static (double Value, double Lag) CorrelationVertex(double[] correlations, int lag, int maximumLag)
    {
        var previous = correlations[Math.Max(1, lag - 1)];
        var current = correlations[lag];
        var next = correlations[Math.Min(maximumLag, lag + 1)];
        var curvature = previous - 2 * current + next;
        if (curvature >= -1e-12)
            return (current, lag);
        var adjustment = Math.Clamp(0.5 * (previous - next) / curvature, -1, 1);
        var vertexValue = Math.Min(1, current - (previous - next) * (previous - next) / (8 * curvature));
        return (vertexValue, lag + adjustment);
    }

    /// <summary>
    /// 低域通過フレームに対する分数ラグの正規化相関。分数位置のサンプルは
    /// Catmull-Rom 3次補間で求める。線形補間では分数部の大きさで誤差が変わり、
    /// τと2τの比較が分数部の小さい側へ偏るためである。
    /// </summary>
    private static double FractionalCorrelation(
        double[] lowpassFrame,
        double[] lowpassPrefixEnergies,
        int frameLength,
        double fractionalLag)
    {
        var floorLag = (int)Math.Floor(fractionalLag);
        if (floorLag < 1 || floorLag >= frameLength - 2)
            return 0;

        var cross = 0d;
        var rightEnergy = 0d;
        var count = frameLength - floorLag - 2;
        for (var i = 0; i < count; i++)
        {
            var value = CubicSample(lowpassFrame, frameLength, i + fractionalLag);
            cross += lowpassFrame[i] * value;
            rightEnergy += value * value;
        }

        var leftEnergy = lowpassPrefixEnergies[count];
        var energy = Math.Sqrt(leftEnergy * rightEnergy);
        return energy <= double.Epsilon ? 0 : cross / energy;
    }

    private static double RawAt(double[] frame, int frameLength, int index) =>
        frame[Math.Clamp(index, 0, frameLength - 1)];

    private static double CubicSample(double[] frame, int frameLength, double position)
    {
        var index = (int)Math.Floor(position);
        var t = position - index;
        var p0 = frame[Math.Clamp(index - 1, 0, frameLength - 1)];
        var p1 = frame[Math.Clamp(index, 0, frameLength - 1)];
        var p2 = frame[Math.Clamp(index + 1, 0, frameLength - 1)];
        var p3 = frame[Math.Clamp(index + 2, 0, frameLength - 1)];
        return 0.5 * ((2 * p1)
            + (-p0 + p2) * t
            + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t
            + (-p0 + 3 * p1 - 3 * p2 + p3) * t * t * t);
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
            RawFrame = ArrayPool<double>.Shared.Rent(frameLength);
            LowpassFrame = ArrayPool<double>.Shared.Rent(frameLength);
            PrefixEnergies = ArrayPool<double>.Shared.Rent(frameLength + 1);
            LowpassPrefixEnergies = ArrayPool<double>.Shared.Rent(frameLength + 1);
            NormalizedDifferences = ArrayPool<double>.Shared.Rent(maximumLag + 1);
            Correlations = ArrayPool<double>.Shared.Rent(maximumLag + 1);
        }

        public double[] Frame { get; }
        public double[] RawFrame { get; }
        public double[] LowpassFrame { get; }
        public double[] PrefixEnergies { get; }
        public double[] LowpassPrefixEnergies { get; }
        public double[] NormalizedDifferences { get; }
        public double[] Correlations { get; }

        public void Dispose()
        {
            ArrayPool<double>.Shared.Return(Frame);
            ArrayPool<double>.Shared.Return(RawFrame);
            ArrayPool<double>.Shared.Return(LowpassFrame);
            ArrayPool<double>.Shared.Return(PrefixEnergies);
            ArrayPool<double>.Shared.Return(LowpassPrefixEnergies);
            ArrayPool<double>.Shared.Return(NormalizedDifferences);
            ArrayPool<double>.Shared.Return(Correlations);
        }
    }
}
