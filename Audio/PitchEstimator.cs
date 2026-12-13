namespace OnsoDb.Audio;

public sealed record PitchPoint(double TimeSeconds, double FrequencyHz);

public static class PitchEstimator
{
    private const int MaximumFrames = 8;
    private const int MaximumContourPoints = 2400;
    private const double YinThreshold = 0.10;
    private const double MaximumNormalizedDifference = 0.45;

    public static double? EstimatePitchHz(WaveFile wave, double startSeconds, double endSeconds)
    {
        ArgumentNullException.ThrowIfNull(wave);
        if (!double.IsFinite(startSeconds) || !double.IsFinite(endSeconds) || startSeconds < 0 || endSeconds <= startSeconds)
            return null;

        var firstSourceSample = Math.Clamp((int)(startSeconds * wave.SampleRate), 0, wave.Samples.Length);
        var lastSourceSample = Math.Clamp((int)(endSeconds * wave.SampleRate), firstSourceSample, wave.Samples.Length);
        var stride = Math.Max(1, (int)Math.Ceiling(wave.SampleRate / 48000d));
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
        foreach (var frameStart in frameStarts)
        {
            var yinEstimate = EstimateFrameYin(
                wave.Samples,
                firstSourceSample,
                frameStart,
                stride,
                frameLength,
                pitchSampleRate,
                minimumLag,
                maximumLag);
            if (yinEstimate.HasValue)
                yinEstimates.Add(yinEstimate.Value);

            var correlationEstimate = EstimateFrameAutocorrelation(
                wave.Samples,
                firstSourceSample,
                frameStart,
                stride,
                frameLength,
                pitchSampleRate,
                minimumLag,
                maximumLag);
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
        for (var frameStart = 0; frameStart <= lastStart; frameStart += hopLength)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var yinEstimate = EstimateFrameYin(
                wave.Samples, 0, frameStart, stride, frameLength, pitchSampleRate, minimumLag, maximumLag);
            var correlationEstimate = EstimateFrameAutocorrelation(
                wave.Samples, 0, frameStart, stride, frameLength, pitchSampleRate, minimumLag, maximumLag);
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

    private static double? EstimateFrameYin(
        float[] samples,
        int firstSourceSample,
        int frameStart,
        int stride,
        int frameLength,
        double sampleRate,
        int minimumLag,
        int maximumLag)
    {
        var mean = 0d;
        for (var i = 0; i < frameLength; i++)
            mean += samples[firstSourceSample + (frameStart + i) * stride];
        mean /= frameLength;

        var frame = new double[frameLength];
        var frameEnergy = 0d;
        for (var i = 0; i < frameLength; i++)
        {
            frame[i] = samples[firstSourceSample + (frameStart + i) * stride] - mean;
            frameEnergy += frame[i] * frame[i];
        }
        if (frameEnergy <= double.Epsilon)
            return null;

        var normalizedDifference = new double[maximumLag + 1];
        var cumulativeDifference = 0d;
        for (var lag = 1; lag <= maximumLag; lag++)
        {
            var difference = 0d;
            for (var i = 0; i < frameLength - lag; i++)
            {
                var delta = frame[i] - frame[i + lag];
                difference += delta * delta;
            }

            cumulativeDifference += difference;
            normalizedDifference[lag] = cumulativeDifference <= double.Epsilon
                ? 1
                : difference * lag / cumulativeDifference;
        }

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

    private static double? EstimateFrameAutocorrelation(
        float[] samples,
        int firstSourceSample,
        int frameStart,
        int stride,
        int frameLength,
        double sampleRate,
        int minimumLag,
        int maximumLag)
    {
        var mean = 0d;
        for (var i = 0; i < frameLength; i++)
            mean += samples[firstSourceSample + (frameStart + i) * stride];
        mean /= frameLength;

        var frame = new double[frameLength];
        var denominator = Math.Max(1, frameLength - 1);
        for (var i = 0; i < frameLength; i++)
        {
            var window = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / denominator);
            frame[i] = (samples[firstSourceSample + (frameStart + i) * stride] - mean) * window;
        }

        var correlations = new double[maximumLag + 1];
        for (var lag = minimumLag; lag <= maximumLag; lag++)
        {
            double cross = 0;
            double leftEnergy = 0;
            double rightEnergy = 0;
            for (var i = 0; i < frameLength - lag; i++)
            {
                var left = frame[i];
                var right = frame[i + lag];
                cross += left * right;
                leftEnergy += left * left;
                rightEnergy += right * right;
            }

            var energy = Math.Sqrt(leftEnergy * rightEnergy);
            correlations[lag] = energy <= double.Epsilon ? 0 : cross / energy;
        }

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
}
