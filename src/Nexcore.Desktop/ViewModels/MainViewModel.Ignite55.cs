using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Nexcore.Core.Catalog;
using Nexcore.Core.Contracts;
using Nexcore.Core.Navigation;
using Nexcore.Core.Operations;
using Nexcore.Monitor;
using Nexcore.Recovery;
using Nexcore.Windows.Services;

namespace Nexcore.Desktop.ViewModels;

public sealed partial class OptionalServiceRowVm : ObservableObject
{
    public OptionalServiceCandidateView Item { get; }
    [ObservableProperty] private bool _isSelected;

    public string ServiceName => Item.ServiceName;
    public string DisplayName => Item.DisplayName;
    public string TransitionDisplay => $"{Item.CurrentStartLabel} → {Item.ProposedStartLabel}";
    public string RiskLevel => Item.RiskLevel;
    public string EligibilityReason => Item.EligibilityReason;
    public string LostFunctionality => Item.LostFunctionality;
    public string AffectedFeature => Item.AffectedFeature;
    public string EvidenceSource => Item.EvidenceSource;
    public bool CanToggle => Item.IsEligible;

    public OptionalServiceRowVm(OptionalServiceCandidateView item)
    {
        Item = item;
        _isSelected = item.IsSelectedByDefault;
    }
}

/// <summary>
/// Synchronous IProgress wrapper that invokes callback directly inside the worker thread without posting delayed ThreadPool callbacks (P1-6 fix).
/// </summary>
internal sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}

public sealed partial class MainViewModel
{
    private OperationOrchestrator _orchestrator = null!;
    private FunctionHelpCatalog _helpCatalog = null!;
    private NativeCpuBoostService _cpuBoost = null!;
    private IndependentDriverCatalogService _driverSources = null!;
    private NetworkDnsService _networkDns = null!;
    private GameLibraryService _gameLibrary = null!;
    private OptionalServicesDebloatService _optionalServices = null!;

    private DateTimeOffset _lastIgnite51RefreshUtc = DateTimeOffset.MinValue;
    private long _lastAppliedTelemetrySeq = -1;
    private long _lastAppliedTelemetryEpoch = -1;

    [ObservableProperty] private bool _isCpuBoostView;
    [ObservableProperty] private bool _isDriverSourcesView;
    [ObservableProperty] private bool _isNetworkView;
    [ObservableProperty] private bool _isGameLibraryView;

    [ObservableProperty] private bool _isNetOverviewPanel = true;
    [ObservableProperty] private bool _isNetDnsPanel;
    [ObservableProperty] private bool _isNetDiagPanel;
    [ObservableProperty] private bool _isNetHistoryPanel;

    // Unified Operation Progress Panel & Persistent Bottom-Left Loader (UX-PROGRESS-01..06)
    [ObservableProperty] private bool _isOperationPanelVisible;
    [ObservableProperty] private bool _isOperationDetailsExpanded;
    [ObservableProperty] private bool _opIsRunning;
    [ObservableProperty] private bool _opHasCompleted = true;
    [ObservableProperty] private bool _opHasWarningOrError;
    [ObservableProperty] private string _opTitleText = "Sistema pronto";
    [ObservableProperty] private string _opCompactTitleText = "Sistema pronto";
    [ObservableProperty] private string _opCompactSubtitleText = "Aguardando tarefa";
    [ObservableProperty] private string _opPercentBadgeText = "100%";
    [ObservableProperty] private string _opStageBadgeText = "Pronto";
    [ObservableProperty] private string _opActivityText = "Nenhuma operação em andamento. Todas as ações do IGNITE exibem progresso em tempo real aqui.";
    [ObservableProperty] private string _opCounterText = string.Empty;
    [ObservableProperty] private double _opProgressPercent = 100;
    [ObservableProperty] private bool _opIsIndeterminate;
    [ObservableProperty] private string _opElapsedText = "0,0 s";
    [ObservableProperty] private bool _opCanCancel;
    [ObservableProperty] private string _opCancelTooltip = "Solicitar cancelamento seguro";
    [ObservableProperty] private string _opTechnicalDetails = "Aguardando execução de tarefa.";

    // PT-BR Contextual Help Panel "O que faz" (AC208)
    [ObservableProperty] private string _areaHelpSummaryText = string.Empty;
    [ObservableProperty] private string _screenHelpWhatItDoes = string.Empty;
    [ObservableProperty] private string _screenHelpWhatItDoesNot = string.Empty;
    [ObservableProperty] private string _screenHelpRiskAndRollback = string.Empty;
    [ObservableProperty] private bool _isHelpPanelExpanded;

    // Synchronized Telemetry Separation (AC198-AC206)
    [ObservableProperty] private string _homeStorageOccupancyText = "C: N/D";
    [ObservableProperty] private string _homeSnapshotProvenanceText = "Aguardando snapshot sincronizado…";
    [ObservableProperty] private string _metricsDiagIntervalText = "1 s";
    [ObservableProperty] private string _metricsDiagAgeP95Text = "N/D";
    [ObservableProperty] private string _metricsDiagRenderP95Text = "N/D";
    [ObservableProperty] private string _metricsDiagLagAndDropsText = "Seq 0 • 0 descartes";
    public ObservableCollection<DetailRowVm> MetricsSemanticsRows { get; } = [];

    // CPU > Boost e tuning (F20 — Native PowrProf, AC177-AC185)
    [ObservableProperty] private string _boostCpuModelText = "Consultando…";
    [ObservableProperty] private string _boostClockObservedText = "N/D";
    [ObservableProperty] private string _boostActiveSchemeText = "A confirmar no Windows";
    [ObservableProperty] private string _boostAcDcStatusText = "A verificar";
    [ObservableProperty] private string _boostCapabilitySummary = "Boost por política de energia (PowrProf); não altera multiplicador, tensão ou firmware.";
    [ObservableProperty] private string _boostGpuReadOnlyText = "Consultando sensores oficiais GPU…";
    [ObservableProperty] private int _selectedBoostPresetIndex = 1;
    [ObservableProperty] private string _boostPreviewReasonText = string.Empty;
    [ObservableProperty] private bool _boostCanApply;
    public ObservableCollection<CpuBoostPreviewItem> BoostPreviewRows { get; } = [];

    // Drivers > Fontes (DR06 — Independent Sources & Local INF/CAT, AC186-AC197)
    [ObservableProperty] private string _driverSourcesSummaryText = "O Windows Update é opcional. Inventário PnP e importação local INF/CAT funcionam offline.";
    [ObservableProperty] private string _localInfInspectionBanner = "Nenhum pacote local selecionado. Selecione um arquivo .inf oficial para verificar catálogo (.cat), assinatura OS, SHA-256 e dispositivos afetados.";
    [ObservableProperty] private bool _localInfValidForReview;
    public ObservableCollection<DriverSourceStatus> DriverSourcesList { get; } = [];
    public ObservableCollection<DetailRowVm> LocalInfAffectedRows { get; } = [];
    private LocalDriverPackageInspection? _lastLocalInfInspection;

    // Rede & IGNITE DNS (F31, AC153-AC164)
    public ObservableCollection<NetworkAdapterInfo> NetworkAdapters { get; } = [];
    [ObservableProperty] private NetworkAdapterInfo? _selectedNetworkAdapter;
    [ObservableProperty] private int _selectedDnsFamilyIndex;
    [ObservableProperty] private string _customDnsPrimaryText = string.Empty;
    [ObservableProperty] private string _customDnsSecondaryText = string.Empty;
    [ObservableProperty] private string _networkAdapterModeBanner = "Selecione um adaptador de rede para ver o modo DNS (DHCP vs estático) e políticas.";
    [ObservableProperty] private DnsBenchmarkRow? _selectedDnsBenchmarkRow;
    public ObservableCollection<DnsBenchmarkRow> DnsBenchmarkRows { get; } = [];
    public ObservableCollection<DnsChangeRecord> DnsHistoryRows { get; } = [];

    // Network Diagnostics (F31_DIAG)
    [ObservableProperty] private string _netDiagDnsMedianText = "N/D";
    [ObservableProperty] private string _netDiagGatewayPingText = "N/D";
    [ObservableProperty] private string _netDiagJitterText = "N/D";
    [ObservableProperty] private string _netDiagLossText = "N/D";
    [ObservableProperty] private string _netDiagNotesText = "Clique em Iniciar diagnóstico para medir consulta DNS e ping ICMP ao gateway separadamente.";
    public ObservableCollection<DetailRowVm> NetDiagRows { get; } = [];

    // Gaming > Jogos (F32, AC165-AC173)
    [ObservableProperty] private string _gameSearchText = string.Empty;
    public ObservableCollection<DiscoveredGameItem> DiscoveredGames { get; } = [];
    private IReadOnlyList<DiscoveredGameItem> _allDiscoveredGames = [];
    [ObservableProperty] private DiscoveredGameItem? _selectedGameItem;
    [ObservableProperty] private bool _gameToggleObserveFps = true;
    [ObservableProperty] private bool _gameToggleManageBgApps;
    [ObservableProperty] private int _gameSelectedPriorityIndex;
    [ObservableProperty] private bool _gameToggleGamePlusLive;
    [ObservableProperty] private bool _gameToggleAutoActivate;
    [ObservableProperty] private string _gameProfileStatusNote = "Selecione um jogo detectado ou adicione um executável (.exe) verificado. Regra salva não significa regra aplicada.";

    // Debloat > Recomendado — Serviços Opcionais do Windows (DEB-SAFE-01..06)
    [ObservableProperty] private string _optionalServicesSummaryText = "Clique em Analisar serviços para verificar itens elegíveis nesta build (0 inventados).";
    [ObservableProperty] private int _optionalServicesEligibleCount;
    public ObservableCollection<OptionalServiceRowVm> OptionalServiceRows { get; } = [];

    private void SetLastActionBanner(string badge, string summary)
    {
        HasLastActionBanner = true;
        LastActionBadgeText = badge;
        LastActionSummaryText = summary;
    }

    private void InitializeIgnite55Services(
        OperationOrchestrator orchestrator,
        FunctionHelpCatalog helpCatalog,
        NativeCpuBoostService cpuBoost,
        IndependentDriverCatalogService driverSources,
        NetworkDnsService networkDns,
        GameLibraryService gameLibrary,
        OptionalServicesDebloatService optionalServices)
    {
        _orchestrator = orchestrator;
        _helpCatalog = helpCatalog;
        _cpuBoost = cpuBoost;
        _driverSources = driverSources;
        _networkDns = networkDns;
        _gameLibrary = gameLibrary;
        _optionalServices = optionalServices;

        _orchestrator.ProgressChanged += OnOperationProgressChanged;
    }

    private void OnOperationProgressChanged(OperationProgressSnapshot snap)
    {
        void Apply()
        {
            if (_disposed) return;
            bool running = snap.Stage is OperationStage.Preparing
                or OperationStage.Analyzing
                or OperationStage.Executing
                or OperationStage.Verifying
                or OperationStage.Cancelling
                or OperationStage.AwaitingConfirmation
                or OperationStage.AwaitingUac;
            bool completed = snap.Stage is OperationStage.Completed or OperationStage.RebootRequired;
            bool warnErr = snap.Stage is OperationStage.Partial or OperationStage.Failed or OperationStage.Blocked or OperationStage.Cancelled;

            OpIsRunning = running;
            OpHasCompleted = completed;
            OpHasWarningOrError = warnErr;

            // Keep full top drawer visible only if user opened details (bottom-left loader is always visible!)
            if (IsOperationDetailsExpanded)
                IsOperationPanelVisible = true;

            OpTitleText = snap.Title;
            OpCompactTitleText = string.IsNullOrWhiteSpace(snap.Title) ? "Sistema pronto" : snap.Title;
            OpStageBadgeText = snap.StageLabel;
            OpActivityText = snap.CurrentActivity;

            if (completed)
            {
                OpIsIndeterminate = false;
                OpProgressPercent = 100;
                OpPercentBadgeText = "100%";
            }
            else if (warnErr)
            {
                OpIsIndeterminate = false;
                OpProgressPercent = snap.PercentComplete ?? 0;
                OpPercentBadgeText = snap.PercentComplete.HasValue ? $"{snap.PercentComplete.Value:F0}%" : "!";
            }
            else if (snap.PercentComplete.HasValue)
            {
                OpIsIndeterminate = false;
                OpProgressPercent = snap.PercentComplete.Value;
                OpPercentBadgeText = $"{snap.PercentComplete.Value:F0}%";
            }
            else
            {
                OpIsIndeterminate = running;
                OpProgressPercent = running ? 0 : 100;
                OpPercentBadgeText = running ? "•••" : "100%";
            }

            OpCounterText = snap.TotalItems is > 0
                ? $"{snap.ProcessedItems}/{snap.TotalItems} processados • {snap.VerifiedItems} verificados" + (snap.PercentComplete.HasValue ? $" • {snap.PercentComplete.Value:F0}%" : "")
                : snap.ProcessedItems > 0 ? $"{snap.ProcessedItems} item(ns)" : (running ? "Em andamento" : "Concluído");
            OpElapsedText = $"{snap.Elapsed.TotalSeconds:F1} s";
            OpCompactSubtitleText = $"{snap.StageLabel} • {OpElapsedText}";
            OpCanCancel = snap.CanCancelSafely;
            OpCancelTooltip = snap.CanCancelSafely ? "Solicitar cancelamento em ponto seguro" : (snap.CancelDisabledReason ?? "Cancelamento indisponível neste ponto");
            OpTechnicalDetails = $"ID: {snap.OperationId} | Ação: {snap.ActionId} | Etapa: {snap.StageLabel} | Tentativas: {snap.RetryCount}\n{snap.CurrentActivity}\n{snap.TechnicalDetails ?? ""}"
                + (string.IsNullOrWhiteSpace(snap.NextActionHint) ? "" : $"\nPróxima ação: {snap.NextActionHint}");
        }

        var disp = Application.Current?.Dispatcher;
        if (disp is null || disp.CheckAccess()) Apply();
        else disp.InvokeAsync(Apply);
    }

    [RelayCommand]
    private void CancelActiveOperation()
    {
        if (!_orchestrator.RequestCancel())
            ShowToast("A operação atual não pode ser interrompida neste ponto crítico; aguarde a conclusão segura.");
    }

    [RelayCommand]
    private void DismissOperationPanel()
    {
        IsOperationDetailsExpanded = false;
        IsOperationPanelVisible = false;
    }

    [RelayCommand]
    private void ToggleOperationDetails()
    {
        IsOperationDetailsExpanded = !IsOperationDetailsExpanded;
        IsOperationPanelVisible = IsOperationDetailsExpanded;
    }

    [RelayCommand]
    private void ToggleHelpPanel() => IsHelpPanelExpanded = !IsHelpPanelExpanded;

    private void UpdateContextualHelpForScreen(string areaTitle, string screenId)
    {
        AreaHelpSummaryText = _helpCatalog.GetAreaDescription(areaTitle);
        string mappedAction = screenId switch
        {
            "F01" => "inventory.system",
            "F02" => "cpu.frequency.inspect",
            "CP01" => "power.parking.profile",
            "CP02" => "power.profile.maximum",
            "F20" => "power.profile.adaptive",
            "F21" => "monitor.snapshot.inspect",
            "F24" => "monitor.diagnostics",
            "F31" => "network.adapters.inspect",
            "F31_DNS" => "network.dns.benchmark",
            "F31_DIAG" => "network.diagnostics",
            "F31_HIST" => "network.dns.restore",
            "F32" => "gaming.library.inspect",
            "F07" => "debloat.inventory",
            "F19" => "drivers.scan.offers",
            "DR06" => "drivers.sources.inspect",
            "F26" => "health.jobs.inspect",
            "F27" => "security.scan.clamav",
            "F28" => "repair.dism.check",
            "F29" => "storage.disk.scan",
            _ => "inventory.system"
        };

        var info = _helpCatalog.GetActionHelp(mappedAction);
        if (info is not null)
        {
            ScreenHelpWhatItDoes = info.Description;
            ScreenHelpWhatItDoesNot = info.DoesNot;
            ScreenHelpRiskAndRollback = $"Risco: {info.Risk} • Requisitos: {info.RequirementsSummary} • Reversão: {info.RollbackDisplay}";
        }
        else
        {
            var desc = NavigationRegistry.GetScreen(screenId);
            ScreenHelpWhatItDoes = desc.Subtitle;
            ScreenHelpWhatItDoesNot = "Não aplica alterações automáticas sem compatibilidade comprovada e confirmação explícita.";
            ScreenHelpRiskAndRollback = desc.NextStepHint;
        }
    }

    /// <summary>
    /// P1-5 &amp; P1-7 hardened monotonic telemetry gating: rejects older epochs, enforces 3000ms TTL on EVERY epoch, and matches actual OS physical disk!
    /// </summary>
    private bool TryAcceptSynchronizedTelemetryFrame(TelemetryFrame frame, out double snapshotAgeMs)
    {
        snapshotAgeMs = (DateTimeOffset.UtcNow - frame.CapturedUtc).TotalMilliseconds;
        if (!double.IsFinite(snapshotAgeMs) || snapshotAgeMs < 0 || snapshotAgeMs > Ignite55Contracts.FastMetricTtlMs)
        {
            _monitor.RecordStaleOrOutOfOrderReject();
            return false;
        }

        if (frame.Epoch < _lastAppliedTelemetryEpoch)
        {
            _monitor.RecordStaleOrOutOfOrderReject();
            return false;
        }

        if (frame.Epoch == _lastAppliedTelemetryEpoch && !Ignite55Contracts.CanPublishSnapshot(_lastAppliedTelemetrySeq, frame.Sequence, snapshotAgeMs))
        {
            _monitor.RecordStaleOrOutOfOrderReject();
            return false;
        }

        _lastAppliedTelemetryEpoch = frame.Epoch;
        _lastAppliedTelemetrySeq = frame.Sequence;

        // P1-7 fix: match the physical disk corresponding to OS volume C: (not blindly PhysicalDisks[0])
        if (frame.PrimaryDiskActivePercent is { HasValidValue: true } diskAct)
        {
            DiskValueText = $"{diskAct.Value:F0}%";
            DiskFillPercent = Math.Clamp(diskAct.Value, 0, 100);
            string sysDrive = (Environment.SystemDirectory.Length >= 2 ? Environment.SystemDirectory[..2] : "C:").ToUpperInvariant();
            var matchedDisk = frame.PhysicalDisks?.FirstOrDefault(d =>
                d.MappedDriveLetters.Any(l => string.Equals(l, sysDrive, StringComparison.OrdinalIgnoreCase)) && d.ActivePercent.HasValidValue)
                ?? frame.PhysicalDisks?.FirstOrDefault(d => d.ActivePercent.HasValidValue);
            DiskSubText = matchedDisk is not null && matchedDisk.MappedDriveLetters.Count > 0
                ? $"Disco ativo físico ({string.Join("/", matchedDisk.MappedDriveLetters)}) • PDH"
                : "Disco ativo físico • PDH";
            MiniDiskText = $"DISCO ATIVO {diskAct.Value:F0}%";
        }
        else
        {
            DiskValueText = frame.IsWarming ? "…" : "N/D";
            DiskFillPercent = 0;
            DiskSubText = frame.IsWarming ? "Aquecendo amostra delta PDH (warming)…" : "Atividade física N/D";
            MiniDiskText = frame.IsWarming ? "DISCO ATIVO …" : "DISCO ATIVO N/D";
        }

        var osVol = frame.Storage.FirstOrDefault(s => s.DriveLetter.StartsWith("C", StringComparison.OrdinalIgnoreCase))
            ?? (frame.Storage.Count > 0 ? frame.Storage[0] : null);
        HomeStorageOccupancyText = osVol is not null
            ? $"Armazenamento {osVol.DriveLetter} ocupado: {osVol.UsedPercent:F0}% ({osVol.FreeGb:F1} GB livres de {osVol.TotalGb:F0} GB)"
            : "Armazenamento volume: N/D";

        HomeSnapshotProvenanceText = $"Snapshot único Seq #{frame.Sequence} • idade {Math.Max(0, snapshotAgeMs):F0} ms • {frame.CapturedUtc.ToLocalTime():HH:mm:ss}";
        return true;
    }

    private void RefreshMetricsDiagnosticsUi()
    {
        var d = _monitor.GetDiagnostics();
        MetricsDiagIntervalText = $"{d.ActiveIntervalMs} ms";
        MetricsDiagAgeP95Text = d.P95AgeMs.HasValue ? $"{d.P95AgeMs.Value:F0} ms (meta <= 1500 ms)" : "A medir";
        MetricsDiagRenderP95Text = d.P95RenderMs.HasValue ? $"{d.P95RenderMs.Value:F1} ms (meta <= 250 ms)" : "A medir";
        MetricsDiagLagAndDropsText = $"Seq #{d.LastSequence} • Descartes: {d.DroppedCount} • Rejeitados stale: {d.StaleRejectedCount}";

        MetricsSemanticsRows.Clear();
        var f = _lastFrame;
        var g0 = f is not null && f.Gpus.Count > 0 ? f.Gpus[0] : null;
        MetricsSemanticsRows.Add(new("CPU • % tempo", "PDH Processor Information(_Total) / GetSystemTimes", f?.Cpu.UsagePercent.HasValidValue == true ? $"{f.Cpu.UsagePercent.Value:F1}%" : "N/D", f?.Cpu.UtilityPercent?.HasValidValue == true ? $"Utility: {f.Cpu.UtilityPercent.Value:F1}%" : "Utility: N/D"));
        MetricsSemanticsRows.Add(new("GPU • engine mais ocupado", "PDH GPU Engine (máximo por engine, sem soma)", g0?.Utilization3DPercent.HasValidValue == true ? $"{g0.Utilization3DPercent.Value:F1}%" : "N/D", g0?.TemperatureCelsius.HasValidValue == true ? $"Temp: {g0.TemperatureCelsius.Value:F1} °C" : "Temp: N/D"));
        MetricsSemanticsRows.Add(new("Disco ativo • físico", "PDH PhysicalDisk(*) 100 - % Idle Time", f?.PrimaryDiskActivePercent?.HasValidValue == true ? $"{f.PrimaryDiskActivePercent.Value:F1}%" : (f?.IsWarming == true ? "Warming" : "N/D"), "Distinto de ocupação de volume"));
        MetricsSemanticsRows.Add(new("Armazenamento • volume", "GetDiskFreeSpaceEx (cache 30–60s)", HomeStorageOccupancyText, "Capacidade livre vs total"));
        MetricsSemanticsRows.Add(new("Memória RAM", "Win32 GlobalMemoryStatusEx + GetPerformanceInfo", f?.Memory.UsagePercent.HasValidValue == true ? $"{f.Memory.UsedGb.Value:F1} / {f.Memory.TotalGb.Value:F1} GB ({f.Memory.UsagePercent.Value:F0}%)" : "N/D", f?.Memory.CommitUsedGb.HasValidValue == true ? $"Commit: {f.Memory.CommitUsedGb.Value:F1} GB" : "Commit: N/D"));
    }

    // -------------------------------------------------------------------------
    // CPU > Boost e tuning (F20 — P1-1 & P1-6 fixed: async off-UI refresh + explicit confirmation modal!)
    // -------------------------------------------------------------------------
    partial void OnSelectedBoostPresetIndexChanged(int value) => _ = RefreshCpuBoostViewAsync();

    private void RefreshCpuBoostView() => _ = RefreshCpuBoostViewAsync();

    private async Task RefreshCpuBoostViewAsync()
    {
        int idx = SelectedBoostPresetIndex;
        var preset = idx switch
        {
            0 => CpuBoostPresetKind.BalancedOem,
            1 => CpuBoostPresetKind.AdaptiveAc,
            2 => CpuBoostPresetKind.FactoryBoostAc,
            _ => CpuBoostPresetKind.MaximumAc
        };
        var f = _lastFrame;

        // P1-6 fix: run EventLogReader (WHEA) + SQLite + PowrProf off the WPF UI thread!
        var computed = await Task.Run(() =>
        {
            var cap = _cpuBoost.InspectCapabilities();
            var prev = _cpuBoost.BuildPreview(preset, cap);
            var inv = _inventory.GetInventory();
            var gpuSnap = _tuning.InspectPlatform(inv, f?.Gpus ?? [], _hardwareMetrics.LastVendorGpuProbe);
            return (cap, prev, inv, gpuSnap);
        }).ConfigureAwait(false);

        await (Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (_disposed) return;
            BoostCpuModelText = $"{computed.inv.CpuName} ({computed.inv.PhysicalCores}C / {computed.inv.LogicalProcessors}T)";
            // B07 fix: NEVER present Registry static base clock as live observed frequency!
            BoostClockObservedText = f?.Cpu.FrequencyMhz is { HasValidValue: true, Quality: MetricQuality.Valid }
                ? $"{f.Cpu.FrequencyMhz.Value / 1000.0:F2} GHz (medido em tempo real)"
                : f?.Cpu.BaseFrequencyMhz is { HasValidValue: true }
                    ? $"N/D ao vivo • Base {f.Cpu.BaseFrequencyMhz.Value / 1000.0:F2} GHz (registro)"
                    : "N/D (sem contador dinâmico)";
            BoostActiveSchemeText = computed.cap.ActiveSchemeName;
            BoostAcDcStatusText = computed.cap.IsOnAcPower ? "Fonte CA conectada" : "Bateria (DC) — presets CA bloqueados";
            BoostCapabilitySummary = computed.cap.CapabilitySummary;
            BoostPreviewReasonText = $"{computed.prev.EligibilityReason} {computed.prev.PolicyStatement}";
            BoostCanApply = computed.prev.IsEligible;
            BoostGpuReadOnlyText = $"{computed.gpuSnap.PrimaryGpuModel} • {computed.gpuSnap.GpuAutoTuningStatus}";

            BoostPreviewRows.Clear();
            foreach (var item in computed.prev.Changes) BoostPreviewRows.Add(item);
        }).Task ?? Task.CompletedTask);
    }

    [RelayCommand]
    private Task ApplyNativeCpuBoostAsync()
    {
        var preset = SelectedBoostPresetIndex switch
        {
            0 => CpuBoostPresetKind.BalancedOem,
            1 => CpuBoostPresetKind.AdaptiveAc,
            2 => CpuBoostPresetKind.FactoryBoostAc,
            _ => CpuBoostPresetKind.MaximumAc
        };
        string actionId = preset switch
        {
            CpuBoostPresetKind.BalancedOem => "power.profile.balanced",
            CpuBoostPresetKind.AdaptiveAc => "power.profile.adaptive",
            CpuBoostPresetKind.FactoryBoostAc => "power.profile.boost.factory",
            _ => "power.profile.maximum"
        };
        string label = preset switch
        {
            CpuBoostPresetKind.BalancedOem => "Equilibrado / OEM",
            CpuBoostPresetKind.AdaptiveAc => "Desempenho adaptativo CA",
            CpuBoostPresetKind.FactoryBoostAc => "Boost de fábrica CA (PERFBOOSTMODE/PROCFREQMAX)",
            _ => "Máximo desempenho CA"
        };

        // P1-1 fix: ALWAYS require explicit user confirmation modal before writing PowrProf scheme!
        ModalTitle = $"Confirmar CPU Boost nativo — {label}";
        ModalRiskBadge = "R1 • Política de energia PowrProf (sem OC físico)";
        ModalBody = $"Preset selecionado: {label}\n{BoostPreviewReasonText}\n\n• Cria ou reutiliza um único clone gerenciado IGNITE preservando OEM, DC e estacionamento separado.\n• Não altera multiplicador, tensão, MSR ou firmware.\n• Snapshot anterior será salvo para reversão Compare-and-Swap.";
        ModalConfirmLabel = "Confirmar e aplicar";
        ModalCanConfirm = BoostCanApply;
        _pendingModalConfirmAction = async () =>
        {
            var outcome = await _orchestrator.RunAsync(
                actionId,
                $"CPU Boost nativo ({label})",
                "cpu_boost",
                isHeavyOperation: false,
                canCancelSafely: false,
                ctx =>
                {
                    ctx.Report(OperationStage.Executing, "Aplicando política de energia PowrProf no clone gerenciado único…", 40, 0, 1, 0);
                    var res = _cpuBoost.ApplyPreset(preset, explicitConsent: true, hasActiveConflict: _lastFrame?.ConflictingOptimizers.Count > 0);
                    ctx.Report(OperationStage.Verifying, "Executando readback independente dos índices AC/DC/OEM…", 85, 1, 1, res.Succeeded ? 1 : 0);
                    return Task.FromResult(new OperationRunOutcome(
                        ctx.OperationId, ctx.ActionId,
                        res.Succeeded ? OperationStage.Completed : (res.LifecycleState == ActionLifecycleState.Blocked ? OperationStage.Blocked : OperationStage.Failed),
                        res.Summary, 1, res.Succeeded ? 1 : 0, 1, TimeSpan.Zero, TimeSpan.Zero));
                },
                cancelDisabledReason: "Aplicação atômica de esquema PowrProf em andamento.");

            await RefreshCpuBoostViewAsync();
            SetLastActionBanner(outcome.FinalStage.ToString(), outcome.Summary);
            ShowToast(outcome.Summary);
        };
        IsModalOpen = true;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task RestoreCpuBoostCasAsync()
    {
        // P1-1 fix: explicit confirmation modal before CAS power rollback
        ModalTitle = "Restaurar plano de energia anterior (CAS)";
        ModalRiskBadge = "R1 • Compare-and-Swap";
        ModalBody = "O IGNITE verificará se o plano atual ainda corresponde ao aplicado pelo IGNITE antes de restaurar o esquema e os índices anteriores. Alterações externas do usuário ou OEM não serão sobrescritas.";
        ModalConfirmLabel = "Confirmar restauração";
        ModalCanConfirm = true;
        _pendingModalConfirmAction = async () =>
        {
            var outcome = await _orchestrator.RunAsync(
                "power.profile.restore",
                "Restaurar plano anterior (CAS)",
                "cpu_boost",
                isHeavyOperation: false,
                canCancelSafely: false,
                ctx =>
                {
                    ctx.Report(OperationStage.Executing, "Verificando estado atual (Compare-and-Swap) e restaurando plano/índices anteriores…", 50, 0, 1, 0);
                    var res = _cpuBoost.RestorePreviousCas(explicitConsent: true);
                    return Task.FromResult(new OperationRunOutcome(
                        ctx.OperationId, ctx.ActionId,
                        res.Succeeded ? OperationStage.Completed : OperationStage.Blocked,
                        res.Summary, 1, res.Succeeded ? 1 : 0, 1, TimeSpan.Zero, TimeSpan.Zero));
                });

            await RefreshCpuBoostViewAsync();
            SetLastActionBanner(outcome.FinalStage.ToString(), outcome.Summary);
            ShowToast(outcome.Summary);
        };
        IsModalOpen = true;
        return Task.CompletedTask;
    }

    // -------------------------------------------------------------------------
    // Drivers > Fontes & Local INF/CAT Import (DR06, AC186-AC197)
    // -------------------------------------------------------------------------
    [RelayCommand]
    private async Task RefreshDriverSourcesAsync()
    {
        var outcome = await _orchestrator.RunAsync(
            "drivers.sources.inspect",
            "Verificar fontes independentes de drivers",
            "drivers_sources",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Consultando catálogo assinado, importação local e política WUA…", 50, 0, 3, 0);
                var sources = _driverSources.InspectSources();
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    DriverSourcesList.Clear();
                    foreach (var s in sources) DriverSourcesList.Add(s);
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);
                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    $"{sources.Count} fontes de drivers inspecionadas (WUA permanece opcional).", 3, 3, 3, TimeSpan.Zero, TimeSpan.Zero);
            });
        ShowToast(outcome.Summary);
    }

    [RelayCommand]
    private async Task ImportLocalDriverPackageAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Selecionar pacote oficial de driver (.inf)",
            Filter = "Arquivos de driver (*.inf)|*.inf",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dlg.ShowDialog() != true) return;

        string chosenInf = dlg.FileName;
        await _orchestrator.RunAsync(
            "drivers.package.import",
            "Verificar pacote oficial local (INF/CAT)",
            "drivers_import",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Validando caminho, vínculo criptográfico INF↔CAT (WTD_CHOICE_CATALOG) e dispositivos afetados…", 45, 0, 1, 0);
                var present = _cachedDrivers?.AllPresentDevices ?? _drivers.InspectOffline().AllPresentDevices;
                var inspection = _driverSources.InspectLocalInfPackage(chosenInf, present);
                _lastLocalInfInspection = inspection;

                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    LocalInfValidForReview = inspection.IsValidForReview;
                    LocalInfInspectionBanner = $"{Path.GetFileName(inspection.InfPath)} | Classe={inspection.DriverClass} | Provedor={inspection.Provider} | Ver={inspection.DriverVersion} | Trust OS={(inspection.CatalogTrustVerified ? "OK" : "NÃO VALIDADO")}\n{inspection.GateReason}";
                    LocalInfAffectedRows.Clear();
                    foreach (var dev in inspection.AffectedDevices)
                    {
                        LocalInfAffectedRows.Add(new(dev.DisplayName, dev.DeviceClass, dev.InstalledVersion, dev.HardwareId, dev));
                    }
                    if (inspection.AffectedDevices.Count == 0)
                    {
                        LocalInfAffectedRows.Add(new("Nenhum dispositivo compatível encontrado nesta máquina", inspection.DriverClass, inspection.DriverVersion, string.Join(", ", inspection.ParsedHardwareIds.Take(3))));
                    }
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);

                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId,
                    inspection.IsValidForReview ? OperationStage.AwaitingConfirmation : OperationStage.Blocked,
                    inspection.GateReason, 1, inspection.IsValidForReview ? 1 : 0, 1, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    // -------------------------------------------------------------------------
    // Rede & IGNITE DNS (F31 — P0-5, P1-1, P1-6 fixed!)
    // -------------------------------------------------------------------------
    partial void OnSelectedNetworkAdapterChanged(NetworkAdapterInfo? value)
    {
        NetworkAdapterModeBanner = value is null
            ? "Nenhum adaptador selecionado."
            : $"{value.Name} ({value.Status}, {value.LinkSpeedMbps} Mbps) • {value.ModeSummary} • {value.EligibilityReason}";
    }

    [RelayCommand]
    private async Task RefreshNetworkAdaptersAsync()
    {
        await _orchestrator.RunAsync(
            "network.adapters.inspect",
            "Inspecionar adaptadores de rede e DNS efetivo",
            "network_inspect",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Lendo adaptadores, GUIDs, políticas VPN/NRPT/AD e GetInterfaceDnsSettings…", 50, 0, 1, 0);
                bool gameLive = _maintenanceQueue.InspectConflicts().GameOrLiveActive;
                var adapters = _networkDns.InspectAdapters(gameLive);
                var hist = _networkDns.GetHistory(50);

                // P1-6 fix: await Dispatcher.InvokeAsync so subsequent callers see populated NetworkAdapters!
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    var prevGuid = SelectedNetworkAdapter?.AdapterGuid;
                    NetworkAdapters.Clear();
                    foreach (var a in adapters) NetworkAdapters.Add(a);
                    SelectedNetworkAdapter = adapters.FirstOrDefault(a => a.AdapterGuid == prevGuid) ?? (adapters.Count > 0 ? adapters[0] : null);

                    DnsHistoryRows.Clear();
                    foreach (var h in hist) DnsHistoryRows.Add(h);
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);

                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    $"{adapters.Count} adaptador(es) inspecionado(s); {adapters.Count(a => a.IsMutationEligible)} elegível(is).",
                    adapters.Count, adapters.Count, adapters.Count, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    [RelayCommand]
    private async Task RunDnsBenchmarkAsync()
    {
        var adapter = SelectedNetworkAdapter ?? (NetworkAdapters.Count > 0 ? NetworkAdapters[0] : null);
        if (adapter is null)
        {
            await RefreshNetworkAdaptersAsync();
            adapter = SelectedNetworkAdapter ?? (NetworkAdapters.Count > 0 ? NetworkAdapters[0] : null);
            if (adapter is null) return;
        }

        string family = SelectedDnsFamilyIndex == 1 ? "IPv6" : "IPv4";
        string customP = CustomDnsPrimaryText;
        string customS = CustomDnsSecondaryText;

        var outcome = await _orchestrator.RunAsync(
            "network.dns.benchmark",
            $"Benchmark DNS ({family}) — {adapter.Name}",
            "network_dns_bench",
            isHeavyOperation: true,
            canCancelSafely: true,
            async ctx =>
            {
                // P1-6 fix: synchronous progress reporter (no late ThreadPool callback reverting Completed -> Executing!)
                var prog = new SynchronousProgress<(int Completed, int Total, string Detail)>(p =>
                {
                    double? pct = p.Total > 0 ? (double)p.Completed / p.Total * 100.0 : null;
                    ctx.Report(OperationStage.Executing, p.Detail, pct, p.Completed, p.Total, p.Completed);
                });
                var rows = await _networkDns.RunDnsBenchmarkAsync(adapter, family, customP, customS, prog, ctx.CancellationToken).ConfigureAwait(false);
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    DnsBenchmarkRows.Clear();
                    foreach (var r in rows) DnsBenchmarkRows.Add(r);
                    SelectedDnsBenchmarkRow = rows.FirstOrDefault(r => r.IsEligibleForRecommendation) ?? (rows.Count > 0 ? rows[0] : null);
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);

                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    $"Benchmark DNS {family} concluído ({rows.Count} perfis medidos em 12 rodadas intercaladas UDP/53; DNS não garante redução de ping in-game).",
                    rows.Count, rows.Count, rows.Count, TimeSpan.Zero, TimeSpan.Zero);
            });
        ShowToast(outcome.Summary);
    }

    [RelayCommand]
    private async Task RunNetworkDiagnosticsAsync()
    {
        var adapter = SelectedNetworkAdapter ?? (NetworkAdapters.Count > 0 ? NetworkAdapters[0] : null);
        if (adapter is null)
        {
            await RefreshNetworkAdaptersAsync();
            adapter = SelectedNetworkAdapter ?? (NetworkAdapters.Count > 0 ? NetworkAdapters[0] : null);
            if (adapter is null) return;
        }

        var outcome = await _orchestrator.RunAsync(
            "network.diagnostics",
            $"Diagnóstico de rede — {adapter.Name}",
            "network_diag",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Executing, "Medindo consulta DNS e ping ICMP ao gateway separadamente…", null, 0, null, 0);
                var diag = await _networkDns.RunNetworkDiagnosticsAsync(adapter, ctx.CancellationToken).ConfigureAwait(false);

                string dnsStr = diag.CurrentDnsMedianMs.HasValue ? $"{diag.CurrentDnsMedianMs.Value:F1} ms" : "N/D";
                string gwStr = diag.GatewayPingMedianMs.HasValue ? $"{diag.GatewayPingMedianMs.Value:F1} ms" : "N/D";
                string jitStr = diag.GatewayJitterMs.HasValue ? $"{diag.GatewayJitterMs.Value:F2} ms" : "N/D";
                string lossStr = diag.GatewayLossPercent.HasValue ? $"{diag.GatewayLossPercent.Value:F0}%" : "N/D";

                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    NetDiagDnsMedianText = dnsStr;
                    NetDiagGatewayPingText = gwStr;
                    NetDiagJitterText = jitStr;
                    NetDiagLossText = lossStr;
                    NetDiagNotesText = diag.LimitationsNote;

                    NetDiagRows.Clear();
                    NetDiagRows.Add(new("Adaptador / Link", diag.AdapterName, $"{diag.LinkSpeedMbps} Mbps", "Fonte Windows"));
                    NetDiagRows.Add(new("Gateway IPv4", diag.GatewayAddress, gwStr, $"Jitter: {jitStr} • Perda: {lossStr}"));
                    NetDiagRows.Add(new("Resolução DNS atual", adapter.EffectiveIpv4Display, dnsStr, "Consulta UDP direta (distinta de ICMP)"));
                    NetDiagRows.Add(new("Rota IPv6 / Política", diag.Ipv6RoutePresent ? "Rota/DNS IPv6 presente" : "Somente IPv4", diag.PolicyStatus, "Sem alteração de MTU/QoS/Winsock"));
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);

                // P1-6 fix: format summary from local diag values (never reading UI properties from worker thread!)
                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    $"Diagnóstico de '{adapter.Name}' concluído (DNS={dnsStr}, Gateway={gwStr}).",
                    4, 4, 4, TimeSpan.Zero, TimeSpan.Zero);
            });
        ShowToast(outcome.Summary);
    }

    [RelayCommand]
    private async Task FlushDnsCacheIsolatedAsync()
    {
        var outcome = await _orchestrator.RunAsync(
            "network.dns.flush",
            "Limpar cache DNS isolado",
            "network_dns_flush",
            isHeavyOperation: false,
            canCancelSafely: false,
            ctx =>
            {
                ctx.Report(OperationStage.Executing, "Executando DnsFlushResolverCache (sem reset de Winsock/DHCP/IP)…", 50, 0, 1, 0);
                bool ok = NetworkDnsService.FlushDnsCacheIsolated();
                return Task.FromResult(new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, ok ? OperationStage.Completed : OperationStage.Failed,
                    ok ? "Cache DNS limpo de forma isolada (Winsock, IP e DHCP preservados)." : "Falha ao limpar o cache DNS.",
                    1, ok ? 1 : 0, 1, TimeSpan.Zero, TimeSpan.Zero));
            });
        SetLastActionBanner(outcome.FinalStage.ToString(), outcome.Summary);
        ShowToast(outcome.Summary);
    }

    [RelayCommand]
    private void ReviewSelectedDnsChange()
    {
        var adapter = SelectedNetworkAdapter;
        var row = SelectedDnsBenchmarkRow;
        if (adapter is null || row is null)
        {
            ShowToast("Selecione um adaptador e execute o benchmark DNS antes de revisar a aplicação.");
            return;
        }
        bool isV6 = string.Equals(row.Family, "IPv6", StringComparison.OrdinalIgnoreCase);
        // P1-1 fix: enforce BOTH adapter per-family eligibility AND benchmark eligibility (>= 95% NOERROR)
        if (!adapter.IsEligibleForFamily(isV6))
        {
            OpenInfoModal("Alteração de DNS bloqueada (F31)", "Bloqueado", adapter.EligibilityReason);
            return;
        }
        if (!row.IsEligibleForRecommendation)
        {
            OpenInfoModal("Resolver inelegível (F31)", "Bloqueado", $"O servidor '{row.DisplayName}' não atingiu >= 95% de respostas NOERROR ({row.StatusLabel}).");
            return;
        }

        string currentDns = isV6 ? adapter.EffectiveIpv6Display : adapter.EffectiveIpv4Display;
        string normalizedServers = row.NormalizedServersCsv;
        Guid targetGuid = adapter.AdapterGuid;

        ModalTitle = $"Revisar alteração de DNS ({row.Family}) — {adapter.Name}";
        ModalRiskBadge = "R2 • Alteração persistente por interface";
        ModalBody = $"Adaptador: {adapter.Name} ({adapter.AdapterGuid:D})\nFamília: {row.Family}\nDNS atual: {currentDns} ({adapter.ModeSummary})\nNovo DNS proposto: {normalizedServers} ({row.DisplayName})\n\n• Snapshot das duas famílias (IPv4 e IPv6) + modo DHCP/estático será salvo antes da mutação.\n• DNS mais rápido NÃO garante redução de ping in-game nem ganho de FPS.\n• Requer privilégio administrativo.";
        ModalConfirmLabel = "Aplicar DNS selecionado";
        ModalCanConfirm = true;
        _pendingModalConfirmAction = async () =>
        {
            await _orchestrator.RunAsync(
                "network.dns.apply",
                $"Aplicar DNS {row.DisplayName} ({row.Family})",
                "network_dns_apply",
                isHeavyOperation: true,
                canCancelSafely: false,
                ctx =>
                {
                    // P0-5 & P1-1 fix: re-read live adapter state right before mutating (no stale pre-modal snapshot!)
                    var liveAdapter = _networkDns.InspectAdapters(_lastFrame?.DetectedLiveApps.Count > 0)
                        .FirstOrDefault(a => a.AdapterGuid == targetGuid);
                    if (liveAdapter is null || !liveAdapter.IsEligibleForFamily(isV6))
                    {
                        return Task.FromResult(new OperationRunOutcome(
                            ctx.OperationId, ctx.ActionId, OperationStage.Blocked,
                            liveAdapter?.EligibilityReason ?? "Adaptador alterado/indisponível antes da aplicação.", 0, 0, 1, TimeSpan.Zero, TimeSpan.Zero));
                    }

                    ctx.Report(OperationStage.Executing, $"Aplicando {normalizedServers} em {liveAdapter.Name} via SetInterfaceDnsSettings…", 45, 0, 1, 0);
                    bool prevDhcp = isV6 ? liveAdapter.Ipv6DnsIsDhcp : liveAdapter.Ipv4DnsIsDhcp;
                    var rec = DnsChangeRecord.Create(liveAdapter.AdapterGuid.ToString("D"), liveAdapter.Name, row.Family,
                        prevDhcp, liveAdapter.ConfiguredIpv4DnsNormalized, liveAdapter.ConfiguredIpv6DnsNormalized,
                        normalizedServers, row.PresetId, "Applying");
                    _journal.UpsertDnsChangeRecord(rec);

                    bool ok = NetworkDnsService.ApplyInterfaceDnsNative(liveAdapter.AdapterGuid, isV6, normalizedServers, out string err);
                    ctx.Report(OperationStage.Verifying, "Executando readback independente de GetInterfaceDnsSettings…", 85, 1, 1, 0);
                    var post = ok ? _networkDns.InspectAdapters().FirstOrDefault(a => a.AdapterGuid == targetGuid) : null;
                    string postCfg = post is null ? "" : (isV6 ? post.ConfiguredIpv6DnsNormalized : post.ConfiguredIpv4DnsNormalized);
                    bool verified = ok && string.Equals(postCfg, normalizedServers, StringComparison.OrdinalIgnoreCase);

                    _journal.UpsertDnsChangeRecord(DnsChangeRecord.Create(
                        rec.AdapterGuid, rec.AdapterName, rec.Family, rec.PreviousWasDhcp,
                        rec.PreviousIpv4Servers, rec.PreviousIpv6Servers, rec.AppliedServers, rec.PresetId,
                        verified ? "Verified" : (ok ? "Partial" : "Failed"), rec.ChangeId));

                    string msg = verified
                        ? $"DNS {row.Family} aplicado e verificado por readback em '{liveAdapter.Name}' ({postCfg})."
                        : ok ? $"DNS aplicado mas o readback retornou '{postCfg}' em vez de '{normalizedServers}'."
                             : $"Aplicação bloqueada/falhou (requer privilégio administrativo): {err}";
                    return Task.FromResult(new OperationRunOutcome(
                        ctx.OperationId, ctx.ActionId, verified ? OperationStage.Completed : (ok ? OperationStage.Partial : OperationStage.Blocked),
                        msg, 1, verified ? 1 : 0, 1, TimeSpan.Zero, TimeSpan.Zero));
                });
            await RefreshNetworkAdaptersAsync();
        };
        IsModalOpen = true;
    }

    // -------------------------------------------------------------------------
    // Gaming > Jogos (F32 — P1-6 fixed: async save/rediscover off UI thread!)
    // -------------------------------------------------------------------------
    partial void OnGameSearchTextChanged(string value) => FilterDiscoveredGames();

    partial void OnSelectedGameItemChanged(DiscoveredGameItem? value)
    {
        if (value is null) return;
        GameToggleObserveFps = value.ObserveFps;
        GameToggleManageBgApps = value.ManageBackgroundApps;
        GameSelectedPriorityIndex = string.Equals(value.TargetPriority, "AboveNormal", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        GameToggleGamePlusLive = value.GamePlusLiveMode;
        GameToggleAutoActivate = value.AutoActivateOptIn;
        GameProfileStatusNote = $"{value.GameName} ({value.SourcePlatform}) • {value.CompatibilityStatus} • {value.StateLabel}";
    }

    [RelayCommand]
    private async Task DiscoverGamesAsync()
    {
        await _orchestrator.RunAsync(
            "gaming.library.inspect",
            "Detectar biblioteca local de jogos",
            "gaming_discovery",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Lendo metadados locais (Steam, Epic e perfis salvos) sem varredura completa de disco…", 50, 0, 1, 0);
                var games = _gameLibrary.DiscoverLocalGames();
                _allDiscoveredGames = games;
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    FilterDiscoveredGames();
                    SelectedGameItem ??= DiscoveredGames.Count > 0 ? DiscoveredGames[0] : null;
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);

                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    $"{games.Count} jogo(s) localizado(s) em fontes locais autorizadas.",
                    games.Count, games.Count, games.Count, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    private void FilterDiscoveredGames()
    {
        DiscoveredGames.Clear();
        string q = (GameSearchText ?? "").Trim();
        foreach (var g in _allDiscoveredGames)
        {
            if (string.IsNullOrEmpty(q)
                || g.GameName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || g.SourcePlatform.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                DiscoveredGames.Add(g);
            }
        }
    }

    [RelayCommand]
    private async Task AddManualGameExecutableAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Adicionar executável oficial de jogo (.exe)",
            Filter = "Executáveis (*.exe)|*.exe",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dlg.ShowDialog() != true) return;

        string chosen = dlg.FileName;
        var outcome = await _orchestrator.RunAsync(
            "gaming.game.profile.save",
            "Validar e adicionar jogo manual",
            "gaming_manual_add",
            isHeavyOperation: false,
            canCancelSafely: false,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Validando caminho canônico, SHA-256 e bloqueando launchers/anti-cheat…", 50, 0, 1, 0);
                var (valid, item, msg) = _gameLibrary.ValidateAndRegisterManualExecutable(chosen);
                if (valid)
                {
                    _allDiscoveredGames = _gameLibrary.DiscoverLocalGames();
                    await (Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        FilterDiscoveredGames();
                        if (item is not null) SelectedGameItem = DiscoveredGames.FirstOrDefault(g => g.ProfileId == item.ProfileId);
                    }).Task ?? Task.CompletedTask).ConfigureAwait(false);
                }
                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, valid ? OperationStage.Completed : OperationStage.Blocked,
                    msg, 1, valid ? 1 : 0, 1, TimeSpan.Zero, TimeSpan.Zero);
            });
        ShowToast(outcome.Summary);
    }

    [RelayCommand]
    private async Task SaveSelectedGameProfileAsync()
    {
        var selected = SelectedGameItem;
        if (selected is null)
        {
            ShowToast("Selecione um jogo na biblioteca antes de salvar o perfil.");
            return;
        }
        bool fps = GameToggleObserveFps;
        bool bg = GameToggleManageBgApps;
        string prio = GameSelectedPriorityIndex == 1 ? "AboveNormal" : "Normal";
        bool live = GameToggleGamePlusLive;
        bool auto = GameToggleAutoActivate;

        // P1-6 fix: execute SQLite write + SHA-256 + Steam/Epic refresh off the WPF UI thread!
        var outcome = await _orchestrator.RunAsync(
            "gaming.game.profile.save",
            $"Salvar perfil — {selected.GameName}",
            "gaming_profile_save",
            isHeavyOperation: false,
            canCancelSafely: false,
            async ctx =>
            {
                ctx.Report(OperationStage.Executing, "Validando executável, calculando SHA-256 e salvando perfil no SQLite…", 50, 0, 1, 0);
                var (saved, msg) = _gameLibrary.SaveProfile(selected, fps, bg, prio, live, auto);
                if (saved)
                {
                    _allDiscoveredGames = _gameLibrary.DiscoverLocalGames();
                    await (Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        FilterDiscoveredGames();
                        SelectedGameItem = DiscoveredGames.FirstOrDefault(g => g.ProfileId == selected.ProfileId);
                    }).Task ?? Task.CompletedTask).ConfigureAwait(false);
                }
                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, saved ? OperationStage.Completed : OperationStage.Blocked,
                    msg, 1, saved ? 1 : 0, 1, TimeSpan.Zero, TimeSpan.Zero);
            });

        GameProfileStatusNote = outcome.Summary;
        SetLastActionBanner(outcome.FinalStage == OperationStage.Completed ? "Salvo (não aplicado)" : "Bloqueado", outcome.Summary);
        ShowToast(outcome.Summary);
    }

    // -------------------------------------------------------------------------
    // Debloat > Preset "Recomendado — serviços opcionais do Windows" (P0-3, P1-1, P1-6 fixed!)
    // -------------------------------------------------------------------------
    [RelayCommand]
    private async Task InspectOptionalServicesPresetAsync()
    {
        var outcome = await _orchestrator.RunAsync(
            "service.inspect",
            "Analisar preset 'Recomendado — serviços opcionais do Windows'",
            "debloat_optional_services",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Inspecionando SCM nativo, dependências, binário System32 e políticas OEM/MDM…", 50, 0, 1, 0);
                var candidates = _optionalServices.InspectRecommendedCandidates();
                int eligible = candidates.Count(c => c.IsEligible);

                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    OptionalServiceRows.Clear();
                    foreach (var c in candidates) OptionalServiceRows.Add(new OptionalServiceRowVm(c));
                    OptionalServicesEligibleCount = eligible;
                    OptionalServicesSummaryText = eligible == 0
                        ? $"0 serviços recomendados elegíveis nesta build ({candidates.Count} avaliados já estão em estado seguro ou protegidos — nenhum número inventado)."
                        : $"{eligible} serviço(s) opcional(is) elegível(is) de {candidates.Count} avaliados. Desmarque livremente qualquer item antes de aplicar.";
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);

                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    $"Análise concluída: {eligible} serviço(s) opcional(is) elegível(is) nesta máquina.",
                    candidates.Count, candidates.Count, candidates.Count, TimeSpan.Zero, TimeSpan.Zero);
            });
        ShowToast(outcome.Summary);
    }

    [RelayCommand]
    private void ReviewOptionalServicesPreset()
    {
        var selected = OptionalServiceRows.Where(r => r.IsSelected && r.CanToggle).ToList();
        if (selected.Count == 0)
        {
            OpenInfoModal("Recomendado — serviços opcionais do Windows", "0 itens selecionados",
                "Nenhum serviço opcional elegível selecionado para alteração. Serviços já em Manual/Desativado ou protegidos nunca são modificados.");
            return;
        }

        var lines = selected.Select(r => $"• {r.DisplayName}: {r.TransitionDisplay}\n  Perda funcional: {r.LostFunctionality}\n  Fonte: {r.EvidenceSource}");
        ModalTitle = $"Revisar e aplicar ({selected.Count} serviço(s) opcional(is))";
        ModalRiskBadge = "R1 • Serviços opcionais com snapshot SCM (StartType + DelayedAutoStart) e CAS";
        ModalBody = string.Join("\n\n", lines)
            + "\n\n• Windows Update, Defender, Firewall, UAC, rede, áudio, anti-cheat e telemetria crítica NÃO fazem parte deste preset.\n• Revalidação ao vivo de elegibilidade + snapshot exato de StartType e DelayedAutoStart antes de cada alteração.";
        ModalConfirmLabel = "Aplicar selecionados";
        ModalCanConfirm = true;
        _pendingModalConfirmAction = async () =>
        {
            await _orchestrator.RunAsync(
                "debloat.services.apply",
                "Aplicar serviços opcionais recomendados",
                "debloat_optional_services_apply",
                isHeavyOperation: true,
                canCancelSafely: true,
                ctx =>
                {
                    int verified = 0;
                    int processed = 0;
                    var errors = new List<string>();
                    foreach (var row in selected)
                    {
                        ctx.CancellationToken.ThrowIfCancellationRequested();
                        ctx.Report(OperationStage.Executing, $"Revalidando e aplicando {row.ServiceName} ({row.TransitionDisplay})…",
                            (double)processed / selected.Count * 100.0, processed, selected.Count, verified);

                        // P1-1 & P2-6 fix: re-evaluate live SCM state using single central PolicyCatalog + check active conflicts!
                        var curated = OptionalServicesDebloatService.ConservativeAllowlist
                            .FirstOrDefault(c => string.Equals(c.ServiceName, row.ServiceName, StringComparison.OrdinalIgnoreCase));
                        if (curated is null || _maintenanceQueue.InspectConflicts().HasAnyConflict)
                        {
                            errors.Add($"{row.ServiceName}: bloqueado por política ou conflito ativo (jogo/live/manutenção).");
                            processed++;
                            continue;
                        }

                        var liveEval = OptionalServicesDebloatService.EvaluateSingleServiceEligibility(curated, _optionalServices.PolicyCatalog);
                        if (!liveEval.Eligible)
                        {
                            errors.Add($"{row.ServiceName}: {liveEval.Reason}");
                            processed++;
                            continue;
                        }

                        var snap = ServiceDebloatSnapshotRecord.Create(
                            row.ServiceName, row.DisplayName, liveEval.StartType, liveEval.DelayedAutoStart,
                            curated.ProposedStartType, false, Environment.OSVersion.Version.ToString(), "Applying");
                        _journal.UpsertServiceDebloatSnapshot(snap);

                        if (OptionalServicesDebloatService.ChangeServiceStartTypeNative(row.ServiceName, curated.ProposedStartType, false, out string err))
                        {
                            bool rb = OptionalServicesDebloatService.TryReadServiceConfig(row.ServiceName, out int post, out bool postDelayed, out _)
                                && post == curated.ProposedStartType && !postDelayed;
                            _journal.UpsertServiceDebloatSnapshot(ServiceDebloatSnapshotRecord.Create(
                                row.ServiceName, row.DisplayName, liveEval.StartType, liveEval.DelayedAutoStart,
                                curated.ProposedStartType, false, snap.OsBuild, rb ? "Verified" : "Partial"));
                            if (rb) verified++;
                        }
                        else
                        {
                            _journal.UpsertServiceDebloatSnapshot(ServiceDebloatSnapshotRecord.Create(
                                row.ServiceName, row.DisplayName, liveEval.StartType, liveEval.DelayedAutoStart,
                                curated.ProposedStartType, false, snap.OsBuild, "Failed"));
                            errors.Add($"{row.ServiceName}: {err}");
                        }
                        processed++;
                    }

                    var stage = verified == selected.Count ? OperationStage.Completed
                        : verified > 0 ? OperationStage.Partial : OperationStage.Blocked;
                    string summary = verified == selected.Count
                        ? $"Debloat recomendado — {verified}/{selected.Count} serviços verificados com readback SCM."
                        : $"{verified}/{selected.Count} verificados. {(errors.Count > 0 ? errors[0] : "")}";
                    return Task.FromResult(new OperationRunOutcome(
                        ctx.OperationId, ctx.ActionId, stage, summary, processed, verified, selected.Count, TimeSpan.Zero, TimeSpan.Zero));
                });
            await InspectOptionalServicesPresetAsync();
        };
        IsModalOpen = true;
    }

    [RelayCommand]
    private Task RestoreOptionalServicesCasAsync()
    {
        // P1-1 & P1-6 fix: confirm via modal AND read SQLite off the UI thread + restore DelayedAutoStart + require full readback!
        ModalTitle = "Restaurar serviços opcionais alterados (CAS)";
        ModalRiskBadge = "R1 • Compare-and-Swap (StartType + DelayedAutoStart)";
        ModalBody = "O IGNITE verificará cada serviço alterado anteriormente. Apenas serviços cujo estado atual ainda coincida com o aplicado pelo IGNITE serão restaurados (incluindo DelayedAutoStart).";
        ModalConfirmLabel = "Confirmar restauração";
        ModalCanConfirm = true;
        _pendingModalConfirmAction = async () =>
        {
            var outcome = await _orchestrator.RunAsync(
                "debloat.services.restore",
                "Restaurar serviços opcionais alterados (CAS)",
                "debloat_optional_services_restore",
                isHeavyOperation: true,
                canCancelSafely: true,
                ctx =>
                {
                    var snaps = _optionalServices.GetSavedSnapshots().Where(s => s.VerifyIntegrity() && s.State == "Verified").ToList();
                    if (snaps.Count == 0)
                    {
                        return Task.FromResult(new OperationRunOutcome(
                            ctx.OperationId, ctx.ActionId, OperationStage.Blocked,
                            "Nenhum serviço verificado alterado pelo IGNITE disponível para restauração CAS.", 0, 0, 0, TimeSpan.Zero, TimeSpan.Zero));
                    }

                    int restored = 0;
                    int skippedDrift = 0;
                    int failed = 0;
                    int idx = 0;
                    foreach (var s in snaps)
                    {
                        ctx.CancellationToken.ThrowIfCancellationRequested();
                        ctx.Report(OperationStage.Executing, $"Verificando CAS e restaurando {s.ServiceName}…",
                            (double)idx / snaps.Count * 100.0, idx, snaps.Count, restored);
                        if (OptionalServicesDebloatService.TryReadServiceConfig(s.ServiceName, out int cur, out bool curDel, out _)
                            && cur == s.AppliedStartType && curDel == s.AppliedDelayedAutoStart)
                        {
                            if (OptionalServicesDebloatService.ChangeServiceStartTypeNative(s.ServiceName, s.PreviousStartType, s.PreviousDelayedAutoStart, out _))
                            {
                                bool rb = OptionalServicesDebloatService.TryReadServiceConfig(s.ServiceName, out int post, out bool postDel, out _)
                                    && post == s.PreviousStartType
                                    && (s.PreviousStartType != OptionalServicesDebloatService.ServiceAutoStart || postDel == s.PreviousDelayedAutoStart);
                                _journal.UpsertServiceDebloatSnapshot(ServiceDebloatSnapshotRecord.Create(
                                    s.ServiceName, s.DisplayName, s.PreviousStartType, s.PreviousDelayedAutoStart,
                                    s.AppliedStartType, s.AppliedDelayedAutoStart, s.OsBuild, rb ? "Reverted" : "Partial"));
                                if (rb) restored++; else failed++;
                            }
                            else failed++;
                        }
                        else
                        {
                            skippedDrift++;
                        }
                        idx++;
                    }
                    var stage = restored == snaps.Count ? OperationStage.Completed
                        : (restored > 0 || skippedDrift > 0) ? OperationStage.Partial : OperationStage.Failed;
                    string msg = $"Restauração CAS concluída: {restored}/{snaps.Count} restaurado(s), {skippedDrift} preservado(s) por drift externo, {failed} falha(s).";
                    return Task.FromResult(new OperationRunOutcome(
                        ctx.OperationId, ctx.ActionId, stage, msg, idx, restored, snaps.Count, TimeSpan.Zero, TimeSpan.Zero));
                });

            await InspectOptionalServicesPresetAsync();
            await InspectFullServicesInventoryAsync();
            ShowToast(outcome.Summary);
        };
        IsModalOpen = true;
        return Task.CompletedTask;
    }
}
