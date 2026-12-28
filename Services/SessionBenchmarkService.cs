using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>One measured window: what the game actually did over a fixed number of seconds.</summary>
public sealed record BenchmarkWindow(int Frames, double AverageFps, double OnePercentLowFps, double WorstFrameMs, double Seconds);

/// <summary>
/// The before-and-after the rest of the app has no right to claim without: the same game,
/// measured twice, once with the session's changes off and once with them on.
///
/// It reports the numbers, the size of the sample behind them, and whether the difference is
/// bigger than the noise - and it says "no measurable difference" in the same typeface as a win
/// when that is the answer. Nothing is extrapolated and no percentage is invented.
/// </summary>
public sealed class SessionBenchmarkService
{
    public const int WindowSeconds = 60;

    private readonly FrameCaptureService frames;

    public SessionBenchmarkService(FrameCaptureService frames) => this.frames = frames;

    public BenchmarkWindow? Baseline { get; private set; }
    public BenchmarkWindow? After { get; private set; }
    public BenchmarkResult? Result { get; private set; }

    /// <summary>Runs one window on the given target and returns what the game did in it.</summary>
    public BenchmarkWindow Measure(int? processId, string? processName, CancellationToken token)
    {
        var started = DateTime.UtcNow;
        if (!frames.Start(processId, processName, out var errorKey, out var errorArgs))
            throw new InvalidOperationException(Core.Loc.Format(errorKey ?? nameof(Core.S.CaptureFailed), errorArgs));

        try
        {
            while ((DateTime.UtcNow - started).TotalSeconds < WindowSeconds)
            {
                token.ThrowIfCancellationRequested();
                Thread.Sleep(250);
            }

            var stats = frames.Snapshot().Frames;
            // The window average is every frame in the window divided by the time it took. stats.Fps
            // is the last-second rate, and printing that as the average let one second of a minute
            // stand in for the whole minute.
            var average = stats.AverageFrameTimeMs > 0 ? 1000.0 / stats.AverageFrameTimeMs : 0;
            return new BenchmarkWindow(
                stats.FrameCount,
                average,
                stats.OnePercentLowFps,
                stats.WorstFrameTimeMs,
                (DateTime.UtcNow - started).TotalSeconds);
        }
        finally
        {
            frames.Stop();
        }
    }

    /// <summary>
    /// The honest comparison. A difference counts only when it is bigger than 2.5% of the
    /// baseline, which is roughly the run-to-run spread of two one-minute windows on the same
    /// machine; below that the app says there is no measurable difference.
    /// </summary>
    public BenchmarkResult Compare(BenchmarkWindow baseline, BenchmarkWindow after)
    {
        var fpsDelta = after.AverageFps - baseline.AverageFps;
        var lowDelta = after.OnePercentLowFps - baseline.OnePercentLowFps;
        var worstGain = baseline.WorstFrameMs - after.WorstFrameMs;
        // A fixed 1 FPS floor is a 60 FPS assumption: it is noise at 240 FPS and 3% at 30.
        // The threshold is a share of the baseline, so it means the same thing at any frame rate.
        var threshold = baseline.AverageFps * 0.025;
        var meaningful = Math.Abs(fpsDelta) >= threshold;
        Result = new BenchmarkResult(baseline, after, fpsDelta, lowDelta, worstGain, meaningful);
        Baseline = baseline;
        After = after;
        return Result;
    }
}

public sealed record BenchmarkResult(
    BenchmarkWindow Baseline,
    BenchmarkWindow After,
    double FpsDelta,
    double OnePercentLowDelta,
    double WorstFrameGainMs,
    bool Meaningful);
