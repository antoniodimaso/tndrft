using Avalonia.Controls;

namespace tndrft.Avalonia.Controls;

internal sealed partial class FixedPanelWindowShell : UserControl
{
    public FixedPanelWindowShell() => InitializeComponent();

    internal FixedPanelTabHost PanelHost => PanelHostControl;
}
