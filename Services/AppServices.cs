using GameLagDoctor.Core;
using GameLagDoctor.Core.Journal;
using GameLagDoctor.Infrastructure;
using GameLagDoctor.Services;

namespace GameLagDoctor.Services;

/// <summary>
/// Builds the object graph once. Everything above the infrastructure layer receives its
/// dependencies here instead of reaching for WMI, the registry or PowerShell itself.
/// </summary>
public sealed class AppServices
{
    public static AppServices Current { get; } = new();

    public IRegistryStore Registry { get; }
    public IProcessRunner Processes { get; }
    public IPowerShellRunner PowerShell { get; }
    public IWmiClient Wmi { get; }
    public AppSettings Settings { get; }
    public ChangeJournalService Journal { get; }
    public SystemMetricsService Metrics { get; }
    public HardwareDetailsService HardwareDetails { get; }
    public HardwareInfoService Hardware { get; }
    public ProcessCatalogService ProcessCatalog { get; }
    public DiagnosticsService Diagnostics { get; }
    public PowerPlanService PowerPlan { get; }
    public ProcessPriorityService ProcessPriority { get; }
    public NetworkTuningService Network { get; }
    public MaximumPerformanceService MaximumPerformance { get; }
    public PerformanceSessionService Performance { get; }
    public AiAdvisorService Ai { get; }
    public DefenderService Defender { get; }
    public FrameCaptureService Frames { get; }
    public DisplayRefreshService Display { get; }
    public ProcessActivityService Machine { get; }
    public LatencyService Latency { get; }
    public SessionBenchmarkService Benchmark { get; }
    public BackgroundLoadService Background { get; }
    public GameProfileService Profiles { get; }
    public StartupRegistrationService Startup { get; }
    public AutoApplyService AutoApply { get; }
    public SessionTimerService SessionTimer { get; }
    public UpdateService Updates { get; }

    private AppServices()
    {
        Registry = new RegistryStore();
        Processes = new ProcessRunner();
        PowerShell = new PowerShellRunner(Processes);
        Wmi = new WmiClient();
        Settings = new AppSettings(Registry);
        Journal = new ChangeJournalService(AppPaths.JournalFile);
        Metrics = new SystemMetricsService();
        HardwareDetails = new HardwareDetailsService(PowerShell);
        Hardware = new HardwareInfoService(Wmi, Registry, HardwareDetails, Metrics);
        ProcessCatalog = new ProcessCatalogService();
        Diagnostics = new DiagnosticsService(Wmi, PowerShell, Processes, ProcessCatalog, Metrics);
        PowerPlan = new PowerPlanService(Processes, Registry, Journal);
        ProcessPriority = new ProcessPriorityService(Registry, Journal);
        Network = new NetworkTuningService(Registry, PowerShell, Processes, Journal);
        MaximumPerformance = new MaximumPerformanceService(Processes, Registry, Journal, PowerPlan);
        Performance = new PerformanceSessionService(Journal, PowerPlan, ProcessPriority, Network, MaximumPerformance);
        Ai = new AiAdvisorService(Hardware, ProcessCatalog, Network);
        Defender = new DefenderService(Processes);
        Frames = new FrameCaptureService(Processes, Metrics);
        Display = new DisplayRefreshService(new DisplayRefreshReader());
        Machine = new ProcessActivityService();
        Latency = new LatencyService();
        Benchmark = new SessionBenchmarkService(Frames);
        Background = new BackgroundLoadService(Wmi, PowerShell, Journal);
        Profiles = new GameProfileService(AppPaths.ProfilesFile);
        Startup = new StartupRegistrationService(Processes, Registry);
        AutoApply = new AutoApplyService(Profiles, Performance, Frames);
        SessionTimer = new SessionTimerService(Performance, Settings);
        Updates = new UpdateService();
    }

    /// <summary>Restores the saved language before the first window is built.</summary>
    public void LoadPreferences()
    {
        LocalizationService.Current.LoadSaved(Settings.IsEnglish);
    }
}
