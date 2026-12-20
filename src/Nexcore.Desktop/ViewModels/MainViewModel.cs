using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Nexcore.Benchmark;
using Nexcore.Core.Catalog;
using Nexcore.Core.Contracts;
using Nexcore.Core.Migration;
using Nexcore.Core.Navigation;
using Nexcore.Core.Operations;
using Nexcore.Core.Optimization;
using Nexcore.Core.Settings;
using Nexcore.Desktop.Services;
using Nexcore.Hardware.Native;
using Nexcore.Hardware.Providers;
using Nexcore.Monitor;
using Nexcore.Recovery;
using Nexcore.Windows.Services;

namespace Nexcore.Desktop.ViewModels;

public sealed record NavItemVm(
    string Id,
    string Title,
    string IconKey,
    bool IsSelected,
    string RegionHeader = "",
    bool ShowRegionHeader = false);
public sealed record SubTabVm(string ScreenId, string Title, bool IsSelected);
public sealed record KpiCardVm(string Label, string Value, string Subtext, string BadgeText = "");
public sealed record DetailRowVm(string Col1, string Col2, string Col3, string Col4, object? Tag = null);
public sealed record ReadinessCheckItemVm(string Title, string Value, string Tone);

public sealed partial class DebloatChecklistRowVm : ObservableObject
{
    public DebloatCandidateItem Item { get; }
    private readonly Action<DebloatChecklistRowVm> _onToggled;
    private bool _suppressToggle;

    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private bool _isManuallyExcluded;

    public string Id => Item.Id;
    public string DisplayName => Item.DisplayName;
    public string GroupName => Item.GroupName;
    public string Scope => Item.Scope;
    public string RiskLabel => Item.Protected ? "Protegido" : Item.Risk.ToString();
    public bool CanToggle => Item.Eligible && !Item.Protected && Item.ScopeMatches;
    public string EffectiveStatus => Item.Protected
        ? "Bloqueado (Protegido)"
        : !Item.Eligible
            ? Item.StatusReason
            : IsManuallyExcluded
                ? "Excluído manual"
                : IsChecked
                    ? (Item.Risk == RiskLevel.R2 ? "Selecionado (confirmar R2)" : "Selecionado")
                    : "Elegível";

    public DebloatChecklistRowVm(DebloatCandidateItem item, bool isChecked, bool isManuallyExcluded, Action<DebloatChecklistRowVm> onToggled)
    {
        Item = item;
        _isChecked = isChecked;
        _isManuallyExcluded = isManuallyExcluded;
        _onToggled = onToggled;
    }

    partial void OnIsCheckedChanged(bool value)
    {
        OnPropertyChanged(nameof(EffectiveStatus));
        if (!_suppressToggle) _onToggled(this);
    }

    public void SetCheckedSilently(bool checkedVal, bool excludedVal)
    {
        _suppressToggle = true;
        try
        {
            IsChecked = checkedVal;
            IsManuallyExcluded = excludedVal;
        }
        finally
        {
            _suppressToggle = false;
        }
        OnPropertyChanged(nameof(EffectiveStatus));
    }
}

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly LocalSettingsStore _settingsStore;
    private readonly SoundFeedbackService _sound;
    private readonly BrokerHealthClient _brokerClient;
    private readonly SystemInventoryProvider _inventory;
    private readonly AdaptiveMonitorService _monitor;
    private readonly ProcessMonitorProvider _processMonitor;
    private readonly WorkloadBalanceAnalyzer _workload;
    private readonly RecoveryJournalStore _journal;
    private readonly PowerPlanService _powerPlans;
    private readonly TuningCenterService _tuning;
    private readonly DriverCenterService _drivers;
    private readonly DebloatChecklistService _debloat;
    private readonly StartupInventoryService _startup;
    private readonly ServiceInventoryService _services;
    private readonly PrivacyAndRegistryService _privacyRegistry;
    private readonly StorageCleanupService _storageCleanup;
    private readonly AppInventoryService _apps;
    private readonly LatencyAndDiagnosticsService _diagnostics;
    private readonly GamingProfileService _gamingProfiles;
    private readonly BenchmarkSessionService _benchmark;
    private readonly GuidedOptimizationOrchestrator _optimizer;

    private TelemetryFrame? _lastFrame;
    private IntegrityCheckReport _cachedIntegrity;
    private PowerProfileDiagnostics? _cachedPowerDiag;
    private TuningCenterSnapshot? _cachedTuning;
    private DriverCenterSnapshot? _cachedDrivers;
    private IReadOnlyList<OptionalFeatureOrTaskItem> _cachedFeaturesTasks = [];
    private IReadOnlyList<StartupEntryInfo> _cachedStartup = [];
    private IReadOnlyList<WindowsServiceInfo> _cachedServices = [];
    private IReadOnlyList<PrivacyPreferenceItem> _cachedPrivacy = [];
    private IReadOnlyList<RegistryInspectionItem> _cachedRegistry = [];
    private TempScanSummary? _cachedTempScan;
    private IReadOnlyList<InstalledAppInfo> _cachedApps = [];
    private IReadOnlyList<OperationalEventItem> _cachedEvents = [];
    private List<GamingProfile> _cachedGamingProfiles = [];
    private NetworkLatencyResult? _lastNetworkDiag;
    private CaptureValidationResult? _lastCapture;
    private RegistryPolicyDocument? _registryPolicy;
    private CatalogLoadResult? _catalog;

    // Debloat checklist state (preserves manual exclusions per AC68)
    private readonly HashSet<string> _debloatSelectedIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _debloatManualExclusions = new(StringComparer.Ordinal);
    private string _debloatInventoryFingerprint = string.Empty;
    private IReadOnlyList<DebloatCandidateItem> _cachedDebloatItems = [];

    private GuidedOptimizationPlan? _pendingPlan;
    private CancellationTokenSource? _activeOpCts;
    private CancellationTokenSource? _optimizerCts;
    private bool _workloadRecording;
    private bool _disposed;

    public MainViewModel(
        LocalSettingsStore settingsStore,
        SoundFeedbackService sound,
        BrokerHealthClient brokerClient,
        SystemInventoryProvider inventory,
        AdaptiveMonitorService monitor,
        ProcessMonitorProvider processMonitor,
        WorkloadBalanceAnalyzer workload,
        RecoveryJournalStore journal,
        PowerPlanService powerPlans,
        TuningCenterService tuning,
        DriverCenterService drivers,
        DebloatChecklistService debloat,
        StartupInventoryService startup,
        ServiceInventoryService services,
        PrivacyAndRegistryService privacyRegistry,
        StorageCleanupService storageCleanup,
        AppInventoryService apps,
        LatencyAndDiagnosticsService diagnostics,
        GamingProfileService gamingProfiles,
        BenchmarkSessionService benchmark,
        GuidedOptimizationOrchestrator optimizer,
        ActionExecutionService actionExecutor,
        WorkloadRulesService workloadRules,
        SessionAgentService sessionAgent,
        PresentMonLiveCaptureService presentMonLive,
        AdvancedDiagnosticsService advDiag,
        AppUpdaterService updater,
        HardwareMetricsProvider hardwareMetrics,
        SecurityCenterProbeService securityProbe,
        ClamAvEngineService clamAv,
        QuarantineVaultService quarantineVault,
        MaintenanceQueueService maintenanceQueue,
        WindowsRepairService windowsRepair,
        StorageDiagnosticsService storageDiag,
        SelectiveCleanupService selectiveCleanup,
        PostInfectionRecoveryService postInfection,
        OperationOrchestrator orchestrator,
        FunctionHelpCatalog helpCatalog,
        NativeCpuBoostService cpuBoost,
        IndependentDriverCatalogService driverSources,
        NetworkDnsService networkDns,
        GameLibraryService gameLibrary,
        OptionalServicesDebloatService optionalServices,
        PlainLanguageAndHintsCatalog plainCatalog,
        SystemEnergyAndHostService systemEnergy60)
    {
        _settingsStore = settingsStore;
        _sound = sound;
        _brokerClient = brokerClient;
        _inventory = inventory;
        _monitor = monitor;
        _processMonitor = processMonitor;
        _workload = workload;
        _journal = journal;
        _powerPlans = powerPlans;
        _tuning = tuning;
        _drivers = drivers;
        _debloat = debloat;
        _startup = startup;
        _services = services;
        _privacyRegistry = privacyRegistry;
        _storageCleanup = storageCleanup;
        _apps = apps;
        _diagnostics = diagnostics;
        _gamingProfiles = gamingProfiles;
        _benchmark = benchmark;
        _optimizer = optimizer;

        CurrentSettings = _settingsStore.Load();
        ApplySettingsToForm(CurrentSettings);
        LoadCatalogs();

        _cachedIntegrity = _journal.CheckIntegrity();
        _cachedGamingProfiles = _gamingProfiles.LoadProfiles().ToList();
        SyncGamingProfilesCollection();
        InitializeIgnite40Services(actionExecutor, workloadRules, sessionAgent, presentMonLive, advDiag, updater);
        InitializeIgnite51Services(hardwareMetrics, securityProbe, clamAv, quarantineVault, maintenanceQueue, windowsRepair, storageDiag, selectiveCleanup, postInfection);
        InitializeIgnite55Services(orchestrator, helpCatalog, cpuBoost, driverSources, networkDns, gameLibrary, optionalServices);
        InitializeIgnite60Services(plainCatalog, systemEnergy60);

        _monitor.ConfigureIntervals(CurrentSettings.ActiveSampleIntervalMs, CurrentSettings.BackgroundSampleIntervalMs);
        _monitor.FrameUpdated += OnTelemetryFrameUpdated;

        BuildNavigation("overview", "F01");
        InitializeSystemStatus();
        _monitor.Start();
    }

    public event EventHandler? ScreenChanged;

    // Navigation & Search
    public ObservableCollection<NavItemVm> PrimaryNavItems { get; } = [];
    public ObservableCollection<SubTabVm> SubTabs { get; } = [];
    public ObservableCollection<ScreenDescriptor> SearchResults { get; } = [];
    public ObservableCollection<KpiCardVm> KpiCards { get; } = [];
    public ObservableCollection<DetailRowVm> DetailRows { get; } = [];

    // CPU Core Parking (CP01) & Power Profiles (CP02)
    public ObservableCollection<LogicalCoreTile> LogicalCoreTiles { get; } = [];
    public ObservableCollection<PowerSettingRow> PowerPreviewRows { get; } = [];
    public ObservableCollection<PowerGateCheck> PowerGates { get; } = [];

    // Debloat Granular Checklist (F07)
    public ObservableCollection<DebloatChecklistRowVm> DebloatChecklistRows { get; } = [];

    // Gaming & Live (F13) + Workload (WB01)
    public ObservableCollection<GamingProfile> GamingProfiles { get; } = [];
    public ObservableCollection<DetectedWorkloadApp> DetectedLiveApps { get; } = [];
    public ObservableCollection<ReadinessCheckItemVm> GamingChecklist { get; } = [];
    public ObservableCollection<double> WorkloadSparkline { get; } = [];
    public ObservableCollection<string> WorkloadRecommendations { get; } = [];

    // Guided Flow OP01 -> OP02 -> OP03
    public ObservableCollection<GuidedPlanWorkUnit> PlanActionableUnits { get; } = [];
    public ObservableCollection<GuidedPlanWorkUnit> PlanExcludedUnits { get; } = [];
    public ObservableCollection<string> LoaderCompletedItems { get; } = [];
    public ObservableCollection<OptimizationReportItem> ReportChangedItems { get; } = [];
    public ObservableCollection<OptimizationReportItem> ReportUnchangedItems { get; } = [];
    public ObservableCollection<OptimizationReportItem> ReportReversibleItems { get; } = [];
    public ObservableCollection<BeforeAfterMetricRow> ReportBeforeAfterRows { get; } = [];

    [ObservableProperty] private string _currentAreaId = "overview";
    [ObservableProperty] private string _currentScreenId = "F01";
    [ObservableProperty] private string _breadcrumbText = "Início / Visão geral";
    [ObservableProperty] private string _screenTitle = "Visão geral";
    [ObservableProperty] private string _screenSubtitle = "Monitoramento e ações independentes • sem alteração automática";
    [ObservableProperty] private string _primaryActionLabel = "Otimizar agora";
    [ObservableProperty] private string _nextStepHint = "Diagnóstico antes de qualquer mudança.";
    [ObservableProperty] private bool _isSettingsSelected;
    [ObservableProperty] private bool _hasMultipleSubTabs;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _isSearchDropdownOpen;
    [ObservableProperty] private string _freshnessBadge = "Coletando dados reais...";

    // View visibility flags
    [ObservableProperty] private bool _isDashboardView = true;
    [ObservableProperty] private bool _isCpuParkingView;
    [ObservableProperty] private bool _isCpuEnergyView;
    [ObservableProperty] private bool _isDebloatChecklistView;
    [ObservableProperty] private bool _isGamingProfilesView;
    [ObservableProperty] private bool _isWorkloadView;
    [ObservableProperty] private bool _isBenchmarkView;
    [ObservableProperty] private bool _isDriversView;
    [ObservableProperty] private bool _isRecoveryView;
    [ObservableProperty] private bool _isSettingsView;
    [ObservableProperty] private bool _isStandardDetailView;

    // Início (F01) — Strictly NO core parking, energy, or tuning controls (dashboard_excludes)
    [ObservableProperty] private string _cpuValueText = "N/D";
    [ObservableProperty] private double _cpuFillPercent;
    [ObservableProperty] private string _cpuSubText = "Uso geral • Win32";
    [ObservableProperty] private string _gpuValueText = "N/D";
    [ObservableProperty] private double _gpuFillPercent;
    [ObservableProperty] private string _gpuSubText = "Motor 3D • driver-free";
    [ObservableProperty] private string _ramValueText = "N/D";
    [ObservableProperty] private double _ramFillPercent;
    [ObservableProperty] private string _ramSubText = "Aguardando memória...";
    [ObservableProperty] private string _diskValueText = "N/D";
    [ObservableProperty] private double _diskFillPercent;
    [ObservableProperty] private string _diskSubText = "Aguardando disco...";

    [ObservableProperty] private string _homeProcessesCountText = "Coletando...";
    [ObservableProperty] private string _homeProcessesDetailText = "Janela monotônica PID + StartTime UTC";
    [ObservableProperty] private string _homeAppsCountText = "Carregando...";
    [ObservableProperty] private string _homeDriversMissingText = "Inspecionando PnP offline...";
    [ObservableProperty] private string _homeDriversUpdatesText = "A consultar no Windows Update (sob demanda)";

    // CPU Core Parking (CP01)
    [ObservableProperty] private string _cpPhysicalCoresText = "N/D";
    [ObservableProperty] private string _cpLogicalCoresText = "N/D";
    [ObservableProperty] private string _cpUnparkedText = "N/D";
    [ObservableProperty] private string _cpParkedText = "N/D";
    [ObservableProperty] private double _cpUnparkedPercent;
    [ObservableProperty] private double _cpParkedPercent;
    [ObservableProperty] private string _cpTopologySummary = "Topologia • consulta por CPU Set";
    [ObservableProperty] private string _cpSourceSummary = "Parked por CPU Set (GetSystemCpuSetInformation), nunca por uso de CPU.";
    [ObservableProperty] private string _cpActivePlanText = "N/D";
    [ObservableProperty] private string _cpParkingActionSummary = "Somente perfil compatível CA; revisão obrigatória antes de aplicar.";
    [ObservableProperty] private double _cpMinCoresPercent;

    // CPU Energy (CP02)
    [ObservableProperty] private string _selectedPowerProfileId = "maximum_ac";
    [ObservableProperty] private string _energyAcStatusText = "Verificando alimentação...";
    [ObservableProperty] private string _energyActivePlanText = "N/D";
    [ObservableProperty] private string _energyMaxStatusSummary = "Ação candidata em modo prévia (power_profiles.json: default=read_only).";

    // Debloat Checklist (F07)
    [ObservableProperty] private string _selectedDebloatPreset = "Personalizado";
    [ObservableProperty] private string _debloatSelectionSummary = "0 selecionados • selecionar não executa";
    [ObservableProperty] private string _debloatReviewButtonLabel = "Revisar plano (0)";
    [ObservableProperty] private int _debloatSelectedCount;
    [ObservableProperty] private int _debloatManualExclusionCount;

    // Detail Table (Standard Views)
    [ObservableProperty] private string _col1Header = "Item";
    [ObservableProperty] private string _col2Header = "Detalhe";
    [ObservableProperty] private string _col3Header = "Estado";
    [ObservableProperty] private string _col4Header = "Política / Origem";
    [ObservableProperty] private DetailRowVm? _selectedDetailRow;

    // Gaming (F13), Benchmark (F15), Workload (WB01)
    [ObservableProperty] private GamingProfile? _selectedGamingProfile;
    [ObservableProperty] private int _selectedBenchmarkConditionIndex;
    [ObservableProperty] private string _workloadDiagnosisLabel = "Inconclusivo";
    [ObservableProperty] private string _workloadEvidenceText = "Nenhuma captura iniciada. Dados ausentes não são interpretados como zero.";
    [ObservableProperty] private string _workloadTimelineStatus = "Aguardando observação passiva sincronizada.";
    [ObservableProperty] private string _wbMetricsStripText = "CPU: N/D · GPU 3D: N/D · Encoder: N/D · VRAM: N/D · RAM: N/D · Disco: N/D";
    [ObservableProperty] private bool _isWorkloadObserving;

    // Drivers (F19 / DR02-DR05)
    [ObservableProperty] private string _driverWuaBannerText = "Diagnóstico offline via SetupAPI/CfgMgr32. Consultas WUA ocorrem somente sob demanda.";
    [ObservableProperty] private bool _isDriverScanBusy;

    // Advanced Expander & Settings (F18)
    [ObservableProperty] private bool _isAdvancedExpanded;
    [ObservableProperty] private string _advancedCapabilitySummary = "Carregando diagnóstico de plataforma...";
    [ObservableProperty] private string _brokerStatusText = "Não verificado";
    [ObservableProperty] private string _migrationStatusText = string.Empty;

    [ObservableProperty] private UserSettings _currentSettings;
    [ObservableProperty] private bool _isPurpleThemeSelected = true;
    [ObservableProperty] private bool _isDarkThemeSelected;
    [ObservableProperty] private bool _isLightThemeSelected;
    [ObservableProperty] private bool _isContrastThemeSelected;
    [ObservableProperty] private bool _isOsHighContrastNoticeVisible;
    [ObservableProperty] private int _selectedAnimationIndex;
    [ObservableProperty] private bool _soundOptInEnabled;
    [ObservableProperty] private bool _silenceDuringGaming = true;
    [ObservableProperty] private int _retentionDays = 30;
    [ObservableProperty] private int _activeIntervalMs = 2000;

    // OP01 Plan Preview Modal
    [ObservableProperty] private bool _isPlanPreviewModalOpen;
    [ObservableProperty] private string _planPreviewSummary = string.Empty;
    [ObservableProperty] private string _planPreviewHash = string.Empty;

    // OP02 Loader Modal (indeterminate during discovery; work-unit % capped at 99% until terminal)
    [ObservableProperty] private bool _isLoaderModalOpen;
    [ObservableProperty] private bool _loaderIsIndeterminate = true;
    [ObservableProperty] private int _loaderPercent;
    [ObservableProperty] private string _loaderPercentLabel = "Descobrindo...";
    [ObservableProperty] private string _loaderPhaseBadge = "Descoberta";
    [ObservableProperty] private string _loaderStepTitle = "Analisando estado do sistema";
    [ObservableProperty] private string _loaderSubtask = "Coleta somente leitura...";
    [ObservableProperty] private string _loaderElapsedLabel = "0.0s decorrido";
    [ObservableProperty] private string _loaderUnitsLabel = "Unidades: 0 verificadas / 0 tentadas";
    [ObservableProperty] private string _loaderSecurityStatus = "Somente leitura • Sem alteração automática";
    [ObservableProperty] private bool _loaderCanCancel = true;

    // OP03 Final Report Modal
    [ObservableProperty] private bool _isReportModalOpen;
    [ObservableProperty] private string _reportExecutiveSummary = string.Empty;
    [ObservableProperty] private string _reportMetaLine = string.Empty;
    [ObservableProperty] private string _reportRebootLine = "Nenhuma reinicialização necessária.";

    // Generic Preview / Info Modal & Toast
    [ObservableProperty] private bool _isModalOpen;
    [ObservableProperty] private string _modalTitle = string.Empty;
    [ObservableProperty] private string _modalBody = string.Empty;
    [ObservableProperty] private string _modalRiskBadge = "R0 • Somente leitura";
    [ObservableProperty] private string _modalConfirmLabel = "Confirmar";
    [ObservableProperty] private bool _modalCanConfirm;
    [ObservableProperty] private string _toastMessage = string.Empty;
    [ObservableProperty] private bool _isToastVisible;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _footerStatusText = "Alterações requerem prévia, compatibilidade e confirmação.";

    private Func<Task>? _pendingModalConfirmAction;

    public bool ShouldAnimateTransitions
    {
        get
        {
            if (IsWorkloadObserving || SystemParameters.HighContrast) return false;
            if ((Application.Current as App)?.EffectiveTheme == AppThemeMode.Contrast) return false;
            return CurrentSettings.Animations switch
            {
                AnimationPreference.Reduced => false,
                AnimationPreference.Enabled => true,
                _ => SystemParameters.ClientAreaAnimation
            };
        }
    }

    public void NotifyOsHighContrastChanged(bool isHighContrast)
    {
        IsOsHighContrastNoticeVisible = isHighContrast;
        if (isHighContrast)
        {
            ShowToast("Alto contraste do Windows ativo: IGNITE aplicou automaticamente o tema Alto contraste (P&B).");
        }
        else
        {
            ShowToast($"Alto contraste do Windows desativado: tema preferido ({CurrentSettings.Theme}) restaurado.");
        }
    }

    partial void OnSearchQueryChanged(string value)
    {
        SearchResults.Clear();
        if (string.IsNullOrWhiteSpace(value))
        {
            IsSearchDropdownOpen = false;
            return;
        }
        foreach (var item in NavigationRegistry.Search(value).Take(8)) SearchResults.Add(item);
        IsSearchDropdownOpen = SearchResults.Count > 0;
    }

    private void LoadCatalogs()
    {
        try
        {
            string baseDir = AppContext.BaseDirectory;
            string actionsPath = Path.Combine(baseDir, "catalog", "actions.json");
            string regPath = Path.Combine(baseDir, "catalog", "registry_policy.json");

            if (File.Exists(actionsPath)) _catalog = CatalogLoader.LoadActionsFromJson(File.ReadAllText(actionsPath));
            if (File.Exists(regPath)) _registryPolicy = CatalogLoader.LoadRegistryPolicyFromJson(File.ReadAllText(regPath));
        }
        catch { /* fail closed */ }
    }

    private void InitializeSystemStatus()
    {
        var inv = _inventory.GetInventory();
        IsOsHighContrastNoticeVisible = SystemParameters.HighContrast;
        bool legacyExists = Directory.Exists(BrandMigrationService.GetLegacyNexcoreDataDirectory());
        MigrationStatusText = legacyExists
            ? $"Dados migrados para {BrandMigrationService.GetIgniteDataDirectory()} (pasta legada NEXCORE preservada)."
            : $"Diretório de dados IGNITE ativo em {BrandMigrationService.GetIgniteDataDirectory()}.";

        string elevLabel = inv.IsElevated ? "Administrador" : "Usuário padrão";
        FooterStatusText = $"Nenhuma alteração acontece sem sua confirmação.  •  IGNITE v6.0.4  •  {inv.OsCaption} (Build {inv.OsBuild})  •  {elevLabel}";
        RefreshAdvancedCapabilitySummary();
    }

    private void RefreshAdvancedCapabilitySummary()
    {
        var inv = _inventory.GetInventory();
        AdvancedCapabilitySummary =
            $"SO: {inv.OsCaption} ({inv.OsEdition}, Build {inv.OsBuild}, {inv.DisplayVersion}, {inv.Architecture})\n" +
            $"CPU: {inv.CpuName} ({inv.PhysicalCores}C / {inv.LogicalProcessors}T) | RAM: {inv.TotalRamGb:F2} GB | VM: {(inv.IsVirtualMachine ? "Sim" : "Não")}\n" +
            $"Plataforma: {(inv.IsSupportedPlatform ? "Suportado" : "Restrito")} — {inv.SupportReason}\n" +
            $"Catálogo: {(_catalog?.Actions.Count ?? 0)} ações (deny-by-default) | Registro: {_registryPolicy?.DefaultMode ?? "deny_write"} | AdminBroker: {BrokerStatusText}\n" +
            $"Journal SQLite WAL: {(_cachedIntegrity.IsHealthy ? "Íntegro" : "Alerta")} ({_cachedIntegrity.TotalSnapshots} snapshots, {_cachedIntegrity.TotalJournalEntries} registros, {_cachedIntegrity.InterruptedOperations} interrompidos)";
    }

    private void BuildNavigation(string areaId, string screenId)
    {
        CurrentAreaId = areaId;
        CurrentScreenId = screenId;
        IsSettingsSelected = areaId == "settings";

        PrimaryNavItems.Clear();
        string? lastRegion = null;
        foreach (var area in NavigationRegistry.PrimaryAreas)
        {
            bool showHeader = !string.Equals(lastRegion, area.SidebarRegion, StringComparison.Ordinal);
            lastRegion = area.SidebarRegion;
            PrimaryNavItems.Add(new NavItemVm(area.Id, area.Title, area.IconKey, area.Id == areaId, area.SidebarRegion, showHeader));
        }

        SubTabs.Clear();
        var areaScreens = NavigationRegistry.GetScreensForArea(areaId);
        HasMultipleSubTabs = areaScreens.Count > 1;
        foreach (var s in areaScreens)
        {
            SubTabs.Add(new SubTabVm(s.Id, s.Title, s.Id == screenId));
        }

        var activeArea = NavigationRegistry.GetArea(areaId);
        var descriptor = NavigationRegistry.GetScreen(screenId);
        BreadcrumbText = $"{activeArea.Title} / {descriptor.Title}";
        ScreenTitle = descriptor.Title;
        ScreenSubtitle = descriptor.Subtitle;
        PrimaryActionLabel = descriptor.PrimaryActionLabel;
        NextStepHint = descriptor.NextStepHint;

        IsDashboardView = screenId == "F01";
        IsCpuParkingView = screenId == "CP01";
        IsCpuEnergyView = screenId == "CP02";
        IsCpuBoostView = screenId == "F20";
        IsMonitoring40View = screenId == "F21";
        IsFpsHudView = screenId == "F22";
        IsAdvancedDiagView = screenId == "F24";
        IsBackgroundAgentView = screenId == "F23";
        IsAppUpdatesView = screenId == "F25";
        IsDebloatChecklistView = screenId == "F07";
        IsGamingProfilesView = screenId == "F13";
        IsGameLibraryView = screenId == "F32";
        IsWorkloadView = screenId == "WB01";
        IsBenchmarkView = screenId == "F15";
        IsDriversView = screenId is "F19" or "DR02" or "DR03" or "DR04" or "DR05";
        IsDriverSourcesView = screenId == "DR06";
        IsNetworkView = screenId is "F31" or "F31_DNS" or "F31_DIAG" or "F31_HIST";
        IsNetOverviewPanel = screenId == "F31";
        IsNetDnsPanel = screenId == "F31_DNS";
        IsNetDiagPanel = screenId == "F31_DIAG";
        IsNetHistoryPanel = screenId == "F31_HIST";
        IsRecoveryView = screenId == "F17";
        IsSettingsView = screenId == "F18";
        IsHealthOverviewView = screenId == "F26";
        IsHealthSecurityView = screenId == "F27";
        IsHealthRepairView = screenId == "F28";
        IsHealthCleanupView = screenId == "F29_CLEAN";
        IsHealthDiagnosticsView = screenId == "F29";
        IsSystemEnergy60Visible = screenId is "F16" or "F09";
        IsStandardDetailView = !IsDashboardView && !IsCpuParkingView && !IsCpuEnergyView && !IsCpuBoostView &&
                               !IsDebloatChecklistView && !IsGamingProfilesView && !IsGameLibraryView && !IsWorkloadView && !IsSettingsView &&
                               !IsMonitoring40View && !IsFpsHudView && !IsAdvancedDiagView && !IsBackgroundAgentView && !IsAppUpdatesView &&
                               !IsDriverSourcesView && !IsNetworkView &&
                               !IsHealthOverviewView && !IsHealthSecurityView && !IsHealthRepairView && !IsHealthCleanupView && !IsHealthDiagnosticsView;
        SelectedDetailRow = null;
        UpdateContextualHelpForScreen(descriptor.AreaTitle, screenId);

        RefreshCurrentScreenView(rebuildRows: true);
        _ = LoadModuleInventoryAsync(screenId);
        ScreenChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SelectArea(string areaId)
    {
        var screens = NavigationRegistry.GetScreensForArea(areaId);
        if (screens.Count == 0) return;
        BuildNavigation(areaId, screens[0].Id);
    }

    [RelayCommand]
    private void SelectScreen(string screenId)
    {
        var desc = NavigationRegistry.GetScreen(screenId);
        // Stay inside the current area (e.g., Desempenho > Debloat e limpeza) when the screen belongs to it
        var curArea = NavigationRegistry.GetArea(CurrentAreaId);
        string targetAreaId = curArea.ScreenIds.Contains(desc.Id, StringComparer.OrdinalIgnoreCase)
            ? curArea.Id
            : desc.AreaId;
        BuildNavigation(targetAreaId, desc.Id);
        SearchQuery = string.Empty;
        IsSearchDropdownOpen = false;
    }

    [RelayCommand]
    private void OpenSettings() => BuildNavigation("settings", "F18");

    [RelayCommand]
    private async Task RefreshNowAsync()
    {
        await _orchestrator.RunAsync(
            "ui.refresh",
            "Atualizar telemetria e tela",
            "ui_refresh",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Capturando snapshot sincronizado (CPU/GPU/RAM/Disco/Processos)…", 35, 1, 3, 0);
                _monitor.CaptureNow(true);
                ctx.CancellationToken.ThrowIfCancellationRequested();

                ctx.Report(OperationStage.Executing, "Atualizando inventário da tela atual…", 75, 2, 3, 1);
                await LoadModuleInventoryCoreAsync(CurrentScreenId, ctx.CancellationToken).ConfigureAwait(false);

                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    "Telemetria e inventário da tela atual atualizados.", 3, 3, 3, TimeSpan.Zero, TimeSpan.Zero);
            });
        ShowToast("Telemetria e inventário da tela atual atualizados.");
    }

    // --- 4-Theme Live Switcher (AC71, docs/31_THEMES.md) ---

    [RelayCommand]
    private void SelectTheme(string themeName)
    {
        var mode = themeName.ToLowerInvariant() switch
        {
            "dark" => AppThemeMode.Dark,
            "light" => AppThemeMode.Light,
            "contrast" => AppThemeMode.Contrast,
            _ => AppThemeMode.Purple
        };

        UpdateThemeSelectionFlags(mode);
        var updated = CurrentSettings with { Theme = mode };
        CurrentSettings = updated.Normalized();
        _settingsStore.Save(CurrentSettings);
        (Application.Current as App)?.ApplyTheme(CurrentSettings.Theme);
        IsOsHighContrastNoticeVisible = SystemParameters.HighContrast;

        ShowToast(SystemParameters.HighContrast
            ? $"Preferência ({themeName}) salva; Alto contraste do Windows permanece prevalecendo."
            : $"Tema '{FormatThemeLabel(mode)}' aplicado sem reiniciar.");
    }

    private void UpdateThemeSelectionFlags(AppThemeMode mode)
    {
        IsPurpleThemeSelected = mode == AppThemeMode.Purple;
        IsDarkThemeSelected = mode == AppThemeMode.Dark;
        IsLightThemeSelected = mode == AppThemeMode.Light;
        IsContrastThemeSelected = mode == AppThemeMode.Contrast;
    }

    private static string FormatThemeLabel(AppThemeMode m) => m switch
    {
        AppThemeMode.Dark => "Escuro",
        AppThemeMode.Light => "Claro",
        AppThemeMode.Contrast => "Alto contraste (P&B)",
        _ => "Roxo (padrão)"
    };

    // --- Guided Optimization Flow OP01 (Prévia) -> OP02 (Execução) -> OP03 (Resultado) ---

    private int _optimizeBusyGate;
    private long _activeOptimizeRunId;

    private async Task InvokeUiSafeAsync(Action action)
    {
        if (_disposed) return;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return;
        try
        {
            if (dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                await dispatcher.InvokeAsync(action).Task.ConfigureAwait(false);
            }
        }
        catch (TaskCanceledException) { /* window shutting down */ }
        catch (OperationCanceledException) { /* window shutting down */ }
    }

    private static void LogStructuredUiError(string operationId, long runId, string? correlationId, Exception ex)
    {
        try
        {
            string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IGNITE", "logs");
            Directory.CreateDirectory(logDir);
            string logPath = Path.Combine(logDir, "ignite_errors.jsonl");
            // Rotate if > 2 MiB to prevent unbounded disk growth
            if (File.Exists(logPath) && new FileInfo(logPath).Length > 2 * 1024 * 1024)
            {
                string backup = logPath + ".1";
                File.Move(logPath, backup, overwrite: true);
            }

            // P1-2 fix: redact user/machine PII via SafetyPolicy.RedactSensitiveText and include redacted stack trace + correlationId!
            string safeMsg = Nexcore.Core.Safety.SafetyPolicy.RedactSensitiveText(
                (ex.Message ?? "").Replace('\r', ' ').Replace('\n', ' '),
                Environment.UserName,
                Environment.MachineName);
            string rawStack = ex.StackTrace ?? "";
            if (rawStack.Length > 2048) rawStack = rawStack[..2048];
            string safeStack = Nexcore.Core.Safety.SafetyPolicy.RedactSensitiveText(
                rawStack,
                Environment.UserName,
                Environment.MachineName);

            string line = System.Text.Json.JsonSerializer.Serialize(new
            {
                utc = DateTimeOffset.UtcNow.ToString("O"),
                operation_id = operationId,
                run_id = runId,
                correlation_id = string.IsNullOrWhiteSpace(correlationId) ? "none" : correlationId,
                exception_type = ex.GetType().Name,
                message = safeMsg,
                stack_trace = safeStack
            });
            File.AppendAllText(logPath, line + Environment.NewLine);
        }
        catch { /* never throw from error logger */ }
    }

    /// <summary>
    /// B01/B02 fix: STA-safe, runId-correlated, latest-wins coalescing progress reporter.
    /// NEVER mutates WPF-bound ObservableCollections or properties on a ThreadPool thread!
    /// </summary>
    private sealed class StaSafeFlowProgress : IProgress<GuidedStepProgress>
    {
        private readonly MainViewModel _vm;
        private readonly long _runId;
        private readonly OperationContext? _opCtx;
        private GuidedStepProgress? _latest;
        private int _dispatchScheduled;

        public StaSafeFlowProgress(MainViewModel vm, long runId, OperationContext? opCtx)
        {
            _vm = vm;
            _runId = runId;
            _opCtx = opCtx;
        }

        public void Report(GuidedStepProgress value)
        {
            if (value is null || _vm._disposed) return;
            if (Volatile.Read(ref _vm._activeOptimizeRunId) != _runId) return;

            _opCtx?.Report(
                value.PhaseState == FlowPhaseState.Discovering ? OperationStage.Analyzing : OperationStage.Executing,
                $"{value.StepTitle}: {value.Subtask}",
                value.IsIndeterminate ? null : value.Percent,
                value.AttemptedUnits,
                value.TotalUnits,
                value.VerifiedUnits);

            Interlocked.Exchange(ref _latest, value);
            if (Interlocked.CompareExchange(ref _dispatchScheduled, 1, 0) != 0)
                return;

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            {
                Interlocked.Exchange(ref _dispatchScheduled, 0);
                return;
            }

            if (dispatcher.CheckAccess())
            {
                DrainOnUiThread();
            }
            else
            {
                dispatcher.BeginInvoke(DrainOnUiThread, System.Windows.Threading.DispatcherPriority.Normal);
            }
        }

        private void DrainOnUiThread()
        {
            try
            {
                Interlocked.Exchange(ref _dispatchScheduled, 0);
                var p = Interlocked.Exchange(ref _latest, null);
                if (p is null || _vm._disposed || Volatile.Read(ref _vm._activeOptimizeRunId) != _runId)
                    return;

                _vm.ApplyFlowProgressOnUiThread(p);
            }
            catch
            {
                // Fail-closed: never allow UI progress callback to tear down the process
            }
        }
    }

    private void ApplyFlowProgressOnUiThread(GuidedStepProgress p)
    {
        LoaderIsIndeterminate = p.IsIndeterminate;
        LoaderPercent = p.Percent ?? 0;
        LoaderPercentLabel = p.IsIndeterminate ? "Descobrindo..." : $"{p.Percent ?? 0}%";
        LoaderPhaseBadge = p.PhaseState switch
        {
            FlowPhaseState.Discovering => "Descoberta (somente leitura)",
            FlowPhaseState.Preparing => "Preparando snapshot",
            FlowPhaseState.Applying => "Aplicando unidades seguras",
            FlowPhaseState.Verifying => "Verificando integridade",
            FlowPhaseState.Done => "Concluído",
            FlowPhaseState.Partial => "Parcial",
            FlowPhaseState.Cancelled => "Cancelado",
            _ => p.PhaseState.ToString()
        };
        LoaderStepTitle = p.StepTitle;
        LoaderSubtask = p.Subtask;
        LoaderElapsedLabel = p.ElapsedLabel;
        LoaderUnitsLabel = p.TotalUnits.HasValue
            ? $"Unidades: {p.VerifiedUnits} verificada(s) / {p.AttemptedUnits} tentada(s) de {p.TotalUnits.Value}"
            : "Unidades: descobrindo escopo...";
        LoaderSecurityStatus = p.SecurityStatus;
        LoaderCanCancel = p.CanCancel;

        LoaderCompletedItems.Clear();
        foreach (string item in p.CompletedItems) LoaderCompletedItems.Add(item);
    }

    [RelayCommand]
    private async Task OpenOptimizePreviewAsync()
    {
        // B01/B02 fix: atomic reentrancy guard (eliminates double-click races and duplicate executions)
        if (IsLoaderModalOpen || IsPlanPreviewModalOpen) return;
        if (Interlocked.CompareExchange(ref _optimizeBusyGate, 1, 0) != 0) return;

        long runId = Interlocked.Increment(ref _activeOptimizeRunId);
        var localCts = new CancellationTokenSource();
        var prevCts = Interlocked.Exchange(ref _optimizerCts, localCts);
        try { prevCts?.Dispose(); } catch (ObjectDisposedException) { }

        try
        {
            IsLoaderModalOpen = true;
            IsPlanPreviewModalOpen = false;
            IsReportModalOpen = false;
            LoaderIsIndeterminate = true;
            LoaderPercent = 0;
            LoaderPercentLabel = "Descobrindo...";
            LoaderPhaseBadge = "Análise (somente leitura)";
            LoaderStepTitle = "Analisando seu computador";
            LoaderSubtask = "Verificando opções seguras antes de montar o plano...";
            LoaderUnitsLabel = "Etapas: verificando itens...";
            LoaderCanCancel = true;
            LoaderCompletedItems.Clear();

            var outcome = await _orchestrator.RunAsync(
                "optimize.preview",
                "Analisar otimizações seguras",
                "guided_optimize",
                isHeavyOperation: true,
                canCancelSafely: true,
                async ctx =>
                {
                    var progress = CreateFlowProgressReporter(runId, ctx);
                    try
                    {
                        var conflicts = _lastFrame?.ConflictingOptimizers ?? [];
                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(localCts.Token, ctx.CancellationToken);
                        var prepared = await _optimizer.PreparePlanAsync(
                            "Otimização Geral Segura",
                            CurrentSettings.RetentionDays,
                            conflicts,
                            progress,
                            linked.Token).ConfigureAwait(false);

                        await InvokeUiSafeAsync(() =>
                        {
                            if (Volatile.Read(ref _activeOptimizeRunId) != runId) return;
                            _pendingPlan = prepared;
                            PlanActionableUnits.Clear();
                            foreach (var u in prepared.ActionableUnits) PlanActionableUnits.Add(u);
                            PlanExcludedUnits.Clear();
                            foreach (var e in prepared.ExcludedOrBlockedUnits) PlanExcludedUnits.Add(e);

                            PlanPreviewSummary = prepared.Summary;
                            PlanPreviewHash = "Verificado • pronto para confirmar";

                            IsLoaderModalOpen = false;
                            IsPlanPreviewModalOpen = true;
                        }).ConfigureAwait(false);

                        return new OperationRunOutcome(
                            ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                            $"Prévia OP01 pronta: {prepared.ActionableUnits.Count} unidade(s) elegível(is).",
                            prepared.ActionableUnits.Count, prepared.ActionableUnits.Count, Math.Max(1, prepared.ActionableUnits.Count),
                            TimeSpan.Zero, TimeSpan.Zero);
                    }
                    catch (OperationCanceledException)
                    {
                        await InvokeUiSafeAsync(() =>
                        {
                            IsLoaderModalOpen = false;
                            ShowToast("Descoberta cancelada com segurança; nenhuma alteração foi feita.");
                        }).ConfigureAwait(false);
                        throw;
                    }
                    catch (Exception ex)
                    {
                        LogStructuredUiError("optimize.preview", runId, ctx.OperationId, ex);
                        await InvokeUiSafeAsync(() =>
                        {
                            IsLoaderModalOpen = false;
                            OpenInfoModal("Falha na Descoberta (OP01)", "Erro Controlado",
                                $"Não foi possível montar o plano de otimização (run #{runId}): {ex.Message}");
                        }).ConfigureAwait(false);
                        return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Failed, ex.Message, 0, 0, null, TimeSpan.Zero, TimeSpan.Zero);
                    }
                });

            // B02 fix: explicitly consume OperationRunOutcome when blocked/rejected by orchestrator
            if (outcome.FinalStage is OperationStage.Blocked or OperationStage.Failed or OperationStage.Cancelled)
            {
                await InvokeUiSafeAsync(() =>
                {
                    IsLoaderModalOpen = false;
                    if (outcome.FinalStage == OperationStage.Blocked)
                        ShowToast(outcome.Summary);
                });
            }
        }
        catch (Exception ex)
        {
            LogStructuredUiError("optimize.preview.outer", runId, null, ex);
            await InvokeUiSafeAsync(() =>
            {
                IsLoaderModalOpen = false;
                OpenInfoModal("Falha na Descoberta (OP01)", "Erro Controlado",
                    $"Erro inesperado durante a análise (run #{runId}): {ex.Message}");
            });
        }
        finally
        {
            // P1-1 fix: release CTS safely + clear busy gate unconditionally even on Dispatcher shutdown!
            try
            {
                if (IsLoaderModalOpen && !IsPlanPreviewModalOpen)
                {
                    await InvokeUiSafeAsync(() => IsLoaderModalOpen = false);
                }
            }
            finally
            {
                Interlocked.CompareExchange(ref _optimizerCts, null, localCts);
                try { localCts.Dispose(); } catch (ObjectDisposedException) { }
                Interlocked.Exchange(ref _optimizeBusyGate, 0);
            }
        }
    }

    [RelayCommand]
    private void ClosePlanPreviewModal()
    {
        IsPlanPreviewModalOpen = false;
        _pendingPlan = null;
    }

    [RelayCommand]
    private async Task ConfirmAndExecutePlanAsync()
    {
        if (_pendingPlan is null || IsLoaderModalOpen) return;
        if (Interlocked.CompareExchange(ref _optimizeBusyGate, 1, 0) != 0) return;

        long runId = Interlocked.Increment(ref _activeOptimizeRunId);
        var localCts = new CancellationTokenSource();
        var prevCts = Interlocked.Exchange(ref _optimizerCts, localCts);
        try { prevCts?.Dispose(); } catch (ObjectDisposedException) { }

        try
        {
            var plan = _pendingPlan;
            IsPlanPreviewModalOpen = false;
            IsLoaderModalOpen = true;
            LoaderIsIndeterminate = false;
            LoaderPercent = 0;
            LoaderPercentLabel = "0%";
            LoaderPhaseBadge = "Aplicando ajustes seguros";
            LoaderStepTitle = "Aplicando otimizações";
            LoaderSubtask = "Criando cópia de segurança antes de aplicar cada ajuste...";
            LoaderCanCancel = true;
            LoaderCompletedItems.Clear();

            var outcome = await _orchestrator.RunAsync(
                "optimize.execute",
                "Aplicar otimizações confirmadas",
                "guided_optimize",
                isHeavyOperation: true,
                canCancelSafely: true,
                async ctx =>
                {
                    var progress = CreateFlowProgressReporter(runId, ctx);
                    try
                    {
                        var conflicts = _lastFrame?.ConflictingOptimizers ?? [];
                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(localCts.Token, ctx.CancellationToken);
                        var report = await _optimizer.ExecuteApprovedPlanAsync(
                            plan,
                            CurrentSettings.RetentionDays,
                            conflicts,
                            progress,
                            linked.Token).ConfigureAwait(false);

                        _cachedIntegrity = _journal.CheckIntegrity();

                        // P1-1 fix: exhaustively map TerminalState; NEVER play success sound or open full report on Cancelled!
                        var mappedStage = report.TerminalState switch
                        {
                            FlowPhaseState.Done => OperationStage.Completed,
                            FlowPhaseState.Partial => OperationStage.Partial,
                            FlowPhaseState.Blocked => OperationStage.Blocked,
                            FlowPhaseState.Cancelled => OperationStage.Cancelled,
                            _ => OperationStage.Failed
                        };

                        await InvokeUiSafeAsync(() =>
                        {
                            if (Volatile.Read(ref _activeOptimizeRunId) != runId) return;
                            RefreshAdvancedCapabilitySummary();
                            IsLoaderModalOpen = false;
                            _pendingPlan = null;

                            if (report.TerminalState == FlowPhaseState.Cancelled)
                            {
                                ShowToast("Execução cancelada com segurança antes das escritas pendentes.");
                            }
                            else
                            {
                                PopulateReportModal(report);
                                IsReportModalOpen = true;
                                if (report.TerminalState == FlowPhaseState.Done)
                                {
                                    _sound.PlaySuccess(CurrentSettings, IsWorkloadObserving);
                                }
                            }
                        }).ConfigureAwait(false);

                        return new OperationRunOutcome(
                            ctx.OperationId, ctx.ActionId, mappedStage,
                            $"OP03 ({report.TerminalState}): {report.ChangedItems.Count} alterada(s), {report.UnchangedOrBlockedItems.Count} ignorada(s).",
                            report.ChangedItems.Count + report.UnchangedOrBlockedItems.Count,
                            report.ChangedItems.Count,
                            Math.Max(1, plan.ActionableUnits.Count),
                            TimeSpan.Zero, TimeSpan.Zero);
                    }
                    catch (OperationCanceledException)
                    {
                        await InvokeUiSafeAsync(() =>
                        {
                            IsLoaderModalOpen = false;
                            _pendingPlan = null;
                            ShowToast("Execução cancelada com segurança.");
                        }).ConfigureAwait(false);
                        throw;
                    }
                    catch (Exception ex)
                    {
                        LogStructuredUiError("optimize.execute", runId, plan.CorrelationId.ToString("D"), ex);
                        await InvokeUiSafeAsync(() =>
                        {
                            IsLoaderModalOpen = false;
                            _pendingPlan = null;
                            OpenInfoModal("Falha na Execução (OP02)", "Falha Fechada",
                                $"Execução interrompida de forma segura (run #{runId}): {ex.Message}");
                        }).ConfigureAwait(false);
                        return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Failed, ex.Message, 0, 0, null, TimeSpan.Zero, TimeSpan.Zero);
                    }
                });

            if (outcome.FinalStage is OperationStage.Blocked or OperationStage.Failed or OperationStage.Cancelled)
            {
                await InvokeUiSafeAsync(() =>
                {
                    IsLoaderModalOpen = false;
                    if (outcome.FinalStage == OperationStage.Blocked)
                        ShowToast(outcome.Summary);
                });
            }
        }
        catch (Exception ex)
        {
            LogStructuredUiError("optimize.execute.outer", runId, _pendingPlan?.CorrelationId.ToString("D"), ex);
            await InvokeUiSafeAsync(() =>
            {
                IsLoaderModalOpen = false;
                _pendingPlan = null;
                OpenInfoModal("Falha na Execução (OP02)", "Falha Fechada",
                    $"Erro inesperado na execução (run #{runId}): {ex.Message}");
            });
        }
        finally
        {
            try
            {
                if (IsLoaderModalOpen && !IsReportModalOpen)
                {
                    await InvokeUiSafeAsync(() => IsLoaderModalOpen = false);
                }
            }
            finally
            {
                Interlocked.CompareExchange(ref _optimizerCts, null, localCts);
                try { localCts.Dispose(); } catch (ObjectDisposedException) { }
                Interlocked.Exchange(ref _optimizeBusyGate, 0);
            }
        }
    }

    [RelayCommand]
    private void CancelGuidedOptimization()
    {
        var cts = Volatile.Read(ref _optimizerCts);
        try { cts?.Cancel(); } catch (ObjectDisposedException) { }
        ShowToast("Cancelamento seguro solicitado.");
    }

    private StaSafeFlowProgress CreateFlowProgressReporter(long runId, OperationContext? opCtx = null) =>
        new StaSafeFlowProgress(this, runId, opCtx);

    /// <summary>
    /// B01/B02 Real STA Stress Harness hook used exclusively by `--stress-optimize-100`.
    /// Exercises real OpenOptimizePreviewAsync + ConfirmAndExecutePlanAsync + Cancel + reentrancy on live WPF STA!
    /// </summary>
    public async Task<(bool Ok, double PreviewFeedbackMs, double ExecuteFeedbackMs, bool ReentrancyBlocked, string TerminalNote)> RunRealOptimizeStressCycleAsync(
        bool executePlan,
        bool cancelMidway,
        bool triggerDoubleClick)
    {
        var swPrev = Stopwatch.StartNew();
        var prevTask = OpenOptimizePreviewAsync();
        bool doubleClickBlocked = false;
        if (triggerDoubleClick)
        {
            // Trigger immediate reentrant call while first run holds _optimizeBusyGate
            var second = OpenOptimizePreviewAsync();
            doubleClickBlocked = second.IsCompleted;
            await second;
        }
        double prevFeedbackMs = IsLoaderModalOpen || IsPlanPreviewModalOpen ? swPrev.Elapsed.TotalMilliseconds : -1;

        if (cancelMidway && !executePlan)
        {
            await Task.Delay(35);
            CancelGuidedOptimization();
        }
        await prevTask;
        if (prevFeedbackMs < 0) prevFeedbackMs = swPrev.Elapsed.TotalMilliseconds;

        if (cancelMidway && !executePlan)
        {
            bool cleanCancel = !IsLoaderModalOpen && !IsPlanPreviewModalOpen;
            return (cleanCancel, prevFeedbackMs, 0, doubleClickBlocked, cleanCancel ? "cancelled_clean" : "stuck_after_cancel");
        }

        if (!IsPlanPreviewModalOpen || _pendingPlan is null)
            return (false, prevFeedbackMs, 0, doubleClickBlocked, "preview_did_not_open");

        if (!executePlan)
        {
            ClosePlanPreviewModal();
            return (!IsPlanPreviewModalOpen && !IsLoaderModalOpen, prevFeedbackMs, 0, doubleClickBlocked, "preview_closed_clean");
        }

        var swExec = Stopwatch.StartNew();
        var execTask = ConfirmAndExecutePlanAsync();
        double execFeedbackMs = IsLoaderModalOpen || IsReportModalOpen ? swExec.Elapsed.TotalMilliseconds : -1;
        if (cancelMidway)
        {
            await Task.Delay(50);
            CancelGuidedOptimization();
        }
        await execTask;
        if (execFeedbackMs < 0) execFeedbackMs = swExec.Elapsed.TotalMilliseconds;

        if (cancelMidway)
        {
            if (IsReportModalOpen) CloseReportModal();
            bool clean = !IsLoaderModalOpen && !IsPlanPreviewModalOpen;
            return (clean, prevFeedbackMs, execFeedbackMs, doubleClickBlocked, clean ? "exec_cancelled_clean" : "exec_stuck");
        }

        bool reportOpened = IsReportModalOpen && !IsLoaderModalOpen;
        if (IsReportModalOpen) CloseReportModal();
        return (reportOpened, prevFeedbackMs, execFeedbackMs, doubleClickBlocked, reportOpened ? "executed_verified" : "report_missing");
    }

    private void PopulateReportModal(GuidedOptimizationReport report)
    {
        ReportExecutiveSummary = report.ExecutiveSummary;
        string stateLabel = report.TerminalState switch
        {
            FlowPhaseState.Done => "Concluído",
            FlowPhaseState.Partial => "Parcial",
            FlowPhaseState.Blocked => "Bloqueado por segurança",
            FlowPhaseState.Cancelled => "Cancelado",
            _ => "Finalizado"
        };
        ReportMetaLine = $"Resultado: {stateLabel}  •  Cópia de segurança: {(string.IsNullOrWhiteSpace(report.SnapshotId) ? "Nenhuma mudança" : "Salva")}  •  Tempo: {report.Duration.TotalSeconds:F1}s";
        ReportRebootLine = report.RebootRequiredItems.Count == 0
            ? "Nenhuma reinicialização do Windows é necessária."
            : $"{report.RebootRequiredItems.Count} item(ns) exigem reinicialização.";

        ReportChangedItems.Clear();
        foreach (var i in report.ChangedItems) ReportChangedItems.Add(i);

        ReportUnchangedItems.Clear();
        foreach (var i in report.UnchangedOrBlockedItems) ReportUnchangedItems.Add(i);

        ReportReversibleItems.Clear();
        foreach (var i in report.ReversibleItems) ReportReversibleItems.Add(i);

        ReportBeforeAfterRows.Clear();
        foreach (var r in report.BeforeAfterComparison) ReportBeforeAfterRows.Add(r);
    }

    [RelayCommand]
    private void CloseReportModal() => IsReportModalOpen = false;

    [RelayCommand]
    private void GoToRecoveryFromReport()
    {
        IsReportModalOpen = false;
        SelectScreen("F17");
    }

    // --- CPU Power Profiles (CP02) & Core Parking (CP01) Commands ---

    [RelayCommand]
    private void SelectPowerProfileCard(string profileId)
    {
        SelectedPowerProfileId = profileId;
        RefreshCpuEnergyView();
    }

    [RelayCommand]
    private void ReviewCoreParkingPreview() => RequestApplyCoreParking();

    [RelayCommand]
    private void ReviewPowerProfilePreview() => RequestApplyPowerProfile();

    [RelayCommand]
    private void ShowPreviousPowerPlan()
    {
        var diag = _cachedPowerDiag ?? _powerPlans.InspectDiagnostics();
        string list = string.Join("\n", diag.Plans.Select(p => $"• {p.FriendlyName} ({p.SchemeGuid}){(p.IsActive ? " [ATIVO]" : "")}"));
        OpenInfoModal("Planos de Energia Nativos do Windows", "PowrProf.dll • Somente Leitura",
            $"Plano ativo atual: {diag.ActiveSchemeName}\n\nPlanos registrados no Windows:\n{list}");
    }

    // --- Debloat Granular Checklist Commands (F07 / DB02 / AC68) ---

    [RelayCommand]
    private void SetDebloatPreset(string preset)
    {
        SelectedDebloatPreset = preset;
        RebuildDebloatChecklistRows();
        ShowToast($"Filtro de pré-visualização '{preset}' aplicado (não executa alterações).");
    }

    [RelayCommand]
    private void SelectAllEligibleDebloat()
    {
        var eligible = IgnitePolicyContracts.SelectAllEligible(_cachedDebloatItems, _debloatManualExclusions);
        foreach (string id in eligible) _debloatSelectedIds.Add(id);

        foreach (var row in DebloatChecklistRows)
        {
            if (row.CanToggle && !_debloatManualExclusions.Contains(row.Id))
            {
                row.SetCheckedSilently(true, false);
            }
        }
        UpdateDebloatCounters();
        ShowToast($"Selecionados {eligible.Count} item(ns) elegível(is); {_debloatManualExclusions.Count} exclusão(ões) manual(is) preservada(s).");
    }

    [RelayCommand]
    private void ClearDebloatSelection()
    {
        _debloatSelectedIds.Clear();
        _debloatManualExclusions.Clear();
        foreach (var row in DebloatChecklistRows) row.SetCheckedSilently(false, false);
        UpdateDebloatCounters();
        ShowToast("Seleção de debloat e exclusões manuais limpas.");
    }

    [RelayCommand]
    private void ReviewDebloatPlan()
    {
        var preview = DebloatChecklistService.BuildPlanPreview(_cachedDebloatItems, _debloatSelectedIds, _debloatManualExclusions);
        string itemsList = preview.SelectedItems.Count == 0
            ? "(Nenhum item selecionado)"
            : string.Join("\n", preview.SelectedItems.Take(20).Select(i => $"• {i.DisplayName} ({i.GroupName})"));

        string body =
            $"Itens prontos para aplicar: {preview.SelectedItems.Count}\n" +
            $"Itens que você desmarcou manualmente (preservados): {preview.ManuallyExcludedCount}\n\n" +
            $"O que será feito:\n{itemsList}";

        if (preview.SelectedItems.Count == 0)
        {
            OpenInfoModal("Revisar itens de Debloat e limpeza", "Somente visualização", body + "\n\nMarque os itens desejados ou clique em 'Pré-debloat Recomendado' acima.");
            return;
        }

        bool hasApps = preview.SelectedItems.Any(i => i.Id.StartsWith("app:", StringComparison.OrdinalIgnoreCase));
        bool hasPrivacy = preview.SelectedItems.Any(i => i.Id.StartsWith("privacy.hkcu:", StringComparison.OrdinalIgnoreCase));
        string notes =
            (hasPrivacy ? "\n• Ajustes de privacidade, anúncios, Bing e botão do Copilot salvam cópia automática e podem ser desfeitos em 1 clique em 'Restaurar privacidade'." : "") +
            (hasApps ? "\n• Aplicativos opcionais marcados (como Copilot, Clipchamp, Bing ou Solitaire) serão removidos pelo desinstalador oficial do Windows e podem ser reinstalados pela Microsoft Store." : "") +
            "\n• Programas de inicialização selecionados podem ser reativados em 1 clique e seus arquivos pessoais nunca são tocados.";

        OpenConfirmModal(
            "Confirmar limpeza, privacidade e remoção de apps",
            preview.R2Count > 0 ? "Requer sua confirmação" : "Alteração reversível",
            body + "\n" + notes,
            $"Confirmar e aplicar ({preview.SelectedItems.Count})",
            async () =>
            {
                int privacyApplied = 0;
                int appsRemoved = 0;
                int startupApplied = 0;
                int tempDeleted = 0;
                long reclaimedBytes = 0;
                int skipped = 0;

                await _orchestrator.RunAsync(
                    "debloat.checklist.apply",
                    $"Aplicar {preview.SelectedItems.Count} item(ns) de Debloat e privacidade",
                    "debloat_checklist_apply",
                    isHeavyOperation: true,
                    canCancelSafely: true,
                    async ctx =>
                    {
                        var privacyIds = preview.SelectedItems
                            .Where(i => i.Id.StartsWith("privacy.hkcu:", StringComparison.OrdinalIgnoreCase))
                            .Select(i => i.Id["privacy.hkcu:".Length..])
                            .ToList();

                        if (privacyIds.Count > 0)
                        {
                            ctx.Report(OperationStage.Executing, $"Aplicando {privacyIds.Count} ajuste(s) reversível(is) de privacidade e anúncios…", 20, 0, preview.SelectedItems.Count, 0);
                            var pRes = _privacyRegistry.ApplyUserPrivacyTogglesVerified(_journal, privacyIds, explicitUserConfirmed: true);
                            privacyApplied = pRes.AppliedAndVerifiedCount;
                        }

                        int idx = privacyIds.Count;
                        foreach (var item in preview.SelectedItems)
                        {
                            if (item.Id.StartsWith("privacy.hkcu:", StringComparison.OrdinalIgnoreCase))
                                continue;

                            ctx.CancellationToken.ThrowIfCancellationRequested();
                            idx++;
                            ctx.Report(OperationStage.Executing, $"Processando: {item.DisplayName}…",
                                Math.Min(95.0, 100.0 * idx / Math.Max(1, preview.SelectedItems.Count)),
                                idx, preview.SelectedItems.Count, privacyApplied + appsRemoved + startupApplied + (tempDeleted > 0 ? 1 : 0));

                            if (item.Id.StartsWith("app:", StringComparison.OrdinalIgnoreCase))
                            {
                                string appKey = item.Id["app:".Length..];
                                var appTarget = _cachedApps.FirstOrDefault(a =>
                                    string.Equals(a.IdentityKey, appKey, StringComparison.OrdinalIgnoreCase)
                                    && !a.IsProtected
                                    && a.RemovalState == AppRemovalState.Removable);
                                if (appTarget is not null)
                                {
                                    var appRes = await _apps.ExecuteOfficialUninstallAsync(appTarget, explicitUserConfirmed: true, ctx.CancellationToken).ConfigureAwait(false);
                                    if (appRes.Succeeded && appRes.VerifiedRemoved) appsRemoved++;
                                    else skipped++;
                                    continue;
                                }
                            }
                            else if (item.GroupName.Contains("Inicialização", StringComparison.OrdinalIgnoreCase))
                            {
                                var st = _cachedStartup.FirstOrDefault(s =>
                                    string.Equals(s.Name, item.DisplayName, StringComparison.OrdinalIgnoreCase) &&
                                    s.Scope.Contains("HKCU", StringComparison.OrdinalIgnoreCase) &&
                                    !s.IsProtected);
                                if (st is not null)
                                {
                                    var outcome = _actionExecutor.ExecuteStartupToggle(st.Name, enable: false, explicitUserConfirmed: true);
                                    if (outcome.Executed) startupApplied++;
                                    else skipped++;
                                    continue;
                                }
                            }
                            else if (item.Id.Equals("storage:temp.eligible", StringComparison.OrdinalIgnoreCase) && _cachedTempScan is not null)
                            {
                                var eligibleFiles = _cachedTempScan.Items.Where(f => f.IsEligible && !f.IsReparsePoint).ToList();
                                string[] allowedRoots =
                                [
                                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IGNITE", "temp"),
                                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NEXCORE", "temp"),
                                    Path.GetTempPath()
                                ];
                                var delOutcome = _storageCleanup.DeleteConfirmedFiles(eligibleFiles, allowedRoots);
                                tempDeleted += delOutcome.DeletedCount;
                                reclaimedBytes += delOutcome.ReclaimedBytes;
                                continue;
                            }
                            skipped++;
                        }

                        ctx.Report(OperationStage.Verifying, "Conferindo alterações no Windows…", 95, preview.SelectedItems.Count, preview.SelectedItems.Count, privacyApplied + appsRemoved + startupApplied);
                        _cachedUserPrivacyToggles = _privacyRegistry.InspectUserPrivacyToggles();
                        _cachedApps = _apps.GetInstalledApplications();
                        _cachedStartup = _startup.GetStartupItems();
                        _cachedTempScan = _storageCleanup.ScanEligibleTempFiles();

                        double mb = reclaimedBytes / (1024.0 * 1024.0);
                        string doneMsg = $"Concluído: {privacyApplied} privacidade/anúncios, {appsRemoved} app(s) removido(s), {startupApplied} inicialização(ões) e {tempDeleted} temporário(s) ({mb:F1} MB livres).";
                        return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed, doneMsg,
                            preview.SelectedItems.Count, privacyApplied + appsRemoved + startupApplied + (tempDeleted > 0 ? 1 : 0),
                            preview.SelectedItems.Count, TimeSpan.Zero, TimeSpan.Zero);
                    });

                await InvokeUiSafeAsync(() =>
                {
                    _debloatSelectedIds.Clear();
                    RebuildDebloatChecklistRows();
                    RefreshActionLedger();
                    double mb = reclaimedBytes / (1024.0 * 1024.0);
                    ShowToast($"Debloat concluído: {privacyApplied} privacidade/anúncios, {appsRemoved} app(s) removido(s), {startupApplied} inicialização(ões) e {tempDeleted} temporário(s) ({mb:F1} MB livres).");
                }).ConfigureAwait(false);
            });
    }

    [RelayCommand]
    private void RestoreUserPrivacyPreferences()
    {
        OpenConfirmModal(
            "Restaurar preferências de privacidade e anúncios",
            "Restauração segura",
            "O IGNITE vai restaurar apenas as configurações de privacidade, anúncios, Bing e botão do Copilot alteradas anteriormente por aqui, respeitando qualquer mudança que você tenha feito manualmente no Windows.",
            "Confirmar restauração",
            async () =>
            {
                var outcome = await Task.Run(() =>
                {
                    var r = _privacyRegistry.RestoreUserPrivacyTogglesCas(_journal, explicitUserConfirmed: true);
                    _cachedUserPrivacyToggles = _privacyRegistry.InspectUserPrivacyToggles();
                    return r;
                }).ConfigureAwait(false);

                await InvokeUiSafeAsync(() =>
                {
                    RebuildDebloatChecklistRows();
                    RefreshActionLedger();
                    ShowToast(outcome.Summary);
                }).ConfigureAwait(false);
            });
    }

    private void OnDebloatRowToggled(DebloatChecklistRowVm row)
    {
        if (!row.CanToggle) return;
        if (row.IsChecked)
        {
            _debloatSelectedIds.Add(row.Id);
            _debloatManualExclusions.Remove(row.Id);
            row.IsManuallyExcluded = false;
        }
        else
        {
            _debloatSelectedIds.Remove(row.Id);
            _debloatManualExclusions.Add(row.Id);
            row.IsManuallyExcluded = true;
        }
        UpdateDebloatCounters();
    }

    private void UpdateDebloatCounters()
    {
        DebloatSelectedCount = _debloatSelectedIds.Count;
        DebloatManualExclusionCount = _debloatManualExclusions.Count;
        DebloatReviewButtonLabel = $"Revisar plano ({DebloatSelectedCount})";
        DebloatSelectionSummary = $"{DebloatSelectedCount} selecionado(s) • {DebloatManualExclusionCount} exclusão(ões) manual(is) • selecionar não executa";
    }

    // --- Driver Center Commands (F19 / DR02-DR05 / AC66-AC67) ---

    [RelayCommand]
    private async Task ScanWindowsUpdateDriversAsync()
    {
        if (IsDriverScanBusy) return;
        IsDriverScanBusy = true;
        DriverWuaBannerText = "Consultando ofertas oficiais no Windows Update (WUA somente leitura)...";
        try
        {
            await _orchestrator.RunAsync(
                "drivers.scan.wua",
                "Consultar ofertas de drivers (WUA)",
                "drivers_wua_scan",
                isHeavyOperation: false,
                canCancelSafely: true,
                async ctx =>
                {
                    ctx.Report(OperationStage.Analyzing, "Consultando catálogo WUA somente leitura e inventário PnP…", null, 0, null, 0);
                    _cachedDrivers = await _drivers.InspectWithWuaOffersAsync(ctx.CancellationToken);
                    await (Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        DriverWuaBannerText = _cachedDrivers.WuaStatusMessage;
                        UpdateHomeDriversSummary();
                        RefreshCurrentScreenView(rebuildRows: true);
                        ShowToast(_cachedDrivers.WuaStatusMessage);
                    }).Task ?? Task.CompletedTask);
                    return new OperationRunOutcome(
                        ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                        _cachedDrivers.WuaStatusMessage,
                        _cachedDrivers.AllPresentDevices.Count, _cachedDrivers.AllPresentDevices.Count,
                        Math.Max(1, _cachedDrivers.AllPresentDevices.Count), TimeSpan.Zero, TimeSpan.Zero);
                });
        }
        catch (Exception ex)
        {
            DriverWuaBannerText = $"Consulta WUA indisponível ({ex.Message}). Diagnóstico offline PnP mantido.";
            ShowToast(DriverWuaBannerText);
        }
        finally
        {
            IsDriverScanBusy = false;
        }
    }

    [RelayCommand]
    private void OpenWindowsUpdateOfficial()
    {
        ShowToast(DriverCenterService.TryOpenWindowsUpdateSettings()
            ? "Windows Update oficial aberto."
            : "Não foi possível abrir ms-settings:windowsupdate.");
    }

    [RelayCommand]
    private void OpenDeviceManagerOfficial()
    {
        ShowToast(DriverCenterService.TryOpenDeviceManager()
            ? "Gerenciador de Dispositivos oficial aberto."
            : "Não foi possível abrir devmgmt.msc.");
    }

    // --- Gaming, Benchmark, Recovery & Broker Commands ---

    [RelayCommand]
    private void ToggleSelectedGamingProfileAuthorization()
    {
        if (SelectedGamingProfile is null)
        {
            ShowToast("Selecione um cenário Gaming antes de alterar a autorização opt-in.");
            return;
        }

        int idx = _cachedGamingProfiles.FindIndex(p => p.Id == SelectedGamingProfile.Id);
        if (idx < 0) return;

        var updated = SelectedGamingProfile with
        {
            OptInAuthorized = !SelectedGamingProfile.OptInAuthorized,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        _cachedGamingProfiles[idx] = updated;
        _gamingProfiles.SaveProfiles(_cachedGamingProfiles);
        SyncGamingProfilesCollection();
        SelectedGamingProfile = GamingProfiles.FirstOrDefault(p => p.Id == updated.Id);
        _journal.AppendJournal(Guid.NewGuid(), "gaming.profile", OperationState.Verified, null,
            $"Perfil '{updated.Name}' salvo localmente (OptIn={updated.OptInAuthorized}, LiveShield={updated.EnableLiveShield}).");
        _cachedIntegrity = _journal.CheckIntegrity();
        ShowToast($"Perfil '{updated.Name}' {(updated.OptInAuthorized ? "autorizado (opt-in local)" : "desativado")} e salvo.");
    }

    [RelayCommand]
    private void ExportBenchmarkCsv()
    {
        if (_benchmark.Runs.Count == 0)
        {
            ShowToast("Importe ao menos uma captura PresentMon CSV antes de exportar o relatório.");
            return;
        }

        string exportDir = Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "exports");
        string path = Path.Combine(exportDir, $"ignite_benchmark_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.csv");
        _benchmark.ExportCsv(path);
        OpenInfoModal("Benchmark CSV Exportado (F15)", "AC16 / AC32 • Reproduzível",
            $"Arquivo exportado sem identificadores pessoais em:\n{path}\n\nTotal de execuções registradas: {_benchmark.Runs.Count}.");
    }

    [RelayCommand]
    private async Task ExecuteCompareAndSwapRollbackAsync()
    {
        var snapshots = _journal.GetSnapshots(50);
        var casSnap = snapshots.FirstOrDefault(s => s.RollbackKind == RollbackKind.CompareAndSwap);
        if (casSnap is null)
        {
            OpenInfoModal("Nenhum Snapshot Compare-and-Swap Disponível", "F17 • Recuperação",
                "Execute uma ação reversível (Energia, Core Parking, Inicialização ou Otimizar agora) para registrar um snapshot compare-and-swap verificável no journal SQLite WAL.");
            return;
        }

        await _orchestrator.RunAsync(
            "recovery.cas.rollback",
            "Reversão Compare-and-Swap (F17)",
            "recovery_cas",
            isHeavyOperation: true,
            canCancelSafely: false,
            async ctx =>
            {
                ctx.Report(OperationStage.Executing, $"Validando snapshot {casSnap.SnapshotId} e revertendo estado…", 50, 1, 2, 0);
                var outcome = _actionExecutor.RollbackSnapshotCompareAndSwap(casSnap.SnapshotId);
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    RecordActionOutcomeUi(outcome);
                    RefreshCurrentScreenView(rebuildRows: true);
                    OpenInfoModal("Resultado Compare-and-Swap (F17)", outcome.StateLabelPtBr,
                        $"Snapshot: {casSnap.SnapshotId}\nAção: {casSnap.ActionId}\nEstado final: {outcome.StateLabelPtBr}\nAntes: {outcome.BeforeValue ?? "N/D"} -> Depois: {outcome.AfterValue ?? "N/D"}\n\n{outcome.Summary}");
                }).Task ?? Task.CompletedTask);
                bool ok = outcome.VerifiedByReadback || outcome.Executed;
                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId,
                    ok ? OperationStage.Completed : OperationStage.Blocked,
                    outcome.Summary, 2, ok ? 2 : 0, 2, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    [RelayCommand]
    private void PruneOldRecoveryEntries()
    {
        int removed = _journal.PruneOlderThan(CurrentSettings.RetentionDays);
        _cachedIntegrity = _journal.CheckIntegrity();
        RefreshCurrentScreenView(rebuildRows: true);
        ShowToast($"Retenção ({CurrentSettings.RetentionDays} dias) aplicada: {removed} registro(s) antigos removidos.");
    }

    [RelayCommand]
    private async Task CheckAdminBrokerHealthAsync()
    {
        await _orchestrator.RunAsync(
            "broker.health",
            "Verificar Ignite.AdminBroker",
            "broker_health",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Executando --self-check no Ignite.AdminBroker…", 50, 1, 2, 0);
                var result = await _brokerClient.CheckHealthAsync();
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    BrokerStatusText = result.StatusLabel;
                    RefreshAdvancedCapabilitySummary();
                    OpenInfoModal("Diagnóstico do Ignite.AdminBroker (AC19)", result.Available ? "Operacional" : "Indisponível",
                        $"Status: {result.StatusLabel}\nDetalhes: {result.Details}\n\nUI permanece não elevada (asInvoker). O broker aceita apenas operações tipadas na allowlist via NamedPipe local com ACL.");
                }).Task ?? Task.CompletedTask);
                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId,
                    result.Available ? OperationStage.Completed : OperationStage.Blocked,
                    result.StatusLabel, 2, result.Available ? 2 : 0, 2, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    [RelayCommand]
    private void CloseModal()
    {
        IsModalOpen = false;
        _pendingModalConfirmAction = null;
    }

    [RelayCommand]
    private async Task ConfirmModalAsync()
    {
        var action = _pendingModalConfirmAction;
        IsModalOpen = false;
        _pendingModalConfirmAction = null;
        if (action is not null) await action();
    }

    [RelayCommand]
    private void TestSound()
    {
        _sound.PlayTestTone();
        ShowToast("Som discreto de teste reproduzido (permanece opt-in).");
    }

    [RelayCommand]
    private void SaveSettingsNow() => SaveUserSettings();

    [RelayCommand]
    private async Task ExecutePrimaryActionAsync()
    {
        switch (CurrentScreenId)
        {
            case "F01": await OpenOptimizePreviewAsync(); break;
            case "F02": SelectScreen("F20"); break;
            case "CP01": ReviewCoreParkingPreview(); break;
            case "CP02": ReviewPowerProfilePreview(); break;
            case "F20": await ApplyNativeCpuBoostAsync(); break;
            case "F03": await RefreshNowAsync(); break;
            case "F04": AnalyzeMemoryPressure(); break;
            case "F05": OpenProcessClosePreview(); break;
            case "F32": await DiscoverGamesAsync(); break;
            case "F13": ToggleSelectedGamingProfileAuthorization(); break;
            case "WB01": ToggleWorkloadObservation(); break;
            case "F15": await RunBenchmarkImportAsync(); break;
            case "F14": SelectScreen("F31_DNS"); break;
            case "F31": await RefreshNetworkAdaptersAsync(); break;
            case "F31_DNS": await RunDnsBenchmarkAsync(); break;
            case "F31_DIAG": await RunNetworkDiagnosticsAsync(); break;
            case "F31_HIST": await RefreshNetworkAdaptersAsync(); break;
            case "DR06": await ImportLocalDriverPackageAsync(); break;
            case "F07": ReviewDebloatPlan(); break;
            case "DB01": OpenFeaturesAndTasksPreview(); break;
            case "F06": OpenStartupPreview(); break;
            case "F08": InspectSelectedService(); break;
            case "F11": OpenStorageCleanupPreview(); break;
            case "F12": OpenAppUninstallReviewModal(); break;
            case "F21": await RefreshNowAsync(); break;
            case "F22": ToggleHudOverlay(); break;
            case "F24": await RunBoundedWprCaptureAsync(); break;
            case "F23": ApplyBackgroundAgentSettings(); break;
            case "F25": await CheckAppUpdatesAsync(); break;
            case "F19":
            case "DR02": await RunDefaultIndependentDriverScanAsync(); break;
            case "DR03": RequestInstallSelectedDriverOffer(); break;
            case "DR04": OpenDeviceManagerOfficial(); break;
            case "DR05": ExportDriverHistory(); break;
            case "F09":
                ShowToast(_privacyRegistry.TryOpenOfficialSettingsUri("ms-settings:privacy")
                    ? "Configurações oficiais de privacidade do Windows abertas."
                    : "Não foi possível abrir o controle oficial.");
                break;
            case "F10": CompareRegistrySnapshot(); break;
            case "F16": ExportSanitizedDiagnostics(); break;
            case "F17": await ExecuteCompareAndSwapRollbackAsync(); break;
            case "F18": SaveUserSettings(); break;
            case "F26": await RunLightHealthInventoryAsync(); break;
            case "F27": await RunLightHealthInventoryAsync(); break;
            case "F28": RequestRepairAction("repair.dism.check"); break;
            case "F29_CLEAN": await RefreshSelectiveCleanupPreviewAsync(); break;
            case "F29": await RefreshStorageDiagnosticsAsync(); break;
        }
    }

    private void OnTelemetryFrameUpdated(object? sender, TelemetryFrame frame)
    {
        if (_disposed) return;
        _lastFrame = frame;
        if (_workloadRecording)
        {
            _workload.RecordSample(frame.Cpu, frame.Gpus.Count > 0 ? frame.Gpus[0] : null, frame.Memory, frame.Processes);
        }

        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (_disposed) return;
            while (_monitor.SnapshotReader.TryRead(out _)) { }
            var swRender = Stopwatch.StartNew();
            if (!TryAcceptSynchronizedTelemetryFrame(frame, out double ageMs))
                return;

            UpdateIgnite40Telemetry(frame);
            bool liveTableScreen = CurrentScreenId is "F03" or "F04" or "F02";
            RefreshCurrentScreenView(rebuildRows: liveTableScreen);
            swRender.Stop();
            _monitor.RecordUiRenderLatency(ageMs, swRender.Elapsed.TotalMilliseconds);
        });
    }

    private async Task LoadModuleInventoryAsync(string screenId)
    {
        // Screens that launch their own dedicated orchestrator command right below skip wrapping here to avoid duplicate loader flicker
        bool hasDedicatedOp = screenId is "F31" or "F31_DNS" or "F31_DIAG" or "F31_HIST" or "F32" or "DR06";
        if (hasDedicatedOp)
        {
            await LoadModuleInventoryCoreAsync(screenId, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        var desc = NavigationRegistry.GetScreen(screenId);
        await _orchestrator.RunAsync(
            $"ui.load.{screenId.ToLowerInvariant()}",
            $"Carregar {desc.Title}",
            $"screen_load_{screenId}",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, $"Consultando inventário nativo de {desc.Title}…", 35, 1, 3, 0);
                await LoadModuleInventoryCoreAsync(screenId, ctx.CancellationToken, ctx).ConfigureAwait(false);
                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    $"{desc.Title} carregado com dados reais.", 3, 3, 3, TimeSpan.Zero, TimeSpan.Zero);
            }).ConfigureAwait(false);
    }

    private async Task LoadModuleInventoryCoreAsync(string screenId, CancellationToken ct, OperationContext? ctx = null)
    {
        try
        {
            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                switch (screenId)
                {
                    case "F01":
                        _cachedApps = _cachedApps.Count == 0 ? _apps.GetInstalledApplications() : _cachedApps;
                        _cachedDrivers ??= _drivers.InspectOffline();
                        LoadIgnite51ModuleData("F01");
                        break;
                    case "F02":
                    case "CP01":
                    case "CP02":
                        _cachedPowerDiag = _powerPlans.InspectDiagnostics(_lastFrame?.ConflictingOptimizers.Count > 0, _cachedIntegrity.IsHealthy);
                        break;
                    case "F20":
                        _cachedTuning = _tuning.InspectPlatform(_inventory.GetInventory(), _lastFrame?.Gpus ?? [], _hardwareMetrics.LastVendorGpuProbe);
                        break;
                    case "DR06":
                        _cachedDrivers ??= _drivers.InspectOffline();
                        break;
                    case "F31":
                    case "F31_DNS":
                    case "F31_DIAG":
                    case "F31_HIST":
                        break;
                    case "F32":
                        break;
                    case "F06": _cachedStartup = _startup.GetStartupItems(); break;
                    case "F07":
                        _cachedApps = _cachedApps.Count == 0 ? _apps.GetInstalledApplications() : _cachedApps;
                        _cachedStartup = _cachedStartup.Count == 0 ? _startup.GetStartupItems() : _cachedStartup;
                        _cachedServices = _cachedServices.Count == 0 ? _services.GetServices() : _cachedServices;
                        _cachedTempScan ??= _storageCleanup.ScanEligibleTempFiles();
                        _cachedFeaturesTasks = _cachedFeaturesTasks.Count == 0 ? _debloat.InspectFeaturesAndTasksReadOnly() : _cachedFeaturesTasks;
                        _cachedUserPrivacyToggles = _privacyRegistry.InspectUserPrivacyToggles();
                        if (_fullServicesSnapshot is null)
                            _fullServicesSnapshot = _optionalServices.InspectFullServicesInventory(_plainCatalog);
                        break;
                    case "DB01":
                        _cachedFeaturesTasks = _debloat.InspectFeaturesAndTasksReadOnly();
                        break;
                    case "F08": _cachedServices = _services.GetServices(); break;
                    case "F09": _cachedPrivacy = _privacyRegistry.InspectPrivacyPreferences(); break;
                    case "F10": _cachedRegistry = _privacyRegistry.InspectAllowlistedKeys(_registryPolicy); break;
                    case "F11": _cachedTempScan = _storageCleanup.ScanEligibleTempFiles(); break;
                    case "F12": _cachedApps = _apps.GetInstalledApplications(); break;
                    case "F13": _cachedGamingProfiles = _gamingProfiles.LoadProfiles().ToList(); break;
                    case "F19":
                    case "DR02":
                    case "DR03":
                    case "DR04":
                    case "DR05":
                        _cachedDrivers ??= _drivers.InspectOffline();
                        break;
                    case "F16": _cachedEvents = _diagnostics.ReadRecentOperationalEvents(); break;
                    case "F17": _cachedIntegrity = _journal.CheckIntegrity(); break;
                    case "F26":
                    case "F27":
                    case "F29_CLEAN":
                    case "F29":
                        LoadIgnite51ModuleData(screenId);
                        break;
                }
            }, ct).ConfigureAwait(false);

            ctx?.Report(OperationStage.Verifying, "Sincronizando dados na interface…", 80, 2, 3, 2);

            await (Application.Current?.Dispatcher.InvokeAsync(() =>
            {
                if (_disposed) return;
                if (screenId == "F13") SyncGamingProfilesCollection();
                if (screenId == "F07")
                {
                    RebuildDebloatChecklistRows();
                    if (_fullServicesSnapshot is not null)
                        ApplyFullServicesSnapshotOnUi(_fullServicesSnapshot);
                    if (OptionalServiceRows.Count == 0) _ = InspectOptionalServicesPresetAsync();
                }
                if (screenId == "F20")
                {
                    RefreshCpuBoostView();
                    _ = RefreshCpuBoost60SpecsAndPlansAsync();
                }
                if (screenId == "DR06" && DriverSourcesList.Count == 0) _ = RunDefaultIndependentDriverScanAsync();
                if (screenId is "F16" or "F09" && _lastHibernateSnapshot is null) _ = RefreshSystemEnergy60Async();
                if (screenId is "F31" or "F31_DNS" or "F31_DIAG" or "F31_HIST" && NetworkAdapters.Count == 0) _ = RefreshNetworkAdaptersAsync();
                if (screenId == "F32" && DiscoveredGames.Count == 0) _ = DiscoverGamesAsync();
                if (screenId == "F24") RefreshMetricsDiagnosticsUi();
                RefreshCurrentScreenView(rebuildRows: true);
            }).Task ?? Task.CompletedTask).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { /* superseded */ }
        catch { /* fault isolation */ }
    }

    private void RebuildDebloatChecklistRows()
    {
        var scan = _cachedTempScan ?? new TempScanSummary([], 0, 0, 0, 0, DateTimeOffset.UtcNow);
        var privacyToggles = _cachedUserPrivacyToggles ?? _privacyRegistry.InspectUserPrivacyToggles();
        // Compute inventory fingerprint on FULL unfiltered inventory so switching presets preserves manual selections (AC68)
        var allItems = _debloat.BuildChecklist(_cachedApps, _cachedStartup, _cachedServices, scan, _cachedFeaturesTasks, "Personalizado", privacyToggles);
        string newFingerprint = DebloatChecklistService.ComputeInventoryFingerprint(allItems);

        if (!string.IsNullOrEmpty(_debloatInventoryFingerprint) && _debloatInventoryFingerprint != newFingerprint)
        {
            _debloatSelectedIds.Clear();
        }
        _debloatInventoryFingerprint = newFingerprint;

        var items = SelectedDebloatPreset == "Personalizado"
            ? allItems
            : _debloat.BuildChecklist(_cachedApps, _cachedStartup, _cachedServices, scan, _cachedFeaturesTasks, SelectedDebloatPreset, privacyToggles);
        _cachedDebloatItems = items;

        DebloatChecklistRows.Clear();
        foreach (var item in items)
        {
            bool isChecked = _debloatSelectedIds.Contains(item.Id);
            bool isExcl = _debloatManualExclusions.Contains(item.Id);
            DebloatChecklistRows.Add(new DebloatChecklistRowVm(item, isChecked, isExcl, OnDebloatRowToggled));
        }
        UpdateDebloatCounters();
    }

    private void SyncGamingProfilesCollection()
    {
        GamingProfiles.Clear();
        foreach (var gp in _cachedGamingProfiles) GamingProfiles.Add(gp);
        SelectedGamingProfile ??= GamingProfiles.FirstOrDefault();
    }

    private void RefreshCurrentScreenView(bool rebuildRows)
    {
        var frame = _lastFrame;
        FreshnessBadge = frame is not null
            ? $"Atualizado {frame.CapturedUtc.ToLocalTime():HH:mm:ss} • Dados reais"
            : "Aguardando coleta...";

        if (CurrentScreenId == "F01")
        {
            UpdateHomeTelemetry(frame);
            UpdateIgnite40Telemetry(frame);
            // Debounce Saúde do PC conflict check on Home to 10s so UI idle CPU stays < 1.5% (5.5 perf fix)
            if ((DateTimeOffset.UtcNow - _lastIgnite51RefreshUtc).TotalSeconds >= 10)
            {
                _lastIgnite51RefreshUtc = DateTimeOffset.UtcNow;
                RefreshIgnite51Views();
            }
            return;
        }
        if (CurrentScreenId == "F20")
        {
            if (rebuildRows) RefreshCpuBoostView();
            return;
        }
        if (CurrentScreenId == "F24")
        {
            RefreshMetricsDiagnosticsUi();
            return;
        }
        if (CurrentScreenId is "DR06" or "F31" or "F31_DNS" or "F31_DIAG" or "F31_HIST" or "F32")
        {
            return;
        }
        if (CurrentScreenId is "F26" or "F27" or "F28" or "F29_CLEAN" or "F29")
        {
            RefreshIgnite51Views();
            return;
        }
        if (CurrentScreenId == "F21")
        {
            UpdateHomeTelemetry(frame);
            UpdateIgnite40Telemetry(frame);
            return;
        }
        if (CurrentScreenId == "CP01")
        {
            RefreshCpuParkingView(frame);
            return;
        }
        if (CurrentScreenId == "CP02")
        {
            RefreshCpuEnergyView();
            return;
        }
        if (CurrentScreenId == "F07")
        {
            return;
        }
        if (CurrentScreenId == "F13")
        {
            UpdateGamingProfilesView(frame);
            return;
        }
        if (CurrentScreenId == "WB01")
        {
            UpdateWorkloadBalanceView(frame);
            return;
        }

        var kpis = new List<KpiCardVm>(4);
        var rows = rebuildRows ? new List<DetailRowVm>() : null;

        switch (CurrentScreenId)
        {
            case "F02": BuildCpuOverview(frame, kpis, rows); break;
            case "F20": BuildTuningCenter(frame, kpis, rows); break;
            case "F03": BuildGpuHardware(frame, kpis, rows); break;
            case "F04": BuildMemory(frame, kpis, rows); break;
            case "F05": BuildProcesses(frame, kpis, rows); break;
            case "F15": BuildBenchmark(kpis, rows); break;
            case "F14": BuildLatency(kpis, rows); break;
            case "DB01": BuildFeaturesAndTasks(kpis, rows); break;
            case "F06": BuildStartup(kpis, rows); break;
            case "F08": BuildServices(kpis, rows); break;
            case "F11": BuildStorage(frame, kpis, rows); break;
            case "F12": BuildApps(kpis, rows); break;
            case "F19": BuildDriversOverview(kpis, rows); break;
            case "DR02": BuildDriversMissing(kpis, rows); break;
            case "DR03": BuildDriversUpdates(kpis, rows); break;
            case "DR04": BuildDriversProblems(kpis, rows); break;
            case "DR05": BuildDriversHistory(kpis, rows); break;
            case "F09": BuildPrivacy(kpis, rows); break;
            case "F10": BuildRegistry(kpis, rows); break;
            case "F16": BuildDiagnostics(kpis, rows); break;
            case "F17": BuildRecovery(kpis, rows); break;
            case "F18": BuildSettingsCards(kpis); break;
        }

        SyncKpiCardsInPlace(kpis);
        if (rows is not null)
        {
            var prevKey = SelectedDetailRow?.Col1;
            DetailRows.Clear();
            foreach (var r in rows) DetailRows.Add(r);
            if (prevKey is not null)
            {
                SelectedDetailRow = DetailRows.FirstOrDefault(r => r.Col1 == prevKey);
            }
        }
    }

    private void SyncKpiCardsInPlace(List<KpiCardVm> next)
    {
        if (KpiCards.Count == next.Count)
        {
            for (int i = 0; i < next.Count; i++)
            {
                if (KpiCards[i] != next[i]) KpiCards[i] = next[i];
            }
            return;
        }
        KpiCards.Clear();
        foreach (var k in next) KpiCards.Add(k);
    }

    private void UpdateHomeTelemetry(TelemetryFrame? f)
    {
        UpdateHomeDriversSummary();
        HomeAppsCountText = _cachedApps.Count > 0 ? $"{_cachedApps.Count} instalados" : "Inventário pronto";

        if (f is null) return;
        var gpu = f.Gpus.Count > 0 ? f.Gpus[0] : null;
        var sysDrive = f.Storage.Count > 0 ? f.Storage[0] : null;

        CpuValueText = f.Cpu.UsagePercent.FormatDisplay(v => $"{v:F0}%");
        CpuFillPercent = f.Cpu.UsagePercent.HasValidValue ? f.Cpu.UsagePercent.Value : 0;
        CpuSubText = $"Uso geral • {f.Cpu.PhysicalCores}C/{f.Cpu.LogicalProcessors}T";

        GpuValueText = gpu is not null ? gpu.Utilization3DPercent.FormatDisplay(v => $"{v:F0}%") : "N/D";
        GpuFillPercent = gpu?.Utilization3DPercent.HasValidValue == true ? gpu.Utilization3DPercent.Value : 0;
        GpuSubText = gpu is not null && gpu.VramDedicatedTotalGb.HasValidValue
            ? $"VRAM {gpu.VramUsedGb.FormatDisplay(v => $"{v:F1}")} / {gpu.VramDedicatedTotalGb.Value:F1} GB"
            : "Motor 3D • driver-free";

        RamValueText = f.Memory.UsagePercent.FormatDisplay(v => $"{v:F0}%");
        RamFillPercent = f.Memory.UsagePercent.HasValidValue ? f.Memory.UsagePercent.Value : 0;
        RamSubText = $"{f.Memory.UsedGb.FormatDisplay(v => $"{v:F1}")} / {f.Memory.TotalGb.FormatDisplay(v => $"{v:F1} GB")}";

        // Physical Disk Active (%) vs Volume Occupancy (%) are strictly separated in IGNITE 5.5 (AC202)
        if (f.PrimaryDiskActivePercent is { HasValidValue: true } diskAct)
        {
            DiskValueText = $"{diskAct.Value:F0}%";
            DiskFillPercent = Math.Clamp(diskAct.Value, 0, 100);
            string osLetter = (Environment.SystemDirectory.Length >= 2 ? Environment.SystemDirectory[..2] : "C:").ToUpperInvariant();
            var matchedOsDisk = f.PhysicalDisks?.FirstOrDefault(d =>
                d.MappedDriveLetters.Any(l => string.Equals(l, osLetter, StringComparison.OrdinalIgnoreCase)) && d.ActivePercent.HasValidValue)
                ?? f.PhysicalDisks?.FirstOrDefault(d => d.ActivePercent.HasValidValue);
            DiskSubText = matchedOsDisk is not null && matchedOsDisk.MappedDriveLetters.Count > 0
                ? $"Atividade física ({string.Join("/", matchedOsDisk.MappedDriveLetters)}) • PDH"
                : "Atividade física • PDH";
        }
        else
        {
            DiskValueText = f.IsWarming ? "…" : "N/D";
            DiskFillPercent = 0;
            DiskSubText = f.IsWarming ? "Aquecendo amostra delta PDH…" : "Atividade física N/D";
        }
        HomeStorageOccupancyText = sysDrive is not null
            ? $"Armazenamento {sysDrive.DriveLetter} ocupado: {sysDrive.UsedPercent:F0}% ({sysDrive.FreeGb:F1} GB livres de {sysDrive.TotalGb:F0} GB)"
            : "Armazenamento volume: N/D";

        var w = f.ProcessWindow;
        HomeProcessesCountText = $"{w.TotalObserved} observados na janela";
        HomeProcessesDetailText = $"{w.CpuObserved} com atividade de CPU • {w.IdleInWindow} ociosos • {w.Unknown} N/D";
    }

    private void UpdateHomeDriversSummary()
    {
        if (_cachedDrivers is null)
        {
            HomeDriversMissingText = "Inspecionando dispositivos PnP offline...";
            HomeDriversUpdatesText = "A consultar sob demanda no Windows Update";
            return;
        }
        int code28 = _cachedDrivers.MissingOrUnconfiguredDevices.Count(d => d.Classification == DriverClassification.MissingDriver);
        int code1 = _cachedDrivers.MissingOrUnconfiguredDevices.Count(d => d.Classification == DriverClassification.NotConfigured);
        HomeDriversMissingText = code28 == 0 && code1 == 0
            ? $"0 ausentes (Código 28) • {_cachedDrivers.AllPresentDevices.Count} dispositivos presentes OK"
            : $"{code28} sem driver (28), {code1} não configurado(s) (1) • consulte a central";

        HomeDriversUpdatesText = _cachedDrivers.GlobalWuaState switch
        {
            DriverOfferState.NotScanned => "A consultar • abra Drivers para verificar no Windows Update",
            DriverOfferState.OfferAvailable => $"{_cachedDrivers.WuaOffers.Count} oferta(s) oficial(is) WUA (revisão individual)",
            DriverOfferState.NoOfferFromCurrentSource => "0 ofertas pendentes no Windows Update",
            DriverOfferState.Offline => "Offline • diagnóstico PnP local preservado",
            DriverOfferState.Managed => "Gerenciado por política do Windows (GPO/MDM)",
            _ => _cachedDrivers.WuaStatusMessage
        };
    }

    private void RefreshCpuParkingView(TelemetryFrame? f)
    {
        var topo = f?.CpuTopology;
        var diag = _cachedPowerDiag;

        if (topo is not null)
        {
            CpPhysicalCoresText = topo.PhysicalCores.ToString();
            CpLogicalCoresText = topo.LogicalProcessors.ToString();
            CpUnparkedText = topo.UnparkedCount.ToString();
            CpParkedText = topo.ParkedCount.ToString();
            int denom = Math.Max(1, topo.LogicalProcessors);
            CpUnparkedPercent = Math.Round(100.0 * topo.UnparkedCount / denom, 1);
            CpParkedPercent = Math.Round(100.0 * topo.ParkedCount / denom, 1);
            CpTopologySummary = $"{topo.PhysicalCores} físicos • {topo.LogicalProcessors} lógicos • {topo.ProcessorGroups} grupo(s) • {(topo.UnknownCount > 0 ? $"{topo.UnknownCount} N/D" : "consulta por CPU Set")}";
            CpSourceSummary = topo.SourceName;

            LogicalCoreTiles.Clear();
            foreach (var tile in topo.LogicalTiles) LogicalCoreTiles.Add(tile);
        }

        if (diag is not null)
        {
            CpActivePlanText = $"{diag.ActiveSchemeName} • {(diag.IsOnAcPower ? "CA (Tomada)" : "Bateria (DC)")}";
            CpParkingActionSummary = diag.CoreParkingSummary;
            CpMinCoresPercent = diag.CpMinCoresAc ?? 0;
        }
    }

    private void RefreshCpuEnergyView()
    {
        var diag = _cachedPowerDiag ?? _powerPlans.InspectDiagnostics(_lastFrame?.ConflictingOptimizers.Count > 0, _cachedIntegrity.IsHealthy);
        _cachedPowerDiag = diag;

        EnergyAcStatusText = diag.IsOnAcPower ? "Conectada (CA)" : "Em bateria (DC — aplicação CA bloqueada)";
        EnergyActivePlanText = diag.ActiveSchemeName;
        EnergyMaxStatusSummary = SelectedPowerProfileId switch
        {
            "balanced" => "Perfil Equilibrado nativo do Windows: balanço padrão entre desempenho e eficiência.",
            "high" => "Perfil Alto desempenho nativo do Windows: reduz transições de economia sem modificar estacionamento automaticamente.",
            _ => diag.MaximumAcStatusSummary
        };

        PowerPreviewRows.Clear();
        foreach (var row in diag.MaximumAcPreviewRows) PowerPreviewRows.Add(row);

        PowerGates.Clear();
        foreach (var gate in diag.MaximumAcGates) PowerGates.Add(gate);
    }

    private void BuildCpuOverview(TelemetryFrame? f, List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var topo = f?.CpuTopology;
        var win = f?.ProcessWindow;
        kpis.Add(new("Uso de CPU", f?.Cpu.UsagePercent.FormatDisplay(v => $"{v:F1}%") ?? "N/D", f is not null ? $"{f.Cpu.PhysicalCores}C / {f.Cpu.LogicalProcessors}T" : "Win32"));
        kpis.Add(new("Frequência", f?.Cpu.FrequencyMhz.FormatDisplay(v => $"{v:F0} MHz") ?? "N/D", "PerfCounter (% Processor Performance)"));
        kpis.Add(new("Processos observados", win is not null ? win.TotalObserved.ToString() : "N/D", win is not null ? $"{win.CpuObserved} ativos • {win.IdleInWindow} ociosos" : "Janela monotônica"));
        kpis.Add(new("Plano ativo", _cachedPowerDiag?.ActiveSchemeName ?? "N/D", "PowrProf.dll"));

        if (rows is null) return;
        Col1Header = "Indicador de CPU"; Col2Header = "Leitura real"; Col3Header = "Fonte oficial"; Col4Header = "Observação";
        rows.Add(new("Topologia de núcleos", topo is not null ? $"{topo.PhysicalCores} físicos / {topo.LogicalProcessors} lógicos (SMT={(topo.HasSmt ? "Sim" : "Não")})" : "N/D", "GetLogicalProcessorInformationEx", "Estacionamento detalhado em CPU > Estacionamento"));
        rows.Add(new("Janela de processos (AC61)", win is not null ? $"Total={win.TotalObserved} | Atividade CPU={win.CpuObserved} | Ociosos={win.IdleInWindow} | N/D={win.Unknown}" : "N/D", "PID + StartTime UTC", "Nunca equivale a execução simultânea física"));
        rows.Add(new("Temperatura CPU", "N/D", "Política driver-free", "Sem WinRing0/PawnIO; consulte CPU > Overclock e tuning"));
        if (_cachedPowerDiag is not null)
        {
            rows.Add(new("Alimentação / Plano", $"{_cachedPowerDiag.ActiveSchemeName} ({(_cachedPowerDiag.IsOnAcPower ? "CA" : "Bateria")})", "PowrProf.dll", "Perfis de energia em CPU > Energia (CP02)"));
        }
    }

    private void BuildTuningCenter(TelemetryFrame? f, List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var snap = _cachedTuning ?? _tuning.InspectPlatform(_inventory.GetInventory(), f?.Gpus ?? [], _hardwareMetrics.LastVendorGpuProbe);
        _cachedTuning = snap;
        kpis.Add(new("Fabricante CPU", snap.CpuVendor, snap.CpuModel));
        kpis.Add(new("Fabricante GPU", snap.PrimaryGpuVendor, snap.PrimaryGpuModel));
        kpis.Add(new("Boost CPU", "PowrProf nativo", "Sem aplicativo externo"));
        kpis.Add(new("GPU R2", snap.GpuAutoTuningApproved ? "Homologado" : "Bloqueado", "Gate fail-closed"));

        if (rows is null) return;
        Col1Header = "Política"; Col2Header = "Escopo"; Col3Header = "Estado"; Col4Header = "Detalhe";
        foreach (string b in snap.SafetyBoundaries)
        {
            rows.Add(new("Segurança 5.5", "CPU / GPU", "Ativo", b));
        }
    }

    private void BuildDriversOverview(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var d = _cachedDrivers;
        int total = d?.AllPresentDevices.Count ?? 0;
        int missing28 = d?.MissingOrUnconfiguredDevices.Count(x => x.Classification == DriverClassification.MissingDriver) ?? 0;
        int notCfg1 = d?.MissingOrUnconfiguredDevices.Count(x => x.Classification == DriverClassification.NotConfigured) ?? 0;
        int problems = d?.ProblemDevices.Count ?? 0;

        kpis.Add(new("Dispositivos presentes", total.ToString(), "SetupAPI / CfgMgr32 offline"));
        kpis.Add(new("Sem driver (Cód. 28)", missing28.ToString(), "Detecção 100% offline"));
        kpis.Add(new("Não configurados (1)", notCfg1.ToString(), "Separado de Cód. 28"));
        kpis.Add(new("Problemas PnP", problems.ToString(), "Códigos 10/22/31/43 etc."));

        if (rows is null || d is null) return;
        Col1Header = "Dispositivo PnP"; Col2Header = "Classe / Fornecedor"; Col3Header = "Driver instalado"; Col4Header = "Estado PnP";
        foreach (var dev in d.AllPresentDevices.Take(160))
        {
            rows.Add(new(dev.DisplayName, $"{dev.DeviceClass} • {dev.Manufacturer}", $"{dev.InstalledVersion} ({dev.InstalledDate})", dev.ProblemDisplay, dev));
        }
    }

    private void BuildDriversMissing(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var d = _cachedDrivers;
        int c28 = d?.MissingOrUnconfiguredDevices.Count(x => x.Classification == DriverClassification.MissingDriver) ?? 0;
        int c1 = d?.MissingOrUnconfiguredDevices.Count(x => x.Classification == DriverClassification.NotConfigured) ?? 0;
        kpis.Add(new("Sem driver (Cód. 28)", c28.ToString(), "Confirmado pelo Windows"));
        kpis.Add(new("Não configurados (1)", c1.ToString(), "Separado de Cód. 28"));
        kpis.Add(new("Fonte offline", "SetupAPI + CfgMgr32", "Sem acesso à rede"));
        kpis.Add(new("Ofertas WUA", d?.WuaOffers.Count.ToString() ?? "0", d?.GlobalWuaState.ToString() ?? "NotScanned"));

        if (rows is null || d is null) return;
        Col1Header = "Dispositivo"; Col2Header = "Problema PnP"; Col3Header = "Oferta oficial"; Col4Header = "Hardware ID";
        foreach (var dev in d.MissingOrUnconfiguredDevices)
        {
            rows.Add(new(dev.DisplayName, dev.ProblemDisplay, dev.OfferDisplay, dev.HardwareId, dev));
        }
        if (rows.Count == 0)
        {
            rows.Add(new("Nenhum driver ausente (Código 28) ou não configurado (Código 1)", "Sem problema reportado", d.GlobalWuaState.ToString(), $"{d.AllPresentDevices.Count} dispositivos presentes inspecionados offline"));
        }
    }

    private void BuildDriversUpdates(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var d = _cachedDrivers;
        kpis.Add(new("Ofertas WUA", (d?.WuaOffers.Count ?? 0).ToString(), "Somente leitura"));
        kpis.Add(new("Estado da consulta", d?.GlobalWuaState.ToString() ?? "NotScanned", "Sob demanda"));
        kpis.Add(new("Instalação em lote", "Bloqueada", "driver_policy.json"));
        kpis.Add(new("Firmware / BIOS", "Proibido", "Somente suporte oficial"));

        if (rows is null) return;
        Col1Header = "Oferta oficial WUA"; Col2Header = "Classe / Fabricante"; Col3Header = "Hardware ID"; Col4Header = "Política";
        if (d is not null && d.WuaOffers.Count > 0)
        {
            foreach (var o in d.WuaOffers)
            {
                rows.Add(new(o.Title, $"{o.DriverClass} • {o.DriverManufacturer}", o.HardwareId, o.PolicyNote, o));
            }
        }
        else
        {
            rows.Add(new(d?.WuaStatusMessage ?? "Clique em 'Consultar ofertas' para consultar o Windows Update.", "Windows Update (WUA)", "—", "Sem inferência de desatualização por data"));
        }
    }

    private void BuildDriversProblems(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var d = _cachedDrivers;
        kpis.Add(new("Dispositivos com problema", (d?.ProblemDevices.Count ?? 0).ToString(), "DN_HAS_PROBLEM"));
        kpis.Add(new("Ausentes (28)", (d?.MissingOrUnconfiguredDevices.Count(x => x.Classification == DriverClassification.MissingDriver) ?? 0).ToString(), "Na aba Ausentes"));
        kpis.Add(new("Ação recomendada", "Gerenciador oficial", "devmgmt.msc"));
        kpis.Add(new("Forçar driver", "Proibido", "Invariante AC50"));

        if (rows is null || d is null) return;
        Col1Header = "Dispositivo"; Col2Header = "Código de problema"; Col3Header = "Classe"; Col4Header = "Instância PnP";
        foreach (var dev in d.ProblemDevices)
        {
            rows.Add(new(dev.DisplayName, dev.ProblemDisplay, dev.DeviceClass, dev.InstanceId, dev));
        }
        if (rows.Count == 0)
        {
            rows.Add(new("Nenhum dispositivo com código de problema PnP ativo", "OK", "Todos presentes", "Dispositivos desativados (Cód. 22) aparecem aqui quando presentes"));
        }
    }

    private void BuildDriversHistory(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var d = _cachedDrivers;
        kpis.Add(new("Registros locais", (d?.History.Count ?? 0).ToString(), "Sessão atual"));
        kpis.Add(new("Drivers inbox", "Não exportáveis", "Sem rollback universal"));
        kpis.Add(new("Catálogo terceiros", "Bloqueado", "Allowlist oficial"));
        kpis.Add(new("Modo atual", "Read-Only", "approved_install_actions=[]"));

        if (rows is null || d is null) return;
        Col1Header = "Evento"; Col2Header = "Alvo"; Col3Header = "Data UTC"; Col4Header = "Resumo";
        foreach (var h in d.History)
        {
            rows.Add(new(h.EventType, h.Target, h.TimestampUtc.ToString("yyyy-MM-dd HH:mm:ss"), h.Summary, h));
        }
    }

    private void BuildFeaturesAndTasks(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        kpis.Add(new("Total inventariado", _cachedFeaturesTasks.Count.ToString(), "Recursos e tarefas"));
        kpis.Add(new("Protegidos (Microsoft)", _cachedFeaturesTasks.Count(x => x.IsProtected).ToString(), "Defender / Servicing"));
        kpis.Add(new("Terceiros / revisão", _cachedFeaturesTasks.Count(x => !x.IsProtected).ToString(), "Revisar R1"));
        kpis.Add(new("Escrita automática", "Bloqueada", "Somente inspeção"));

        if (rows is null) return;
        Col1Header = "Item"; Col2Header = "Tipo / Origem"; Col3Header = "Risco"; Col4Header = "Estado";
        foreach (var ft in _cachedFeaturesTasks)
        {
            rows.Add(new(ft.Name, $"{ft.Kind} • {ft.Origin}", ft.RiskLabel, ft.StateLabel, ft));
        }
    }

    private void UpdateGamingProfilesView(TelemetryFrame? f)
    {
        DetectedLiveApps.Clear();
        if (f is not null)
        {
            foreach (var app in f.DetectedLiveApps) DetectedLiveApps.Add(app);
        }

        var inv = _inventory.GetInventory();
        int conflicts = f?.ConflictingOptimizers.Count ?? 0;
        GamingChecklist.Clear();
        GamingChecklist.Add(new("Alimentação do Sistema", inv.IsOnBattery ? "Bateria (DC) — modo econômico" : "Tomada (AC) — pronto para jogos", inv.IsOnBattery ? "warning" : "primary"));
        GamingChecklist.Add(new("Conflitos (Quick CPU / ISLC)", conflicts == 0 ? "Nenhum conflito detectado" : $"{string.Join(", ", f!.ConflictingOptimizers)} ativo (escrita suspensa)", conflicts == 0 ? "primary" : "error"));
        GamingChecklist.Add(new("Live Shield (OBS / TikTok)", DetectedLiveApps.Any(a => a.IsRunning && a.Category.Contains("Live", StringComparison.OrdinalIgnoreCase)) ? "Transmissão/gravação detectada — proteção ativa" : "Pronto (detecção passiva sem acesso privado)", "primary"));
        GamingChecklist.Add(new("Garantia Anti-Cheat", "Zero DLL injection · Zero WinRing0/PawnIO · Vanguard/EAC preservados", "primary"));
    }

    private void UpdateWorkloadBalanceView(TelemetryFrame? f)
    {
        var gpu = f is not null && f.Gpus.Count > 0 ? f.Gpus[0] : null;
        var sysDrive = f is not null && f.Storage.Count > 0 ? f.Storage[0] : null;
        var diag = WorkloadBalanceAnalyzer.Classify(_workload.Samples);

        var kpis = new List<KpiCardVm>
        {
            new("FPS do jogo", _lastCapture?.Summary is not null ? $"{_lastCapture.Summary.MeanFps:F1}" : "N/D", _lastCapture is not null ? _lastCapture.SchemaVersion : "Sem captura PresentMon"),
            new("p99 / Stutters", _lastCapture?.Summary is not null ? $"{_lastCapture.Summary.P99Ms:F1} ms ({_lastCapture.Summary.StuttersPerMinute:F1}/m)" : "N/D", "Nearest-rank (>50 ms)"),
            new("CPU / GPU 3D / Encode", f is not null ? $"{f.Cpu.UsagePercent.FormatDisplay(v => $"{v:F0}%")} / {gpu?.Utilization3DPercent.FormatDisplay(v => $"{v:F0}%") ?? "N/D"} / {gpu?.VideoEncodePercent.FormatDisplay(v => $"{v:F0}%") ?? "N/D"}" : "N/D", "Sincronizado"),
            new("Qualidade da coleta", IsWorkloadObserving ? $"Ativa ({_workload.Samples.Count}s)" : (_workload.Samples.Count > 0 ? $"Pronta ({_workload.Samples.Count})" : "Aguardando"), diag.IsLowConfidence ? "Amostra baixa" : "Sustentada")
        };
        SyncKpiCardsInPlace(kpis);

        WbMetricsStripText =
            $"CPU: {f?.Cpu.UsagePercent.FormatDisplay(v => $"{v:F1}%") ?? "N/D"}  ·  " +
            $"GPU 3D: {gpu?.Utilization3DPercent.FormatDisplay(v => $"{v:F1}%") ?? "N/D"}  ·  " +
            $"Encoder: {gpu?.VideoEncodePercent.FormatDisplay(v => $"{v:F1}%") ?? "N/D"}  ·  " +
            $"VRAM: {gpu?.VramUsedGb.FormatDisplay(v => $"{v:F1} GB") ?? "N/D"}  ·  " +
            $"RAM livre: {f?.Memory.AvailableGb.FormatDisplay(v => $"{v:F1} GB") ?? "N/D"}  ·  " +
            $"Disco: {(sysDrive is not null ? $"{sysDrive.UsedPercent:F0}%" : "N/D")}";

        WorkloadDiagnosisLabel = diag.Label;
        WorkloadEvidenceText = diag.EvidenceSummary;
        WorkloadTimelineStatus = IsWorkloadObserving
            ? $"Observação passiva ativa ({_workload.Samples.Count} janelas) • Sem injeção ou mutação"
            : (_workload.Samples.Count > 0 ? $"Sessão pausada ({_workload.Samples.Count} janelas coletadas)." : "Nenhuma captura iniciada. Dados ausentes nunca são exibidos como zero.");

        WorkloadRecommendations.Clear();
        foreach (var rec in diag.Recommendations) WorkloadRecommendations.Add("• " + rec);

        var series = _workload.Samples.Where(s => s.CpuUsagePercent.HasValue).Select(s => s.CpuUsagePercent!.Value).ToList();
        SyncDoubleSeries(WorkloadSparkline, series);
        PrimaryActionLabel = IsWorkloadObserving ? "Parar observação" : "Iniciar observação";
    }

    private void BuildGpuHardware(TelemetryFrame? f, List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var gpu = f is not null && f.Gpus.Count > 0 ? f.Gpus[0] : null;
        kpis.Add(new("GPU 3D", gpu?.Utilization3DPercent.FormatDisplay(v => $"{v:F1}%") ?? "N/D", "Motor gráfico"));
        kpis.Add(new("VRAM", gpu is not null && gpu.VramDedicatedTotalGb.HasValidValue ? $"{gpu.VramUsedGb.FormatDisplay(v => $"{v:F1}")} / {gpu.VramDedicatedTotalGb.Value:F1} GB" : "N/D", "Dedicada"));
        kpis.Add(new("Video Encode", gpu?.VideoEncodePercent.FormatDisplay(v => $"{v:F1}%") ?? "N/D", "Codificação"));
        kpis.Add(new("Temperatura", gpu?.TemperatureCelsius.FormatDisplay(v => $"{v:F1} °C") ?? "N/D", "API oficial user-mode"));

        if (rows is null || f is null) return;
        Col1Header = "Adaptador / Motor"; Col2Header = "Leitura real"; Col3Header = "Driver / Origem"; Col4Header = "Política";
        foreach (var g in f.Gpus)
        {
            rows.Add(new(g.Name, $"VRAM {g.VramDedicatedTotalGb.FormatDisplay(v => $"{v:F1} GB")}", $"Driver {g.DriverVersion}", g.CapabilityNote));
            rows.Add(new("Motores 3D / Encode / Decode", $"{g.Utilization3DPercent.FormatDisplay(v => $"{v:F0}%")} / {g.VideoEncodePercent.FormatDisplay(v => $"{v:F0}%")} / {g.VideoDecodePercent.FormatDisplay(v => $"{v:F0}%")}", "PDH GPU Engine", "Somente leitura"));
        }
    }

    private void BuildMemory(TelemetryFrame? f, List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        kpis.Add(new("RAM disponível", f?.Memory.AvailableGb.FormatDisplay(v => $"{v:F2} GB") ?? "N/D", f is not null ? $"de {f.Memory.TotalGb.FormatDisplay(v => $"{v:F1} GB")}" : ""));
        kpis.Add(new("Commit", f?.Memory.CommitUsedGb.FormatDisplay(v => $"{v:F1} GB") ?? "N/D", f is not null ? $"Limite {f.Memory.CommitLimitGb.FormatDisplay(v => $"{v:F1} GB")}" : ""));
        kpis.Add(new("Cache / Standby", f?.Memory.SystemCacheGb.FormatDisplay(v => $"{v:F2} GB") ?? "N/D", "Reaproveitável (preservado)"));
        kpis.Add(new("Hard Faults/s", f?.Memory.HardFaultsPerSec.FormatDisplay(v => $"{v:F1}/s") ?? "N/D", "Page Reads/s"));

        if (rows is null || f is null) return;
        Col1Header = "Indicador"; Col2Header = "Leitura real"; Col3Header = "Fonte"; Col4Header = "Avaliação";
        rows.Add(new("Memória física em uso", $"{f.Memory.UsedGb.FormatDisplay(v => $"{v:F2} GB")} ({f.Memory.UsagePercent.FormatDisplay(v => $"{v:F1}%")})", "GlobalMemoryStatusEx", f.Memory.PressureDiagnosis));
        rows.Add(new("Memória disponível", f.Memory.AvailableGb.FormatDisplay(v => $"{v:F2} GB"), "GlobalMemoryStatusEx", "Livre + standby reutilizável"));
        rows.Add(new("Commit total / limite", $"{f.Memory.CommitUsedGb.FormatDisplay(v => $"{v:F2} GB")} / {f.Memory.CommitLimitGb.FormatDisplay(v => $"{v:F2} GB")}", "GetPerformanceInfo", "Pagefile preservado"));
        rows.Add(new("Hard Faults (Page Reads/s)", f.Memory.HardFaultsPerSec.FormatDisplay(v => $"{v:F1} /s"), "PerformanceCounter", "Indicador real de pressão"));
    }

    private void BuildProcesses(TelemetryFrame? f, List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var w = f?.ProcessWindow;
        kpis.Add(new("Observados (janela)", w is not null ? w.TotalObserved.ToString() : "N/D", "Snapshot PID + StartTime"));
        kpis.Add(new("Com atividade CPU", w is not null ? w.CpuObserved.ToString() : "N/D", "Delta CPU > 0"));
        kpis.Add(new("Ociosos na janela", w is not null ? w.IdleInWindow.ToString() : "N/D", "Delta CPU = 0"));
        kpis.Add(new("Desconhecidos (N/D)", w is not null ? w.Unknown.ToString() : "N/D", "Protegidos / novos"));

        if (rows is null || f is null) return;
        Col1Header = "Processo (PID)"; Col2Header = "CPU % (Núcleos eq.)"; Col3Header = "Working Set / Privado"; Col4Header = "Classificação";
        foreach (var p in f.Processes)
        {
            rows.Add(new($"{p.Name} ({p.Pid})", p.CpuDisplay, $"{p.WorkingSetMb:F0} MB / {p.PrivateBytesMb:F0} MB", p.StatusTag, p));
        }
    }

    private void BuildBenchmark(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var summary = _lastCapture?.Summary;
        var report = _benchmark.EvaluatePairedProtocol();
        kpis.Add(new("FPS médio", summary is not null ? $"{summary.MeanFps:F1}" : "N/D", "1000*n / soma(ms)"));
        kpis.Add(new("1% Low", summary?.OnePercentLow is not null ? $"{summary.OnePercentLow.Value:F1}" : "N/D", "Média 1% mais lentos"));
        kpis.Add(new("p99 Frametime", summary is not null ? $"{summary.P99Ms:F2} ms" : "N/D", "Nearest-rank"));
        kpis.Add(new("Stutters/min", summary is not null ? $"{summary.StuttersPerMinute:F1}" : "N/D", "Limiar > 50 ms"));

        if (rows is null) return;
        Col1Header = "Cenário / Condição"; Col2Header = "FPS médio / 1% Low"; Col3Header = "p99 / Amostras"; Col4Header = "Evidência";
        foreach (var run in _benchmark.Runs)
        {
            rows.Add(new($"{run.Condition} — {run.ScenarioName}", $"{run.Stats.MeanFps:F1} / {run.Stats.OnePercentLow?.ToString("F1") ?? "N/D"}", $"{run.Stats.P99Ms:F2} ms (n={run.Stats.Count})", run.HardwareTag));
        }
        if (rows.Count == 0)
        {
            rows.Add(new("A • Jogo sozinho", "N/D", "Não executado", "Selecione condição e importe CSV PresentMon"));
            rows.Add(new("B • Jogo + carga local", "N/D", "Não executado", "Mesma cena e duração"));
            rows.Add(new("C / D • IGNITE passivo vs Ação", "N/D", "Não executado", report.Conclusion));
        }
        else
        {
            string deltaStr = report.ActionEffectDeltaPercentDvsC.HasValue
                ? $"{report.ActionEffectDeltaPercentDvsC.Value:+0.00;-0.00}%"
                : "N/D";
            rows.Add(new("Avaliação pareada A/B/C/D", deltaStr, report.SecondaryQualityPreserved ? "Carga secundária OK" : "Perda secundária", report.Conclusion));
        }
    }

    private void BuildLatency(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var net = _lastNetworkDiag;
        kpis.Add(new("DPC / ISR (ETW)", "N/D (sob demanda)", "Sem coleta contínua"));
        kpis.Add(new("Ping médio", net?.AvgPingMs is not null ? $"{net.AvgPingMs.Value:F1} ms" : "N/D", net?.TargetHost ?? "1.1.1.1"));
        kpis.Add(new("Jitter", net?.JitterMs is not null ? $"{net.JitterMs.Value:F1} ms" : "N/D", "Variação entre pacotes"));
        kpis.Add(new("Perda de pacotes", net is not null ? $"{net.PacketLossPercent:F1}%" : "N/D", net is not null ? $"{net.ReceivedCount}/{net.SentCount} recebidos" : "Aguardando"));

        if (rows is null) return;
        Col1Header = "Métrica"; Col2Header = "Resultado"; Col3Header = "Fonte"; Col4Header = "Observação técnica";
        if (net is not null)
        {
            rows.Add(new($"Latência ICMP ({net.TargetHost})", $"Mín {net.MinPingMs:F1} / Méd {net.AvgPingMs:F1} / Máx {net.MaxPingMs:F1} ms", "System.Net.Ping", net.Disclaimer));
            rows.Add(new("Jitter / Perda", $"{net.JitterMs:F1} ms / {net.PacketLossPercent:F1}%", $"{net.SentCount} pacotes", "Não equivale a input lag físico"));
        }
        else
        {
            rows.Add(new("DPC / ISR", "N/D", "ETW sob demanda", "Diagnóstico apenas; nunca vendido como input lag"));
            rows.Add(new("Latência de rede", "Aguardando", "Destino aprovado (1.1.1.1)", "Clique em 'Iniciar diagnóstico'"));
        }
    }

    private void BuildStartup(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        kpis.Add(new("Itens detectados", _cachedStartup.Count.ToString(), "HKCU / HKLM / Pastas"));
        kpis.Add(new("Escopo Usuário", _cachedStartup.Count(x => x.Scope == "Usuário").ToString(), "HKCU"));
        kpis.Add(new("Escopo Máquina", _cachedStartup.Count(x => x.Scope == "Máquina").ToString(), "HKLM"));
        kpis.Add(new("Protegidos", _cachedStartup.Count(x => x.IsProtected).ToString(), "Segurança / Sistema"));

        if (rows is null) return;
        Col1Header = "Aplicativo"; Col2Header = "Origem"; Col3Header = "Escopo"; Col4Header = "Estado";
        foreach (var s in _cachedStartup) rows.Add(new(s.Name, s.SourceLocation, s.Scope, s.StatusLabel, s));
    }

    private void BuildServices(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        kpis.Add(new("Serviços totais", _cachedServices.Count.ToString(), "SCM Windows"));
        kpis.Add(new("Em execução", _cachedServices.Count(s => s.Status == "Running").ToString(), "Ativos agora"));
        kpis.Add(new("Protegidos", _cachedServices.Count(s => s.IsProtected).ToString(), "Críticos / Dependentes"));
        kpis.Add(new("Escrita inicial", "Bloqueada", "Somente inspeção"));

        if (rows is null) return;
        Col1Header = "Serviço"; Col2Header = "Estado / Início"; Col3Header = "Dependentes"; Col4Header = "Classificação";
        foreach (var s in _cachedServices.Take(120))
        {
            rows.Add(new($"{s.DisplayName} ({s.ServiceName})", $"{s.Status} • {s.StartType}", $"{s.DependentServicesCount} dep.", s.Classification, s));
        }
    }

    private void BuildStorage(TelemetryFrame? f, List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var sysDrive = f is not null && f.Storage.Count > 0 ? f.Storage[0] : null;
        double tempMb = (_cachedTempScan?.TotalEligibleBytes ?? 0) / (1024.0 * 1024.0);
        kpis.Add(new("Espaço livre", sysDrive is not null ? $"{sysDrive.FreeGb:F1} GB" : "N/D", sysDrive?.DriveLetter ?? "Sistema"));
        kpis.Add(new("Temporários elegíveis", _cachedTempScan is not null ? $"{tempMb:F1} MB" : "N/D", $"{_cachedTempScan?.EligibleCount ?? 0} arquivos"));
        kpis.Add(new("Em uso / Reparse", _cachedTempScan is not null ? $"{_cachedTempScan.SkippedInUseCount} / {_cachedTempScan.SkippedReparseCount}" : "N/D", "Ignorados/Bloqueados"));
        kpis.Add(new("Dados pessoais", "Excluídos", "Nunca tocados"));

        if (rows is null) return;
        Col1Header = "Volume / Arquivo"; Col2Header = "Tamanho / Livre"; Col3Header = "Tipo"; Col4Header = "Estado";
        if (f is not null)
        {
            foreach (var d in f.Storage)
            {
                rows.Add(new($"{d.DriveLetter} ({d.Label})", $"{d.FreeGb:F1} GB livres / {d.TotalGb:F1} GB", $"{d.FileSystem} • {d.MediaType}", $"{d.UsedPercent:F0}% usado • {d.HealthStatus}"));
            }
        }
        if (_cachedTempScan is not null)
        {
            foreach (var item in _cachedTempScan.Items.Take(50))
            {
                rows.Add(new(Path.GetFileName(item.FullPath), $"{item.SizeBytes / 1024.0:F1} KB", item.Category, item.StatusNote, item));
            }
        }
    }

    private void BuildApps(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        kpis.Add(new("Instalados", _cachedApps.Count.ToString(), "Win32 / MSI / AppX"));
        kpis.Add(new("Removíveis (oficial)", _cachedApps.Count(a => a.RemovalState == AppRemovalState.Removable).ToString(), "Revisar R2 individual"));
        kpis.Add(new("Somente modificar", _cachedApps.Count(a => a.RemovalState == AppRemovalState.ModifyOnly).ToString(), "Ex.: Edge sem uninstall"));
        kpis.Add(new("Protegidos", _cachedApps.Count(a => a.RemovalState == AppRemovalState.Protected).ToString(), "WebView2 / Sistema"));

        if (rows is null) return;
        Col1Header = "Aplicativo"; Col2Header = "Fornecedor / Versão"; Col3Header = "Escopo / Tipo"; Col4Header = "Elegibilidade";
        foreach (var a in _cachedApps.Take(160))
        {
            rows.Add(new(a.DisplayName, $"{a.Publisher} • {a.Version}", $"{a.Scope} ({a.SourceType})", $"{a.RemovalStateLabel} — {a.SafetyStatus}", a));
        }
    }

    private void BuildPrivacy(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        kpis.Add(new("Preferências", _cachedPrivacy.Count.ToString(), "Documentadas"));
        kpis.Add(new("Gerenciadas/Protegidas", _cachedPrivacy.Count(p => p.IsManagedByPolicy).ToString(), "MDM / Segurança"));
        kpis.Add(new("Telemetria IGNITE", CurrentSettings.TelemetryOptIn ? "Opt-in" : "Desligada", "Local-first"));
        kpis.Add(new("Política de auditoria", "Somente leitura", "Nunca alterada"));

        if (rows is null) return;
        Col1Header = "Categoria"; Col2Header = "Preferência"; Col3Header = "Estado real"; Col4Header = "Segurança / Controle";
        foreach (var p in _cachedPrivacy) rows.Add(new(p.Category, p.Name, p.CurrentState, p.SafetyNote, p));
    }

    private void BuildRegistry(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        kpis.Add(new("Chaves allowlisted", _cachedRegistry.Count.ToString(), "Documentadas"));
        kpis.Add(new("Política padrão", _registryPolicy?.DefaultMode ?? "deny_write", "Somente leitura"));
        kpis.Add(new("Escrita aprovada", (_registryPolicy?.ApprovedWriteKeys.Count ?? 0).ToString(), "Deny-by-default"));
        kpis.Add(new("Auditoria segurança", "Protegida", "Zero mutação"));

        if (rows is null) return;
        Col1Header = "Chave / Valor"; Col2Header = "Hive / View"; Col3Header = "Tipo / Valor atual"; Col4Header = "Política";
        foreach (var r in _cachedRegistry) rows.Add(new(r.DisplayName, r.HiveAndView, $"{r.ValueType}: {r.DisplayValue}", $"{r.PolicyMode} ({r.SourceRef})", r));
    }

    private void BuildDiagnostics(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        var inv = _inventory.GetInventory();
        bool hasThermal = _lastFrame?.Gpus.Any(g => g.TemperatureCelsius.HasValidValue) == true;
        var compat = _inventory.BuildCompatibilityReport(_lastFrame?.Gpus, hasThermal, hasNvmeOrSsd: true, policyManaged: false);

        kpis.Add(new("Plataforma", compat.IsWriteAllowedOnPlatform ? "Suportada" : "Somente leitura", $"{inv.OsEdition} • Build {inv.OsBuild} • {inv.Architecture}"));
        kpis.Add(new("HVCI / Ambiente", inv.HvciEnabled ? "HVCI preservado" : "Driver-free", inv.IsWindowsSandbox ? "Windows Sandbox (VM)" : inv.IsVirtualMachine ? "Máquina virtual" : $"Físico • DPI {inv.DpiScalePercent}%"));
        kpis.Add(new("Matriz de módulos", $"{compat.SupportedCount} / {compat.Features.Count}", $"{compat.ReadOnlyOrDegradedCount} leitura/N-D • {compat.BlockedOrUnsupportedCount} bloqueados"));
        kpis.Add(new("Eventos do Windows", $"{_cachedEvents.Count(e => e.Level == "Erro")} erros", $"{_cachedEvents.Count(e => e.Level == "Aviso")} avisos • Log de Segurança intocado"));

        if (rows is null) return;
        Col1Header = "Módulo / Evento"; Col2Header = "Compatibilidade / Nível"; Col3Header = "Escrita / Data"; Col4Header = "Justificativa técnica / Resumo";
        foreach (var feat in compat.Features)
        {
            rows.Add(new(feat.ModuleName, feat.StatusLabelPtBr, feat.CanMutate ? "Permitida (com prévia)" : "Somente leitura / bloqueada", feat.Reason));
        }
        foreach (var e in _cachedEvents.Take(25))
        {
            rows.Add(new($"{e.Source} (ID {e.EventId})", $"{e.LogSource} • {e.Level}", e.TimeCreatedUtc.ToString("MM-dd HH:mm"), e.RedactedMessage));
        }
    }

    private void BuildRecovery(List<KpiCardVm> kpis, List<DetailRowVm>? rows)
    {
        kpis.Add(new("Snapshots", _cachedIntegrity.TotalSnapshots.ToString(), "SHA-256 verificados"));
        kpis.Add(new("Operações", _cachedIntegrity.TotalJournalEntries.ToString(), "Journal WAL"));
        kpis.Add(new("Interrompidas", _cachedIntegrity.InterruptedOperations.ToString(), "Pós-falha / crash"));
        kpis.Add(new("Integridade", _cachedIntegrity.IsHealthy ? "Íntegro" : "Corrompido", _cachedIntegrity.IsHealthy ? "PRAGMA quick_check OK" : "Requer revisão"));

        if (rows is null) return;
        var entries = _journal.GetJournalEntries(100);
        Col1Header = "Operação / Snapshot"; Col2Header = "Estado"; Col3Header = "Data UTC"; Col4Header = "Reversibilidade / Resumo";
        foreach (var e in entries) rows.Add(new($"{e.ActionId} ({e.SnapshotId ?? "sem snapshot"})", e.State.ToString(), e.TimestampUtc.ToString("yyyy-MM-dd HH:mm"), e.Summary, e));
        if (rows.Count == 0)
        {
            rows.Add(new("Nenhum snapshot mutante criado", "Vazio (somente leitura)", "—", "Alterações só ocorrem após prévia e confirmação"));
        }
    }

    private void BuildSettingsCards(List<KpiCardVm> kpis)
    {
        kpis.Add(new("Tema ativo", FormatThemeLabel((Application.Current as App)?.EffectiveTheme ?? CurrentSettings.Theme), "4 temas oficiais (AC71)"));
        kpis.Add(new("Movimento", CurrentSettings.Animations.ToString(), "Respeita acessibilidade"));
        kpis.Add(new("Som", CurrentSettings.SoundEffectsEnabled ? "Opt-in ativo" : "Desligado", "Silencioso em jogos"));
        kpis.Add(new("AdminBroker", BrokerStatusText, "Ignite.AdminBroker (AC19)"));
    }

    // --- Interactive Module Modals ---
    // NOTE (IGNITE 5.5 AC177/AC210): OpenOfficialTuningTool / tuning.official.handoff (Ryzen Master / Intel XTU redirect) permanently removed.

    private void OpenFeaturesAndTasksPreview()
    {
        var ft = SelectedDetailRow?.Tag as OptionalFeatureOrTaskItem;
        string body = ft is null
            ? $"Total inventariado: {_cachedFeaturesTasks.Count} itens ({_cachedFeaturesTasks.Count(x => x.IsProtected)} protegidos).\nSelecione um item na lista para revisar dependências."
            : $"Item: {ft.Name}\nTipo: {ft.Kind} | Origem: {ft.Origin}\nRisco: {ft.RiskLabel} | Estado: {ft.StateLabel}\n\nWindows Defender, servicing e tarefas críticas do sistema permanecem protegidos. Modificações só após homologação.";
        OpenInfoModal("Revisão de Recursos e Tarefas (DB01)", ft?.IsProtected == true ? "Protegido" : "R1 • Prévia", body);
    }

    private void OpenAppUninstallReviewModal()
    {
        var app = SelectedDetailRow?.Tag as InstalledAppInfo ?? (_cachedApps.Count > 0 ? _cachedApps[0] : null);
        if (app is null)
        {
            OpenInfoModal("Revisar Desinstalação (AP01)", "Inventário", "Selecione um aplicativo instalado na lista para revisar o método oficial.");
            return;
        }

        var rev = AppInventoryService.BuildUninstallReview(app);
        string body =
            $"Aplicativo: {rev.Target.DisplayName}\n" +
            $"Método oficial: {rev.OfficialMethod}\n" +
            $"Elegibilidade: {rev.EligibilityLabel}\n" +
            $"Risco: {rev.RiskNotice}\n" +
            $"Recuperação: {rev.RecoveryNotice}\n\n" +
            "Verificações de política (AC69/AC70):\n• " + string.Join("\n• ", rev.PolicyChecks);

        if (rev.CanProceedWhenApproved)
        {
            OpenConfirmModal(
                $"Confirmar desinstalação oficial — {app.DisplayName} (AP01)",
                "R2 • Desinstalação Oficial Verificada",
                body,
                "Confirmar desinstalação oficial",
                async () =>
                {
                    var outcome = await _actionExecutor.ExecuteOfficialAppUninstallAsync(app, explicitUserConfirmed: true);
                    _cachedApps = _apps.GetInstalledApplications();
                    RefreshCurrentScreenView(rebuildRows: true);
                    RecordActionOutcomeUi(outcome);
                });
        }
        else
        {
            OpenInfoModal($"Revisar desinstalação — {app.DisplayName} (AP01)",
                app.RemovalState == AppRemovalState.Protected ? "Protegido (Bloqueado)" : $"R2 • {rev.EligibilityLabel}",
                body);
        }
    }

    private void ExportDriverHistory()
    {
        string exportDir = Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "exports");
        Directory.CreateDirectory(exportDir);
        string path = Path.Combine(exportDir, $"ignite_drivers_historico_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.md");
        var lines = new List<string> { "# IGNITE 3.1 — Histórico de Drivers (Local)", "" };
        if (_cachedDrivers is not null)
        {
            foreach (var h in _cachedDrivers.History) lines.Add($"- `{h.TimestampUtc:O}` | **{h.EventType}** | {h.Target} — {h.Summary}");
        }
        File.WriteAllLines(path, lines);
        OpenInfoModal("Histórico de Drivers Exportado (DR05)", "R0 • Local", $"Salvo em:\n{path}");
    }

    private void AnalyzeMemoryPressure()
    {
        var m = _lastFrame?.Memory;
        string body = m is null
            ? "Aguardando primeira amostra de memória."
            : $"RAM em uso: {m.UsedGb.FormatDisplay(v => $"{v:F2} GB")} / {m.TotalGb.FormatDisplay(v => $"{v:F2} GB")}\n" +
              $"RAM disponível: {m.AvailableGb.FormatDisplay(v => $"{v:F2} GB")}\n" +
              $"Commit: {m.CommitUsedGb.FormatDisplay(v => $"{v:F2} GB")} / {m.CommitLimitGb.FormatDisplay(v => $"{v:F2} GB")}\n" +
              $"Cache Standby: {m.SystemCacheGb.FormatDisplay(v => $"{v:F2} GB")} (preservado — nunca purgado)\n" +
              $"Hard Faults/s: {m.HardFaultsPerSec.FormatDisplay(v => $"{v:F1}/s")}\n\nDiagnóstico: {m.PressureDiagnosis}";
        OpenInfoModal("Análise de Pressão de Memória (F04)", "R0 • Diagnóstico", body);
    }

    private void OpenProcessClosePreview()
    {
        if (SelectedDetailRow?.Tag is not ProcessSample proc)
        {
            OpenInfoModal("Revisar Processo (F05)", "R2 • Seleção obrigatória", "Selecione um processo de aplicativo do usuário na tabela antes de solicitar fechamento gracioso.");
            return;
        }
        if (proc.IsProtected || !proc.HasMainWindow)
        {
            OpenInfoModal("Processo Protegido / Inelegível", "Bloqueado (AC06)",
                $"O processo '{proc.Name}' (PID {proc.Pid}) é '{proc.StatusTag}' e não é elegível para fechamento.");
            return;
        }

        ModalTitle = $"Solicitar fechamento gracioso — {proc.Name}";
        ModalRiskBadge = "R2 • Irreversível (CloseMainWindow)";
        ModalBody = $"Processo: {proc.Name} (PID {proc.Pid}, Session {proc.SessionId})\nInício (UTC): {proc.StartTimeUtc:O}\nWorking Set: {proc.WorkingSetMb:F1} MB\n\nIdentidade PID + hora será revalidada contra reuso de PID.";
        ModalConfirmLabel = "Enviar fechamento gracioso";
        ModalCanConfirm = true;
        _pendingModalConfirmAction = () =>
        {
            // L-07 fix: route F05 graceful close through unified ActionExecutionService (writes Action Ledger)
            var outcome = _actionExecutor.ExecuteGracefulProcessClose(proc.Pid, proc.StartTimeUtc, proc.Name, explicitUserConfirmed: true);
            RecordActionOutcomeUi(outcome);
            return Task.CompletedTask;
        };
        IsModalOpen = true;
    }

    private void ToggleWorkloadObservation()
    {
        _workloadRecording = !_workloadRecording;
        IsWorkloadObserving = _workloadRecording;
        if (_workloadRecording)
        {
            _workload.Clear();
            ShowToast("Observação passiva de carga simultânea iniciada (sem injeção).");
        }
        else
        {
            var diag = WorkloadBalanceAnalyzer.Classify(_workload.Samples);
            _journal.AppendJournal(Guid.NewGuid(), "gaming.workload.observe", OperationState.Verified, null,
                $"Observação concluída ({diag.SampleCount} janelas): {diag.Label} — {diag.EvidenceSummary}");
            _cachedIntegrity = _journal.CheckIntegrity();
            ShowToast($"Observação encerrada: {diag.Label} ({diag.SampleCount} amostras).");
        }
        RefreshCurrentScreenView(rebuildRows: false);
    }

    private Task RunBenchmarkImportAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Importar captura CSV PresentMon (v1/v2)",
            Filter = "Arquivos CSV (*.csv)|*.csv|Todos os arquivos (*.*)|*.*"
        };

        if (dlg.ShowDialog() == true)
        {
            _lastCapture = PresentMonCsvParser.ParseCsv(File.ReadAllText(dlg.FileName));
            if (_lastCapture.IsValid && _lastCapture.Summary is not null)
            {
                var cond = SelectedBenchmarkConditionIndex switch
                {
                    1 => BenchmarkCondition.ConditionBGamePlusSecondaryLoad,
                    2 => BenchmarkCondition.ConditionCGamePlusLoadPlusNexcorePassive,
                    3 => BenchmarkCondition.ConditionDGamePlusLoadPlusApprovedAction,
                    _ => BenchmarkCondition.ConditionAGameOnly
                };
                var inv = _inventory.GetInventory();
                _benchmark.AddRun(new BenchmarkRunRecord(
                    $"run-{DateTimeOffset.UtcNow:HHmmss}", cond,
                    Path.GetFileNameWithoutExtension(dlg.FileName),
                    $"{inv.CpuName} | Build {inv.OsBuild}",
                    _lastCapture.Summary, null, DateTimeOffset.UtcNow));
                ShowToast($"Captura {cond} válida importada: {_lastCapture.Summary.MeanFps:F1} FPS médio.");
            }
            else
            {
                OpenInfoModal("Captura Inconclusiva (AC31)", "Validação de Schema", _lastCapture.DiagnosisNote);
            }
            RefreshCurrentScreenView(rebuildRows: true);
        }
        return Task.CompletedTask;
    }

    private async Task RunNetworkLatencyAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        _activeOpCts?.Cancel();
        _activeOpCts?.Dispose();
        _activeOpCts = new CancellationTokenSource();
        try
        {
            ShowToast("Executando diagnóstico ICMP (8 pacotes para 1.1.1.1)...");
            _lastNetworkDiag = await _diagnostics.RunNetworkDiagnosticAsync("1.1.1.1", 8, _activeOpCts.Token);
            _journal.AppendJournal(Guid.NewGuid(), "latency.capture", OperationState.Verified, null,
                $"Ping {_lastNetworkDiag.TargetHost}: média {_lastNetworkDiag.AvgPingMs?.ToString("F1") ?? "N/D"} ms, jitter {_lastNetworkDiag.JitterMs?.ToString("F1") ?? "N/D"} ms, perda {_lastNetworkDiag.PacketLossPercent:F1}%.");
            _cachedIntegrity = _journal.CheckIntegrity();
            RefreshCurrentScreenView(rebuildRows: true);
            ShowToast("Diagnóstico de latência concluído.");
        }
        catch (OperationCanceledException) { ShowToast("Diagnóstico de latência cancelado."); }
        finally { IsBusy = false; }
    }

    private void OpenStartupPreview()
    {
        var item = SelectedDetailRow?.Tag as StartupEntryInfo;
        if (item is null)
        {
            OpenInfoModal("Inspeção de Inicialização (F06)", "R0/R1 • Seleção",
                $"Total inventariado: {_cachedStartup.Count} itens. Selecione um item HKCU não protegido na tabela para desativar ou restaurar com readback.");
            return;
        }

        string body = $"Nome: {item.Name}\nOrigem: {item.SourceLocation} ({item.Scope})\nComando: {item.CommandPreview}\nEstado: {item.StatusLabel}";
        if (item.IsProtected || !item.SourceLocation.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase))
        {
            OpenInfoModal("Inspeção de Inicialização (F06)", item.IsProtected ? "Protegido (Bloqueado)" : "Escopo Máquina (Somente Leitura)", body);
            return;
        }

        bool nextEnable = !item.IsEnabled;
        OpenConfirmModal(
            nextEnable ? $"Restaurar item na inicialização — {item.Name}" : $"Desativar item da inicialização — {item.Name}",
            "R1 • HKCU Run com Backup + Readback",
            body + "\n\nO comando original é preservado para restauração exata via Compare-and-Swap.",
            nextEnable ? "Restaurar na inicialização" : "Desativar com backup",
            () =>
            {
                var outcome = _actionExecutor.ExecuteStartupToggle(item.Name, nextEnable, explicitUserConfirmed: true);
                _cachedStartup = _startup.GetStartupItems();
                RefreshCurrentScreenView(rebuildRows: true);
                RecordActionOutcomeUi(outcome);
                return Task.CompletedTask;
            });
    }

    private void InspectSelectedService()
    {
        var svc = SelectedDetailRow?.Tag as WindowsServiceInfo;
        string body = svc is null
            ? $"Total de serviços inventariados: {_cachedServices.Count}. Selecione um item na lista."
            : $"Serviço: {svc.DisplayName} ({svc.ServiceName})\nEstado: {svc.Status} | Início: {svc.StartType}\nDependentes: {svc.DependentServicesCount} | Depende de: {svc.ServicesDependedOnCount}\nClassificação: {svc.Classification}";
        OpenInfoModal("Dependências de Serviço (F08)", svc?.IsProtected == true ? "Protegido" : "R0 • Inspeção", body);
    }

    private void OpenStorageCleanupPreview()
    {
        _cachedTempScan = _storageCleanup.ScanEligibleTempFiles();
        RefreshCurrentScreenView(rebuildRows: true);
        var ownTemp = _cachedTempScan.Items.Where(i => i.IsEligible &&
            (i.Category.Contains("IGNITE", StringComparison.OrdinalIgnoreCase) || i.Category.Contains("NEXCORE", StringComparison.OrdinalIgnoreCase))).ToList();
        if (ownTemp.Count == 0)
        {
            OpenInfoModal("Prévia de Armazenamento (F11)", "R2 • Proteção Ativa",
                $"Temporários elegíveis: {_cachedTempScan.EligibleCount} ({_cachedTempScan.TotalEligibleBytes / (1024.0 * 1024.0):F2} MB)\nEm uso: {_cachedTempScan.SkippedInUseCount} | Reparse bloqueados: {_cachedTempScan.SkippedReparseCount}\nNenhum temporário interno do IGNITE pendente; pastas pessoais são sempre excluídas.");
            return;
        }
        ModalTitle = "Limpar temporários internos do IGNITE";
        ModalRiskBadge = "R2 • Anti-Reparse / Anti-TOCTOU";
        ModalBody = $"{ownTemp.Count} arquivo(s) próprios do IGNITE ({ownTemp.Sum(x => x.SizeBytes) / 1024.0:F1} KB). Revalidação anti-reparse e anti-TOCTOU antes de excluir.";
        ModalConfirmLabel = "Confirmar limpeza";
        ModalCanConfirm = true;
        _pendingModalConfirmAction = () =>
        {
            // L-07 fix: route F11 temp cleanup through unified ActionExecutionService (writes Action Ledger)
            string ownIgnite = Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "temp");
            string ownLegacy = Path.Combine(BrandMigrationService.GetLegacyNexcoreDataDirectory(), "temp");
            var outcome = _actionExecutor.ExecuteConfirmedTempCleanup(ownTemp, [ownIgnite, ownLegacy], explicitUserConfirmed: true);
            _cachedTempScan = _storageCleanup.ScanEligibleTempFiles();
            RefreshCurrentScreenView(rebuildRows: true);
            RecordActionOutcomeUi(outcome);
            return Task.CompletedTask;
        };
        IsModalOpen = true;
    }

    private void CompareRegistrySnapshot()
    {
        _cachedRegistry = _privacyRegistry.InspectAllowlistedKeys(_registryPolicy);
        var snap = RecoverySnapshot.Create(Guid.NewGuid(), "registry.inspect", "allowlisted_read_only",
            _inventory.GetInventory().UserSid, "3.1.0", true, "InventorySnapshot", $"{_cachedRegistry.Count} chaves inspecionadas", null, RollbackKind.None);
        _journal.SaveSnapshot(snap);
        _journal.AppendJournal(snap.CorrelationId, "registry.inspect", OperationState.Verified, snap.SnapshotId,
            $"Snapshot de leitura de {_cachedRegistry.Count} chaves allowlisted registrado.");
        _cachedIntegrity = _journal.CheckIntegrity();
        RefreshCurrentScreenView(rebuildRows: true);
        ShowToast($"Snapshot de leitura do Registro salvo ({snap.SnapshotId}).");
    }

    private void ExportSanitizedDiagnostics()
    {
        string exportDir = Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "exports");
        string path = Path.Combine(exportDir, $"ignite_diagnostico_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.md");
        var inv = _inventory.GetInventory();
        _diagnostics.ExportRedactedDiagnosticReport(path, $"{inv.OsCaption} Build {inv.OsBuild} {inv.Architecture} | {inv.CpuName}", _cachedEvents);
        _journal.AppendJournal(Guid.NewGuid(), "diagnostics.events", OperationState.Verified, null, $"Relatório diagnóstico sanitizado exportado ({Path.GetFileName(path)}).");
        _cachedIntegrity = _journal.CheckIntegrity();
        OpenInfoModal("Relatório Sanitizado Exportado (F16)", "AC17 / AC25 • Sem PII",
            $"Arquivo salvo em:\n{path}\n\nUsuário, hostname, SID e IPs foram redigidos automaticamente.");
    }

    private void ApplySettingsToForm(UserSettings s)
    {
        UpdateThemeSelectionFlags(s.Theme);
        SelectedAnimationIndex = s.Animations switch { AnimationPreference.FollowSystem => 0, AnimationPreference.Enabled => 1, _ => 2 };
        SoundOptInEnabled = s.SoundEffectsEnabled;
        SilenceDuringGaming = s.SilenceDuringGaming;
        RetentionDays = s.RetentionDays;
        ActiveIntervalMs = s.ActiveSampleIntervalMs;
    }

    private void SaveUserSettings()
    {
        // H-15 fix: preserve ALL IGNITE 4.0 settings (tray, startup, HUD, DPAPI OBS secret, updater) using `CurrentSettings with`!
        var updated = (CurrentSettings with
        {
            Language = "pt-BR",
            Animations = SelectedAnimationIndex switch { 0 => AnimationPreference.FollowSystem, 1 => AnimationPreference.Enabled, _ => AnimationPreference.Reduced },
            SoundEffectsEnabled = SoundOptInEnabled,
            SilenceDuringGaming = SilenceDuringGaming,
            RetentionDays = RetentionDays,
            ActiveSampleIntervalMs = ActiveIntervalMs,
            BackgroundSampleIntervalMs = Math.Max(ActiveIntervalMs * 4, 10000),
            TelemetryOptIn = false
        }).Normalized();

        try
        {
            _settingsStore.Save(updated);
            CurrentSettings = updated;
            _monitor.ConfigureIntervals(updated.ActiveSampleIntervalMs, updated.BackgroundSampleIntervalMs);
            (Application.Current as App)?.ApplyTheme(updated.Theme);
            _journal.AppendJournal(Guid.NewGuid(), "settings.local", OperationState.Verified, null,
                $"Preferências IGNITE salvas (Tema={updated.Theme}, Movimento={updated.Animations}, Som={updated.SoundEffectsEnabled}, Retenção={updated.RetentionDays}d).");
            _cachedIntegrity = _journal.CheckIntegrity();
            RefreshCurrentScreenView(rebuildRows: false);
            ShowToast("Preferências salvas localmente.");
        }
        catch (Exception ex)
        {
            OpenInfoModal("Falha ao Salvar Preferências (AC26)", "Erro de E/S Controlado", $"Não foi possível gravar as configurações locais:\n{ex.Message}");
        }
    }

    public void OnWindowStateChanged(WindowState state) =>
        _monitor.SetBackgroundMode(state == WindowState.Minimized);

    private void OpenInfoModal(string title, string badge, string body)
    {
        ModalTitle = title;
        ModalRiskBadge = badge;
        ModalBody = body;
        ModalCanConfirm = false;
        _pendingModalConfirmAction = null;
        IsModalOpen = true;
    }

    private void ShowToast(string message)
    {
        ToastMessage = message;
        IsToastVisible = true;
        _ = Task.Run(async () =>
        {
            await Task.Delay(3800);
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (ToastMessage == message) IsToastVisible = false;
            });
        });
    }

    private static void SyncDoubleSeries(ObservableCollection<double> target, IReadOnlyList<double> source)
    {
        target.Clear();
        foreach (double v in source) target.Add(v);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _monitor.FrameUpdated -= OnTelemetryFrameUpdated;
        if (_presentMonLive is not null) _presentMonLive.SnapshotUpdated -= OnPresentMonSnapshotUpdated;
        _wprCts?.Cancel();
        _wprCts?.Dispose();
        _activeOpCts?.Cancel();
        _activeOpCts?.Dispose();
        var optCts = Interlocked.Exchange(ref _optimizerCts, null);
        try { optCts?.Cancel(); } catch (ObjectDisposedException) { }
        try { optCts?.Dispose(); } catch (ObjectDisposedException) { }
    }
}

internal sealed class LocalSessionStateRollbackAdapter : IStateRollbackAdapter
{
    public string ActionId { get; }
    private string _currentState;

    public LocalSessionStateRollbackAdapter(string actionId, string currentState)
    {
        ActionId = actionId;
        _currentState = currentState;
    }

    public Task<(bool Exists, string? CurrentValue)> ReadCurrentValueAsync(string scope, CancellationToken cancellationToken = default) =>
        Task.FromResult((true, (string?)_currentState));

    public Task<bool> RestorePreviousValueAsync(RecoverySnapshot snapshot, CancellationToken cancellationToken = default)
    {
        _currentState = snapshot.PreviousValue ?? string.Empty;
        return Task.FromResult(true);
    }
}
