using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace tndrft.Avalonia.Docking;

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

/// <summary>
/// Persistence boundary for schema 10. Definition and policy fields remain in
/// the serialized shape for compatibility, but runtime behavior is always
/// derived from the current <see cref="PanelRegistration"/>.
/// </summary>
public sealed record WorkspacePanelLayoutRecord(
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
    WorkspacePanelRestoreSlot? RestoreSlot = null,
    double ExpandedProportion = 0)
{
    [JsonIgnore]
    public PanelLayoutState State => new(
        PanelId,
        IsVisible,
        Proportion,
        LastDockedPlacement,
        IsContentCollapsed,
        RestoreSlot,
        ExpandedProportion);

    public WorkspacePanelLayoutRecord WithState(PanelLayoutState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!string.Equals(PanelId, state.PanelId, StringComparison.Ordinal))
            throw new PanelHostingContractException("Panel layout state belongs to a different panel.");
        return this with
        {
            IsVisible = state.IsVisible,
            Proportion = state.Proportion,
            LastDockedPlacement = state.LastDockedPlacement,
            IsContentCollapsed = state.IsContentCollapsed,
            RestoreSlot = state.RestoreSlot,
            ExpandedProportion = state.ExpandedProportion
        };
    }
}

public sealed record PanelLayoutState(
    string PanelId,
    bool IsVisible,
    double Proportion,
    WorkspaceDockPlacement LastDockedPlacement,
    bool IsContentCollapsed,
    WorkspacePanelRestoreSlot? RestoreSlot,
    double ExpandedProportion);

/// <summary>
/// Stable latent position retained while a panel is hidden. It is expressed in
/// tndrft workspace terms and never exposes Dock.Avalonia model objects.
/// </summary>
public sealed record WorkspacePanelRestoreSlot(
    string GroupId,
    int TabIndex,
    WorkspaceDockPlacement Placement,
    double Proportion,
    double Width,
    double Height,
    string? SiblingPanelId = null,
    bool InsertAfterSibling = true,
    string? AdjacentNodeId = null);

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
    ImmutableArray<WorkspacePanelLayoutRecord> Panels,
    string? ActivePanelId)
{
    public const int CurrentSchemaVersion = 10;

    /// <summary>
    /// Removes empty structural nodes and duplicate panel references from a
    /// captured layout. The canonical layout contains only panel groups and
    /// splits that currently own at least one registered panel.
    /// </summary>
    public WorkspaceLayoutState Normalize(IReadOnlySet<string> registeredPanelIds)
    {
        ArgumentNullException.ThrowIfNull(registeredPanelIds);
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        var edgeBandDescriptors = Panels
            .Where(panel => registeredPanelIds.Contains(panel.PanelId)
                && panel.Capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
                && ContainsPanel(Root, panel.PanelId))
            .ToArray();
        var edgeBandIds = edgeBandDescriptors
            .Select(panel => panel.PanelId)
            .ToHashSet(StringComparer.Ordinal);
        var root = NormalizeNode(Root, registeredPanelIds, edgeBandIds, referenced);
        foreach (var edgeBand in edgeBandDescriptors)
        {
            referenced.Add(edgeBand.PanelId);
        }
        root = ComposeEdgeBandRoot(
            root,
            edgeBandDescriptors
                .Select((panel, index) => (WorkspaceLayoutNode)new WorkspacePanelGroupNode(
                    $"tndrft.workspace.edge-band.{index}",
                    [panel.PanelId],
                    panel.PanelId,
                    Math.Max(panel.Proportion, 0.1)))
                .ToArray(),
            edgeBandDescriptors);
        if (root is null)
        {
            return this;
        }

        var visiblePanelIds = referenced;
        var panels = Panels
            .Where(panel => registeredPanelIds.Contains(panel.PanelId))
            .Select(panel => panel with
            {
                IsVisible = visiblePanelIds.Contains(panel.PanelId)
            })
            .ToImmutableArray();
        var activePanelId = ActivePanelId is { } active
            && visiblePanelIds.Contains(active)
                ? active
                : visiblePanelIds.FirstOrDefault();

        return this with
        {
            Root = root,
            Panels = panels,
            ActivePanelId = activePanelId
        };
    }

    public static WorkspaceLayoutState CreateDefault(
        IEnumerable<WorkspacePanelLayoutRecord> panels)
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

        var edgeBands = visible
            .Where(panel => panel.Capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand))
            .ToArray();
        var regularPanels = visible
            .Where(panel => !panel.Capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand))
            .ToArray();
        var docked = visible.ToArray();
        if (docked.Length == 0)
        {
            throw new InvalidOperationException(
                "The default workspace requires at least one docked panel.");
        }

        var groups = regularPanels
            .GroupBy(panel => panel.DefaultPlacement)
            .OrderBy(group => PlacementOrder(group.Key))
            .Select((group, index) => new WorkspacePanelGroupNode(
                $"tndrft.workspace.group.{index}",
                group.Select(panel => panel.PanelId).ToImmutableArray(),
                group.First().PanelId,
                group.Sum(panel => Math.Max(panel.Proportion, 0.1))))
            .Cast<WorkspaceLayoutNode>()
            .ToArray();

        WorkspaceLayoutNode? root = groups.Length switch
        {
            0 => null,
            1 => groups[0],
            _ => new WorkspaceSplitNode(
                "tndrft.workspace.content",
                WorkspaceDockOrientation.Vertical,
                groups.ToImmutableArray())
        };

        var normalized = descriptors
            .Select(panel => panel with
            {
                IsVisible = visible.Any(candidate => candidate.PanelId == panel.PanelId),
                LastDockedPlacement = panel.Capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
                    ? NormalizeEdgeBandPlacement(panel.DefaultPlacement)
                    : IsDockedPlacement(panel.DefaultPlacement)
                        ? panel.DefaultPlacement
                        : IsDockedPlacement(panel.LastDockedPlacement)
                            ? panel.LastDockedPlacement
                            : WorkspaceDockPlacement.Right
            })
            .ToImmutableArray();

        var normalizedEdgeBands = normalized
            .Where(panel => panel.Capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
                && panel.IsVisible)
            .ToArray();
        var edgeNodes = normalizedEdgeBands
            .Select((panel, index) => (WorkspaceLayoutNode)new WorkspacePanelGroupNode(
                $"tndrft.workspace.edge-band.{index}",
                [panel.PanelId],
                panel.PanelId,
                Math.Max(panel.Proportion, 0.1)))
            .ToArray();
        root = ComposeEdgeBandRoot(root, edgeNodes, normalizedEdgeBands);
        if (root is null)
        {
            throw new InvalidOperationException(
                "The default workspace requires at least one visible panel.");
        }

        return new WorkspaceLayoutState(
            CurrentSchemaVersion,
            root,
            normalized,
            regularPanels.FirstOrDefault(panel => panel.DefaultPlacement == WorkspaceDockPlacement.Center)?.PanelId
                ?? normalizedEdgeBands.FirstOrDefault()?.PanelId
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

    private static WorkspaceLayoutNode? NormalizeNode(
        WorkspaceLayoutNode node,
        IReadOnlySet<string> registeredPanelIds,
        IReadOnlySet<string> edgeBandIds,
        ISet<string> referenced)
        => node switch
        {
            WorkspacePanelGroupNode group => NormalizeGroup(
                group,
                registeredPanelIds,
                edgeBandIds,
                referenced),
            WorkspaceSplitNode split => NormalizeSplit(
                split,
                registeredPanelIds,
                edgeBandIds,
                referenced),
            _ => null
        };

    private static WorkspaceLayoutNode? NormalizeGroup(
        WorkspacePanelGroupNode group,
        IReadOnlySet<string> registeredPanelIds,
        IReadOnlySet<string> edgeBandIds,
        ISet<string> referenced)
    {
        var panelIds = group.PanelIds
            .Where(registeredPanelIds.Contains)
            .Where(panelId => !edgeBandIds.Contains(panelId))
            .Where(referenced.Add)
            .ToImmutableArray();
        if (panelIds.IsDefaultOrEmpty)
        {
            return null;
        }

        var active = panelIds.Contains(group.ActivePanelId ?? string.Empty, StringComparer.Ordinal)
            ? group.ActivePanelId
            : panelIds[0];
        return group with
        {
            PanelIds = panelIds,
            ActivePanelId = active,
            Proportion = SanitizeProportion(group.Proportion)
        };
    }

    private static WorkspaceLayoutNode? NormalizeSplit(
        WorkspaceSplitNode split,
        IReadOnlySet<string> registeredPanelIds,
        IReadOnlySet<string> edgeBandIds,
        ISet<string> referenced)
    {
        var children = split.Children
            .Select(child => NormalizeNode(child, registeredPanelIds, edgeBandIds, referenced))
            .Where(child => child is not null)
            .Cast<WorkspaceLayoutNode>()
            .ToImmutableArray();
        return children.Length switch
        {
            0 => null,
            1 => children[0],
            _ => split with
            {
                Children = children,
                Proportion = SanitizeProportion(split.Proportion)
            }
        };
    }

    private static double SanitizeProportion(double proportion)
        => double.IsFinite(proportion) && proportion > 0 ? proportion : 1;

    private static WorkspaceLayoutNode? ComposeEdgeBandRoot(
        WorkspaceLayoutNode? contentRoot,
        IReadOnlyList<WorkspaceLayoutNode> edgeNodes,
        IReadOnlyList<WorkspacePanelLayoutRecord> edgeBands)
    {
        var top = edgeNodes
            .Zip(edgeBands)
            .Where(pair => NormalizeEdgeBandPlacement(pair.Second.LastDockedPlacement)
                == WorkspaceDockPlacement.Top)
            .Select(pair => pair.First)
            .ToList();
        var bottom = edgeNodes
            .Zip(edgeBands)
            .Where(pair => NormalizeEdgeBandPlacement(pair.Second.LastDockedPlacement)
                == WorkspaceDockPlacement.Bottom)
            .Select(pair => pair.First)
            .ToList();
        var left = edgeNodes
            .Zip(edgeBands)
            .Where(pair => NormalizeEdgeBandPlacement(pair.Second.LastDockedPlacement)
                == WorkspaceDockPlacement.Left)
            .Select(pair => pair.First)
            .ToList();
        var right = edgeNodes
            .Zip(edgeBands)
            .Where(pair => NormalizeEdgeBandPlacement(pair.Second.LastDockedPlacement)
                == WorkspaceDockPlacement.Right)
            .Select(pair => pair.First)
            .ToList();
        var verticalChildren = top
            .Concat(contentRoot is null ? [] : [contentRoot])
            .Concat(bottom)
            .ToImmutableArray();
        WorkspaceLayoutNode? verticalRoot = verticalChildren.Length switch
        {
            0 => null,
            1 => verticalChildren[0],
            _ => new WorkspaceSplitNode(
                "tndrft.workspace.vertical-root",
                WorkspaceDockOrientation.Vertical,
                verticalChildren)
        };
        var horizontalChildren = left
            .Concat(verticalRoot is null ? [] : [verticalRoot])
            .Concat(right)
            .ToImmutableArray();
        return horizontalChildren.Length switch
        {
            0 => null,
            1 => horizontalChildren[0],
            _ => new WorkspaceSplitNode(
                "tndrft.workspace.root",
                WorkspaceDockOrientation.Horizontal,
                horizontalChildren)
        };
    }

    private static WorkspaceDockPlacement NormalizeEdgeBandPlacement(
        WorkspaceDockPlacement placement)
        => placement is WorkspaceDockPlacement.Left
            or WorkspaceDockPlacement.Right
            or WorkspaceDockPlacement.Bottom
            ? placement
            : WorkspaceDockPlacement.Top;

    private static bool ContainsPanel(WorkspaceLayoutNode node, string panelId)
        => node switch
        {
            WorkspacePanelGroupNode group => group.PanelIds.Contains(panelId, StringComparer.Ordinal),
            WorkspaceSplitNode split => split.Children.Any(child => ContainsPanel(child, panelId)),
            _ => false
        };
}
