using OtoShelf.Audio;
using OtoShelf.Models;
using Xunit.Abstractions;

namespace OtoShelf.Tests;

public sealed class RealAudioValidationTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "RealAudio")]
    public void ValidatesOptionalNativeAudioBoundariesPitchAndExport()
    {
        var jsonPath = Environment.GetEnvironmentVariable("ONSO_REAL_NATIVE_JSON");
        if (string.IsNullOrWhiteSpace(jsonPath))
        {
            output.WriteLine("Opt-in: set ONSO_REAL_NATIVE_JSON to a local native project JSON.");
            return;
        }

        var project = NativeProjectImporter.Import(jsonPath);
        Assert.NotEmpty(project.AudioSources);
        var source = project.AudioSources[0];
        if (!File.Exists(source.ResolvedPath))
        {
            output.WriteLine($"ImportOnly: audioMissing=true; sources={project.AudioSources.Count}; entries={project.Phonemes.Count}");
            Assert.NotEmpty(project.Phonemes);
            return;
        }

        var wave = WaveFile.Load(source.ResolvedPath);
        var sourceEntries = project.Phonemes
            .Where(entry => string.Equals(entry.SourceAudioPath, source.ResolvedPath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var pitchContour = PitchEstimator.EstimatePitchContour(wave);
        Assert.NotEmpty(pitchContour);
        Assert.All(pitchContour, point =>
        {
            Assert.InRange(point.TimeSeconds, 0, wave.DurationSeconds);
            Assert.InRange(point.FrequencyHz, 50, 1000);
        });

        var boundaryValid = sourceEntries.Count(entry =>
            double.IsFinite(entry.StartSeconds)
            && double.IsFinite(entry.EndSeconds)
            && entry.StartSeconds >= 0
            && entry.StartSeconds < entry.EndSeconds
            && entry.EndSeconds <= wave.DurationSeconds + 1d / wave.SampleRate);
        Assert.Equal(sourceEntries.Count, boundaryValid);

        var pitchErrors = sourceEntries
            .Where(entry => entry.NativeMidicent is >= 1000 and <= 12700 && entry.DurationSeconds >= 0.08)
            .Select(entry =>
            {
                var estimate = PitchEstimator.EstimatePitchHz(wave, entry.StartSeconds, entry.EndSeconds);
                if (estimate is null)
                    return (double?)null;
                var estimatedMidi = 69 + 12 * Math.Log2(estimate.Value / 440d);
                return Math.Abs(estimatedMidi * 100 - entry.NativeMidicent!.Value);
            })
            .Where(error => error.HasValue)
            .Select(error => error!.Value)
            .Order()
            .ToList();
        Assert.NotEmpty(pitchErrors);

        var contexts = JapaneseMoraParser.CreateContexts(JapaneseMoraParser.Parse(project.Lyrics));
        var moraCandidates = contexts.Count(context => PhonemeCandidateFinder.Find(project.Phonemes, context).Count > 0);
        output.WriteLine($"Entries={sourceEntries.Count}; validBoundaries={boundaryValid}; pitchEstimates={pitchErrors.Count}; pitchContourFrames={pitchContour.Count}; moraCandidates={moraCandidates}/{contexts.Count}");
        if (pitchErrors.Count > 0)
        {
            output.WriteLine($"MedianPitchErrorCents={pitchErrors[pitchErrors.Count / 2]:0.0}; within50Cents={pitchErrors.Count(error => error <= 50)}");
        }

        var exportEntry = sourceEntries.FirstOrDefault(entry =>
            entry.DurationSeconds >= 0.05
            && entry.StartSeconds >= 0
            && entry.EndSeconds <= wave.DurationSeconds);
        Assert.NotNull(exportEntry);
        var outputDirectory = Path.Combine(Path.GetTempPath(), $"onsoDB-real-audio-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outputDirectory);
        var exportPath = Path.Combine(outputDirectory, "range.wav");
        try
        {
            AudioRangeExporter.ExportPcm16(
                source.ResolvedPath,
                exportPath,
                exportEntry!.StartSeconds,
                exportEntry.EndSeconds);
            var exported = WaveFile.Load(exportPath);
            var expectedDuration = exportEntry.DurationSeconds;
            Assert.InRange(Math.Abs(exported.DurationSeconds - expectedDuration), 0, 1d / wave.SampleRate);
            output.WriteLine("Real source range exported and frame duration verified.");
        }
        finally
        {
            if (Directory.Exists(outputDirectory))
                Directory.Delete(outputDirectory, recursive: true);
        }
    }
}
