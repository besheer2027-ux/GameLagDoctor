using System.Diagnostics;
using System.Runtime.InteropServices;
using GameLagDoctor.Models;

namespace GameLagDoctor.Infrastructure;

/// <summary>
/// Measures how late this machine releases a thread that asked to sleep for 1 ms.
///
/// This is the user-mode stand-in for DPC latency: a real DPC or a long interrupt storm takes
/// the processor away from every thread, so a 1 ms sleep comes back 5 or 50 ms later. The probe
/// records that overshoot, which is what a game thread actually feels. It does not measure the
/// duration of an individual DPC - only a kernel trace session can report that, and it does not
/// pretend to.
///
/// Two things this class learned the hard way, both now reported instead of swallowed:
/// the timer resolution must actually be raised (otherwise every "1 ms" sleep is really a 15.6 ms
/// scheduler tick and the whole reading is nonsense), and the thread's own state must be visible,
/// because a probe that is not running and a machine that is quiet look identical from outside.
/// </summary>
public sealed class SchedulingDelayProbe : IDisposable
{
    private const int WindowSeconds = 30;
    private const int RequestMs = 1;
    private const int Capacity = 40000;

    private readonly object gate = new();
    private readonly float[] values = new float[Capacity];
    private readonly long[] ticks = new long[Capacity];
    private int head;
    private int count;

    private Thread? thread;
    private volatile bool running;
    private int generation;
    private bool timerRaised;
    private string? lastError;
    private long lastSampleTicks;
    private SchedulingDelay current = SchedulingDelay.Empty;

    public SchedulingDelay Current
    {
        get { lock (gate) return current; }
    }

    public ProbeState State
    {
        get
        {
            lock (gate)
            {
                var since = 0.0;
                if (lastSampleTicks != 0)
                {
                    since = Math.Max(0, (Stopwatch.GetTimestamp() - lastSampleTicks) * 1000.0 / Stopwatch.Frequency / 1000.0);
                }
                return new ProbeState(running, timerRaised, lastSampleTicks != 0, since, lastError);
            }
        }
    }

    public void Start()
    {
        Thread? started;
        int mine;
        lock (gate)
        {
            if (running) return;
            head = 0;
            count = 0;
            current = SchedulingDelay.Empty;
            lastSampleTicks = 0;
            lastError = null;
            timerRaised = false;
            generation++;
            mine = generation;
            running = true;
            started = new Thread(() => Loop(mine))
            {
                IsBackground = true,
                Name = "GameLagDoctor scheduling delay"
            };
            thread = started;
        }

        try
        {
            // Normal priority on purpose: a game's own threads run at Normal too, so the delay
            // measured here is the delay they would feel, and the probe does not jump the queue
            // to make its own numbers look better.
            started.Start();
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                running = false;
                lastError = ex.Message;
            }
        }
    }

    public void Stop()
    {
        Thread? stopping;
        lock (gate)
        {
            if (!running) return;
            running = false;
            stopping = thread;
            thread = null;
        }
        try { stopping?.Join(2000); } catch { }
        // The last reading is kept: stopping the measurement should not wipe the numbers he
        // just looked at.
    }

    private void Loop(int mine)
    {
        var raised = false;
        try
        {
            raised = TimeBeginPeriod(RequestMs) == 0;
            lock (gate)
            {
                timerRaised = raised;
                if (!raised) lastError = "timeBeginPeriod";
            }

            var frequency = (double)Stopwatch.Frequency;
            var nextPublish = Stopwatch.GetTimestamp() + (long)Stopwatch.Frequency;
            while (running && generation == mine)
            {
                var start = Stopwatch.GetTimestamp();
                Thread.Sleep(RequestMs);
                var end = Stopwatch.GetTimestamp();
                var lateMs = Math.Max(0, (end - start) * 1000.0 / frequency - RequestMs);

                lock (gate)
                {
                    Add(end, (float)Math.Min(lateMs, 60000));
                    Trim(end, frequency);
                    lastSampleTicks = end;
                }

                if (end >= nextPublish)
                {
                    Publish(frequency);
                    nextPublish = end + (long)Stopwatch.Frequency;
                }
            }
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                lastError = ex.GetType().Name + ": " + ex.Message;
                running = false;
            }
        }
        finally
        {
            if (raised)
            {
                try { TimeEndPeriod(RequestMs); } catch { }
            }
            lock (gate)
            {
                // If this loop died, say so: a dead probe must not look like a quiet machine,
                // and it must not block the next Start.
                if (generation == mine) running = false;
            }
        }
    }

    private void Add(long tick, float value)
    {
        var slot = (head + count) % Capacity;
        ticks[slot] = tick;
        values[slot] = value;
        if (count < Capacity) count++;
        else head = (head + 1) % Capacity;
    }

    /// <summary>Drops everything older than the window, so the figure is always the last 30 seconds.</summary>
    private void Trim(long now, double frequency)
    {
        var oldest = now - (long)(frequency * WindowSeconds);
        while (count > 0 && ticks[head] < oldest)
        {
            head = (head + 1) % Capacity;
            count--;
        }
    }

    private void Publish(double frequency)
    {
        float[] copy;
        double windowSeconds;
        lock (gate)
        {
            if (count == 0)
            {
                current = SchedulingDelay.Empty;
                return;
            }
            copy = new float[count];
            for (var index = 0; index < count; index++) copy[index] = values[(head + index) % Capacity];
            windowSeconds = Math.Max(1.0, (ticks[(head + count - 1) % Capacity] - ticks[head]) / frequency);
        }

        Array.Sort(copy);
        double At(double percentile)
        {
            var rank = (int)Math.Ceiling(percentile * copy.Length) - 1;
            return copy[Math.Clamp(rank, 0, copy.Length - 1)];
        }

        var over2 = 0;
        var over5 = 0;
        var over10 = 0;
        foreach (var value in copy)
        {
            if (value > 10) over10++;
            else if (value > 5) over5++;
            else if (value > 2) over2++;
        }

        var stats = new SchedulingDelay(copy.Length, windowSeconds, At(0.5), At(0.95), At(0.99), copy[^1], over2, over5, over10);
        lock (gate) current = stats;
    }

    public void Dispose() => Stop();

    // winmm exports these in lower case; a DllImport named TimeBeginPeriod looks for exactly
    // "TimeBeginPeriod" and throws, which is how this probe first failed silently.
    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod", ExactSpelling = true)]
    private static extern uint TimeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod", ExactSpelling = true)]
    private static extern uint TimeEndPeriod(uint milliseconds);
}
