using Avalonia;
using Avalonia.Controls;

namespace tndrft.Avalonia.Controls;

public class FixedPanelHostWindow : Window
{
    private readonly FixedPanelWindowShell _shell;
    public static readonly StyledProperty<Control?> PanelContentProperty =
        AvaloniaProperty.Register<FixedPanelHostWindow, Control?>(nameof(PanelContent));

    public static readonly StyledProperty<Control?> FooterContentProperty =
        AvaloniaProperty.Register<FixedPanelHostWindow, Control?>(nameof(FooterContent));

    public static readonly StyledProperty<Thickness> PanelHostMarginProperty =
        AvaloniaProperty.Register<FixedPanelHostWindow, Thickness>(nameof(PanelHostMargin));

    public FixedPanelHostWindow()
    {
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _shell = new FixedPanelWindowShell { DataContext = this };
        Content = _shell;
    }

    public Control? PanelContent
    {
        get => GetValue(PanelContentProperty);
        set => SetValue(PanelContentProperty, value);
    }

    public Control? FooterContent
    {
        get => GetValue(FooterContentProperty);
        set => SetValue(FooterContentProperty, value);
    }

    public Thickness PanelHostMargin
    {
        get => GetValue(PanelHostMarginProperty);
        set => SetValue(PanelHostMarginProperty, value);
    }

    internal FixedPanelTabHost PanelHost => _shell.PanelHost;
}
