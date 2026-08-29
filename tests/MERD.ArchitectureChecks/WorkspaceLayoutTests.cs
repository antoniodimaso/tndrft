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
                "merd.core.toolbar", "Toolbar", WorkspaceDockPlacement.Top, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired
                    | WorkspacePanelCapabilities.CanCollapseContent),
            new WorkspacePanelDescriptor(
                "merd.core.editor", "Editor", WorkspaceDockPlacement.Center, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired),
            new WorkspacePanelDescriptor(
                "test.tool", "Tool", WorkspaceDockPlacement.Right)
        ]);

        Assert.Equal(WorkspaceLayoutState.CurrentSchemaVersion, layout.SchemaVersion);
        Assert.Equal("merd.core.editor", layout.ActivePanelId);
        Assert.Contains(layout.Panels, panel => panel.PanelId == "merd.core.toolbar" && panel.IsVisible);
        Assert.Contains(layout.Panels, panel => panel.PanelId == "merd.core.editor" && panel.IsVisible);
        Assert.Contains(layout.Panels, panel => panel.PanelId == "test.tool" && !panel.IsVisible);
        var toolbar = layout.Panels.Single(panel => panel.PanelId == "merd.core.toolbar");
        Assert.True(toolbar.Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired));
        Assert.True(toolbar.Capabilities.HasFlag(WorkspacePanelCapabilities.CanCollapseContent));
        Assert.False(toolbar.Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove));
        Assert.False(toolbar.Capabilities.HasFlag(WorkspacePanelCapabilities.CanHide));

        Assert.True(toolbar.IsFixedHostPanel);
        var editor = layout.Panels.Single(panel => panel.PanelId == "merd.core.editor");
        Assert.True(editor.IsCentralAnchorPanel);

        var root = Assert.IsType<WorkspacePanelGroupNode>(layout.Root);
        Assert.Equal("merd.core.editor", Assert.Single(root.PanelIds));
        Assert.Equal("merd.core.editor", root.ActivePanelId);
    }

    [Fact]
    public void SerializerRoundTripsSplitsAndPanelGroups()
    {
        var panels = ImmutableArray.Create(
            new WorkspacePanelDescriptor(
                "merd.core.toolbar", "Toolbar", WorkspaceDockPlacement.Top, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired),
            new WorkspacePanelDescriptor(
                "merd.core.editor", "Editor", WorkspaceDockPlacement.Center, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired),
            new WorkspacePanelDescriptor(
                "test.tool", "Tool", WorkspaceDockPlacement.Right));
        var editor = new WorkspacePanelGroupNode("editor", ["merd.core.editor"], "merd.core.editor");
        var root = new WorkspaceSplitNode(
            "root",
            WorkspaceDockOrientation.Horizontal,
            [
                new WorkspacePanelGroupNode("toolbar", ["merd.core.toolbar"], "merd.core.toolbar", 0.2),
                editor
            ]);
        var state = new WorkspaceLayoutState(
            WorkspaceLayoutState.CurrentSchemaVersion,
            root,
            panels,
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
        Assert.Equal("merd.core.toolbar", Assert.IsType<WorkspacePanelGroupNode>(restoredRoot.Children[0]).PanelIds[0]);
        Assert.DoesNotContain("floatingWindows", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SerializerRejectsOldSchemaCorruptLayoutAndInvalidBounds()
    {
        Assert.False(WorkspaceLayoutSerializer.TryDeserialize("{\"merd.core.editor\":{}}", out _));

        var currentWorkspace = WorkspaceLayoutState.CreateDefault(
        [
            new WorkspacePanelDescriptor(
                "merd.core.toolbar", "Toolbar", WorkspaceDockPlacement.Top, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired),
            new WorkspacePanelDescriptor(
                "merd.core.editor", "Editor", WorkspaceDockPlacement.Center, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired)
        ]);
        var previousWorkspaceSchema = WorkspaceLayoutSerializer.Serialize(currentWorkspace)
            .Replace(
                $"\"schemaVersion\": {WorkspaceLayoutState.CurrentSchemaVersion}",
                $"\"schemaVersion\": {WorkspaceLayoutState.CurrentSchemaVersion - 1}",
                StringComparison.Ordinal);
        Assert.False(WorkspaceLayoutSerializer.TryDeserialize(previousWorkspaceSchema, out _));

        var invalid = """
        {
          "schemaVersion": 5,
          "root": { "$type": "tabs", "nodeId": "root", "panelIds": ["missing"], "activePanelId": "missing" },
          "panels": [],
          "floatingWindows": [],
          "activePanelId": null
        }
        """;
        Assert.False(WorkspaceLayoutSerializer.TryDeserialize(invalid, out _));

        var legacyProperty = WorkspaceLayoutSerializer.Serialize(currentWorkspace)
            .TrimEnd()[..^1] + ",\"floatingWindows\":[]}";
        Assert.False(WorkspaceLayoutSerializer.TryDeserialize(legacyProperty, out _));

    }

    [Fact]
    public void ManagerDiscardsUnknownPanelsButPreservesValidLayoutState()
    {
        var manager = new WorkspaceDockManager();
        manager.RegisterPanel(new WorkspacePanelDescriptor(
                "merd.core.toolbar", "Toolbar", WorkspaceDockPlacement.Top, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired));
        manager.RegisterPanel(new WorkspacePanelDescriptor(
            "merd.core.editor", "Editor", WorkspaceDockPlacement.Center, true,
            Capabilities: WorkspacePanelCapabilities.IsRequired));
        manager.RegisterPanel(new WorkspacePanelDescriptor(
            "test.tool", "Tool", WorkspaceDockPlacement.Right));

        var layout = manager.Initialize();
        Assert.True(layout.ContainsPanel("test.tool"));

        manager.SetPanelVisibility("test.tool", true);
        Assert.True(manager.Layout!.Panels.Single(panel => panel.PanelId == "test.tool").IsVisible);
        manager.Reset();
        Assert.False(manager.Layout!.Panels.Single(panel => panel.PanelId == "test.tool").IsVisible);
    }
}
