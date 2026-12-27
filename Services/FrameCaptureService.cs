using System.Diagnostics;
using System.Globalization;
using GameLagDoctor.Core;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>
/// Runs the bundled PresentMon console application and turns its frame stream into numbers.
/// PresentMon is a separate, signed executable: we never link to it, we check its signature
/// before starting it, and we stop it when capture stops.
/// </summary>
public sealed class FrameCaptureService : IDisposable
{
    /// <summary>Distinct session name so a stale capture from a crash can be stopped, and so we never fight another tool's session.</summary>
    private const string SessionName = "GameLagDoctor";

    private const int ChartPoints = 240;

    /// <summary>PresentMon may also drop a CSV next to itself; it goes here and the folder is removed on stop.</summary>
    private static string CaptureFolder => Path.Combine(Path.GetTempPath(), "GameLagDoctor", "capture");
    private static readonly TimeSpan StatsInterval = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan GpuInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan AttachTimeout = TimeSpan.FromSeconds(5);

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
    private int? targetProcessId;
    private string? lastErrorLine;
    private DateTime startedAt = DateTime.MinValue;

    private int applicationColumn = -1, processColumn = -1, frameTimeColumn = -1;
    private bool headerRead;

    private FrameStats cachedStats = FrameStats.Empty;
    private DateTime statsComputedAt = DateTime.MinValue;
    private bool statsDirty;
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

    public bool GpuAvailable => gpu.IsAvailable;

    /// <summary>Starts PresentMon. Returns false with a message key when it could not start.</summary>
    public bool Start(int? processId, out string? errorKey, out object?[] errorArgs)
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
            process.Exited += (_, _) => OnExited();
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            lock (gate)
            {
                presentMon = process;
                targetProcessId = processId;
                state = CaptureState.Starting;
                statusKey = null;
                statusArgs = Array.Empty<object?>();
                lastErrorLine = null;
                application = null;
                startedAt = DateTime.UtcNow;
                samplesByApp.Clear();
                cachedStats = FrameStats.Empty;
                statsDirty = false;
                statsComputedAt = DateTime.MinValue;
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
            targetProcessId = null;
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

    public LiveMonitorSnapshot Snapshot()
    {
        RecomputeIfNeeded();

        string? localStatusKey;
        object?[] localStatusArgs;
        CaptureState localState;
        string? localApplication;
        FrameStats frames;
        int? pid;
        DateTime localStartedAt;
        List<double> recent;

        lock (gate)
        {
            localState = state;
            localStatusKey = statusKey;
            localStatusArgs = statusArgs;
            localApplication = application;
            frames = cachedStats;
            pid = targetProcessId;
            localStartedAt = startedAt;
            recent = application is not null && samplesByApp.TryGetValue(application, out var samples)
                ? samples.Recent.ToList()
                : new List<double>();

            if (localState == CaptureState.Starting && DateTime.UtcNow - localStartedAt > AttachTimeout)
                state = CaptureState.WaitingForFrames;
        }

        var cpu = 0.0;
        try { cpu = metrics.Read().CpuPercent; } catch { }
        var gpuPercent = ReadGpu(pid);
        var bottleneck = BottleneckAnalyzer.Assess(frames, gpuPercent, cpu);

        return new LiveMonitorSnapshot
        {
            State = localState,
            StatusKey = localStatusKey,
            StatusArgs = localStatusArgs,
            Application = localApplication,
            Frames = frames,
            GpuPercent = gpuPercent,
            CpuPercent = cpu,
            Bottleneck = bottleneck,
            RecentFrameTimes = recent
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

    private void RecomputeIfNeeded()
    {
        lock (gate)
        {
            if (!statsDirty) return;
            if (DateTime.UtcNow - statsComputedAt < StatsInterval) return;

            var top = samplesByApp.OrderByDescending(pair => pair.Value.Count).FirstOrDefault();
            if (top.Value is null || top.Value.All.Count == 0) return;

            application = top.Key;
            var sorted = top.Value.All.ToArray();
            Array.Sort(sorted);
            var count = sorted.Length;
            var average = 0.0;
            foreach (var value in sorted) average += value;
            average /= count;

            var onePercent = Percentile(sorted, 0.99);
            var pointOnePercent = Percentile(sorted, 0.999);
            cachedStats = new FrameStats(
                count,
                average > 0 ? 1000.0 / average : 0,
                onePercent > 0 ? 1000.0 / onePercent : 0,
                pointOnePercent > 0 ? 1000.0 / pointOnePercent : 0,
                average,
                sorted[^1]);

            statsDirty = false;
            statsComputedAt = DateTime.UtcNow;
        }
    }

    /// <summary>Nearest-rank percentile on an already sorted array: the frame time the slowest (1-p) share exceeded.</summary>
    private static double Percentile(double[] sorted, double percentile)
    {
        if (sorted.Length == 0) return 0;
        var rank = (int)Math.Ceiling(percentile * sorted.Length) - 1;
        return sorted[Math.Clamp(rank, 0, sorted.Length - 1)];
    }

    private void OnLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        var fields = SplitCsv(line);

        if (!headerRead)
        {
            if (fields.Count > 2 && fields[0].Trim().Trim('"').Equals("Application", StringComparison.OrdinalIgnoreCase)) ReadHeader(fields);
            return;
        }
        if (frameTimeColumn < 0 || frameTimeColumn >= fields.Count) return;
        if (!double.TryParse(fields[frameTimeColumn].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var frameTimeMs)) return;
        if (frameTimeMs <= 0 || frameTimeMs > 10000) return;

        var name = applicationColumn >= 0 && applicationColumn < fields.Count ? fields[applicationColumn].Trim() : "unknown";
        if (name.Length == 0) name = "unknown";
        lock (gate)
        {
            if (!samplesByApp.TryGetValue(name, out var samples))
            {
                samples = new AppSamples();
                samplesByApp[name] = samples;
            }
            samples.All.Add(frameTimeMs);
            samples.Recent.Enqueue(frameTimeMs);
            while (samples.Recent.Count > ChartPoints) samples.Recent.Dequeue();
            samples.Count++;
            statsDirty = true;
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
            var name = fields[index].Trim().Trim('"');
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

    private void OnExited()
    {
        lock (gate)
        {
            presentMon = null;
            if (lastErrorLine is not null && state is not CaptureState.Idle)
            {
                state = CaptureState.Failed;
                statusKey = nameof(S.CaptureFailed);
                statusArgs = new object?[] { lastErrorLine };
            }
            else if (state is not CaptureState.Failed)
            {
                state = CaptureState.Idle;
                statusKey = null;
            }
        }
    }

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

    private sealed class AppSamples
    {
        public List<double> All { get; } = new();
        public Queue<double> Recent { get; } = new();
        public int Count { get; set; }
    }
}
