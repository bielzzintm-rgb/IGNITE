using System.Windows;

namespace Nexcore.Desktop.Converters;

/// <summary>
/// Freezable binding proxy so detached visual-tree objects (e.g., DataGridColumn.Header)
/// resolve DataContext bindings cleanly without losing theme or live updates.
/// </summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(object), typeof(BindingProxy), new UIPropertyMetadata(null));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
