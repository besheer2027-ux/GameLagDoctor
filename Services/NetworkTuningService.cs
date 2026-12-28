using System.Diagnostics;
using System.Net.NetworkInformation;
using GameLagDoctor.Core;
using GameLagDoctor.Core.Journal;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Models;
using Microsoft.Win32;

namespace GameLagDoctor.Services;

/// <summary>
/// Measures connection quality and applies reversible Windows networking tweaks for a gaming
/// session. Every value is recorded in the journal before it is written.
/// </summary>
public sealed class NetworkTuningService : IChangeRestorer
{
    public sealed class Stats
    {
        public string Target = "";
        public int Sent, Received;
        public double Min, Max, Sum, JitterSum;
        public int Last = -1;
        public double Avg => Received == 0 ? 0 : Sum / Received;
        public double LossPct => Sent == 0 ? 0 : 100.0 * (Sent - Received) / Sent;
        public double Jitter => Received < 2 ? 0 : JitterSum / (Received - 1);
        public bool HasData => Received > 0;
    }

    private const string SystemProfile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string InterfaceRoot = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
    private const string QosPolicyName = "GameLagDoctor-Game";
    private const string AdapterPowerTarget = "physical-adapters";

    private static readonly ChangeKind[] NetworkKinds =
    {
        ChangeKind.RegistryValue,
        ChangeKind.ServiceState,
        ChangeKind.AdapterPower,
        ChangeKind.QosPolicy
    };

    private readonly IRegistryStore registry;
    private readonly IPowerShellRunner powerShell;
    private readonly IProcessRunner runner;
    private readonly ChangeJournalService journal;

    public NetworkTuningService(IRegistryStore registry, IPowerShellRunner powerShell, IProcessRunner runner, ChangeJournalService journal)
    {
        this.registry = registry;
        this.powerShell = powerShell;
        this.runner = runner;
        this.journal = journal;
        journal.Register(this);
    }

    public bool Handles(ChangeKind kind) => NetworkKinds.Contains(kind);

    public void Restore(JournalEntry entry)
    {
        switch (entry.Kind)
        {
            case ChangeKind.RegistryValue:
                if (entry.Existed)
                {
                    if (!registry.KeyExists(RegistryHive.LocalMachine, entry.Target)) return;
                    registry.Write(RegistryHive.LocalMachine, entry.Target, entry.Name ?? "", entry.ValueKind, entry.PreviousValue);
                }
                else
                {
                    registry.DeleteValue(RegistryHive.LocalMachine, entry.Target, entry.Name ?? "");
                }
                break;
            case ChangeKind.ServiceState:
                if (entry.PreviousValue == "running")
                    powerShell.RunDetached("Start-Service -Name '" + entry.Target + "' -ErrorAction SilentlyContinue");
                break;
            case ChangeKind.AdapterPower:
                powerShell.RunDetached("Get-NetAdapter -Physical | ForEach-Object { try { Enable-NetAdapterPowerManagement -Name $_.Name -NoRestart -ErrorAction Stop } catch { } }");
                break;
            case ChangeKind.QosPolicy:
                powerShell.RunDetached("Remove-NetQoSPolicy -Name '" + entry.Target + "' -ErrorAction SilentlyContinue");
                break;
        }
    }

    public bool IsApplied => journal.HasAny(NetworkKinds);

    /// <summary>The router that carries the default route, so ping measures the local hop first.</summary>
    public string PickTarget()
    {
        try
        {
            var result = powerShell.Run("(Get-NetRoute -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Sort-Object RouteMetric | Select-Object -First 1).NextHop", 9000);
            var line = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(item => item.Trim())
                .FirstOrDefault(item => item.Count(character => character == '.') == 3 && item.Split('.').All(part => int.TryParse(part, out _)));
            if (!string.IsNullOrWhiteSpace(line)) return line!;
        }
        catch { }
        return "1.1.1.1";
    }

    public Stats Measure(int seconds, string target, Action<Stats>? onSample, CancellationToken token)
    {
        var stats = new Stats { Target = target };
        int? previous = null;
        var clock = Stopwatch.StartNew();
        while (!token.IsCancellationRequested && clock.Elapsed.TotalSeconds < seconds)
        {
            try
            {
                using var ping = new Ping();
                var reply = ping.Send(target, 1500);
                stats.Sent++;
                if (reply.Status == IPStatus.Success)
                {
                    var milliseconds = (int)reply.RoundtripTime;
                    stats.Received++;
                    stats.Sum += milliseconds;
                    if (stats.Received == 1 || milliseconds < stats.Min) stats.Min = milliseconds;
                    if (milliseconds > stats.Max) stats.Max = milliseconds;
                    if (previous.HasValue) stats.JitterSum += Math.Abs(milliseconds - previous.Value);
                    previous = milliseconds;
                    stats.Last = milliseconds;
                }
                else
                {
                    previous = null;
                    stats.Last = -1;
                }
            }
            catch
            {
                stats.Sent++;
                previous = null;
                stats.Last = -1;
            }
            try { onSample?.Invoke(stats); } catch { }
            if (token.WaitHandle.WaitOne(400)) break;
        }
        return stats;
    }

    public string Verdict(Stats stats)
    {
        if (!stats.HasData) return "none";
        if (stats.LossPct >= 3 || stats.Jitter >= 40 || stats.Avg >= 150) return "bad";
        if (stats.LossPct >= 1 || stats.Jitter >= 20 || stats.Avg >= 80) return "ok";
        return "good";
    }

    public IReadOnlyList<OperationMessage> Apply(string? gameExe, bool disableNagle, bool disableThrottle, bool nicPower, bool qos, bool backgroundGuard)
    {
        var messages = new List<OperationMessage>();

        if (disableNagle)
        {
            var changed = 0;
            foreach (var guid in registry.SubKeyNames(RegistryHive.LocalMachine, InterfaceRoot))
            {
                var path = InterfaceRoot + "\\" + guid;
                Capture(path, "TcpAckFrequency");
                Capture(path, "TCPNoDelay");
                if (registry.WriteDword(RegistryHive.LocalMachine, path, "TcpAckFrequency", 1) & registry.WriteDword(RegistryHive.LocalMachine, path, "TCPNoDelay", 1)) changed++;
            }
            messages.Add(changed > 0
                ? new OperationMessage(nameof(S.NagleValuesSavedOnAdapterS), changed)
                : new OperationMessage(nameof(S.NagleCouldNotBeChangedRun)));
        }

        if (disableThrottle)
        {
            Capture(SystemProfile, "NetworkThrottlingIndex");
            Capture(SystemProfile, "SystemResponsiveness");
            var throttling = registry.WriteDword(RegistryHive.LocalMachine, SystemProfile, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF));
            var responsiveness = registry.WriteDword(RegistryHive.LocalMachine, SystemProfile, "SystemResponsiveness", 10);
            messages.Add(throttling && responsiveness
                ? new OperationMessage(nameof(S.NetworkThrottlingValuesSavedWindowsReads))
                : new OperationMessage(nameof(S.WindowsNetworkThrottlingCouldNotBe)));
        }

        if (nicPower && !journal.Contains(ChangeKind.AdapterPower, AdapterPowerTarget, null))
        {
            // Recorded first: if the action half-runs, the entry that puts it back already exists.
            journal.Record(new JournalEntry { Kind = ChangeKind.AdapterPower, Target = AdapterPowerTarget, Existed = true });
            powerShell.RunDetached("Get-NetAdapter -Physical | Where-Object { $_.Status -eq 'Up' } | ForEach-Object { try { Disable-NetAdapterPowerManagement -Name $_.Name -NoRestart -ErrorAction Stop } catch { } }");
            messages.Add(new OperationMessage(nameof(S.AdapterPowerSavingIsTurnedOff)));
        }

        if (backgroundGuard)
        {
            var stopped = 0;
            foreach (var name in new[] { "DoSvc", "wuauserv", "BITS" })
            {
                if (journal.Contains(ChangeKind.ServiceState, name, null)) continue;
                if (!IsRunning(name)) continue;
                journal.Record(new JournalEntry { Kind = ChangeKind.ServiceState, Target = name, Existed = true, PreviousValue = "running" });
                powerShell.RunDetached("Stop-Service -Name '" + name + "' -Force -ErrorAction SilentlyContinue");
                stopped++;
            }
            messages.Add(stopped > 0
                ? new OperationMessage(nameof(S.BackgroundDownloadsPausedForTheSession), stopped)
                : new OperationMessage(nameof(S.NoBackgroundDownloadServiceWasRunning)));
        }

        if (qos)
        {
            if (string.IsNullOrWhiteSpace(gameExe) || !File.Exists(gameExe))
            {
                messages.Add(new OperationMessage(nameof(S.TrafficPriorityQoSNeedsARunning)));
            }
            else
            {
                var safe = gameExe!.Replace("'", "''");
                journal.Record(new JournalEntry { Kind = ChangeKind.QosPolicy, Target = QosPolicyName, Existed = true });
                powerShell.RunDetached("Remove-NetQoSPolicy -Name '" + QosPolicyName + "' -ErrorAction SilentlyContinue; New-NetQoSPolicy -Name '" + QosPolicyName + "' -AppPathNameMatchCondition '" + safe + "' -DSCPAction 46 -NetworkProfile All");
                messages.Add(new OperationMessage(nameof(S.TheGameSTrafficIsMarked)));
            }
        }

        return messages;
    }

    public IReadOnlyList<OperationMessage> Restore()
    {
        var messages = new List<OperationMessage>();

        journal.Restore(ChangeKind.RegistryValue);
        if (!journal.HasAny(ChangeKind.RegistryValue) && messages.Count == 0)
            messages.Add(new OperationMessage(nameof(S.RegistryValuesAreBackToTheir)));

        journal.Restore(ChangeKind.ServiceState);

        var hadAdapterPower = journal.HasAny(ChangeKind.AdapterPower);
        journal.Restore(ChangeKind.AdapterPower);
        if (hadAdapterPower) messages.Add(new OperationMessage(nameof(S.AdapterPowerSavingIsBackOn)));

        var hadQos = journal.HasAny(ChangeKind.QosPolicy);
        journal.Restore(ChangeKind.QosPolicy);
        if (hadQos) messages.Add(new OperationMessage(nameof(S.TheGameSTrafficPriorityRule)));

        return messages;
    }

    /// <summary>Records the current value once, so the first snapshot is the one that gets restored.</summary>
    private void Capture(string path, string name)
    {
        if (journal.Contains(ChangeKind.RegistryValue, path, name)) return;
        var previous = registry.Read(RegistryHive.LocalMachine, path, name);
        journal.Record(new JournalEntry
        {
            Kind = ChangeKind.RegistryValue,
            Target = path,
            Name = name,
            Existed = previous.Existed,
            PreviousValue = previous.Value,
            ValueKind = previous.Kind
        });
    }

    private bool IsRunning(string serviceName)
    {
        try
        {
            var result = runner.Capture("sc.exe", "query " + serviceName, 5000);
            return result.Output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
}
