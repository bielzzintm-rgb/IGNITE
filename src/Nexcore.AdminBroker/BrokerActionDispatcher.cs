using Nexcore.Core.Catalog;
using Nexcore.Core.Contracts;
using Nexcore.Hardware.Providers;
using Nexcore.Recovery;
using Nexcore.Windows.Services;

namespace Nexcore.AdminBroker;

/// <summary>
/// Real typed allowlisted execution dispatcher for Ignite.AdminBroker (IGNITE 4.0 P0, AC19, AC78).
/// Replaces the 3.1 hardcoded BLOCKED_UNHOMOLOGATED stub with genuine typed handlers,
/// strict consent/policy verification, journal-before-write, and independent post-write readback.
/// Still fails closed on missing explicit consent or unhomologated R2 hardware/driver/update policies.
/// </summary>
public sealed class BrokerActionDispatcher
{
    private readonly PowerPlanService _powerPlans;
    private readonly StartupInventoryService _startup;
    private readonly StorageCleanupService _storage;
    private readonly WorkloadRulesService _workload;
    private readonly RecoveryJournalStore _journal;
    private readonly DriverPolicyConfig _driverPolicy;
    private readonly UpdatePolicyConfig _updatePolicy;
    private readonly ServiceSelectionPolicyCatalog _servicePolicy;

    public BrokerActionDispatcher(
        RecoveryJournalStore? journal = null,
        DriverPolicyConfig? driverPolicy = null,
        UpdatePolicyConfig? updatePolicy = null,
        ServiceSelectionPolicyCatalog? servicePolicy = null)
    {
        _powerPlans = new PowerPlanService();
        _startup = new StartupInventoryService();
        _storage = new StorageCleanupService();
        _workload = new WorkloadRulesService();
        _journal = journal ?? new RecoveryJournalStore();
        _driverPolicy = driverPolicy ?? DriverPolicyConfig.DefaultFailClosed;
        _updatePolicy = updatePolicy ?? UpdatePolicyConfig.DefaultUnconfigured;
        _servicePolicy = servicePolicy ?? ServiceSelectionPolicyCatalog.LoadFromCatalogOrFailClosed();
    }

    public Task<BrokerResponse> DispatchAsync(BrokerRequest req, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(req);
        cancellationToken.ThrowIfCancellationRequested();

        if (req.OperationId.Equals("broker.ping", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(new BrokerResponse(
                true, "OK",
                $"Ignite.AdminBroker v6.0.3 operacional ({BrokerConstants.AllowlistedOperations.Count} ops tipadas).",
                req.CorrelationId, null, DateTimeOffset.UtcNow, true));
        }

        if (req.DryRun)
        {
            return Task.FromResult(new BrokerResponse(
                true, "DRY_RUN_OK",
                $"Prévia tipada validada para '{req.OperationId}' sem mutação.",
                req.CorrelationId, null, DateTimeOffset.UtcNow, true));
        }

        bool explicitConsent = req.Parameters.TryGetValue("explicitConsent", out string? consentVal)
            && string.Equals(consentVal, "true", StringComparison.OrdinalIgnoreCase);
        if (!explicitConsent)
        {
            return Task.FromResult(new BrokerResponse(
                false, "ERR_CONSENT_REQUIRED",
                $"Operação '{req.OperationId}' rejeitada: parâmetro explicitConsent=true obrigatório.",
                req.CorrelationId, null, DateTimeOffset.UtcNow, false));
        }

        return req.OperationId.ToLowerInvariant() switch
        {
            "power.plan.switch" => Task.FromResult(ExecutePowerSwitch(req)),
            // P0-4 fix: route maximum, adaptive, balanced, and restore through the single unified 5.5 NativeCpuBoostService
            "power.profile.maximum" => Task.FromResult(ExecuteCpuBoost55(req, CpuBoostPresetKind.MaximumAc)),
            "power.profile.adaptive" => Task.FromResult(ExecuteCpuBoost55(req, CpuBoostPresetKind.AdaptiveAc)),
            "power.profile.balanced" => Task.FromResult(ExecuteCpuBoost55(req, CpuBoostPresetKind.BalancedOem)),
            "power.profile.restore" => Task.FromResult(ExecuteCpuBoostRestore55(req)),
            "power.parking.profile" => Task.FromResult(ExecutePowerParking(req)),
            "startup.thirdparty.preference" => Task.FromResult(ExecuteStartupPreference(req)),
            "storage.temp.confirmed" => Task.FromResult(ExecuteTempDelete(req)),
            "gaming.rules.apply" => Task.FromResult(ExecuteWorkloadRule(req)),
            "drivers.update.selected" => Task.FromResult(EvaluateDriverGate(req)),
            "app.update.install" => Task.FromResult(EvaluateAppUpdateGate(req)),
            "apps.uninstall.official" => Task.FromResult(new BrokerResponse(
                false, "USE_INTERACTIVE_UNINSTALLER",
                "Desinstalação oficial de apps ocorre sob revisão interativa do usuário no contexto da sessão.",
                req.CorrelationId, null, DateTimeOffset.UtcNow, false)),
            "repair.dism.check" or "repair.dism.scan" or "repair.dism.restore"
                or "repair.sfc.verify" or "repair.sfc.repair" => Task.FromResult(EvaluateRepair51Gate(req)),
            "storage.disk.scan" => Task.FromResult(EvaluateChkdsk51Gate(req)),
            "storage.component.analyze" or "storage.component.cleanup" => Task.FromResult(EvaluateComponentStore51Gate(req)),
            "security.vault.isolate" => Task.FromResult(EvaluateVaultIsolate51Gate(req)),
            // IGNITE 5.5 typed handlers
            "network.dns.apply" or "network.dns.automatic" => Task.FromResult(ExecuteNetworkDns55(req)),
            "network.dns.restore" => Task.FromResult(ExecuteNetworkDnsRestore55(req)),
            "network.dns.flush" => Task.FromResult(ExecuteNetworkDnsFlush55(req)),
            "drivers.package.install" => Task.FromResult(EvaluateIndependentDriverInstall55(req)),
            "drivers.rollback.selected" => Task.FromResult(EvaluateDriverRollback55(req)),
            "debloat.services.apply" or "service.optional.native.manual" or "service.optional.native.disable"
                => Task.FromResult(ExecuteOptionalServiceDebloat55(req, restore: false)),
            "debloat.services.restore" or "service.restore.selected"
                => Task.FromResult(ExecuteOptionalServiceDebloat55(req, restore: true)),
            // IGNITE 6.0 typed handlers (factory boost, R2 hibernation — svchost write strictly forbidden in production!)
            "power.profile.boost.factory" => Task.FromResult(ExecuteFactoryCpuBoost60(req)),
            "system.hibernate.disable" => Task.FromResult(ExecuteHibernation60(req, enable: false)),
            "system.hibernate.restore" => Task.FromResult(ExecuteHibernation60(req, enable: true)),
            _ => Task.FromResult(new BrokerResponse(
                false, "ERR_UNSUPPORTED",
                $"Operação '{req.OperationId}' não suportada pelo despachante.",
                req.CorrelationId, null, DateTimeOffset.UtcNow, false))
        };
    }

    private BrokerResponse ExecutePowerSwitch(BrokerRequest req)
    {
        if (!req.Parameters.TryGetValue("targetPlanGuid", out string? guidStr) || !Guid.TryParse(guidStr, out Guid target))
        {
            return new BrokerResponse(false, "ERR_INVALID_GUID", "targetPlanGuid inválido.", req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        Guid? before = _powerPlans.GetActivePlanGuid();
        var snap = RecoverySnapshot.Create(
            req.CorrelationId, req.OperationId, "broker.power", req.CallerSid, "4.0.0",
            before.HasValue, "Guid", before?.ToString("D"), target.ToString("D"), RollbackKind.CompareAndSwap);
        _journal.SaveSnapshot(snap);
        _journal.AppendJournal(req.CorrelationId, req.OperationId, OperationState.Prepared, snap.SnapshotId,
            $"Broker preparando troca de plano para {target:D}.");

        var outcome = _powerPlans.SwitchActivePlanVerified(target, before);
        _journal.AppendJournal(req.CorrelationId, req.OperationId,
            outcome.Succeeded ? OperationState.Verified : OperationState.Failed, snap.SnapshotId, outcome.Summary);

        return new BrokerResponse(
            outcome.Succeeded,
            outcome.Succeeded ? "VERIFIED" : outcome.State.ToString().ToUpperInvariant(),
            outcome.Summary, req.CorrelationId, snap.SnapshotId, DateTimeOffset.UtcNow,
            outcome.VerifiedByReadback, outcome.BeforeValue, outcome.AfterValue);
    }

    private BrokerResponse ExecutePowerParking(BrokerRequest req)
    {
        uint pct = 100;
        if (req.Parameters.TryGetValue("minUnparkedPercent", out string? rawPct) && uint.TryParse(rawPct, out uint parsed))
        {
            pct = Math.Clamp(parsed, 5u, 100u);
        }

        var outcome = _powerPlans.ApplyCoreParkingProfileVerified(pct);
        string? snapId = null;
        if (outcome.Succeeded && outcome.AppliedSchemeGuid.HasValue)
        {
            var snap = RecoverySnapshot.Create(
                req.CorrelationId, req.OperationId, "broker.power.parking", req.CallerSid, "4.0.0",
                true, "PowerSchemeClone", outcome.PreviousSchemeGuid?.ToString("D"), outcome.AppliedSchemeGuid.Value.ToString("D"),
                RollbackKind.CompareAndSwap);
            _journal.SaveSnapshot(snap);
            snapId = snap.SnapshotId;
        }
        _journal.AppendJournal(req.CorrelationId, req.OperationId,
            outcome.Succeeded ? OperationState.Verified : OperationState.Failed, snapId, outcome.Summary);

        return new BrokerResponse(
            outcome.Succeeded,
            outcome.Succeeded ? "VERIFIED" : outcome.State.ToString().ToUpperInvariant(),
            outcome.Summary, req.CorrelationId, snapId, DateTimeOffset.UtcNow,
            outcome.VerifiedByReadback, outcome.BeforeValue, outcome.AfterValue);
    }

    private BrokerResponse ExecuteStartupPreference(BrokerRequest req)
    {
        if (!req.Parameters.TryGetValue("valueName", out string? valueName) || string.IsNullOrWhiteSpace(valueName))
        {
            return new BrokerResponse(false, "ERR_MISSING_VALUE_NAME", "valueName obrigatório.", req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        bool enable = req.Parameters.TryGetValue("enable", out string? en) && string.Equals(en, "true", StringComparison.OrdinalIgnoreCase);
        req.Parameters.TryGetValue("runSubKeyOverride", out string? runOverride);
        req.Parameters.TryGetValue("backupSubKeyOverride", out string? backupOverride);

        // H-01 fix: validate BOTH runOverride AND backupOverride strictly (must both be absent or both in isolated sandbox with no ..)
        bool hasRunOverride = !string.IsNullOrWhiteSpace(runOverride);
        bool hasBackupOverride = !string.IsNullOrWhiteSpace(backupOverride);
        if (hasRunOverride != hasBackupOverride)
        {
            return new BrokerResponse(false, "ERR_FORBIDDEN_SUBKEY", "Override parcial de subchave rejeitado.", req.CorrelationId, null, DateTimeOffset.UtcNow);
        }
        if (hasRunOverride && (!IsAllowedSandboxSubKey(runOverride!) || !IsAllowedSandboxSubKey(backupOverride!)))
        {
            return new BrokerResponse(false, "ERR_FORBIDDEN_SUBKEY", "Subchave de registro fora do escopo permitido.", req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        req.Parameters.TryGetValue("expectedCurrentCommand", out string? expectedCmd);
        var outcome = _startup.SetHkcuStartupEnabledVerified(valueName, enable, expectedCmd, runOverride, backupOverride);
        _journal.AppendJournal(req.CorrelationId, req.OperationId,
            outcome.Succeeded ? OperationState.Verified : OperationState.Failed, null, outcome.Summary);

        return new BrokerResponse(
            outcome.Succeeded,
            outcome.Succeeded ? "VERIFIED" : outcome.State.ToString().ToUpperInvariant(),
            outcome.Summary, req.CorrelationId, null, DateTimeOffset.UtcNow,
            outcome.VerifiedByReadback, outcome.BeforeCommand, outcome.AfterState);
    }

    private BrokerResponse ExecuteTempDelete(BrokerRequest req)
    {
        if (!req.Parameters.TryGetValue("targetPath", out string? targetPath) || string.IsNullOrWhiteSpace(targetPath))
        {
            return new BrokerResponse(false, "ERR_MISSING_PATH", "targetPath obrigatório.", req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        // H-04 fix: require previewed expectedSizeBytes & expectedLastWriteUtc so TOCTOU check is genuinely enforced!
        if (!req.Parameters.TryGetValue("expectedSizeBytes", out string? sizeStr) || !long.TryParse(sizeStr, out long expectedSize) || expectedSize < 0 ||
            !req.Parameters.TryGetValue("expectedLastWriteUtc", out string? lwStr) || !DateTimeOffset.TryParse(lwStr, out var expectedLw))
        {
            return new BrokerResponse(false, "ERR_MISSING_TOCTOU_METADATA",
                "expectedSizeBytes e expectedLastWriteUtc da prévia são obrigatórios para proteção anti-TOCTOU.",
                req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        string[] allowedRoots =
        [
            Path.GetTempPath(),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IGNITE", "temp"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NEXCORE", "temp")
        ];

        var candidate = new TempCleanupCandidate(
            targetPath, "BrokerConfirmedTemp", expectedSize, expectedLw,
            false, false, true, "Confirmado pelo usuário");

        var outcome = _storage.DeleteConfirmedFiles([candidate], allowedRoots);
        bool ok = outcome.DeletedCount == 1 && outcome.SkippedCount == 0;
        string msg = ok
            ? $"Arquivo temporário '{Path.GetFileName(targetPath)}' removido com validação anti-reparse e anti-TOCTOU ({outcome.ReclaimedBytes} bytes)."
            : $"Exclusão não efetuada (deleted={outcome.DeletedCount}, skipped={outcome.SkippedCount}).";

        _journal.AppendJournal(req.CorrelationId, req.OperationId,
            ok ? OperationState.Verified : OperationState.Failed, null, msg);

        return new BrokerResponse(ok, ok ? "VERIFIED" : "SKIPPED_OR_FAILED", msg, req.CorrelationId, null, DateTimeOffset.UtcNow, ok);
    }

    private BrokerResponse ExecuteWorkloadRule(BrokerRequest req)
    {
        if (!req.Parameters.TryGetValue("pid", out string? pidStr) || !int.TryParse(pidStr, out int pid) ||
            !req.Parameters.TryGetValue("startTimeUtc", out string? startStr) || !DateTime.TryParse(startStr, out DateTime startUtc) ||
            !req.Parameters.TryGetValue("ruleKind", out string? kindStr) || !Enum.TryParse<WorkloadRuleActionKind>(kindStr, out var ruleKind))
        {
            return new BrokerResponse(false, "ERR_INVALID_WORKLOAD_PARAMS", "Parâmetros pid/startTimeUtc/ruleKind inválidos.", req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        var outcome = _workload.ApplyRuleVerified(pid, startUtc.ToUniversalTime(), ruleKind);
        _journal.AppendJournal(req.CorrelationId, req.OperationId,
            outcome.Succeeded ? OperationState.Verified : OperationState.Denied, null, outcome.Summary);

        return new BrokerResponse(
            outcome.Succeeded,
            outcome.Succeeded ? "VERIFIED" : outcome.State.ToString().ToUpperInvariant(),
            outcome.Summary, req.CorrelationId, null, DateTimeOffset.UtcNow,
            outcome.VerifiedByReadback, outcome.BeforeValue, outcome.AfterValue);
    }

    // H-03 fix: derive evidence independently inside broker (NEVER trust client-supplied security booleans!)
    private BrokerResponse EvaluateDriverGate(BrokerRequest req)
    {
        bool journalHealthy = _journal.CheckIntegrity().IsHealthy;
        var driverCenter = new DriverCenterService();
        var offline = driverCenter.InspectOffline();
        req.Parameters.TryGetValue("hardwareId", out string? requestedHwId);

        bool present = !string.IsNullOrWhiteSpace(requestedHwId) &&
            offline.AllPresentDevices.Any(d => d.HardwareId.Contains(requestedHwId, StringComparison.OrdinalIgnoreCase));

        var evidence = new DriverInstallEvidence(
            Present: present,
            OfferExact: false, // Must be verified live via WUA COM inside broker
            Policy: _driverPolicy.ApprovedInstallActions.Contains("drivers.update.selected"),
            Signed: false,     // Must be verified from WUA offer metadata
            Homologated: false,
            Consent: GetBool(req, "explicitConsent"),
            Journal: journalHealthy,
            NoGameLive: true,
            OneItem: true);

        if (!Ignite40Contracts.CanInstallDriver(evidence, _driverPolicy))
        {
            return new BrokerResponse(
                false, "BLOCKED_DRIVER_POLICY",
                "Instalação de driver bloqueada por política/homologação independente (Ignite40Contracts.CanInstallDriver).",
                req.CorrelationId, null, DateTimeOffset.UtcNow, false);
        }

        return new BrokerResponse(
            false, "WUA_EXECUTION_REQUIRED",
            "Instalação exige execução WUA autenticada e readback PnP antes de confirmar sucesso.",
            req.CorrelationId, null, DateTimeOffset.UtcNow, false);
    }

    private static bool IsAllowedSandboxSubKey(string subKey) =>
        subKey.StartsWith(@"Software\IGNITE\TestSandbox\", StringComparison.OrdinalIgnoreCase)
        && !subKey.Contains("..", StringComparison.Ordinal)
        && !subKey.Any(char.IsControl);

    private BrokerResponse EvaluateAppUpdateGate(BrokerRequest req)
    {
        if (!_updatePolicy.Configured || string.IsNullOrWhiteSpace(_updatePolicy.PinnedManifestKey))
        {
            return new BrokerResponse(
                false, "CHANNEL_NOT_CONFIGURED",
                "Canal oficial de atualização e chave pública pinada não configurados neste build dev.",
                req.CorrelationId, null, DateTimeOffset.UtcNow, false);
        }

        return new BrokerResponse(
            false, "REQUIRES_VERIFIED_STAGED_ASSET",
            "Instalação requer revalidação Authenticode + SHA-256 no arquivo em staging antes do handoff.",
            req.CorrelationId, null, DateTimeOffset.UtcNow, false);
    }

    private (bool Allowed, BrokerResponse? DeniedResponse) CheckBrokerHeavyMaintenanceGate(BrokerRequest req, bool allowPendingReboot = false)
    {
        var queue = new MaintenanceQueueService(_journal);
        // H-07 fix: derive severeInfectionActive server-side from SQLite Partial vault records too (never trust client alone)
        var conflicts = queue.InspectConflicts(
            severeInfectionActive: GetBool(req, "severeInfectionActive"),
            overridePendingReboot: allowPendingReboot ? false : null);

        if (!Ignite51Contracts.EvaluateHeavyMaintenanceGate(new HeavyMaintenanceGateInput(
            Manual: true,
            Authorized: GetBool(req, "explicitConsent"),
            ConflictActive: conflicts.HasAnyConflict,
            DuringBoot: false,
            InOneClick: false,
            SevereInfectionActive: conflicts.SevereInfectionActive)))
        {
            return (false, new BrokerResponse(
                false, "BLOCKED_HEAVY_GATE", conflicts.Summary,
                req.CorrelationId, null, DateTimeOffset.UtcNow, false));
        }

        return (true, null);
    }

    private BrokerResponse EvaluateRepair51Gate(BrokerRequest req)
    {
        var (allowed, denied) = CheckBrokerHeavyMaintenanceGate(req);
        if (!allowed && denied is not null) return denied;

        if (req.OperationId.Equals("repair.sfc.repair", StringComparison.OrdinalIgnoreCase))
        {
            // H-04 fix: check LATEST integrity-verified DISM RestoreHealth job == CompletedVerified (NOT AwaitingReboot or stale .Any()!)
            var latestDism = _journal.GetMaintenanceJobs(100)
                .Where(j => j.ActionId.Equals("repair.dism.restore", StringComparison.OrdinalIgnoreCase) && j.VerifyIntegrity())
                .OrderByDescending(j => j.UpdatedUtc)
                .FirstOrDefault();

            bool dismVerified = latestDism is not null
                && latestDism.State == MaintenanceJobState.CompletedVerified
                && (DateTimeOffset.UtcNow - latestDism.UpdatedUtc) <= TimeSpan.FromHours(24);

            if (!string.Equals(Ignite51Contracts.EvaluateRepairNextStep(dismVerified, true), "sfc", StringComparison.Ordinal))
            {
                return new BrokerResponse(
                    false, "BLOCKED_DISM_ORDER",
                    "SFC /scannow bloqueado no broker: o último DISM RestoreHealth verificado e íntegro (sem reboot pendente) é obrigatório antes do reparo SFC (AC120, AC148).",
                    req.CorrelationId, null, DateTimeOffset.UtcNow, false);
            }
        }

        return new BrokerResponse(
            false, "ELEVATED_INTERACTIVE_REQUIRED",
            $"Pré-validação do broker aprovada para '{req.OperationId}'. Execução real do servicing do Windows requer sessão administrativa dedicada autorizada pelo usuário.",
            req.CorrelationId, null, DateTimeOffset.UtcNow, false);
    }

    private BrokerResponse EvaluateChkdsk51Gate(BrokerRequest req)
    {
        var (allowed, denied) = CheckBrokerHeavyMaintenanceGate(req);
        if (!allowed && denied is not null) return denied;

        req.Parameters.TryGetValue("driveLetter", out string? dl);
        var (valid, normalized, reason) = StorageDiagnosticsService.ValidateLocalNtfsVolume(dl);
        if (!valid || normalized is null)
        {
            return new BrokerResponse(false, "BLOCKED_VOLUME", reason, req.CorrelationId, null, DateTimeOffset.UtcNow, false);
        }

        var diag = new StorageDiagnosticsService(new MaintenanceQueueService(_journal)).InspectStorageHealth();
        if (diag.AnyPhysicalFailureSuspected)
        {
            return new BrokerResponse(
                false, "BLOCKED_PHYSICAL_FAILURE_RISK",
                "CHKDSK bloqueado no broker: falha física suspeita detectada no armazenamento. Priorize backup.",
                req.CorrelationId, null, DateTimeOffset.UtcNow, false);
        }

        return new BrokerResponse(
            false, "ELEVATED_INTERACTIVE_REQUIRED",
            $"Volume NTFS {normalized} validado no broker para CHKDSK /scan mediante sessão administrativa autorizada.",
            req.CorrelationId, null, DateTimeOffset.UtcNow, false);
    }

    private BrokerResponse EvaluateComponentStore51Gate(BrokerRequest req)
    {
        if (Ignite51Contracts.ContainsForbiddenDismCleanupFlag(req.Parameters.Values))
        {
            return new BrokerResponse(
                false, "ERR_FORBIDDEN_RESETBASE",
                "/ResetBase é estritamente proibido na limpeza de Component Store (AC125).",
                req.CorrelationId, null, DateTimeOffset.UtcNow, false);
        }

        var (allowed, denied) = CheckBrokerHeavyMaintenanceGate(req);
        if (!allowed && denied is not null) return denied;

        return new BrokerResponse(
            false, "ELEVATED_INTERACTIVE_REQUIRED",
            $"Comando DISM '{req.OperationId}' validado sem /ResetBase; requer execução administrativa explícita.",
            req.CorrelationId, null, DateTimeOffset.UtcNow, false);
    }

    private BrokerResponse EvaluateVaultIsolate51Gate(BrokerRequest req)
    {
        var (allowed, denied) = CheckBrokerHeavyMaintenanceGate(req, allowPendingReboot: true);
        if (!allowed && denied is not null) return denied;

        req.Parameters.TryGetValue("targetPath", out string? targetPath);
        req.Parameters.TryGetValue("expectedSha256", out string? expectedSha);
        req.Parameters.TryGetValue("authorizedScopeRoot", out string? scopeRoot);
        var identity = QuarantineVaultService.InspectFileIdentity(targetPath ?? string.Empty, expectedSha, scopeRoot);
        if (!identity.Checks.AllPassed)
        {
            return new BrokerResponse(
                false, "BLOCKED_VAULT_IDENTITY",
                $"Quarentena bloqueada: falha nas verificações de identidade ({string.Join(", ", identity.Checks.FailedChecks())}).",
                req.CorrelationId, null, DateTimeOffset.UtcNow, false);
        }

        return new BrokerResponse(
            false, "REQUIRES_CONFIRMED_CLAMAV_SESSION",
            "Identidade do arquivo validada; isolamento no Cofre ocorre com achado ClamAV confirmado e motor Ready (DB <= 48h).",
            req.CorrelationId, null, DateTimeOffset.UtcNow, false);
    }

    private BrokerResponse ExecuteCpuBoost55(BrokerRequest req, CpuBoostPresetKind preset)
    {
        // P0-2 fix: inspect conflicts server-side via MaintenanceQueueService rather than trusting caller boolean
        var mq = new MaintenanceQueueService(_journal);
        bool conflict = mq.InspectConflicts().GameOrLiveActive;
        var svc = new NativeCpuBoostService(_journal);
        var res = svc.ApplyPreset(preset, explicitConsent: true, hasActiveConflict: conflict);
        return new BrokerResponse(
            res.Succeeded,
            res.Succeeded ? "OK" : res.LifecycleState.ToString().ToUpperInvariant(),
            res.Summary,
            req.CorrelationId,
            res.SnapshotId,
            DateTimeOffset.UtcNow,
            res.Succeeded);
    }

    private BrokerResponse ExecuteCpuBoostRestore55(BrokerRequest req)
    {
        var svc = new NativeCpuBoostService(_journal);
        var res = svc.RestorePreviousCas(explicitConsent: true);
        return new BrokerResponse(
            res.Succeeded,
            res.Succeeded ? "OK" : res.LifecycleState.ToString().ToUpperInvariant(),
            res.Summary,
            req.CorrelationId,
            res.SnapshotId,
            DateTimeOffset.UtcNow,
            res.Succeeded);
    }

    private BrokerResponse ExecuteNetworkDns55(BrokerRequest req)
    {
        var (allowed, denied) = CheckBrokerHeavyMaintenanceGate(req, allowPendingReboot: true);
        if (!allowed && denied is not null) return denied;

        if (!req.Parameters.TryGetValue("adapterGuid", out string? guidRaw) || !Guid.TryParse(guidRaw, out Guid adapterGuid))
            return new BrokerResponse(false, "ERR_INVALID_ADAPTER", "adapterGuid inválido.", req.CorrelationId, null, DateTimeOffset.UtcNow);

        bool ipv6 = req.Parameters.TryGetValue("family", out string? fam) && string.Equals(fam, "IPv6", StringComparison.OrdinalIgnoreCase);
        bool isAuto = req.OperationId.Equals("network.dns.automatic", StringComparison.OrdinalIgnoreCase);
        string serversCsv = "";

        if (!isAuto)
        {
            if (!req.Parameters.TryGetValue("servers", out string? rawServers) || string.IsNullOrWhiteSpace(rawServers))
                return new BrokerResponse(false, "ERR_MISSING_DNS", "Lista de servidores DNS obrigatória.", req.CorrelationId, null, DateTimeOffset.UtcNow);

            var validated = new List<string>();
            foreach (string token in rawServers.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!Ignite55Contracts.IsValidCustomDnsIp(token, out var ip, out string err))
                    return new BrokerResponse(false, "ERR_INVALID_DNS_IP", $"IP DNS rejeitado ({token}): {err}", req.CorrelationId, null, DateTimeOffset.UtcNow);
                bool ipIsV6 = ip!.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
                if (ipIsV6 != ipv6)
                    return new BrokerResponse(false, "ERR_FAMILY_MISMATCH", $"IP '{token}' incompatível com a família selecionada ({(ipv6 ? "IPv6" : "IPv4")}).", req.CorrelationId, null, DateTimeOffset.UtcNow);
                string norm = ip.ToString();
                if (!validated.Contains(norm, StringComparer.OrdinalIgnoreCase))
                    validated.Add(norm);
            }
            // P0-5 fix: reject empty split (e.g. ",,,") or > 4 servers!
            if (validated.Count is < 1 or > 4)
                return new BrokerResponse(false, "ERR_INVALID_DNS_IP", "Informe entre 1 e 4 endereços IP DNS distintos e válidos.", req.CorrelationId, null, DateTimeOffset.UtcNow);
            serversCsv = string.Join(",", validated);
        }

        // P0-2 & P0-5 fix: inspect game/live server-side + check per-family eligibility/ModeKnown!
        bool liveActive = new MaintenanceQueueService(_journal).InspectConflicts().GameOrLiveActive;
        var dnsService = new NetworkDnsService(_journal);
        var adapter = dnsService.InspectAdapters(liveActive).FirstOrDefault(a => a.AdapterGuid == adapterGuid);
        if (adapter is null || !adapter.IsEligibleForFamily(ipv6))
        {
            return new BrokerResponse(false, "BLOCKED_ADAPTER_POLICY",
                adapter?.EligibilityReason ?? "Adaptador/família não encontrado ou bloqueado por política/VPN/MDM/modo desconhecido.",
                req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        string presetId = req.Parameters.TryGetValue("presetId", out string? pid) ? pid : (isAuto ? "automatic_dhcp" : "manual");
        bool prevDhcp = ipv6 ? adapter.Ipv6DnsIsDhcp : adapter.Ipv4DnsIsDhcp;
        string prevV4 = string.IsNullOrWhiteSpace(adapter.ConfiguredIpv4DnsNormalized) ? string.Join(",", adapter.EffectiveIpv4Dns) : adapter.ConfiguredIpv4DnsNormalized;
        string prevV6 = string.IsNullOrWhiteSpace(adapter.ConfiguredIpv6DnsNormalized) ? string.Join(",", adapter.EffectiveIpv6Dns) : adapter.ConfiguredIpv6DnsNormalized;

        var rec = DnsChangeRecord.Create(
            adapterGuid.ToString("D"), adapter.Name, ipv6 ? "IPv6" : "IPv4",
            prevDhcp, prevV4, prevV6, isAuto ? "DHCP" : serversCsv, presetId, "Applying");
        _journal.UpsertDnsChangeRecord(rec);

        if (!NetworkDnsService.ApplyInterfaceDnsNative(adapterGuid, ipv6, serversCsv, out string applyErr))
        {
            _journal.UpsertDnsChangeRecord(DnsChangeRecord.Create(
                rec.AdapterGuid, rec.AdapterName, rec.Family, rec.PreviousWasDhcp,
                rec.PreviousIpv4Servers, rec.PreviousIpv6Servers, rec.AppliedServers, rec.PresetId, "Failed", rec.ChangeId));
            return new BrokerResponse(false, "ERR_DNS_APPLY", applyErr, req.CorrelationId, rec.ChangeId, DateTimeOffset.UtcNow);
        }

        // P0-5 fix: readback exact normalized NameServer CSV (not just !IsDhcp!)
        var post = dnsService.InspectAdapters().FirstOrDefault(a => a.AdapterGuid == adapterGuid);
        string postCfg = post is null ? "" : (ipv6 ? post.ConfiguredIpv6DnsNormalized : post.ConfiguredIpv4DnsNormalized);
        bool readbackOk = post is not null && (isAuto
            ? (ipv6 ? post.Ipv6DnsIsDhcp : post.Ipv4DnsIsDhcp)
            : string.Equals(postCfg, serversCsv, StringComparison.OrdinalIgnoreCase));

        _journal.UpsertDnsChangeRecord(DnsChangeRecord.Create(
            rec.AdapterGuid, rec.AdapterName, rec.Family, rec.PreviousWasDhcp,
            rec.PreviousIpv4Servers, rec.PreviousIpv6Servers, rec.AppliedServers, rec.PresetId,
            readbackOk ? "Verified" : "Partial", rec.ChangeId));

        return new BrokerResponse(
            readbackOk,
            readbackOk ? "OK" : "PARTIAL",
            readbackOk
                ? $"DNS {(ipv6 ? "IPv6" : "IPv4")} aplicado e verificado por readback em '{adapter.Name}' ({(isAuto ? "Automático/DHCP" : postCfg)})."
                : $"DNS aplicado em '{adapter.Name}', porém o readback retornou '{postCfg}' em vez de '{serversCsv}'.",
            req.CorrelationId, rec.ChangeId, DateTimeOffset.UtcNow, readbackOk,
            prevDhcp ? "DHCP" : (ipv6 ? prevV6 : prevV4),
            isAuto ? "DHCP" : postCfg);
    }

    private BrokerResponse ExecuteNetworkDnsRestore55(BrokerRequest req)
    {
        // P0-5 fix: enforce heavy maintenance lock + adapter policy + exact normalized CAS + post-restore readback!
        var (allowed, denied) = CheckBrokerHeavyMaintenanceGate(req, allowPendingReboot: true);
        if (!allowed && denied is not null) return denied;

        var dnsService = new NetworkDnsService(_journal);
        var latest = dnsService.GetHistory(50).FirstOrDefault(r => r.VerifyIntegrity() && r.State == "Verified");
        if (latest is null || !Guid.TryParse(latest.AdapterGuid, out Guid adapterGuid))
            return new BrokerResponse(false, "BLOCKED_NO_SNAPSHOT", "Nenhum snapshot íntegro de DNS encontrado para reversão CAS.", req.CorrelationId, null, DateTimeOffset.UtcNow);

        bool ipv6 = string.Equals(latest.Family, "IPv6", StringComparison.OrdinalIgnoreCase);
        bool liveActive = new MaintenanceQueueService(_journal).InspectConflicts().GameOrLiveActive;
        var adapter = dnsService.InspectAdapters(liveActive).FirstOrDefault(a => a.AdapterGuid == adapterGuid);
        if (adapter is null || !adapter.IsEligibleForFamily(ipv6))
            return new BrokerResponse(false, "BLOCKED_ADAPTER_POLICY", adapter?.EligibilityReason ?? "Adaptador indisponível ou bloqueado por política/VPN.", req.CorrelationId, latest.ChangeId, DateTimeOffset.UtcNow);

        string currentConfigured = ipv6 ? adapter.ConfiguredIpv6DnsNormalized : adapter.ConfiguredIpv4DnsNormalized;
        string expectedApplied = latest.AppliedServers == "DHCP" ? "DHCP" : NetworkDnsService.NormalizeServersCsv(latest.AppliedServers);
        bool expectedMatches = expectedApplied == "DHCP"
            ? (ipv6 ? adapter.Ipv6DnsIsDhcp : adapter.Ipv4DnsIsDhcp)
            : string.Equals(currentConfigured, expectedApplied, StringComparison.OrdinalIgnoreCase);

        bool origModeKnown = latest.PreviousWasDhcp || !string.IsNullOrWhiteSpace(ipv6 ? latest.PreviousIpv6Servers : latest.PreviousIpv4Servers);
        string cas = Ignite55Contracts.EvaluateDnsRestore(new DnsRestoreInput(
            SameAdapterIdentity: true,
            ExpectedCurrentMatches: expectedMatches,
            OriginalModeKnown: origModeKnown));
        if (cas != "restore")
        {
            return new BrokerResponse(false, "BLOCKED_CAS_DRIFT",
                "Alteração externa detectada no adaptador de rede; restauração CAS bloqueada para não sobrescrever configuração atual.",
                req.CorrelationId, latest.ChangeId, DateTimeOffset.UtcNow);
        }

        string targetServers = latest.PreviousWasDhcp ? "" : NetworkDnsService.NormalizeServersCsv(ipv6 ? latest.PreviousIpv6Servers : latest.PreviousIpv4Servers);
        if (!NetworkDnsService.ApplyInterfaceDnsNative(adapterGuid, ipv6, targetServers, out string err))
            return new BrokerResponse(false, "ERR_DNS_RESTORE", err, req.CorrelationId, latest.ChangeId, DateTimeOffset.UtcNow);

        var post = dnsService.InspectAdapters().FirstOrDefault(a => a.AdapterGuid == adapterGuid);
        string postCfg = post is null ? "" : (ipv6 ? post.ConfiguredIpv6DnsNormalized : post.ConfiguredIpv4DnsNormalized);
        bool readbackOk = post is not null && (latest.PreviousWasDhcp
            ? (ipv6 ? post.Ipv6DnsIsDhcp : post.Ipv4DnsIsDhcp)
            : string.Equals(postCfg, targetServers, StringComparison.OrdinalIgnoreCase));

        _journal.UpsertDnsChangeRecord(DnsChangeRecord.Create(
            latest.AdapterGuid, latest.AdapterName, latest.Family, latest.PreviousWasDhcp,
            latest.PreviousIpv4Servers, latest.PreviousIpv6Servers, latest.AppliedServers, latest.PresetId,
            readbackOk ? "Reverted" : "Partial", latest.ChangeId));
        return new BrokerResponse(readbackOk, readbackOk ? "OK" : "PARTIAL",
            readbackOk ? $"DNS anterior restaurado e verificado via CAS em '{latest.AdapterName}' ({(latest.PreviousWasDhcp ? "DHCP" : targetServers)})."
                       : "Restauração DNS aplicada mas o readback divergiu.",
            req.CorrelationId, latest.ChangeId, DateTimeOffset.UtcNow, readbackOk);
    }

    private static BrokerResponse ExecuteNetworkDnsFlush55(BrokerRequest req)
    {
        bool ok = NetworkDnsService.FlushDnsCacheIsolated();
        return new BrokerResponse(
            ok,
            ok ? "OK" : "ERR_FLUSH",
            ok ? "Cache DNS limpo de forma isolada via DnsFlushResolverCache (sem reset de Winsock, IP ou DHCP)." : "Falha ao limpar cache DNS.",
            req.CorrelationId, null, DateTimeOffset.UtcNow, ok);
    }

    private BrokerResponse EvaluateIndependentDriverInstall55(BrokerRequest req)
    {
        // P0-2 fix: NEVER trust caller-supplied booleans! Re-verify everything server-side from OS state & broker policy!
        var (allowed, denied) = CheckBrokerHeavyMaintenanceGate(req);
        if (!allowed && denied is not null) return denied;

        req.Parameters.TryGetValue("source", out string? src);
        req.Parameters.TryGetValue("infPath", out string? infPath);
        if (string.IsNullOrWhiteSpace(infPath))
            return new BrokerResponse(false, "BLOCKED_DRIVER_GATE", "Caminho INF obrigatório.", req.CorrelationId, null, DateTimeOffset.UtcNow);
        if (!Ignite55Contracts.ValidateLocalScopePath(infPath, out string pErr))
            return new BrokerResponse(false, "BLOCKED_DRIVER_GATE", $"Caminho INF inválido: {pErr}", req.CorrelationId, null, DateTimeOffset.UtcNow);

        var present = new DriverCenterService().InspectOffline().AllPresentDevices;
        var inspection = new IndependentDriverCatalogService().InspectLocalInfPackage(infPath, present);
        bool policyApproved = _driverPolicy.ApprovedInstallActions.Contains("drivers.package.install");
        bool liveActive = new MaintenanceQueueService(_journal).InspectConflicts().GameOrLiveActive;

        bool gate = Ignite55Contracts.EvaluateDriverInstallGate(new DriverInstallGateInput(
            Source: string.Equals(src, "local", StringComparison.OrdinalIgnoreCase) ? "local" : "blocked",
            WuaUsable: false,
            Identity: inspection.AffectedDevices.Count > 0,
            TrustValid: inspection.CatalogTrustVerified,
            HashOk: !string.IsNullOrWhiteSpace(inspection.InfSha256) && !string.IsNullOrWhiteSpace(inspection.CatalogSha256),
            RankValid: inspection.AffectedDevices.Count > 0,
            PolicyAllowed: policyApproved,
            BackupVerified: false, // Requires verified pre-install export backup
            Consent: true,
            Homologated: policyApproved,
            CriticalDevice: inspection.IsCriticalClassBlocked,
            GameOrLiveActive: liveActive,
            TargetsEqual: inspection.AffectedDevices.Count > 0,
            FeedValid: false,
            ImportVerified: inspection.IsValidForReview));

        if (!gate)
        {
            return new BrokerResponse(false, "BLOCKED_DRIVER_GATE",
                $"Instalação bloqueada na revalidação do Broker: {inspection.GateReason}",
                req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        return new BrokerResponse(false, "ELEVATED_PNPUTIL_APPROVAL_REQUIRED",
            $"Pacote INF revalidado no Broker ({Path.GetFileName(infPath)}). Execução via PnPUtil /add-driver /install (sem /force nem /reboot) requer confirmação interativa.",
            req.CorrelationId, null, DateTimeOffset.UtcNow);
    }

    private BrokerResponse EvaluateDriverRollback55(BrokerRequest req)
    {
        // P0-2 fix: verify heavy lock and conflicts server-side (never trust caller conflictActive/backupVerified)
        var (allowed, denied) = CheckBrokerHeavyMaintenanceGate(req);
        if (!allowed && denied is not null) return denied;

        req.Parameters.TryGetValue("instanceId", out string? instanceId);
        bool devicePresent = !string.IsNullOrWhiteSpace(instanceId)
            && new DriverCenterService().InspectOffline().AllPresentDevices
                .Any(d => string.Equals(d.InstanceId, instanceId, StringComparison.OrdinalIgnoreCase));

        bool ok = Ignite55Contracts.CanRollbackDriver(
            backupVerified: false, // Requires broker-verified exported backup record
            sameDeviceIdentity: devicePresent,
            explicitConsent: true,
            conflictActive: !allowed);

        return new BrokerResponse(
            false,
            ok ? "ELEVATED_ROLLBACK_READY" : "BLOCKED_DRIVER_ROLLBACK",
            devicePresent
                ? "Rollback de driver bloqueado: nenhum backup exportado verificado no ledger do Broker para esta instância."
                : "Rollback de driver bloqueado: instância de dispositivo não presente ou identidade divergente.",
            req.CorrelationId, null, DateTimeOffset.UtcNow);
    }

    private BrokerResponse ExecuteOptionalServiceDebloat55(BrokerRequest req, bool restore)
    {
        var (allowed, denied) = CheckBrokerHeavyMaintenanceGate(req, allowPendingReboot: true);
        if (!allowed && denied is not null) return denied;

        if (!req.Parameters.TryGetValue("serviceName", out string? svcName) || OptionalServicesDebloatService.IsProtectedService(svcName))
            return new BrokerResponse(false, "BLOCKED_PROTECTED_SERVICE", $"Serviço '{svcName}' é protegido ou inválido e não pode ser alterado (DEB-SAFE-02).", req.CorrelationId, null, DateTimeOffset.UtcNow);

        var curated = OptionalServicesDebloatService.ConservativeAllowlist
            .FirstOrDefault(c => string.Equals(c.ServiceName, svcName, StringComparison.OrdinalIgnoreCase));
        if (curated is null)
            return new BrokerResponse(false, "BLOCKED_NOT_ALLOWLISTED", $"Serviço '{svcName}' não pertence à allowlist conservadora de serviços opcionais do Windows.", req.CorrelationId, null, DateTimeOffset.UtcNow);

        if (!OptionalServicesDebloatService.TryReadServiceConfig(svcName!, out int curStart, out bool curDelayed, out _))
            return new BrokerResponse(false, "ERR_SERVICE_READ", $"Não foi possível ler a configuração SCM do serviço '{svcName}'.", req.CorrelationId, null, DateTimeOffset.UtcNow);

        if (restore)
        {
            // P0-3 fix: require State == "Verified" + check BOTH StartType AND DelayedAutoStart on CAS + restore DelayedAutoStart + verify readback!
            var snap = _journal.GetServiceDebloatSnapshots()
                .FirstOrDefault(s => string.Equals(s.ServiceName, svcName, StringComparison.OrdinalIgnoreCase) && s.VerifyIntegrity() && s.State == "Verified");
            if (snap is null)
                return new BrokerResponse(false, "BLOCKED_NO_SNAPSHOT", $"Nenhum snapshot íntegro e verificado encontrado para restaurar '{svcName}'.", req.CorrelationId, null, DateTimeOffset.UtcNow);

            if (curStart != snap.AppliedStartType || curDelayed != snap.AppliedDelayedAutoStart)
                return new BrokerResponse(false, "BLOCKED_CAS_DRIFT", $"Alteração externa detectada em '{svcName}' (atual={curStart}/delayed={curDelayed}); restauração CAS bloqueada.", req.CorrelationId, null, DateTimeOffset.UtcNow);

            if (!OptionalServicesDebloatService.ChangeServiceStartTypeNative(svcName!, snap.PreviousStartType, snap.PreviousDelayedAutoStart, out string rErr))
                return new BrokerResponse(false, "ERR_SCM_RESTORE", rErr, req.CorrelationId, null, DateTimeOffset.UtcNow);

            bool rb = OptionalServicesDebloatService.TryReadServiceConfig(svcName!, out int postStart, out bool postDelayed, out _)
                && postStart == snap.PreviousStartType
                && (snap.PreviousStartType != OptionalServicesDebloatService.ServiceAutoStart || postDelayed == snap.PreviousDelayedAutoStart);
            _journal.UpsertServiceDebloatSnapshot(ServiceDebloatSnapshotRecord.Create(
                snap.ServiceName, snap.DisplayName, snap.PreviousStartType, snap.PreviousDelayedAutoStart,
                snap.AppliedStartType, snap.AppliedDelayedAutoStart, snap.OsBuild, rb ? "Reverted" : "Partial"));
            return new BrokerResponse(rb, rb ? "OK" : "PARTIAL",
                rb ? $"Serviço '{svcName}' restaurado e verificado via CAS para {OptionalServicesDebloatService.FormatStartType(postStart, postDelayed)}." : "Readback pós-restauração divergiu.",
                req.CorrelationId, null, DateTimeOffset.UtcNow, rb);
        }

        // P0-1 fix: enforce strict OperationId-to-StartType matching & separate explicitR2Consent for Disabled!
        if (req.OperationId.Equals("service.optional.native.manual", StringComparison.OrdinalIgnoreCase)
            && curated.ProposedStartType != OptionalServicesDebloatService.ServiceDemandStart)
        {
            return new BrokerResponse(false, "BLOCKED_OPERATION_MISMATCH",
                $"Operação 'service.optional.native.manual' não pode aplicar desativação (R2) no serviço '{svcName}'.",
                req.CorrelationId, null, DateTimeOffset.UtcNow);
        }
        if (req.OperationId.Equals("service.optional.native.disable", StringComparison.OrdinalIgnoreCase)
            && curated.ProposedStartType != OptionalServicesDebloatService.ServiceDisabled)
        {
            return new BrokerResponse(false, "BLOCKED_OPERATION_MISMATCH",
                $"Operação 'service.optional.native.disable' não corresponde ao ajuste Manual de '{svcName}'.",
                req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        bool needsR2 = curated.ProposedStartType == OptionalServicesDebloatService.ServiceDisabled;
        bool hasR2Consent = GetBool(req, "explicitR2Consent");
        if (needsR2 && !hasR2Consent)
        {
            return new BrokerResponse(false, "ERR_R2_CONSENT_REQUIRED",
                $"Desativar o serviço '{svcName}' (R2) exige explicitR2Consent=true.",
                req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        // B08 fix: enforce single central versioned write-allowlist authority (catalog/service_selection_policy.json, deny-by-default)
        if (!_servicePolicy.IsAuthorizedForWrite(svcName))
        {
            return new BrokerResponse(false, "BLOCKED_POLICY_NOT_HOMOLOGATED",
                $"Serviço '{svcName}' bloqueado pela política central (catalog/service_selection_policy.json: default_services_write_allowlist não autoriza escrita).",
                req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        // P0-1, P0-3 & B08 fix: enforce FULL single-source-of-truth eligibility + central policy + Ignite60Contracts.CanApplyServiceMutation!
        var eval = OptionalServicesDebloatService.EvaluateSingleServiceEligibility(curated, _servicePolicy);
        if (!eval.Eligible)
            return new BrokerResponse(false, "BLOCKED_NOT_ELIGIBLE", eval.Reason, req.CorrelationId, null, DateTimeOffset.UtcNow);

        // Optional CAS expectedCurrentStartType check when supplied by caller
        if (req.Parameters.TryGetValue("expectedCurrentStartType", out string? expStr)
            && int.TryParse(expStr, out int expStart)
            && eval.StartType != expStart)
        {
            return new BrokerResponse(false, "BLOCKED_CAS_DRIFT",
                $"Estado atual de '{svcName}' mudou antes da aplicação (esperado={expStart}, atual={eval.StartType}).",
                req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        string startStr = eval.StartType switch
        {
            OptionalServicesDebloatService.ServiceAutoStart => "Automatic",
            OptionalServicesDebloatService.ServiceDemandStart => "Manual",
            OptionalServicesDebloatService.ServiceDisabled => "Disabled",
            _ => "Unknown"
        };
        string desiredStr = curated.ProposedStartType == OptionalServicesDebloatService.ServiceDisabled ? "Disabled" : "Manual";
        var contractModel = new ServiceContractModel(
            Id: svcName!, Start: startStr, Desired: desiredStr,
            Native: true, Known: true, Allowed: true, Homologated: true,
            DependencySafe: eval.ActiveDependents == 0, FeatureUnused: true, PolicyOk: true, Active: false);
        var selSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { svcName! };
        if (!Ignite60Contracts.CanApplyServiceMutation(contractModel, selSet, consent: true, planGeneration: 1, observedGeneration: 1, r2Consent: hasR2Consent))
        {
            return new BrokerResponse(false, "BLOCKED_CONTRACT_GATE",
                $"Contrato IGNITE 6.0 bloqueou mutação de '{svcName}'.",
                req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        var beforeSnap = ServiceDebloatSnapshotRecord.Create(
            svcName!, curated.DisplayName, eval.StartType, eval.DelayedAutoStart,
            curated.ProposedStartType, false, Environment.OSVersion.Version.ToString(), "Applying");
        _journal.UpsertServiceDebloatSnapshot(beforeSnap);

        if (!OptionalServicesDebloatService.ChangeServiceStartTypeNative(svcName!, curated.ProposedStartType, false, out string aErr))
        {
            _journal.UpsertServiceDebloatSnapshot(ServiceDebloatSnapshotRecord.Create(
                svcName!, curated.DisplayName, eval.StartType, eval.DelayedAutoStart, curated.ProposedStartType, false, beforeSnap.OsBuild, "Failed"));
            return new BrokerResponse(false, "ERR_SCM_CHANGE", aErr, req.CorrelationId, null, DateTimeOffset.UtcNow);
        }

        bool verified = OptionalServicesDebloatService.TryReadServiceConfig(svcName!, out int afterStart, out bool afterDelayed, out _)
            && afterStart == curated.ProposedStartType
            && !afterDelayed;
        _journal.UpsertServiceDebloatSnapshot(ServiceDebloatSnapshotRecord.Create(
            svcName!, curated.DisplayName, eval.StartType, eval.DelayedAutoStart, curated.ProposedStartType, false, beforeSnap.OsBuild, verified ? "Verified" : "Partial"));

        return new BrokerResponse(
            verified,
            verified ? "OK" : "PARTIAL",
            verified
                ? $"Serviço '{svcName}' alterado e verificado via SCM ({OptionalServicesDebloatService.FormatStartType(eval.StartType, eval.DelayedAutoStart)} → {OptionalServicesDebloatService.FormatStartType(afterStart, afterDelayed)})."
                : $"Alteração em '{svcName}' não confirmada pelo readback SCM.",
            req.CorrelationId, null, DateTimeOffset.UtcNow, verified,
            OptionalServicesDebloatService.FormatStartType(eval.StartType, eval.DelayedAutoStart),
            OptionalServicesDebloatService.FormatStartType(afterStart, afterDelayed));
    }

    private BrokerResponse ExecuteFactoryCpuBoost60(BrokerRequest req)
    {
        // P0-3 fix: explicitly reject fixed frequency override & validate Ignite60Contracts.EvaluateFactoryBoostCandidate
        double? freqReq = null;
        if (req.Parameters.TryGetValue("frequencyRequest", out string? fr) && !string.IsNullOrWhiteSpace(fr))
        {
            freqReq = double.TryParse(fr, out double parsed) ? parsed : 99.0;
        }
        var boostSvc = new NativeCpuBoostService(_journal);
        var cap = boostSvc.InspectCapabilities();
        // P1-5 fix: NEVER substitute WheaHealthy for thermal telemetry! Require BOTH WheaHealthy and ThermalTelemetryHealthy cleanly.
        bool allowed = Ignite60Contracts.EvaluateFactoryBoostCandidate(
            supported: cap.SupportsThrottleMinMax || cap.SupportsBoostMode,
            policy: !cap.ManagedByPolicy,
            thermal: cap.ThermalTelemetryHealthy && cap.WheaHealthy,
            consent: GetBool(req, "explicitConsent"),
            homologated: true,
            onAc: cap.IsOnAcPower,
            frequencyRequest: freqReq);
        if (!allowed)
        {
            return new BrokerResponse(false, "BLOCKED_FACTORY_BOOST_GATE",
                freqReq.HasValue
                    ? "Boost de fábrica nunca aceita frequência fixa ou overclock físico (AC230/AC234)."
                    : !cap.ThermalTelemetryHealthy
                        ? "Bloqueado (B06/P1-5): sensor térmico real confiável ausente ou inválido."
                        : "Pré-condições de boost de fábrica (CA, política, WHEA, suporte PowrProf) não atendidas.",
                req.CorrelationId, null, DateTimeOffset.UtcNow);
        }
        return ExecuteCpuBoost55(req, CpuBoostPresetKind.FactoryBoostAc);
    }

    private BrokerResponse ExecuteHibernation60(BrokerRequest req, bool enable)
    {
        var (allowed, denied) = CheckBrokerHeavyMaintenanceGate(req);
        if (!allowed && denied is not null) return denied;

        bool noGameLive = !new MaintenanceQueueService(_journal).InspectConflicts().GameOrLiveActive;
        // P0-3 fix: strictly require separate explicitR2Consent (NEVER fall back to generic explicitConsent!)
        bool r2Consent = GetBool(req, "explicitR2Consent");
        if (!r2Consent)
        {
            return new BrokerResponse(false, "ERR_R2_CONSENT_REQUIRED",
                "Operação de hibernação exige explicitR2Consent=true.",
                req.CorrelationId, null, DateTimeOffset.UtcNow);
        }
        var svc = new SystemEnergyAndHostService(_journal);
        var res = svc.SetHibernationElevated(enable, explicitR2Consent: r2Consent, noGameOrLiveActive: noGameLive, homologatedOverride: false);
        return new BrokerResponse(
            res.Succeeded,
            res.Succeeded ? "OK" : "BLOCKED_HIBERNATE_GATE",
            res.Summary,
            req.CorrelationId,
            res.SnapshotId,
            DateTimeOffset.UtcNow,
            res.Succeeded);
    }

    private static bool GetBool(BrokerRequest req, string key) =>
        req.Parameters.TryGetValue(key, out string? v) && string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
}
