using System.Diagnostics;
using System.ServiceProcess;
using Microsoft.Win32;
using Nexcore.Core.Catalog;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public sealed record UserPrivacyToggleSpec(
    string Id,
    string SimpleLabel,
    string SimpleDescription,
    string SubKey,
    string ValueName,
    int TargetValue = 0,
    string Category = "Privacidade e anúncios");

public sealed record UserPrivacyToggleState(
    UserPrivacyToggleSpec Spec,
    bool Exists,
    int? CurrentValue,
    bool IsAlreadyOptimized,
    string CurrentStateLabel);

public sealed record UserPrivacyApplyOutcome(
    bool Succeeded,
    int AppliedAndVerifiedCount,
    int AlreadyOptimizedCount,
    int FailedCount,
    string Summary,
    IReadOnlyList<string> Details);

public sealed record UserPrivacyRestoreOutcome(
    bool Succeeded,
    int RestoredCount,
    int SkippedDriftCount,
    int FailedCount,
    string Summary);

public sealed record PrivacyPreferenceItem(
    string Category,
    string Name,
    string CurrentState,
    bool IsManagedByPolicy,
    string OfficialSettingsUri,
    string SafetyNote);

public sealed record RegistryInspectionItem(
    string AreaId,
    string DisplayName,
    string HiveAndView,
    string SubKey,
    string ValueName,
    bool Exists,
    string ValueType,
    string DisplayValue,
    string PolicyMode,
    string SourceRef);

/// <summary>
/// Read-only Privacy &amp; Restricted Registry Inspector (F09, F10, AC10, AC11, docs/04_REGISTRY.md).
/// Strictly honors deny-by-default registry policy; never alters Defender, AuditPolicy, or undocumented tweaks.
/// </summary>
public sealed class PrivacyAndRegistryService
{
    public const string UserPrivacyScope = "user_privacy_hkcu";

    /// <summary>
    /// Curated, strictly user-scoped (HKCU) privacy, ad, Bing clutter, Copilot taskbar, and optional telemetry preferences
    /// aligned with Microsoft Learn, Chris Titus WinUtil, and Raphire Win11Debloat safe defaults.
    /// Zero HKLM writes, zero elevation required, zero impact on Defender/Update/Firewall/Games, 100% CAS reversible.
    /// </summary>
    public static readonly IReadOnlyList<UserPrivacyToggleSpec> SafeUserPrivacyToggles =
    [
        new("privacy.advertising_id",
            "Desativar ID de publicidade do Windows",
            "Impede que aplicativos usem seu identificador de anúncios para rastreamento personalizado.",
            @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo",
            "Enabled", 0, "Privacidade e telemetria"),
        new("privacy.tailored_experiences",
            "Desativar experiências personalizadas com diagnóstico",
            "Impede o Windows de usar dados de diagnóstico para sugerir anúncios e recomendações.",
            @"Software\Microsoft\Windows\CurrentVersion\Privacy",
            "TailoredExperiencesWithDiagnosticDataEnabled", 0, "Privacidade e telemetria"),
        new("privacy.feedback_frequency",
            "Desativar pedidos de avaliação da Microsoft",
            "Para os pop-ups pedindo avaliação e envio de feedback do Windows.",
            @"Software\Microsoft\Siuf\Rules",
            "NumberOfSIUFInPeriod", 0, "Privacidade e telemetria"),
        new("privacy.silent_apps",
            "Impedir instalação silenciosa de apps patrocinados",
            "Evita que o Windows baixe aplicativos promocionais ou jogos sugeridos sozinho em segundo plano.",
            @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "SilentInstalledAppsEnabled", 0, "Anúncios e sugestões"),
        new("privacy.suggestions_start",
            "Desativar sugestões e anúncios no Menu Iniciar",
            "Remove recomendações patrocinadas e aplicativos promovidos do Menu Iniciar.",
            @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "SubscribedContent-338388Enabled", 0, "Anúncios e sugestões"),
        new("privacy.suggestions_settings",
            "Desativar conteúdo sugerido nas Configurações",
            "Remove banners e sugestões promocionais dentro do aplicativo Configurações do Windows.",
            @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "SubscribedContent-338393Enabled", 0, "Anúncios e sugestões"),
        new("privacy.tips_windows",
            "Desativar dicas e anúncios flutuantes do Windows",
            "Para notificações promocionais e sugestões de recursos enquanto você usa o PC.",
            @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "SoftLandingEnabled", 0, "Anúncios e sugestões"),
        new("privacy.lockscreen_tips",
            "Desativar curiosidades e anúncios na tela de bloqueio",
            "Remove textos promocionais e dicas exibidas na tela de bloqueio.",
            @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager",
            "RotatingLockScreenOverlayEnabled", 0, "Anúncios e sugestões"),
        new("privacy.bing_search",
            "Desativar busca web do Bing na pesquisa local",
            "Deixa a pesquisa do Menu Iniciar mais rápida e focada nos arquivos e programas do seu PC.",
            @"Software\Microsoft\Windows\CurrentVersion\Search",
            "BingSearchEnabled", 0, "Anúncios e sugestões"),
        new("privacy.copilot_button",
            "Ocultar botão do Copilot na barra de tarefas",
            "Remove o atalho do Microsoft Copilot da barra de tarefas (reversível a qualquer momento).",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
            "ShowCopilotButton", 0, "Anúncios e sugestões")
    ];

    public IReadOnlyList<UserPrivacyToggleState> InspectUserPrivacyToggles(string? sandboxRootPrefix = null)
    {
        if (!string.IsNullOrWhiteSpace(sandboxRootPrefix) && !IsAllowedSandboxPrefix(sandboxRootPrefix))
            throw new ArgumentException("Sandbox prefix inválido.", nameof(sandboxRootPrefix));

        var results = new List<UserPrivacyToggleState>();
        foreach (var spec in SafeUserPrivacyToggles)
        {
            string effectiveSubKey = ResolveUserSubKey(spec.SubKey, sandboxRootPrefix);
            var (exists, rawVal) = ReadRegValue(RegistryHive.CurrentUser, RegistryView.Registry64, effectiveSubKey, spec.ValueName);
            int? curInt = rawVal is int i ? i : null;
            bool optimized = exists && curInt.HasValue && curInt.Value == spec.TargetValue;
            string stateLabel = optimized
                ? "Já otimizado (desativado)"
                : exists
                    ? $"Ativado (valor atual: {curInt?.ToString() ?? rawVal?.ToString() ?? "N/D"})"
                    : "Padrão do Windows (ativado)";

            results.Add(new UserPrivacyToggleState(spec, exists, curInt, optimized, stateLabel));
        }
        return results;
    }

    /// <summary>
    /// Applies explicitly confirmed allowlisted HKCU privacy preferences with pre-write SQLite CAS snapshot
    /// and mandatory independent post-write Registry readback. Zero HKLM writes, 100% reversible.
    /// </summary>
    public UserPrivacyApplyOutcome ApplyUserPrivacyTogglesVerified(
        RecoveryJournalStore journal,
        IReadOnlyCollection<string> toggleIds,
        bool explicitUserConfirmed,
        string? sandboxRootPrefix = null)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(toggleIds);

        if (!explicitUserConfirmed)
            return new(false, 0, 0, 0, "Confirmação explícita obrigatória antes de alterar preferências de privacidade.", []);
        if (!string.IsNullOrWhiteSpace(sandboxRootPrefix) && !IsAllowedSandboxPrefix(sandboxRootPrefix))
            return new(false, 0, 0, toggleIds.Count, "Escopo de sandbox inválido rejeitado por segurança.", []);

        var allowMap = SafeUserPrivacyToggles.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        int applied = 0, already = 0, failed = 0;
        var details = new List<string>();
        var corrId = Guid.NewGuid();

        foreach (string rawId in toggleIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!allowMap.TryGetValue(rawId.Trim(), out var spec))
            {
                failed++;
                details.Add($"{rawId}: rejeitado (fora da lista segura de privacidade).");
                continue;
            }

            string effectiveSubKey = ResolveUserSubKey(spec.SubKey, sandboxRootPrefix);
            var (existedBefore, prevRaw) = ReadRegValue(RegistryHive.CurrentUser, RegistryView.Registry64, effectiveSubKey, spec.ValueName);
            int? prevInt = prevRaw is int pi ? pi : null;
            if (existedBefore && prevInt.HasValue && prevInt.Value == spec.TargetValue)
            {
                already++;
                details.Add($"{spec.SimpleLabel}: já estava otimizado.");
                continue;
            }

            string prevPayload = existedBefore ? $"DWORD:{prevInt?.ToString() ?? prevRaw?.ToString() ?? "0"}" : "ABSENT";
            string targetPayload = $"DWORD:{spec.TargetValue}";

            var snap = RecoverySnapshot.Create(
                corrId,
                spec.Id,
                UserPrivacyScope,
                userSid: null,
                providerVersion: "6.0.3",
                existedBefore: existedBefore,
                valueType: "REG_DWORD",
                previousValue: prevPayload,
                appliedValue: targetPayload,
                rollbackKind: RollbackKind.CompareAndSwap);
            journal.SaveSnapshot(snap);

            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
                using var key = baseKey.CreateSubKey(effectiveSubKey, writable: true);
                if (key is null)
                {
                    failed++;
                    details.Add($"{spec.SimpleLabel}: não foi possível abrir chave do usuário.");
                    continue;
                }

                key.SetValue(spec.ValueName, spec.TargetValue, RegistryValueKind.DWord);

                // Mandatory independent post-write readback
                var (postExists, postRaw) = ReadRegValue(RegistryHive.CurrentUser, RegistryView.Registry64, effectiveSubKey, spec.ValueName);
                bool verified = postExists && postRaw is int postInt && postInt == spec.TargetValue;

                journal.UpsertLedgerEntry(ActionLedgerEntry.Create(
                    actionId: spec.Id,
                    scope: UserPrivacyScope,
                    targetKey: spec.Id,
                    userSid: null,
                    hardwareFingerprint: "hkcu_user",
                    capabilityState: "Supported",
                    planHash: snap.SnapshotId,
                    consentUtc: DateTimeOffset.UtcNow,
                    beforeValue: prevPayload,
                    afterValue: verified ? targetPayload : "DRIFT",
                    durability: ActionDurability.PersistedNative,
                    lifecycleState: verified ? ActionLifecycleState.Persisted : ActionLifecycleState.Failed,
                    owner: "IGNITE",
                    lastKnownGood: prevPayload,
                    failureCount: verified ? 0 : 1,
                    snapshotId: snap.SnapshotId));

                if (verified)
                {
                    applied++;
                    details.Add($"{spec.SimpleLabel}: aplicado e confirmado no Windows.");
                }
                else
                {
                    failed++;
                    details.Add($"{spec.SimpleLabel}: escrita executada mas confirmação divergiu.");
                }
            }
            catch (Exception ex)
            {
                failed++;
                details.Add($"{spec.SimpleLabel}: erro ({ex.Message}).");
            }
        }

        string summary = $"Privacidade aplicada: {applied} ajuste(s) confirmado(s), {already} já otimizado(s), {failed} falha(s).";
        return new UserPrivacyApplyOutcome(failed == 0 && (applied > 0 || already > 0), applied, already, failed, summary, details);
    }

    /// <summary>
    /// Compare-and-Swap restoration of previously applied HKCU privacy preferences.
    /// Restores exact previous DWORD (or removes created value if absent before) ONLY when current value still matches applied value.
    /// </summary>
    public UserPrivacyRestoreOutcome RestoreUserPrivacyTogglesCas(
        RecoveryJournalStore journal,
        bool explicitUserConfirmed,
        string? sandboxRootPrefix = null)
    {
        ArgumentNullException.ThrowIfNull(journal);
        if (!explicitUserConfirmed)
            return new(false, 0, 0, 0, "Confirmação explícita obrigatória para restaurar preferências de privacidade.");
        if (!string.IsNullOrWhiteSpace(sandboxRootPrefix) && !IsAllowedSandboxPrefix(sandboxRootPrefix))
            return new(false, 0, 0, 1, "Escopo de sandbox inválido.");

        var allowMap = SafeUserPrivacyToggles.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        var entries = journal.GetLedgerEntries(200)
            .Where(e => e.Scope == UserPrivacyScope && e.LifecycleState == ActionLifecycleState.Persisted && e.VerifyIntegrity())
            .ToList();

        if (entries.Count == 0)
            return new(true, 0, 0, 0, "Nenhum ajuste de privacidade aplicado pelo IGNITE pendente de restauração.");

        int restored = 0, skippedDrift = 0, failed = 0;

        foreach (var entry in entries)
        {
            if (!allowMap.TryGetValue(entry.ActionId, out var spec))
                continue;

            var snap = !string.IsNullOrWhiteSpace(entry.SnapshotId) ? journal.GetSnapshotById(entry.SnapshotId) : null;
            if (snap is null || !snap.VerifyIntegrity())
                continue;

            string effectiveSubKey = ResolveUserSubKey(spec.SubKey, sandboxRootPrefix);
            var (curExists, curRaw) = ReadRegValue(RegistryHive.CurrentUser, RegistryView.Registry64, effectiveSubKey, spec.ValueName);
            string curPayload = curExists ? $"DWORD:{(curRaw is int ci ? ci.ToString() : curRaw?.ToString() ?? "")}" : "ABSENT";

            // Compare-and-Swap guard: never overwrite changes made manually by the user outside IGNITE!
            if (!string.Equals(curPayload, snap.AppliedValue, StringComparison.OrdinalIgnoreCase))
            {
                skippedDrift++;
                continue;
            }

            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(effectiveSubKey, writable: true);
                if (key is null)
                {
                    failed++;
                    continue;
                }

                bool verified;
                if (!snap.ExistedBefore || string.Equals(snap.PreviousValue, "ABSENT", StringComparison.OrdinalIgnoreCase))
                {
                    key.DeleteValue(spec.ValueName, throwOnMissingValue: false);
                    var (postExists, _) = ReadRegValue(RegistryHive.CurrentUser, RegistryView.Registry64, effectiveSubKey, spec.ValueName);
                    verified = !postExists;
                }
                else
                {
                    int restoreDword = int.TryParse((snap.PreviousValue ?? "").Replace("DWORD:", "", StringComparison.OrdinalIgnoreCase), out int parsed)
                        ? parsed
                        : 1;
                    key.SetValue(spec.ValueName, restoreDword, RegistryValueKind.DWord);
                    var (postExists, postRaw) = ReadRegValue(RegistryHive.CurrentUser, RegistryView.Registry64, effectiveSubKey, spec.ValueName);
                    verified = postExists && postRaw is int pi && pi == restoreDword;
                }

                if (verified)
                {
                    journal.UpsertLedgerEntry(ActionLedgerEntry.Create(
                        actionId: spec.Id,
                        scope: UserPrivacyScope,
                        targetKey: spec.Id,
                        userSid: null,
                        hardwareFingerprint: "hkcu_user",
                        capabilityState: "Supported",
                        planHash: snap.SnapshotId,
                        consentUtc: DateTimeOffset.UtcNow,
                        beforeValue: snap.AppliedValue,
                        afterValue: snap.PreviousValue,
                        durability: ActionDurability.PersistedNative,
                        lifecycleState: ActionLifecycleState.RolledBack,
                        owner: "IGNITE",
                        lastKnownGood: snap.PreviousValue,
                        failureCount: 0,
                        snapshotId: snap.SnapshotId));
                    restored++;
                }
                else
                {
                    failed++;
                }
            }
            catch
            {
                failed++;
            }
        }

        string msg = $"Restauração de privacidade concluída: {restored} restaurado(s), {skippedDrift} preservado(s) por mudança manual, {failed} falha(s).";
        return new UserPrivacyRestoreOutcome(failed == 0, restored, skippedDrift, failed, msg);
    }

    private static string ResolveUserSubKey(string standardSubKey, string? sandboxRootPrefix) =>
        string.IsNullOrWhiteSpace(sandboxRootPrefix)
            ? standardSubKey
            : $@"{sandboxRootPrefix.TrimEnd('\\')}\{standardSubKey.TrimStart('\\')}";

    private static bool IsAllowedSandboxPrefix(string prefix) =>
        prefix.StartsWith(@"Software\IGNITE\TestSandbox\", StringComparison.OrdinalIgnoreCase)
        && !prefix.Contains("..", StringComparison.Ordinal)
        && !prefix.Any(char.IsControl);
    public IReadOnlyList<PrivacyPreferenceItem> InspectPrivacyPreferences()
    {
        var items = new List<PrivacyPreferenceItem>();

        var (policyDiagExists, policyDiagVal) = ReadRegValue(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry");
        var (diagExists, diagVal) = ReadRegValue(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry");

        items.Add(new PrivacyPreferenceItem(
            "Diagnóstico Windows",
            "Dados opcionais de diagnóstico",
            policyDiagExists ? $"Gerenciado por política ({policyDiagVal})" : (diagExists ? $"Nível {diagVal}" : "Padrão do sistema"),
            policyDiagExists,
            "ms-settings:privacy-feedback",
            "Respeita edição e política corporativa/MDM; sem contorno."));

        var (adExists, adVal) = ReadRegValue(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled");
        items.Add(new PrivacyPreferenceItem(
            "Personalização",
            "ID de publicidade do usuário",
            adExists ? (Equals(adVal, 0) ? "Desativado" : "Ativado") : "Ausente (padrão)",
            false,
            "ms-settings:privacy-general",
            "Preferência do usuário; configurável pelo controle oficial do Windows."));

        var (dvrExists, dvrVal) = ReadRegValue(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
        items.Add(new PrivacyPreferenceItem(
            "Captura e Jogos",
            "Gravação em segundo plano (GameDVR)",
            dvrExists ? (Equals(dvrVal, 0) ? "Desativado" : "Ativado") : "Padrão do sistema",
            false,
            "ms-settings:gaming-gamedvr",
            "Dependência de uso; compare A/B antes de alterar."));

        string defenderStatus = ReadServiceStatusSafe("WinDefend");
        items.Add(new PrivacyPreferenceItem(
            "Segurança e Auditoria",
            "Windows Defender, Firewall, UAC e Políticas de Auditoria",
            $"WinDefend: {defenderStatus} (preservado — sem mutação)",
            true,
            "windowsdefender:",
            "Invariante permanente: NEXCORE nunca reduz segurança ou auditoria."));

        return items;
    }

    public IReadOnlyList<RegistryInspectionItem> InspectAllowlistedKeys(RegistryPolicyDocument? policy = null)
    {
        var list = new List<RegistryInspectionItem>();
        string defaultMode = policy?.DefaultMode ?? "deny_write";

        InspectOne(list, "mmcss", "MMCSS — SystemResponsiveness", RegistryHive.LocalMachine, RegistryView.Registry64,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", "read_only", "S04");

        InspectOne(list, "mmcss", "MMCSS — NetworkThrottlingIndex", RegistryHive.LocalMachine, RegistryView.Registry64,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", "read_only (proibido escrever)", "S04");

        InspectOne(list, "diagnostic_preferences", "HAGS — Hardware-Accelerated GPU Scheduling", RegistryHive.LocalMachine, RegistryView.Registry64,
            @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", "read_only", "S11");

        InspectOne(list, "app_local_preferences", "GameDVR — AppCaptureEnabled (HKCU 64-bit)", RegistryHive.CurrentUser, RegistryView.Registry64,
            @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", defaultMode == "deny_write" ? "read_only (deny_write)" : "candidate", "S02");

        InspectOne(list, "diagnostic_preferences", "Telemetria — Política MDM/GPO (HKLM 64-bit)", RegistryHive.LocalMachine, RegistryView.Registry64,
            @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", "read_only (política)", "S11");

        InspectOne(list, "security_audit", "Auditoria — CrashOnAuditFail (somente leitura)", RegistryHive.LocalMachine, RegistryView.Registry64,
            @"SYSTEM\CurrentControlSet\Control\Lsa", "CrashOnAuditFail", "read_only (protegido)", "S05");

        InspectOne(list, "app_local_preferences", "Preferência visual — ClientAreaAnimation (HKCU)", RegistryHive.CurrentUser, RegistryView.Registry64,
            @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "read_only", "S12");

        return list;
    }

    public bool TryOpenOfficialSettingsUri(string uri)
    {
        if (string.IsNullOrWhiteSpace(uri)) return false;
        if (!uri.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) &&
            !uri.StartsWith("windowsdefender:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void InspectOne(
        List<RegistryInspectionItem> target,
        string areaId,
        string displayName,
        RegistryHive hive,
        RegistryView view,
        string subKey,
        string valueName,
        string policyMode,
        string sourceRef)
    {
        string hiveLabel = $"{(hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU")} ({(view == RegistryView.Registry64 ? "64-bit" : "32-bit")})";
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subKey, writable: false);
            if (key is null)
            {
                target.Add(new RegistryInspectionItem(areaId, displayName, hiveLabel, subKey, valueName, false, "Ausente", "<Chave ausente>", policyMode, sourceRef));
                return;
            }

            object? val = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (val is null)
            {
                target.Add(new RegistryInspectionItem(areaId, displayName, hiveLabel, subKey, valueName, false, "Ausente", "<Valor ausente>", policyMode, sourceRef));
                return;
            }

            RegistryValueKind kind = key.GetValueKind(valueName);
            string formatted = val is byte[] bytes ? Convert.ToHexString(bytes) : val.ToString() ?? string.Empty;
            target.Add(new RegistryInspectionItem(areaId, displayName, hiveLabel, subKey, valueName, true, kind.ToString(), formatted, policyMode, sourceRef));
        }
        catch (UnauthorizedAccessException)
        {
            target.Add(new RegistryInspectionItem(areaId, displayName, hiveLabel, subKey, valueName, false, "Acesso negado", "<Sem permissão>", policyMode, sourceRef));
        }
        catch (Exception ex)
        {
            target.Add(new RegistryInspectionItem(areaId, displayName, hiveLabel, subKey, valueName, false, "Erro", ex.Message, policyMode, sourceRef));
        }
    }

    private static (bool Exists, object? Value) ReadRegValue(RegistryHive hive, RegistryView view, string subKey, string valueName)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subKey, writable: false);
            object? val = key?.GetValue(valueName);
            return (val is not null, val);
        }
        catch
        {
            return (false, null);
        }
    }

    private static string ReadServiceStatusSafe(string serviceName)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            return sc.Status.ToString();
        }
        catch
        {
            return "Indisponível";
        }
    }
}
