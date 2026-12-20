using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Nexcore.Benchmark;
using Nexcore.Core.Contracts;
using Nexcore.Core.Operations;
using Nexcore.Hardware.Providers;
using Nexcore.Recovery;
using Nexcore.Windows.Services;

namespace Nexcore.Desktop.ViewModels;

public sealed record HealthToolRowVm(
    string ToolName,
    string Scope,
    string StatusText,
    string TargetScreenId,
    string ActionHint);

public sealed record HealthKeyValueRowVm(
    string Col1,
    string Col2,
    string Col3,
    string Col4,
    object? Tag = null);

public sealed partial class MainViewModel
{
    private HardwareMetricsProvider _hardwareMetrics = null!;
    private SecurityCenterProbeService _securityProbe = null!;
    private ClamAvEngineService _clamAv = null!;
    private QuarantineVaultService _quarantineVault = null!;
    private MaintenanceQueueService _maintenanceQueue = null!;
    private WindowsRepairService _windowsRepair = null!;
    private StorageDiagnosticsService _storageDiag = null!;
    private SelectiveCleanupService _selectiveCleanup = null!;
    private PostInfectionRecoveryService _postInfection = null!;

    private SecurityCenterInventory? _cachedSecurityInv;
    private ClamAvEngineStatus? _cachedClamStatus;
    private StorageDiagnosticsSnapshot? _cachedStorageDiag;
    private SelectiveCleanupPreviewReport? _cachedSelectivePreview;
    private PostInfectionRecoveryReport? _cachedPostInfection;
    private ClamAvScanReport? _lastClamScanReport;
    private bool _dismRestoreVerifiedThisSession;
    private bool _hudAutoStartedCapture;

    // IGNITE 5.1 View Flags (F26-F30)
    [ObservableProperty] private bool _isHealthOverviewView;
    [ObservableProperty] private bool _isHealthSecurityView;
    [ObservableProperty] private bool _isHealthRepairView;
    [ObservableProperty] private bool _isHealthCleanupView;
    [ObservableProperty] private bool _isHealthDiagnosticsView;

    // Security F27 inner panel switcher: engines | scan | vault | definitions | postinfection
    [ObservableProperty] private string _activeSecuritySubPanel = "engines";
    [ObservableProperty] private bool _isSecEnginesPanel = true;
    [ObservableProperty] private bool _isSecScanPanel;
    [ObservableProperty] private bool _isSecVaultPanel;
    [ObservableProperty] private bool _isSecDefinitionsPanel;
    [ObservableProperty] private bool _isSecPostInfectionPanel;

    // Home F01 Saúde do PC status line (assets/12_inicio_51.png)
    [ObservableProperty] private string _homeHealthStatusText = "Inventário leve pronto • clique em Analisar saúde";

    // HUD live status note
    [ObservableProperty] private string _hudFooterNoteText = "Aguardando jogo DXGI/D3D • ETW sem injeção • Ctrl+Shift+H";

    // F26 Saúde do PC — Visão Geral
    [ObservableProperty] private string _healthKpiClamText = "ClamAV";
    [ObservableProperty] private string _healthKpiClamSub = "Consultando motor...";
    [ObservableProperty] private string _healthKpiIntegrityText = "SFC / DISM";
    [ObservableProperty] private string _healthKpiIntegritySub = "Somente sob demanda";
    [ObservableProperty] private string _healthKpiStorageText = "SSD / HDD";
    [ObservableProperty] private string _healthKpiStorageSub = "Consultando WMI Storage...";
    [ObservableProperty] private string _healthKpiQueueText = "Sem tarefas";
    [ObservableProperty] private string _healthKpiQueueSub = "Fila exclusiva livre";
    [ObservableProperty] private string _healthLastAuditBanner = "Analisar saúde realiza somente inventário leve (R0); nenhuma alteração automática.";
    public ObservableCollection<HealthToolRowVm> HealthOverviewTools { get; } = [];

    // F27 Segurança — ClamAV + Defender + Cofre + Definições + Complementos
    [ObservableProperty] private string _secResidentAvSummary = "Consultando WSC / SecurityCenter2...";
    [ObservableProperty] private string _secClamCapabilityBadge = "Verificando...";
    [ObservableProperty] private string _secClamCapabilityDetail = string.Empty;
    [ObservableProperty] private string _secDefenderStatusDetail = string.Empty;
    [ObservableProperty] private string _secDbVersionText = "N/D";
    [ObservableProperty] private string _secDbAgeText = "N/D";
    [ObservableProperty] private string _secScanStatusText = "Nenhuma verificação executada nesta sessão. Varreduras ClamAV são somente leitura (nunca usam --remove/--move/--copy).";
    [ObservableProperty] private string _secCustomScanPath = string.Empty;
    [ObservableProperty] private bool _isSecurityScanRunning;
    [ObservableProperty] private string _secVaultPathText = string.Empty;
    [ObservableProperty] private string _secVaultSummaryText = "Cofre local criptografado (AES-256-GCM + DPAPI), exclusivo para detecções confirmadas ClamAV. Sem restauração de malware.";
    [ObservableProperty] private HealthKeyValueRowVm? _selectedVaultRow;
    [ObservableProperty] private HealthKeyValueRowVm? _selectedFindingRow;
    public ObservableCollection<HealthKeyValueRowVm> SecurityEnginesRows { get; } = [];
    public ObservableCollection<HealthKeyValueRowVm> SecurityFindingsRows { get; } = [];
    public ObservableCollection<HealthKeyValueRowVm> QuarantineVaultRows { get; } = [];
    public ObservableCollection<HealthKeyValueRowVm> PostInfectionRows { get; } = [];
    [ObservableProperty] private string _postInfectionBannerText = "Clique em Analisar alterações para inventariar inicialização, serviços, proxy, DNS e hosts (somente leitura).";
    [ObservableProperty] private bool _postInfectionSevereWarning;

    // F28 Reparação Windows (SFC & DISM)
    [ObservableProperty] private string _repairStatusBanner = "Diagnóstico somente leitura separado de reparo R2. Ordem oficial obrigatória: DISM RestoreHealth verificado antes de SFC /scannow.";
    [ObservableProperty] private string _repairSequenceBadge = "Sequência: Pré-checagem -> DISM RestoreHealth -> SFC /scannow";
    [ObservableProperty] private bool _isRepairRunning;
    public ObservableCollection<HealthKeyValueRowVm> RepairStepsRows { get; } = [];

    // F29_CLEAN Limpeza Seletiva (Reusa F11 + Component Store sem /ResetBase)
    [ObservableProperty] private string _cleanupPreviewBanner = "Reutiliza o motor seguro F11 (downloads, arquivos pessoais, saves, logs de Segurança, Defender e Cofre permanecem protegidos).";
    [ObservableProperty] private string _cleanupComponentStoreStatus = "Component Store (WinSxS): consulta sob demanda • /ResetBase é proibido.";
    public ObservableCollection<HealthKeyValueRowVm> SelectiveCleanupRows { get; } = [];

    // F29 Diagnóstico SSD/HDD + CHKDSK + F30 Fila Global
    [ObservableProperty] private string _ssdSystemDiskText = "N/D";
    [ObservableProperty] private string _ssdSystemModelSub = "Consultando WMI Storage...";
    [ObservableProperty] private string _ssdTempText = "N/D";
    [ObservableProperty] private string _ssdWearText = "N/D";
    [ObservableProperty] private string _ssdReadErrorsText = "N/D";
    [ObservableProperty] private string _ssdBackupWarningBanner = "Falha física suspeita: priorize backup antes de qualquer correção de disco.";
    [ObservableProperty] private string _queueConflictBanner = "Consultando fila global de manutenção...";
    [ObservableProperty] private HealthKeyValueRowVm? _selectedVolumeRow;
    public ObservableCollection<HealthKeyValueRowVm> PhysicalDisksRows { get; } = [];
    public ObservableCollection<HealthKeyValueRowVm> VolumesRows { get; } = [];
    public ObservableCollection<HealthKeyValueRowVm> MaintenanceJobsRows { get; } = [];

    private void InitializeIgnite51Services(
        HardwareMetricsProvider hardwareMetrics,
        SecurityCenterProbeService securityProbe,
        ClamAvEngineService clamAv,
        QuarantineVaultService quarantineVault,
        MaintenanceQueueService maintenanceQueue,
        WindowsRepairService windowsRepair,
        StorageDiagnosticsService storageDiag,
        SelectiveCleanupService selectiveCleanup,
        PostInfectionRecoveryService postInfection)
    {
        _hardwareMetrics = hardwareMetrics;
        _securityProbe = securityProbe;
        _clamAv = clamAv;
        _quarantineVault = quarantineVault;
        _maintenanceQueue = maintenanceQueue;
        _windowsRepair = windowsRepair;
        _storageDiag = storageDiag;
        _selectiveCleanup = selectiveCleanup;
        _postInfection = postInfection;

        SecVaultPathText = _quarantineVault.VaultDirectory;
        try { _ = _maintenanceQueue.ReconcileInterruptedJobs(); } catch { /* non-fatal */ }

        // Seed repair steps overview table
        RepairStepsRows.Clear();
        RepairStepsRows.Add(new("1. DISM CheckHealth", "Somente leitura (R0)", "Pronto sob demanda", "Consulta rápida de flag de integridade sem modificar arquivos."));
        RepairStepsRows.Add(new("2. DISM ScanHealth", "Somente leitura (R0)", "Pronto sob demanda", "Varredura profunda da Component Store sem alteração."));
        RepairStepsRows.Add(new("3. SFC /verifyonly", "Somente leitura (R0)", "Pronto sob demanda", "Verifica arquivos protegidos do Windows sem substituir."));
        RepairStepsRows.Add(new("4. DISM RestoreHealth", "Reparo (R2)", "Requer confirmação + UAC", "Obrigatório antes de SFC /scannow; nunca mata TrustedInstaller."));
        RepairStepsRows.Add(new("5. SFC /scannow", "Reparo (R2)", "Bloqueado até DISM OK", "Desbloqueado somente após DISM RestoreHealth verificado."));
    }

    // --- Live Auto-ETW FPS Control for HUD (F22 Fix!) ---

    public void EnsureLiveFpsCaptureStartedForHud()
    {
        var snap = _presentMonLive.GetCurrentSnapshot();
        if (snap.IsCapturing) return;
        var (started, msg) = _presentMonLive.StartAutoLiveCapture();
        _hudAutoStartedCapture = started;
        PresentMonStatusText = msg;
        UpdateHudFooterFromSnapshot(_presentMonLive.GetCurrentSnapshot());
    }

    public void OnHudClosedStopAutoCaptureIfNeeded()
    {
        if (_hudAutoStartedCapture)
        {
            _hudAutoStartedCapture = false;
            _presentMonLive.StopCapture();
            UpdateHudFooterFromSnapshot(_presentMonLive.GetCurrentSnapshot());
        }
    }

    private void UpdateHudFooterFromSnapshot(LiveFpsSnapshot snap)
    {
        if (snap.SampleCount > 0)
        {
            string target = string.IsNullOrWhiteSpace(snap.TargetProcessName) ? "Jogo" : snap.TargetProcessName;
            HudFooterNoteText = snap.IsPreliminary
                ? $"Preliminar ({snap.SampleCount} < 1000) • {target} • ETW sem injeção"
                : $"{target} • {snap.SampleCount} quadros • ETW sem injeção • Ctrl+Shift+H";
        }
        else if (snap.IsCapturing)
        {
            HudFooterNoteText = "ETW ativo (sem injeção) • Clique no jogo para medir FPS • Ctrl+Shift+H";
        }
        else
        {
            HudFooterNoteText = "Aguardando captura ETW/PresentMon • Sem injeção • Ctrl+Shift+H";
        }
    }

    // --- Saúde do PC Inventory Loader & Refresh ---

    private void LoadIgnite51ModuleData(string screenId)
    {
        switch (screenId)
        {
            case "F01":
                _cachedClamStatus ??= _clamAv.InspectEngineStatus();
                _cachedSecurityInv ??= _securityProbe.InspectSecurityProviders();
                break;
            case "F26":
                _cachedSecurityInv = _securityProbe.InspectSecurityProviders();
                _cachedClamStatus = _clamAv.InspectEngineStatus(_cachedSecurityInv.Defender.ServiceRunning);
                _cachedStorageDiag ??= _storageDiag.InspectStorageHealth();
                break;
            case "F27":
                _cachedSecurityInv = _securityProbe.InspectSecurityProviders();
                _cachedClamStatus = _clamAv.InspectEngineStatus(_cachedSecurityInv.Defender.ServiceRunning);
                _cachedPostInfection ??= _postInfection.InspectPostInfectionSurfaces(_lastClamScanReport?.InfectedFiles ?? 0);
                break;
            case "F29_CLEAN":
                _cachedSelectivePreview = _selectiveCleanup.PreviewSelectiveCleanup();
                break;
            case "F29":
                _cachedStorageDiag = _storageDiag.InspectStorageHealth();
                break;
        }
    }

    private void RefreshIgnite51Views()
    {
        var sec = _cachedSecurityInv;
        var clam = _cachedClamStatus;
        var storage = _cachedStorageDiag;
        var conflicts = _maintenanceQueue.InspectConflicts(_cachedPostInfection?.SevereInfectionFlagged == true);

        if (clam is not null)
        {
            HomeHealthStatusText = $"ClamAV: {clam.CapabilityState} • AV residente: {(sec?.ResidentAntivirusProducts.Count > 0 ? sec.ResidentAntivirusProducts[0].DisplayName : "Ver Saúde do PC")}";
            HealthKpiClamText = clam.CapabilityState switch
            {
                SecurityEngineCapabilityState.Ready => "ClamAV Pronto",
                SecurityEngineCapabilityState.Limited => "ClamAV (>48h)",
                _ => "ClamAV Pendente"
            };
            HealthKpiClamSub = clam.StatusLabel;
            SecClamCapabilityBadge = clam.CapabilityState.ToString().ToUpperInvariant();
            SecClamCapabilityDetail = clam.DiagnosticDetail;
            SecDbVersionText = clam.DbVersionSummary;
            SecDbAgeText = clam.DbAgeHours >= 0 ? $"{clam.DbAgeHours:F1}h (limite quarentena <= 48h)" : "N/D (base não instalada)";
        }

        if (sec is not null)
        {
            SecResidentAvSummary = sec.OverallResidentSummary;
            SecDefenderStatusDetail = $"Microsoft Defender (adaptador opcional): {sec.Defender.StatusLabel}" +
                (string.IsNullOrWhiteSpace(sec.Defender.AntivirusSignatureVersion) ? "" : $" • Definições {sec.Defender.AntivirusSignatureVersion}");
        }

        if (storage is not null)
        {
            var d0 = storage.PhysicalDisks.FirstOrDefault(d => d.MediaType == "SSD")
                ?? (storage.PhysicalDisks.Count > 0 ? storage.PhysicalDisks[0] : null);
            HealthKpiStorageText = d0 is not null ? $"{d0.MediaType} ({d0.BusType})" : $"{storage.Volumes.Count} vol(s)";
            HealthKpiStorageSub = d0 is not null ? $"{d0.HealthStatus} • Temp {d0.TemperatureText}" : "Sensores N/D";

            SsdSystemDiskText = d0 is not null ? d0.MediaType : "N/D";
            SsdSystemModelSub = d0 is not null ? $"{d0.FriendlyName} ({d0.BusType} • {d0.SizeGb:F0} GB)" : "Sem disco retornado via WMI";
            SsdTempText = d0?.TemperatureText ?? "N/D";
            SsdWearText = d0?.WearText ?? "N/D";
            SsdReadErrorsText = d0?.ReadErrorsText ?? "N/D";
            SsdBackupWarningBanner = storage.BackupWarningText;

            PhysicalDisksRows.Clear();
            foreach (var disk in storage.PhysicalDisks)
            {
                PhysicalDisksRows.Add(new(
                    $"{disk.FriendlyName} ({disk.MediaType} / {disk.BusType})",
                    $"Temp: {disk.TemperatureText} • Desgaste: {disk.WearText} • Erros R/W: {disk.ReadErrorsText}/{disk.WriteErrorsTotal?.ToString() ?? "N/D"}",
                    disk.HealthStatus,
                    disk.Recommendation,
                    disk));
            }
            if (PhysicalDisksRows.Count == 0)
            {
                PhysicalDisksRows.Add(new("Nenhum disco físico WMI", "N/D", "Indisponível", "Provider MSFT_PhysicalDisk não respondeu (exibido como N/D)."));
            }

            VolumesRows.Clear();
            foreach (var v in storage.Volumes)
            {
                VolumesRows.Add(new(
                    $"{v.DriveLetter} ({v.Label})",
                    $"{v.FileSystem} • {v.FreeGb:F1} GB livres / {v.TotalGb:F1} GB",
                    v.EligibleForNtfsChkdskScan ? "Elegível CHKDSK /scan" : "Não elegível",
                    v.ScopeNote,
                    v));
            }
        }

        var jobs = _maintenanceQueue.GetRecentJobs(25);
        int runningJobs = jobs.Count(j => j.State == MaintenanceJobState.Running);
        HealthKpiQueueText = runningJobs > 0 ? $"{runningJobs} em execução" : (conflicts.HasAnyConflict ? "Conflito ativo" : "Sem tarefas");
        HealthKpiQueueSub = conflicts.HasAnyConflict ? conflicts.ActiveReasons[0] : $"{jobs.Count} registro(s) no journal SQLite";
        QueueConflictBanner = conflicts.Summary;

        MaintenanceJobsRows.Clear();
        foreach (var j in jobs)
        {
            MaintenanceJobsRows.Add(new(
                j.ActionId,
                j.Scope,
                j.State.ToString(),
                $"{j.UpdatedUtc.ToLocalTime():dd/MM HH:mm:ss} — {j.Summary}",
                j));
        }
        if (MaintenanceJobsRows.Count == 0)
        {
            MaintenanceJobsRows.Add(new("Fila exclusiva", "Máquina local", "Livre", "Nenhuma tarefa pesada executada nesta instalação."));
        }

        // F26 overview tools table matching assets/01_saude_visao_geral.png
        HealthOverviewTools.Clear();
        HealthOverviewTools.Add(new("Scanner independente ClamAV", "Sob demanda (independente do Defender)", HealthKpiClamSub, "F27", "Abrir Segurança"));
        HealthOverviewTools.Add(new("Adaptador opcional Defender / WSC", "Status residente somente leitura", sec?.WscHealthStatus ?? "Não consultado", "F27", "Ver Motores"));
        HealthOverviewTools.Add(new("Reparação do Windows (DISM / SFC)", "DISM RestoreHealth -> SFC /scannow", _dismRestoreVerifiedThisSession ? "DISM verificado" : "Sob demanda", "F28", "Abrir Reparação"));
        HealthOverviewTools.Add(new("Limpeza seletiva + Component Store", "Reusa F11 • Sem /ResetBase", _cachedSelectivePreview is not null ? $"{_cachedSelectivePreview.TempSummary.EligibleCount} item(ns) elegível(is)" : "Prévia sob demanda", "F29_CLEAN", "Abrir Limpeza"));
        HealthOverviewTools.Add(new("Diagnóstico SSD / HDD e CHKDSK", "WMI Storage nativo (sem kernel)", HealthKpiStorageSub, "F29", "Abrir Diagnóstico"));
        HealthOverviewTools.Add(new("Recuperação pós-infecção", "Run, serviços, proxy, DNS, hosts e cofre", _cachedPostInfection?.SevereInfectionFlagged == true ? "Atenção (tuning suspenso)" : "Inventário somente leitura", "F27", "Abrir Pós-infecção"));

        // F27 Engines table
        SecurityEnginesRows.Clear();
        SecurityEnginesRows.Add(new("ClamAV (scanner independente)", "Motor principal sob demanda (GPLv2)", clam?.StatusLabel ?? "Verificando...", "Funciona mesmo sem Windows Defender; nunca altera proteção residente."));
        SecurityEnginesRows.Add(new("Microsoft Defender (opcional)", "Adaptador nativo de leitura", sec?.Defender.StatusLabel ?? "Verificando...", "Política existente preservada; nunca desativa proteção ou adiciona exclusões."));
        foreach (var comp in ClamAvEngineService.GetOptionalComplements())
        {
            SecurityEnginesRows.Add(new(comp.Name, comp.Role, comp.StatusLabel, comp.PolicyNote));
        }

        // F27 Vault table
        var vaultRecs = _quarantineVault.ListVaultItems(100);
        QuarantineVaultRows.Clear();
        foreach (var vr in vaultRecs)
        {
            QuarantineVaultRows.Add(new(
                vr.DetectionName,
                Path.GetFileName(vr.OriginalPath),
                vr.State.ToString(),
                $"{vr.EngineName} • SHA {vr.OriginalSha256[..Math.Min(12, vr.OriginalSha256.Length)]}… • {vr.Summary}",
                vr));
        }
        if (QuarantineVaultRows.Count == 0)
        {
            QuarantineVaultRows.Add(new("Cofre vazio", "Nenhum item isolado", "Seguro", "Somente achados confirmados ClamAV com consentimento R2 entram no cofre (AES-256-GCM + DPAPI)."));
        }

        // F27 Post-infection table
        if (_cachedPostInfection is not null)
        {
            PostInfectionSevereWarning = _cachedPostInfection.SevereInfectionFlagged;
            PostInfectionBannerText = _cachedPostInfection.Summary;
            PostInfectionRows.Clear();
            foreach (var s in _cachedPostInfection.Surfaces)
            {
                PostInfectionRows.Add(new(s.Area, s.Source, s.StatusLabel, s.Detail, s));
            }
        }

        // F29_CLEAN Selective cleanup table
        if (_cachedSelectivePreview is not null)
        {
            CleanupPreviewBanner = _cachedSelectivePreview.Summary;
            CleanupComponentStoreStatus = _cachedSelectivePreview.ComponentStoreStatus;
            SelectiveCleanupRows.Clear();
            foreach (var item in _cachedSelectivePreview.TempSummary.Items.Take(60))
            {
                SelectiveCleanupRows.Add(new(
                    Path.GetFileName(item.FullPath),
                    item.Category,
                    $"{item.SizeBytes / 1024.0:F1} KB",
                    item.StatusNote,
                    item));
            }
            if (SelectiveCleanupRows.Count == 0)
            {
                SelectiveCleanupRows.Add(new("Nenhum temporário elegível", "F11 Allowlist", "0 KB", "Arquivos pessoais, Downloads, saves, Defender e Cofre permanecem intocados."));
            }
        }
    }

    // --- IGNITE 5.1 Commands ---

    [RelayCommand]
    private async Task RunLightHealthInventoryAsync()
    {
        HealthLastAuditBanner = "Executando inventário leve somente leitura (R0)...";
        await _orchestrator.RunAsync(
            "health.inventory.light",
            "Analisar Saúde do PC (R0)",
            "health_light_inventory",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Verificando Windows Security Center / Defender / WinRE / BitLocker…", 25, 1, 4, 0);
                _cachedSecurityInv = _securityProbe.InspectSecurityProviders();
                ctx.CancellationToken.ThrowIfCancellationRequested();

                ctx.Report(OperationStage.Analyzing, "Inspecionando estado do motor independente ClamAV…", 50, 2, 4, 1);
                _cachedClamStatus = _clamAv.InspectEngineStatus(_cachedSecurityInv.Defender.ServiceRunning);
                ctx.CancellationToken.ThrowIfCancellationRequested();

                ctx.Report(OperationStage.Analyzing, "Lendo sensores WMI SMART/Reliability de SSD/HDD…", 75, 3, 4, 2);
                _cachedStorageDiag = _storageDiag.InspectStorageHealth();
                ctx.CancellationToken.ThrowIfCancellationRequested();

                ctx.Report(OperationStage.Verifying, "Inspecionando superfícies pós-infecção (hosts, proxy, serviços)…", 95, 4, 4, 3);
                _cachedPostInfection = _postInfection.InspectPostInfectionSurfaces(_lastClamScanReport?.InfectedFiles ?? 0);

                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    HealthLastAuditBanner = $"Inventário leve concluído às {DateTimeOffset.Now:HH:mm:ss} • Somente leitura (nenhuma alteração ou varredura pesada executada).";
                    RefreshIgnite51Views();
                    ShowToast("Inventário leve de Saúde do PC atualizado (R0).");
                }).Task ?? Task.CompletedTask);

                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    "Inventário leve de Saúde do PC concluído (4/4 verificados).", 4, 4, 4, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    [RelayCommand]
    private void OpenHealthTool(string targetScreenId)
    {
        if (string.IsNullOrWhiteSpace(targetScreenId)) return;
        SelectScreen(targetScreenId);
    }

    [RelayCommand]
    private void SelectSecuritySubPanel(string panel)
    {
        ActiveSecuritySubPanel = panel;
        IsSecEnginesPanel = panel == "engines";
        IsSecScanPanel = panel == "scan";
        IsSecVaultPanel = panel == "vault";
        IsSecDefinitionsPanel = panel == "definitions";
        IsSecPostInfectionPanel = panel == "postinfection";
        if (panel == "postinfection" && _cachedPostInfection is null)
        {
            _ = RunPostInfectionInventoryAsync();
        }
    }

    [RelayCommand]
    private void BrowseCustomScanFolder()
    {
        var dlg = new OpenFolderDialog { Title = "Selecionar pasta local para verificação ClamAV (somente leitura)" };
        if (dlg.ShowDialog() == true)
        {
            var (ok, canonical, reason) = ClamAvEngineService.ValidateScanTargetPath(dlg.FolderName);
            if (!ok || canonical is null)
            {
                OpenInfoModal("Caminho Rejeitado pela Política de Segurança (AC114/AC138)", "Bloqueado", reason);
                return;
            }
            SecCustomScanPath = canonical;
            ShowToast($"Escopo local validado: {canonical}");
        }
    }

    [RelayCommand]
    private async Task RunClamAvScanAsync(string profile)
    {
        if (IsSecurityScanRunning) return;
        IsSecurityScanRunning = true;
        try
        {
            var targets = profile switch
            {
                "custom" => string.IsNullOrWhiteSpace(SecCustomScanPath) ? Array.Empty<string>() : new[] { SecCustomScanPath },
                "full" => DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed).Select(d => d.Name).ToArray(),
                _ => ClamAvEngineService.GetPriorityAreasScope().ToArray()
            };

            string profileTitle = profile switch
            {
                "custom" => "Pasta/Arquivo escolhido",
                "full" => "Volumes locais elegíveis",
                _ => "Áreas prioritárias (IGNITE)"
            };

            SecScanStatusText = $"Verificando elegibilidade do motor ClamAV e fila exclusiva ({profileTitle})...";
            await _orchestrator.RunAsync(
                "security.scan.clamav",
                $"Varredura ClamAV ({profileTitle})",
                "clamav_scan",
                isHeavyOperation: true,
                canCancelSafely: true,
                async ctx =>
                {
                    ctx.Report(OperationStage.Executing, $"Executando clamscan somente leitura em {profileTitle}…", null, 0, null, 0);
                    var report = await _clamAv.RunReadOnlyScanAsync(profileTitle, targets, _cachedSecurityInv?.Defender.ServiceRunning == true, ct: ctx.CancellationToken);
                    _lastClamScanReport = report;
                    await (Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        SecScanStatusText = $"[{report.OutcomeLabelPtBr}] {report.Summary}";
                        SecurityFindingsRows.Clear();
                        foreach (var f in report.Findings)
                        {
                            SecurityFindingsRows.Add(new(f.DetectionName, f.FilePath, f.EngineName, $"Scan {f.ScanId} • SHA {(f.FileSha256 ?? "N/D")[..Math.Min(12, (f.FileSha256 ?? "N/D").Length)]}", f));
                        }
                        if (report.Outcome == SecurityScanOutcomeKind.Inconclusive && report.ExitCode == -1)
                            OpenInfoModal("Motor ClamAV Aguardando Pacote Assinado (AC134–AC136)", "Bloqueado", report.Summary);
                        else
                            ShowToast(SecScanStatusText);
                    }).Task ?? Task.CompletedTask);

                    var stage = report.Outcome switch
                    {
                        SecurityScanOutcomeKind.NoDetectionsInScope or SecurityScanOutcomeKind.Detections => OperationStage.Completed,
                        SecurityScanOutcomeKind.Partial => OperationStage.Partial,
                        _ => OperationStage.Blocked
                    };
                    return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, stage, report.Summary, report.Findings.Count, report.Findings.Count, null, TimeSpan.Zero, TimeSpan.Zero);
                });
        }
        finally
        {
            IsSecurityScanRunning = false;
        }
    }

    [RelayCommand]
    private void RequestIsolateSelectedFinding()
    {
        if (SelectedFindingRow?.Tag is not ClamAvDetectionFinding finding)
        {
            OpenInfoModal("Nenhuma Detecção Selecionada", "Cofre R2",
                "Selecione uma detecção confirmada do motor ClamAV antes de solicitar isolamento no Cofre IGNITE.");
            return;
        }

        var clamStatus = _clamAv.InspectEngineStatus(_cachedSecurityInv?.Defender.ServiceRunning == true);
        OpenConfirmModal(
            $"Isolar item confirmado no Cofre IGNITE — {finding.DetectionName}",
            "R2 • Quarentena Cifrada (AES-256-GCM + DPAPI)",
            $"Arquivo: {finding.FilePath}\nAssinatura ClamAV: {finding.DetectionName}\nSHA-256: {finding.FileSha256 ?? "N/D"}\n" +
            $"Motor: {clamStatus.StatusLabel}\n\n" +
            "O arquivo será cifrado em contêiner não executável (.igq) com flush durável e revalidação de identidade antes da remoção do original.\n" +
            "ATENÇÃO: o Cofre IGNITE NÃO oferece restauração automática de malware.",
            "Confirmar isolamento R2",
            () =>
            {
                string? scopeRoot = !string.IsNullOrWhiteSpace(SecCustomScanPath)
                    ? SecCustomScanPath
                    : Path.GetDirectoryName(finding.FilePath);
                var res = _quarantineVault.IsolateConfirmedFinding(finding, clamStatus.CapabilityState, explicitItemConsent: true, authorizedScopeRoot: scopeRoot);
                RefreshIgnite51Views();
                OpenInfoModal("Resultado do Isolamento no Cofre (AC140–AC143)", res.State.ToString(), res.Summary);
                return Task.CompletedTask;
            });
    }

    [RelayCommand]
    private void RequestPurgeSelectedVaultItem()
    {
        if (SelectedVaultRow?.Tag is not QuarantineVaultRecord rec)
        {
            OpenInfoModal("Nenhum Item do Cofre Selecionado", "Cofre R2",
                "Selecione um item listado no Cofre de Quarentena para descartar definitivamente.");
            return;
        }

        OpenConfirmModal(
            $"Descartar definitivamente do Cofre — {rec.DetectionName}",
            "R2 • Irreversível",
            $"ID do Cofre: {rec.VaultId}\nArquivo original: {rec.OriginalPath}\nSHA-256: {rec.OriginalSha256}\n\n" +
            "Esta ação remove permanentemente o contêiner cifrado (.igq) do Cofre IGNITE e NÃO pode ser desfeita.",
            "Confirmar descarte definitivo",
            () =>
            {
                var res = _quarantineVault.PurgeVaultItem(rec.VaultId, explicitIrreversibleConsent: true);
                RefreshIgnite51Views();
                ShowToast(res.Summary);
                return Task.CompletedTask;
            });
    }

    [RelayCommand]
    private void CheckDefenderOfflinePreflight()
    {
        var preflight = _securityProbe.CheckOfflineScanPreflight();
        OpenInfoModal("Pré-checagem Microsoft Defender Offline (AC118)", preflight.Eligible ? "Pré-requisitos OK" : "Bloqueado",
            $"Defender ativo: {(preflight.DefenderAvailable ? "Sim" : "Não")}\n" +
            $"WinRE habilitado: {(preflight.WinReEnabled ? "Sim" : "Não")}\n" +
            $"BitLocker: {preflight.BitLockerState}\n\n" +
            $"{preflight.Summary}\n\n" +
            "Nota: o IGNITE nunca coleta chaves de recuperação BitLocker e nunca dispara reinício automático.");
    }

    [RelayCommand]
    private async Task RunPostInfectionInventoryAsync()
    {
        PostInfectionBannerText = "Inventariando superfícies de persistência, serviços, proxy, DNS e hosts (somente leitura)...";
        await _orchestrator.RunAsync(
            "security.postinfection.inspect",
            "Inventário pós-infecção (R0)",
            "post_infection_inspect",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Lendo hosts, proxy, AutoConfigURL, tarefas e serviços…", 50, 1, 2, 0);
                _cachedPostInfection = _postInfection.InspectPostInfectionSurfaces(_lastClamScanReport?.InfectedFiles ?? 0);
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    RefreshIgnite51Views();
                    ShowToast("Inventário pós-infecção (somente leitura) atualizado.");
                }).Task ?? Task.CompletedTask);
                return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed, "Inventário pós-infecção atualizado.", 2, 2, 2, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    // --- F28 SFC & DISM Commands ---

    [RelayCommand]
    private void RequestRepairAction(string actionId)
    {
        bool isReadOnly = actionId is "repair.dism.check" or "repair.dism.scan" or "repair.sfc.verify";
        string title = actionId switch
        {
            "repair.dism.check" => "Executar DISM /CheckHealth (R0 • Somente leitura)",
            "repair.dism.scan" => "Executar DISM /ScanHealth (R0 • Somente leitura)",
            "repair.sfc.verify" => "Executar SFC /verifyonly (R0 • Somente leitura)",
            "repair.dism.restore" => "Executar DISM /RestoreHealth (R2 • Reparo de imagem)",
            "repair.sfc.repair" => "Executar SFC /scannow (R2 • Após DISM verificado)",
            _ => actionId
        };

        if (actionId == "repair.sfc.repair" && !_dismRestoreVerifiedThisSession)
        {
            OpenInfoModal("Ordem Oficial Obrigatória (AC120 / AC148)", "Bloqueado",
                "SFC /scannow está bloqueado até que DISM /RestoreHealth seja executado e verificado primeiro nesta sessão.");
            return;
        }

        OpenConfirmModal(
            title,
            isReadOnly ? "R0 • Diagnóstico oficial" : "R2 • Reparo oficial (sem rollback universal)",
            "A execução utiliza exclusivamente os binários oficiais em System32 via ArgumentList sem shell, protegida pela fila global de manutenção.\n" +
            (isReadOnly
                ? "Esta etapa é somente leitura e não substitui arquivos do sistema."
                : "Reparos DISM/SFC modificam componentes do Windows e não possuem rollback universal; recomenda-se backup prévio. TrustedInstaller nunca será encerrado à força."),
            "Confirmar execução",
            async () =>
            {
                if (IsRepairRunning) return;
                IsRepairRunning = true;
                RepairStatusBanner = $"Executando {title}...";
                try
                {
                    await _orchestrator.RunAsync(
                        actionId,
                        title,
                        "windows_repair_dism_sfc",
                        isHeavyOperation: true,
                        canCancelSafely: isReadOnly,
                        async ctx =>
                        {
                            ctx.Report(OperationStage.Executing, $"Executando {title} via System32 (progresso indeterminado até término oficial)…", null, 0, null, 0);
                            bool severe = _cachedPostInfection?.SevereInfectionFlagged == true;
                            WindowsRepairOperationReport rep = actionId switch
                            {
                                "repair.dism.check" => await _windowsRepair.RunDismCheckHealthAsync(true, severe, ctx.CancellationToken),
                                "repair.dism.scan" => await _windowsRepair.RunDismScanHealthAsync(true, severe, ctx.CancellationToken),
                                "repair.sfc.verify" => await _windowsRepair.RunSfcVerifyOnlyAsync(true, severe, ctx.CancellationToken),
                                "repair.dism.restore" => await _windowsRepair.RunDismRestoreHealthAsync(true, severe, ctx.CancellationToken),
                                "repair.sfc.repair" => await _windowsRepair.RunSfcRepairAfterDismAsync(_dismRestoreVerifiedThisSession, true, severe, ctx.CancellationToken),
                                _ => throw new InvalidOperationException(actionId)
                            };
                            await (Application.Current?.Dispatcher.InvokeAsync(() =>
                            {
                                if (actionId == "repair.dism.restore" && rep.RepairVerified)
                                {
                                    _dismRestoreVerifiedThisSession = true;
                                    RepairSequenceBadge = "Sequência: DISM RestoreHealth VERIFICADO -> SFC /scannow liberado";
                                }
                                RepairStatusBanner = $"[{rep.State}] {rep.Summary}";
                                RefreshIgnite51Views();
                                OpenInfoModal(title, rep.State.ToString(), $"{rep.Summary}\n\nCBS.log: {rep.CbsLogCorrelation}");
                            }).Task ?? Task.CompletedTask);
                            var st = rep.State == MaintenanceJobState.CompletedVerified ? OperationStage.Completed : OperationStage.Blocked;
                            return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, st, rep.Summary, 1, st == OperationStage.Completed ? 1 : 0, 1, TimeSpan.Zero, TimeSpan.Zero);
                        });
                }
                finally
                {
                    IsRepairRunning = false;
                }
            });
    }

    // --- F29_CLEAN Selective Cleanup Commands ---

    [RelayCommand]
    private async Task RefreshSelectiveCleanupPreviewAsync()
    {
        await _orchestrator.RunAsync(
            "storage.cleanup.preview",
            "Prévia de limpeza seletiva (F11)",
            "cleanup_preview",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Escaneando diretórios temporários allowlisted (somente leitura)…", 50, 1, 2, 0);
                _cachedSelectivePreview = _selectiveCleanup.PreviewSelectiveCleanup();
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    RefreshIgnite51Views();
                    ShowToast("Prévia de limpeza seletiva (F11) atualizada.");
                }).Task ?? Task.CompletedTask);
                return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed, $"{_cachedSelectivePreview.TempSummary.EligibleCount} arquivo(s) elegível(is).", 2, 2, 2, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    [RelayCommand]
    private void RequestConfirmedSelectiveCleanup()
    {
        var prev = _cachedSelectivePreview ?? _selectiveCleanup.PreviewSelectiveCleanup();
        _cachedSelectivePreview = prev;
        if (prev.TempSummary.EligibleCount == 0)
        {
            OpenInfoModal("Nenhum Temporário Elegível", "Limpeza Seletiva", "Não há arquivos temporários elegíveis na allowlist F11 no momento.");
            return;
        }

        double mb = prev.TempSummary.TotalEligibleBytes / (1024.0 * 1024.0);
        OpenConfirmModal(
            "Confirmar Limpeza Seletiva de Temporários (R2)",
            "R2 • Irreversível (motor F11)",
            $"Itens elegíveis: {prev.TempSummary.EligibleCount} (~{mb:F2} MB estimados).\n\n" +
            string.Join("\n", prev.ProtectedExclusionsSummary) +
            "\n\nArquivos em uso e reparse points são ignorados automaticamente.",
            "Confirmar limpeza R2",
            () =>
            {
                string[] roots =
                [
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IGNITE", "temp"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NEXCORE", "temp"),
                    Path.GetTempPath()
                ];
                var outcome = _selectiveCleanup.ExecuteConfirmedTempCleanup(prev.TempSummary.Items, roots, explicitR2Consent: true);
                _cachedSelectivePreview = _selectiveCleanup.PreviewSelectiveCleanup();
                RefreshIgnite51Views();
                double reclaimedMb = outcome.ReclaimedBytes / (1024.0 * 1024.0);
                OpenInfoModal("Limpeza Seletiva Concluída", "Verificado",
                    $"Removidos: {outcome.DeletedCount} arquivo(s) ({reclaimedMb:F2} MB efetivamente liberados).\nIgnorados: {outcome.SkippedCount}.");
                return Task.CompletedTask;
            });
    }

    [RelayCommand]
    private void RequestAnalyzeComponentStore()
    {
        OpenConfirmModal(
            "Analisar Component Store (DISM /AnalyzeComponentStore)",
            "R0 • Somente leitura",
            "Consulta o estado da WinSxS Component Store sem remover arquivos e sem /ResetBase (requer elevação administrativa).",
            "Analisar Component Store",
            async () =>
            {
                var rep = await _selectiveCleanup.AnalyzeComponentStoreAsync(authorized: true);
                CleanupComponentStoreStatus = rep.Summary;
                RefreshIgnite51Views();
                OpenInfoModal("Análise Component Store", rep.State.ToString(), rep.Summary);
            });
    }

    [RelayCommand]
    private void RequestComponentStoreCleanup()
    {
        OpenConfirmModal(
            "Limpar Component Store (DISM /StartComponentCleanup)",
            "R2 • Sem /ResetBase (AC125)",
            "Executa exclusivamente DISM /Online /Cleanup-Image /StartComponentCleanup.\n" +
            "A flag /ResetBase é ESTRITAMENTE PROIBIDA para preservar a capacidade de desinstalação de atualizações.",
            "Confirmar limpeza WinSxS segura",
            async () =>
            {
                var rep = await _selectiveCleanup.RunComponentStoreCleanupAsync(explicitR2Consent: true);
                CleanupComponentStoreStatus = rep.Summary;
                RefreshIgnite51Views();
                OpenInfoModal("Limpeza Component Store (AC125)", rep.State.ToString(), rep.Summary);
            });
    }

    // --- F29 SSD / CHKDSK Commands ---

    [RelayCommand]
    private async Task RefreshStorageDiagnosticsAsync()
    {
        await _orchestrator.RunAsync(
            "storage.disk.scan",
            "Diagnóstico SSD/HDD (WMI SMART)",
            "storage_diag",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Consultando MSFT_PhysicalDisk e ReliabilityCounter…", 50, 1, 2, 0);
                _cachedStorageDiag = _storageDiag.InspectStorageHealth();
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    RefreshIgnite51Views();
                    ShowToast("Diagnóstico nativo SSD/HDD/Volumes atualizado.");
                }).Task ?? Task.CompletedTask);
                int cnt = _cachedStorageDiag?.PhysicalDisks.Count ?? 0;
                return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed, $"{cnt} disco(s) físico(s) diagnosticado(s).", 2, 2, 2, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    [RelayCommand]
    private void RequestChkdskOnlineScan()
    {
        var vol = SelectedVolumeRow?.Tag as LocalVolumeInfo
            ?? _cachedStorageDiag?.Volumes.FirstOrDefault(v => v.EligibleForNtfsChkdskScan);

        if (vol is null)
        {
            OpenInfoModal("Nenhum Volume NTFS Elegível", "CHKDSK", "Nenhum volume local fixo NTFS foi identificado.");
            return;
        }

        bool physicalRisk = _cachedStorageDiag?.AnyPhysicalFailureSuspected == true;
        OpenConfirmModal(
            $"Executar CHKDSK {vol.DriveLetter} /scan (Online NTFS)",
            "R2 • Verificação online NTFS",
            $"Volume selecionado: {vol.DriveLetter} ({vol.Label}, {vol.FileSystem})\n\n" +
            "CHKDSK /scan inspeciona o sistema de arquivos NTFS online (sem /f, /r, /x ou desmontagem forçada), mas pode acionar manutenção interna do NTFS.\n" +
            (physicalRisk ? "\nALERTA: falha física suspeita detectada — a operação será bloqueada para priorizar backup." : "Recomenda-se backup atualizado."),
            "Confirmar CHKDSK /scan",
            async () =>
            {
                var rep = await _storageDiag.RunOnlineNtfsScanAsync(vol.DriveLetter, explicitR2Consent: true, suspectedPhysicalFailureHint: physicalRisk);
                RefreshIgnite51Views();
                OpenInfoModal($"Resultado CHKDSK {vol.DriveLetter} /scan", rep.State.ToString(), rep.Summary);
            });
    }
}
