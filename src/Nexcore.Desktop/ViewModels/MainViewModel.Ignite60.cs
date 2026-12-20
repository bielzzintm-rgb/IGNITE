using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexcore.Core.Catalog;
using Nexcore.Core.Contracts;
using Nexcore.Core.Operations;
using Nexcore.Recovery;
using Nexcore.Windows.Services;

namespace Nexcore.Desktop.ViewModels;

public sealed partial class FullServiceRowVm : ObservableObject
{
    private readonly Action<string, bool> _onToggled;
    public FullWindowsServiceRow Item { get; }

    [ObservableProperty] private bool _isSelected;

    public string ServiceName => Item.ServiceName;
    public string SimpleLabel => Item.SimpleLabel;
    public string CurrentStartLabel => Item.CurrentStartLabel;
    public string RuntimeStatusLabel => Item.RuntimeStatusLabel;
    public string ProposedActionLabel => Item.ProposedActionLabel;
    public string BucketLabel => Item.BucketLabel;
    public string SimplePurpose => Item.SimplePurpose;
    public string EligibilityReason => Item.EligibilityReason;
    public string RiskLabel => Item.RiskLabel;
    public string TechnicalDetails => Item.TechnicalDetails;
    public bool CanToggle => Item.IsSelectable;
    public ServiceInventoryBucket Bucket => Item.Bucket;

    public FullServiceRowVm(FullWindowsServiceRow item, bool initialSelected, Action<string, bool> onToggled)
    {
        Item = item;
        _isSelected = initialSelected && item.IsSelectable;
        _onToggled = onToggled;
    }

    partial void OnIsSelectedChanged(bool value)
    {
        if (!CanToggle && value)
        {
            IsSelected = false;
            return;
        }
        _onToggled(ServiceName, value);
    }

    public void SetSelectedQuiet(bool value)
    {
#pragma warning disable MVVMTK0034
        bool target = value && CanToggle;
        if (_isSelected == target) return;
        _isSelected = target;
        OnPropertyChanged(nameof(IsSelected));
#pragma warning restore MVVMTK0034
    }
}

public sealed partial class MainViewModel
{
    private PlainLanguageAndHintsCatalog _plainCatalog = null!;
    private SystemEnergyAndHostService _systemEnergy60 = null!;

    // Responsive Viewport Breakpoints aligned with Ignite60Contracts (1200 / 960 DIP, AC226–AC227)
    [ObservableProperty] private string _viewportMode = "expanded";
    [ObservableProperty] private bool _isCompactSidebar;
    [ObservableProperty] private bool _isExpandedSidebar = true;
    [ObservableProperty] private bool _isStackedViewport;
    [ObservableProperty] private bool _isBreadcrumbVisible = true;
    [ObservableProperty] private GridLength _sidebarColumnWidth = new(222);

    // Cached user HKCU privacy/telemetry/ads toggles (6.0.3)
    private IReadOnlyList<UserPrivacyToggleState>? _cachedUserPrivacyToggles;

    // Debloat 6.0 Full Windows Services Inventory (AC213–AC221) — UI-thread owned selection sets
    private volatile FullServicesInventorySnapshot? _fullServicesSnapshot;
    private readonly HashSet<string> _selectedFullServiceIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _manualExcludedFullServiceIds = new(StringComparer.OrdinalIgnoreCase);
    [ObservableProperty] private string _fullServicesSearchText = string.Empty;
    [ObservableProperty] private string _activeServiceFilterBucket = "all";
    [ObservableProperty] private int _fullServicesTotalCount;
    [ObservableProperty] private int _fullServicesSelectableCount;
    [ObservableProperty] private int _fullServicesAlreadyAdjustedCount;
    [ObservableProperty] private int _fullServicesProtectedCount;
    [ObservableProperty] private int _fullServicesSelectedCount;
    [ObservableProperty] private string _fullServicesSelectionSummary = "Nenhum serviço selecionado • nenhuma alteração aplicada.";
    public ObservableCollection<FullServiceRowVm> FilteredFullServices { get; } = [];

    // CPU 6.0 Factory Boost SKU & Quick CPU Reference Plan Comparator (AC230–AC234)
    [ObservableProperty] private string _cpuBaseSpecText = "N/D";
    [ObservableProperty] private string _cpuBaseSpecSubText = "Especificação oficial";
    [ObservableProperty] private string _cpuFactoryBoostText = "N/D";
    [ObservableProperty] private string _cpuFactoryBoostSubText = "Limite anunciado, não garantido";
    [ObservableProperty] private string _cpuBoostDiagnosticBanner = "Clique em 'Comparar plano' para analisar o modo turbo de fábrica e comparar com outro plano do Windows (ex.: Quick CPU).";
    public ObservableCollection<WindowsPowerSchemeOption> WindowsPowerSchemes { get; } = [];
    [ObservableProperty] private WindowsPowerSchemeOption? _selectedReferencePowerScheme;
    public ObservableCollection<PowerPlanComparisonRow> PowerPlanComparisonRows { get; } = [];

    // Drivers 6.0 Independent Catalog Default (Zero WUA Fallback, AC239–AC243, DR6-01..08)
    [ObservableProperty] private string _driverCatalogStatusTitle = "Servidor independente de drivers pronto";
    [ObservableProperty] private string _driverCatalogStatusSubtitle = "Clique em 'Verificar servidor' para consultar atualizações oficiais assinadas, sem depender do Windows Update.";
    [ObservableProperty] private string _driverWuaProofLabel = "Consultas automáticas ao Windows Update: 0";
    private IndependentDriverScanResult? _lastVerifiedDriverScan;

    // Sistema 6.0: Hibernation (R2) + SvcHost Read-Only Diagnostic (AC235–AC238)
    [ObservableProperty] private bool _isSystemEnergy60Visible;
    [ObservableProperty] private string _hibernateStatusText = "Status: a verificar";
    [ObservableProperty] private string _hibernateWarningText = "Desativar a hibernação pode liberar espaço em disco, mas desativa a hibernação, a inicialização rápida e a proteção de suspensão híbrida. Não é otimização de FPS.";
    [ObservableProperty] private string _hibernateTechDetailsText = string.Empty;
    [ObservableProperty] private string _hibernateActionLabel = "Revisar opção";
    [ObservableProperty] private bool _isHibernateDetailsExpanded;
    private volatile HibernationDiagnosticSnapshot? _lastHibernateSnapshot;

    [ObservableProperty] private string _svcHostModeText = "Diagnóstico — somente leitura";
    [ObservableProperty] private string _svcHostSimpleExplanationText = "O Windows separa serviços para melhorar isolamento e confiabilidade. Reduzir o número de processos não garante melhoria de desempenho.";
    [ObservableProperty] private string _svcHostTechDetailsText = string.Empty;
    [ObservableProperty] private bool _isSvcHostDetailsExpanded;

    private void InitializeIgnite60Services(
        PlainLanguageAndHintsCatalog plainCatalog,
        SystemEnergyAndHostService systemEnergy60)
    {
        _plainCatalog = plainCatalog;
        _systemEnergy60 = systemEnergy60;
    }

    public void UpdateViewportWidth(double widthDip)
    {
        if (!double.IsFinite(widthDip) || widthDip <= 0) return;
        string mode = Ignite60Contracts.ResolveViewportMode(widthDip);
        ViewportMode = mode;

        // P2-3 fix: align breakpoints with Ignite60Contracts (1200 expanded / 960 compact / <960 stacked)
        bool compact = mode != "expanded";
        bool stacked = mode == "stacked";
        IsStackedViewport = stacked;
        IsBreadcrumbVisible = !stacked;
        if (IsCompactSidebar != compact)
        {
            IsCompactSidebar = compact;
            IsExpandedSidebar = !compact;
            SidebarColumnWidth = compact ? new GridLength(68) : new GridLength(222);
        }
    }

    partial void OnFullServicesSearchTextChanged(string value) => RebuildFilteredFullServices();

    [RelayCommand]
    private void SetServiceFilterBucket(string bucket)
    {
        ActiveServiceFilterBucket = string.IsNullOrWhiteSpace(bucket) ? "all" : bucket.Trim().ToLowerInvariant();
        RebuildFilteredFullServices();
    }

    [RelayCommand]
    private async Task InspectFullServicesInventoryAsync()
    {
        await _orchestrator.RunAsync(
            "debloat.services.inventory60",
            "Analisar todos os serviços do Windows",
            "services_full_inventory",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Verificando todos os serviços reais instalados neste computador…", 45, 1, 2, 0);
                var snap = _optionalServices.InspectFullServicesInventory(_plainCatalog);
                var models = snap.Services.Select(ToContractModel).ToList();

                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    if (_disposed) return;
                    ApplyFullServicesSnapshotOnUi(snap);
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);

                string summary = $"{snap.TotalCount} serviços analisados ({snap.SelectableCount} disponíveis para marcar, {snap.AlreadyAdjustedCount} já otimizados, {snap.ProtectedCount} protegidos).";
                return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed, summary, snap.TotalCount, snap.TotalCount, snap.TotalCount, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    private void ApplyFullServicesSnapshotOnUi(FullServicesInventorySnapshot snap)
    {
        _fullServicesSnapshot = snap;
        var models = snap.Services.Select(ToContractModel).ToList();
        var reconciled = Ignite60Contracts.ComputeServiceSelection(
            models,
            previous: _selectedFullServiceIds,
            excluded: _manualExcludedFullServiceIds,
            selectAll: false);

        _selectedFullServiceIds.Clear();
        foreach (string id in reconciled) _selectedFullServiceIds.Add(id);

        FullServicesTotalCount = snap.TotalCount;
        FullServicesSelectableCount = snap.SelectableCount;
        FullServicesAlreadyAdjustedCount = snap.AlreadyAdjustedCount;
        FullServicesProtectedCount = snap.ProtectedCount;
        RebuildFilteredFullServices();
    }

    /// <summary>
    /// 1-click "Pré-debloat Recomendado": safely scans and pre-selects unused optional Windows services,
    /// eligible third-party user startup entries, and safe temporary junk files without auto-executing.
    /// Never touches Defender, Windows Update, Firewall, Audio, Network, Anti-cheat, or personal files.
    /// </summary>
    [RelayCommand]
    private async Task ApplyRecommendedPreDebloatPresetAsync()
    {
        await _orchestrator.RunAsync(
            "debloat.preset.recommended",
            "Preparar Pré-debloat Recomendado",
            "debloat_pre_preset",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Verificando serviços opcionais, privacidade/anúncios, Copilot/apps pré-instalados, inicialização e temporários…", 45, 1, 2, 0);
                var svcSnap = _optionalServices.InspectFullServicesInventory(_plainCatalog);
                var privacyStates = _privacyRegistry.InspectUserPrivacyToggles();
                var appsList = _apps.GetInstalledApplications();
                var tempScan = _storageCleanup.ScanEligibleTempFiles();
                var startupList = _startup.GetStartupItems();

                int selectedSvcCount = 0;
                int selectedPrivacyCount = 0;
                int selectedAppsCount = 0;
                int selectedOtherCount = 0;
                double tempMb = tempScan.TotalEligibleBytes / (1024.0 * 1024.0);

                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    if (_disposed) return;
                    _cachedUserPrivacyToggles = privacyStates;
                    _cachedApps = appsList;
                    _cachedTempScan = tempScan;
                    _cachedStartup = startupList;

                    // 1. Apply full services snapshot and auto-select all safe selectable optional services (respecting manual exclusions)
                    ApplyFullServicesSnapshotOnUi(svcSnap);
                    var models = svcSnap.Services.Select(ToContractModel).ToList();
                    var nextSvc = Ignite60Contracts.ComputeServiceSelection(
                        models,
                        previous: _selectedFullServiceIds,
                        excluded: _manualExcludedFullServiceIds,
                        selectAll: true);
                    _selectedFullServiceIds.Clear();
                    foreach (string id in nextSvc) _selectedFullServiceIds.Add(id);
                    ActiveServiceFilterBucket = "selectable";
                    RebuildFilteredFullServices();
                    selectedSvcCount = _selectedFullServiceIds.Count;

                    // 2. Pre-select safe HKCU privacy/ads/Bing/Copilot toggles + safe bloat apps (Copilot/Clipchamp/Bing/Solitaire) + temp files + HKCU startup
                    var recommendedAppIds = new HashSet<string>(
                        appsList.Where(AppInventoryService.IsSafeRecommendedBloatApp).Select(a => $"app:{a.IdentityKey}"),
                        StringComparer.OrdinalIgnoreCase);

                    SelectedDebloatPreset = "Personalizado";
                    RebuildDebloatChecklistRows();
                    foreach (var row in DebloatChecklistRows)
                    {
                        if (!row.CanToggle || _debloatManualExclusions.Contains(row.Id))
                            continue;
                        bool isPrivacy = row.Id.StartsWith("privacy.hkcu:", StringComparison.OrdinalIgnoreCase);
                        bool isRecommendedBloatApp = recommendedAppIds.Contains(row.Id);
                        bool isTempOrStartup =
                            row.Id.Equals("storage:temp.eligible", StringComparison.OrdinalIgnoreCase)
                            || (row.GroupName.Contains("Inicialização", StringComparison.OrdinalIgnoreCase)
                                && row.Item.Scope.Contains("HKCU", StringComparison.OrdinalIgnoreCase));

                        if (isPrivacy || isRecommendedBloatApp || isTempOrStartup)
                        {
                            _debloatSelectedIds.Add(row.Id);
                            row.SetCheckedSilently(true, false);
                            if (isPrivacy) selectedPrivacyCount++;
                            else if (isRecommendedBloatApp) selectedAppsCount++;
                            else selectedOtherCount++;
                        }
                    }
                    UpdateDebloatCounters();
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);

                string summary = $"Pré-debloat marcado: {selectedSvcCount} serviço(s), {selectedPrivacyCount} ajuste(s) de privacidade/anúncios, {selectedAppsCount} app(s) inútil(is) e {selectedOtherCount} limpeza/inicialização ({tempMb:F1} MB). Revise e clique em 'Revisar e aplicar'.";
                await (Application.Current?.Dispatcher.InvokeAsync(() => ShowToast(summary)).Task ?? Task.CompletedTask).ConfigureAwait(false);
                return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed, summary, 2, 2, 2, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    [RelayCommand]
    private void SelectAllVisibleEligibleServices()
    {
        var snap = _fullServicesSnapshot;
        if (snap is null) return;
        var models = snap.Services.Select(ToContractModel).ToList();
        var visibleIds = FilteredFullServices.Select(r => r.ServiceName).ToList();

        // Respect manual exclusions unless user explicitly re-clicks individual box (AC216)
        var next = Ignite60Contracts.ComputeServiceSelection(
            models,
            previous: _selectedFullServiceIds,
            excluded: _manualExcludedFullServiceIds,
            selectAll: true,
            visible: visibleIds);

        _selectedFullServiceIds.Clear();
        foreach (string id in next) _selectedFullServiceIds.Add(id);

        foreach (var row in FilteredFullServices)
        {
            row.SetSelectedQuiet(_selectedFullServiceIds.Contains(row.ServiceName));
        }
        UpdateFullServicesSelectionSummary();
    }

    [RelayCommand]
    private void ClearFullServiceSelection()
    {
        _selectedFullServiceIds.Clear();
        foreach (var row in FilteredFullServices)
            row.SetSelectedQuiet(false);
        UpdateFullServicesSelectionSummary();
    }

    [RelayCommand]
    private void ReviewSelectedFullServices()
    {
        var snapAtPreview = _fullServicesSnapshot;
        if (snapAtPreview is null)
        {
            ShowToast("Clique em 'Analisar serviços' primeiro para verificar este computador.");
            return;
        }

        long frozenGen = snapAtPreview.InventoryGeneration;
        var chosen = snapAtPreview.Services
            .Where(s => s.IsSelectable && _selectedFullServiceIds.Contains(s.ServiceName))
            .ToList();
        var frozenSelectedIds = new HashSet<string>(chosen.Select(c => c.ServiceName), StringComparer.OrdinalIgnoreCase);

        if (chosen.Count == 0)
        {
            OpenInfoModal("Nenhum serviço selecionável marcado", _plainCatalog.FormatRiskLabel("R0"),
                $"Foram analisados {snapAtPreview.TotalCount} serviços reais neste Windows: " +
                $"{snapAtPreview.SelectableCount} selecionável(is), {snapAtPreview.AlreadyAdjustedCount} já ajustados e {snapAtPreview.ProtectedCount} protegidos.\n\n" +
                "Serviços essenciais ficam sempre protegidos e serviços já desativados nunca são alterados para Manual.");
            return;
        }

        bool hasR2Disable = chosen.Any(c => c.ProposedStartType == OptionalServicesDebloatService.ServiceDisabled);
        string riskBadge = hasR2Disable
            ? $"{_plainCatalog.FormatRiskLabel("R2")} (reversível)"
            : _plainCatalog.FormatRiskLabel("R1");
        string listPreview = string.Join("\n", chosen.Select(c =>
            $"• {c.SimpleLabel}: {c.CurrentStartLabel} → {c.ProposedActionLabel} ({c.RiskLabel})\n  {c.SimplePurpose}"));

        OpenConfirmModal(
            $"Revisar e aplicar ({chosen.Count} serviço(s))",
            riskBadge,
            "Nenhuma mudança foi feita ainda. Será criada uma cópia das configurações anteriores antes de alterar cada item:\n\n" +
            listPreview +
            (hasR2Disable ? "\n\nAtenção: itens marcados para Desativar exigem sua confirmação explícita de mudança importante." : "") +
            "\n\nA configuração anterior poderá ser restaurada em 'Restaurar alterações' sem sobrescrever mudanças feitas fora do IGNITE.",
            hasR2Disable ? "Confirmar mudança importante e aplicar" : "Confirmar e aplicar",
            async () =>
            {
                if (_fullServicesSnapshot?.InventoryGeneration != frozenGen)
                {
                    OpenInfoModal("Lista atualizada — revisão invalidada", "Segurança",
                        "A lista de serviços mudou desde a prévia. Revise novamente antes de aplicar.");
                    return;
                }

                // P1-3 & P1-4 fix: validate frozen generation + Ignite60Contracts.CanApplyServiceMutation + HasAnyConflict inside worker,
                // persist curated.DisplayName (prevents snapshot SHA-256 mismatch), and refresh AFTER RunAsync completes!
                await _orchestrator.RunAsync(
                    hasR2Disable ? "service.optional.native.disable" : "service.optional.native.manual",
                    $"Aplicar ajustes em {chosen.Count} serviço(s)",
                    "services_apply_60",
                    isHeavyOperation: true,
                    canCancelSafely: false,
                    async ctx =>
                    {
                        int ok = 0, idx = 0;
                        var errors = new List<string>();
                        foreach (var item in chosen)
                        {
                            idx++;
                            ctx.Report(OperationStage.Executing, $"Revalidando e aplicando {item.SimpleLabel} ({idx}/{chosen.Count})…", 100.0 * idx / chosen.Count, idx, chosen.Count, ok);

                            long observedGen = _fullServicesSnapshot?.InventoryGeneration ?? -1;
                            if (observedGen != frozenGen)
                            {
                                errors.Add($"{item.SimpleLabel}: lista de serviços mudou durante a operação; aplicação interrompida por segurança.");
                                break;
                            }

                            var conflicts = _maintenanceQueue.InspectConflicts();
                            var curated = OptionalServicesDebloatService.ConservativeAllowlist
                                .FirstOrDefault(c => string.Equals(c.ServiceName, item.ServiceName, StringComparison.OrdinalIgnoreCase));
                            if (curated is null || conflicts.HasAnyConflict)
                            {
                                errors.Add($"{item.SimpleLabel}: bloqueado por política ou conflito ativo (jogo/live/manutenção).");
                                continue;
                            }

                            var liveEval = OptionalServicesDebloatService.EvaluateSingleServiceEligibility(curated, _optionalServices.PolicyCatalog);
                            if (!liveEval.Eligible)
                            {
                                errors.Add($"{item.SimpleLabel}: {liveEval.Reason}");
                                continue;
                            }

                            var liveContract = new ServiceContractModel(
                                Id: item.ServiceName,
                                Start: liveEval.StartType == OptionalServicesDebloatService.ServiceAutoStart ? "Automatic"
                                    : liveEval.StartType == OptionalServicesDebloatService.ServiceDemandStart ? "Manual" : "Disabled",
                                Desired: curated.ProposedStartType == OptionalServicesDebloatService.ServiceDisabled ? "Disabled" : "Manual",
                                Native: true, Known: true, Allowed: true, Homologated: true,
                                DependencySafe: liveEval.ActiveDependents == 0, FeatureUnused: true, PolicyOk: true, Active: false);

                            if (!Ignite60Contracts.CanApplyServiceMutation(
                                liveContract, frozenSelectedIds, consent: true,
                                planGeneration: frozenGen, observedGeneration: observedGen, r2Consent: hasR2Disable))
                            {
                                errors.Add($"{item.SimpleLabel}: bloqueado pelas regras de segurança.");
                                continue;
                            }

                            var snap = ServiceDebloatSnapshotRecord.Create(
                                item.ServiceName, curated.DisplayName, liveEval.StartType, liveEval.DelayedAutoStart,
                                curated.ProposedStartType, false, Environment.OSVersion.Version.ToString(), "Applying");
                            _journal.UpsertServiceDebloatSnapshot(snap);

                            if (OptionalServicesDebloatService.ChangeServiceStartTypeNative(item.ServiceName, curated.ProposedStartType, false, out string err))
                            {
                                bool rb = OptionalServicesDebloatService.TryReadServiceConfig(item.ServiceName, out int post, out bool postDelayed, out _)
                                    && post == curated.ProposedStartType && !postDelayed;
                                _journal.UpsertServiceDebloatSnapshot(ServiceDebloatSnapshotRecord.Create(
                                    item.ServiceName, curated.DisplayName, liveEval.StartType, liveEval.DelayedAutoStart,
                                    curated.ProposedStartType, false, snap.OsBuild, rb ? "Verified" : "Partial"));
                                if (rb) ok++;
                            }
                            else
                            {
                                _journal.UpsertServiceDebloatSnapshot(ServiceDebloatSnapshotRecord.Create(
                                    item.ServiceName, curated.DisplayName, liveEval.StartType, liveEval.DelayedAutoStart,
                                    curated.ProposedStartType, false, snap.OsBuild, "Failed"));
                                errors.Add($"{item.SimpleLabel}: {err}");
                            }
                        }

                        string msg = ok == chosen.Count
                            ? $"{ok}/{chosen.Count} serviço(s) ajustado(s) e confirmado(s) no Windows."
                            : $"{ok}/{chosen.Count} confirmado(s). {(errors.Count > 0 ? errors[0] : "")}";
                        await (Application.Current?.Dispatcher.InvokeAsync(() => ShowToast(msg)).Task ?? Task.CompletedTask);
                        var st = ok == chosen.Count ? OperationStage.Completed : ok > 0 ? OperationStage.Partial : OperationStage.Blocked;
                        return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, st, msg, chosen.Count, ok, chosen.Count, TimeSpan.Zero, TimeSpan.Zero);
                    });

                // P1-3 fix: refresh inventory AFTER heavy apply finishes (zero nested RunAsync suppression!)
                await InspectFullServicesInventoryAsync();
            });
    }

    private void OnFullServiceRowToggled(string serviceName, bool isChecked)
    {
        var snap = _fullServicesSnapshot;
        if (snap is null) return;
        var models = snap.Services.Select(ToContractModel).ToList();
        var next = Ignite60Contracts.ToggleServiceSelection(models, _selectedFullServiceIds, serviceName, isChecked);

        _selectedFullServiceIds.Clear();
        foreach (string id in next) _selectedFullServiceIds.Add(id);

        if (isChecked) _manualExcludedFullServiceIds.Remove(serviceName);
        else _manualExcludedFullServiceIds.Add(serviceName);

        UpdateFullServicesSelectionSummary();
    }

    private void RebuildFilteredFullServices()
    {
        FilteredFullServices.Clear();
        var snap = _fullServicesSnapshot;
        if (snap is null)
        {
            UpdateFullServicesSelectionSummary();
            return;
        }

        string q = (FullServicesSearchText ?? "").Trim();
        IEnumerable<FullWindowsServiceRow> items = snap.Services;

        items = ActiveServiceFilterBucket switch
        {
            "selectable" => items.Where(s => s.Bucket == ServiceInventoryBucket.Selectable),
            "already" => items.Where(s => s.Bucket == ServiceInventoryBucket.AlreadyAdjusted),
            "protected" => items.Where(s => s.Bucket == ServiceInventoryBucket.Protected),
            "inuse" => items.Where(s => s.Bucket == ServiceInventoryBucket.InUse),
            _ => items
        };

        if (!string.IsNullOrWhiteSpace(q))
        {
            items = items.Where(s =>
                s.SimpleLabel.Contains(q, StringComparison.OrdinalIgnoreCase)
                || s.ServiceName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || s.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || s.SimplePurpose.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var s in items)
        {
            FilteredFullServices.Add(new FullServiceRowVm(s, _selectedFullServiceIds.Contains(s.ServiceName), OnFullServiceRowToggled));
        }
        UpdateFullServicesSelectionSummary();
    }

    private void UpdateFullServicesSelectionSummary()
    {
        FullServicesSelectedCount = _selectedFullServiceIds.Count;
        FullServicesSelectionSummary = FullServicesSelectedCount == 0
            ? $"Nenhum serviço selecionado • {FullServicesSelectableCount} elegível(is) de {FullServicesTotalCount} analisados."
            : $"{FullServicesSelectedCount} serviço(s) selecionado(s) • nenhuma alteração feita até você confirmar.";
    }

    private static ServiceContractModel ToContractModel(FullWindowsServiceRow r) =>
        new(
            Id: r.ServiceName,
            Start: r.CurrentStartType switch
            {
                OptionalServicesDebloatService.ServiceAutoStart => "Automatic",
                OptionalServicesDebloatService.ServiceDemandStart => "Manual",
                OptionalServicesDebloatService.ServiceDisabled => "Disabled",
                _ => "Unknown"
            },
            Desired: r.ProposedStartType switch
            {
                OptionalServicesDebloatService.ServiceDemandStart => "Manual",
                OptionalServicesDebloatService.ServiceDisabled => "Disabled",
                _ => "Keep"
            },
            Native: r.IsNativeSystem32,
            Known: r.CurrentStartType >= 0,
            Allowed: r.Bucket != ServiceInventoryBucket.Protected,
            Homologated: r.IsSelectable,
            DependencySafe: r.ActiveDependentCount == 0,
            FeatureUnused: true,
            PolicyOk: true,
            Active: r.IsRunning);

    // -------------------------------------------------------------------------
    // CPU 6.0: Factory Base/Boost SKU + Quick CPU Reference Plan Comparator (P1-2 async off UI!)
    // -------------------------------------------------------------------------
    private async Task RefreshCpuBoost60SpecsAndPlansAsync()
    {
        Guid? prevRef = SelectedReferencePowerScheme?.SchemeGuid;
        var computed = await Task.Run(() =>
        {
            string cpuName = _inventory.GetInventory().CpuName;
            var spec = NativeCpuBoostService.ResolveOfficialCpuFactorySpec(cpuName);
            var schemes = _cpuBoost.EnumerateAllPowerSchemes();
            var picked = schemes.FirstOrDefault(s => s.SchemeGuid == prevRef)
                ?? schemes.FirstOrDefault(s => s.FriendlyName.Contains("Quick CPU", StringComparison.OrdinalIgnoreCase))
                ?? schemes.FirstOrDefault(s => !s.IsActive)
                ?? (schemes.Count > 0 ? schemes[0] : null);
            var report = _cpuBoost.CompareActiveWithReferencePlan(picked?.SchemeGuid, cpuName);
            return (spec, schemes, picked, report);
        }).ConfigureAwait(false);

        await (Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            if (_disposed) return;
            CpuBaseSpecText = computed.spec.BaseGhz.HasValue ? $"{computed.spec.BaseGhz.Value:F2} GHz" : "Não catalogado";
            CpuBaseSpecSubText = computed.spec.SourceLabel;
            CpuFactoryBoostText = computed.spec.FactoryMaxBoostGhz.HasValue ? $"até {computed.spec.FactoryMaxBoostGhz.Value:F2} GHz" : "Não catalogado";
            CpuFactoryBoostSubText = "Limite anunciado de fábrica, não garantido";

            WindowsPowerSchemes.Clear();
            foreach (var s in computed.schemes) WindowsPowerSchemes.Add(s);
            SelectedReferencePowerScheme = computed.picked;

            CpuBoostDiagnosticBanner = computed.report.BoostDiagnosticSummary;
            PowerPlanComparisonRows.Clear();
            foreach (var row in computed.report.Rows) PowerPlanComparisonRows.Add(row);
        }).Task ?? Task.CompletedTask).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task CompareActiveWithReferencePowerPlanAsync()
    {
        Guid? refGuid = SelectedReferencePowerScheme?.SchemeGuid;
        await _orchestrator.RunAsync(
            "power.profile.compare",
            "Comparar planos de energia",
            "cpu_plan_compare",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Lendo plano ativo e plano de referência (Na tomada / Na bateria)…", 50, 1, 2, 0);
                string cpuName = _inventory.GetInventory().CpuName;
                var report = _cpuBoost.CompareActiveWithReferencePlan(refGuid, cpuName);
                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    if (_disposed) return;
                    CpuBoostDiagnosticBanner = report.BoostDiagnosticSummary;
                    PowerPlanComparisonRows.Clear();
                    foreach (var row in report.Rows) PowerPlanComparisonRows.Add(row);
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);
                return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    $"Comparado '{report.ActivePlanName}' vs '{report.ReferencePlanName}'.", 2, 2, 2, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    // -------------------------------------------------------------------------
    // Drivers 6.0: Default Independent Catalog Scan (ZERO WUA Calls!)
    // -------------------------------------------------------------------------
    [RelayCommand]
    private async Task RunDefaultIndependentDriverScanAsync()
    {
        await _orchestrator.RunAsync(
            "drivers.sources.inspect",
            "Verificar catálogo independente de drivers",
            "driver_independent_scan",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Verificando dispositivos locais e catálogo independente assinado…", 50, 1, 2, 0);
                _cachedDrivers ??= _drivers.InspectOffline();
                int osBuild = _inventory.GetInventory().OsBuild;
                var scan = await _driverSources.RunDefaultIndependentScanAsync(
                    _cachedDrivers.AllPresentDevices, osBuild, "win-x64", ctx.CancellationToken).ConfigureAwait(false);
                var srcs = _driverSources.InspectSources();

                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    if (_disposed) return;
                    if (scan.ProviderUsed == "ignite_catalog")
                    {
                        _lastVerifiedDriverScan = scan;
                    }
                    else if (scan.ProviderUsed == "blocked"
                        && _lastVerifiedDriverScan is not null
                        && scan.SimpleStatusSubtitle.Contains("Sequência monotônica", StringComparison.OrdinalIgnoreCase))
                    {
                        // Already verified the latest signed catalog revision in this session
                        scan = _lastVerifiedDriverScan with
                        {
                            SimpleStatusTitle = "Servidor de drivers atualizado e verificado",
                            SimpleStatusSubtitle = $"Você já está na versão mais recente do catálogo oficial ({_lastVerifiedDriverScan.PresentDevicesCount} dispositivos verificados • 0 consultas ao Windows Update)."
                        };
                    }
                    DriverCatalogStatusTitle = scan.SimpleStatusTitle;
                    DriverCatalogStatusSubtitle = scan.SimpleStatusSubtitle;
                    DriverWuaProofLabel = $"Consultas automáticas ao Windows Update: {scan.WuaInvocationsDuringScan} • Dispositivos analisados: {scan.PresentDevicesCount} ({scan.MissingDriversCount} sem driver)";
                    DriverSourcesList.Clear();
                    foreach (var s in srcs) DriverSourcesList.Add(s);
                    if (CurrentScreenId is "F19" or "DR02") RefreshCurrentScreenView(rebuildRows: true);
                    ShowToast(scan.SimpleStatusTitle);
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);

                return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    $"{scan.SimpleStatusTitle} ({scan.PresentDevicesCount} dispositivos locais; 0 consultas automáticas ao Windows Update).", 2, 2, 2, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    // -------------------------------------------------------------------------
    // Sistema 6.0: Hibernation (R2) + SvcHost Read-Only Diagnostic (AC235–AC238)
    // -------------------------------------------------------------------------
    [RelayCommand]
    private async Task RefreshSystemEnergy60Async()
    {
        await _orchestrator.RunAsync(
            "system.svchost.inspect",
            "Analisar hibernação e agrupamento de serviços",
            "system_energy_60",
            isHeavyOperation: false,
            canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Analyzing, "Verificando agrupamento de serviços (somente leitura) e estado da hibernação…", 50, 1, 2, 0);
                var svchost = _systemEnergy60.InspectSvcHostGrouping();
                var hiber = _systemEnergy60.InspectHibernation();
                _lastHibernateSnapshot = hiber;

                await (Application.Current?.Dispatcher.InvokeAsync(() =>
                {
                    if (_disposed) return;
                    SvcHostModeText = $"{svchost.ObservedModeLabel} • {svchost.LiveSvcHostCount} processos ({svchost.TotalSvcHostWorkingSetMb:F0} MB)";
                    SvcHostSimpleExplanationText = svchost.SimpleExplanation;
                    SvcHostTechDetailsText = svchost.TechnicalDetails;

                    HibernateStatusText = hiber.SimpleStatusLabel;
                    HibernateWarningText = hiber.ConsequencesWarning;
                    HibernateTechDetailsText = hiber.TechnicalDetails;
                    HibernateActionLabel = hiber.IsHibernateEnabled ? "Revisar desativação (opcional)" : "Revisar reativação";
                }).Task ?? Task.CompletedTask).ConfigureAwait(false);

                return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed,
                    $"Diagnóstico concluído: {svchost.LiveSvcHostCount} processos de serviços; {hiber.SimpleStatusLabel}.", 2, 2, 2, TimeSpan.Zero, TimeSpan.Zero);
            });
    }

    [RelayCommand]
    private void ToggleSvcHostDetails() => IsSvcHostDetailsExpanded = !IsSvcHostDetailsExpanded;

    [RelayCommand]
    private void ToggleHibernateDetails() => IsHibernateDetailsExpanded = !IsHibernateDetailsExpanded;

    [RelayCommand]
    private async Task ReviewHibernateToggleR2Async()
    {
        // P1-2 fix: inspect off UI thread if snapshot not yet cached (never block UI with powercfg /a!)
        var snap = _lastHibernateSnapshot ?? await Task.Run(() => _systemEnergy60.InspectHibernation());
        _lastHibernateSnapshot = snap;
        bool willEnable = !snap.IsHibernateEnabled;

        // P2-4 fix: plain-Portuguese primary modal (technical details remain inside collapsible 'Ver detalhes')
        OpenConfirmModal(
            willEnable ? "Reativar hibernação do Windows" : "Desativar hibernação para liberar espaço",
            $"{_plainCatalog.FormatRiskLabel("R2")} (reversível)",
            $"{snap.SimpleStatusLabel}\n\n{snap.ConsequencesWarning}\n\n" +
            "O IGNITE guarda uma cópia das configurações anteriores e confirma o resultado no Windows após a execução. Para ver parâmetros técnicos, clique em 'Ver detalhes' no cartão.",
            willEnable ? "Confirmar reativação" : "Confirmar desativação",
            async () =>
            {
                await _orchestrator.RunAsync(
                    willEnable ? "system.hibernate.restore" : "system.hibernate.disable",
                    willEnable ? "Reativar hibernação" : "Desativar hibernação",
                    "hibernate_r2",
                    isHeavyOperation: true,
                    canCancelSafely: false,
                    async ctx =>
                    {
                        ctx.Report(OperationStage.Executing, "Validando pré-condições e política de hibernação…", 50, 1, 2, 0);
                        bool noGameLive = !_maintenanceQueue.InspectConflicts().GameOrLiveActive;
                        var res = _systemEnergy60.SetHibernationElevated(willEnable, explicitR2Consent: true, noGameOrLiveActive: noGameLive, homologatedOverride: false);
                        await (Application.Current?.Dispatcher.InvokeAsync(() =>
                        {
                            OpenInfoModal("Resultado — Hibernação", res.Succeeded ? "Confirmado" : "Bloqueado por segurança", res.Summary);
                        }).Task ?? Task.CompletedTask).ConfigureAwait(false);
                        return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, res.Succeeded ? OperationStage.Completed : OperationStage.Blocked, res.Summary, 2, res.Succeeded ? 2 : 0, 2, TimeSpan.Zero, TimeSpan.Zero);
                    });

                // P1-3 fix: refresh state AFTER heavy operation finishes (zero nested RunAsync!)
                await RefreshSystemEnergy60Async();
            });
    }
}
