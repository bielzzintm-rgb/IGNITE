using System.Text.RegularExpressions;
using Nexcore.Core.Contracts;

namespace Nexcore.Core.Safety;

public static partial class SafetyPolicy
{
    public static readonly IReadOnlySet<string> ProtectedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "services", "lsass", "lsaiso",
        "winlogon", "svchost", "dwm", "fontdrvhost", "sihost", "explorer", "MsMpEng", "NisSrv",
        "SecurityHealthService", "SecurityHealthSystray", "SgrmBroker", "vgk", "vgc", "EasyAntiCheat",
        "BEService", "Memory Compression", "WmiPrvSE", "audiodg", "spoolsv"
    };

    public static readonly IReadOnlySet<string> ProtectedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "WinDefend", "WdNisSvc", "Sense", "SecurityHealthService", "mpssvc", "BFE", "wuauserv",
        "UsoSvc", "WaaSMedicSvc", "TrustedInstaller", "EventLog", "RpcSs", "DcomLaunch", "LSM",
        "SamSs", "VaultSvc", "CryptSvc", "BITS", "PlugPlay", "Power", "ProfSvc", "Winmgmt",
        "Schedule", "Dhcp", "Dnscache", "nsi", "Netman", "AudioSrv", "Audiosrv", "AudioEndpointBuilder",
        "vgc", "vgk", "EasyAntiCheat", "BEService", "SgrmBroker", "BDESVC", "AppIDSvc"
    };

    public static readonly IReadOnlySet<string> ProtectedPackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.Windows.ShellExperienceHost",
        "Microsoft.Windows.StartMenuExperienceHost",
        "Microsoft.Windows.SecHealthUI",
        "Microsoft.WindowsStore",
        "Microsoft.DesktopAppInstaller",
        "Microsoft.EdgeWebView2Runtime",
        "MicrosoftEdgeWebView2",
        "Microsoft.UI.Xaml",
        "Microsoft.VCLibs",
        "Microsoft.NET.Native",
        "Microsoft.Windows.CloudExperienceHost",
        "Microsoft.AAD.BrokerPlugin",
        "Windows.CBSPreview"
    };

    public static readonly IReadOnlySet<string> KnownConflictingOptimizers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "QuickCPU", "QuickCpu", "Intelligent standby list cleaner ISLC", "ISLC",
        "ProcessLasso", "ProcessGovernor", "ParkControl", "RazerCortex", "ThrottleStop",
        "MSI Afterburner", "RTSS"
    };

    public static readonly IReadOnlySet<string> ProhibitedKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "defender", "firewall", "uac", "bitlocker", "secureboot", "hvci", "auditpol",
        "windowsupdate", "wuauserv", "bcdedit", "hpet", "dynamictick", "pagefile",
        "standbylist", "purge_ram", "winring0", "pawnio", "undervolt", "overclock",
        "realtime_priority", "anticheat", "vanguard", "webview2_force_remove"
    };

    public static readonly IReadOnlySet<string> ForbiddenCatalogPayloadKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "command", "script", "arguments", "registry_path", "shell", "powershell", "exe", "payload"
    };

    public static bool IsProtectedProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return true;
        string clean = Path.GetFileNameWithoutExtension(processName.Trim());
        return ProtectedProcesses.Contains(clean);
    }

    public static bool IsProtectedService(string? serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceName)) return true;
        return ProtectedServices.Contains(serviceName.Trim());
    }

    public static bool IsProtectedPackage(string? packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName)) return true;
        string trimmed = packageName.Trim();
        if (trimmed.Contains("WebView2", StringComparison.OrdinalIgnoreCase)) return true;
        if (trimmed.Contains("SecHealth", StringComparison.OrdinalIgnoreCase)) return true;
        if (trimmed.Contains("Defender", StringComparison.OrdinalIgnoreCase)) return true;
        return ProtectedPackages.Any(p => trimmed.StartsWith(p, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsActionProhibited(ActionDefinition action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (action.Risk == RiskLevel.R3 || action.Mode == ActionMode.Prohibited) return true;
        if (action.Risk == RiskLevel.R2 && action.Rollback != RollbackKind.None) return true;
        if (action.Risk == RiskLevel.R0 && action.Mode != ActionMode.ReadOnly) return true;

        foreach (string kw in ProhibitedKeywords)
        {
            if (action.Id.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Validates that a file path is canonical, rooted, free of traversal segments,
    /// and strictly contained inside one of the allowed roots.
    /// </summary>
    public static bool IsSafeContainedPath(string candidatePath, IReadOnlyCollection<string> allowedRoots)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || allowedRoots is null || allowedRoots.Count == 0)
        {
            return false;
        }

        if (candidatePath.Contains("..", StringComparison.Ordinal) ||
            candidatePath.Contains('\0') ||
            candidatePath.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        string fullCandidate;
        try
        {
            fullCandidate = Path.GetFullPath(candidatePath);
        }
        catch
        {
            return false;
        }

        foreach (string root in allowedRoots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            string fullRoot;
            try
            {
                fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                           + Path.DirectorySeparatorChar;
            }
            catch
            {
                continue;
            }

            if (fullCandidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Redacts username, user profile paths, IPv4 addresses, and potential secrets for safe local diagnostic export (AC17, AC25).
    /// </summary>
    public static string RedactSensitiveText(string input, string? userName = null, string? machineName = null)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;

        string result = UserProfilePathRegex().Replace(input, @"$1\Users\<REDACTED>");
        if (!string.IsNullOrWhiteSpace(userName))
        {
            result = result.Replace(userName, "<USER>", StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(machineName))
        {
            result = result.Replace(machineName, "<HOST>", StringComparison.OrdinalIgnoreCase);
        }

        result = Ipv4Regex().Replace(result, "<IP>");
        result = SidRegex().Replace(result, "S-1-5-21-<REDACTED>");
        return result;
    }

    [GeneratedRegex(@"([A-Za-z]:)\\Users\\[^\\\/\s\""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UserProfilePathRegex();

    [GeneratedRegex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b")]
    private static partial Regex Ipv4Regex();

    [GeneratedRegex(@"S-1-5-21-\d+-\d+-\d+(?:-\d+)?")]
    private static partial Regex SidRegex();
}
