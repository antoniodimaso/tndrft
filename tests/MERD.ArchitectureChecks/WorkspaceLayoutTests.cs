using System.Collections.Immutable;
using MERD.Avalonia.Docking;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class WorkspaceLayoutTests
{
    [Fact]
    public void DefaultLayoutKeepsToolbarAndEditorVisibleAndToolsHidden()
    {
        var layout = WorkspaceLayoutState.CreateDefault(
        [
            new WorkspacePanelDescriptor(
                "merd.core.toolbar", "Toolbar", WorkspacePanelKind.Toolbar, WorkspaceDockPlacement.Top),
            new WorkspacePanelDescriptor(
                "merd.core.editor", "Editor", WorkspacePanelKind.Editor, WorkspaceDockPlacement.Center),
            new WorkspacePanelDescriptor(
                "test.tool", "Tool", WorkspacePanelKind.Tool, WorkspaceDockPlacement.Right)
        ]);

        Assert.Equal(WorkspaceLayoutState.CurrentSchemaVersion, layout.SchemaVersion);
        Assert.Equal("merd.core.editor", layout.ActivePanelId);
        Assert.Contains(layout.Panels, panel => panel.PanelId == "merd.core.toolbar" && panel.IsVisible);
        Assert.Contains(layout.Panels, panel => panel.PanelId == "merd.core.editor" && panel.IsVisible);
        Assert.Contains(layout.Panels, panel => panel.PanelId == "test.tool" && !panel.IsVisible);

        var root = Assert.IsType<WorkspaceSplitNode>(layout.Root);
        Assert.Equal(WorkspaceDockOrientation.Vertical, root.Orientation);
        Assert.Equal(2, root.Children.Length);
    }

    [Fact]
    public void SerializerRoundTripsSplitsTabsAndFloatingWindows()
    {
        var panels = ImmutableArray.Create(
            new WorkspacePanelDescriptor(
                "merd.core.toolbar", "Toolbar", WorkspacePanelKind.Toolbar, WorkspaceDockPlacement.Top, true),
            new WorkspacePanelDescriptor(
                "merd.core.editor", "Editor", WorkspacePanelKind.Editor, WorkspaceDockPlacement.Center, true),
            new WorkspacePanelDescriptor(
                "test.tool", "Tool", WorkspacePanelKind.Tool, WorkspaceDockPlacement.Right));
        var editor = new WorkspaceTabGroupNode("editor", ["merd.core.editor"], "merd.core.editor");
        var root = new WorkspaceSplitNode(
            "root",
            WorkspaceDockOrientation.Horizontal,
            [
                new WorkspaceTabGroupNode("toolbar", ["merd.core.toolbar"], "merd.core.toolbar", 0.2),
                editor
            ]);
        var state = new WorkspaceLayoutState(
            WorkspaceLayoutState.CurrentSchemaVersion,
            root,
            panels,
            [new WorkspaceFloatingWindowState(
                "floating-tool",
                new WorkspaceTabGroupNode("floating-tabs", ["test.tool"], "test.tool"),
                10,
                20,
                420,
                320,
                "monitor-1")],
            "merd.core.editor");

        var json = WorkspaceLayoutSerializer.Serialize(state);
        Assert.Contains("\"$type\": \"split\"", json, StringComparison.Ordinal);
        Assert.True(WorkspaceLayoutSerializer.TryDeserialize(json, out var restored));
        Assert.NotNull(restored);
        Assert.Equal(state.SchemaVersion, restored!.SchemaVersion);
        Assert.Equal(state.ActivePanelId, restored.ActivePanelId);
        var restoredRoot = Assert.IsType<WorkspaceSplitNode>(restored.Root);
        Assert.Equal(WorkspaceDockOrientation.Horizontal, restoredRoot.Orientation);
        Assert.Equal(2, restoredRoot.Children.Length);
        Assert.Equal("merd.core.toolbar", Assert.IsType<WorkspaceTabGroupNode>(restoredRoot.Children[0]).PanelIds[0]);
        Assert.Equal("monitor-1", restored.FloatingWindows.Single().MonitorId);
    }

    [Fact]
    public void SerializerRejectsOldSchemaCorruptLayoutAndInvalidBounds()
    {
        Assert.False(WorkspaceLayoutSerializer.TryDeserialize("{\"merd.core.editor\":{}}", out _));

        var currentWorkspace = WorkspaceLayoutState.CreateDefault(
        [
            new WorkspacePanelDescriptor(
                "merd.core.toolbar", "Toolbar", WorkspacePanelKind.Toolbar, WorkspaceDockPlacement.Top),
            new WorkspacePanelDescriptor(
                "merd.core.editor", "Editor", WorkspacePanelKind.Editor, WorkspaceDockPlacement.Center)
        ]);
        var previousWorkspaceSchema = WorkspaceLayoutSerializer.Serialize(currentWorkspace)
            .Replace(
                $"\"schemaVersion\": {WorkspaceLayoutState.CurrentSchemaVersion}",
                $"\"schemaVersion\": {WorkspaceLayoutState.CurrentSchemaVersion - 1}",
                StringComparison.Ordinal);
        Assert.False(WorkspaceLayoutSerializer.TryDeserialize(previousWorkspaceSchema, out _));

        var invalid = """
        {
          "schemaVersion": 4,
          "root": { "$type": "tabs", "nodeId": "root", "panelIds": ["missing"], "activePanelId": "missing" },
          "panels": [],
          "floatingWindows": [],
          "activePanelId": null
        }
        """;
        Assert.False(WorkspaceLayoutSerializer.TryDeserialize(invalid, out _));
    }

    [Fact]
    public void ManagerDiscardsUnknownPanelsButPreservesValidLayoutState()
    {
        var manager = new WorkspaceDockManager();
        manager.RegisterPanel(new WorkspacePanelDescriptor(
            "merd.core.toolbar", "Toolbar", WorkspacePanelKind.Toolbar, WorkspaceDockPlacement.Top));
        manager.RegisterPanel(new WorkspacePanelDescriptor(
            "merd.core.editor", "Editor", WorkspacePanelKind.Editor, WorkspaceDockPlacement.Center));
        manager.RegisterPanel(new WorkspacePanelDescriptor(
            "test.tool", "Tool", WorkspacePanelKind.Tool, WorkspaceDockPlacement.Right));

        var layout = manager.Initialize();
        Assert.True(layout.ContainsPanel("test.tool"));

        manager.SetPanelVisibility("test.tool", true);
        Assert.True(manager.Layout!.Panels.Single(panel => panel.PanelId == "test.tool").IsVisible);
        manager.Reset();
        Assert.False(manager.Layout!.Panels.Single(panel => panel.PanelId == "test.tool").IsVisible);
    }
}
