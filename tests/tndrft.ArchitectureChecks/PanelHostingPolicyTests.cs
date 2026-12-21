using Avalonia.Controls;
using tndrft.Avalonia.Docking;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class PanelHostingPolicyTests
{
    [Fact]
    public void EffectiveCapabilitiesAreConstrainedByTheHost()
    {
        var policy = WorkspacePolicy(
            WorkspacePanelCapabilities.CanMove
            | WorkspacePanelCapabilities.CanClose
            | WorkspacePanelCapabilities.CanJoinTabGroup);

        var effective = policy.EffectiveCapabilities(
            WorkspacePanelCapabilities.CanMove
            | WorkspacePanelCapabilities.CanJoinTabGroup);

        Assert.Equal(
            WorkspacePanelCapabilities.CanMove | WorkspacePanelCapabilities.CanJoinTabGroup,
            effective);
    }

    [Fact]
    public void InvalidPolicyAndStateCombinationsFailAtTheOwningBoundary()
    {
        Assert.Throws<PanelHostingContractException>(() => new PanelHostingPolicy(
            PanelHostingMode.Workspace,
            WorkspaceDockPlacement.Left,
            [WorkspaceDockPlacement.Right],
            WorkspacePanelCapabilities.None));
        Assert.Throws<PanelHostingContractException>(() => new PanelHostingPolicy(
            PanelHostingMode.FixedTabSlot,
            WorkspaceDockPlacement.Center,
            [WorkspaceDockPlacement.Center],
            WorkspacePanelCapabilities.CanMove));

        var record = new WorkspacePanelLayoutRecord(
            "panel.one", "One", WorkspaceDockPlacement.Center);
        Assert.Throws<PanelHostingContractException>(() => record.WithState(
            new PanelLayoutState(
                "panel.two",
                true,
                1,
                WorkspaceDockPlacement.Center,
                false,
                null,
                1)));
    }

    [Fact]
    public void DefinitionInstancePolicyAndStateRemainIndependent()
    {
        var definition = new PanelDefinition("panel", "Panel", 200, 140);
        var content = new Border();
        var instance = new PanelInstance(definition, content, PanelLifetime.External);
        var registration = new PanelRegistration(instance, WorkspacePolicy(
            WorkspacePanelCapabilities.CanMove));
        var state = new PanelLayoutState(
            definition.Id,
            true,
            0.4,
            WorkspaceDockPlacement.Left,
            false,
            null,
            0.4);

        Assert.Same(content, registration.Instance.Content);
        Assert.Equal(WorkspaceDockPlacement.Center, registration.Policy.DefaultPlacement);
        Assert.Equal(WorkspaceDockPlacement.Left, state.LastDockedPlacement);
    }

    [Fact]
    public void WorkspaceEdgeBandAllowsEveryEdgeButRejectsCenter()
    {
        var policy = new PanelHostingPolicy(
            PanelHostingMode.Workspace,
            WorkspaceDockPlacement.Top,
            [
                WorkspaceDockPlacement.Left,
                WorkspaceDockPlacement.Right,
                WorkspaceDockPlacement.Top,
                WorkspaceDockPlacement.Bottom
            ],
            WorkspacePanelCapabilities.IsWorkspaceEdgeBand);

        Assert.Equal(4, policy.AllowedPlacements.Length);
        Assert.Throws<PanelHostingContractException>(() => new PanelHostingPolicy(
            PanelHostingMode.Workspace,
            WorkspaceDockPlacement.Top,
            [WorkspaceDockPlacement.Top, WorkspaceDockPlacement.Center],
            WorkspacePanelCapabilities.IsWorkspaceEdgeBand));
    }

    private static PanelHostingPolicy WorkspacePolicy(WorkspacePanelCapabilities capabilities)
        => new(
            PanelHostingMode.Workspace,
            WorkspaceDockPlacement.Center,
            [WorkspaceDockPlacement.Left, WorkspaceDockPlacement.Center, WorkspaceDockPlacement.Right],
            capabilities);
}
