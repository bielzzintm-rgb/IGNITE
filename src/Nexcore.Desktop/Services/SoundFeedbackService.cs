using System.Media;
using Nexcore.Core.Settings;

namespace Nexcore.Desktop.Services;

/// <summary>
/// Opt-in discrete sound feedback service (docs/06_DESIGN.md, AC20).
/// Disabled by default; never plays during active gaming or benchmark mode.
/// </summary>
public sealed class SoundFeedbackService
{
    public void PlaySuccess(UserSettings settings, bool isGamingOrBenchmarkActive)
    {
        if (!settings.SoundEffectsEnabled) return;
        if (isGamingOrBenchmarkActive && settings.SilenceDuringGaming) return;
        try { SystemSounds.Asterisk.Play(); } catch { /* ignore audio errors */ }
    }

    public void PlayWarning(UserSettings settings, bool isGamingOrBenchmarkActive)
    {
        if (!settings.SoundEffectsEnabled) return;
        if (isGamingOrBenchmarkActive && settings.SilenceDuringGaming) return;
        try { SystemSounds.Exclamation.Play(); } catch { /* ignore */ }
    }

    public void PlayTestTone()
    {
        try { SystemSounds.Asterisk.Play(); } catch { /* ignore */ }
    }
}
