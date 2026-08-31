using Avalonia.Controls;
using MERD.Avalonia.Controls;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class FixedPanelTabHostTests
{
    [Fact]
    public void FixedPanelsShareOneNonMovableSlotAndSelectByIdentity()
    {
        var application = new MERD.Avalonia.App();
        application.Initialize();
        var content = new Border();
        var action = new Button();
        var host = new FixedPanelTabHost { PanelContent = content };

        host.AddPanel(new FixedPanelTab("host", "Product"));
        host.AddPanel(new FixedPanelTab("plugin", "Plug-in", action));
        string? selectedPanelId = null;
        host.PanelSelectionChanged += (_, args) => selectedPanelId = args.PanelId;

        host.SelectPanel("plugin");

        Assert.Equal("plugin", host.SelectedPanelId);
        Assert.Equal("plugin", selectedPanelId);
        Assert.Same(content, host.PanelContent);
        Assert.Same(action, host.Panels[1].HeaderAction);
        Assert.False(host.Header.IsMovable);
        Assert.False(host.Header.ShowTitle);
    }

    [Fact]
    public void FixedPanelRegistrationRejectsInvalidOrDuplicateIdentity()
    {
        var application = new MERD.Avalonia.App();
        application.Initialize();
        var host = new FixedPanelTabHost();
        host.AddPanel(new FixedPanelTab("host", "Product"));

        Assert.Throws<InvalidOperationException>(() =>
            host.AddPanel(new FixedPanelTab("host", "Duplicate")));
        Assert.Throws<InvalidOperationException>(() => host.SelectPanel("missing"));
        Assert.Throws<ArgumentException>(() => new FixedPanelTab(" ", "Invalid"));
    }
}
