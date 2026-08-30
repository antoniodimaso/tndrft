using System.Collections.Immutable;

namespace MERD.Avalonia.Docking;

/// <summary>
/// Host-owned seam between MERD's generic workspace model and the visual docking engine.
/// Dock.Avalonia is intentionally consumed by the adapter layer only; panels and plugins
/// exchange descriptors and controls, never Dock model types.
/// </summary>
public sealed class WorkspaceDockManager
{
    private readonly Dictionary<string, WorkspacePanelDescriptor> _registeredPanels = new(StringComparer.Ordinal);
    private WorkspaceLayoutState? _layout;

    public WorkspaceDockManager() { }

    public WorkspaceLayoutState? Layout => _layout;
    public bool IsInitialized => _layout is not null;

    public void RegisterPanel(WorkspacePanelDescriptor descriptor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.PanelId);
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.Title);
        if (!_registeredPanels.TryAdd(descriptor.PanelId, descriptor))
        {
            throw new InvalidOperationException(
                $"Workspace panel '{descriptor.PanelId}' is already registered.");
        }
    }

    public WorkspaceLayoutState Initialize(string? persistedLayout = null)
    {
        var defaults = WorkspaceLayoutState.CreateDefault(_registeredPanels.Values);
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
        var defaults = WorkspaceLayoutState.CreateDefault(_registeredPanels.Values);

        var compatible = persistedLayout with
        {
            Panels = _registeredPanels.Values
                .Select(descriptor =>
                {
                    var saved = persistedLayout.Panels.FirstOrDefault(panel =>
                        string.Equals(panel.PanelId, descriptor.PanelId, StringComparison.Ordinal));
                    if (saved is null) return descriptor;
                    return descriptor with
                    {
                        IsVisible = saved.IsVisible,
                        LastDockedPlacement = saved.LastDockedPlacement == WorkspaceDockPlacement.Hidden
                            ? descriptor.DefaultPlacement
                            : saved.LastDockedPlacement,
                        IsContentCollapsed = saved.IsContentCollapsed,
                        RestoreSlot = saved.RestoreSlot,
                        ExpandedProportion = saved.ExpandedProportion
                    };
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

    public void Reset() => _layout = WorkspaceLayoutState.CreateDefault(_registeredPanels.Values);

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
            .Select(descriptor => candidate.Panels.FirstOrDefault(panel => panel.PanelId == descriptor.PanelId)
                ?? descriptor)
            .ToArray()
            .ToImmutableArray();
        var requiredPanelIds = _registeredPanels.Values
            .Where(panel => panel.Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired))
            .Select(panel => panel.PanelId)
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
        if (_registeredPanels[panelId].Capabilities.HasFlag(
                WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
            && placement is not (WorkspaceDockPlacement.Top or WorkspaceDockPlacement.Bottom))
        {
            throw new ArgumentOutOfRangeException(
                nameof(placement),
                placement,
                "Workspace edge-band panels can only be placed at the top or bottom.");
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

}
