using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Nexcore.Desktop.ViewModels;

namespace Nexcore.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        _viewModel.ScreenChanged += OnScreenChanged;
        StateChanged += (_, _) => _viewModel.OnWindowStateChanged(WindowState);
        SizeChanged += (_, e) => _viewModel.UpdateViewportWidth(e.NewSize.Width);
        Loaded += (_, _) => _viewModel.UpdateViewportWidth(ActualWidth);
        PreviewKeyDown += OnWindowKeyDown;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // C-04 fix: run base.OnClosing first so Minimize-to-Tray can cancel before disposing ViewModel!
        base.OnClosing(e);
        if (e.Cancel) return;

        _viewModel.ScreenChanged -= OnScreenChanged;
        _viewModel.Dispose();
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnScreenChanged(object? sender, EventArgs e)
    {
        if (!_viewModel.ShouldAnimateTransitions)
        {
            ContentHost.Opacity = 1;
            ContentTranslate.Y = 0;
            return;
        }

        // Subtle 150ms fade + 6 DIP translate (docs/06_DESIGN.md: 120–180ms, opacity/transform only)
        var duration = TimeSpan.FromMilliseconds(150);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        ContentHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 1.0, duration) { EasingFunction = ease });
        ContentTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(6.0, 0.0, duration) { EasingFunction = ease });
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (_viewModel.IsModalOpen)
            {
                _viewModel.CloseModalCommand.Execute(null);
                e.Handled = true;
            }
            else if (_viewModel.IsPlanPreviewModalOpen)
            {
                _viewModel.ClosePlanPreviewModalCommand.Execute(null);
                e.Handled = true;
            }
            else if (_viewModel.IsReportModalOpen)
            {
                _viewModel.CloseReportModalCommand.Execute(null);
                e.Handled = true;
            }
        }
    }
}
