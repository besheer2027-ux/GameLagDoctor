using System.Diagnostics;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>The list of visible user apps, and closing the ones the user ticked.</summary>
public sealed class ProcessCatalogService
{
    public IReadOnlyList<ProcessInfoItem> GetRunningUserProcesses()
    {
        var result = new List<ProcessInfoItem>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == Environment.ProcessId || process.MainWindowHandle == IntPtr.Zero) continue;
                if (process.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) continue;
                string? path = null;
                try { path = process.MainModule?.FileName; } catch { }
                result.Add(new ProcessInfoItem(process.Id, process.ProcessName, path, process.WorkingSet64 / 1048576.0));
            }
            catch { }
            finally { process.Dispose(); }
        }
        return result.OrderByDescending(item => item.MemoryMb).ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Closes each app the polite way first, and only then by ending the process tree.</summary>
    public IReadOnlyList<string> Close(IReadOnlyCollection<ProcessInfoItem> entries)
    {
        var failures = new List<string>();
        foreach (var entry in entries)
        {
            try
            {
                using var process = Process.GetProcessById(entry.Id);
                if (process.HasExited || process.MainWindowHandle == IntPtr.Zero) continue;
                process.CloseMainWindow();
                if (process.WaitForExit(4000) || process.HasExited) continue;
                process.Kill(entireProcessTree: true);
                if (!process.WaitForExit(4000) && !process.HasExited) failures.Add(entry.Name);
            }
            catch (Exception ex) { failures.Add($"{entry.Name}: {ex.Message}"); }
        }
        return failures;
    }
}
