using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace MERD.Avalonia.Docking;

/// <summary>
/// Host chrome for required, non-movable workspace panels. It intentionally uses
/// only generic descriptor capabilities and keeps Dock.Avalonia out of panel code.
/// </summary>
internal sealed class WorkspaceFixedPanelChrome : Grid
{
    private readonly Control _content;
    private readonly Button _menuButton;

    public WorkspaceFixedPanelChrome(string title, Control content)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        RowDefinitions = new RowDefinitions("22,Auto");

        var header = new Border
        {
            Height = 22,
            Background = GetBrush("DockSurfaceHeaderBrush", "#FFFFFF"),
            BorderBrush = GetBrush("DockBorderSubtleBrush", "#D1D1D1"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        FontSize = 11,
                        Margin = new Thickness(6, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = GetBrush("DockThemeForegroundBrush", "#202020")
                    },
                    (_menuButton = new Button
                    {
                        Content = "⌄",
                        Width = 24,
                        Height = 21,
                        Padding = new Thickness(0),
                        FontSize = 11,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center
                    })
                }
            }
        };
        Grid.SetColumn(_menuButton, 1);
        Children.Add(header);
        Grid.SetRow(_content, 1);
        Children.Add(_content);
    }

    public void SetFlyout(FlyoutBase? flyout) => _menuButton.Flyout = flyout;

    public void SetContentCollapsed(bool collapsed) => _content.IsVisible = !collapsed;

    private static IBrush GetBrush(string resourceKey, string fallback)
        => global::Avalonia.Application.Current?.TryFindResource(resourceKey, out var value) == true
            && value is IBrush brush
                ? brush
                : Brush.Parse(fallback);
}
