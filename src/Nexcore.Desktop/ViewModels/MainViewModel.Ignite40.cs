using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Nexcore.Benchmark;
using Nexcore.Core.Contracts;
using Nexcore.Core.Migration;
using Nexcore.Core.Operations;
using Nexcore.Core.Settings;
using Nexcore.Hardware.Native;
using Nexcore.Monitor;
using Nexcore.Recovery;
using Nexcore.Windows.Services;

namespace Nexcore.Desktop.ViewModels;

public sealed record ActionLedgerRowVm(
    string ActionId,
    string Scope,
    string StateLabel,
    string DurabilityLabel,
    string BeforeAfterSummary,
    string ReadbackUtcLabel);

public sealed partial class MainViewModel
{
    private ActionExecutionService _actionExecutor = null!;
    private WorkloadRulesService _workloadRules = null!;
    private SessionAgentService _sessionAgent = null!;
    private PresentMonLiveCaptureService _presentMonLive = null!;
    private AdvancedDiagnosticsService _advDiag = null!;
    private AppUpdaterService _updater = null!;
    private CancellationTokenSource? _wprCts;

    // IGNITE 4.0 new module view flags
    [ObservableProperty] private bool _isMonitoring40View;
    [ObservableProperty] private bool _isFpsHudView;
    [ObservableProperty] private bool _isAdvancedDiagView;
    [ObservableProperty] private bool _isBackgroundAgentView;
    [ObservableProperty] private bool _isAppUpdatesView;

    // Persistent Top Header Mini-Telemetry Strip (visible on EVERY screen)
    [ObservableProperty] private string _miniCpuText = "CPU N/D";
    [ObservableProperty] private string _miniGpuText = "GPU N/D";
    [ObservableProperty] private string _miniRamText = "RAM N/D";
    [ObservableProperty] private string _miniDiskText = "DISCO N/D";
    [ObservableProperty] private string _miniProcText = "PROC N/D";

    // Sidebar Footer Agent Status & Home Status Card
    [ObservableProperty] private string _agentStatusBadgeText = "Agente: Ativo";
    [ObservableProperty] private bool _isAgentPaused;
    [ObservableProperty] private string _homeProfileStatusText = "Plano nativo preservado";

    // Explicit Action Lifecycle Feedback Banner (Disponível/Verificado/Persistido/Divergente/Bloqueado/Revertido)
    [ObservableProperty] private bool _hasLastActionBanner;
    [ObservableProperty] private string _lastActionBadgeText = "Disponível";
    [ObservableProperty] private string _lastActionSummaryText = string.Empty;

    // 60s Live Sparklines (shared from AdaptiveMonitorService — zero extra polling)
    public ObservableCollection<double> HomeCpuSparkline { get; } = [];
    public ObservableCollection<double> MonitorCpuSparkline { get; } = [];
    public ObservableCollection<double> MonitorGpuSparkline { get; } = [];
    public ObservableCollection<double> MonitorRamSparkline { get; } = [];
    public ObservableCollection<double> FpsFrametimeSparkline { get; } = [];
    public ObservableCollection<ActionLedgerRowVm> ActionLedgerRows { get; } = [];

    // F21 Monitoramento sensor readouts
    [ObservableProperty] private string _monCpuDetailsText = "N/D";
    [ObservableProperty] private string _monGpuDetailsText = "N/D";
    [ObservableProperty] private string _monGpuTempText = "N/D";
    [ObservableProperty] private string _monVendorRuntimeText = "Consultando runtime oficial user-mode...";
    [ObservableProperty] private string _monMemoryDetailsText = "N/D";
    [ObservableProperty] private string _monStorageDetailsText = "N/D";

    // F22 FPS / HUD
    [ObservableProperty] private bool _isHudVisible;
    [ObservableProperty] private bool _hudClickThrough = true;
    [ObservableProperty] private string _hudToggleButtonLabel = "Mostrar HUD externo";
    [ObservableProperty] private string _liveFpsDisplay = "N/D";
    [ObservableProperty] private string _liveDisplayedFpsDisplay = "N/D";
    [ObservableProperty] private string _liveOnePercentLowDisplay = "N/D";
    [ObservableProperty] private string _liveP99Display = "N/D";
    [ObservableProperty] private string _liveFpsSampleBadge = "0 quadros • N/D";
    [ObservableProperty] private bool _liveFpsIsPreliminary = true;
    [ObservableProperty] private string _presentMonStatusText = "Aguardando captura PresentMon externa ou CSV.";
    [ObservableProperty] private bool _isPresentMonCapturing;

    // F23 Segundo plano & Bandeja
    [ObservableProperty] private bool _backgroundAgentEnabled;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _minimizeToTrayOnClose;
    [ObservableProperty] private bool _reapplyApprovedProfilesOnLogon;
    [ObservableProperty] private bool _splashAnimationEnabled = true;
    [ObservableProperty] private string _startupReadbackSummary = "Desativado (padrão opt-in preservado).";
    [ObservableProperty] private string _safeReapplyStatusSummary = "Reaplicação automática desativada por padrão (background_policy.json).";

    // F24 Diagnóstico avançado (WPR/ETW + Workload 2.0 + OBS WebSocket local)
    [ObservableProperty] private bool _isWprRunning;
    [ObservableProperty] private string _wprStatusText = "Pronto para captura WPR/ETW limitada sob demanda (15s, nunca contínua em segundo plano).";
    [ObservableProperty] private int _activeWorkloadRulesCount;
    [ObservableProperty] private string _workloadRulesSummaryText = "Nenhuma regra ativa. Somente AboveNormal/BelowNormal/EcoQoS/CPU Sets com CAS (nunca High/Realtime ou anti-cheat).";
    [ObservableProperty] private int _obsLocalPort = 4455;
    [ObservableProperty] private string _obsPasswordInput = string.Empty;
    [ObservableProperty] private string _obsStatusText = "OBS WebSocket local não consultado (opcional, somente 127.0.0.1, leitura GetStats).";
    [ObservableProperty] private string _tikTokStatusNote = "TikTok Live Studio: quadros descartados = N/D (sem API oficial local; monitorado apenas via CPU/GPU/RAM do processo).";

    // F25 Atualizações in-app (GitHub Releases + ECDSA P-256 + Download Progress)
    [ObservableProperty] private bool _autoCheckAppUpdates;
    [ObservableProperty] private string _updaterChannelStatus = "Canal não configurado";
    [ObservableProperty] private string _updaterBuildSummary = "IGNITE 6.0.1-dev • seq 5 • canal stable • win-x64";
    [ObservableProperty] private string _updaterFeedUrlDisplay = "Endpoint GitHub Releases: aguardando configuração em config/update_channel.json";
    // L-06 fix: honest cryptographic algorithm description matching AppUpdaterService (RSA-PSS + ECDSA P-256/P-384 SHA-256)
    [ObservableProperty] private string _updaterDetailText = "Canal oficial de atualizações (feed_url) e chave pública pinada ainda não configurados neste build dev. Todas as verificações criptográficas (RSA-PSS / ECDSA SHA-256, SemVer, sequence, SHA-256, WinVerifyTrust com revogação e backup SQLite) estão implementadas e validadas.";
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private bool _hasAvailableUpdate;
    [ObservableProperty] private bool _hasStagedUpdateInstaller;
    [ObservableProperty] private string _updaterDownloadButtonLabel = "Baixar e verificar atualização";
    private UpdateManifestV1? _lastAvailableManifest;
    private string? _stagedInstallerPath;

    private void InitializeIgnite40Services(
        ActionExecutionService actionExecutor,
        WorkloadRulesService workloadRules,
        SessionAgentService sessionAgent,
        PresentMonLiveCaptureService presentMonLive,
        AdvancedDiagnosticsService advDiag,
        AppUpdaterService updater)
    {
        _actionExecutor = actionExecutor;
        _workloadRules = workloadRules;
        _sessionAgent = sessionAgent;
        _presentMonLive = presentMonLive;
        _advDiag = advDiag;
        _updater = updater;

        // Hydrate 4.0 preferences
        BackgroundAgentEnabled = CurrentSettings.BackgroundAgentEnabled;
        StartWithWindows = CurrentSettings.StartWithWindows;
        MinimizeToTrayOnClose = CurrentSettings.MinimizeToTrayOnClose;
        ReapplyApprovedProfilesOnLogon = CurrentSettings.ReapplyApprovedProfilesOnLogon;
        HudClickThrough = CurrentSettings.HudClickThrough;
        SplashAnimationEnabled = CurrentSettings.SplashAnimationEnabled;
        AutoCheckAppUpdates = CurrentSettings.AutoCheckAppUpdates;
        ObsLocalPort = CurrentSettings.ObsLocalPort;

        var startupStatus = _sessionAgent.ReadStartupStatus();
        StartWithWindows = startupStatus.IsRegistered;
        StartupReadbackSummary = startupStatus.StatusSummary;

        _presentMonLive.SnapshotUpdated += OnPresentMonSnapshotUpdated;
        UpdatePresentMonBindings(_presentMonLive.GetCurrentSnapshot());

        UpdaterBuildSummary = $"IGNITE {_updater.CurrentBuild.Version}-dev • seq {_updater.CurrentBuild.Sequence} • canal {_updater.CurrentBuild.Channel} • {_updater.CurrentBuild.Rid} • OS Build {_updater.CurrentBuild.OsBuild}";
        UpdaterChannelStatus = _updater.Policy.Configured
            ? (_updater.Policy.AllowUnsignedDevInstaller ? "Canal DEV configurado" : "Canal configurado")
            : "Canal não configurado";
        UpdaterFeedUrlDisplay = _updater.Policy.Configured && !string.IsNullOrWhiteSpace(_updater.Policy.FeedUrl)
            ? $"Feed HTTPS ativo: {_updater.Policy.FeedUrl}"
            : "Feed HTTPS: configure seu repositório GitHub em config/update_channel.json (docs/UPDATE_SERVER_GITHUB_GUIDE.md).";
        RefreshActionLedger();

        // Quiet, read-only startup check when update channel is configured and AutoCheckAppUpdates is enabled (never auto-downloads or installs!)
        if (_updater.Policy.Configured && AutoCheckAppUpdates)
        {
            _ = CheckForUpdatesQuietlyOnStartupAsync();
        }
    }

    private async Task CheckForUpdatesQuietlyOnStartupAsync()
    {
        try
        {
            await Task.Delay(2500).ConfigureAwait(false);
            if (_disposed) return;
            var res = await _updater.CheckForUpdatesAsync().ConfigureAwait(false);
            if (_disposed) return;

            await InvokeUiSafeAsync(() =>
            {
                if (res.UpdateAvailable && res.Manifest is not null)
                {
                    _lastAvailableManifest = res.Manifest;
                    HasAvailableUpdate = true;
                    UpdaterDownloadButtonLabel = $"Atualizar para IGNITE {res.Manifest.Version} ({res.Manifest.AssetSize / (1024.0 * 1024.0):F1} MB)";
                    UpdaterChannelStatus = $"Atualização disponível: {res.Manifest.Version}";
                    UpdaterDetailText = res.Summary;
                    ShowToast($"Nova atualização IGNITE {res.Manifest.Version} disponível! Abra Sistema > Atualizações para atualizar.");
                }
                else if (res.ChannelConfigured && res.ReasonCode == "UP_TO_DATE")
                {
                    UpdaterChannelStatus = $"Atualizado ({_updater.CurrentBuild.Version})";
                    UpdaterDetailText = res.Summary;
                }
            }).ConfigureAwait(false);
        }
        catch { /* silent non-blocking read-only startup check */ }
    }

    public void NotifyHudVisibilityChanged(bool visible)
    {
        IsHudVisible = visible;
        HudToggleButtonLabel = visible ? "Ocultar HUD externo" : "Mostrar HUD externo";
    }

    private void UpdateIgnite40Telemetry(TelemetryFrame? frame)
    {
        if (frame is null) return;

        string cpuS = frame.Cpu.UsagePercent.HasValidValue ? $"{frame.Cpu.UsagePercent.Value:F0}%" : "N/D";
        var g0 = frame.Gpus.Count > 0 ? frame.Gpus[0] : null;
        string gpuS = g0?.Utilization3DPercent.HasValidValue == true ? $"{g0.Utilization3DPercent.Value:F0}%" : "N/D";
        string ramS = frame.Memory.UsagePercent.HasValidValue ? $"{frame.Memory.UsagePercent.Value:F0}%" : "N/D";
        var d0 = frame.Storage.Count > 0 ? frame.Storage[0] : null;
        string diskActS = frame.PrimaryDiskActivePercent?.HasValidValue == true
            ? $"{frame.PrimaryDiskActivePercent.Value:F0}%"
            : (frame.IsWarming ? "…" : "N/D");

        MiniCpuText = $"CPU {cpuS}";
        MiniGpuText = $"GPU {gpuS}";
        MiniRamText = $"RAM {ramS}";
        MiniDiskText = $"DISCO ATIVO {diskActS}";
        MiniProcText = $"PROC {frame.ProcessWindow.TotalObserved}";

        SyncDoubleSeries(HomeCpuSparkline, frame.CpuHistory);
        if (IsMonitoring40View)
        {
            SyncDoubleSeries(MonitorCpuSparkline, frame.CpuHistory);
            SyncDoubleSeries(MonitorGpuSparkline, frame.GpuHistory);
            SyncDoubleSeries(MonitorRamSparkline, frame.RamHistory);

            MonCpuDetailsText = $"{cpuS} • {(frame.Cpu.FrequencyMhz.HasValidValue ? $"{frame.Cpu.FrequencyMhz.Value:F0} MHz" : "N/D")} • {frame.Cpu.PhysicalCores}C/{frame.Cpu.LogicalProcessors}T";
            MonGpuDetailsText = g0 is not null
                ? $"{g0.Name} • 3D {gpuS} • Encode {(g0.VideoEncodePercent.HasValidValue ? $"{g0.VideoEncodePercent.Value:F0}%" : "N/D")}"
                : "N/D";
            MonGpuTempText = g0?.TemperatureCelsius.HasValidValue == true ? $"{g0.TemperatureCelsius.Value:F1} °C" : "N/D";
            MonVendorRuntimeText = g0?.CapabilityNote ?? "Sem sensor oficial exposto (N/D).";
            MonMemoryDetailsText = $"{frame.Memory.UsedGb.FormatDisplay(v => $"{v:F1}")} / {frame.Memory.TotalGb.FormatDisplay(v => $"{v:F1}")} GB ({ramS}) • {frame.Memory.PressureDiagnosis}";
            MonStorageDetailsText = d0 is not null
                ? $"{d0.DriveLetter} ({d0.Label}) • {d0.FreeGb:F1} GB livres de {d0.TotalGb:F1} GB ({d0.UsedPercent:F0}%)"
                : "N/D";
        }
    }

    private void OnPresentMonSnapshotUpdated(object? sender, LiveFpsSnapshot snap)
    {
        Application.Current?.Dispatcher.BeginInvoke(() => UpdatePresentMonBindings(snap));
    }

    private void UpdatePresentMonBindings(LiveFpsSnapshot snap)
    {
        IsPresentMonCapturing = snap.IsCapturing;
        LiveFpsDisplay = snap.PresentedFps.HasValue ? $"{snap.PresentedFps.Value:F1}" : "N/D";
        LiveDisplayedFpsDisplay = snap.DisplayedFps.HasValue ? $"{snap.DisplayedFps.Value:F1}" : "N/D";
        LiveOnePercentLowDisplay = snap.OnePercentLowFps.HasValue ? $"{snap.OnePercentLowFps.Value:F1}" : "N/D";
        LiveP99Display = snap.P99FrametimeMs.HasValue ? $"{snap.P99FrametimeMs.Value:F2} ms" : "N/D";
        LiveFpsIsPreliminary = snap.IsPreliminary;
        LiveFpsSampleBadge = snap.SampleCount == 0
            ? "0 quadros • N/D"
            : snap.IsPreliminary
                ? $"{snap.SampleCount} quadros • PRELIMINAR (< 1000)"
                : $"{snap.SampleCount} quadros • Estável";
        PresentMonStatusText = snap.StatusNote;
        UpdateHudFooterFromSnapshot(snap);
        SyncDoubleSeries(FpsFrametimeSparkline, snap.RecentFrametimesMs);
    }

    private void RecordActionOutcomeUi(VerifiedActionOutcome outcome)
    {
        HasLastActionBanner = true;
        LastActionBadgeText = outcome.StateLabelPtBr;
        LastActionSummaryText = $"{outcome.ActionId}: {outcome.Summary}";
        _cachedIntegrity = _journal.CheckIntegrity();
        RefreshActionLedger();
        ShowToast($"[{outcome.StateLabelPtBr}] {outcome.Summary}");
    }

    private void RefreshActionLedger()
    {
        try
        {
            var entries = _journal.GetLedgerEntries(40);
            ActionLedgerRows.Clear();
            foreach (var e in entries)
            {
                string statePt = e.LifecycleState switch
                {
                    ActionLifecycleState.Persisted => "Persistido",
                    ActionLifecycleState.Verified => "Verificado",
                    ActionLifecycleState.PendingRestart => "Pendente de reinício",
                    ActionLifecycleState.Drifted => "Divergente",
                    ActionLifecycleState.RolledBack => "Revertido",
                    ActionLifecycleState.Blocked => "Bloqueado",
                    ActionLifecycleState.Failed => "Falhou",
                    _ => e.LifecycleState.ToString()
                };
                string durPt = e.Durability switch
                {
                    ActionDurability.PersistedNative => "Nativo Windows",
                    ActionDurability.ReappliedByAgent => "Agente opt-in",
                    _ => "Sessão (volátil)"
                };
                ActionLedgerRows.Add(new ActionLedgerRowVm(
                    e.ActionId,
                    e.TargetKey,
                    statePt,
                    durPt,
                    $"{e.BeforeValue ?? "N/D"} -> {e.AfterValue ?? "N/D"}",
                    e.LastReadbackUtc.ToLocalTime().ToString("dd/MM HH:mm:ss")));
            }
        }
        catch { /* non-fatal */ }
    }

    private void OpenConfirmModal(string title, string badge, string body, string confirmText, Func<Task> onConfirm)
    {
        ModalTitle = title;
        ModalRiskBadge = badge;
        ModalBody = body;
        ModalConfirmLabel = confirmText;
        ModalCanConfirm = true;
        _pendingModalConfirmAction = onConfirm;
        IsModalOpen = true;
    }

    // --- F22 FPS / HUD Commands ---

    [RelayCommand]
    private void ToggleHudOverlay()
    {
        if (Application.Current is App app)
        {
            bool visible = app.ToggleHudOverlay(this);
            ShowToast(visible ? "HUD externo transparente ativado (Ctrl+Shift+H)." : "HUD externo ocultado.");
        }
    }

    [RelayCommand]
    private void ToggleHudClickThrough()
    {
        HudClickThrough = !HudClickThrough;
        if (Application.Current is App app)
        {
            app.SetHudClickThrough(HudClickThrough);
        }
        SaveIgnite40PreferencesQuiet();
        ShowToast(HudClickThrough
            ? "HUD bloqueado em modo Click-Through (cliques passam através do HUD)."
            : "HUD desbloqueado para arrastar com o mouse.");
    }

    [RelayCommand]
    private void StartPresentMonCapture()
    {
        var (started, msg) = _presentMonLive.StartAutoLiveCapture();
        _hudAutoStartedCapture = false; // explicit user-started capture stays active until stopped
        PresentMonStatusText = msg;
        UpdateHudFooterFromSnapshot(_presentMonLive.GetCurrentSnapshot());
        ShowToast(msg);
    }

    [RelayCommand]
    private void StopPresentMonCapture()
    {
        _presentMonLive.StopCapture();
        PresentMonStatusText = "Captura PresentMon externa encerrada com limpeza.";
        IsPresentMonCapturing = false;
        ShowToast(PresentMonStatusText);
    }

    [RelayCommand]
    private void ImportCsvToHud()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Importar CSV PresentMon para FPS/HUD (F22)",
            Filter = "Arquivos CSV PresentMon (*.csv)|*.csv|Todos os arquivos (*.*)|*.*"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            string csv = File.ReadAllText(dlg.FileName);
            var result = PresentMonCsvParser.ParseCsv(csv);
            if (!result.IsValid || result.Summary is null)
            {
                OpenInfoModal("CSV Inválido (F22)", "Schema PresentMon", result.DiagnosisNote);
                return;
            }
            var intervals = ExtractIntervalsFromCsv(csv);
            var snap = _presentMonLive.LoadExternalSamples(
                result.ApplicationName ?? Path.GetFileNameWithoutExtension(dlg.FileName),
                intervals, null, result.SwapChainAddress ?? "SwapChain-0");
            UpdatePresentMonBindings(snap);
            ShowToast($"Carregados {snap.SampleCount} quadros reais no HUD ({(snap.IsPreliminary ? "Preliminar" : "Estável")}).");
        }
        catch (Exception ex)
        {
            OpenInfoModal("Erro ao Importar CSV", "Erro", ex.Message);
        }
    }

    // --- F23 Background Agent, Tray, Startup & Safe Reapply Commands ---

    [RelayCommand]
    private void ToggleAgentPause()
    {
        bool next = !_sessionAgent.IsPaused;
        _sessionAgent.SetPaused(next);
        _monitor.SetPaused(next);
        IsAgentPaused = next;
        AgentStatusBadgeText = next ? "Agente: Pausado" : "Agente: Ativo";
        ShowToast(next ? "Monitoramento pausado pelo usuário." : "Monitoramento retomado.");
    }

    [RelayCommand]
    private void ApplyBackgroundAgentSettings()
    {
        var startupRes = _sessionAgent.SetStartupWithWindowsVerified(StartWithWindows);
        StartWithWindows = startupRes.IsRegistered;
        StartupReadbackSummary = startupRes.StatusSummary;
        SaveIgnite40PreferencesQuiet();
        RefreshActionLedger();
        ShowToast($"Preferências do agente salvas. Startup Windows: {startupRes.StatusSummary}");
    }

    [RelayCommand]
    private void TestSafeReapplyDryRun()
    {
        var diag = _cachedPowerDiag ?? _powerPlans.InspectDiagnostics();
        var decisions = _sessionAgent.EvaluateAndReapplyOptInProfiles(
            reapplyOptInEnabled: ReapplyApprovedProfilesOnLogon,
            hasConflictingOptimizers: _lastFrame?.ConflictingOptimizers.Count > 0,
            isOnAcPower: diag.IsOnAcPower,
            isHomologatedProfile: true,
            dryRunOnly: true);
        _sessionAgent.ResetCycleGuard();

        SafeReapplyStatusSummary = decisions.Count == 0
            ? "Nenhum perfil R1 elegível no Action Ledger para reaplicação no logon."
            : string.Join(" | ", decisions.Select(d => $"{d.ActionId}: {(d.Allowed ? "Elegível" : "Bloqueado")} ({d.Detail})"));
        ShowToast("Avaliação de reaplicação segura (dry-run) concluída.");
    }

    [RelayCommand]
    private void ExitAgentCompletely()
    {
        (Application.Current as App)?.ExitApplicationCleanly();
    }

    // --- F24 Advanced Diagnostics (WPR/ETW + Workload Balance 2.0 + OBS Localhost) ---

    [RelayCommand]
    private async Task RunBoundedWprCaptureAsync()
    {
        if (IsWprRunning) return;
        IsWprRunning = true;
        _wprCts?.Dispose();
        _wprCts = new CancellationTokenSource();
        WprStatusText = "Executando captura WPR/ETW limitada (15s)... clique em Cancelar para interromper.";
        try
        {
            await _orchestrator.RunAsync(
                "diagnostics.wpr.capture",
                "Captura WPR/ETW (15 s)",
                "wpr_capture",
                isHeavyOperation: true,
                canCancelSafely: true,
                async ctx =>
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(_wprCts.Token, ctx.CancellationToken);
                    ctx.Report(OperationStage.Executing, "Gravando eventos WPR/ETW limitados (15 s)…", null, 0, 15, 0);
                    var outcome = await _advDiag.RunBoundedWprCaptureAsync(15, null, linked.Token);
                    await (Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        WprStatusText = outcome.Summary;
                        ShowToast(outcome.Summary);
                    }).Task ?? Task.CompletedTask);
                    return new OperationRunOutcome(
                        ctx.OperationId, ctx.ActionId,
                        outcome.Succeeded ? OperationStage.Completed : OperationStage.Blocked,
                        outcome.Summary, 15, outcome.Succeeded ? 15 : 0, 15, TimeSpan.Zero, TimeSpan.Zero);
                });
        }
        finally
        {
            IsWprRunning = false;
        }
    }

    [RelayCommand]
    private void CancelWprCapture()
    {
        try { _wprCts?.Cancel(); } catch { }
        WprStatusText = "Cancelamento solicitado; limpando sessão ETW...";
    }

    [RelayCommand]
    private void ApplyWorkloadRuleForSelectedProcess(string ruleParam)
    {
        var proc = SelectedDetailRow?.Tag as ProcessSample ?? _lastFrame?.Processes.FirstOrDefault(p => !p.IsProtected);
        if (proc is null)
        {
            ShowToast("Selecione um processo de usuário não protegido antes de aplicar regra.");
            return;
        }

        var ruleKind = ruleParam switch
        {
            "BelowNormal" => WorkloadRuleActionKind.PriorityBelowNormal,
            "EcoQoS" => WorkloadRuleActionKind.EcoQoSEnable,
            _ => WorkloadRuleActionKind.PriorityAboveNormal
        };

        OpenConfirmModal(
            $"Aplicar regra Workload Balance 2.0 ({ruleKind})",
            "R1 • Reversível (CAS)",
            $"Processo alvo: {proc.Name} (PID {proc.Pid}, Start {proc.StartTimeUtc:HH:mm:ss} UTC)\nRegra: {ruleKind}\n\n" +
            "Guardrails ativos: nunca aplica High/Realtime, nunca toca em anti-cheat, Session 0, áudio ou encoder de live. Revertido automaticamente ao sair ou sob demanda.",
            "Confirmar e aplicar",
            () =>
            {
                var outcome = _actionExecutor.ExecuteWorkloadRule(
                    proc.Pid, proc.StartTimeUtc, ruleKind, explicitUserConfirmed: true,
                    hasConflictingOptimizers: _lastFrame?.ConflictingOptimizers.Count > 0);
                ActiveWorkloadRulesCount = _workloadRules.GetActiveRules().Count;
                WorkloadRulesSummaryText = outcome.Summary;
                RecordActionOutcomeUi(outcome);
                return Task.CompletedTask;
            });
    }

    [RelayCommand]
    private void RestoreAllWorkloadRules()
    {
        var restored = _workloadRules.RestoreAllRules();
        ActiveWorkloadRulesCount = _workloadRules.GetActiveRules().Count;
        WorkloadRulesSummaryText = restored.Count == 0
            ? "Nenhuma regra ativa para restaurar."
            : $"Restauradas {restored.Count} regra(s) via Compare-and-Swap.";
        ShowToast(WorkloadRulesSummaryText);
    }

    [RelayCommand]
    private async Task QueryObsLocalStatsAsync()
    {
        ObsStatusText = $"Consultando OBS WebSocket local em 127.0.0.1:{ObsLocalPort}...";
        string? pwd = !string.IsNullOrWhiteSpace(ObsPasswordInput)
            ? ObsPasswordInput
            : (!string.IsNullOrWhiteSpace(CurrentSettings.ObsEncryptedPasswordBase64)
                ? SafeUnprotectObsSecret(CurrentSettings.ObsEncryptedPasswordBase64)
                : null);

        await _orchestrator.RunAsync(
            "diagnostics.obs.stats",
            "Consultar OBS WebSocket local",
            "obs_stats",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, $"Conectando em 127.0.0.1:{ObsLocalPort} (somente leitura)…", 50, 1, 2, 0);
                var stats = await _advDiag.QueryLocalObsStatsAsync(ObsLocalPort, pwd, ctx.CancellationToken);
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    ObsStatusText = stats.StatusSummary;
                    TikTokStatusNote = stats.TikTokDroppedFramesNote;
                    ShowToast(stats.Connected ? "Estatísticas OBS local coletadas (somente leitura)." : "OBS WebSocket local indisponível.");
                }).Task ?? Task.CompletedTask);
                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId,
                    stats.Connected ? OperationStage.Completed : OperationStage.Blocked,
                    stats.StatusSummary, 2, stats.Connected ? 2 : 0, 2, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    [RelayCommand]
    private void SaveObsLocalConfig()
    {
        string enc = !string.IsNullOrWhiteSpace(ObsPasswordInput)
            ? AdvancedDiagnosticsService.ProtectUserSecretBase64(ObsPasswordInput)
            : CurrentSettings.ObsEncryptedPasswordBase64;
        CurrentSettings = (CurrentSettings with { ObsLocalPort = ObsLocalPort, ObsEncryptedPasswordBase64 = enc }).Normalized();
        _settingsStore.Save(CurrentSettings);
        ObsPasswordInput = string.Empty;
        ShowToast("Configuração OBS local salva (senha protegida por Windows DPAPI).");
    }

    // --- F25 In-App Updater Commands (GitHub Releases + Real Streaming Download Progress) ---

    [RelayCommand]
    private async Task CheckAppUpdatesAsync()
    {
        if (IsCheckingUpdates) return;
        IsCheckingUpdates = true;
        try
        {
            await _orchestrator.RunAsync(
                "app.update.check",
                "Verificar atualizações do IGNITE",
                "app_update_check",
                isHeavyOperation: false,
                canCancelSafely: true,
                async ctx =>
                {
                    ctx.Report(OperationStage.Analyzing, "Consultando manifesto assinado no servidor de atualizações (HTTPS)…", 40, 1, 2, 0);
                    var res = await _updater.CheckForUpdatesAsync(cancellationToken: ctx.CancellationToken);
                    _lastAvailableManifest = res.UpdateAvailable ? res.Manifest : null;

                    await (Application.Current?.Dispatcher.InvokeAsync(() =>
                    {
                        HasAvailableUpdate = res.UpdateAvailable && res.Manifest is not null;
                        if (HasAvailableUpdate && res.Manifest is not null)
                            UpdaterDownloadButtonLabel = $"Baixar IGNITE {res.Manifest.Version} ({res.Manifest.AssetSize / (1024.0 * 1024.0):F1} MB)";
                        UpdaterChannelStatus = res.ChannelConfigured
                            ? (res.UpdateAvailable ? $"Disponível: {res.Manifest?.Version}" : res.ReasonCode)
                            : "Canal não configurado";
                        UpdaterDetailText = res.Summary;
                        ShowToast(res.Summary);
                    }).Task ?? Task.CompletedTask);

                    var st = res.State is ActionLifecycleState.Available or ActionLifecycleState.Verified
                        ? OperationStage.Completed
                        : OperationStage.Blocked;
                    return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, st, res.Summary, 2, st == OperationStage.Completed ? 2 : 0, 2, TimeSpan.Zero, TimeSpan.Zero);
                });
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    [RelayCommand]
    private void RequestDownloadAndStageAppUpdate()
    {
        if (_lastAvailableManifest is null)
        {
            ShowToast("Verifique atualizações primeiro para identificar uma nova versão disponível.");
            return;
        }

        var m = _lastAvailableManifest;
        OpenConfirmModal(
            $"Baixar e verificar atualização IGNITE {m.Version}",
            "R2 • ECDSA P-256 + SHA-256 + Backup SQLite",
            $"Versão: {m.Version} (seq {m.Sequence} • canal {m.Channel})\n" +
            $"Arquivo: {m.AssetName} ({m.AssetSize / (1024.0 * 1024.0):F1} MB)\n" +
            $"SHA-256 esperado: {m.AssetSha256[..24]}…\n" +
            $"Notas: {m.ReleaseNotes ?? "Atualização oficial do IGNITE."}\n\n" +
            "O instalador será baixado com barra de progresso em tempo real, verificado criptograficamente e um backup online do SQLite será criado antes de liberar a execução.",
            "Confirmar download verificado",
            () => DownloadAndStageAppUpdateCoreAsync(m));
    }

    private async Task DownloadAndStageAppUpdateCoreAsync(UpdateManifestV1 manifest)
    {
        await _orchestrator.RunAsync(
            "app.update.download",
            $"Baixar IGNITE {manifest.Version}",
            "app_update_download",
            isHeavyOperation: true,
            canCancelSafely: true,
            async ctx =>
            {
                bool noGameLive = !_maintenanceQueue.InspectConflicts().GameOrLiveActive;
                var progress = new SynchronousProgress<UpdateDownloadProgress>(p =>
                {
                    ctx.Report(OperationStage.Executing, p.StatusText, p.Percent, (int)(p.BytesDownloaded / 1024), (int)Math.Max(1, p.TotalBytes / 1024), 0);
                });

                var stage = await _updater.DownloadAndVerifyStageAsync(
                    manifest,
                    explicitUserConsent: true,
                    noGameOrLiveActive: noGameLive,
                    progress: progress,
                    cancellationToken: ctx.CancellationToken);

                _stagedInstallerPath = stage.Succeeded ? stage.StagedInstallerPath : null;
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    HasStagedUpdateInstaller = stage.Succeeded && !string.IsNullOrWhiteSpace(stage.StagedInstallerPath);
                    UpdaterDetailText = stage.Summary;
                    UpdaterChannelStatus = stage.Succeeded ? $"Pronto para instalar ({manifest.Version})" : stage.ReasonCode;
                    ShowToast(stage.Summary);
                    // Streamlined UX: immediately prompt installer launch confirmation once download + SHA-256 + backup succeed
                    if (HasStagedUpdateInstaller)
                    {
                        LaunchStagedUpdateInstaller();
                    }
                }).Task ?? Task.CompletedTask);

                return new OperationRunOutcome(
                    ctx.OperationId, ctx.ActionId,
                    stage.Succeeded ? OperationStage.Completed : OperationStage.Blocked,
                    stage.Summary, 100, stage.Succeeded ? 100 : 0, 100, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    [RelayCommand]
    private void LaunchStagedUpdateInstaller()
    {
        if (string.IsNullOrWhiteSpace(_stagedInstallerPath))
        {
            ShowToast("Nenhum instalador verificado pronto para execução.");
            return;
        }

        OpenConfirmModal(
            "Iniciar instalador verificado do IGNITE",
            "R2 • Confirmação de instalação",
            $"Instalador verificado em staging:\n{_stagedInstallerPath}\n\n" +
            "O backup do journal SQLite já foi salvo. Ao confirmar, o instalador Inno Setup será aberto para concluir a atualização.",
            "Abrir instalador agora",
            () =>
            {
                var (ok, msg) = _updater.LaunchVerifiedStagedInstaller(_stagedInstallerPath, explicitUserConsent: true);
                ShowToast(msg);
                return Task.CompletedTask;
            });
    }

    // --- F17 SQLite Online Backup Command ---

    [RelayCommand]
    private async Task CreateSqliteOnlineBackupAsync()
    {
        await _orchestrator.RunAsync(
            "recovery.sqlite.backup",
            "Backup Online SQLite (F17)",
            "sqlite_backup",
            isHeavyOperation: false,
            canCancelSafely: false,
            async ctx =>
            {
                ctx.Report(OperationStage.Executing, "Executando SQLite Online Backup API (AC97)…", 50, 1, 2, 0);
                string dir = Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "backups");
                string file = Path.Combine(dir, $"ignite_journal_backup_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.db");
                _journal.BackupDatabaseTo(file);
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    ShowToast($"Backup consistente (SQLite Online Backup API) criado em {Path.GetFileName(file)}.");
                    OpenInfoModal("Backup Online SQLite Concluído (AC97)", "Verificado",
                        $"Cópia consistente gerada via SqliteConnection.BackupDatabase em:\n{file}");
                }).Task ?? Task.CompletedTask);
                return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed, $"Backup criado: {Path.GetFileName(file)}", 2, 2, 2, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    // --- Real Confirmed Execution Handlers (P0 Upgrade for CP01, CP02, F06, F11, F12, DR03) ---

    [RelayCommand]
    private void RequestApplyPowerProfile()
    {
        var diag = _cachedPowerDiag ?? _powerPlans.InspectDiagnostics(_lastFrame?.ConflictingOptimizers.Count > 0, _cachedIntegrity.IsHealthy);

        // P0-1 fix: route maximum_ac EXCLUSIVELY through NativeCpuBoostService enforcing B06 thermal + WHEA gates!
        if (SelectedPowerProfileId == "maximum_ac")
        {
            var cap = _cpuBoost.InspectCapabilities();
            var prev = _cpuBoost.BuildPreview(CpuBoostPresetKind.MaximumAc, cap);
            if (!prev.IsEligible)
            {
                OpenInfoModal(
                    "Máximo desempenho (CA) bloqueado por segurança (B06)",
                    "Bloqueado • Telemetria térmica / WHEA",
                    $"{prev.EligibilityReason}\n\n{prev.PolicyStatement}\n\n" +
                    "Use 'Equilibrado / OEM' ou 'Desempenho adaptativo' na guia CPU > Boost e tuning.");
                return;
            }

            OpenConfirmModal(
                "Confirmar perfil Máximo desempenho (CA)",
                "R1 • NativeCpuBoostService (Readback + CAS)",
                $"Plano ativo atual: {cap.ActiveSchemeName}\nTelemetria térmica: {cap.ThermalSourceLabel}\n\n" +
                $"{prev.EligibilityReason}\n{prev.PolicyStatement}",
                "Confirmar e aplicar perfil",
                () =>
                {
                    bool conflict = _lastFrame?.ConflictingOptimizers.Count > 0;
                    var res = _cpuBoost.ApplyPreset(CpuBoostPresetKind.MaximumAc, explicitConsent: true, hasActiveConflict: conflict);
                    _cachedPowerDiag = _powerPlans.InspectDiagnostics(conflict, _cachedIntegrity.IsHealthy);
                    RefreshCpuEnergyView();
                    SetLastActionBanner(res.LifecycleState.ToString(), res.Summary);
                    ShowToast(res.Summary);
                    return Task.CompletedTask;
                });
            return;
        }

        string gatesText = string.Join("\n", diag.MaximumAcGates.Select(g => $"[{(g.Passed ? "OK" : "ALERTA")}] {g.GateName}: {g.Detail}"));

        OpenConfirmModal(
            $"Confirmar aplicação de Perfil de Energia ({SelectedPowerProfileId})",
            "R1 • Execução Real com Readback + CAS",
            $"Plano ativo atual: {diag.ActiveSchemeName}\nAlimentação: {(diag.IsOnAcPower ? "CA (Tomada)" : "Bateria (DC)")}\n\n" +
            "Esta ação aplica o perfil selecionado via Win32 PowrProf.dll, grava snapshot SHA-256 antes da escrita, " +
            "valida por leitura independente e permite reversão Compare-and-Swap em Recuperação.\n" +
            "Invariantes: bateria (DC) intacta, boost de fábrica preservado, Core Parking separado.\n\n" + gatesText,
            "Confirmar e aplicar perfil",
            () =>
            {
                bool conflict = _lastFrame?.ConflictingOptimizers.Count > 0;
                var target = diag.Plans.FirstOrDefault(p =>
                    SelectedPowerProfileId == "balanced"
                        ? p.FriendlyName.Contains("Equilibrado", StringComparison.OrdinalIgnoreCase) || p.FriendlyName.Contains("Balanced", StringComparison.OrdinalIgnoreCase)
                        : p.FriendlyName.Contains("Alto", StringComparison.OrdinalIgnoreCase) || p.FriendlyName.Contains("High", StringComparison.OrdinalIgnoreCase));
                var outcome = target is not null
                    ? _actionExecutor.ExecutePowerPlanSwitch(target.SchemeGuid, explicitUserConfirmed: true, hasConflictingOptimizers: conflict)
                    : new VerifiedActionOutcome("power.plan.switch", Guid.NewGuid(), ActionLifecycleState.Unavailable, false, false,
                        ActionDurability.PersistedNative, "power", SelectedPowerProfileId, null, null, null,
                        "Plano de energia nativo correspondente não encontrado neste Windows.");
                _cachedPowerDiag = _powerPlans.InspectDiagnostics(conflict, _cachedIntegrity.IsHealthy);
                RefreshCpuEnergyView();
                RecordActionOutcomeUi(outcome);
                return Task.CompletedTask;
            });
    }

    [RelayCommand]
    private void RequestApplyCoreParking()
    {
        var diag = _cachedPowerDiag ?? _powerPlans.InspectDiagnostics(_lastFrame?.ConflictingOptimizers.Count > 0, _cachedIntegrity.IsHealthy);
        OpenConfirmModal(
            "Confirmar desestacionamento de núcleos (CP01 • CA)",
            "R1 • Execução Real com Readback + CAS",
            $"Plano ativo: {diag.ActiveSchemeName} | Alimentação: {(diag.IsOnAcPower ? "CA" : "Bateria")}\n" +
            $"CPMinCores atual: {diag.CpMinCoresAc?.ToString() ?? "N/D"}% -> Proposta: 100% (CA)\n" +
            $"CPMaxCores atual: {diag.CpMaxCoresAc?.ToString() ?? "N/D"}%\n\n" +
            "Escrita via PowrProf.dll com snapshot SHA-256 antes da escrita e readback independente. Somente em CA.",
            "Confirmar CPMinCores=100% (CA)",
            () =>
            {
                bool conflict = _lastFrame?.ConflictingOptimizers.Count > 0;
                var outcome = _actionExecutor.ExecuteCoreParkingProfile(100, explicitUserConfirmed: true, hasConflictingOptimizers: conflict);
                _cachedPowerDiag = _powerPlans.InspectDiagnostics(conflict, _cachedIntegrity.IsHealthy);
                RefreshCpuParkingView(_lastFrame);
                RecordActionOutcomeUi(outcome);
                return Task.CompletedTask;
            });
    }

    [RelayCommand]
    private void RequestInstallSelectedDriverOffer()
    {
        var offer = SelectedDetailRow?.Tag as DriverUpdateOffer ?? (_cachedDrivers?.WuaOffers.Count > 0 ? _cachedDrivers.WuaOffers[0] : null);
        if (offer is null)
        {
            OpenInfoModal("Nenhuma Oferta WUA Selecionada (DR03)", "Drivers",
                "Clique em 'Consultar ofertas WUA' primeiro e selecione uma oferta individual da tabela.");
            return;
        }

        OpenConfirmModal(
            $"Revisão Individual de Driver WUA — {offer.Title}",
            "R2 • Gate Ignite40Contracts.CanInstallDriver",
            $"Oferta: {offer.Title}\nHardware ID: {offer.HardwareId}\nModelo: {offer.DriverModel}\nOrigem: {offer.SourceName}\n\n" +
            "A instalação individual via WUA IUpdateDownloader/IUpdateInstaller só prossegue quando TODOS os portões de segurança " +
            "(EULA, assinatura, identidade exata, política aprovada, sem jogo/live, sem firmware/boot-critical/lote) forem satisfeitos.",
            "Aceitar EULA e verificar instalação",
            async () =>
            {
                // M-09 fix: inspect actual IsRunning state on live apps (never .Count == 0!) and real PnP presence
                bool noGameLive = !(_lastFrame?.DetectedLiveApps.Any(a => a.IsRunning) ?? false);
                bool devicePresent = _cachedDrivers?.AllPresentDevices.Any(d =>
                    !string.IsNullOrWhiteSpace(offer.HardwareId) && offer.HardwareId != "N/D" &&
                    d.HardwareId.Contains(offer.HardwareId, StringComparison.OrdinalIgnoreCase)) ?? false;
                var ev = new DriverInstallEvidence(
                    Present: devicePresent,
                    OfferExact: offer.IsVerifiedMatch && !string.IsNullOrWhiteSpace(offer.HardwareId) && offer.HardwareId != "N/D",
                    Policy: false,
                    Signed: false,
                    Homologated: false,
                    Consent: true,
                    Journal: _cachedIntegrity.IsHealthy,
                    NoGameLive: noGameLive,
                    OneItem: true);
                var res = await _drivers.DownloadAndInstallSelectedOfferAsync(offer, ev, DriverPolicyConfig.DefaultFailClosed, userAcceptedEula: true);
                HasLastActionBanner = true;
                LastActionBadgeText = res.State.ToString();
                LastActionSummaryText = res.Summary;
                OpenInfoModal("Resultado da Instalação de Driver (DR03)", res.State.ToString(), res.Summary);
            });
    }

    private void SaveIgnite40PreferencesQuiet()
    {
        CurrentSettings = (CurrentSettings with
        {
            BackgroundAgentEnabled = BackgroundAgentEnabled,
            StartWithWindows = StartWithWindows,
            MinimizeToTrayOnClose = MinimizeToTrayOnClose,
            ReapplyApprovedProfilesOnLogon = ReapplyApprovedProfilesOnLogon,
            HudClickThrough = HudClickThrough,
            SplashAnimationEnabled = SplashAnimationEnabled,
            AutoCheckAppUpdates = AutoCheckAppUpdates
        }).Normalized();
        try { _settingsStore.Save(CurrentSettings); } catch { /* ignore */ }
    }

    private static string? SafeUnprotectObsSecret(string protectedB64)
    {
        try { return AdvancedDiagnosticsService.UnprotectUserSecretBase64(protectedB64); }
        catch { return null; }
    }

    private static List<double> ExtractIntervalsFromCsv(string csv)
    {
        var list = new List<double>();
        string[] lines = csv.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2) return list;
        string[] headers = lines[0].Split(',').Select(h => h.Trim()).ToArray();
        int idx = Array.FindIndex(headers, h =>
            h.Equals("MsBetweenPresents", StringComparison.OrdinalIgnoreCase) ||
            h.Equals("FrameTime", StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return list;
        for (int i = 1; i < lines.Length; i++)
        {
            string[] cols = lines[i].Split(',');
            if (idx < cols.Length &&
                double.TryParse(cols[idx], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double ms) &&
                double.IsFinite(ms) && ms > 0)
            {
                list.Add(ms);
            }
        }
        return list;
    }
}
