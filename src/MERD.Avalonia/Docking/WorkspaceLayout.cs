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
    Hidden
}

[Flags]
public enum WorkspacePanelCapabilities
{
    None = 0,
    CanMove = 1 << 0,
    CanHide = 1 << 1,
    CanClose = 1 << 2,
    CanJoinTabGroup = 1 << 3,
    CanCollapseContent = 1 << 4,
    IsRequired = 1 << 5,
    CanMoveBetweenWorkspaceEdges = 1 << 6
}

public sealed record WorkspacePanelDescriptor(
    string PanelId,
    string Title,
    WorkspaceDockPlacement DefaultPlacement,
    bool IsVisible = false,
    double Proportion = 1,
    WorkspaceDockPlacement LastDockedPlacement = WorkspaceDockPlacement.Right,
    double MinWidth = 160,
    double MinHeight = 120,
    WorkspacePanelCapabilities Capabilities = WorkspacePanelCapabilities.None,
    bool IsContentCollapsed = false,
    WorkspacePanelRestoreSlot? RestoreSlot = null)
{
    [JsonIgnore]
    public bool IsFixedHostPanel
        => Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired)
            && Capabilities.HasFlag(WorkspacePanelCapabilities.CanCollapseContent)
            && !Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove);

    [JsonIgnore]
    public bool IsCentralAnchorPanel
        => DefaultPlacement == WorkspaceDockPlacement.Center
            && Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired)
            && !Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove)
            && !Capabilities.HasFlag(WorkspacePanelCapabilities.CanHide)
            && !Capabilities.HasFlag(WorkspacePanelCapabilities.CanClose);
}

/// <summary>
/// Stable latent position retained while a panel is hidden. It is expressed in
/// MERD workspace terms and never exposes Dock.Avalonia model objects.
/// </summary>
public sealed record WorkspacePanelRestoreSlot(
    string GroupId,
    int TabIndex,
    WorkspaceDockPlacement Placement,
    double Proportion,
    double Width,
    double Height,
    string? SiblingPanelId = null,
    bool InsertAfterSibling = true);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(WorkspaceSplitNode), "split")]
[JsonDerivedType(typeof(WorkspacePanelGroupNode), "group")]
public abstract record WorkspaceLayoutNode(string NodeId, double Proportion = 1);

public sealed record WorkspaceSplitNode(
    string NodeId,
    WorkspaceDockOrientation Orientation,
    ImmutableArray<WorkspaceLayoutNode> Children,
    double Proportion = 1) : WorkspaceLayoutNode(NodeId, Proportion);

public sealed record WorkspacePanelGroupNode(
    string NodeId,
    ImmutableArray<string> PanelIds,
    string? ActivePanelId,
    double Proportion = 1) : WorkspaceLayoutNode(NodeId, Proportion);

public sealed record WorkspaceLayoutState(
    int SchemaVersion,
    WorkspaceLayoutNode Root,
    ImmutableArray<WorkspacePanelDescriptor> Panels,
    string? ActivePanelId)
{
    public const int CurrentSchemaVersion = 7;

    public static WorkspaceLayoutState CreateDefault(
        IEnumerable<WorkspacePanelDescriptor> panels)
    {
        ArgumentNullException.ThrowIfNull(panels);
        var descriptors = panels
            .GroupBy(panel => panel.PanelId, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToImmutableArray();

        var visible = descriptors
            .Where(panel => panel.IsVisible
                || panel.Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired))
            .ToArray();
        if (visible.Length == 0)
        {
            throw new InvalidOperationException(
                "The default workspace requires at least one visible panel.");
        }

        var docked = visible.Where(panel => !panel.IsFixedHostPanel).ToArray();
        if (docked.Length == 0)
        {
            throw new InvalidOperationException(
                "The default workspace requires at least one docked panel.");
        }

        var groups = docked
            .GroupBy(panel => panel.DefaultPlacement)
            .OrderBy(group => PlacementOrder(group.Key))
            .Select((group, index) => new WorkspacePanelGroupNode(
                $"merd.workspace.group.{index}",
                group.Select(panel => panel.PanelId).ToImmutableArray(),
                group.First().PanelId,
                group.Sum(panel => Math.Max(panel.Proportion, 0.1))))
            .Cast<WorkspaceLayoutNode>()
            .ToArray();

        WorkspaceLayoutNode root = groups.Length == 1
            ? groups[0]
            : new WorkspaceSplitNode(
                "merd.workspace.root",
                WorkspaceDockOrientation.Vertical,
                groups.ToImmutableArray());

        var normalized = descriptors
            .Select(panel => panel with
            {
                IsVisible = visible.Any(candidate => candidate.PanelId == panel.PanelId),
                LastDockedPlacement = IsDockedPlacement(panel.DefaultPlacement)
                    ? panel.DefaultPlacement
                    : IsDockedPlacement(panel.LastDockedPlacement)
                        ? panel.LastDockedPlacement
                        : WorkspaceDockPlacement.Right
            })
            .ToImmutableArray();

        return new WorkspaceLayoutState(
            CurrentSchemaVersion,
            root,
            normalized,
            docked.FirstOrDefault(panel => panel.DefaultPlacement == WorkspaceDockPlacement.Center)?.PanelId
                ?? docked[0].PanelId);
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

    private static int PlacementOrder(WorkspaceDockPlacement placement)
        => placement switch
        {
            WorkspaceDockPlacement.Top => 0,
            WorkspaceDockPlacement.Left => 1,
            WorkspaceDockPlacement.Center => 2,
            WorkspaceDockPlacement.Right => 3,
            WorkspaceDockPlacement.Bottom => 4,
            _ => 5
        };

    private static bool IsDockedPlacement(WorkspaceDockPlacement placement)
        => placement is WorkspaceDockPlacement.Left
            or WorkspaceDockPlacement.Right
            or WorkspaceDockPlacement.Top
            or WorkspaceDockPlacement.Bottom
            or WorkspaceDockPlacement.Center;
}
