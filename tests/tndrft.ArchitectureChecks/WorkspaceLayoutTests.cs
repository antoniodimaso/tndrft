using System.Collections.Immutable;
using tndrft.Avalonia.Docking;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class WorkspaceLayoutTests
{
    [Fact]
    public void DefaultLayoutKeepsToolbarAndEditorVisibleAndToolsHidden()
    {
        var layout = WorkspaceLayoutState.CreateDefault(
        [
            new WorkspacePanelLayoutRecord(
                "tndrft.core.toolbar", "Toolbar", WorkspaceDockPlacement.Top, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired
                    | WorkspacePanelCapabilities.CanCollapseContent
                    | WorkspacePanelCapabilities.CanMove
                    | WorkspacePanelCapabilities.IsWorkspaceEdgeBand),
            new WorkspacePanelLayoutRecord(
                "tndrft.core.editor", "Editor", WorkspaceDockPlacement.Center, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired
                    | WorkspacePanelCapabilities.CanMove
                    | WorkspacePanelCapabilities.CanJoinTabGroup),
            new WorkspacePanelLayoutRecord(
                "test.tool", "Tool", WorkspaceDockPlacement.Right)
        ]);

        Assert.Equal(WorkspaceLayoutState.CurrentSchemaVersion, layout.SchemaVersion);
        Assert.Equal("tndrft.core.editor", layout.ActivePanelId);
        Assert.Contains(layout.Panels, panel => panel.PanelId == "tndrft.core.toolbar" && panel.IsVisible);
        Assert.Contains(layout.Panels, panel => panel.PanelId == "tndrft.core.editor" && panel.IsVisible);
        Assert.Contains(layout.Panels, panel => panel.PanelId == "test.tool" && !panel.IsVisible);
        var toolbar = layout.Panels.Single(panel => panel.PanelId == "tndrft.core.toolbar");
        Assert.True(toolbar.Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired));
        Assert.True(toolbar.Capabilities.HasFlag(WorkspacePanelCapabilities.CanCollapseContent));
        Assert.True(toolbar.Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove));
        Assert.True(toolbar.Capabilities.HasFlag(
            WorkspacePanelCapabilities.IsWorkspaceEdgeBand));
        Assert.False(toolbar.Capabilities.HasFlag(WorkspacePanelCapabilities.CanHide));

        var editor = layout.Panels.Single(panel => panel.PanelId == "tndrft.core.editor");
        Assert.True(editor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove));
        Assert.True(editor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanJoinTabGroup));

        var root = Assert.IsType<WorkspaceSplitNode>(layout.Root);
        Assert.Equal(WorkspaceDockOrientation.Vertical, root.Orientation);
        Assert.Equal(2, root.Children.Length);
        Assert.Equal("tndrft.core.toolbar", Assert.Single(
            Assert.IsType<WorkspacePanelGroupNode>(root.Children[0]).PanelIds));
        Assert.Equal("tndrft.core.editor", Assert.Single(
            Assert.IsType<WorkspacePanelGroupNode>(root.Children[1]).PanelIds));
    }

    [Fact]
    public void SerializerRoundTripsSplitsAndPanelGroups()
    {
        var panels = ImmutableArray.Create(
            new WorkspacePanelLayoutRecord(
                "tndrft.core.toolbar", "Toolbar", WorkspaceDockPlacement.Top, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired,
                ExpandedProportion: 0.12),
            new WorkspacePanelLayoutRecord(
                "tndrft.core.editor", "Editor", WorkspaceDockPlacement.Center, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired),
            new WorkspacePanelLayoutRecord(
                "test.tool", "Tool", WorkspaceDockPlacement.Right));
        var editor = new WorkspacePanelGroupNode("editor", ["tndrft.core.editor"], "tndrft.core.editor");
        var root = new WorkspaceSplitNode(
            "root",
            WorkspaceDockOrientation.Horizontal,
            [
                new WorkspacePanelGroupNode("toolbar", ["tndrft.core.toolbar"], "tndrft.core.toolbar", 0.2),
                editor
            ]);
        var state = new WorkspaceLayoutState(
            WorkspaceLayoutState.CurrentSchemaVersion,
            root,
            panels,
            "tndrft.core.editor");

        var json = WorkspaceLayoutSerializer.Serialize(state);
        Assert.Contains("\"$type\": \"split\"", json, StringComparison.Ordinal);
        Assert.True(WorkspaceLayoutSerializer.TryDeserialize(json, out var restored));
        Assert.NotNull(restored);
        Assert.Equal(state.SchemaVersion, restored!.SchemaVersion);
        Assert.Equal(state.ActivePanelId, restored.ActivePanelId);
        var restoredRoot = Assert.IsType<WorkspaceSplitNode>(restored.Root);
        Assert.Equal(WorkspaceDockOrientation.Horizontal, restoredRoot.Orientation);
        Assert.Equal(2, restoredRoot.Children.Length);
        Assert.Equal("tndrft.core.toolbar", Assert.IsType<WorkspacePanelGroupNode>(restoredRoot.Children[0]).PanelIds[0]);
        Assert.Equal(
            0.12,
            restored.Panels.Single(panel => panel.PanelId == "tndrft.core.toolbar").ExpandedProportion);
        Assert.DoesNotContain("floatingWindows", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LayoutNormalizationRemovesEmptyGroupsAndCollapsesSingletonSplits()
    {
        var state = WorkspaceLayoutState.CreateDefault(
        [
            new WorkspacePanelLayoutRecord(
                "tndrft.core.editor", "Editor", WorkspaceDockPlacement.Center, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired),
            new WorkspacePanelLayoutRecord(
                "test.tool", "Tool", WorkspaceDockPlacement.Right, true)
        ]) with
        {
            Root = new WorkspaceSplitNode(
                "root",
                WorkspaceDockOrientation.Horizontal,
                [
                    new WorkspacePanelGroupNode("empty", [], null),
                    new WorkspacePanelGroupNode(
                        "merged",
                        ["tndrft.core.editor", "test.tool"],
                        "tndrft.core.editor")
                ])
        };

        var normalized = state.Normalize(
            new HashSet<string>(["tndrft.core.editor", "test.tool"], StringComparer.Ordinal));

        var group = Assert.IsType<WorkspacePanelGroupNode>(normalized.Root);
        Assert.True(group.PanelIds.SequenceEqual(["tndrft.core.editor", "test.tool"]));
        Assert.Equal("tndrft.core.editor", group.ActivePanelId);
        Assert.All(normalized.Panels, panel => Assert.True(panel.IsVisible));
    }

    [Fact]
    public void LayoutNormalizationPromotesEdgeBandOutOfIllegalNestedGroups()
    {
        var toolbar = new WorkspacePanelLayoutRecord(
            "test.toolbar",
            "Toolbar",
            WorkspaceDockPlacement.Top,
            true,
            LastDockedPlacement: WorkspaceDockPlacement.Top,
            Capabilities: WorkspacePanelCapabilities.IsRequired
                | WorkspacePanelCapabilities.IsWorkspaceEdgeBand);
        var editor = new WorkspacePanelLayoutRecord(
            "test.editor",
            "Editor",
            WorkspaceDockPlacement.Center,
            true,
            Capabilities: WorkspacePanelCapabilities.IsRequired);
        var state = new WorkspaceLayoutState(
            WorkspaceLayoutState.CurrentSchemaVersion,
            new WorkspaceSplitNode(
                "legacy-root",
                WorkspaceDockOrientation.Horizontal,
                [
                    new WorkspacePanelGroupNode("illegal-group", [toolbar.PanelId], toolbar.PanelId),
                    new WorkspacePanelGroupNode("editor-group", [editor.PanelId], editor.PanelId)
                ]),
            [toolbar, editor],
            editor.PanelId);

        var normalized = state.Normalize(
            new HashSet<string>([toolbar.PanelId, editor.PanelId], StringComparer.Ordinal));

        var root = Assert.IsType<WorkspaceSplitNode>(normalized.Root);
        Assert.Equal(WorkspaceDockOrientation.Vertical, root.Orientation);
        var toolbarGroup = Assert.IsType<WorkspacePanelGroupNode>(root.Children[0]);
        Assert.True(toolbarGroup.PanelIds.SequenceEqual([toolbar.PanelId]));
        Assert.DoesNotContain(
            root.Children.Skip(1),
            child => child is WorkspacePanelGroupNode group
                && group.PanelIds.Contains(toolbar.PanelId, StringComparer.Ordinal));
        Assert.Contains(normalized.Panels, panel => panel.PanelId == toolbar.PanelId && panel.IsVisible);
    }

    [Theory]
    [InlineData(WorkspaceDockPlacement.Left, 0)]
    [InlineData(WorkspaceDockPlacement.Right, 1)]
    public void SideEdgeBandsOwnTheFullWorkspaceEdge(
        WorkspaceDockPlacement placement,
        int expectedBandIndex)
    {
        var toolbar = new WorkspacePanelLayoutRecord(
            "test.toolbar",
            "Toolbar",
            placement,
            true,
            LastDockedPlacement: placement,
            Capabilities: WorkspacePanelCapabilities.IsRequired
                | WorkspacePanelCapabilities.IsWorkspaceEdgeBand);
        var editor = new WorkspacePanelLayoutRecord(
            "test.editor",
            "Editor",
            WorkspaceDockPlacement.Center,
            true,
            Capabilities: WorkspacePanelCapabilities.IsRequired);

        var layout = WorkspaceLayoutState.CreateDefault([toolbar, editor]);

        var root = Assert.IsType<WorkspaceSplitNode>(layout.Root);
        Assert.Equal(WorkspaceDockOrientation.Horizontal, root.Orientation);
        var band = Assert.IsType<WorkspacePanelGroupNode>(root.Children[expectedBandIndex]);
        Assert.Equal(toolbar.PanelId, Assert.Single(band.PanelIds));
        var contentIndex = expectedBandIndex == 0 ? 1 : 0;
        Assert.Equal(editor.PanelId, Assert.Single(
            Assert.IsType<WorkspacePanelGroupNode>(root.Children[contentIndex]).PanelIds));
    }

    [Fact]
    public void SerializerMigratesPreviousSchemaAndRejectsCorruptLayouts()
    {
        Assert.False(WorkspaceLayoutSerializer.TryDeserialize("{\"tndrft.core.editor\":{}}", out _));

        var currentWorkspace = WorkspaceLayoutState.CreateDefault(
        [
            new WorkspacePanelLayoutRecord(
                "tndrft.core.toolbar", "Toolbar", WorkspaceDockPlacement.Top, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired),
            new WorkspacePanelLayoutRecord(
                "tndrft.core.editor", "Editor", WorkspaceDockPlacement.Center, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired)
        ]);
        var previousWorkspaceSchema = WorkspaceLayoutSerializer.Serialize(currentWorkspace)
            .Replace(
                $"\"schemaVersion\": {WorkspaceLayoutState.CurrentSchemaVersion}",
                $"\"schemaVersion\": {WorkspaceLayoutState.CurrentSchemaVersion - 1}",
                StringComparison.Ordinal);
        Assert.True(WorkspaceLayoutSerializer.TryDeserialize(previousWorkspaceSchema, out var migrated));
        Assert.Equal(WorkspaceLayoutState.CurrentSchemaVersion, migrated!.SchemaVersion);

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
    public void SerializerPreservesAndValidatesHiddenPanelRestoreSlots()
    {
        var slot = new WorkspacePanelRestoreSlot(
            "left.group",
            1,
            WorkspaceDockPlacement.Left,
            0.28,
            312,
            640,
            "tndrft.core.editor",
            InsertAfterSibling: false);
        var state = WorkspaceLayoutState.CreateDefault(
        [
            new WorkspacePanelLayoutRecord(
                "tndrft.core.editor", "Editor", WorkspaceDockPlacement.Center, true,
                Capabilities: WorkspacePanelCapabilities.IsRequired
                    | WorkspacePanelCapabilities.CanMove
                    | WorkspacePanelCapabilities.CanJoinTabGroup),
            new WorkspacePanelLayoutRecord(
                "test.tool", "Tool", WorkspaceDockPlacement.Left,
                RestoreSlot: slot)
        ]);

        var json = WorkspaceLayoutSerializer.Serialize(state);
        Assert.Contains("\"title\": \"Editor\"", json, StringComparison.Ordinal);
        Assert.Contains("\"defaultPlacement\":", json, StringComparison.Ordinal);
        Assert.Contains("\"capabilities\":", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"state\":", json, StringComparison.Ordinal);
        Assert.True(WorkspaceLayoutSerializer.TryDeserialize(json, out var restored));
        Assert.Equal(slot, restored!.Panels.Single(panel => panel.PanelId == "test.tool").RestoreSlot);

        var invalid = state with
        {
            Panels = state.Panels.Select(panel => panel.PanelId == "test.tool"
                ? panel with { RestoreSlot = slot with { Width = double.NaN } }
                : panel).ToImmutableArray()
        };
        Assert.Throws<InvalidDataException>(() => WorkspaceLayoutSerializer.Serialize(invalid));
    }

    [Fact]
    public void ManagerDiscardsUnknownPanelsButPreservesValidLayoutState()
    {
        var manager = new WorkspaceDockManager();
        manager.RegisterPanel(Registration(
            "tndrft.core.toolbar", "Toolbar", WorkspaceDockPlacement.Top,
            WorkspacePanelCapabilities.IsRequired));
        manager.RegisterPanel(Registration(
            "tndrft.core.editor", "Editor", WorkspaceDockPlacement.Center,
            WorkspacePanelCapabilities.IsRequired));
        manager.RegisterPanel(Registration(
            "test.tool", "Tool", WorkspaceDockPlacement.Right));

        var layout = manager.Initialize();
        Assert.True(layout.ContainsPanel("test.tool"));

        manager.SetPanelVisibility("test.tool", true);
        Assert.True(manager.Layout!.Panels.Single(panel => panel.PanelId == "test.tool").IsVisible);
        manager.Reset();
        Assert.False(manager.Layout!.Panels.Single(panel => panel.PanelId == "test.tool").IsVisible);
    }

    [Fact]
    public void ManagerUsesRegisteredCapabilitiesInsteadOfPersistedCapabilities()
    {
        var manager = new WorkspaceDockManager();
        var registered = Registration(
            "tndrft.core.editor",
            "Editor",
            WorkspaceDockPlacement.Center,
            WorkspacePanelCapabilities.IsRequired
                | WorkspacePanelCapabilities.CanMove
                | WorkspacePanelCapabilities.CanJoinTabGroup);
        manager.RegisterPanel(registered);
        var persistedRecord = manager.GetDefaultPanelLayout(registered.Instance.Definition.Id);
        var persisted = WorkspaceLayoutState.CreateDefault(
        [
            persistedRecord with
            {
                IsVisible = true,
                Capabilities = WorkspacePanelCapabilities.CanHide
                    | WorkspacePanelCapabilities.CanClose
            }
        ]);

        var restored = manager.Initialize(persisted);
        var editor = Assert.Single(restored.Panels);
        Assert.Equal(registered.Policy.Capabilities, editor.Capabilities);
        Assert.False(editor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanClose));
    }

    [Fact]
    public void ReopeningTabsUsesTheOriginalGroupAndAccountsForOtherHiddenTabs()
    {
        var manager = new WorkspaceDockManager();
        const WorkspacePanelCapabilities tabs = WorkspacePanelCapabilities.CanJoinTabGroup;
        manager.RegisterPanel(Registration("one", "One", WorkspaceDockPlacement.Center, tabs | WorkspacePanelCapabilities.CanHide));
        manager.RegisterPanel(Registration("two", "Two", WorkspaceDockPlacement.Center, tabs | WorkspacePanelCapabilities.CanHide));
        manager.RegisterPanel(Registration("three", "Three", WorkspaceDockPlacement.Center, tabs | WorkspacePanelCapabilities.IsRequired));
        var initial = manager.Initialize();
        var group = new WorkspacePanelGroupNode("shared", ["one", "two", "three"], "three", 0.6);
        manager.SetLayout(initial with { Root = group });
        Assert.True(manager.CanTogglePanel("two"));
        Assert.False(manager.CanTogglePanel("three"));

        manager.RecordPanelRestoreSlot(group, "one", WorkspaceDockPlacement.Center, 240, 300);
        group = group with { PanelIds = ["two", "three"] };
        manager.SetLayout(manager.Layout! with { Root = group });
        manager.RecordPanelRestoreSlot(group, "two", WorkspaceDockPlacement.Center, 240, 300);
        group = group with { PanelIds = ["three"] };
        manager.SetLayout(manager.Layout! with { Root = group });
        var beforeReopen = manager.Layout;

        var two = Assert.IsType<PanelRestorePlan.Join>(manager.PlanPanelRestore(group, "two"));
        Assert.Equal("shared", two.GroupId);
        Assert.Equal(0, two.TabIndex);
        Assert.Same(beforeReopen, manager.Layout);
        Assert.Equal(1, manager.Layout!.Panels.Single(panel => panel.PanelId == "two").RestoreSlot!.TabIndex);
        group = group with { PanelIds = group.PanelIds.Insert(two.TabIndex, "two") };
        var one = Assert.IsType<PanelRestorePlan.Join>(manager.PlanPanelRestore(group, "one"));
        Assert.Equal("shared", one.GroupId);
        Assert.Equal<string>(["one", "two", "three"], group.PanelIds.Insert(one.TabIndex, "one"));
    }

    [Fact]
    public void ReopeningAnEmptyGroupUsesTheRecordedSplitAndProportion()
    {
        var manager = new WorkspaceDockManager();
        manager.RegisterPanel(Registration("tool", "Tool", WorkspaceDockPlacement.Center, WorkspacePanelCapabilities.CanHide));
        manager.RegisterPanel(Registration("editor", "Editor", WorkspaceDockPlacement.Center, WorkspacePanelCapabilities.IsRequired));
        manager.RegisterPanel(Registration("side", "Side", WorkspaceDockPlacement.Left));
        var initial = manager.Initialize();
        var editor = new WorkspacePanelGroupNode("editor-group", ["editor"], "editor", 0.6);
        var side = new WorkspacePanelGroupNode("side-group", ["side"], "side", 0.4);
        var anchor = new WorkspaceSplitNode("adjacent-split", WorkspaceDockOrientation.Horizontal, [editor, side], 0.75);
        var group = new WorkspacePanelGroupNode("tool-group", ["tool"], "tool", 0.25);
        var split = new WorkspaceSplitNode("split", WorkspaceDockOrientation.Vertical, [anchor, group]);
        manager.SetLayout(initial with { Root = split });
        manager.RecordPanelRestoreSlot(split, "tool", WorkspaceDockPlacement.Center, 300, 180);
        manager.SetLayout(manager.Layout! with { Root = anchor });
        manager.Initialize(manager.Serialize());

        var plan = Assert.IsType<PanelRestorePlan.Split>(manager.PlanPanelRestore(anchor, "tool"));
        Assert.Equal("tool-group", plan.GroupId);
        Assert.Equal("adjacent-split", plan.TargetNodeId);
        Assert.Equal(WorkspaceDockPlacement.Bottom, plan.Edge);
        Assert.Equal(WorkspaceDockPlacement.Center, plan.Placement);
        Assert.Equal(0.25, plan.Proportion);
    }

    [Fact]
    public void PanelMoveRecordsOnlyAnAllowedDestination()
    {
        var manager = new WorkspaceDockManager();
        manager.RegisterPanel(Registration("moving", "Moving", WorkspaceDockPlacement.Left,
            WorkspacePanelCapabilities.IsRequired | WorkspacePanelCapabilities.CanMove,
            [WorkspaceDockPlacement.Left, WorkspaceDockPlacement.Right, WorkspaceDockPlacement.Center]));
        manager.RegisterPanel(Registration("fixed", "Fixed", WorkspaceDockPlacement.Center,
            WorkspacePanelCapabilities.IsRequired | WorkspacePanelCapabilities.CanJoinTabGroup));
        var original = manager.Initialize();

        Assert.False(manager.TryRecordPanelMove("moving", WorkspaceDockPlacement.Top));
        Assert.False(manager.TryRecordPanelMove("moving", WorkspaceDockPlacement.Center));
        Assert.False(manager.TryRecordPanelMove("fixed", WorkspaceDockPlacement.Left));
        Assert.Same(original, manager.Layout);

        Assert.True(manager.TryRecordPanelMove("moving", WorkspaceDockPlacement.Right));
        var current = Assert.IsType<WorkspaceLayoutState>(manager.Layout);
        Assert.Equal(WorkspaceDockPlacement.Right,
            current.Panels.Single(panel => panel.PanelId == "moving").LastDockedPlacement);
        Assert.Equal(WorkspaceDockPlacement.Left,
            original.Panels.Single(panel => panel.PanelId == "moving").LastDockedPlacement);
        Assert.Equal(original.Panels.Single(panel => panel.PanelId == "fixed"),
            current.Panels.Single(panel => panel.PanelId == "fixed"));
    }

    [Theory]
    [InlineData(WorkspaceDockPlacement.Left, WorkspaceDockOrientation.Horizontal, 0, 0.22)]
    [InlineData(WorkspaceDockPlacement.Right, WorkspaceDockOrientation.Horizontal, 1, 0.22)]
    [InlineData(WorkspaceDockPlacement.Top, WorkspaceDockOrientation.Vertical, 0, 0.3)]
    [InlineData(WorkspaceDockPlacement.Bottom, WorkspaceDockOrientation.Vertical, 1, 0.3)]
    public void EdgeBandMovePlansTheWholeEdgeWithoutCommittingTheLayout(
        WorkspaceDockPlacement destination, WorkspaceDockOrientation orientation, int bandIndex, double proportion)
    {
        var manager = new WorkspaceDockManager();
        manager.RegisterPanel(Registration("band", "Band", WorkspaceDockPlacement.Top,
            WorkspacePanelCapabilities.IsRequired | WorkspacePanelCapabilities.CanMove
                | WorkspacePanelCapabilities.IsWorkspaceEdgeBand, defaultProportion: 0.3));
        manager.RegisterPanel(Registration("content", "Content", WorkspaceDockPlacement.Center,
            WorkspacePanelCapabilities.IsRequired));
        var original = manager.Initialize();

        var plan = Assert.IsType<WorkspaceLayoutState>(manager.PlanEdgeBandMove(original, "band", destination, 1000));

        Assert.Same(original, manager.Layout);
        Assert.Equal(original.ActivePanelId, plan.ActivePanelId);
        var moved = plan.Panels.Single(panel => panel.PanelId == "band");
        Assert.Equal(destination, moved.LastDockedPlacement);
        Assert.Equal(proportion, moved.Proportion);
        Assert.Equal(proportion, moved.ExpandedProportion);
        var split = Assert.IsType<WorkspaceSplitNode>(plan.Root);
        Assert.Equal(orientation, split.Orientation);
        Assert.Equal("band", Assert.Single(Assert.IsType<WorkspacePanelGroupNode>(split.Children[bandIndex]).PanelIds));
        Assert.Equal("content", Assert.Single(Assert.IsType<WorkspacePanelGroupNode>(split.Children[1 - bandIndex]).PanelIds));
    }

    [Fact]
    public void EdgeBandMoveRejectsDestinationsOutsideTheCurrentHostingPolicy()
    {
        var manager = new WorkspaceDockManager();
        manager.RegisterPanel(Registration("band", "Band", WorkspaceDockPlacement.Top,
            WorkspacePanelCapabilities.IsRequired | WorkspacePanelCapabilities.CanMove
                | WorkspacePanelCapabilities.IsWorkspaceEdgeBand,
            [WorkspaceDockPlacement.Top, WorkspaceDockPlacement.Bottom]));
        var original = manager.Initialize();

        Assert.Null(manager.PlanEdgeBandMove(original, "band", WorkspaceDockPlacement.Right, 1000));
        Assert.Null(manager.PlanEdgeBandMove(original, "band", WorkspaceDockPlacement.Center, 1000));
        Assert.Same(original, manager.Layout);
    }

    [Fact]
    public void ManagerRestoresSideEdgeBandPlacementAndSize()
    {
        var manager = new WorkspaceDockManager();
        manager.RegisterPanel(Registration(
            "tndrft.core.toolbar",
            "Toolbar",
            WorkspaceDockPlacement.Top,
            WorkspacePanelCapabilities.IsRequired
                | WorkspacePanelCapabilities.IsWorkspaceEdgeBand));
        manager.RegisterPanel(Registration(
            "tndrft.core.editor",
            "Editor",
            WorkspaceDockPlacement.Center,
            WorkspacePanelCapabilities.IsRequired));
        var persisted = manager.CreateDefaultLayout();
        persisted = persisted with
        {
            Panels = persisted.Panels.Select(panel => panel.PanelId == "tndrft.core.toolbar"
                ? panel with
                {
                    LastDockedPlacement = WorkspaceDockPlacement.Left,
                    Proportion = 0.22,
                    ExpandedProportion = 0.22
                }
                : panel).ToImmutableArray()
        };

        var restored = manager.Initialize(persisted);

        var toolbar = restored.Panels.Single(panel => panel.PanelId == "tndrft.core.toolbar");
        Assert.Equal(WorkspaceDockPlacement.Left, toolbar.LastDockedPlacement);
        Assert.Equal(0.22, toolbar.Proportion);
        var root = Assert.IsType<WorkspaceSplitNode>(restored.Root);
        Assert.Equal(WorkspaceDockOrientation.Horizontal, root.Orientation);
        Assert.Equal("tndrft.core.toolbar", Assert.Single(
            Assert.IsType<WorkspacePanelGroupNode>(root.Children[0]).PanelIds));
    }

    private static PanelRegistration Registration(
        string id,
        string title,
        WorkspaceDockPlacement placement,
        WorkspacePanelCapabilities capabilities = WorkspacePanelCapabilities.None,
        IEnumerable<WorkspaceDockPlacement>? allowedPlacements = null,
        double defaultProportion = 1)
        => new(
            new PanelInstance(
                new PanelDefinition(id, title),
                new global::Avalonia.Controls.Border(),
                PanelLifetime.External),
            new PanelHostingPolicy(
                PanelHostingMode.Workspace,
                placement,
                allowedPlacements ?? (capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
                    ? [
                        WorkspaceDockPlacement.Left,
                        WorkspaceDockPlacement.Right,
                        WorkspaceDockPlacement.Top,
                        WorkspaceDockPlacement.Bottom
                    ]
                    : [
                        WorkspaceDockPlacement.Left,
                        WorkspaceDockPlacement.Right,
                        WorkspaceDockPlacement.Top,
                        WorkspaceDockPlacement.Bottom,
                        WorkspaceDockPlacement.Center
                    ]),
                capabilities,
                defaultProportion));
}
