using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace MERD.Avalonia.Docking;

public enum WorkspaceDockOrientation
{
    Horizontal,
    Vertical
}

public enum WorkspaceDockPlacement
{
    Left,
    Right,
    Top,
    Bottom,
    Center,
    Floating,
    Hidden
}

public enum WorkspacePanelKind
{
    Editor,
    Toolbar,
    Tool
}

public sealed record WorkspacePanelDescriptor(
    string PanelId,
    string Title,
    WorkspacePanelKind Kind,
    WorkspaceDockPlacement DefaultPlacement,
    bool IsVisible = false,
    double Proportion = 1,
    WorkspaceDockPlacement LastDockedPlacement = WorkspaceDockPlacement.Right,
    double MinWidth = 160,
    double MinHeight = 120);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(WorkspaceSplitNode), "split")]
[JsonDerivedType(typeof(WorkspaceTabGroupNode), "tabs")]
public abstract record WorkspaceLayoutNode(string NodeId, double Proportion = 1);

public sealed record WorkspaceSplitNode(
    string NodeId,
    WorkspaceDockOrientation Orientation,
    ImmutableArray<WorkspaceLayoutNode> Children,
    double Proportion = 1) : WorkspaceLayoutNode(NodeId, Proportion);

public sealed record WorkspaceTabGroupNode(
    string NodeId,
    ImmutableArray<string> PanelIds,
    string? ActivePanelId,
    double Proportion = 1) : WorkspaceLayoutNode(NodeId, Proportion);

public sealed record WorkspaceFloatingWindowState(
    string WindowId,
    WorkspaceLayoutNode Layout,
    double X,
    double Y,
    double Width,
    double Height,
    string? MonitorId = null,
    bool IsMaximized = false);

public sealed record WorkspaceLayoutState(
    int SchemaVersion,
    WorkspaceLayoutNode Root,
    ImmutableArray<WorkspacePanelDescriptor> Panels,
    ImmutableArray<WorkspaceFloatingWindowState> FloatingWindows,
    string? ActivePanelId)
{
    public const int CurrentSchemaVersion = 4;

    public static WorkspaceLayoutState CreateDefault(
        IEnumerable<WorkspacePanelDescriptor> panels)
    {
        ArgumentNullException.ThrowIfNull(panels);
        var descriptors = panels
            .GroupBy(panel => panel.PanelId, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToImmutableArray();

        var toolbar = descriptors.FirstOrDefault(panel => panel.Kind == WorkspacePanelKind.Toolbar);
        var editor = descriptors.FirstOrDefault(panel => panel.Kind == WorkspacePanelKind.Editor);
        if (toolbar is null || editor is null)
        {
            throw new InvalidOperationException(
                "The default workspace requires one toolbar and one editor panel.");
        }

        var editorGroup = new WorkspaceTabGroupNode(
            "merd.workspace.editor-group",
            [editor.PanelId],
            editor.PanelId);
        var root = new WorkspaceSplitNode(
            "merd.workspace.root",
            WorkspaceDockOrientation.Vertical,
            [
                new WorkspaceTabGroupNode(
                    "merd.workspace.toolbar-group",
                    [toolbar.PanelId],
                    toolbar.PanelId,
                    0.08),
                editorGroup
            ]);

        var visible = descriptors
            .Select(panel => panel with
            {
                IsVisible = panel.PanelId == toolbar.PanelId || panel.PanelId == editor.PanelId,
                LastDockedPlacement = panel.PanelId == toolbar.PanelId
                    ? WorkspaceDockPlacement.Top
                    : panel.PanelId == editor.PanelId
                        ? WorkspaceDockPlacement.Center
                        : panel.LastDockedPlacement
            })
            .ToImmutableArray();

        return new WorkspaceLayoutState(
            CurrentSchemaVersion,
            root,
            visible,
            ImmutableArray<WorkspaceFloatingWindowState>.Empty,
            editor.PanelId);
    }

    public bool ContainsPanel(string panelId)
        => Panels.Any(panel => string.Equals(panel.PanelId, panelId, StringComparison.Ordinal));

    public WorkspaceLayoutState WithPanelVisibility(string panelId, bool isVisible)
    {
        if (!ContainsPanel(panelId)) return this;
        return this with
        {
            Panels = Panels
                .Select(panel => panel.PanelId == panelId
                    ? panel with { IsVisible = isVisible }
                    : panel)
                .ToImmutableArray()
        };
    }
}
