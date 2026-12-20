using System.Text.Json;
using Nexcore.Core.Migration;

namespace Nexcore.Windows.Services;

public sealed record GamingProfile(
    string Id,
    string ScenarioKind,
    string Name,
    string Description,
    string ProcessExecutable,
    bool OptInAuthorized,
    bool ReduceUiAnimations,
    bool SilenceSounds,
    bool EnableLiveShield,
    string? PreferredPowerPlanName,
    DateTimeOffset UpdatedUtc);

public sealed class GamingProfileService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string _profilesPath;

    public GamingProfileService(string? baseDirectory = null)
    {
        string root = baseDirectory ?? BrandMigrationService.GetIgniteDataDirectory();
        Directory.CreateDirectory(root);
        _profilesPath = Path.Combine(root, "gaming_profiles.json");
    }

    public IReadOnlyList<GamingProfile> LoadProfiles()
    {
        try
        {
            if (!File.Exists(_profilesPath))
            {
                return CreateDefaultScenarios();
            }

            string json = File.ReadAllText(_profilesPath);
            var loaded = JsonSerializer.Deserialize<List<GamingProfile>>(json, JsonOptions);
            return loaded is { Count: >= 7 } ? loaded : CreateDefaultScenarios();
        }
        catch
        {
            return CreateDefaultScenarios();
        }
    }

    public void SaveProfiles(IReadOnlyList<GamingProfile> profiles)
    {
        string json = JsonSerializer.Serialize(profiles, JsonOptions);
        string tmp = _profilesPath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, _profilesPath, overwrite: true);
    }

    public static IReadOnlyList<GamingProfile> CreateDefaultScenarios()
    {
        var now = DateTimeOffset.UtcNow;
        return
        [
            new("competitive", "Jogo competitivo", "Jogo Competitivo",
                "Observação de baixa sobrecarga, animações/sons do IGNITE silenciados, zero injeção em anti-cheat.",
                "Valorant-Win64-Shipping.exe / cs2.exe", false, true, true, false, "Alto desempenho (requer aprovação)", now),

            new("game-record", "Jogo + gravação local", "Jogo + Gravação Local",
                "Monitora CPU, GPU 3D, Video Encode e disco para preservar 1% Low e qualidade da gravação.",
                "obs64.exe + Jogo", false, true, true, true, "Equilibrado / AC Gaming", now),

            new("game-browser", "Jogo + browser", "Jogo + Navegador",
                "Identifica abas e processos de navegador competindo por RAM, VRAM e GPU 3D.",
                "chrome.exe / msedge.exe / firefox.exe", false, true, true, false, "Equilibrado", now),

            new("game-discord", "Jogo + Discord", "Jogo + Discord",
                "Preserva áudio e chamadas do Discord enquanto diagnostica concorrência de CPU e aceleração por hardware.",
                "Discord.exe + Jogo", false, true, true, false, "Equilibrado", now),

            new("game-tiktok-live", "Jogo + TikTok Live", "Jogo + TikTok LIVE Studio",
                "Ativa Live Shield passivo: preserva TikTok LIVE Studio, áudio, microfone e monitora encoder/VRAM.",
                "TikTok LIVE Studio.exe + Jogo", false, true, true, true, "Equilibrado / AC Gaming", now),

            new("game-obs", "Jogo + OBS", "Jogo + OBS Studio",
                "Ativa Live Shield passivo e separa renderização 3D vs Video Encode sem alterar arquivos privados do OBS.",
                "obs64.exe + Jogo", false, true, true, true, "Equilibrado / AC Gaming", now),

            new("custom", "Perfis personalizados", "Perfil Personalizado",
                "Configuração local definida pelo usuário (somente ações R1 homologadas e reversíveis).",
                "* (personalizado)", false, true, true, false, "Conforme preferência", now)
        ];
    }
}
