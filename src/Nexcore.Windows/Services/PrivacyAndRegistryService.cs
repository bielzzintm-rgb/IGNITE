using System.Diagnostics;
using System.ServiceProcess;
using Microsoft.Win32;
using Nexcore.Core.Catalog;

namespace Nexcore.Windows.Services;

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
