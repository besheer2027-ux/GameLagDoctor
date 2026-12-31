using System.Diagnostics;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;

namespace GameLagDoctor.Services;

/// <summary>The list of visible user apps, and closing the ones the user ticked.</summary>
public sealed class ProcessCatalogService
{
    /// <summary>
    /// The apps with a window on screen right now.
    ///
    /// One enumeration of the top-level windows for the whole machine, then one lookup per
    /// process. Asking each Process for its MainWindowHandle walks every top-level window again
    /// for every process, so the cost grew with the square of the process count: on a machine
    /// with a couple of hundred processes that is a second or two of work inside the window
    /// manager, and it is the stall the user feels as the whole desktop hitching when he opens
    /// a list of apps to pick from.
    /// </summary>
    public IReadOnlyList<ProcessInfoItem> GetRunningUserProcesses()
    {
        var withWindows = ProcessesWithWindows();
        var result = new List<ProcessInfoItem>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == Environment.ProcessId) continue;
                if (!withWindows.Contains(process.Id)) continue;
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

    /// <summary>Every process that owns at least one visible top-level window, from a single pass.</summary>
    private static HashSet<int> ProcessesWithWindows()
    {
        var owners = new HashSet<int>();
        try
        {
            NativeMethods.EnumWindows((window, _) =>
            {
                try
                {
                    if (!NativeMethods.IsWindowVisible(window)) return true;
                    NativeMethods.GetWindowThreadProcessId(window, out var owner);
                    if (owner != 0) owners.Add((int)owner);
                }
                catch { }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return owners;
    }

    /// <summary>Closes each app the polite way first, and only then by ending the process tree.</summary>
    public IReadOnlyList<string> Close(IReadOnlyCollection<ProcessInfoItem> entries)
    {
        var failures = new List<string>();
        var withWindows = ProcessesWithWindows();
        foreach (var entry in entries)
        {
            try
            {
                using var process = Process.GetProcessById(entry.Id);
                if (process.HasExited || !withWindows.Contains(entry.Id)) continue;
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
