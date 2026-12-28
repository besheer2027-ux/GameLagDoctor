using System.Diagnostics;
using System.Text;

namespace GameLagDoctor.Infrastructure;

public readonly record struct ProcessResult(int ExitCode, string Output);

/// <summary>Starts Windows command-line tools and captures their output.</summary>
public interface IProcessRunner
{
    ProcessResult Capture(string file, string arguments, int timeoutMs);

    /// <summary>Runs a tool and kills it when the token is cancelled. Throws OperationCanceledException then.</summary>
    ProcessResult Capture(string file, string arguments, int timeoutMs, CancellationToken token);
    void StartDetached(string file, string arguments);
    void StartVisible(string file, string arguments, string? workingDirectory);
}

public sealed class ProcessRunner : IProcessRunner
{
    public ProcessResult Capture(string file, string arguments, int timeoutMs)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.Start();
        using var stdout = new MemoryStream();
        using var stderr = new MemoryStream();
        var outTask = process.StandardOutput.BaseStream.CopyToAsync(stdout);
        var errTask = process.StandardError.BaseStream.CopyToAsync(stderr);
        try
        {
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(true); } catch { }
                try { process.WaitForExit(2000); } catch { }
                throw new TimeoutException(Core.Loc.Format("ProcessTimedOut", file));
            }
        }
        finally
        {
            // Same as the cancellable overload: the copy tasks must finish before the streams are
            // disposed, or one of them faults on a disposed stream after the kill and surfaces as an
            // unhandled failure long after the tool that timed out is gone.
            try { Task.WaitAll(new Task[] { outTask, errTask }, TimeSpan.FromSeconds(5)); } catch { }
        }
        return new ProcessResult(process.ExitCode, Decode(stdout.ToArray()) + Environment.NewLine + Decode(stderr.ToArray()));
    }

    public ProcessResult Capture(string file, string arguments, int timeoutMs, CancellationToken token)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.Start();
        using var stdout = new MemoryStream();
        using var stderr = new MemoryStream();
        var outTask = process.StandardOutput.BaseStream.CopyToAsync(stdout);
        var errTask = process.StandardError.BaseStream.CopyToAsync(stderr);

        var deadline = Environment.TickCount64 + timeoutMs;
        try
        {
            while (!process.WaitForExit(200))
            {
                if (token.IsCancellationRequested)
                {
                    try { process.Kill(true); } catch { }
                    try { process.WaitForExit(2000); } catch { }
                    throw new OperationCanceledException(token);
                }
                if (Environment.TickCount64 > deadline)
                {
                    try { process.Kill(true); } catch { }
                    throw new TimeoutException(Core.Loc.Format("ProcessTimedOut", file));
                }
            }
        }
        finally
        {
            // The copy tasks must finish before the streams are disposed, or one of them faults on
            // a disposed stream after the kill and surfaces as an unhandled failure.
            try { Task.WaitAll(new Task[] { outTask, errTask }, TimeSpan.FromSeconds(5)); } catch { }
        }
        return new ProcessResult(process.ExitCode, Decode(stdout.ToArray()) + Environment.NewLine + Decode(stderr.ToArray()));
    }

    public void StartDetached(string file, string arguments)
    {
        try
        {
            var info = new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true };
            Process.Start(info)?.Dispose();
        }
        catch { /* a background helper that cannot start must never break the session */ }
    }

    public void StartVisible(string file, string arguments, string? workingDirectory)
    {
        Process.Start(new ProcessStartInfo(file, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = false,
            WorkingDirectory = workingDirectory ?? string.Empty
        });
    }

    /// <summary>Windows tools answer in UTF-16, UTF-8 or the OEM code page depending on the tool.</summary>
    private static string Decode(byte[] bytes)
    {
        if (bytes.Length == 0) return string.Empty;
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var sample = Math.Min(bytes.Length, 1000);
        var zeroEven = 0;
        var zeroOdd = 0;
        for (var i = 0; i < sample; i++)
        {
            if (bytes[i] != 0) continue;
            if ((i & 1) == 0) zeroEven++; else zeroOdd++;
        }
        if (zeroOdd > sample / 8) return Encoding.Unicode.GetString(bytes);
        if (zeroEven > sample / 8) return Encoding.BigEndianUnicode.GetString(bytes);
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(OperatingSystem.IsWindows() ? (int)NativeMethods.GetOEMCP() : 65001).GetString(bytes);
        }
        catch { return Encoding.UTF8.GetString(bytes); }
    }
}
