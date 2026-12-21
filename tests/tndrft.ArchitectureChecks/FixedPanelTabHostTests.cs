using Avalonia.Controls;
using tndrft.Avalonia.Controls;
using tndrft.Avalonia.Docking;
using Xunit;

namespace tndrft.ArchitectureChecks;

[Collection("Avalonia application")]
public sealed class FixedPanelTabHostTests
{
    [Fact]
    public void FixedPanelsShareOneNonMovableSlotAndSelectByIdentity()
    {
        var application = new tndrft.Avalonia.App();
        application.Initialize();
        var firstContent = new Border();
        var secondContent = new Border();
        var action = new Button();
        var host = new FixedPanelTabHost();

        host.AddPanel(FixedPanel("host", "Product", firstContent));
        host.AddPanel(FixedPanel("plugin", "Plug-in", secondContent, action));
        string? selectedPanelId = null;
        host.PanelSelectionChanged += (_, args) => selectedPanelId = args.PanelId;

        host.SelectPanel("plugin");

        Assert.Equal("plugin", host.SelectedPanelId);
        Assert.Equal("plugin", selectedPanelId);
        Assert.Same(secondContent, host.SelectedPanelContent);
        Assert.Same(action, host.Panels[1].Instance.HeaderAction);
        Assert.Equal(PanelHostingMode.FixedTabSlot, host.Panels[1].Policy.Mode);
        Assert.False(host.Header.IsMovable);
        Assert.False(host.Header.ShowTitle);
    }

    [Fact]
    public void FixedPanelRegistrationRejectsInvalidOrDuplicateIdentity()
    {
        var application = new tndrft.Avalonia.App();
        application.Initialize();
        var host = new FixedPanelTabHost();
        host.AddPanel(FixedPanel("host", "Product", new Border()));

        Assert.Throws<InvalidOperationException>(() =>
            host.AddPanel(FixedPanel("host", "Duplicate", new Border())));
        Assert.Throws<InvalidOperationException>(() => host.SelectPanel("missing"));
        Assert.Throws<ArgumentException>(() => new PanelDefinition(" ", "Invalid"));
        Assert.Throws<PanelHostingContractException>(() => host.AddPanel(
            new PanelRegistration(
                new PanelInstance(
                    new PanelDefinition("workspace", "Workspace"),
                    new Border(),
                    PanelLifetime.External),
                new PanelHostingPolicy(
                    PanelHostingMode.Workspace,
                    WorkspaceDockPlacement.Center,
                    [WorkspaceDockPlacement.Center],
                    WorkspacePanelCapabilities.None))));
    }

    private static PanelRegistration FixedPanel(
        string id,
        string title,
        Control content,
        Control? headerAction = null)
        => new(
            new PanelInstance(
                new PanelDefinition(id, title),
                content,
                PanelLifetime.External,
                headerAction),
            PanelHostingPolicy.Fixed());
}
