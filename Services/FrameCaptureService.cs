using System.Diagnostics;
using System.Globalization;
using GameLagDoctor.Core;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// Runs the bundled PresentMon console application and turns its frame stream into numbers.
///
/// Two things about PresentMon 2.6.1 shape this class, both checked against its own source at
/// the pinned tag rather than assumed:
/// 1. It writes CSV rows with fwprintf and only flushes the header, so rows reach us in buffer
///    sized bursts (about 4 KB, roughly a third of a second of frames). A live rate therefore
///    has to be computed from the frame timestamps PresentMon reports, not from arrival times.
/// 2. MsBetweenPresents is the time since the previous present, so a running sum of it is a
///    reliable frame clock even if the CSV's own time column is missing.
/// </summary>
public sealed class FrameCaptureService : IDisposable
{
    /// <summary>Distinct session name so a stale capture from a crash can be stopped, and so we never fight another tool's session.</summary>
    private const string SessionName = "GameLagDoctor";

    private const int ChartPoints = 960;
    private const double LiveWindowMs = 1000;
    private static readonly TimeSpan PercentileInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan GpuInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan AttachTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NoFramesWarning = TimeSpan.FromSeconds(4);

    /// <summary>Time constant of the short average on the headline rate.</summary>
    private const double SmoothingMs = 250;

    /// <summary>Frametimes are counted into 0.05 ms buckets for the session percentiles.</summary>
    private const double HistogramBucketMs = 0.05;
    private const int HistogramBuckets = 4000;

    private readonly object gate = new();
    private readonly IProcessRunner runner;
    private readonly SystemMetricsService metrics;
    private readonly GpuEngineCounter gpu = new();
    private readonly Dictionary<string, AppSamples> samplesByApp = new(StringComparer.OrdinalIgnoreCase);

    private Process? presentMon;
    private CaptureState state = CaptureState.Idle;
    private string? statusKey;
    private object?[] statusArgs = Array.Empty<object?>();
    private string? application;
    private int applicationProcessId;
    private int targetProcessId;
    private bool targeted;
    private string? lastErrorLine;
    private DateTime startedAt = DateTime.MinValue;

    private int applicationColumn = -1, processColumn = -1, frameTimeColumn = -1;
    private bool headerRead;

    private FrameStats cachedStats = FrameStats.Empty;
    private DateTime statsComputedAt = DateTime.MinValue;
    private double sessionOnePercentFps, sessionPointOnePercentFps, sessionAverageMs, sessionWorstMs;
    private double smoothedFps;
    private DateTime smoothedAt = DateTime.MinValue;
    private double? cachedGpu;
    private DateTime gpuSampledAt = DateTime.MinValue;

    public FrameCaptureService(IProcessRunner runner, SystemMetricsService metrics)
    {
        this.runner = runner;
        this.metrics = metrics;
    }

    public bool IsCapturing
    {
        get { lock (gate) return state is CaptureState.Starting or CaptureState.WaitingForFrames or CaptureState.Capturing; }
    }

    public bool GpuAvailable => gpu.IsAvailable;

    /// <summary>Puts a start failure where the Live Monitor reads its status, so it survives the next refresh.</summary>
    public void ReportStartFailure(string key, object?[] args)
    {
        lock (gate)
        {
            state = CaptureState.Failed;
            statusKey = key;
            statusArgs = args;
        }
    }

    /// <summary>Starts PresentMon. Returns false with a message key when it could not start.</summary>
    public bool Start(int? processId, string? processName, out string? errorKey, out object?[] errorArgs)
    {
        errorKey = null;
        errorArgs = Array.Empty<object?>();
        Stop();

        var executable = Path.Combine(AppContext.BaseDirectory, "PresentMon.exe");
        if (!File.Exists(executable))
        {
            errorKey = nameof(S.PresentMonMissing);
            return false;
        }
        if (!AuthenticodeVerifier.IsTrusted(executable, out var signature))
        {
            errorKey = nameof(S.PresentMonUntrusted);
            errorArgs = new object?[] { signature };
            return false;
        }

        var arguments = "--output_stdout --no_console_stats --exclude_dropped --stop_existing_session --session_name " + SessionName;
        if (processId is int pid) arguments = "--process_id " + pid + " --terminate_on_proc_exit " + arguments;

        try
        {
            Directory.CreateDirectory(CaptureFolder);
            var process = new Process
            {
                StartInfo = new ProcessStartInfo(executable, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8,
                    WorkingDirectory = CaptureFolder
                },
                EnableRaisingEvents = true
            };
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) OnLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) OnErrorLine(e.Data!); };
            process.Exited += (_, _) => OnExited(process);
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            lock (gate)
            {
                presentMon = process;
                targetProcessId = processId ?? 0;
                targeted = processId.HasValue;
                application = processName;
                applicationProcessId = processId ?? 0;
                state = CaptureState.Starting;
                statusKey = null;
                statusArgs = Array.Empty<object?>();
                lastErrorLine = null;
                startedAt = DateTime.UtcNow;
                samplesByApp.Clear();
                cachedStats = FrameStats.Empty;
                statsComputedAt = DateTime.MinValue;
                sessionOnePercentFps = sessionPointOnePercentFps = sessionAverageMs = sessionWorstMs = 0;
                smoothedFps = 0;
                smoothedAt = DateTime.MinValue;
                headerRead = false;
                applicationColumn = processColumn = frameTimeColumn = -1;
            }
            return true;
        }
        catch (Exception ex)
        {
            errorKey = nameof(S.CaptureFailed);
            errorArgs = new object?[] { ex.Message };
            return false;
        }
    }

    public void Stop()
    {
        Process? process;
        lock (gate)
        {
            process = presentMon;
            presentMon = null;
            if (state != CaptureState.Failed) state = CaptureState.Idle;
            statusKey = null;
            application = null;
            applicationProcessId = 0;
            targetProcessId = 0;
            targeted = false;
        }

        if (process is not null)
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                process.WaitForExit(3000);
            }
            catch { }
            try { process.Dispose(); } catch { }
        }

        // A killed capture can leave its real-time ETW session behind; this ends it without a reboot.
        try { runner.Capture("logman.exe", "stop " + SessionName + " -ets", 5000); } catch { }

        // Nothing the capture wrote is kept.
        try { if (Directory.Exists(CaptureFolder)) Directory.Delete(CaptureFolder, true); } catch { }
    }

    /// <summary>PresentMon may also drop a CSV next to itself; it goes here and the folder is removed on stop.</summary>
    private static string CaptureFolder => Path.Combine(Path.GetTempPath(), "GameLagDoctor", "capture");

    public LiveMonitorSnapshot Snapshot()
    {
        RecomputeStats();

        string? localStatusKey;
        object?[] localStatusArgs;
        CaptureState localState;
        string? localApplication;
        int localApplicationProcessId;
        FrameStats frames;
        int localTarget;
        bool localTargeted;
        DateTime localStartedAt;
        List<FramePoint> recent;

        lock (gate)
        {
            // A target that never presented anything is the one case that looks like a dead page.
            if (state == CaptureState.Starting && DateTime.UtcNow - startedAt > AttachTimeout)
            {
                state = CaptureState.WaitingForFrames;
            }
            if (state == CaptureState.WaitingForFrames && targeted && DateTime.UtcNow - startedAt > NoFramesWarning)
            {
                statusKey = nameof(S.NoFramesFromTarget);
                statusArgs = new object?[] { application ?? string.Empty };
            }

            localState = state;
            localStatusKey = statusKey;
            localStatusArgs = statusArgs;
            localApplication = application;
            localApplicationProcessId = applicationProcessId;
            frames = cachedStats;
            localTarget = targetProcessId;
            localTargeted = targeted;
            localStartedAt = startedAt;
            recent = application is not null && samplesByApp.TryGetValue(application, out var samples)
                ? samples.Chart.ToList()
                : new List<FramePoint>();
        }

        var cpu = 0.0;
        try { cpu = metrics.Read().CpuPercent; } catch { }
        var gpuPercent = ReadGpu(localTargeted && localTarget > 0 ? localTarget : null);
        var bottleneck = BottleneckAnalyzer.Assess(frames, gpuPercent, cpu);

        return new LiveMonitorSnapshot
        {
            State = localState,
            StatusKey = localStatusKey,
            StatusArgs = localStatusArgs,
            Application = localApplication,
            ApplicationProcessId = localApplicationProcessId,
            Frames = frames,
            GpuPercent = gpuPercent,
            CpuPercent = cpu,
            Bottleneck = bottleneck,
            RecentFrames = recent,
            TargetProcessId = localTarget,
            Targeted = localTargeted,
            StartedAt = localStartedAt
        };
    }

    private double? ReadGpu(int? processId)
    {
        if (!gpu.IsAvailable) return null;
        if (DateTime.UtcNow - gpuSampledAt < GpuInterval) return cachedGpu;
        cachedGpu = gpu.Read(processId);
        gpuSampledAt = DateTime.UtcNow;
        return cachedGpu;
    }

    /// <summary>
    /// The live rate is the last second of frames by PresentMon's own clock, recomputed on every
    /// snapshot so it moves with the frames instead of with the CSV's arrival. The session
    /// percentiles sort every frame, so they stay on their own slower clock.
    /// </summary>
    private void RecomputeStats()
    {
        lock (gate)
        {
            var top = samplesByApp.OrderByDescending(pair => pair.Value.Count).FirstOrDefault();
            if (top.Value is null || top.Value.Count == 0) return;

            application = top.Key;
            var samples = top.Value;
            if (samples.ProcessId > 0) applicationProcessId = samples.ProcessId;

            // Frame age in the window is measured from the newest frame, plus how long ago that
            // newest frame arrived: if the game stops presenting, the window empties and the rate
            // falls to zero instead of freezing on the last value.
            var newest = samples.Window.Count > 0 ? samples.Window[^1].TimeMs : 0;
            var sinceNewestMs = (DateTime.UtcNow - samples.LastFrameAt).TotalMilliseconds;
            while (samples.Window.Count > 0 && sinceNewestMs + (newest - samples.Window[0].TimeMs) > LiveWindowMs)
            {
                samples.Window.RemoveAt(0);
            }

            var windowCount = samples.Window.Count;
            var windowMs = 0.0;
            foreach (var item in samples.Window) windowMs += item.FrameTimeMs;
            var liveFps = windowMs > 0 ? windowCount * 1000.0 / windowMs : 0.0;

            if (DateTime.UtcNow - statsComputedAt >= PercentileInterval)
            {
                // Percentiles come from a frametime histogram rather than from sorting every
                // frame of the session: the old sort grew without limit (hundreds of thousands
                // of doubles after an hour at high frame rates) and stalled the UI thread for
                // tens of milliseconds once a second. The histogram is exact for the count,
                // average and worst, and within 0.025 ms for the percentiles.
                sessionAverageMs = samples.Count > 0 ? samples.Sum / samples.Count : 0;
                sessionOnePercentFps = FpsAtPercentile(samples, 0.99);
                sessionPointOnePercentFps = FpsAtPercentile(samples, 0.999);
                sessionWorstMs = samples.Worst;
                statsComputedAt = DateTime.UtcNow;
            }

            // A short exponential average on the live rate so the digit settles instead of
            // twitching, about a quarter of a second: fast enough that a stall is still visible
            // within a second, and the raw last-second rate is shown beside it.
            var smoothingMs = smoothedAt == DateTime.MinValue ? 0 : (DateTime.UtcNow - smoothedAt).TotalMilliseconds;
            if (smoothedAt == DateTime.MinValue || smoothingMs <= 0 || smoothingMs > 2000)
            {
                smoothedFps = liveFps;
            }
            else
            {
                smoothedFps += (liveFps - smoothedFps) * (1 - Math.Exp(-smoothingMs / SmoothingMs));
            }
            smoothedAt = DateTime.UtcNow;

            cachedStats = new FrameStats(
                samples.Count,
                windowCount,
                liveFps,
                smoothedFps,
                sessionOnePercentFps,
                sessionPointOnePercentFps,
                sessionAverageMs,
                sessionWorstMs);
        }
    }

    /// <summary>
    /// The frame rate at a percentile of the frametime histogram: the frame time that the
    /// slowest (1-p) share of frames exceeded, to the nearest 0.05 ms bucket.
    /// </summary>
    private static double FpsAtPercentile(AppSamples samples, double percentile)
    {
        if (samples.Count == 0) return 0;
        var target = percentile * samples.Count;
        var cumulative = 0;
        for (var index = 0; index < HistogramBuckets; index++)
        {
            cumulative += samples.Histogram[index];
            if (cumulative >= target)
            {
                var frameTimeMs = (index + 0.5) * HistogramBucketMs;
                return frameTimeMs > 0 ? 1000.0 / frameTimeMs : 0;
            }
        }
        return samples.Worst > 0 ? 1000.0 / samples.Worst : 0;
    }

    private void OnLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        var fields = SplitCsv(line);

        if (!headerRead)
        {
            // A byte-order mark on the first line would hide the header and silently leave the
            // parser with no columns at all, so it is stripped before the comparison.
            if (fields.Count > 2 && CleanField(fields[0]).Equals("Application", StringComparison.OrdinalIgnoreCase)) ReadHeader(fields);
            return;
        }
        if (frameTimeColumn < 0 || frameTimeColumn >= fields.Count) return;
        if (!double.TryParse(fields[frameTimeColumn].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var frameTimeMs)) return;
        if (frameTimeMs <= 0 || frameTimeMs > 10000) return;

        var name = applicationColumn >= 0 && applicationColumn < fields.Count ? fields[applicationColumn].Trim() : "unknown";
        if (name.Length == 0) name = "unknown";
        var rowProcessId = 0;
        if (processColumn >= 0 && processColumn < fields.Count)
        {
            int.TryParse(fields[processColumn].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out rowProcessId);
        }

        lock (gate)
        {
            if (!samplesByApp.TryGetValue(name, out var samples))
            {
                samples = new AppSamples();
                samplesByApp[name] = samples;
            }
            if (rowProcessId > 0) samples.ProcessId = rowProcessId;
            samples.ElapsedMs += frameTimeMs;
            samples.Sum += frameTimeMs;
            if (frameTimeMs > samples.Worst) samples.Worst = frameTimeMs;
            samples.Histogram[Math.Clamp((int)(frameTimeMs / HistogramBucketMs), 0, HistogramBuckets - 1)]++;
            samples.Window.Add(new FrameTick(samples.ElapsedMs, frameTimeMs));
            samples.Chart.Enqueue(new FramePoint(samples.ElapsedMs, frameTimeMs));
            while (samples.Chart.Count > ChartPoints) samples.Chart.Dequeue();
            samples.Count++;
            samples.LastFrameAt = DateTime.UtcNow;
            if (state is CaptureState.Starting or CaptureState.WaitingForFrames)
            {
                state = CaptureState.Capturing;
                statusKey = null;
            }
        }
    }

    private void ReadHeader(IReadOnlyList<string> fields)
    {
        for (var index = 0; index < fields.Count; index++)
        {
            var name = CleanField(fields[index]);
            if (name.Equals("Application", StringComparison.OrdinalIgnoreCase)) applicationColumn = index;
            else if (name.Equals("ProcessID", StringComparison.OrdinalIgnoreCase)) processColumn = index;
            else if (name.Equals("MsBetweenPresents", StringComparison.OrdinalIgnoreCase)) frameTimeColumn = index;
        }
        headerRead = frameTimeColumn >= 0;
    }

    private void OnErrorLine(string line)
    {
        lock (gate) lastErrorLine = line.Trim();
    }

    /// <summary>
    /// PresentMon exiting is not a failure by itself: it exits on its own when the game closes,
    /// and it writes warnings to stderr during a perfectly good capture. Only a non-zero exit
    /// code is reported as a failure, so a warning can no longer turn a good capture into a red
    /// error line.
    /// </summary>
    private void OnExited(Process process)
    {
        var exitCode = 0;
        try { exitCode = process.ExitCode; } catch { }

        lock (gate)
        {
            presentMon = null;
            if (state is CaptureState.Idle) return;

            if (exitCode != 0)
            {
                state = CaptureState.Failed;
                if (lastErrorLine is not null)
                {
                    statusKey = nameof(S.CaptureFailed);
                    statusArgs = new object?[] { lastErrorLine };
                }
                else
                {
                    statusKey = nameof(S.CaptureExitedWithCode);
                    statusArgs = new object?[] { exitCode };
                }
            }
            else if (state is not CaptureState.Failed)
            {
                state = CaptureState.Idle;
                statusKey = null;
            }
        }
    }

    /// <summary>A CSV field without quotes, stray whitespace or a byte-order mark.</summary>
    private static string CleanField(string field) => field.Trim().Trim('"').Trim('\uFEFF').Trim();

    /// <summary>CSV fields, honouring quoted values; PresentMon writes plain fields but app names can be odd.</summary>
    private static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var character in line)
        {
            if (character == '"') { quoted = !quoted; continue; }
            if (character == ',' && !quoted) { fields.Add(current.ToString()); current.Clear(); continue; }
            current.Append(character);
        }
        fields.Add(current.ToString());
        return fields;
    }

    public void Dispose()
    {
        Stop();
        gpu.Dispose();
    }

    private readonly record struct FrameTick(double TimeMs, double FrameTimeMs);

    private sealed class AppSamples
    {
        public int[] Histogram { get; } = new int[HistogramBuckets];
        public double Sum { get; set; }
        public double Worst { get; set; }
        public List<FrameTick> Window { get; } = new();
        public Queue<FramePoint> Chart { get; } = new();
        public int Count { get; set; }
        public double ElapsedMs { get; set; }
        public DateTime LastFrameAt { get; set; }
        public int ProcessId { get; set; }
    }
}
