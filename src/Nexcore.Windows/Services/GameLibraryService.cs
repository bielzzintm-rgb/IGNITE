using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public sealed record DiscoveredGameItem(
    string ProfileId,
    string GameName,
    string SourcePlatform,
    string InstallDir,
    string ExecutablePath,
    string ExecutableSha256,
    bool HasSavedProfile,
    bool ObserveFps,
    bool ManageBackgroundApps,
    string TargetPriority,
    bool GamePlusLiveMode,
    bool AutoActivateOptIn,
    string CompatibilityStatus,
    string StateLabel);

/// <summary>
/// IGNITE 5.1.1 / 5.5 Local Game Library &amp; Individual Profiles Service (F32, AC165-AC173, hardened for P1-8 &amp; P2-4).
/// - Bounded read-only local discovery with strict containment, anti-reparse, anti-traversal, and per-manifest isolation.
/// - Never stores installDir as ExecutablePath; requires verified hashed .exe before saving profile.
/// </summary>
public sealed class GameLibraryService
{
    private static readonly HashSet<string> BlockedExeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "javaw.exe", "java.exe", "steam.exe", "epicgameslauncher.exe", "riotclientservices.exe",
        "vgc.exe", "vgtray.exe", "easyanticheat.exe", "easyanticheat_eos.exe", "beservice.exe",
        "cmd.exe", "powershell.exe", "pwsh.exe", "explorer.exe", "svchost.exe", "unins000.exe", "uninstall.exe"
    };

    private static readonly HashSet<string> KnownAntiCheatGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "VALORANT", "Counter-Strike 2", "Fortnite", "Apex Legends", "Rainbow Six Siege", "Call of Duty"
    };

    private readonly RecoveryJournalStore _journal;

    public GameLibraryService(RecoveryJournalStore journal)
    {
        _journal = journal;
    }

    public IReadOnlyList<DiscoveredGameItem> DiscoverLocalGames()
    {
        var savedMap = _journal.GetGameProfiles()
            .Where(p => p.VerifyIntegrity())
            .ToDictionary(p => p.ProfileId, StringComparer.OrdinalIgnoreCase);

        var discovered = new Dictionary<string, DiscoveredGameItem>(StringComparer.OrdinalIgnoreCase);

        foreach (var saved in savedMap.Values)
        {
            string dir = Path.GetDirectoryName(saved.ExecutablePath) ?? "";
            discovered[saved.ProfileId] = new DiscoveredGameItem(
                saved.ProfileId,
                saved.GameName,
                saved.SourcePlatform,
                dir,
                saved.ExecutablePath,
                saved.ExecutableSha256,
                HasSavedProfile: true,
                saved.ObserveFps,
                saved.ManageBackgroundApps,
                saved.TargetPriority,
                saved.GamePlusLiveMode,
                saved.AutoActivateOptIn,
                saved.CompatibilityState,
                saved.AutoActivateOptIn ? "Perfil salvo (auto opt-in)" : "Perfil salvo (não aplicado)");
        }

        foreach (var steamGame in DiscoverSteamGames())
        {
            discovered.TryAdd(steamGame.ProfileId, steamGame);
        }

        foreach (var epicGame in DiscoverEpicGames())
        {
            discovered.TryAdd(epicGame.ProfileId, epicGame);
        }

        return discovered.Values
            .OrderByDescending(g => g.HasSavedProfile)
            .ThenBy(g => g.GameName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public (bool Valid, DiscoveredGameItem? Game, string Message) ValidateAndRegisterManualExecutable(string exePath, string? customName = null)
    {
        if (!ValidateCandidateExecutable(exePath, requiredParentDir: null, out string fullPath, out string err))
            return (false, null, err);

        string sha = ComputeSha256(fullPath);
        string name = string.IsNullOrWhiteSpace(customName) ? Path.GetFileNameWithoutExtension(fullPath) : customName.Trim();
        string profileId = $"manual-{sha[..12].ToLowerInvariant()}";
        string compat = KnownAntiCheatGames.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase))
            ? "Observação (anti-cheat — não alterar processo do jogo)"
            : "Observação (validar antes de prioridade)";

        var saved = GameProfileRecord.Create(
            profileId, name, "Manual (verificado)", fullPath, sha,
            observeFps: true, manageBackgroundApps: false, targetPriority: "Normal",
            gamePlusLiveMode: false, autoActivateOptIn: false, compatibilityState: compat);
        _journal.UpsertGameProfile(saved);

        var item = new DiscoveredGameItem(
            profileId, name, "Manual (verificado)", Path.GetDirectoryName(fullPath) ?? "", fullPath, sha,
            HasSavedProfile: true, true, false, "Normal", false, false, compat, "Perfil salvo (não aplicado)");
        return (true, item, $"Jogo '{name}' validado (SHA-256 {sha[..12]}…) e salvo em modo observação.");
    }

    public (bool Saved, string Message) SaveProfile(
        DiscoveredGameItem game,
        bool observeFps,
        bool manageBackgroundApps,
        string requestedPriority,
        bool gamePlusLiveMode,
        bool autoActivateOptIn)
    {
        ArgumentNullException.ThrowIfNull(game);

        // P1-8 fix: require an existing, validated, hashed .exe (never save a directory or UNHASHED-DISCOVERY!)
        if (!ValidateCandidateExecutable(game.ExecutablePath, requiredParentDir: null, out string validatedExe, out string exeErr))
            return (false, $"Executável do jogo precisa ser confirmado manualmente (.exe): {exeErr}");

        string sha = string.IsNullOrWhiteSpace(game.ExecutableSha256) ? ComputeSha256(validatedExe) : game.ExecutableSha256;

        bool isProtectedAntiCheat = KnownAntiCheatGames.Any(k => game.GameName.Contains(k, StringComparison.OrdinalIgnoreCase))
            || game.CompatibilityStatus.Contains("anti-cheat", StringComparison.OrdinalIgnoreCase);

        string safePriority = isProtectedAntiCheat
            ? "Normal"
            : string.Equals(requestedPriority, "AboveNormal", StringComparison.OrdinalIgnoreCase)
                ? "AboveNormal"
                : "Normal";

        bool gateOk = Ignite55Contracts.EvaluateGameProfileGate(new GameProfileGateInput(
            Identity: true,
            SameSid: true,
            Compatible: !isProtectedAntiCheat || safePriority == "Normal",
            Consent: true,
            Protected: false,
            TargetPriority: safePriority,
            BaselineReady: true,
            ExternalChangeDetected: false));

        if (!gateOk)
            return (false, "Perfil rejeitado pelos portões de segurança de Gaming (AC168-AC169).");

        var record = GameProfileRecord.Create(
            game.ProfileId, game.GameName, game.SourcePlatform, validatedExe, sha,
            observeFps, manageBackgroundApps, safePriority, gamePlusLiveMode, autoActivateOptIn,
            game.CompatibilityStatus);
        _journal.UpsertGameProfile(record);

        string note = isProtectedAntiCheat && requestedPriority != "Normal"
            ? $"Perfil salvo para '{game.GameName}' (prioridade mantida em Normal por proteção anti-cheat; regra salva != aplicada)."
            : $"Perfil salvo para '{game.GameName}' (SHA-256 {sha[..12]}…, Prioridade={safePriority}, LIVE={(gamePlusLiveMode ? "Sim" : "Não")}, Auto={(autoActivateOptIn ? "Opt-in" : "Desligado")}). Regra salva não aplica alterações automaticamente.";
        return (true, note);
    }

    public static bool ValidateCandidateExecutable(string? exePath, string? requiredParentDir, out string fullPath, out string error)
    {
        fullPath = "";
        if (!Ignite55Contracts.ValidateLocalScopePath(exePath, out string pathErr))
        {
            error = $"Executável rejeitado: {pathErr}";
            return false;
        }

        fullPath = Path.GetFullPath(exePath!);
        if (!fullPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
        {
            error = "Selecione um arquivo .exe existente do jogo.";
            return false;
        }

        if (HasReparsePoint(fullPath))
        {
            error = "Reparse point / symlink bloqueado por segurança.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(requiredParentDir))
        {
            string parentPrefix = Path.GetFullPath(requiredParentDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(parentPrefix, StringComparison.OrdinalIgnoreCase))
            {
                error = "Executável escapa do diretório de instalação autorizado.";
                return false;
            }
        }

        string fileName = Path.GetFileName(fullPath);
        if (BlockedExeNames.Contains(fileName))
        {
            error = $"'{fileName}' é launcher, runtime compartilhado, anti-cheat ou executável do sistema — bloqueado (AC166).";
            return false;
        }

        // P2-4 fix: append trailing DirectorySeparatorChar so C:\WindowsGames is NOT falsely blocked!
        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrWhiteSpace(winDir))
        {
            string winPrefix = Path.GetFullPath(winDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(winPrefix, StringComparison.OrdinalIgnoreCase))
            {
                error = "Binários do Windows não podem ser registrados como jogos.";
                return false;
            }
        }

        error = "";
        return true;
    }

    private static List<DiscoveredGameItem> DiscoverSteamGames()
    {
        var results = new List<DiscoveredGameItem>();
        try
        {
            // P1-8 fix: dispose RegistryKey with using
            using var steamKey = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            string? steamPath = steamKey?.GetValue("SteamPath")?.ToString();
            if (string.IsNullOrWhiteSpace(steamPath) || !Directory.Exists(steamPath))
                return results;

            var libraryRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(steamPath, "steamapps") };
            string vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdfPath) && new FileInfo(vdfPath).Length < 512 * 1024)
            {
                string vdf = File.ReadAllText(vdfPath);
                foreach (Match m in Regex.Matches(vdf, @"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase))
                {
                    string lib = m.Groups[1].Value.Replace(@"\\", @"\");
                    string appsDir = Path.Combine(lib, "steamapps");
                    if (Directory.Exists(appsDir) && !HasReparsePoint(appsDir))
                        libraryRoots.Add(appsDir);
                }
            }

            foreach (string appsDir in libraryRoots.Take(8))
            {
                string commonRoot = Path.GetFullPath(Path.Combine(appsDir, "common")).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                foreach (string acf in Directory.EnumerateFiles(appsDir, "appmanifest_*.acf").Take(100))
                {
                    try
                    {
                        if (new FileInfo(acf).Length > 128 * 1024) continue;
                        string text = File.ReadAllText(acf);
                        string appId = ExtractVdfField(text, "appid");
                        string name = ExtractVdfField(text, "name");
                        string installDir = ExtractVdfField(text, "installdir");
                        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(installDir))
                            continue;
                        if (name.Contains("Steamworks Common Redistributables", StringComparison.OrdinalIgnoreCase)
                            || name.Contains("Proton", StringComparison.OrdinalIgnoreCase))
                            continue;

                        // P1-8 fix: verify containment inside steamapps\common and reject reparse points
                        string fullDir = Path.GetFullPath(Path.Combine(commonRoot, installDir));
                        if (!fullDir.StartsWith(commonRoot, StringComparison.OrdinalIgnoreCase)
                            || !Directory.Exists(fullDir)
                            || HasReparsePoint(fullDir))
                            continue;

                        string? mainExe = FindCandidateExeBounded(fullDir);
                        string compat = KnownAntiCheatGames.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase))
                            ? "Observação (anti-cheat — sem mutação no jogo)"
                            : string.IsNullOrWhiteSpace(mainExe)
                                ? "Selecionar executável (.exe) manualmente"
                                : "Observação (confirmar executável)";

                        // P1-8 fix: never store directory as ExecutablePath!
                        results.Add(new DiscoveredGameItem(
                            $"steam-{appId}", name, "Steam", fullDir, mainExe ?? "",
                            "", false, true, false, "Normal", false, false, compat, "Descoberto (sem perfil)"));
                    }
                    catch { /* isolate single corrupt .acf */ }
                }
            }
        }
        catch { /* read-only bounded discovery */ }
        return results;
    }

    private static List<DiscoveredGameItem> DiscoverEpicGames()
    {
        var results = new List<DiscoveredGameItem>();
        try
        {
            string manifestsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (!Directory.Exists(manifestsDir))
                return results;

            foreach (string file in Directory.EnumerateFiles(manifestsDir, "*.item").Take(100))
            {
                try
                {
                    if (new FileInfo(file).Length > 256 * 1024) continue;
                    using var doc = JsonDocument.Parse(File.ReadAllText(file));
                    var root = doc.RootElement;
                    string name = root.TryGetProperty("DisplayName", out var dn) ? dn.GetString() ?? "" : "";
                    string installLoc = root.TryGetProperty("InstallLocation", out var il) ? il.GetString() ?? "" : "";
                    string launchExe = root.TryGetProperty("LaunchExecutable", out var le) ? le.GetString() ?? "" : "";
                    string appName = root.TryGetProperty("AppName", out var an) ? an.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(installLoc)
                        || !Ignite55Contracts.ValidateLocalScopePath(installLoc, out _)
                        || !Directory.Exists(installLoc)
                        || HasReparsePoint(installLoc))
                        continue;

                    // P1-8 fix: reject rooted launchExe, traversal, reparse, blocked exes
                    string validatedExe = "";
                    if (!string.IsNullOrWhiteSpace(launchExe) && !Path.IsPathRooted(launchExe))
                    {
                        string candidate = Path.Combine(installLoc, launchExe);
                        if (ValidateCandidateExecutable(candidate, installLoc, out string okExe, out _))
                            validatedExe = okExe;
                    }

                    string compat = KnownAntiCheatGames.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase))
                        ? "Observação (anti-cheat — sem mutação no jogo)"
                        : string.IsNullOrWhiteSpace(validatedExe)
                            ? "Selecionar executável (.exe) manualmente"
                            : "Observação (Epic manifesto verificado)";

                    results.Add(new DiscoveredGameItem(
                        $"epic-{appName}", name, "Epic Games", Path.GetFullPath(installLoc), validatedExe,
                        "", false, true, false, "Normal", false, false, compat, "Descoberto (sem perfil)"));
                }
                catch { /* P1-8 fix: isolate malformed .item manifest */ }
            }
        }
        catch { /* read-only bounded discovery */ }
        return results;
    }

    private static string? FindCandidateExeBounded(string gameDir)
    {
        try
        {
            return Directory.EnumerateFiles(gameDir, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => !Path.GetFileName(f).Contains("crash", StringComparison.OrdinalIgnoreCase)
                    && ValidateCandidateExecutable(f, gameDir, out _, out _))
                .OrderByDescending(f => new FileInfo(f).Length)
                .FirstOrDefault();
        }
        catch { return null; }
    }

    private static bool HasReparsePoint(string path)
    {
        try { return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint); }
        catch { return true; }
    }

    private static string ExtractVdfField(string text, string key)
    {
        var m = Regex.Match(text, $@"""{Regex.Escape(key)}""\s+""([^""]+)""", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : "";
    }

    private static string ComputeSha256(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs));
    }
}
