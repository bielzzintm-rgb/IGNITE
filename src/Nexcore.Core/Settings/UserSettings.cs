using System.Text.Json;

namespace Nexcore.Core.Settings;

/// <summary>
/// Four normative IGNITE 4.0 themes (catalog/design_tokens.json, AC70-71, AC105-106).
/// </summary>
public enum AppThemeMode
{
    Purple,   // Roxo nativo (default)
    Dark,     // Escuro neutro
    Light,    // Claro neutro
    Contrast  // Alto contraste P&B
}

public enum AnimationPreference
{
    FollowSystem,
    Enabled,
    Reduced
}

public sealed record UserSettings
{
    public AppThemeMode Theme { get; init; } = AppThemeMode.Purple;
    public string Language { get; init; } = "pt-BR";
    public AnimationPreference Animations { get; init; } = AnimationPreference.FollowSystem;
    public bool SoundEffectsEnabled { get; init; } // Opt-in, default false
    public double SoundVolume { get; init; } = 0.25;
    public int ActiveSampleIntervalMs { get; init; } = 2000;
    public int BackgroundSampleIntervalMs { get; init; } = 10000;
    public int RetentionDays { get; init; } = 30;
    public bool TelemetryOptIn { get; init; } // Disabled by default
    public bool SilenceDuringGaming { get; init; } = true;

    // IGNITE 4.0 opt-in background, tray, startup, HUD, OBS & update preferences (all safe defaults = false)
    public bool BackgroundAgentEnabled { get; init; }
    public bool StartWithWindows { get; init; }
    public bool MinimizeToTrayOnClose { get; init; }
    public bool ReapplyApprovedProfilesOnLogon { get; init; }
    public bool HudOverlayEnabled { get; init; }
    public bool HudClickThrough { get; init; } = true;
    public string HudHotkey { get; init; } = "Ctrl+Shift+H";
    public bool SplashAnimationEnabled { get; init; } = true;
    public bool AutoCheckAppUpdates { get; init; } = true;
    public bool DailyDriverCheckOptIn { get; init; }
    public int ObsLocalPort { get; init; } = 4455;
    public string ObsEncryptedPasswordBase64 { get; init; } = string.Empty;

    public UserSettings Normalized() => this with
    {
        Language = string.IsNullOrWhiteSpace(Language) ? "pt-BR" : Language,
        SoundVolume = System.Math.Clamp(SoundVolume, 0.0, 1.0),
        ActiveSampleIntervalMs = System.Math.Clamp(ActiveSampleIntervalMs, 1000, 10000),
        BackgroundSampleIntervalMs = System.Math.Clamp(BackgroundSampleIntervalMs, 5000, 60000),
        RetentionDays = System.Math.Clamp(RetentionDays, 1, 365),
        ObsLocalPort = System.Math.Clamp(ObsLocalPort, 1024, 65535),
        HudHotkey = string.IsNullOrWhiteSpace(HudHotkey) ? "Ctrl+Shift+H" : HudHotkey
    };
}

public sealed class LocalSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _settingsPath;

    public LocalSettingsStore(string? baseDirectory = null)
    {
        string root = baseDirectory ?? Migration.BrandMigrationService.GetIgniteDataDirectory();
        Directory.CreateDirectory(root);
        _settingsPath = Path.Combine(root, "settings.json");
    }

    public string SettingsPath => _settingsPath;

    public UserSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath)) return new UserSettings();
            string json = File.ReadAllText(_settingsPath);
            var loaded = JsonSerializer.Deserialize<UserSettings>(json, JsonOptions);
            return (loaded ?? new UserSettings()).Normalized();
        }
        catch
        {
            return new UserSettings();
        }
    }

    public void Save(UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = settings.Normalized();
        string json = JsonSerializer.Serialize(normalized, JsonOptions);
        string tempPath = _settingsPath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _settingsPath, overwrite: true);
    }
}
