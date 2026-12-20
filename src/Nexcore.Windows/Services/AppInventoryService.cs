using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Nexcore.Core.Contracts;
using Nexcore.Core.Safety;

namespace Nexcore.Windows.Services;

public sealed record InstalledAppInfo(
    string IdentityKey,
    string DisplayName,
    string Publisher,
    string Version,
    string Scope,
    string SourceType,
    bool IsProtected,
    bool HasOfficialUninstaller,
    AppRemovalState RemovalState,
    string CategoryTag,
    string SafetyStatus,
    string? UninstallCommand = null)
{
    public string RemovalStateLabel => RemovalState switch
    {
        AppRemovalState.Removable => "Removível",
        AppRemovalState.ModifyOnly => "Somente modificar",
        AppRemovalState.Protected => "Protegido",
        AppRemovalState.Managed => "Gerenciado",
        _ => "Desconhecido"
    };
}

public sealed record AppUninstallReview(
    InstalledAppInfo Target,
    string OfficialMethod,
    string EligibilityLabel,
    bool CanProceedWhenApproved,
    string RiskNotice,
    string RecoveryNotice,
    IReadOnlyList<string> PolicyChecks);

/// <summary>
/// Read-only Win32/MSI + Current-User AppX installed applications inventory (F12, AP01, AC08, AC13, AC69-AC70).
/// Classifies every app via IgnitePolicyContracts.ClassifyAppRemoval; preserves WebView2, Defender, Shell,
/// and never forces Edge removal or spoofs region (app_removal_policy.json: default=inventory_only).
/// </summary>
public sealed class AppInventoryService
{
    public IReadOnlyList<InstalledAppInfo> GetInstalledApplications()
    {
        var list = new List<InstalledAppInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ReadUninstallKey(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "Máquina (64-bit)", list, seen);
        ReadUninstallKey(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", "Máquina (32-bit)", list, seen);
        ReadUninstallKey(RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Uninstall", "Usuário", list, seen);
        ReadCurrentUserAppxRegistry(list, seen);

        return list.OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public IReadOnlyList<InstalledAppInfo> GetDebloatCandidates()
    {
        var all = GetInstalledApplications();
        var results = new List<InstalledAppInfo>();
        foreach (var app in all)
        {
            if (app.RemovalState == AppRemovalState.Protected)
            {
                results.Add(app with { CategoryTag = "Protegido", SafetyStatus = "Bloqueado (componente essencial / WebView2)" });
            }
            else if (IsOptionalConsumerApp(app.DisplayName, app.Publisher))
            {
                results.Add(app with { CategoryTag = "Opcional", SafetyStatus = "Elegível para revisão individual (R2 • desinstalador oficial)" });
            }
        }
        return results.OrderBy(r => r.IsProtected).ThenBy(r => r.DisplayName).ToList();
    }

    public static AppUninstallReview BuildUninstallReview(InstalledAppInfo app)
    {
        ArgumentNullException.ThrowIfNull(app);

        string method = app.SourceType switch
        {
            "AppX/MSIX" => "AppX / usuário atual (identidade exata de pacote)",
            _ when app.UninstallCommand?.Contains("msiexec", StringComparison.OrdinalIgnoreCase) == true => "MSI Product Code oficial",
            _ when app.HasOfficialUninstaller => "Desinstalador Win32 oficial registrado",
            _ => "Somente inventário (sem desinstalador oficial)"
        };

        var checks = new List<string>
        {
            $"Identidade: {app.IdentityKey} | Escopo: {app.Scope}",
            $"Classificação oficial: {app.RemovalStateLabel} ({app.SafetyStatus})",
            "WebView2 e componentes do Shell são estritamente protegidos contra remoção.",
            "Microsoft Edge: somente desinstalável quando a build/edição/região atual expõe capacidade oficial; sem override ou spoofing.",
            "Política de entrega (app_removal_policy.json): default=inventory_only, approved_targets=[] — execução destrutiva aguarda homologação em VM."
        };

        return new AppUninstallReview(
            app,
            method,
            app.RemovalStateLabel,
            CanProceedWhenApproved: app.RemovalState == AppRemovalState.Removable,
            RiskNotice: app.RemovalState == AppRemovalState.Removable
                ? "R2 — Dados locais do aplicativo podem ser afetados; sem rollback automático garantido."
                : "Operação bloqueada pela classificação de segurança/política deste item.",
            RecoveryNotice: "Reinstalação manual via Microsoft Store, WinGet ou instalador oficial do fornecedor.",
            checks);
    }

    private static void ReadUninstallKey(
        RegistryHive hive, RegistryView view, string subKey, string scope,
        List<InstalledAppInfo> target, HashSet<string> seen)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subKey, writable: false);
            if (key is null) return;

            foreach (string childName in key.GetSubKeyNames())
            {
                try
                {
                    using var sub = key.OpenSubKey(childName, writable: false);
                    if (sub is null) continue;

                    string? name = sub.GetValue("DisplayName")?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    object? sysComp = sub.GetValue("SystemComponent");
                    if (sysComp is int sc && sc == 1) continue;

                    string publisher = sub.GetValue("Publisher")?.ToString()?.Trim() ?? "Desconhecido";
                    string version = sub.GetValue("DisplayVersion")?.ToString()?.Trim() ?? "N/D";
                    string? uninstall = sub.GetValue("UninstallString")?.ToString()?.Trim();
                    string? modify = sub.GetValue("ModifyPath")?.ToString()?.Trim();
                    bool noRemove = sub.GetValue("NoRemove") is int nr && nr == 1;
                    bool noModify = sub.GetValue("NoModify") is int nm && nm == 1;

                    string identity = $"win32:{scope}:{childName}";
                    string dedupe = $"{name}|{version}|{scope}";
                    if (!seen.Add(dedupe)) continue;

                    bool isWebView = name.Contains("WebView2", StringComparison.OrdinalIgnoreCase);
                    bool isEdge = name.Equals("Microsoft Edge", StringComparison.OrdinalIgnoreCase);
                    bool isProtected = SafetyPolicy.IsProtectedPackage(name)
                        || isWebView
                        || name.Equals("Microsoft Edge Update", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("Visual C++", StringComparison.OrdinalIgnoreCase)
                        || name.Contains(".NET", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("Windows Desktop Runtime", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("Defender", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("Windows Security", StringComparison.OrdinalIgnoreCase);

                    bool? officialRemoval;
                    bool? modifyOnly;
                    bool managed = false;

                    if (isEdge)
                    {
                        // AC70: Edge removable only when current build/edition exposes official uninstall (not NoRemove)
                        bool hasRealUninstall = !noRemove && !string.IsNullOrWhiteSpace(uninstall);
                        officialRemoval = hasRealUninstall;
                        modifyOnly = !hasRealUninstall && !noModify && !string.IsNullOrWhiteSpace(modify);
                    }
                    else
                    {
                        managed = noRemove && noModify && !isProtected;
                        officialRemoval = !noRemove && !string.IsNullOrWhiteSpace(uninstall);
                        modifyOnly = noRemove && !noModify && !string.IsNullOrWhiteSpace(modify);
                    }

                    var removalState = IgnitePolicyContracts.ClassifyAppRemoval(
                        protectedComponent: isProtected,
                        managed: managed,
                        officialRemoval: officialRemoval,
                        modifyOnly: modifyOnly);

                    string status = isWebView
                        ? "Protegido (WebView2 preservado)"
                        : isEdge
                            ? (removalState == AppRemovalState.Removable
                                ? "Removível oficialmente nesta build/região (revisar R2)"
                                : "Somente modificar nesta instalação (sem remoção forçada)")
                            : removalState switch
                            {
                                AppRemovalState.Protected => "Protegido (runtime/sistema)",
                                AppRemovalState.Managed => "Gerenciado / bloqueado por política",
                                AppRemovalState.Removable => "Desinstalador oficial disponível (R2)",
                                AppRemovalState.ModifyOnly => "Somente modificar/reparar",
                                _ => "Somente inventário"
                            };

                    target.Add(new InstalledAppInfo(
                        identity,
                        name,
                        publisher,
                        version,
                        scope,
                        uninstall?.Contains("msiexec", StringComparison.OrdinalIgnoreCase) == true ? "MSI" : "Win32",
                        removalState == AppRemovalState.Protected,
                        removalState == AppRemovalState.Removable,
                        removalState,
                        removalState == AppRemovalState.Protected ? "Sistema/Runtime" : "Aplicativo",
                        status,
                        uninstall));
                }
                catch { /* skip single entry */ }
            }
        }
        catch { /* skip inaccessible hive */ }
    }

    private static void ReadCurrentUserAppxRegistry(List<InstalledAppInfo> target, HashSet<string> seen)
    {
        try
        {
            const string appxPath = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
            using var key = Registry.CurrentUser.OpenSubKey(appxPath, writable: false);
            if (key is null) return;

            foreach (string fullName in key.GetSubKeyNames())
            {
                try
                {
                    // Format: PackageName_Version_Arch_ResourceId_PublisherId
                    string[] parts = fullName.Split('_');
                    if (parts.Length < 2) continue;

                    string pkgName = parts[0];
                    string version = parts[1];

                    // Filter out pure framework/runtime clutter except notable system or optional consumer apps
                    bool isConsumer = IsOptionalConsumerApp(pkgName, pkgName);
                    bool isProtected = SafetyPolicy.IsProtectedPackage(pkgName)
                        || pkgName.Contains("WebView2", StringComparison.OrdinalIgnoreCase)
                        || pkgName.Contains("WindowsStore", StringComparison.OrdinalIgnoreCase)
                        || pkgName.Contains("SecHealthUI", StringComparison.OrdinalIgnoreCase)
                        || pkgName.Contains("ShellExperience", StringComparison.OrdinalIgnoreCase)
                        || pkgName.Contains("PeopleExperienceHost", StringComparison.OrdinalIgnoreCase)
                        || pkgName.Contains("XboxGameCallableUI", StringComparison.OrdinalIgnoreCase)
                        || pkgName.Contains("XboxIdentityProvider", StringComparison.OrdinalIgnoreCase)
                        || pkgName.StartsWith("Microsoft.UI.", StringComparison.OrdinalIgnoreCase)
                        || pkgName.StartsWith("Microsoft.VCLibs", StringComparison.OrdinalIgnoreCase)
                        || pkgName.StartsWith("Microsoft.NET.", StringComparison.OrdinalIgnoreCase);

                    if (!isConsumer && !isProtected) continue;

                    string display = FormatAppxFriendlyName(pkgName);
                    string dedupe = $"{display}|AppX|Usuário";
                    if (!seen.Add(dedupe)) continue;

                    var state = IgnitePolicyContracts.ClassifyAppRemoval(
                        protectedComponent: isProtected,
                        managed: false,
                        officialRemoval: isConsumer && !isProtected,
                        modifyOnly: false);

                    target.Add(new InstalledAppInfo(
                        $"appx:user:{fullName}",
                        display,
                        pkgName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ? "Microsoft" : "Microsoft Store / Terceiro",
                        version,
                        "Usuário atual (AppX)",
                        "AppX/MSIX",
                        state == AppRemovalState.Protected,
                        state == AppRemovalState.Removable,
                        state,
                        state == AppRemovalState.Protected ? "Sistema/AppX" : "Opcional (AppX)",
                        state == AppRemovalState.Protected
                            ? "Protegido (componente essencial Windows)"
                            : "Removível no usuário atual (identidade exata, R2)"));
                }
                catch { /* skip single entry */ }
            }
        }
        catch { /* AppX registry unavailable */ }
    }

    private static string FormatAppxFriendlyName(string packageName)
    {
        if (packageName.Contains("Copilot", StringComparison.OrdinalIgnoreCase)) return "Microsoft Copilot";
        if (packageName.Contains("Clipchamp", StringComparison.OrdinalIgnoreCase)) return "Clipchamp (Editor de vídeo)";
        if (packageName.Contains("BingNews", StringComparison.OrdinalIgnoreCase)) return "Microsoft Notícias (Bing News)";
        if (packageName.Contains("BingWeather", StringComparison.OrdinalIgnoreCase)) return "Clima (Bing Weather)";
        if (packageName.Contains("BingSearch", StringComparison.OrdinalIgnoreCase)) return "Pesquisa Web Bing";
        if (packageName.Contains("BingFinance", StringComparison.OrdinalIgnoreCase)) return "Finanças (Bing)";
        if (packageName.Contains("BingSports", StringComparison.OrdinalIgnoreCase)) return "Esportes (Bing)";
        if (packageName.Contains("MicrosoftSolitaireCollection", StringComparison.OrdinalIgnoreCase)) return "Microsoft Solitaire (Paciência)";
        if (packageName.Contains("549981C3F5F10", StringComparison.OrdinalIgnoreCase) || packageName.Contains("Cortana", StringComparison.OrdinalIgnoreCase)) return "Cortana (legado)";
        if (packageName.Contains("Getstarted", StringComparison.OrdinalIgnoreCase)) return "Dicas do Windows (Microsoft Tips)";
        if (packageName.Contains("WindowsFeedbackHub", StringComparison.OrdinalIgnoreCase)) return "Hub de Feedback Microsoft";
        if (packageName.Contains("MicrosoftOfficeHub", StringComparison.OrdinalIgnoreCase)) return "Atalho Microsoft 365 (Office Hub)";
        if (packageName.Contains("WindowsMaps", StringComparison.OrdinalIgnoreCase)) return "Mapas do Windows";
        if (packageName.Contains("PowerAutomateDesktop", StringComparison.OrdinalIgnoreCase)) return "Power Automate Desktop";
        if (packageName.Contains("QuickAssist", StringComparison.OrdinalIgnoreCase)) return "Assistência Rápida";
        if (packageName.Contains("MixedReality", StringComparison.OrdinalIgnoreCase)) return "Portal de Realidade Mista";
        if (packageName.Contains("3DBuilder", StringComparison.OrdinalIgnoreCase) || packageName.Contains("Microsoft3DViewer", StringComparison.OrdinalIgnoreCase)) return "Visualizador 3D Microsoft";
        if (packageName.Contains("SkypeApp", StringComparison.OrdinalIgnoreCase)) return "Skype";
        if (packageName.Contains("GamingApp", StringComparison.OrdinalIgnoreCase)) return "Xbox App";
        if (packageName.Contains("XboxGameOverlay", StringComparison.OrdinalIgnoreCase)) return "Xbox Game Bar";
        if (packageName.Contains("WindowsStore", StringComparison.OrdinalIgnoreCase)) return "Microsoft Store";
        if (packageName.Contains("SecHealthUI", StringComparison.OrdinalIgnoreCase)) return "Segurança do Windows";
        return packageName;
    }

    public sealed record AppUninstallExecutionOutcome(
        bool Succeeded,
        bool VerifiedRemoved,
        ActionLifecycleState State,
        string IdentityKey,
        int? ExitCode,
        string MethodUsed,
        string Summary);

    private static readonly Regex MsiGuidRegex = new(
        @"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}",
        RegexOptions.Compiled);

    private static readonly Regex StrictAppxFullNameRegex = new(
        @"\A[A-Za-z0-9\.\-_]{3,160}\z",
        RegexOptions.Compiled);

    private static readonly HashSet<string> ForbiddenUninstallInterpreters = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe", "mshta.exe", "rundll32.exe", "regsvr32.exe"
    };

    /// <summary>
    /// Executes official uninstallation for a single explicitly confirmed Removable application
    /// (MSI ProductCode, registered Win32 uninstaller executable, or exact current-user AppX package)
    /// and verifies removal by re-scanning inventory (F12, AP01, AC69).
    /// NEVER deletes folders manually, NEVER touches WebView2/Protected/ModifyOnly apps, NEVER injects shell commands.
    /// </summary>
    public async Task<AppUninstallExecutionOutcome> ExecuteOfficialUninstallAsync(
        InstalledAppInfo app,
        bool explicitUserConfirmed,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (!explicitUserConfirmed)
        {
            return new AppUninstallExecutionOutcome(false, false, ActionLifecycleState.AwaitingConfirmation,
                app.IdentityKey, null, "None", "Confirmação explícita obrigatória antes da desinstalação R2.");
        }

        if (app.IsProtected || app.RemovalState != AppRemovalState.Removable)
        {
            return new AppUninstallExecutionOutcome(false, false, ActionLifecycleState.Blocked,
                app.IdentityKey, null, "BlockedByPolicy",
                $"Remoção bloqueada: '{app.DisplayName}' possui classificação '{app.RemovalStateLabel}' (WebView2/Protegido/ModifyOnly).");
        }

        // Current-user AppX removal via exact validated PackageFullName (no shell interpolation)
        if (string.Equals(app.SourceType, "AppX/MSIX", StringComparison.OrdinalIgnoreCase) &&
            app.IdentityKey.StartsWith("appx:user:", StringComparison.OrdinalIgnoreCase))
        {
            string fullName = app.IdentityKey["appx:user:".Length..];
            if (!StrictAppxFullNameRegex.IsMatch(fullName))
            {
                return new AppUninstallExecutionOutcome(false, false, ActionLifecycleState.Blocked,
                    app.IdentityKey, null, "AppX", "Identidade de pacote AppX contém caracteres inválidos.");
            }

            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add($"Remove-AppxPackage -Package '{fullName}' -ErrorAction Stop");

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return new AppUninstallExecutionOutcome(false, false, ActionLifecycleState.Failed,
                    app.IdentityKey, null, "AppX", "Não foi possível iniciar o processo de remoção AppX.");
            }

            // H-07 fix: drain stdout & stderr concurrently BEFORE WaitForExitAsync to prevent pipe buffer deadlocks
            var outTask = proc.StandardOutput.ReadToEndAsync(cancellationToken);
            var errTask = proc.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(outTask, errTask, proc.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
            string stderr = errTask.Result;

            bool stillInstalled = GetInstalledApplications()
                .Any(a => string.Equals(a.IdentityKey, app.IdentityKey, StringComparison.OrdinalIgnoreCase));
            bool verifiedRemoved = proc.ExitCode == 0 && !stillInstalled;

            return new AppUninstallExecutionOutcome(
                verifiedRemoved,
                verifiedRemoved,
                verifiedRemoved ? ActionLifecycleState.Persisted : ActionLifecycleState.Failed,
                app.IdentityKey,
                proc.ExitCode,
                "Remove-AppxPackage (usuário atual)",
                verifiedRemoved
                    ? $"Pacote AppX '{app.DisplayName}' removido e ausência confirmada no inventário."
                    : $"Remoção AppX retornou código {proc.ExitCode}. {(string.IsNullOrWhiteSpace(stderr) ? "" : stderr.Trim())}");
        }

        // H-06 fix: re-read live UninstallString from Registry for app.IdentityKey, reject interpreters, UNC, relative & reparse paths
        string? authoritativeUninstall = ReReadAuthoritativeUninstallCommand(app.IdentityKey) ?? app.UninstallCommand;
        if (string.IsNullOrWhiteSpace(authoritativeUninstall))
        {
            return new AppUninstallExecutionOutcome(false, false, ActionLifecycleState.Unavailable,
                app.IdentityKey, null, "None", "Aplicativo não expõe UninstallString oficial registrado.");
        }

        // Case 1: MSI ProductCode
        var msiMatch = MsiGuidRegex.Match(authoritativeUninstall);
        if (authoritativeUninstall.Contains("msiexec", StringComparison.OrdinalIgnoreCase) && msiMatch.Success)
        {
            string productCode = msiMatch.Value;
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "msiexec.exe"),
                UseShellExecute = false
            };
            psi.ArgumentList.Add("/x");
            psi.ArgumentList.Add(productCode);
            psi.ArgumentList.Add("/qb");

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return new AppUninstallExecutionOutcome(false, false, ActionLifecycleState.Failed,
                    app.IdentityKey, null, "MSI", "Falha ao iniciar msiexec.exe.");
            }
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            bool stillInstalled = GetInstalledApplications()
                .Any(a => string.Equals(a.IdentityKey, app.IdentityKey, StringComparison.OrdinalIgnoreCase));
            bool ok = (proc.ExitCode is 0 or 3010) && !stillInstalled;
            var state = proc.ExitCode == 3010 ? ActionLifecycleState.PendingRestart
                : ok ? ActionLifecycleState.Persisted : ActionLifecycleState.Failed;

            return new AppUninstallExecutionOutcome(
                ok || proc.ExitCode == 3010,
                !stillInstalled,
                state,
                app.IdentityKey,
                proc.ExitCode,
                $"msiexec /x {productCode}",
                state == ActionLifecycleState.PendingRestart
                    ? $"Desinstalação MSI concluída (código 3010); reinicialização pendente."
                    : ok
                        ? $"Aplicativo '{app.DisplayName}' removido via MSI oficial e confirmado ausente no inventário."
                        : $"Desinstalador MSI finalizou com código {proc.ExitCode} (cancelado ou ainda presente).");
        }

        // Case 2: Registered Win32 uninstaller binary (strictly fully-qualified local non-reparse non-interpreter binary)
        if (!TrySplitExecutableAndArgs(authoritativeUninstall, out string exePath, out string exeArgs) ||
            !Path.IsPathFullyQualified(exePath) ||
            exePath.StartsWith(@"\\", StringComparison.Ordinal) ||
            !File.Exists(exePath) ||
            new FileInfo(exePath).Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            ForbiddenUninstallInterpreters.Contains(Path.GetFileName(exePath)))
        {
            return new AppUninstallExecutionOutcome(false, false, ActionLifecycleState.Blocked,
                app.IdentityKey, null, "Win32", "Desinstalador rejeitado por política de segurança (caminho inválido, UNC, reparse ou interpretador de shell).");
        }

        var win32Psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = exeArgs,
            UseShellExecute = false
        };

        using var win32Proc = Process.Start(win32Psi);
        if (win32Proc is null)
        {
            return new AppUninstallExecutionOutcome(false, false, ActionLifecycleState.Failed,
                app.IdentityKey, null, "Win32", "Não foi possível iniciar o desinstalador oficial.");
        }
        await win32Proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        bool stillPresent = GetInstalledApplications()
            .Any(a => string.Equals(a.IdentityKey, app.IdentityKey, StringComparison.OrdinalIgnoreCase));
        bool removed = !stillPresent;

        return new AppUninstallExecutionOutcome(
            removed,
            removed,
            removed ? ActionLifecycleState.Persisted : ActionLifecycleState.Failed,
            app.IdentityKey,
            win32Proc.ExitCode,
            Path.GetFileName(exePath),
            removed
                ? $"Desinstalador oficial '{Path.GetFileName(exePath)}' concluiu e o item não consta mais no inventário."
                : $"Desinstalador finalizou (código {win32Proc.ExitCode}), mas o aplicativo permanece no inventário (possivelmente cancelado).");
    }

    public static bool TrySplitExecutableAndArgs(string rawCommand, out string executable, out string arguments)
    {
        executable = string.Empty;
        arguments = string.Empty;
        if (string.IsNullOrWhiteSpace(rawCommand)) return false;

        string trimmed = rawCommand.Trim();
        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            if (endQuote <= 1) return false;
            executable = Environment.ExpandEnvironmentVariables(trimmed[1..endQuote]);
            arguments = trimmed[(endQuote + 1)..].Trim();
            return !string.IsNullOrWhiteSpace(executable);
        }

        // H-06 fix: probe all ".exe" occurrences longest-existing-first instead of first IndexOf(".exe")
        int searchFrom = 0;
        while (searchFrom < trimmed.Length)
        {
            int exeIdx = trimmed.IndexOf(".exe", searchFrom, StringComparison.OrdinalIgnoreCase);
            if (exeIdx <= 0) break;
            int end = exeIdx + 4;
            if (end == trimmed.Length || char.IsWhiteSpace(trimmed[end]))
            {
                string cand = Environment.ExpandEnvironmentVariables(trimmed[..end].Trim());
                if (File.Exists(cand))
                {
                    executable = cand;
                    arguments = trimmed[end..].Trim();
                    return true;
                }
            }
            searchFrom = end;
        }

        return false;
    }

    private static string? ReReadAuthoritativeUninstallCommand(string identityKey)
    {
        if (string.IsNullOrWhiteSpace(identityKey) || !identityKey.StartsWith("win32:", StringComparison.OrdinalIgnoreCase))
            return null;
        string[] parts = identityKey.Split(':', 3);
        if (parts.Length != 3) return null;
        string scope = parts[1];
        string childName = parts[2];

        var (hive, view, path) = scope switch
        {
            "Máquina (64-bit)" => (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            "Máquina (32-bit)" => (RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            "Usuário" => (RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            _ => (RegistryHive.CurrentUser, RegistryView.Registry64, string.Empty)
        };
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var sub = baseKey.OpenSubKey($@"{path}\{childName}", writable: false);
            return sub?.GetValue("UninstallString")?.ToString()?.Trim();
        }
        catch { return null; }
    }

    /// <summary>
    /// Curated safe consumer bloatware list based on Raphire Win11Debloat &amp; Chris Titus WinUtil:
    /// removable via official user-scoped AppX/Win32 uninstaller, reinstallable via Microsoft Store,
    /// NEVER touching WebView2, Store, Security, ShellExperience, or PeopleExperienceHost.
    /// </summary>
    public static bool IsSafeRecommendedBloatApp(InstalledAppInfo app)
    {
        if (app.IsProtected || app.RemovalState != AppRemovalState.Removable)
            return false;
        string key = $"{app.IdentityKey} {app.DisplayName}";
        if (key.Contains("PeopleExperienceHost", StringComparison.OrdinalIgnoreCase))
            return false;

        return key.Contains("Copilot", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Clipchamp", StringComparison.OrdinalIgnoreCase)
            || key.Contains("BingNews", StringComparison.OrdinalIgnoreCase)
            || key.Contains("BingWeather", StringComparison.OrdinalIgnoreCase)
            || key.Contains("BingSearch", StringComparison.OrdinalIgnoreCase)
            || key.Contains("BingFinance", StringComparison.OrdinalIgnoreCase)
            || key.Contains("BingSports", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Solitaire", StringComparison.OrdinalIgnoreCase)
            || key.Contains("549981C3F5F10", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Cortana", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Getstarted", StringComparison.OrdinalIgnoreCase)
            || key.Contains("WindowsFeedbackHub", StringComparison.OrdinalIgnoreCase)
            || key.Contains("MicrosoftOfficeHub", StringComparison.OrdinalIgnoreCase)
            || key.Contains("WindowsMaps", StringComparison.OrdinalIgnoreCase)
            || key.Contains("MixedReality", StringComparison.OrdinalIgnoreCase)
            || key.Contains("3DBuilder", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Microsoft3DViewer", StringComparison.OrdinalIgnoreCase)
            || key.Contains("SkypeApp", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOptionalConsumerApp(string name, string publisher)
    {
        if (name.Contains("PeopleExperienceHost", StringComparison.OrdinalIgnoreCase))
            return false;
        string combined = $"{name} {publisher}";
        return combined.Contains("Copilot", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Clipchamp", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("BingNews", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("BingWeather", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("BingSearch", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("BingFinance", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("BingSports", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Solitaire", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("549981C3F5F10", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Cortana", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Getstarted", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("WindowsFeedbackHub", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("MicrosoftOfficeHub", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("WindowsMaps", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("PowerAutomateDesktop", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("QuickAssist", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("MixedReality", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("3DBuilder", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Microsoft3DViewer", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("SkypeApp", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("OutlookForWindows", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Microsoft.Todos", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Xbox", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("GamingApp", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("OneDrive", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Spotify", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("TikTok", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("Teams", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Microsoft.People", StringComparison.OrdinalIgnoreCase);
    }
}
