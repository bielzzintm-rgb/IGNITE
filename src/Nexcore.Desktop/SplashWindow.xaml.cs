using System.Windows;
using System.Windows.Media.Animation;

namespace Nexcore.Desktop;

/// <summary>
/// Original, lightweight IGNITE 4.0 rocket arc splash (0.6-0.9s async; zero startup sound, zero artificial block).
/// Automatically skipped when reduced motion, OS High Contrast, or silent --tray boot is active (AC108).
/// </summary>
public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            var anim = new DoubleAnimation
            {
                From = 12,
                To = -2,
                Duration = TimeSpan.FromMilliseconds(520),
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            RocketTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, anim);
        };
    }

    public async Task FadeOutAndCloseAsync()
    {
        var fade = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(180));
        BeginAnimation(OpacityProperty, fade);
        await Task.Delay(190);
        Close();
    }
}
