using Avalonia.Controls;

namespace MERD.Avalonia.Controls;

internal sealed partial class FixedPanelWindowShell : UserControl
{
    public FixedPanelWindowShell() => InitializeComponent();

    internal FixedPanelTabHost PanelHost => PanelHostControl;
}
