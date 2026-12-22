using System.Collections.Immutable;

namespace tndrft.Avalonia.Docking;

/// <summary>
/// Host-owned seam between tndrft's generic workspace model and the visual docking engine.
/// Dock.Avalonia is intentionally consumed by the adapter layer only; panels and plugins
/// exchange descriptors and controls, never Dock model types.
/// </summary>
public sealed class WorkspaceDockManager
{
    // The initial width for a vertical edge band before the user resizes it.
    private const double SideEdgeBandInitialWidth = 220;
    private readonly Dictionary<string, PanelRegistration> _registeredPanels = new(StringComparer.Ordinal);
    private WorkspaceLayoutState? _layout;

    public WorkspaceDockManager() { }

    public WorkspaceLayoutState? Layout => _layout;
    public bool IsInitialized => _layout is not null;

    public WorkspaceLayoutState CreateDefaultLayout()
        => WorkspaceLayoutState.CreateDefault(_registeredPanels.Values.Select(CreateLayoutRecord));

    public WorkspacePanelLayoutRecord GetDefaultPanelLayout(string panelId)
    {
        EnsureKnownPanel(panelId);
        return CreateLayoutRecord(_registeredPanels[panelId]);
    }

    public void RegisterPanel(PanelRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        if (registration.Policy.Mode != PanelHostingMode.Workspace)
            throw new PanelHostingContractException("Workspace hosts accept only workspace panel policies.");
        var panelId = registration.Instance.Definition.Id;
        if (!_registeredPanels.TryAdd(panelId, registration))
        {
            throw new InvalidOperationException(
                $"Workspace panel '{panelId}' is already registered.");
        }
    }

    public WorkspaceLayoutState Initialize(string? persistedLayout = null)
    {
        var defaults = CreateDefaultLayout();
        if (persistedLayout is null
            || !WorkspaceLayoutSerializer.TryDeserialize(persistedLayout, out var saved)
            || saved is null)
        {
            _layout = defaults;
            return _layout;
        }

        return Initialize(saved);
    }

    public WorkspaceLayoutState Initialize(WorkspaceLayoutState persistedLayout)
    {
        ArgumentNullException.ThrowIfNull(persistedLayout);
        var defaults = CreateDefaultLayout();

        var compatible = persistedLayout with
        {
            Panels = _registeredPanels.Values
                .Select(registration =>
                {
                    var current = CreateLayoutRecord(registration);
                    var saved = persistedLayout.Panels.FirstOrDefault(panel =>
                        string.Equals(panel.PanelId, current.PanelId, StringComparison.Ordinal));
                    if (saved is null) return current;
                    var savedState = saved.State with
                    {
                        LastDockedPlacement = saved.LastDockedPlacement == WorkspaceDockPlacement.Hidden
                            ? current.DefaultPlacement
                            : saved.LastDockedPlacement
                    };
                    return current.WithState(savedState);
                })
                .ToImmutableArray()
        };
        _layout = EnsureRequiredPanels(compatible, defaults)
            .Normalize(_registeredPanels.Keys.ToHashSet(StringComparer.Ordinal));
        return _layout;
    }

    public string Serialize()
    {
        if (_layout is null) throw new InvalidOperationException("Workspace has not been initialized.");
        return WorkspaceLayoutSerializer.Serialize(_layout);
    }

    public void Reset() => _layout = CreateDefaultLayout();

    public void SetPanelVisibility(string panelId, bool isVisible)
    {
        EnsureKnownPanel(panelId);
        if (_layout is null) throw new InvalidOperationException("Workspace has not been initialized.");
        _layout = _layout.WithPanelVisibility(panelId, isVisible);
    }

    public void SetLayout(WorkspaceLayoutState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var known = _registeredPanels.Keys.ToHashSet(StringComparer.Ordinal);
        if (state.Panels.Any(panel => !known.Contains(panel.PanelId)))
        {
            throw new InvalidDataException("Workspace layout contains an unregistered panel.");
        }
        _layout = state.Normalize(known);
    }

    private void EnsureKnownPanel(string panelId)
    {
        if (!_registeredPanels.ContainsKey(panelId))
        {
            throw new KeyNotFoundException($"Workspace panel '{panelId}' is not registered.");
        }
    }

    private WorkspaceLayoutState EnsureRequiredPanels(
        WorkspaceLayoutState candidate,
        WorkspaceLayoutState defaults)
    {
        var panels = _registeredPanels.Values
            .Select(registration =>
            {
                var current = CreateLayoutRecord(registration);
                return candidate.Panels.FirstOrDefault(panel => panel.PanelId == current.PanelId)
                    ?? current;
            })
            .ToArray()
            .ToImmutableArray();
        var requiredPanelIds = _registeredPanels.Values
            .Where(panel => panel.Policy.Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired))
            .Select(panel => panel.Instance.Definition.Id)
            .ToHashSet(StringComparer.Ordinal);
        var candidatePanelIds = EnumeratePanelIds(candidate.Root).ToHashSet(StringComparer.Ordinal);
        var root = requiredPanelIds.IsSubsetOf(candidatePanelIds)
            ? candidate.Root
            : defaults.Root;
        return candidate with
        {
            Root = root,
            Panels = panels,
            ActivePanelId = panels.Any(panel => panel.PanelId == candidate.ActivePanelId)
                ? candidate.ActivePanelId
                : defaults.ActivePanelId
        };
    }

    internal bool TryRecordPanelMove(string panelId, WorkspaceDockPlacement placement)
    {
        EnsureKnownPanel(panelId);
        if (!_registeredPanels[panelId].Policy.AllowsMoveTo(placement)) return false;
        SetPanelDockedPlacement(panelId, placement);
        return true;
    }

    internal WorkspaceLayoutState? PlanEdgeBandMove(
        WorkspaceLayoutState beforeMove,
        string panelId,
        WorkspaceDockPlacement placement,
        double workspaceWidth)
    {
        ArgumentNullException.ThrowIfNull(beforeMove);
        EnsureKnownPanel(panelId);
        var policy = _registeredPanels[panelId].Policy;
        if (!policy.Capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
            || !policy.AllowsMoveTo(placement)) return null;

        var current = beforeMove.Panels.Single(panel => panel.PanelId == panelId);
        var moved = current with { LastDockedPlacement = placement };
        if (placement is WorkspaceDockPlacement.Left or WorkspaceDockPlacement.Right)
        {
            var proportion = Math.Clamp(
                SideEdgeBandInitialWidth / Math.Max(workspaceWidth, SideEdgeBandInitialWidth), 0.1, 0.5);
            moved = moved with { Proportion = proportion, ExpandedProportion = proportion };
        }

        var plan = beforeMove with { Panels = beforeMove.Panels.Replace(current, moved) };
        return plan.Normalize(_registeredPanels.Keys.ToHashSet(StringComparer.Ordinal));
    }

    public void SetPanelDockedPlacement(
        string panelId,
        WorkspaceDockPlacement placement)
    {
        EnsureKnownPanel(panelId);
        if (placement is not (WorkspaceDockPlacement.Left
            or WorkspaceDockPlacement.Right
            or WorkspaceDockPlacement.Top
            or WorkspaceDockPlacement.Bottom
            or WorkspaceDockPlacement.Center))
        {
            throw new ArgumentOutOfRangeException(nameof(placement));
        }
        var registration = _registeredPanels[panelId];
        if (!registration.Policy.AllowedPlacements.Contains(placement))
        {
            throw new PanelHostingContractException(
                $"Placement '{placement}' is not allowed for panel '{panelId}'.");
        }
        if (registration.Policy.Capabilities.HasFlag(
                WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
            && placement is not (WorkspaceDockPlacement.Left
                or WorkspaceDockPlacement.Right
                or WorkspaceDockPlacement.Top
                or WorkspaceDockPlacement.Bottom))
        {
            throw new ArgumentOutOfRangeException(
                nameof(placement),
                placement,
                "Workspace edge-band panels can only be placed at a workspace edge.");
        }
        if (_layout is null) throw new InvalidOperationException("Workspace has not been initialized.");
        _layout = _layout with
        {
            Panels = _layout.Panels
                .Select(panel => panel.PanelId == panelId
                    ? panel with { LastDockedPlacement = placement }
                    : panel)
                .ToImmutableArray()
        };
    }

    public void SetPanelRestoreSlot(string panelId, WorkspacePanelRestoreSlot slot)
    {
        EnsureKnownPanel(panelId);
        ArgumentNullException.ThrowIfNull(slot);
        if (_layout is null) throw new InvalidOperationException("Workspace has not been initialized.");
        _layout = _layout with
        {
            Panels = _layout.Panels
                .Select(panel => panel.PanelId == panelId
                    ? panel with { RestoreSlot = slot }
                    : panel)
                .ToImmutableArray()
        };
    }

    internal bool CanTogglePanel(string panelId)
        => _registeredPanels.TryGetValue(panelId, out var panel)
            && panel.Policy.Capabilities.HasFlag(WorkspacePanelCapabilities.CanHide)
            && !panel.Policy.Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired);

    internal void RecordPanelRestoreSlot(WorkspaceLayoutNode root, string panelId,
        WorkspaceDockPlacement placement, double width, double height)
    {
        EnsureKnownPanel(panelId);
        var layout = _layout ?? throw new InvalidOperationException("Workspace has not been initialized.");
        var slot = WorkspacePanelRestorePlanner.Capture(root, layout, panelId, placement, width, height);
        if (slot is not null) SetPanelRestoreSlot(panelId, NormalizeRestoreSlot(panelId, slot));
    }

    internal PanelRestorePlan PlanPanelRestore(WorkspaceLayoutNode root, string panelId)
    {
        EnsureKnownPanel(panelId);
        var layout = _layout ?? throw new InvalidOperationException("Workspace has not been initialized.");
        var policy = _registeredPanels[panelId].Policy;
        var saved = layout.Panels.Single(panel => panel.PanelId == panelId);
        var panel = saved with
        {
            LastDockedPlacement = IsDockedPlacement(saved.LastDockedPlacement)
                && policy.AllowedPlacements.Contains(saved.LastDockedPlacement)
                ? saved.LastDockedPlacement : policy.DefaultPlacement,
            RestoreSlot = saved.RestoreSlot is { } slot ? NormalizeRestoreSlot(panelId, slot) : null
        };

        bool CanJoin(WorkspacePanelGroupNode group) => group.PanelIds.Any(id =>
        {
            var capabilities = _registeredPanels[id].Policy.Capabilities;
            return capabilities.HasFlag(WorkspacePanelCapabilities.CanJoinTabGroup)
                && !capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand);
        });

        return WorkspacePanelRestorePlanner.Plan(root, layout, panel, CanJoin);
    }

    internal WorkspacePanelRestoreSlot NormalizeRestoreSlot(string panelId, WorkspacePanelRestoreSlot slot)
    {
        var registration = _registeredPanels[panelId];
        return slot with
        {
            GroupId = string.IsNullOrWhiteSpace(slot.GroupId) ? $"tndrft.workspace.group.{panelId}" : slot.GroupId,
            TabIndex = Math.Max(slot.TabIndex, 0),
            Placement = IsDockedPlacement(slot.Placement) ? slot.Placement : registration.Policy.DefaultPlacement,
            Proportion = PositiveMeasurement(slot.Proportion, registration.Policy.DefaultProportion),
            Width = PositiveMeasurement(slot.Width, registration.MinWidth),
            Height = PositiveMeasurement(slot.Height, registration.MinHeight),
            AdjacentNodeId = string.IsNullOrWhiteSpace(slot.AdjacentNodeId) ? null : slot.AdjacentNodeId,
            SiblingPanelId = slot.SiblingPanelId is { } sibling && sibling != panelId && _registeredPanels.ContainsKey(sibling)
                ? sibling : null
        };
    }

    private static double PositiveMeasurement(double value, double defaultValue)
        => double.IsFinite(value) && value > 0 ? value : defaultValue;

    private static bool IsDockedPlacement(WorkspaceDockPlacement placement)
        => placement is WorkspaceDockPlacement.Left or WorkspaceDockPlacement.Right
            or WorkspaceDockPlacement.Top or WorkspaceDockPlacement.Bottom or WorkspaceDockPlacement.Center;

    private static bool ContainsPanel(WorkspaceLayoutNode node, string panelId)
        => node switch
        {
            WorkspacePanelGroupNode tabs => tabs.PanelIds.Contains(panelId, StringComparer.Ordinal),
            WorkspaceSplitNode split => split.Children.Any(child => ContainsPanel(child, panelId)),
            _ => false
        };

    private static IEnumerable<string> EnumeratePanelIds(WorkspaceLayoutNode node)
        => node switch
        {
            WorkspacePanelGroupNode group => group.PanelIds,
            WorkspaceSplitNode split => split.Children.SelectMany(EnumeratePanelIds),
            _ => []
        };

    private static WorkspacePanelLayoutRecord CreateLayoutRecord(PanelRegistration registration)
    {
        var definition = registration.Instance.Definition;
        var policy = registration.Policy;
        return new WorkspacePanelLayoutRecord(
            definition.Id,
            definition.Title,
            policy.DefaultPlacement,
            IsVisible: false,
            Proportion: policy.DefaultProportion,
            LastDockedPlacement: policy.DefaultPlacement,
            MinWidth: definition.MinimumWidth,
            MinHeight: definition.MinimumHeight,
            Capabilities: policy.Capabilities,
            ExpandedProportion: policy.DefaultProportion);
    }

}
