using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Controls.ProportionalStackPanel;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Core.Events;
using MERD.Application.Abstractions;
using MERD.Extensibility.Loading;
using MERD.Plugin.UI.Contracts;
using MERD.Avalonia.Services;
using DockAlignment = Dock.Model.Core.Alignment;

namespace MERD.Avalonia.Docking;

/// <summary>
/// The only host-side adapter that knows Dock.Avalonia. Its public surface is
/// expressed in MERD workspace concepts, so SDK and plugin assemblies remain
/// independent from the third-party docking implementation.
/// </summary>
public sealed partial class DockWorkspaceHost : UserControl, IDisposable
{
    private readonly Dictionary<string, WorkspacePanelRegistration> _panels = new(StringComparer.Ordinal);
    private readonly Factory _factory = new();
    private readonly WorkspaceDockManager _layoutManager = new();
    private readonly WorkspaceLayoutStore _layoutStore;
    private readonly Dictionary<string, IDisposable> _reparentingScopes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<WorkspacePanelActionDescriptor>> _panelActions = new(StringComparer.Ordinal);
    private IErrorHandler? _errors;
    private IRootDock? _root;
    private bool _initialized;
    private bool _restoring;
    private bool _disposed;

    public DockWorkspaceHost()
        : this(new WorkspaceLayoutStore())
    {
    }

    public DockWorkspaceHost(WorkspaceLayoutStore layoutStore)
    {
        _layoutStore = layoutStore ?? throw new ArgumentNullException(nameof(layoutStore));
        InitializeComponent();
        RegisterDockControlTemplates();
        RegisterWorkspaceContentTemplate();
    }

    private void RegisterDockControlTemplates()
    {
        DockSurface.DataTemplates.Add(new WorkspaceDockableViewTemplate());
        DockSurface.DataTemplates.Add(new DockControlDataTemplate<IRootDock, RootDockControl>());
        DockSurface.DataTemplates.Add(new DockControlDataTemplate<IProportionalDock, ProportionalDockControl>());
        DockSurface.DataTemplates.Add(new ProportionalSplitterDataTemplate());
        DockSurface.DataTemplates.Add(new DockControlDataTemplate<IDocumentDock, DocumentDockControl>());
        DockSurface.DataTemplates.Add(new DockControlDataTemplate<IToolDock, ToolDockControl>());
    }

    private static void RegisterWorkspaceContentTemplate()
    {
        if (global::Avalonia.Application.Current is not { } application
            || application.DataTemplates.Any(template => template is WorkspaceDockableViewTemplate))
        {
            return;
        }

        // Register the generic leaf template application-wide so the same panel
        // view is resolved in every Dock.Avalonia panel host.
        application.DataTemplates.Insert(0, new WorkspaceDockableViewTemplate());
    }

    public IErrorHandler? ErrorHandler
    {
        get => _errors;
        set => _errors = value;
    }

    public event EventHandler? LayoutChanged;

    public bool IsWorkspaceInitialized => _initialized;

    public void Register(
        WorkspacePanelDescriptor descriptor,
        Control content,
        IDisposable lifetime)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(lifetime);
        if (!_panels.TryAdd(
                descriptor.PanelId,
                new WorkspacePanelRegistration(descriptor, content, lifetime)))
        {
            throw new InvalidOperationException(
                $"Workspace panel '{descriptor.PanelId}' is already registered.");
        }
        _layoutManager.RegisterPanel(descriptor);
    }

    public void RegisterAction(string panelId, WorkspacePanelActionDescriptor action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(panelId);
        ArgumentNullException.ThrowIfNull(action);
        if (!_panels.ContainsKey(panelId))
        {
            throw new InvalidOperationException($"Workspace panel '{panelId}' is not registered.");
        }
        if (!_panelActions.TryGetValue(panelId, out var actions))
        {
            actions = [];
            _panelActions.Add(panelId, actions);
        }
        actions.Add(action);
        if (_initialized)
        {
            Dispatcher.UIThread.Post(RefreshPanelActionFlyouts, DispatcherPriority.Loaded);
        }
    }

    public void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        if (!_panels.Values.Any(panel => panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired)))
        {
            throw new InvalidOperationException(
                "The workspace requires at least one required panel.");
        }

        _restoring = true;
        var persisted = _layoutStore.Load();
        var layout = persisted is null
            ? _layoutManager.Initialize()
            : _layoutManager.Initialize(persisted);

        foreach (var panel in _panels.Values)
        {
            panel.IsContentCollapsed = _layoutManager.Layout?.Panels
                .FirstOrDefault(candidate => candidate.PanelId == panel.Descriptor.PanelId)
                ?.IsContentCollapsed
                ?? panel.Descriptor.IsContentCollapsed;
            if (panel.Descriptor.IsFixedHostPanel)
            {
                CreateFixedPanel(panel);
            }
            else
            {
            CreatePanel(panel);
            }
        }

        var dockedPanelIds = new HashSet<string>(StringComparer.Ordinal);
        var contentRoot = BuildDockNode(layout.Root, dockedPanelIds);
        if (contentRoot is null)
        {
            dockedPanelIds.Clear();
            contentRoot = BuildDockNode(
                WorkspaceLayoutState.CreateDefault(_panels.Values.Select(panel => panel.Descriptor)).Root,
                dockedPanelIds);
        }
        if (contentRoot is null)
        {
            throw new InvalidOperationException("The workspace layout could not create a visible panel tree.");
        }

        _root = _factory.CreateRootDock();
        _root.Id = "merd.workspace.root";
        _root.CanFloat = false;
        _root.CanDockAsDocument = false;
        _root.CanDrag = false;
        _root.IsCollapsable = false;
        _root.VisibleDockables = _factory.CreateList<IDockable>(contentRoot);
        _root.ActiveDockable = contentRoot;
        _root.DefaultDockable = contentRoot;
        _root.HiddenDockables = _factory.CreateList<IDockable>(
            _panels.Values
                .Where(panel => !panel.Descriptor.IsFixedHostPanel
                    && !dockedPanelIds.Contains(panel.Descriptor.PanelId))
                .Select(panel => panel.Dockable)
                .ToArray());

        // A closed panel must remain registered in the workspace. Dock's default
        // behavior removes tools/documents from the model, which makes the next
        // View > Panels activation operate on an orphaned dockable and can also
        // make a panel disappear permanently.
        _factory.HideToolsOnClose = true;
        _factory.InitLayout(_root);
        foreach (var panel in _panels.Values.Where(panel => !panel.Descriptor.IsFixedHostPanel))
        {
            if (panel.Dockable is IDock panelDock && panel.ContentDockable is { } contentDockable)
            {
                panelDock.ActiveDockable = contentDockable;
                panelDock.DefaultDockable = contentDockable;
            }
            else if (panel.Dockable.Owner is IDock owner)
            {
                owner.ActiveDockable = panel.Dockable;
                owner.DefaultDockable = panel.Dockable;
            }
        }
        DockSurface.Factory = _factory;
        DockSurface.Layout = _root;
        SubscribeToDockEvents();
        foreach (var panel in _panels.Values.Where(panel => IsPanelVisible(panel.Descriptor.PanelId)))
        {
            ApplyPanelPlacement(panel, DeterminePlacement(panel, panel.Descriptor.DefaultPlacement));
            NotifyPanelShown(panel);
        }
        _restoring = false;
        Dispatcher.UIThread.Post(ApplyLoadedPanelLayout, DispatcherPriority.Loaded);
        PersistLayout();
    }

    public bool IsPanelVisible(string panelId)
        => _panels.TryGetValue(panelId, out var panel)
            && (panel.Descriptor.IsFixedHostPanel
                ? panel.FixedChrome?.IsVisible == true
                : panel.Dockable is { } dockable && FindVisibleDockable(dockable));

    public void Show(string panelId)
    {
        if (!_panels.TryGetValue(panelId, out var panel)
            || !panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanHide))
        {
            return;
        }
        EnsureInitialized();
        if (IsPanelVisible(panelId))
        {
            _factory.SetActiveDockable(panel.Dockable);
            return;
        }

        var placement = _layoutManager.Layout?.Panels
            .FirstOrDefault(candidate => candidate.PanelId == panelId)?.LastDockedPlacement
            ?? panel.Descriptor.DefaultPlacement;
        try
        {
            PlacePanel(panel, placement);
            ApplyPanelPlacement(panel, placement);
            NotifyPanelShown(panel);
            NotifyLayoutChanged();
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            if (!FindVisibleDockable(panel.Dockable)
                && _root?.HiddenDockables?.Contains(panel.Dockable) != true)
            {
                _root?.HiddenDockables?.Add(panel.Dockable);
            }
            _errors?.Report(exception, $"show workspace panel '{panelId}'");
        }
    }

    public void Hide(string panelId)
    {
        if (!_panels.TryGetValue(panelId, out var panel)
            || !panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanHide))
        {
            return;
        }
        EnsureInitialized();
        if (!IsPanelVisible(panelId)) return;
        _factory.HideDockable(panel.Dockable);
        NotifyLayoutChanged();
    }

    public void Toggle(string panelId)
    {
        if (IsPanelVisible(panelId)) Hide(panelId);
        else Show(panelId);
    }

    public void ToggleContentCollapsed(string panelId)
    {
        if (!_panels.TryGetValue(panelId, out var panel)
            || !panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanCollapseContent))
        {
            return;
        }
        EnsureInitialized();
        panel.IsContentCollapsed = !panel.IsContentCollapsed;
        ApplyPanelPlacement(panel, DeterminePlacement(panel, panel.Descriptor.DefaultPlacement));
        NotifyLayoutChanged();
    }

    public void ResetLayout()
    {
        EnsureInitialized();
        foreach (var panel in _panels.Values.Where(panel =>
                     !panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired)))
        {
            if (IsPanelVisible(panel.Descriptor.PanelId))
            {
                _factory.HideDockable(panel.Dockable);
            }
        }
        foreach (var panel in _panels.Values.Where(panel =>
                     panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired)
                     ))
        {
            panel.IsContentCollapsed = panel.Descriptor.IsContentCollapsed;
            if (panel.Descriptor.IsFixedHostPanel)
            {
                ApplyPanelPlacement(panel, panel.Descriptor.DefaultPlacement);
                continue;
            }
            if (!IsPanelVisible(panel.Descriptor.PanelId))
            {
                RestorePanel(panel, panel.Descriptor.DefaultPlacement);
            }
            else
            {
                ApplyPanelPlacement(panel, DeterminePlacement(panel, panel.Descriptor.DefaultPlacement));
            }
        }
        NotifyLayoutChanged();
    }

    public void PrepareOwnerClose()
    {
        PersistLayout();
    }

    private IDockable? BuildDockNode(
        WorkspaceLayoutNode node,
        HashSet<string> dockedPanelIds)
    {
        switch (node)
        {
            case WorkspaceSplitNode split:
            {
                var children = split.Children
                    .Select(child => BuildDockNode(child, dockedPanelIds))
                    .Where(child => child is not null)
                    .Cast<IDockable>()
                    .ToList();
                if (children.Count == 0) return null;
                if (children.Count == 1) return children[0];

                var proportional = _factory.CreateProportionalDock();
                proportional.Id = node.NodeId;
                proportional.IsCollapsable = false;
                proportional.Orientation = split.Orientation == WorkspaceDockOrientation.Horizontal
                    ? Orientation.Horizontal
                    : Orientation.Vertical;
                proportional.Proportion = SanitizeProportion(split.Proportion);
                var withSplitters = new List<IDockable>(children.Count * 2 - 1);
                for (var index = 0; index < children.Count; index++)
                {
                    if (index > 0)
                    {
                        var splitter = _factory.CreateProportionalDockSplitter();
                        splitter.Id = $"{node.NodeId}.splitter.{index}";
                        splitter.Proportion = 0.02;
                        withSplitters.Add(splitter);
                    }
                    withSplitters.Add(children[index]);
                }
                proportional.VisibleDockables = _factory.CreateList<IDockable>(withSplitters.ToArray());
                var active = children.FirstOrDefault(child =>
                        ContainsDockableId(child, _layoutManager.Layout?.ActivePanelId))
                    ?? children[^1];
                proportional.ActiveDockable = active;
                proportional.DefaultDockable = active;
                return proportional;
            }
            case WorkspacePanelGroupNode tabs:
                return BuildTabGroup(tabs, dockedPanelIds);
            default:
                return null;
        }
    }

    private IDockable? BuildTabGroup(
        WorkspacePanelGroupNode tabs,
        HashSet<string> dockedPanelIds)
    {
        var registrations = tabs.PanelIds
            .Select(panelId => _panels.TryGetValue(panelId, out var panel) ? panel : null)
            .Where(panel => panel is not null && !panel.Descriptor.IsFixedHostPanel)
            .Cast<WorkspacePanelRegistration>()
            .ToArray();
        if (registrations.Length == 0) return null;

        var dockables = registrations.Select(panel =>
        {
            dockedPanelIds.Add(panel.Descriptor.PanelId);
            return panel.Dockable;
        }).ToArray();

        var hasCentralAnchor = registrations.Any(panel => panel.Descriptor.IsCentralAnchorPanel);
        if (dockables.Length == 1 && !hasCentralAnchor)
        {
            return dockables[0];
        }

        IDock dock = hasCentralAnchor
            ? _factory.CreateDocumentDock()
            : _factory.CreateToolDock();
        dock.Id = tabs.NodeId;
        dock.Title = registrations[0].Descriptor.Title;
        dock.Proportion = SanitizeProportion(tabs.Proportion);
        dock.VisibleDockables = _factory.CreateList<IDockable>(dockables);
        dock.ActiveDockable = dockables.FirstOrDefault(candidate => candidate.Id == tabs.ActivePanelId)
            ?? dockables[0];
        dock.DefaultDockable = dock.ActiveDockable;

        if (dock is IDocumentDock documentDock)
        {
            documentDock.CanCreateDocument = false;
            documentDock.CanFloat = false;
            documentDock.CanDrag = false;
            documentDock.CanDrop = true;
            documentDock.CanDockAsDocument = false;
            documentDock.IsCollapsable = false;
            documentDock.MinWidth = registrations.Max(panel => panel.Descriptor.MinWidth);
            documentDock.MinHeight = registrations.Max(panel => panel.Descriptor.MinHeight);
        }
        else if (dock is IToolDock toolDock)
        {
            toolDock.Alignment = ToDockAlignment(GetLastDockedPlacement(registrations[0]));
            toolDock.CanClose = registrations.All(panel =>
                panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanClose));
            toolDock.CanFloat = false;
            toolDock.CanDrag = registrations.All(panel =>
                panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove));
            toolDock.CanDrop = registrations.Any(panel =>
                panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanJoinTabGroup));
            toolDock.CanDockAsDocument = false;
            toolDock.MinWidth = registrations.Max(panel => panel.Descriptor.MinWidth);
            toolDock.MinHeight = registrations.Max(panel => panel.Descriptor.MinHeight);
        }

        return dock;
    }

    private WorkspaceLayoutState CaptureLayout()
    {
        var current = _layoutManager.Layout
            ?? WorkspaceLayoutState.CreateDefault(_panels.Values.Select(panel => panel.Descriptor));
        var capturedRoot = _root is null
            ? null
            : CaptureDockNode(_root, new HashSet<string>(StringComparer.Ordinal));
        var panels = _panels.Values
            .Select(panel =>
            {
                var saved = current.Panels.FirstOrDefault(
                    descriptor => descriptor.PanelId == panel.Descriptor.PanelId)
                    ?? panel.Descriptor;
                var visible = IsPanelVisible(panel.Descriptor.PanelId);
                var placement = DeterminePlacement(panel, saved.LastDockedPlacement);
                var lastDocked = IsDockedPlacement(placement) ? placement : saved.LastDockedPlacement;
                return saved with
                {
                    IsVisible = visible,
                    LastDockedPlacement = lastDocked,
                    IsContentCollapsed = panel.IsContentCollapsed
                };
            })
            .ToImmutableArray();
        var activePanelId = NormalizePanelId(_factory.CurrentDockable?.Id);
        if (activePanelId is null || !IsPanelVisible(activePanelId))
        {
            activePanelId = current.ActivePanelId;
        }
        return new WorkspaceLayoutState(
            WorkspaceLayoutState.CurrentSchemaVersion,
            capturedRoot ?? current.Root,
            panels,
            activePanelId);
    }

    private WorkspaceLayoutNode? CaptureDockNode(
        IDockable dockable,
        ISet<string> capturedPanelIds)
    {
        if (dockable.Id is { } registeredPanelId
            && _panels.TryGetValue(registeredPanelId, out var registeredPanel)
            && ReferenceEquals(registeredPanel.Dockable, dockable))
        {
            return capturedPanelIds.Add(registeredPanelId)
                ? new WorkspacePanelGroupNode(
                    $"merd.workspace.tabs.{registeredPanelId}",
                    [registeredPanelId],
                    registeredPanelId)
                : null;
        }

        if (dockable is IProportionalDock proportional)
        {
            var children = proportional.VisibleDockables?
                .Select(child => CaptureDockNode(child, capturedPanelIds))
                .Where(child => child is not null)
                .Cast<WorkspaceLayoutNode>()
                .ToImmutableArray() ?? [];
            return children.Length == 0
                ? null
                : children.Length == 1
                    ? children[0]
                    : new WorkspaceSplitNode(
                        SanitizeNodeId(dockable.Id, "merd.workspace.split"),
                        proportional.Orientation == Orientation.Horizontal
                            ? WorkspaceDockOrientation.Horizontal
                            : WorkspaceDockOrientation.Vertical,
                        children,
                        SanitizeProportion(dockable.Proportion));
        }

        if (dockable is IDock dock)
        {
            var directPanels = dock.VisibleDockables?
                .Where(child => _panels.ContainsKey(child.Id ?? string.Empty))
                .Where(child => capturedPanelIds.Add(child.Id!))
                .Select(child => child.Id!)
                .ToImmutableArray() ?? [];
            if (directPanels.Length > 0)
            {
                var active = dock.ActiveDockable?.Id;
                return new WorkspacePanelGroupNode(
                    SanitizeNodeId(dockable.Id, "merd.workspace.tabs"),
                    directPanels,
                    directPanels.Contains(active ?? string.Empty) ? active : directPanels[0],
                    SanitizeProportion(dockable.Proportion));
            }

            var nested = dock.VisibleDockables?
                .Select(child => CaptureDockNode(child, capturedPanelIds))
                .Where(child => child is not null)
                .Cast<WorkspaceLayoutNode>()
                .ToImmutableArray() ?? [];
            return nested.Length == 0
                ? null
                : nested.Length == 1
                    ? nested[0]
                    : new WorkspaceSplitNode(
                        SanitizeNodeId(dockable.Id, "merd.workspace.root"),
                        WorkspaceDockOrientation.Horizontal,
                        nested,
                        SanitizeProportion(dockable.Proportion));
        }

        if (dockable.Id is { } panelId && _panels.ContainsKey(panelId)
            && capturedPanelIds.Add(panelId))
        {
            return new WorkspacePanelGroupNode(
                $"merd.workspace.tabs.{panelId}",
                [panelId],
                panelId);
        }
        return null;
    }

    private void RestorePanel(
        WorkspacePanelRegistration panel,
        WorkspaceDockPlacement placement)
    {
        if (IsPanelVisible(panel.Descriptor.PanelId))
        {
            _factory.HideDockable(panel.Dockable);
        }
        PlacePanel(panel, placement);
        ApplyPanelPlacement(panel, placement);
    }

    private void PlacePanel(
        WorkspacePanelRegistration panel,
        WorkspaceDockPlacement placement)
    {
        var root = _root ?? throw new InvalidOperationException("The workspace root is unavailable.");
        root.HiddenDockables?.Remove(panel.Dockable);

        if (placement == WorkspaceDockPlacement.Center)
        {
            var centerDock = FindPanelGroup(WorkspaceDockPlacement.Center)
                ?? throw new InvalidOperationException("The workspace has no central panel group.");
            _factory.AddDockable(centerDock, panel.Dockable);
            _factory.SetActiveDockable(panel.Dockable);
            _factory.SetFocusedDockable(centerDock, panel.Dockable);
            return;
        }

        _factory.SplitToDock(GetWorkspaceDock(), panel.Dockable, ToDockOperation(placement));
    }

    private IDock GetWorkspaceDock()
        => FindPanelGroup(WorkspaceDockPlacement.Center)
            ?? _root?.VisibleDockables?.OfType<IDock>().FirstOrDefault()
            ?? throw new InvalidOperationException("The workspace content dock is unavailable.");

    private IDock? FindPanelGroup(WorkspaceDockPlacement placement)
        => _root is null
            ? null
            : EnumerateDocks(_root)
                .FirstOrDefault(dock => dock.VisibleDockables?.Any(child =>
                    child.Id is { } panelId
                    && _panels.TryGetValue(panelId, out var panel)
                    && GetLastDockedPlacement(panel) == placement) == true)
                ?? (placement == WorkspaceDockPlacement.Center
                    ? EnumerateDocks(_root).FirstOrDefault(dock => dock.VisibleDockables?.Any(child =>
                        child.Id is { } panelId
                        && _panels.TryGetValue(panelId, out var panel)
                        && GetLastDockedPlacement(panel) == placement) == true)
                    : null);

    private WorkspaceDockPlacement? ResolveGroupPlacement(
        IToolDock group,
        string panelId)
    {
        if (_panels.TryGetValue(panelId, out var panel)
            && IsDockedPlacement(GetLastDockedPlacement(panel)))
        {
            return GetLastDockedPlacement(panel);
        }

        return group.Alignment switch
        {
            DockAlignment.Left => WorkspaceDockPlacement.Left,
            DockAlignment.Top => WorkspaceDockPlacement.Top,
            DockAlignment.Bottom => WorkspaceDockPlacement.Bottom,
            DockAlignment.Right => WorkspaceDockPlacement.Right,
            _ => null
        };
    }

    private static IEnumerable<IDock> EnumerateDocks(IDockable current)
    {
        if (current is not IDock dock) yield break;
        yield return dock;
        foreach (var child in dock.VisibleDockables ?? [])
        {
            foreach (var nested in EnumerateDocks(child)) yield return nested;
        }
    }

    private WorkspaceDockPlacement GetLastDockedPlacement(WorkspacePanelRegistration panel)
        => _layoutManager.Layout?.Panels
            .FirstOrDefault(candidate => candidate.PanelId == panel.Descriptor.PanelId)
            ?.LastDockedPlacement
            ?? panel.Descriptor.LastDockedPlacement;

    private void SubscribeToDockEvents()
    {
        _factory.DockableDocked += OnDockableDocked;
        _factory.DockableMoved += OnDockModelChanged;
        _factory.DockableUndocked += OnDockModelChanged;
        _factory.DockableSwapped += OnDockModelChanged;
        _factory.DockableHidden += OnDockModelChanged;
        _factory.DockableRestored += OnDockModelChanged;
    }

    private void OnDockableDocked(object? sender, DockableDockedEventArgs e)
    {
        if (e.Dockable is { Id: { } panelId }
            && _panels.TryGetValue(panelId, out var panel))
        {
            EndReparenting(panel);
            NotifyPanelShown(panel);
            var placement = e.Operation switch
            {
                DockOperation.Left => WorkspaceDockPlacement.Left,
                DockOperation.Right => WorkspaceDockPlacement.Right,
                DockOperation.Top => WorkspaceDockPlacement.Top,
                DockOperation.Bottom => WorkspaceDockPlacement.Bottom,
                DockOperation.Fill => WorkspaceDockPlacement.Center,
                _ => (WorkspaceDockPlacement?)null
            };
            if (placement is { } dockedPlacement)
            {
                _layoutManager.SetPanelDockedPlacement(panelId, dockedPlacement);
                ApplyPanelPlacement(panel, dockedPlacement);
            }
        }
        NotifyLayoutChanged();
    }

    private void OnDockModelChanged(object? sender, EventArgs e)
    {
        if (e is DockableHiddenEventArgs hidden
            && hidden.Dockable is { Id: { } hiddenPanelId }
            && _panels.TryGetValue(hiddenPanelId, out var hiddenPanel))
        {
            NotifyPanelHiding(hiddenPanel);
        }
        if (e is DockableUndockedEventArgs undocked
            && undocked.Dockable is { Id: { } panelId }
            && _panels.TryGetValue(panelId, out var panel))
        {
            BeginReparenting(panel);
            if (undocked.Operation is DockOperation.None or DockOperation.Window)
            {
                // Dock can briefly remove a dockable before it resolves the drop
                // target. Restore the previous valid placement when the gesture
                // ends without a supported in-workspace destination. The check
                // against HiddenDockables preserves an intentional close/hide.
                Dispatcher.UIThread.Post(
                    () => RestoreAfterInvalidDrop(panel),
                    DispatcherPriority.Background);
            }
            else
            {
                ApplyPanelPlacement(panel, DeterminePlacement(panel, panel.Descriptor.DefaultPlacement));
            }
        }
        NotifyLayoutChanged();
    }

    private void RestoreAfterInvalidDrop(WorkspacePanelRegistration panel)
    {
        if (_disposed
            || IsPanelVisible(panel.Descriptor.PanelId)
            || _root?.HiddenDockables?.Contains(panel.Dockable) == true)
        {
            EndReparenting(panel);
            return;
        }

        var placement = _layoutManager.Layout?.Panels
            .FirstOrDefault(candidate => candidate.PanelId == panel.Descriptor.PanelId)
            ?.LastDockedPlacement
            ?? panel.Descriptor.LastDockedPlacement;
        if (!IsDockedPlacement(placement))
        {
            placement = panel.Descriptor.DefaultPlacement;
        }

        try
        {
            PlacePanel(panel, placement);
            ApplyPanelPlacement(panel, placement);
            EndReparenting(panel);
            NotifyPanelShown(panel);
            NotifyLayoutChanged();
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            _errors?.Report(
                exception,
                $"restore workspace panel '{panel.Descriptor.PanelId}' after invalid drop",
                notifyUser: false);
        }
    }

    private void NotifyLayoutChanged()
    {
        if (_restoring) return;
        PersistLayout();
        Dispatcher.UIThread.Post(RefreshPanelActionFlyouts, DispatcherPriority.Loaded);
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshPanelActionFlyouts()
    {
        if (_disposed) return;
        foreach (var panel in _panels.Values.Where(panel => panel.FixedChrome is not null))
        {
            _panelActions.TryGetValue(panel.Descriptor.PanelId, out var fixedActions);
            panel.FixedChrome!.SetFlyout(CreatePanelFlyout(
                panel.Descriptor.PanelId,
                fixedActions ?? []));
        }
        foreach (var chrome in this.GetVisualDescendants().OfType<ToolChromeControl>())
        {
            var panelId = FindPanelId(chrome);
            if (panelId is null || !_panels.TryGetValue(panelId, out var panel)) continue;
            _panelActions.TryGetValue(panelId, out var actions);
            if ((actions is null || actions.Count == 0)
                && !panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanHide)
                && !panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanCollapseContent))
            {
                continue;
            }
            chrome.ToolFlyout = CreatePanelFlyout(panelId, actions ?? []);
        }
    }

    private void ApplyLoadedPanelLayout()
    {
        if (_disposed) return;
        foreach (var panel in _panels.Values.Where(panel => IsPanelVisible(panel.Descriptor.PanelId)))
        {
            ApplyPanelPlacement(panel, DeterminePlacement(panel, panel.Descriptor.DefaultPlacement));
        }
        RefreshPanelActionFlyouts();
    }

    private string? FindPanelId(ToolChromeControl chrome)
    {
        for (Visual? current = chrome; current is not null; current = current.GetVisualParent())
        {
            if (current is not Control control || control.DataContext is not IDockable dockable || dockable.Id is not { } id)
            {
                continue;
            }
            if (_panels.ContainsKey(id)) return id;
            const string contentSuffix = ".content";
            if (id.EndsWith(contentSuffix, StringComparison.Ordinal))
            {
                var candidate = id[..^contentSuffix.Length];
                if (_panels.ContainsKey(candidate)) return candidate;
            }
        }
        return null;
    }

    private string? NormalizePanelId(string? dockableId)
    {
        if (dockableId is null) return null;
        if (_panels.ContainsKey(dockableId)) return dockableId;
        const string contentSuffix = ".content";
        if (dockableId.EndsWith(contentSuffix, StringComparison.Ordinal))
        {
            var candidate = dockableId[..^contentSuffix.Length];
            if (_panels.ContainsKey(candidate)) return candidate;
        }
        return null;
    }

    private MenuFlyout CreatePanelFlyout(
        string panelId,
        IEnumerable<WorkspacePanelActionDescriptor> actions)
    {
        var menu = new MenuFlyout();
        MenuItem? collapse = null;
        if (_panels.TryGetValue(panelId, out var panel)
            && panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanCollapseContent))
        {
            collapse = new MenuItem
            {
                Header = panel.IsContentCollapsed ? "Expand content" : "Collapse content"
            };
            collapse.Click += (_, _) => ToggleContentCollapsed(panelId);
            menu.Items.Add(collapse);
        }
        var ordered = actions
            .OrderBy(action => action.Order)
            .ThenBy(action => action.Id, StringComparer.Ordinal)
            .ToArray();
        foreach (var action in ordered)
        {
            if (action.BeginGroup && menu.Items.Count > 0) menu.Items.Add(new Separator());
            var item = new MenuItem { Header = action.Label, Tag = action };
            item.Click += async (_, _) => await ExecutePanelActionAsync(panelId, action);
            menu.Items.Add(item);
        }

        if (panel is not null
            && panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanHide))
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var hide = new MenuItem { Header = "Hide" };
            hide.Click += (_, _) => Hide(panelId);
            menu.Items.Add(hide);
        }

        menu.Opening += (_, _) =>
        {
            if (collapse is not null
                && _panels.TryGetValue(panelId, out var currentPanel))
            {
                collapse.Header = currentPanel.IsContentCollapsed
                    ? "Expand content"
                    : "Collapse content";
            }
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                if (item.Tag is WorkspacePanelActionDescriptor action)
                {
                    item.IsEnabled = CanExecute(action);
                }
            }
        };
        return menu;
    }

    private async Task ExecutePanelActionAsync(string panelId, WorkspacePanelActionDescriptor action)
    {
        if (!CanExecute(action)) return;
        try
        {
            if (action.ExecuteAsync is not null) await action.ExecuteAsync();
            NotifyLayoutChanged();
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            _errors?.Report(exception, $"execute workspace panel action '{action.Id}'");
        }
    }

    private bool CanExecute(WorkspacePanelActionDescriptor action)
    {
        try
        {
            return action.CanExecute?.Invoke() ?? true;
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            _errors?.Report(exception, $"evaluate workspace panel action '{action.Id}'", notifyUser: false);
            return false;
        }
    }

    private void PersistLayout()
    {
        if (!_initialized || _root is null || _layoutManager.Layout is null) return;
        try
        {
            _layoutManager.SetLayout(CaptureLayout());
            if (!_layoutStore.Save(_layoutManager.Layout))
            {
                _errors?.Report(
                    new IOException("The workspace layout could not be persisted."),
                    "save workspace layout",
                    notifyUser: false);
            }
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            _errors?.Report(exception, "capture workspace layout", notifyUser: false);
        }
    }

    private WorkspaceDockPlacement DeterminePlacement(
        WorkspacePanelRegistration panel,
        WorkspaceDockPlacement fallback)
    {
        if (panel.Descriptor.IsFixedHostPanel) return panel.Descriptor.DefaultPlacement;
        if (!IsPanelVisible(panel.Descriptor.PanelId)) return fallback;
        if (panel.Dockable.Owner is IToolDock toolDock)
        {
            var groupPlacement = ResolveGroupPlacement(toolDock, panel.Descriptor.PanelId);
            if (groupPlacement is { } placement) return placement;
        }
        if (panel.Dockable.Owner is IProportionalDock)
        {
            // Edge-docked tools are hosted by a proportional split and expose
            // DockMode.Center on the leaf. Preserve the last explicit edge
            // placement instead of mistaking that implementation detail for a
            // request to reopen the panel in the editor.
            return fallback;
        }
        return panel.Dockable.Dock switch
        {
            DockMode.Left => WorkspaceDockPlacement.Left,
            DockMode.Right => WorkspaceDockPlacement.Right,
            DockMode.Top => WorkspaceDockPlacement.Top,
            DockMode.Bottom => WorkspaceDockPlacement.Bottom,
            DockMode.Center => WorkspaceDockPlacement.Center,
            _ => fallback
        };
    }

    private bool FindVisibleDockable(IDockable target)
    {
        if (_root is null || _root.HiddenDockables?.Contains(target) == true)
        {
            return false;
        }

        if (ContainsVisibleDockable(_root, target))
        {
            return true;
        }

        return false;
    }

    private static bool ContainsVisibleDockable(IDockable current, IDockable target)
    {
        if (ReferenceEquals(current, target)) return true;
        return current is IDock dock
            && dock.VisibleDockables?.Any(child => ContainsVisibleDockable(child, target)) == true;
    }

    private static bool ContainsDockableId(IDockable current, string? dockableId)
    {
        if (dockableId is null) return false;
        if (string.Equals(current.Id, dockableId, StringComparison.Ordinal)
            || string.Equals(current.Id, $"{dockableId}.content", StringComparison.Ordinal))
        {
            return true;
        }
        return current is IDock dock
            && dock.VisibleDockables?.Any(child => ContainsDockableId(child, dockableId)) == true;
    }

    private static bool IsDockedPlacement(WorkspaceDockPlacement placement)
        => placement is WorkspaceDockPlacement.Left
            or WorkspaceDockPlacement.Right
            or WorkspaceDockPlacement.Top
            or WorkspaceDockPlacement.Bottom
            or WorkspaceDockPlacement.Center;

    private static double SanitizeProportion(double proportion)
        => double.IsFinite(proportion) && proportion > 0 ? proportion : 1;

    private static string SanitizeNodeId(string? nodeId, string fallback)
        => string.IsNullOrWhiteSpace(nodeId) ? fallback : nodeId;

    private static DockAlignment ToDockAlignment(WorkspaceDockPlacement placement)
        => placement switch
        {
            WorkspaceDockPlacement.Left => DockAlignment.Left,
            WorkspaceDockPlacement.Top => DockAlignment.Top,
            WorkspaceDockPlacement.Bottom => DockAlignment.Bottom,
            _ => DockAlignment.Right
        };

    private static WorkspaceDockPlacement FromDockAlignment(
        DockAlignment alignment,
        WorkspaceDockPlacement fallback)
        => alignment switch
        {
            DockAlignment.Left => WorkspaceDockPlacement.Left,
            DockAlignment.Top => WorkspaceDockPlacement.Top,
            DockAlignment.Bottom => WorkspaceDockPlacement.Bottom,
            DockAlignment.Right => WorkspaceDockPlacement.Right,
            _ => fallback
        };

    private void BeginReparenting(WorkspacePanelRegistration panel)
    {
        if (panel.Content is not IPluginPanelReparentingAware reparentingAware
            || _reparentingScopes.ContainsKey(panel.Descriptor.PanelId))
        {
            return;
        }
        try
        {
            _reparentingScopes[panel.Descriptor.PanelId] = reparentingAware.BeginReparenting();
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            _errors?.Report(
                exception,
                $"begin reparenting workspace panel '{panel.Descriptor.PanelId}'",
                notifyUser: false);
        }
    }

    private static void ApplyPanelPlacement(
        WorkspacePanelRegistration panel,
        WorkspaceDockPlacement placement)
    {
        if (panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanCollapseContent)
            && !panel.Descriptor.IsFixedHostPanel)
        {
            WorkspaceToolbarLayout.Apply(panel.Content, placement);
        }
        panel.Content.IsVisible = !panel.IsContentCollapsed;
        panel.FixedChrome?.SetContentCollapsed(panel.IsContentCollapsed);
    }

    private void EndReparenting(WorkspacePanelRegistration panel)
    {
        if (!_reparentingScopes.Remove(panel.Descriptor.PanelId, out var scope)) return;
        try
        {
            scope.Dispose();
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            _errors?.Report(
                exception,
                $"finish reparenting workspace panel '{panel.Descriptor.PanelId}'",
                notifyUser: false);
        }
    }

    private void NotifyPanelShown(WorkspacePanelRegistration panel)
    {
        if (panel.Content is IPluginPanelVisibilityAware visibilityAware)
        {
            try
            {
                visibilityAware.OnPanelShown();
            }
            catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
            {
                _errors?.Report(
                    exception,
                    $"show workspace panel '{panel.Descriptor.PanelId}'",
                    notifyUser: false);
            }
        }
    }

    private void NotifyPanelHiding(WorkspacePanelRegistration panel)
    {
        if (panel.Content is IPluginPanelVisibilityAware visibilityAware)
        {
            try
            {
                visibilityAware.OnPanelHiding();
            }
            catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
            {
                _errors?.Report(
                    exception,
                    $"hide workspace panel '{panel.Descriptor.PanelId}'",
                    notifyUser: false);
            }
        }
    }

    private IDockable CreatePanel(WorkspacePanelRegistration panel)
    {
        if (panel.Descriptor.IsCentralAnchorPanel)
        {
            var document = new WorkspaceDocument();
            ConfigureDocument(document, panel);
            panel.Dockable = document;
            panel.ContentDockable = document;
            return document;
        }

        var tool = new WorkspaceTool();
        ConfigureTool(tool, panel);
        tool.Id = $"{panel.Descriptor.PanelId}.content";
        panel.ContentDockable = tool;

        var toolDock = _factory.CreateToolDock();
        toolDock.Id = panel.Descriptor.PanelId;
        toolDock.Title = panel.Descriptor.Title;
        toolDock.VisibleDockables = _factory.CreateList<IDockable>(tool);
        toolDock.ActiveDockable = tool;
        toolDock.DefaultDockable = tool;
        toolDock.Alignment = ToDockAlignment(GetLastDockedPlacement(panel));
        toolDock.CanClose = panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanClose);
        toolDock.CanFloat = false;
        toolDock.CanDrag = panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove);
        toolDock.CanDrop = panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanJoinTabGroup);
        toolDock.CanDockAsDocument = false;
        toolDock.IsCollapsable = !panel.Descriptor.Capabilities.HasFlag(
            WorkspacePanelCapabilities.IsRequired);
        toolDock.Proportion = Math.Max(panel.Descriptor.Proportion, 0.1);
        toolDock.MinWidth = panel.Descriptor.MinWidth;
        toolDock.MinHeight = panel.Descriptor.MinHeight;

        panel.Dockable = toolDock;
        return toolDock;
    }

    private static void ConfigureDocument(IDocument document, WorkspacePanelRegistration panel)
    {
        document.Id = panel.Descriptor.PanelId;
        document.Title = panel.Descriptor.Title;
        document.Context = panel.Content;
        if (document is IDocumentContent documentContent)
        {
            documentContent.Content = panel.Content;
        }
        document.CanClose = false;
        document.CanFloat = false;
        document.CanDrag = false;
        document.CanDrop = true;
        // The central anchor uses Dock's internal document presenter so its
        // deferred content is activated at startup. This flag never leaves the
        // adapter and does not expose a separate MERD panel type.
        document.CanDockAsDocument = true;
        document.IsCollapsable = false;
        document.Proportion = Math.Max(panel.Descriptor.Proportion, 0.1);
        document.MinWidth = panel.Descriptor.MinWidth;
        document.MinHeight = panel.Descriptor.MinHeight;
    }

    private void CreateFixedPanel(WorkspacePanelRegistration panel)
    {
        var chrome = new WorkspaceFixedPanelChrome(panel.Descriptor.Title, panel.Content);
        panel.FixedChrome = chrome;
        chrome.SetContentCollapsed(panel.IsContentCollapsed);
        if (panel.Descriptor.DefaultPlacement == WorkspaceDockPlacement.Bottom)
        {
            FixedBottomPanels.Children.Add(chrome);
        }
        else
        {
            FixedTopPanels.Children.Add(chrome);
        }
    }

    private static void ConfigureTool(ITool tool, WorkspacePanelRegistration panel)
    {
        tool.Id = panel.Descriptor.PanelId;
        tool.Title = panel.Descriptor.Title;
        // Context keeps the host-owned view available to generic data templates;
        // Content is also assigned because Dock's deferred content host binds to it
        // directly on the first activation.
        tool.Context = panel.Content;
        if (tool is IToolContent toolContent)
        {
            toolContent.Content = panel.Content;
        }
        tool.CanClose = panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanClose);
        tool.CanFloat = false;
        tool.CanDrag = panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove);
        tool.CanDrop = panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanJoinTabGroup);
        tool.CanDockAsDocument = false;
        tool.IsCollapsable = !panel.Descriptor.Capabilities.HasFlag(
            WorkspacePanelCapabilities.IsRequired);
        tool.Proportion = Math.Max(panel.Descriptor.Proportion, 0.1);
        tool.MinWidth = panel.Descriptor.MinWidth;
        tool.MinHeight = panel.Descriptor.MinHeight;
    }

    private void EnsureInitialized()
    {
        if (!_initialized || _root is null)
        {
            throw new InvalidOperationException("The workspace has not been initialized.");
        }
    }

    private static DockOperation ToDockOperation(WorkspaceDockPlacement placement)
        => placement switch
        {
            WorkspaceDockPlacement.Left => DockOperation.Left,
            WorkspaceDockPlacement.Top => DockOperation.Top,
            WorkspaceDockPlacement.Right => DockOperation.Right,
            WorkspaceDockPlacement.Bottom => DockOperation.Bottom,
            _ => throw new ArgumentOutOfRangeException(
                nameof(placement),
                placement,
                "Only edge placements can be translated to a split operation.")
        };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var scope in _reparentingScopes.Values)
        {
            try
            {
                scope.Dispose();
            }
            catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
            {
                _errors?.Report(exception, "dispose workspace reparenting scope", notifyUser: false);
            }
        }
        _reparentingScopes.Clear();
        foreach (var panel in _panels.Values)
        {
            try
            {
                panel.Lifetime.Dispose();
            }
            catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
            {
                _errors?.Report(exception, $"dispose workspace panel '{panel.Descriptor.PanelId}'", notifyUser: false);
            }
        }
        _panels.Clear();
        _panelActions.Clear();
    }

    private sealed class WorkspacePanelRegistration(
        WorkspacePanelDescriptor descriptor,
        Control content,
        IDisposable lifetime)
    {
        public WorkspacePanelDescriptor Descriptor { get; } = descriptor;
        public Control Content { get; } = content;
        public IDisposable Lifetime { get; } = lifetime;
        public IDockable Dockable { get; set; } = null!;
        public IDockable? ContentDockable { get; set; }
        public WorkspaceFixedPanelChrome? FixedChrome { get; set; }
        public bool IsContentCollapsed { get; set; }
    }

    private sealed class WorkspaceDocument : Dock.Model.Mvvm.Controls.Document, IDocumentContent, IDataTemplate
    {
        public object? Content { get; set; }

        public Control? Build(object? parameter) => Context as Control;

        public bool Match(object? data) => ReferenceEquals(data, this);
    }

    private sealed class WorkspaceTool : Dock.Model.Mvvm.Controls.Tool, IToolContent, IDataTemplate
    {
        public object? Content { get; set; }

        public Control? Build(object? parameter) => Context as Control;

        public bool Match(object? data) => ReferenceEquals(data, this);
    }

    private sealed class WorkspaceDockableViewTemplate : IDataTemplate
    {
        public Control? Build(object? parameter)
            => parameter is IDockable { Context: Control content } ? content : null;

        public bool Match(object? data)
            => data is (IDocument or ITool) and IDockable { Context: Control };
    }

    private sealed class DockControlDataTemplate<TModel, TControl> : IDataTemplate
        where TModel : class
        where TControl : Control, new()
    {
        public Control Build(object? parameter) => new TControl();

        public bool Match(object? data) => data is TModel;
    }

    private sealed class ProportionalSplitterDataTemplate : IDataTemplate
    {
        public Control Build(object? parameter)
        {
            var splitter = new ProportionalStackPanelSplitter();
            splitter.Bind(
                ProportionalStackPanelSplitter.IsResizingEnabledProperty,
                new Binding(nameof(IProportionalDockSplitter.CanResize)));
            splitter.Bind(
                ProportionalStackPanelSplitter.PreviewResizeProperty,
                new Binding(nameof(IProportionalDockSplitter.ResizePreview)));
            return splitter;
        }

        public bool Match(object? data) => data is IProportionalDockSplitter;
    }
}
