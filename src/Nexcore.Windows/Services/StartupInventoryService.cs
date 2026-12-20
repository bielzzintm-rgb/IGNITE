using Microsoft.Win32;
using Nexcore.Core.Contracts;
using Nexcore.Core.Safety;

namespace Nexcore.Windows.Services;

public sealed record StartupEntryInfo(
    string Name,
    string SourceLocation,
    string Scope,
    string CommandPreview,
    bool IsProtected,
    string StatusLabel,
    bool IsEnabled = true);

public sealed record StartupMutationOutcome(
    bool Succeeded,
    bool VerifiedByReadback,
    ActionLifecycleState State,
    string ValueName,
    string? BeforeCommand,
    string? AfterState,
    string Summary);

/// <summary>
/// Inventory and verified opt-in HKCU Run preference manager (F06, AC07).
/// Supports isolated subkey override for safe E2E testing without mutating host startup entries.
/// </summary>
public sealed class StartupInventoryService
{
    public const string DefaultHkcuRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultDisabledBackupSubKey = @"Software\IGNITE\DisabledStartupBackup";

    public IReadOnlyList<StartupEntryInfo> GetStartupItems()
    {
        var items = new List<StartupEntryInfo>();
        ReadRegistryRunKey(RegistryHive.CurrentUser, RegistryView.Registry64, DefaultHkcuRunSubKey, "HKCU\\Run", "Usuário", items, isEnabled: true);
        ReadRegistryRunKey(RegistryHive.CurrentUser, RegistryView.Registry64, DefaultDisabledBackupSubKey, "HKCU\\Run (Desativado pelo IGNITE)", "Usuário", items, isEnabled: false);
        ReadRegistryRunKey(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM\\Run (64-bit)", "Máquina", items, isEnabled: true);
        ReadRegistryRunKey(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM\\Run (32-bit)", "Máquina", items, isEnabled: true);
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Pasta Inicializar (Usuário)", "Usuário", items);
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Pasta Inicializar (Comum)", "Máquina", items);
        return items.OrderBy(i => i.Scope).ThenBy(i => i.Name).ToList();
    }

    /// <summary>
    /// Disables or re-enables a non-protected HKCU Run startup value with backup, Compare-and-Swap guard,
    /// and mandatory independent registry readback (F06, AC07).
    /// </summary>
    public StartupMutationOutcome SetHkcuStartupEnabledVerified(
        string valueName,
        bool enable,
        string? expectedCurrentCommand = null,
        string? runSubKeyOverride = null,
        string? backupSubKeyOverride = null)
    {
        if (string.IsNullOrWhiteSpace(valueName))
        {
            return new StartupMutationOutcome(false, false, ActionLifecycleState.Blocked, valueName ?? "", null, null,
                "Nome do item de inicialização obrigatório.");
        }

        string runSubKey = string.IsNullOrWhiteSpace(runSubKeyOverride) ? DefaultHkcuRunSubKey : runSubKeyOverride;
        string backupSubKey = string.IsNullOrWhiteSpace(backupSubKeyOverride) ? DefaultDisabledBackupSubKey : backupSubKeyOverride;

        try
        {
            if (!enable)
            {
                using var runKey = Registry.CurrentUser.OpenSubKey(runSubKey, writable: true);
                if (runKey is null)
                {
                    return new StartupMutationOutcome(false, false, ActionLifecycleState.Unavailable, valueName, null, null,
                        $"Chave de registro '{runSubKey}' não encontrada.");
                }

                // M-10 fix: preserve REG_EXPAND_SZ without expanding env vars
                object? rawObj = runKey.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                string? currentCmd = rawObj?.ToString();
                if (currentCmd is null)
                {
                    return new StartupMutationOutcome(false, false, ActionLifecycleState.Unavailable, valueName, null, null,
                        $"Item '{valueName}' não existe em HKCU\\{runSubKey}.");
                }

                RegistryValueKind valKind = runKey.GetValueKind(valueName);
                if (IsProtectedStartup(valueName, currentCmd))
                {
                    return new StartupMutationOutcome(false, false, ActionLifecycleState.Blocked, valueName, currentCmd, null,
                        $"Item '{valueName}' é protegido por política de segurança/sistema (AC07).");
                }

                if (expectedCurrentCommand is not null && !string.Equals(currentCmd, expectedCurrentCommand, StringComparison.Ordinal))
                {
                    return new StartupMutationOutcome(false, false, ActionLifecycleState.Drifted, valueName, currentCmd, null,
                        "Compare-and-Swap falhou: comando atual no Registro difere do snapshot.");
                }

                using (var backupKey = Registry.CurrentUser.CreateSubKey(backupSubKey, writable: true))
                {
                    backupKey.SetValue(valueName, currentCmd, valKind is RegistryValueKind.ExpandString ? RegistryValueKind.ExpandString : RegistryValueKind.String);
                }

                runKey.DeleteValue(valueName, throwOnMissingValue: false);

                // Independent readback
                using var verifyRun = Registry.CurrentUser.OpenSubKey(runSubKey, writable: false);
                using var verifyBackup = Registry.CurrentUser.OpenSubKey(backupSubKey, writable: false);
                bool removedFromRun = verifyRun?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is null;
                bool savedInBackup = string.Equals(verifyBackup?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString(), currentCmd, StringComparison.Ordinal);

                bool ok = removedFromRun && savedInBackup;
                return new StartupMutationOutcome(
                    ok, ok,
                    ok ? ActionLifecycleState.Persisted : ActionLifecycleState.Failed,
                    valueName,
                    currentCmd,
                    ok ? "Disabled (BackedUp)" : "ReadbackMismatch",
                    ok
                        ? $"Item '{valueName}' desativado da inicialização HKCU e preservado para reversão."
                        : $"Falha na verificação pós-escrita para '{valueName}'.");
            }
            else
            {
                using var backupKey = Registry.CurrentUser.OpenSubKey(backupSubKey, writable: true);
                string? backedUpCmd = backupKey?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString();
                if (string.IsNullOrWhiteSpace(backedUpCmd))
                {
                    return new StartupMutationOutcome(false, false, ActionLifecycleState.Unavailable, valueName, null, null,
                        $"Backup de restauração não encontrado para '{valueName}'.");
                }

                // H-01 fix: enforce IsProtectedStartup + CAS check on restore AND delete backup ONLY after verified readback
                if (IsProtectedStartup(valueName, backedUpCmd))
                {
                    return new StartupMutationOutcome(false, false, ActionLifecycleState.Blocked, valueName, null, null,
                        $"Restauração bloqueada: '{valueName}' corresponde a entrada protegida.");
                }

                RegistryValueKind valKind = backupKey!.GetValueKind(valueName);
                using (var runKey = Registry.CurrentUser.CreateSubKey(runSubKey, writable: true))
                {
                    string? existingInRun = runKey.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString();
                    if (existingInRun is not null && !string.Equals(existingInRun, backedUpCmd, StringComparison.Ordinal))
                    {
                        return new StartupMutationOutcome(false, false, ActionLifecycleState.Drifted, valueName, existingInRun, backedUpCmd,
                            $"Compare-and-Swap detectou valor externo em HKCU\\{runSubKey}\\{valueName}; restauração suspensa.");
                    }
                    runKey.SetValue(valueName, backedUpCmd, valKind is RegistryValueKind.ExpandString ? RegistryValueKind.ExpandString : RegistryValueKind.String);
                }

                using var verifyRun = Registry.CurrentUser.OpenSubKey(runSubKey, writable: false);
                string? readback = verifyRun?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString();
                bool ok = string.Equals(readback, backedUpCmd, StringComparison.Ordinal);
                if (ok)
                {
                    backupKey.DeleteValue(valueName, throwOnMissingValue: false);
                }

                return new StartupMutationOutcome(
                    ok, ok,
                    ok ? ActionLifecycleState.RolledBack : ActionLifecycleState.Failed,
                    valueName,
                    "Disabled (BackedUp)",
                    readback,
                    ok
                        ? $"Item '{valueName}' restaurado na inicialização HKCU e confirmado via readback."
                        : $"Falha no readback ao restaurar '{valueName}'.");
            }
        }
        catch (Exception ex)
        {
            return new StartupMutationOutcome(false, false, ActionLifecycleState.Failed, valueName, null, null,
                $"Erro ao modificar inicialização HKCU: {ex.Message}");
        }
    }

    private static void ReadRegistryRunKey(
        RegistryHive hive, RegistryView view, string subKey,
        string sourceLabel, string scope, List<StartupEntryInfo> target, bool isEnabled)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subKey, writable: false);
            if (key is null) return;

            foreach (string valueName in key.GetValueNames())
            {
                string raw = key.GetValue(valueName)?.ToString() ?? string.Empty;
                bool isProtected = IsProtectedStartup(valueName, raw);
                string status = isProtected
                    ? "Protegido (segurança/sistema)"
                    : isEnabled ? "Ativo (elegível para revisão)" : "Desativado (reversível)";
                target.Add(new StartupEntryInfo(valueName, sourceLabel, scope, raw, isProtected, status, isEnabled));
            }
        }
        catch { /* Access denied or missing key handled gracefully */ }
    }

    private static void ReadStartupFolder(string folder, string sourceLabel, string scope, List<StartupEntryInfo> target)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
            foreach (string file in Directory.GetFiles(folder))
            {
                string name = Path.GetFileName(file);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                bool isProtected = IsProtectedStartup(name, file);
                target.Add(new StartupEntryInfo(name, sourceLabel, scope, file, isProtected, isProtected ? "Protegido" : "Ativo (atalho)", true));
            }
        }
        catch { /* skip inaccessible folder */ }
    }

    public static bool IsProtectedStartup(string name, string command)
    {
        if (SafetyPolicy.IsProtectedProcess(name)) return true;
        string combined = $"{name} {command}";
        return combined.Contains("SecurityHealth", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Defender", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Windows Security", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("vgtray", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("MsMpEng", StringComparison.OrdinalIgnoreCase);
    }
}
