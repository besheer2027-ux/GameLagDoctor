using System.ComponentModel;
using System.Diagnostics;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Journal;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;
using Microsoft.Win32;

namespace GameLagDoctor.Services;

/// <summary>
/// CPU scheduling priority for one running app, and the DirectX high-performance GPU preference.
/// The priority itself cannot outlive the process, so only the GPU value goes in the journal.
/// </summary>
public sealed class ProcessPriorityService : IChangeRestorer
{
    private const string GpuPreferencesKey = @"Software\Microsoft\DirectX\UserGpuPreferences";

    private readonly IRegistryStore registry;
    private readonly ChangeJournalService journal;

    public ProcessPriorityService(IRegistryStore registry, ChangeJournalService journal)
    {
        this.registry = registry;
        this.journal = journal;
        journal.Register(this);
    }

    public bool Handles(ChangeKind kind) =>
        kind is ChangeKind.GpuPreference or ChangeKind.ProcessPriority;

    public void Restore(JournalEntry entry)
    {
        switch (entry.Kind)
        {
            case ChangeKind.GpuPreference:
                if (entry.Existed)
                    registry.WriteString(RegistryHive.CurrentUser, GpuPreferencesKey, entry.Target, entry.PreviousValue ?? string.Empty);
                else
                    registry.DeleteValue(RegistryHive.CurrentUser, GpuPreferencesKey, entry.Target);
                break;
            case ChangeKind.ProcessPriority:
                RestorePriority(entry);
                break;
        }
    }

    /// <summary>Puts the recorded priority back, but only if that exact process is still running.</summary>
    private static void RestorePriority(JournalEntry entry)
    {
        var parts = entry.Target.Split(':', 2);
        if (parts.Length != 2 || !int.TryParse(parts[0], out var processId) || !long.TryParse(parts[1], out var startedTicks)) return;
        if (!Enum.TryParse<ProcessPriorityClass>(entry.PreviousValue, out var priority)) return;
        try
        {
            using var process = Process.GetProcessById(processId);
            if (process.StartTime.ToUniversalTime().Ticks == startedTicks) process.PriorityClass = priority;
        }
        catch (ArgumentException)
        {
            // The app exited on its own; there is nothing to restore.
        }
    }

    /// <summary>Records the current priority first, then raises it. Returns what to tell the user.</summary>
    public IReadOnlyList<OperationMessage> Raise(ProcessInfoItem entry)
    {
        var messages = new List<OperationMessage>();
        try
        {
            using var process = Process.GetProcessById(entry.Id);
            var startedTicks = process.StartTime.ToUniversalTime().Ticks;
            journal.Record(new JournalEntry
            {
                Kind = ChangeKind.ProcessPriority,
                Target = entry.Id + ":" + startedTicks,
                Existed = true,
                PreviousValue = process.PriorityClass.ToString(),
                AppliedValue = ProcessPriorityClass.High.ToString()
            });

            try
            {
                SetPriority(process, ProcessPriorityClass.High);
                messages.Add(new OperationMessage(nameof(S.HighCPUPrioritySetForThe)));
            }
            catch
            {
                try
                {
                    SetPriority(process, ProcessPriorityClass.AboveNormal);
                    messages.Add(new OperationMessage(nameof(S.AboveNormalCPUPrioritySetWindows)));
                }
                catch (Exception priorityError)
                {
                    messages.Add(new OperationMessage(nameof(S.PowerPlanWasAppliedButCPU), priorityError.Message));
                }
            }
        }
        catch (Exception ex)
        {
            messages.Add(new OperationMessage(nameof(S.CouldNotChangeCPUPriority), ex.Message));
        }
        return messages;
    }

    /// <summary>Prefers the high-performance GPU for the next launch of this app.</summary>
    public OperationMessage? PreferHighPerformanceGpu(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return new OperationMessage(nameof(S.GPUPreferenceSkippedBecauseTheApp));
        try
        {
            var previous = registry.Read(RegistryHive.CurrentUser, GpuPreferencesKey, path);
            journal.Record(new JournalEntry
            {
                Kind = ChangeKind.GpuPreference,
                Target = path,
                Existed = previous.Existed,
                PreviousValue = previous.Value,
                AppliedValue = "GpuPreference=2;",
                ValueKind = JournalValueKind.String
            });
            if (!registry.WriteString(RegistryHive.CurrentUser, GpuPreferencesKey, path, "GpuPreference=2;"))
                throw new InvalidOperationException(S.ErrorGpuPreferencesUnavailable);
            return new OperationMessage(nameof(S.HighPerformanceGPUPreferredForThe));
        }
        catch (Exception ex)
        {
            return new OperationMessage(nameof(S.CouldNotSetGPUPreference), ex.Message);
        }
    }

    private static void SetPriority(Process process, ProcessPriorityClass priority)
    {
        try
        {
            process.PriorityClass = priority;
            return;
        }
        catch
        {
            EnableDebugPrivilege();
        }

        var handle = NativeMethods.OpenProcess(NativeMethods.ProcessSetInformation | NativeMethods.ProcessQueryLimitedInformation, false, process.Id);
        if (handle == IntPtr.Zero) throw new Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        try
        {
            if (!NativeMethods.SetPriorityClass(handle, (uint)priority))
                throw new Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        }
        finally { NativeMethods.CloseHandle(handle); }
    }

    private static void EnableDebugPrivilege()
    {
        if (!NativeMethods.OpenProcessToken(NativeMethods.GetCurrentProcess(), NativeMethods.TokenAdjustPrivileges | NativeMethods.TokenQuery, out var token))
            throw new Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        try
        {
            EnablePrivilege(token, "SeDebugPrivilege");
            EnablePrivilege(token, "SeIncreaseBasePriorityPrivilege");
        }
        finally { NativeMethods.CloseHandle(token); }
    }

    private static void EnablePrivilege(IntPtr token, string name)
    {
        if (!NativeMethods.LookupPrivilegeValue(null, name, out var luid))
            throw new Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        var privileges = new TokenPrivileges { Count = 1, Luid = luid, Attributes = NativeMethods.SePrivilegeEnabled };
        if (!NativeMethods.AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero))
            throw new Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        var error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        if (error != 0) throw new Win32Exception(error);
    }
}
