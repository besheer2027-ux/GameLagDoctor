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
/// The timer resolution is raised for the life of the probe and put back when it stops, so the
/// machine is left as it was found.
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
    private SchedulingDelay current = SchedulingDelay.Empty;

    public SchedulingDelay Current
    {
        get { lock (gate) return current; }
    }

    public void Start()
    {
        lock (gate)
        {
            if (running) return;
            head = 0;
            count = 0;
            current = SchedulingDelay.Empty;
            running = true;
            // Normal priority on purpose: a game's own threads run at Normal too, so the delay
            // measured here is the delay they would feel, and the probe does not jump the queue
            // to make its own numbers look better.
            thread = new Thread(Loop)
            {
                IsBackground = true,
                Name = "GameLagDoctor scheduling delay"
            };
            thread.Start();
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
        lock (gate) current = SchedulingDelay.Empty;
    }

    private void Loop()
    {
        try { TimeBeginPeriod(RequestMs); } catch { }
        try
        {
            var frequency = (double)Stopwatch.Frequency;
            var nextPublish = Stopwatch.GetTimestamp() + (long)Stopwatch.Frequency;
            while (running)
            {
                var start = Stopwatch.GetTimestamp();
                Thread.Sleep(RequestMs);
                var end = Stopwatch.GetTimestamp();
                var lateMs = Math.Max(0, (end - start) * 1000.0 / frequency - RequestMs);

                lock (gate)
                {
                    Add(end, (float)Math.Min(lateMs, 60000));
                    Trim(end, frequency);
                }

                if (end >= nextPublish)
                {
                    Publish(frequency);
                    nextPublish = end + (long)Stopwatch.Frequency;
                }
            }
        }
        finally
        {
            try { TimeEndPeriod(RequestMs); } catch { }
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

    [DllImport("winmm.dll")]
    private static extern uint TimeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll")]
    private static extern uint TimeEndPeriod(uint milliseconds);
}
