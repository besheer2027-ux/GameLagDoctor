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

    private const int ChartPoints = 4000;
    private const double ChartWindowMs = 5000;
    private const double LiveWindowMs = 1000;
    private static readonly TimeSpan PercentileInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan GpuInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan AttachTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NoFramesWarning = TimeSpan.FromSeconds(4);

    /// <summary>Time constant of the short average on the headline rate.</summary>
    private const double SmoothingMs = 250;

    /// <summary>After this long with no new frame the page says it is waiting rather than showing a stale number as live.</summary>
    private const double StallAfterMs = 1500;

    /// <summary>PresentMon alive but silent for this long is reported: it is a fact about the capture, not a quiet game.</summary>
    private const double SilentAfterMs = 5000;

    /// <summary>The chart draws at most this much per frame; a longer hitch is kept in the numbers, not in the picture.</summary>
    private const double ChartMaxMs = 1000;

    /// <summary>
    /// Processes that present frames on a desktop without being the thing the user is doing.
    /// They are never chosen as the headline app: a 60 Hz desktop would otherwise report a
    /// steady 60 FPS over a game running at 45.
    /// </summary>
    private static readonly HashSet<string> DesktopPresenters = new(StringComparer.OrdinalIgnoreCase)
    {
        "dwm", "explorer", "csrss", "winlogon", "SearchHost", "StartMenuExperienceHost",
        "ShellExperienceHost", "LockApp", "TextInputHost", "GameLagDoctor"
    };

    /// <summary>
    /// Frametimes are counted into 0.02 ms buckets for the session percentiles, which is 0.5% of
    /// a frame at 240 Hz and 0.1% at 60 - fine enough that the 1% low does not depend on the
    /// frame rate the machine happens to run at. Anything longer than 100 ms lands in the last
    /// bucket; the worst frame is kept exactly.
    /// </summary>
    private const double HistogramBucketMs = 0.02;
    private const int HistogramBuckets = 5000;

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
    private DateTime lastLineAt = DateTime.MinValue;
    private int captureGeneration;
    private Process? targetProcess;
    private double? gameCpuPercent;
    private double? busiestThreadPercent;
    private readonly Dictionary<int, TimeSpan> threadTimes = new();
    private TimeSpan gameCpuLast;
    private DateTime gameCpuAt = DateTime.MinValue;
    private double lastFrameArrivalMs;

    private int applicationColumn = -1, processColumn = -1, frameTimeColumn = -1;
    private bool headerRead;

    private FrameStats cachedStats = FrameStats.Empty;
    private DateTime statsComputedAt = DateTime.MinValue;
    private double sessionOnePercentFps, sessionPointOnePercentFps, sessionAverageMs, sessionWorstMs;
    private double smoothedFps;
    private DateTime smoothedAt = DateTime.MinValue;
    private double? cachedGpu;
    private DateTime gpuSampledAt = DateTime.MinValue;

    /// <summary>
    /// Serialises a start against the previous capture's cleanup. Without it, stopping the ETW
    /// session (which can take four seconds) could land after the next PresentMon had already
    /// created it, killing the capture the user had just asked for.
    /// </summary>
    private readonly SemaphoreSlim lifecycle = new(1, 1);

    /// <summary>Set when a targeted capture produced no frames and the host should follow every presenter.</summary>
    private bool fallbackRequested;
    private bool followingEverything;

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

    /// <summary>
    /// True once when a capture aimed at one process has produced nothing for the warning period.
    /// The host reads this and restarts the capture without a process filter: some games present
    /// their frames from a second process, and following only the first one shows no frames forever.
    /// </summary>
    public bool TakeFallbackRequest()
    {
        lock (gate)
        {
            if (!fallbackRequested) return false;
            fallbackRequested = false;
            return true;
        }
    }

    /// <summary>
    /// Restarts the capture with no process filter, for a game that presents from another process.
    /// It goes through the same stop-and-wait path as any other start, so the old capture is gone
    /// before the new one is created.
    /// </summary>
    public bool StartFollowingEverything(out string? errorKey, out object?[] errorArgs) =>
        StartWith(null, null, followEverything: true, out errorKey, out errorArgs);

    /// <summary>Starts PresentMon. Returns false with a message key when it could not start.</summary>
    public bool Start(int? processId, string? processName, out string? errorKey, out object?[] errorArgs) =>
        StartWith(processId, processName, followEverything: false, out errorKey, out errorArgs);

    private bool StartWith(int? processId, string? processName, bool followEverything, out string? errorKey, out object?[] errorArgs)
    {
        errorKey = null;
        errorArgs = Array.Empty<object?>();
        Stop();

        // Wait for the previous cleanup to finish before creating anything new.
        if (!lifecycle.Wait(TimeSpan.FromSeconds(8)))
        {
            errorKey = nameof(S.CaptureStillStopping);
            return false;
        }
        try
        {
            return StartCore(processId, processName, followEverything, out errorKey, out errorArgs);
        }
        finally { lifecycle.Release(); }
    }

    private bool StartCore(int? processId, string? processName, bool followEverything, out string? errorKey, out object?[] errorArgs)
    {
        errorKey = null;
        errorArgs = Array.Empty<object?>();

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

        followingEverything = followEverything;
        // With no session running there is no target, so follow whatever the user has in front
        // of him rather than every presenter on the machine (which includes the desktop itself).
        if (!processId.HasValue && !followEverything)
        {
            var foreground = ResolveForegroundTarget();
            processId = foreground.ProcessId;
            processName = foreground.Name ?? processName;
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
            // An exception in a DataReceived handler kills the reader task silently and leaves the
            // page showing the last numbers it managed to parse, so it is caught and reported.
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null) return;
                try { OnLine(e.Data); }
                catch (Exception ex) { FailReading(ex); }
            };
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
                lastLineAt = DateTime.UtcNow;
                captureGeneration++;
                lastFrameArrivalMs = 0;
                gameCpuPercent = null;
                gameCpuLast = TimeSpan.Zero;
                gameCpuAt = DateTime.MinValue;
            }

            if (processId is int targetId)
            {
                try { targetProcess = Process.GetProcessById(targetId); } catch { targetProcess = null; }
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

            // A request raised for the capture that is ending must not follow the user into the
            // next one: a pending fallback would silently turn the next targeted capture into a
            // follow-everything capture. Both flags are state about a running capture, so they go.
            fallbackRequested = false;
            followingEverything = false;

            // Nothing is left behind for the cards to keep showing: a stopped capture must not
            // look like a live one, and the old numbers must not sit there and then drift to 0.
            samplesByApp.Clear();
            cachedStats = FrameStats.Empty;
            statsComputedAt = DateTime.MinValue;
            sessionOnePercentFps = sessionPointOnePercentFps = sessionAverageMs = sessionWorstMs = 0;
            smoothedFps = 0;
            smoothedAt = DateTime.MinValue;
            gameCpuPercent = null;
            busiestThreadPercent = null;
            threadTimes.Clear();
            gameCpuAt = DateTime.MinValue;
            lastLineAt = DateTime.MinValue;
            headerRead = false;
            applicationColumn = processColumn = frameTimeColumn = -1;
        }

        try { targetProcess?.Dispose(); } catch { }
        targetProcess = null;

        if (process is not null)
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                process.WaitForExit(1500);
            }
            catch { }
            try { process.Dispose(); } catch { }
        }

        // A killed capture can leave its real-time ETW session behind. Stopping it can take a
        // couple of seconds, so it runs off the UI thread: the button must not freeze the window.
        int generation;
        lock (gate) generation = captureGeneration;
        try
        {
            var stopping = new Thread(() =>
            {
                // Held for the whole cleanup, so a start that follows waits for it instead of
                // racing it: the generation check alone could not cover the four seconds logman
                // can take.
                if (!lifecycle.Wait(TimeSpan.FromSeconds(10))) return;
                try
                {
                    lock (gate) { if (captureGeneration != generation) return; }
                    try { runner.Capture("logman.exe", "stop " + SessionName + " -ets", 4000); } catch { }
                    try { if (Directory.Exists(CaptureFolder)) Directory.Delete(CaptureFolder, true); } catch { }
                }
                finally { lifecycle.Release(); }
            }) { IsBackground = true, Name = "GameLagDoctor capture cleanup" };
            stopping.Start();
        }
        catch
        {
            try { if (Directory.Exists(CaptureFolder)) Directory.Delete(CaptureFolder, true); } catch { }
        }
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
        double sinceLastFrame;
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
                // The game may present from another process: ask the host to follow every presenter.
                if (!followingEverything) fallbackRequested = true;
            }
            else if (followingEverything && state is CaptureState.Capturing or CaptureState.WaitingForFrames)
            {
                statusKey = nameof(S.CaptureFellBackToEvery);
                statusArgs = Array.Empty<object?>();
            }

            // PresentMon running but not writing anything is a fact about the capture, and it is
            // reported instead of leaving the page looking as if the machine were quiet.
            if (state is CaptureState.Capturing or CaptureState.WaitingForFrames
                && lastLineAt != DateTime.MinValue
                && (DateTime.UtcNow - lastLineAt).TotalMilliseconds > SilentAfterMs)
            {
                statusKey = nameof(S.CaptureSilent);
                statusArgs = new object?[] { (DateTime.UtcNow - lastLineAt).TotalSeconds };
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
            sinceLastFrame = lastFrameArrivalMs <= 0 ? -1 : (DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds - lastFrameArrivalMs;
            recent = application is not null && samplesByApp.TryGetValue(application, out var samples)
                ? samples.Chart.ToList()
                : new List<FramePoint>();
        }

        var cpu = 0.0;
        try { cpu = metrics.Read().CpuPercent; } catch { }
        var gameCpu = ReadGameCpu();
        var gpuPercent = ReadGpu(localTargeted && localTarget > 0 ? localTarget : null);
        var hasFreshData = sinceLastFrame >= 0 && sinceLastFrame < StallAfterMs;
        var bottleneck = BottleneckAnalyzer.Assess(frames, gpuPercent, gameCpu, busiestThreadPercent, cpu, hasFreshData);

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
            GameCpuPercent = gameCpu,
            BusiestThreadPercent = busiestThreadPercent,
            SecondsSinceLastFrame = sinceLastFrame < 0 ? double.MaxValue : sinceLastFrame / 1000.0,
            Bottleneck = bottleneck,
            RecentFrames = recent,
            TargetProcessId = localTarget,
            Targeted = localTargeted,
            StartedAt = localStartedAt
        };
    }

    /// <summary>
    /// The captured process's own CPU share, in percent of the whole machine, sampled once a
    /// second. The machine-wide figure cannot tell a busy game from busy background apps, and it
    /// can never reach the "CPU limited" threshold on a many-core machine.
    /// </summary>
    private double? ReadGameCpu()
    {
        var process = targetProcess;
        if (process is null) return null;
        if (DateTime.UtcNow - gameCpuAt < TimeSpan.FromSeconds(1)) return gameCpuPercent;

        try
        {
            if (process.HasExited) { gameCpuPercent = null; return null; }
            var total = process.TotalProcessorTime;
            var now = DateTime.UtcNow;

            // The busiest single thread against one core: a game bound by its main thread reads
            // ~100% on that thread even when the machine as a whole is at 20%.
            try
            {
                var busiest = 0.0;
                var seen = new HashSet<int>();
                foreach (ProcessThread thread in process.Threads)
                {
                    try
                    {
                        var time = thread.TotalProcessorTime;
                        seen.Add(thread.Id);
                        if (gameCpuAt != DateTime.MinValue && threadTimes.TryGetValue(thread.Id, out var before))
                        {
                            var elapsed = (now - gameCpuAt).TotalMilliseconds;
                            if (elapsed > 0)
                            {
                                var share = Math.Clamp(100.0 * (time - before).TotalMilliseconds / elapsed, 0, 100);
                                if (share > busiest) busiest = share;
                            }
                        }
                        threadTimes[thread.Id] = time;
                    }
                    catch { }
                    finally { thread.Dispose(); }
                }
                foreach (var gone in threadTimes.Keys.Where(id => !seen.Contains(id)).ToList()) threadTimes.Remove(gone);
                if (gameCpuAt != DateTime.MinValue) busiestThreadPercent = busiest;
            }
            catch { }
            if (gameCpuAt != DateTime.MinValue && gameCpuLast != TimeSpan.Zero)
            {
                var elapsedMs = (now - gameCpuAt).TotalMilliseconds;
                var usedMs = (total - gameCpuLast).TotalMilliseconds;
                if (elapsedMs > 0 && usedMs >= 0)
                {
                    var cores = Math.Max(1, ProcessorTopology.ActiveLogicalProcessors);
                    gameCpuPercent = Math.Clamp(100.0 * usedMs / elapsedMs / cores, 0, 100);
                }
            }
            gameCpuLast = total;
            gameCpuAt = now;
            return gameCpuPercent;
        }
        catch
        {
            gameCpuPercent = null;
            return null;
        }
    }

    /// <summary>The window in front of the user, when it is a normal application rather than the desktop itself.</summary>
    private static (int? ProcessId, string? Name) ResolveForegroundTarget()
    {
        try
        {
            var handle = NativeMethods.GetForegroundWindow();
            if (handle == IntPtr.Zero) return (null, null);
            NativeMethods.GetWindowThreadProcessId(handle, out var processId);
            if (processId == 0 || processId == Environment.ProcessId) return (null, null);

            using var process = Process.GetProcessById((int)processId);
            var name = process.ProcessName;
            if (DesktopPresenters.Contains(name)) return (null, null);
            return ((int)processId, name + ".exe");
        }
        catch
        {
            return (null, null);
        }
    }

    private static bool IsDesktopPresenter(string application)
    {
        var name = application.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? application[..^4] : application;
        return DesktopPresenters.Contains(name);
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
            // The desktop compositor is always presenting, so it is never the headline unless it
            // is the only thing presenting at all.
            var top = samplesByApp
                .Where(pair => !IsDesktopPresenter(pair.Key))
                .OrderByDescending(pair => pair.Value.Count)
                .FirstOrDefault();
            if (top.Value is null || top.Value.Count == 0)
            {
                top = samplesByApp.OrderByDescending(pair => pair.Value.Count).FirstOrDefault();
            }
            if (top.Value is null || top.Value.Count == 0) return;

            application = top.Key;
            var samples = top.Value;
            if (samples.ProcessId > 0) applicationProcessId = samples.ProcessId;

            // The window is the last second of frames on PresentMon's own clock. It is not
            // drained by arrival time: PresentMon writes in buffer-sized bursts, so an
            // arrival-based window empties between bursts and the rate would read 0 while the
            // game is presenting perfectly well. Whether data is still arriving is a separate
            // question, answered below and shown on the page as "waiting".
            var newest = samples.Window.Count > 0 ? samples.Window[^1].TimeMs : 0;
            var sinceArrivalCheck = samples.LastFrameAt == DateTime.MinValue
                ? double.MaxValue
                : (DateTime.UtcNow - samples.LastFrameAt).TotalMilliseconds;

            // A window whose newest frame is seconds old is not a window any more (the page was
            // hidden, or the feed died): drop it whole rather than trimming it one entry at a
            // time. Otherwise the dead prefix is only advanced past, and the list is compacted
            // when that prefix is worth compacting - never one RemoveAt per frame.
            if (sinceArrivalCheck > 5000)
            {
                samples.Window.Clear();
                samples.WindowStart = 0;
            }
            else
            {
                while (samples.WindowStart < samples.Window.Count && newest - samples.Window[samples.WindowStart].TimeMs > LiveWindowMs)
                {
                    samples.WindowStart++;
                }
                if (samples.WindowStart > samples.Window.Count / 2)
                {
                    samples.Window.RemoveRange(0, samples.WindowStart);
                    samples.WindowStart = 0;
                }
            }

            var windowCount = Math.Max(0, samples.Window.Count - samples.WindowStart);
            var windowMs = 0.0;
            for (var index = samples.WindowStart; index < samples.Window.Count; index++) windowMs += samples.Window[index].FrameTimeMs;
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
            var sinceArrivalMs = sinceArrivalCheck;
            var smoothingMs = smoothedAt == DateTime.MinValue ? 0 : (DateTime.UtcNow - smoothedAt).TotalMilliseconds;
            if (smoothedAt == DateTime.MinValue || smoothingMs <= 0 || smoothingMs > 2000)
            {
                smoothedFps = liveFps;
            }
            else if (sinceArrivalMs < StallAfterMs)
            {
                // Only follow the rate while frames are actually arriving: a stalled feed must
                // hold its last true value rather than ease towards a number nobody measured.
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

        lock (gate) lastLineAt = DateTime.UtcNow;

        if (!headerRead)
        {
            // A byte-order mark on the first line would hide the header and silently leave the
            // parser with no columns at all, so it is stripped before the comparison.
            if (fields.Count > 2 && CleanField(fields[0]).Equals("Application", StringComparison.OrdinalIgnoreCase)) ReadHeader(fields);
            return;
        }
        if (frameTimeColumn < 0 || frameTimeColumn >= fields.Count) return;
        if (!double.TryParse(fields[frameTimeColumn].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var frameTimeMs)) return;
        // A frame that took seconds is the most important frame in the capture, so it is kept.
        // Only a value that cannot be a frame at all is dropped.
        if (frameTimeMs <= 0 || frameTimeMs > 600000) return;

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
            samples.Chart.Enqueue(new FramePoint(samples.ElapsedMs, Math.Min(frameTimeMs, ChartMaxMs)));
            // Trimmed by time, not by a frame count: at 240 FPS a fixed count is a different
            // number of seconds than it is at 60.
            while (samples.Chart.Count > 0
                   && (samples.ElapsedMs - samples.Chart.Peek().TimeMs > ChartWindowMs || samples.Chart.Count > ChartPoints))
            {
                samples.Chart.Dequeue();
            }
            samples.Count++;
            samples.LastFrameAt = DateTime.UtcNow;
            lastFrameArrivalMs = (DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds;
            if (state is CaptureState.Starting or CaptureState.WaitingForFrames)
            {
                state = CaptureState.Capturing;
                statusKey = null;
            }
            // A gap warning is about the gap that has just ended: clear it the moment data
            // arrives, or one alt-tab would leave "nothing written for 7.4 s" on screen for the
            // rest of the capture.
            else if (statusKey == nameof(S.CaptureSilent))
            {
                statusKey = null;
                statusArgs = Array.Empty<object?>();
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
        if (!headerRead)
        {
            // PresentMon is running and writing rows we cannot use. Saying so beats a page that
            // waits for a game forever while the data is right there.
            state = CaptureState.Failed;
            statusKey = nameof(S.CaptureHeaderUnrecognized);
            statusArgs = new object?[] { string.Join(",", fields.Take(12)) };
        }
    }

    /// <summary>An exception while reading a row must not kill the reader silently.</summary>
    private void FailReading(Exception ex)
    {
        lock (gate)
        {
            state = CaptureState.Failed;
            statusKey = nameof(S.CaptureFailed);
            statusArgs = new object?[] { ex.GetType().Name + ": " + ex.Message };
        }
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
        public int WindowStart { get; set; }
        public Queue<FramePoint> Chart { get; } = new();
        public int Count { get; set; }
        public double ElapsedMs { get; set; }
        public DateTime LastFrameAt { get; set; }
        public int ProcessId { get; set; }
    }
}
