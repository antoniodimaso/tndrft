using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Dock.Avalonia.Controls;
using Dock.Controls.ProportionalStackPanel;
using Dock.Controls.DeferredContentControl;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Core.Events;
using Dock.Settings;
using tndrft.Application.Abstractions;
using tndrft.Extensibility.Loading;
using tndrft.Plugin.UI.Contracts;
using tndrft.Avalonia.Services;
using DockAlignment = Dock.Model.Core.Alignment;

namespace tndrft.Avalonia.Docking;

/// <summary>
/// The only host-side adapter that knows Dock.Avalonia. Its public surface is
/// expressed in tndrft workspace concepts, so SDK and plugin assemblies remain
/// independent from the third-party docking implementation.
/// </summary>
public sealed partial class DockWorkspaceHost : UserControl, IDisposable
{
    private const WorkspacePanelCapabilities SupportedPanelCapabilities =
        WorkspacePanelCapabilities.CanMove
        | WorkspacePanelCapabilities.CanHide
        | WorkspacePanelCapabilities.CanClose
        | WorkspacePanelCapabilities.CanJoinTabGroup
        | WorkspacePanelCapabilities.CanCollapseContent
        | WorkspacePanelCapabilities.IsRequired
        | WorkspacePanelCapabilities.IsWorkspaceEdgeBand;
    private const double PanelHeaderHeight = 22;
    private const double PanelDividerThickness = 1;
    private const double HorizontalCollapsedPanelHeight = PanelHeaderHeight + PanelDividerThickness;
    private const double CollapsedPanelProportion = 0.01;
    private static readonly TimeSpan DockPointerTrackingInterval = TimeSpan.FromMilliseconds(16);
    private readonly Dictionary<string, WorkspacePanelRegistration> _panels = new(StringComparer.Ordinal);
    private readonly WorkspaceDockFactory _factory = new();
    private readonly DockSettingsScope _dockSettingsScope;
    private readonly WorkspaceDockManager _layoutManager = new();
    private readonly WorkspaceLayoutStore _layoutStore;
    private readonly Dictionary<string, IDisposable> _reparentingScopes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<WorkspacePanelActionDescriptor>> _panelActions = new(StringComparer.Ordinal);
    private readonly HashSet<WorkspaceToolChromeParts> _chromeParts = [];
    private readonly HashSet<WorkspaceDockTargetLayer> _dockTargetLayers = [];
    private readonly HashSet<PanelAdjacencyBoundary> _resizeSplitters = [];
    private readonly DispatcherTimer _dockPointerTrackingTimer;
    private PanelAdjacencyBoundary? _activeResizeSplitter;
    private IErrorHandler? _errors;
    private IRootDock? _root;
    private bool _initialized;
    private bool _restoring;
    private bool _dockMutationInProgress;
    private WorkspaceDockPlacement? _pendingEdgeBandPlacement;
    private bool _dockNormalizationScheduled;
    private WorkspaceLayoutState? _dragSnapshot;
    private bool _panelDropRejected;
    private string? _dragPanelId;
    private bool _disposed;
    private CancellationTokenSource? _layoutSaveDebounce;
    private Task _pendingLayoutSave = Task.CompletedTask;

    public DockWorkspaceHost(WorkspaceLayoutStore layoutStore)
    {
        _layoutStore = layoutStore ?? throw new ArgumentNullException(nameof(layoutStore));
        _dockSettingsScope = DockSettingsScope.Acquire();
        _dockPointerTrackingTimer = new DispatcherTimer(
            DockPointerTrackingInterval,
            DispatcherPriority.Input,
            OnDockPointerTrackingTick);
        InitializeComponent();
        _dockTargetLayers.Add(WorkspaceRootDockTargets);
        RegisterDockControlTemplates();
        RegisterWorkspaceContentTemplate();
        AddHandler(KeyDownEvent, OnWorkspaceKeyDown, handledEventsToo: true);
        AddHandler(
            PointerPressedEvent,
            OnWorkspacePointerPressed,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        AddHandler(
            PointerMovedEvent,
            OnWorkspacePointerMoved,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        AddHandler(
            PointerReleasedEvent,
            OnWorkspacePointerReleased,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        AddHandler(
            PanelHeader.DragStartedEvent,
            OnPanelHeaderDragStarted,
            handledEventsToo: true);
        AddHandler(
            PanelHeader.DragCompletedEvent,
            OnPanelHeaderDragCompleted,
            handledEventsToo: true);
        AddHandler(
            WorkspaceToolChromeParts.RegistrationChangedEvent,
            OnChromePartsRegistrationChanged,
            handledEventsToo: true);
        AddHandler(
            WorkspaceDockTargetLayer.RegistrationChangedEvent,
            OnDockTargetLayerRegistrationChanged,
            handledEventsToo: true);
        AttachedToVisualTree += OnAttachedToVisualTree;
        DockSurface.PropertyChanged += OnDockSurfacePropertyChanged;
    }

    private void RegisterDockControlTemplates()
    {
        DockSurface.DataTemplates.Add(new WorkspaceDockableViewTemplate());
        DockSurface.DataTemplates.Add(new DockControlDataTemplate<IRootDock, RootDockControl>());
        DockSurface.DataTemplates.Add(new DockControlDataTemplate<IProportionalDock, ProportionalDockControl>());
        DockSurface.DataTemplates.Add(new ProportionalSplitterDataTemplate(
            splitter => _resizeSplitters.Add(splitter),
            splitter => _resizeSplitters.Remove(splitter)));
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

    public void Register(PanelRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        if (registration.Policy.Mode != PanelHostingMode.Workspace)
            throw new PanelHostingContractException("Dock workspace accepts only workspace panel policies.");
        var effectivePolicy = new PanelHostingPolicy(
            registration.Policy.Mode,
            registration.Policy.DefaultPlacement,
            registration.Policy.AllowedPlacements,
            registration.Policy.EffectiveCapabilities(SupportedPanelCapabilities),
            registration.Policy.DefaultProportion);
        var effectiveRegistration = new PanelRegistration(registration.Instance, effectivePolicy);
        var panelId = registration.Instance.Definition.Id;
        if (!_panels.TryAdd(
                panelId,
                new WorkspacePanelRegistration(effectiveRegistration)))
        {
            throw new InvalidOperationException(
                $"Workspace panel '{panelId}' is already registered.");
        }
        _layoutManager.RegisterPanel(effectiveRegistration);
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

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized) return;
        _initialized = true;

        if (!_panels.Values.Any(panel => panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.IsRequired)))
        {
            throw new InvalidOperationException(
                "The workspace requires at least one required panel.");
        }

        _restoring = true;
        var persisted = await _layoutStore.LoadAsync(cancellationToken).ConfigureAwait(true);
        var layout = persisted is null
            ? _layoutManager.Initialize()
            : _layoutManager.Initialize(persisted);

        foreach (var panel in _panels.Values)
        {
            var savedPanel = _layoutManager.Layout?.Panels
                .FirstOrDefault(candidate => candidate.PanelId == panel.Descriptor.PanelId);
            panel.IsContentCollapsed = savedPanel?.IsContentCollapsed ?? false;
            panel.ExpandedProportion = savedPanel is { ExpandedProportion: > 0 } savedProportion
                ? SanitizeProportion(savedProportion.ExpandedProportion)
                : SanitizeProportion(panel.Policy.DefaultProportion);
            CreatePanel(panel);
        }

        var dockedPanelIds = new HashSet<string>(StringComparer.Ordinal);
        var contentRoot = BuildDockNode(layout.Root, dockedPanelIds);
        if (contentRoot is null)
        {
            dockedPanelIds.Clear();
            contentRoot = BuildDockNode(
                _layoutManager.CreateDefaultLayout().Root,
                dockedPanelIds);
        }
        if (contentRoot is null)
        {
            throw new InvalidOperationException("The workspace layout could not create a visible panel tree.");
        }

        _root = CreateRoot(
            contentRoot,
            _panels.Values
                .Where(panel => !dockedPanelIds.Contains(panel.Descriptor.PanelId))
                .Select(panel => panel.Dockable));

        // A closed panel must remain registered in the workspace. Dock's default
        // behavior removes tools/documents from the model, which makes the next
        // View > Panels activation operate on an orphaned dockable and can also
        // make a panel disappear permanently.
        _factory.HideToolsOnClose = true;
        _factory.InitLayout(_root);
        foreach (var panel in _panels.Values)
        {
            if (panel.Dockable.Owner is IDock owner)
            {
                owner.ActiveDockable ??= panel.Dockable;
                owner.DefaultDockable ??= panel.Dockable;
            }
        }
        DockSurface.Factory = _factory;
        DockSurface.Layout = _root;
        SetDockTargetDragging(false);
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
            && panel.Dockable is { } dockable && FindVisibleDockable(dockable);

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
        CaptureRestoreSlot(panel);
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
        if (!panel.IsContentCollapsed)
        {
            panel.ExpandedProportion = GetPanelProportion(
                panel,
                panel.ExpandedProportion > 0
                    ? panel.ExpandedProportion
                    : panel.Descriptor.Proportion);
        }
        panel.IsContentCollapsed = !panel.IsContentCollapsed;
        ApplyPanelPlacement(panel, DeterminePlacement(panel, panel.Descriptor.DefaultPlacement));
        NotifyLayoutChanged();
    }

    public void ResetLayout()
    {
        EnsureInitialized();
        if (_dockMutationInProgress) return;
        _dockMutationInProgress = true;
        _restoring = true;
        var previousLayout = CaptureLayout();
        try
        {
            foreach (var panel in _panels.Values)
            {
                if (IsPanelVisible(panel.Descriptor.PanelId)) BeginReparenting(panel);
            }

            _layoutManager.Reset();
            var layout = _layoutManager.Layout
                ?? throw new InvalidOperationException("The default workspace layout is unavailable.");
            ReplaceWorkspaceGraph(layout);
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            try
            {
                ReplaceWorkspaceGraph(previousLayout);
            }
            catch (Exception rollbackException) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(rollbackException))
            {
                exception = new AggregateException(exception, rollbackException);
            }
            _errors?.Report(exception, "reset workspace layout");
        }
        finally
        {
            foreach (var panel in _panels.Values)
            {
                EndReparenting(panel);
            }
            _restoring = false;
            _dockMutationInProgress = false;
            Dispatcher.UIThread.Post(
                RefreshPanelActionFlyouts,
                DispatcherPriority.Loaded);
            NotifyLayoutChanged();
        }
    }

    private void ReplaceWorkspaceGraph(WorkspaceLayoutState layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var oldPanelPresenters = _chromeParts
            .Select(parts => parts.ContentPresenter)
            .Where(presenter => presenter?.Content is WorkspaceTool)
            .Cast<ContentPresenter>()
            .ToArray();
        DockSurface.Layout = null;
        foreach (var presenter in oldPanelPresenters) presenter.Content = null;
        DockSurface.UpdateLayout();

        _layoutManager.SetLayout(layout);
        var current = _layoutManager.Layout
            ?? throw new InvalidOperationException("The workspace layout is unavailable.");
        foreach (var panel in _panels.Values)
        {
            var saved = current.Panels.Single(candidate =>
                string.Equals(candidate.PanelId, panel.Descriptor.PanelId, StringComparison.Ordinal));
            panel.IsContentCollapsed = saved.IsContentCollapsed;
            panel.ExpandedProportion = saved.ExpandedProportion > 0
                ? SanitizeProportion(saved.ExpandedProportion)
                : SanitizeProportion(panel.Policy.DefaultProportion);
            CreatePanel(panel);
        }

        var dockedPanelIds = new HashSet<string>(StringComparer.Ordinal);
        var contentRoot = BuildDockNode(current.Root, dockedPanelIds)
            ?? throw new InvalidOperationException("The workspace layout did not create a panel tree.");
        _root = CreateRoot(
            contentRoot,
            _panels.Values
                .Where(panel => !dockedPanelIds.Contains(panel.Descriptor.PanelId))
                .Select(panel => panel.Dockable));
        _factory.InitLayout(_root);
        DockSurface.Factory = _factory;
        DockSurface.Layout = _root;
        DockSurface.InvalidateMeasure();
        DockSurface.UpdateLayout();

        foreach (var panel in _panels.Values.Where(candidate =>
                     dockedPanelIds.Contains(candidate.Descriptor.PanelId)))
        {
            var saved = current.Panels.Single(candidate =>
                string.Equals(candidate.PanelId, panel.Descriptor.PanelId, StringComparison.Ordinal));
            ApplyPanelPlacement(panel, saved.LastDockedPlacement);
            NotifyPanelShown(panel);
        }
    }

    public Task PrepareOwnerCloseAsync(CancellationToken cancellationToken = default)
        => FlushLayoutAsync(cancellationToken);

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
            .Where(panel => panel is not null)
            .Cast<WorkspacePanelRegistration>()
            .ToArray();
        if (registrations.Length == 0) return null;

        var dockables = registrations.Select(panel =>
        {
            dockedPanelIds.Add(panel.Descriptor.PanelId);
            return panel.Dockable;
        }).ToArray();
        return CreatePanelGroup(
            tabs.NodeId,
            registrations,
            dockables.FirstOrDefault(candidate => candidate.Id == tabs.ActivePanelId)
                ?? dockables[0],
            SanitizeProportion(tabs.Proportion));
    }

    private WorkspaceLayoutState CaptureLayout()
    {
        var current = _layoutManager.Layout ?? _layoutManager.CreateDefaultLayout();
        var capturedRoot = _root is null
            ? null
            : CaptureDockNode(_root, new HashSet<string>(StringComparer.Ordinal));
        var panels = _panels.Values
            .Select(panel =>
            {
                var saved = current.Panels.FirstOrDefault(
                    descriptor => descriptor.PanelId == panel.Descriptor.PanelId)
                    ?? _layoutManager.GetDefaultPanelLayout(panel.Definition.Id);
                var visible = IsPanelVisible(panel.Descriptor.PanelId);
                var placement = DeterminePlacement(panel, saved.LastDockedPlacement);
                var lastDocked = IsDockedPlacement(placement) ? placement : saved.LastDockedPlacement;
                var currentProportion = GetPanelProportion(panel, saved.Proportion);
                var expandedProportion = panel.IsContentCollapsed
                    ? SanitizeProportion(
                        saved.ExpandedProportion > 0
                            ? saved.ExpandedProportion
                            : panel.ExpandedProportion)
                    : currentProportion;
                return saved with
                {
                    IsVisible = visible,
                    LastDockedPlacement = lastDocked,
                    Proportion = currentProportion,
                    ExpandedProportion = expandedProportion,
                    IsContentCollapsed = panel.IsContentCollapsed,
                    RestoreSlot = NormalizeRestoreSlot(panel, saved.RestoreSlot)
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

    private static double GetPanelProportion(
        WorkspacePanelRegistration panel,
        double fallback)
        => panel.IsContentCollapsed
            ? SanitizeProportion(fallback)
            : panel.Dockable.Owner is IDock dock
                ? SanitizeProportion(dock.Proportion)
                : SanitizeProportion(fallback);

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
                    $"tndrft.workspace.tabs.{registeredPanelId}",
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
                        SanitizeNodeId(dockable.Id, "tndrft.workspace.split"),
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
                    SanitizeNodeId(dockable.Id, "tndrft.workspace.tabs"),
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
                        SanitizeNodeId(dockable.Id, "tndrft.workspace.root"),
                        WorkspaceDockOrientation.Horizontal,
                        nested,
                        SanitizeProportion(dockable.Proportion));
        }

        if (dockable.Id is { } panelId && _panels.ContainsKey(panelId)
            && capturedPanelIds.Add(panelId))
        {
            return new WorkspacePanelGroupNode(
                $"tndrft.workspace.tabs.{panelId}",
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

        var slot = _layoutManager.Layout?.Panels
            .FirstOrDefault(candidate => candidate.PanelId == panel.Descriptor.PanelId)
            ?.RestoreSlot;
        if (slot is not null && TryRestoreToSlot(panel, slot)) return;

        if (placement == WorkspaceDockPlacement.Center)
        {
            var tabDock = FindTabGroup()
                ?? throw new InvalidOperationException("The workspace has no compatible panel group.");
            _factory.AddDockable(tabDock, panel.Dockable);
            _factory.SetActiveDockable(panel.Dockable);
            _factory.SetFocusedDockable(tabDock, panel.Dockable);
            return;
        }

        var workspaceDock = GetWorkspaceDock();
        var panelGroup = CreatePanelGroup(
            slot?.GroupId ?? $"tndrft.workspace.group.{Guid.NewGuid():N}",
            [panel],
            panel.Dockable,
            slot?.Proportion ?? panel.Descriptor.Proportion);
        _factory.SplitToDock(workspaceDock, panelGroup, ToDockOperation(placement));
        ApplyRequestedSplitProportion(
            workspaceDock,
            panelGroup,
            slot?.Proportion ?? panel.Descriptor.Proportion);
        if (!FindVisibleDockable(panel.Dockable))
        {
            throw new InvalidOperationException(
                $"Dock did not attach panel '{panel.Descriptor.PanelId}'. "
                + $"Target='{workspaceDock.Id}', target owner='{workspaceDock.Owner?.Id ?? "<null>"}', "
                + $"panel owner='{panel.Dockable.Owner?.Id ?? "<null>"}'.");
        }
    }

    private bool TryRestoreToSlot(
        WorkspacePanelRegistration panel,
        WorkspacePanelRestoreSlot slot)
    {
        if (_root is null) return false;
        var restoreProportion = GetMeasuredRestoreProportion(slot);
        var group = EnumerateDocks(_root).FirstOrDefault(candidate =>
            string.Equals(candidate.Id, slot.GroupId, StringComparison.Ordinal));
        if (group is not null)
        {
            _factory.AddDockable(group, panel.Dockable);
            if (group.VisibleDockables is { } items)
            {
                var current = items.IndexOf(panel.Dockable);
                var target = Math.Clamp(slot.TabIndex, 0, Math.Max(items.Count - 1, 0));
                if (current >= 0 && current != target)
                {
                    items.RemoveAt(current);
                    items.Insert(target, panel.Dockable);
                }
            }
            group.Proportion = restoreProportion;
            group.CollapsedProportion = group.Proportion;
            group.ActiveDockable = panel.Dockable;
            group.DefaultDockable ??= panel.Dockable;
            _factory.SetActiveDockable(panel.Dockable);
            return true;
        }

        if (slot.SiblingPanelId is { } siblingId
            && _panels.TryGetValue(siblingId, out var sibling)
            && FindVisibleDockable(sibling.Dockable)
            && sibling.Dockable.Owner is IDock siblingGroup
            && slot.Placement is not WorkspaceDockPlacement.Center)
        {
            var restoredGroup = CreatePanelGroup(
                slot.GroupId,
                [panel],
                panel.Dockable,
                restoreProportion);
            var relativePlacement = slot.Placement is WorkspaceDockPlacement.Top
                or WorkspaceDockPlacement.Bottom
                    ? slot.InsertAfterSibling
                        ? WorkspaceDockPlacement.Bottom
                        : WorkspaceDockPlacement.Top
                    : slot.InsertAfterSibling
                        ? WorkspaceDockPlacement.Right
                        : WorkspaceDockPlacement.Left;
            _factory.SplitToDock(
                siblingGroup,
                restoredGroup,
                ToDockOperation(relativePlacement));
            ApplyRequestedSplitProportion(siblingGroup, restoredGroup, restoreProportion);
            return true;
        }

        return false;
    }

    private double GetMeasuredRestoreProportion(WorkspacePanelRestoreSlot slot)
    {
        var (measured, total) = slot.Placement switch
        {
            WorkspaceDockPlacement.Left or WorkspaceDockPlacement.Right
                => (slot.Width, DockSurface.Bounds.Width),
            WorkspaceDockPlacement.Top or WorkspaceDockPlacement.Bottom
                => (slot.Height, DockSurface.Bounds.Height),
            _ => (0, 0)
        };
        return SanitizeProportion(
            measured > 0 && total > 0 ? measured / total : slot.Proportion);
    }

    private IDock GetWorkspaceDock()
        => FindTabGroup()
            ?? _root?.VisibleDockables?.OfType<IDock>().FirstOrDefault()
            ?? throw new InvalidOperationException("The workspace content dock is unavailable.");

    private IToolDock? FindTabGroup()
    {
        if (_root is null) return null;
        return EnumerateDocks(_root)
            .OfType<IToolDock>()
            .FirstOrDefault(group => group.VisibleDockables?.Any(child =>
                child.Id is { } panelId
                && _panels.TryGetValue(panelId, out var panel)
                && panel.Descriptor.Capabilities.HasFlag(
                    WorkspacePanelCapabilities.CanJoinTabGroup)) == true);
    }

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
            ?? panel.Policy.DefaultPlacement;

    private void SubscribeToDockEvents()
    {
        _factory.DockableDocked += OnDockableDocked;
        _factory.DockableMoved += OnDockModelChanged;
        _factory.DockableUndocked += OnDockModelChanged;
        _factory.DockableSwapped += OnDockModelChanged;
        _factory.DockableHidden += OnDockModelChanged;
        _factory.DockableRestored += OnDockModelChanged;
        _factory.WindowAdded += OnWindowAdded;
    }

    private void OnDockableDocked(object? sender, DockableDockedEventArgs e)
    {
        if (e.Dockable is { Id: { } panelId }
            && _panels.TryGetValue(panelId, out var panel))
        {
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
                if (!_restoring && string.Equals(panelId, _dragPanelId, StringComparison.Ordinal))
                {
                    // Dock's native result for an edge band is provisional until the workspace edge is resolved.
                    if (panel.Policy.Capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
                        || !_layoutManager.TryRecordPanelMove(panelId, dockedPlacement))
                    {
                        _panelDropRejected = true;
                        return;
                    }
                }
                else
                {
                    _layoutManager.SetPanelDockedPlacement(panelId, dockedPlacement);
                }
            }
            EndReparenting(panel);
            NotifyPanelShown(panel);
            if (placement is { } acceptedPlacement) ApplyPanelPlacement(panel, acceptedPlacement);
            CaptureRestoreSlot(panel);
        }
        ScheduleDockModelNormalization();
        NotifyLayoutChanged();
    }

    private IRootDock CreateRoot(
        IDockable contentRoot,
        IEnumerable<IDockable> hiddenDockables)
    {
        var root = _factory.CreateRootDock();
        root.Id = "tndrft.workspace.root";
        root.CanFloat = false;
        root.CanDrag = false;
        root.CanDrop = true;
        root.CanPin = false;
        root.CanDockAsDocument = false;
        root.DockCapabilityPolicy = new DockCapabilityPolicy
        {
            CanFloat = false,
            CanPin = false,
            CanDockAsDocument = false,
            CanDrag = false,
            CanDrop = true
        };
        if (root is IDockableDockingRestrictions restrictions)
        {
            // The root target is reserved for moving structural edge bands.
            // Ordinary panels dock against panel-group edges, so they can
            // never be inserted outside and thereby split a structural edge band.
            restrictions.AllowedDockOperations = DockOperationMask.Top
                | DockOperationMask.Bottom
                | DockOperationMask.Left
                | DockOperationMask.Right;
            restrictions.AllowedDropOperations = DockOperationMask.Top
                | DockOperationMask.Bottom
                | DockOperationMask.Left
                | DockOperationMask.Right;
        }
        root.IsCollapsable = false;
        root.VisibleDockables = _factory.CreateList<IDockable>(contentRoot);
        root.ActiveDockable = contentRoot;
        root.DefaultDockable = contentRoot;
        root.HiddenDockables = _factory.CreateList<IDockable>(hiddenDockables.ToArray());
        root.LeftPinnedDockables = _factory.CreateList<IDockable>();
        root.RightPinnedDockables = _factory.CreateList<IDockable>();
        root.TopPinnedDockables = _factory.CreateList<IDockable>();
        root.BottomPinnedDockables = _factory.CreateList<IDockable>();
        root.PinnedDock = null;
        root.Window = null;
        root.Windows = _factory.CreateList<IDockWindow>();
        return root;
    }

    private void OnWindowAdded(object? sender, WindowAddedEventArgs e)
    {
        if (_disposed || _restoring) return;
        var window = e.Window;
        _errors?.Report(
            new InvalidOperationException(
                "The workspace rejected a native or floating dock window."),
            "reject workspace floating window",
            notifyUser: false);
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || _root is null) return;
            if (window is not null && _root.Windows?.Contains(window) == true)
            {
                _factory.RemoveWindow(window);
            }
            if (ReferenceEquals(_root.Window, window))
            {
                _root.Window = null;
            }
            if (_dragSnapshot is not null)
            {
                RollbackActiveDrag();
            }
            else
            {
                NotifyLayoutChanged();
            }
        }, DispatcherPriority.Background);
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
        ScheduleDockModelNormalization();
        NotifyLayoutChanged();
    }

    private void ScheduleDockModelNormalization()
    {
        if (_disposed || _dockNormalizationScheduled) return;
        _dockNormalizationScheduled = true;
        Dispatcher.UIThread.Post(NormalizeDockModel, DispatcherPriority.Background);
    }

    private void NormalizeDockModel()
    {
        _dockNormalizationScheduled = false;
        if (_disposed || _restoring || _dockMutationInProgress || _root is null) return;

        _dockMutationInProgress = true;
        var changed = false;
        try
        {
            // A tab move can leave the former ToolDock empty inside its
            // proportional parent. Remove empty structural owners deepest
            // first so they cannot reserve an invisible desktop region.
            for (var pass = 0; pass < 4; pass++)
            {
                var emptyDocks = EnumerateDocks(_root)
                    .Where(dock => !ReferenceEquals(dock, _root) && IsEmptyDock(dock))
                    .OrderByDescending(GetDockDepth)
                    .ToArray();
                if (emptyDocks.Length == 0) break;

                foreach (var emptyDock in emptyDocks)
                {
                    if (emptyDock.Owner is not IDock) continue;
                    _factory.RemoveDockable(emptyDock, collapse: true);
                    changed = true;
                }
            }

            if (!HasVisiblePanel())
            {
                throw new InvalidOperationException(
                    "Dock normalization removed every visible workspace panel.");
            }
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            _errors?.Report(exception, "normalize workspace dock tree", notifyUser: false);
        }
        finally
        {
            _dockMutationInProgress = false;
        }

        if (changed) NotifyLayoutChanged();
    }

    private bool HasVisiblePanel()
        => _panels.Values.Any(panel => FindVisibleDockable(panel.Dockable));

    private static bool IsEmptyDock(IDock dock)
        => dock is not IRootDock
            && (dock.VisibleDockables is null
                || !dock.VisibleDockables.Any(child => child is not IProportionalDockSplitter));

    private static int GetDockDepth(IDock dock)
    {
        var depth = 0;
        for (var owner = dock.Owner as IDock; owner is not null; owner = owner.Owner as IDock)
        {
            depth++;
        }
        return depth;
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

        var snapshot = string.Equals(_dragPanelId, panel.Descriptor.PanelId, StringComparison.Ordinal)
            ? _dragSnapshot
            : null;
        if (snapshot is not null) _layoutManager.SetLayout(snapshot);
        var placement = _layoutManager.Layout?.Panels
            .FirstOrDefault(candidate => candidate.PanelId == panel.Descriptor.PanelId)
            ?.LastDockedPlacement
            ?? panel.Policy.DefaultPlacement;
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
            if (snapshot is not null) ClearDragSnapshot();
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

    private void OnWorkspaceKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (_dragPanelId is null) return;
        e.Handled = true;
        RollbackActiveDrag();
    }

    private void OnDockSurfacePropertyChanged(
        object? sender,
        AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == DockControl.IsDraggingDockProperty)
        {
            if (DockSurface.IsDraggingDock && _dragPanelId is null)
            {
                BeginPanelDrag(NormalizePanelId(_factory.CurrentDockable?.Id));
            }
            SetDockTargetDragging(DockSurface.IsDraggingDock);
            if (DockSurface.IsDraggingDock) _dockPointerTrackingTimer.Start();
            else _dockPointerTrackingTimer.Stop();
            if (!DockSurface.IsDraggingDock)
            {
                SetEdgeBandSource(false);
                SchedulePanelDragCompletion(_dragPanelId);
            }
        }
    }

    private void OnWorkspacePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_activeResizeSplitter is { } activeSplitter)
        {
            activeSplitter.ContinueResize(e);
            e.Handled = true;
            return;
        }
        Cursor = FindResizeSplitter(e.GetPosition(this))?.Cursor;
    }

    private void OnDockPointerTrackingTick(object? sender, EventArgs e)
    {
        if (!DockSurface.IsDraggingDock
            || _dragPanelId is not { } panelId
            || !_panels.TryGetValue(panelId, out var panel)
            || !panel.Descriptor.Capabilities.HasFlag(
                WorkspacePanelCapabilities.IsWorkspaceEdgeBand))
        {
            return;
        }

        var rootLayer = _dockTargetLayers.FirstOrDefault(layer => layer.IsWorkspaceRoot);
        var position = DockSurface.DockManager.ScreenPosition;
        if (rootLayer is null)
        {
            _pendingEdgeBandPlacement = null;
            return;
        }

        var point = rootLayer.PointToClient(new PixelPoint(
            checked((int)Math.Round(position.X)),
            checked((int)Math.Round(position.Y))));
        _pendingEdgeBandPlacement = rootLayer.FindVisibleEdge(point) switch
        {
            DockOperation.Top => WorkspaceDockPlacement.Top,
            DockOperation.Bottom => WorkspaceDockPlacement.Bottom,
            DockOperation.Left => WorkspaceDockPlacement.Left,
            DockOperation.Right => WorkspaceDockPlacement.Right,
            _ => null
        };
    }

    private void OnWorkspacePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var splitter = FindResizeSplitter(e.GetPosition(this));
        if (splitter is null || !splitter.BeginResize(e)) return;
        _activeResizeSplitter = splitter;
        e.Handled = true;
    }

    private void OnWorkspacePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_activeResizeSplitter is not { } activeSplitter) return;
        _activeResizeSplitter = null;
        activeSplitter.EndResize(e);
        e.Handled = true;
    }

    private PanelAdjacencyBoundary? FindResizeSplitter(Point point)
    {
        foreach (var splitter in _resizeSplitters)
        {
            if (!splitter.IsEffectivelyVisible
                || splitter.TranslatePoint(default, this) is not { } origin)
            {
                continue;
            }
            if (new Rect(origin, splitter.Bounds.Size).Contains(point)) return splitter;
        }
        return null;
    }

    private void OnPanelHeaderDragStarted(
        object? sender,
        PanelHeaderDragEventArgs e)
    {
        if (sender is not PanelHeader { Tag: string panelId }
            || !_panels.TryGetValue(panelId, out var panel)
            || !panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove)
            || _dockMutationInProgress)
        {
            return;
        }
        BeginPanelDrag(panelId);
    }

    private void BeginPanelDrag(string? panelId)
    {
        if (panelId is null
            || _dragPanelId is not null
            || !_panels.TryGetValue(panelId, out var panel)
            || !panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove)
            || _dockMutationInProgress)
        {
            return;
        }

        _layoutManager.SetLayout(CaptureLayout());
        _dragSnapshot = _layoutManager.Layout;
        _dragPanelId = panelId;
        BeginReparenting(panel);
        SetEdgeBandSource(panel.Descriptor.Capabilities.HasFlag(
            WorkspacePanelCapabilities.IsWorkspaceEdgeBand));
    }

    private void OnPanelHeaderDragCompleted(
        object? sender,
        PanelHeaderDragEventArgs e)
    {
        if (sender is not PanelHeader { Tag: string panelId }
            || !string.Equals(panelId, _dragPanelId, StringComparison.Ordinal)) return;
        SchedulePanelDragCompletion(panelId);
    }

    private void SchedulePanelDragCompletion(string? panelId)
    {
        if (panelId is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!string.Equals(panelId, _dragPanelId, StringComparison.Ordinal)) return;
            if (DockSurface.IsDraggingDock) return;
            if (!_panels.TryGetValue(panelId, out var panel))
            {
                ClearDragSnapshot();
                SetEdgeBandSource(false);
                return;
            }
            if (panel.Policy.Capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
                && _pendingEdgeBandPlacement is { } edgePlacement
                && _dragSnapshot is { } beforeMove)
            {
                var plan = _layoutManager.PlanEdgeBandMove(beforeMove, panelId, edgePlacement, DockSurface.Bounds.Width);
                ApplyPanelMoveLayout(plan ?? beforeMove, beforeMove);
            }
            else if (_panelDropRejected && _dragSnapshot is { } rejectedMove)
            {
                ApplyPanelMoveLayout(rejectedMove, rejectedMove);
            }
            if (!IsPanelVisible(panelId) && _root?.HiddenDockables?.Contains(panel.Dockable) != true)
            {
                RollbackActiveDrag();
                return;
            }
            EndReparenting(panel);
            ClearDragSnapshot();
            SetEdgeBandSource(false);
            NotifyLayoutChanged();
        }, DispatcherPriority.Background);
    }

    private void RollbackActiveDrag()
    {
        if (_dockMutationInProgress
            || _dragSnapshot is not { } snapshot
            || _dragPanelId is not { } panelId
            || !_panels.TryGetValue(panelId, out var panel))
        {
            ClearDragSnapshot();
            return;
        }

        _dockMutationInProgress = true;
        _restoring = true;
        try
        {
            var saved = snapshot.Panels.FirstOrDefault(candidate =>
                string.Equals(candidate.PanelId, panelId, StringComparison.Ordinal));
            if (saved is null) return;
            if (IsPanelVisible(panelId))
            {
                CaptureRestoreSlot(panel);
                _factory.HideDockable(panel.Dockable);
            }
            _layoutManager.SetLayout(snapshot);
            if (saved.IsVisible)
            {
                PlacePanel(panel, saved.LastDockedPlacement);
                ApplyPanelPlacement(panel, saved.LastDockedPlacement);
                NotifyPanelShown(panel);
            }
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            _errors?.Report(
                exception,
                $"roll back workspace panel '{panelId}'",
                notifyUser: false);
        }
        finally
        {
            EndReparenting(panel);
            _restoring = false;
            _dockMutationInProgress = false;
            SetEdgeBandSource(false);
            ClearDragSnapshot();
            NotifyLayoutChanged();
        }
    }

    private void ClearDragSnapshot()
    {
        _dragSnapshot = null;
        _dragPanelId = null;
        _pendingEdgeBandPlacement = null;
        _panelDropRejected = false;
    }

    private void ApplyPanelMoveLayout(WorkspaceLayoutState desired, WorkspaceLayoutState previousLayout)
    {
        _dockMutationInProgress = true;
        _restoring = true;
        try
        {
            foreach (var candidate in _panels.Values.Where(candidate =>
                         IsPanelVisible(candidate.Descriptor.PanelId)))
                BeginReparenting(candidate);
            ReplaceWorkspaceGraph(desired);
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            if (!ReferenceEquals(desired, previousLayout))
            {
                try
                {
                    ReplaceWorkspaceGraph(previousLayout);
                }
                catch (Exception rollbackException) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(rollbackException))
                {
                    exception = new AggregateException(exception, rollbackException);
                }
            }
            _errors?.Report(exception, "apply workspace panel move");
        }
        finally
        {
            foreach (var candidate in _panels.Values) EndReparenting(candidate);
            _restoring = false;
            _dockMutationInProgress = false;
        }
    }

    private void OnAttachedToVisualTree(
        object? sender,
        VisualTreeAttachmentEventArgs e)
    {
        if (!_initialized) return;
        SetDockTargetDragging(DockSurface.IsDraggingDock);
        Dispatcher.UIThread.Post(RefreshPanelActionFlyouts, DispatcherPriority.Loaded);
    }

    private void NotifyLayoutChanged()
    {
        if (_restoring || _dragSnapshot is not null) return;
        PersistLayout();
        Dispatcher.UIThread.Post(RefreshPanelActionFlyouts, DispatcherPriority.Loaded);
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CaptureRestoreSlot(WorkspacePanelRegistration panel)
    {
        if (panel.Dockable.Owner is not IDock group) return;
        var items = group.VisibleDockables;
        var index = items?.IndexOf(panel.Dockable) ?? 0;
        var siblingPanelId = items?
            .Where(item => !ReferenceEquals(item, panel.Dockable))
            .Select(item => FindFirstPanelId(item))
            .FirstOrDefault(id => id is not null);
        var insertAfter = true;

        if (siblingPanelId is null && group.Owner is IDock parent && parent.VisibleDockables is { } siblings)
        {
            var groupIndex = siblings.IndexOf(group);
            for (var offset = 1; offset < siblings.Count; offset++)
            {
                var before = groupIndex - offset;
                if (before >= 0 && FindFirstPanelId(siblings[before]) is { } beforeId)
                {
                    siblingPanelId = beforeId;
                    insertAfter = true;
                    break;
                }
                var after = groupIndex + offset;
                if (after < siblings.Count && FindFirstPanelId(siblings[after]) is { } afterId)
                {
                    siblingPanelId = afterId;
                    insertAfter = false;
                    break;
                }
            }
        }

        var placement = DeterminePlacement(panel, panel.Descriptor.DefaultPlacement);
        var bounds = panel.Content.Bounds;
        if (string.Equals(
                siblingPanelId,
                panel.Descriptor.PanelId,
                StringComparison.Ordinal))
        {
            // Dock emits several intermediate ownership graphs while dropping.
            // A transient graph can make the moving panel appear as its own
            // nearest sibling; such a slot is neither useful nor serializable.
            siblingPanelId = null;
        }
        var slot = new WorkspacePanelRestoreSlot(
            group.Id ?? $"tndrft.workspace.group.{panel.Descriptor.PanelId}",
            Math.Max(index, 0),
            placement,
            SanitizeProportion(group.Proportion),
            SanitizeDimension(bounds.Width, panel.Descriptor.MinWidth),
            SanitizeDimension(bounds.Height, panel.Descriptor.MinHeight),
            siblingPanelId,
            insertAfter);
        _layoutManager.SetPanelRestoreSlot(panel.Descriptor.PanelId, slot);
    }

    private string? FindFirstPanelId(IDockable dockable)
    {
        if (dockable.Id is { } id && _panels.ContainsKey(id)) return id;
        return dockable is IDock dock
            ? dock.VisibleDockables?.Select(FindFirstPanelId).FirstOrDefault(candidate => candidate is not null)
            : null;
    }

    private void RefreshPanelActionFlyouts()
    {
        if (_disposed) return;
        foreach (var parts in _chromeParts.ToArray())
        {
            var panelId = parts.PanelId;
            if (panelId is null || !_panels.TryGetValue(panelId, out var panel)) continue;
            _panelActions.TryGetValue(panelId, out var actions);
            ConfigureChromeActions(parts, panel);
            ConfigureChromeDrag(parts, panel);
            var hasFlyout = (actions is not null && actions.Count > 0)
                || panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanHide);
            parts.Chrome.ToolFlyout = hasFlyout
                ? CreatePanelFlyout(panelId, actions ?? [])
                : null;
        }
    }

    private void OnChromePartsRegistrationChanged(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not WorkspaceToolChromeParts parts) return;
        if (parts.IsRegistered) _chromeParts.Add(parts);
        else _chromeParts.Remove(parts);
        e.Handled = true;
        if (_initialized && parts.IsRegistered)
        {
            Dispatcher.UIThread.Post(RefreshPanelActionFlyouts, DispatcherPriority.Loaded);
        }
    }

    private void OnDockTargetLayerRegistrationChanged(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not WorkspaceDockTargetLayer layer) return;
        if (layer.IsRegistered) _dockTargetLayers.Add(layer);
        else _dockTargetLayers.Remove(layer);
        e.Handled = true;
        layer.IsDragging = DockSurface.IsDraggingDock;
        layer.IsEdgeBandSource = _dragPanelId is { } panelId
            && _panels.TryGetValue(panelId, out var panel)
            && panel.Descriptor.Capabilities.HasFlag(
                WorkspacePanelCapabilities.IsWorkspaceEdgeBand);
    }

    private void SetDockTargetDragging(bool isDragging)
    {
        foreach (var layer in _dockTargetLayers.ToArray()) layer.IsDragging = isDragging;
    }

    private void SetEdgeBandSource(bool isEdgeBandSource)
    {
        foreach (var layer in _dockTargetLayers.ToArray()) layer.IsEdgeBandSource = isEdgeBandSource;
    }

    private static void ConfigureChromeDrag(
        WorkspaceToolChromeParts parts,
        WorkspacePanelRegistration panel)
    {
        var header = parts.Header
            ?? throw new InvalidOperationException("The workspace chrome header template part is unavailable.");
        var layer = parts.DockTargetLayer
            ?? throw new InvalidOperationException("The workspace dock target template part is unavailable.");
        layer.IsEdgeBand = panel.Descriptor.Capabilities.HasFlag(
            WorkspacePanelCapabilities.IsWorkspaceEdgeBand);
        header.Tag = panel.Descriptor.PanelId;
    }

    private void ConfigureChromeActions(
        WorkspaceToolChromeParts parts,
        WorkspacePanelRegistration panel)
    {
        var close = parts.CloseButton
            ?? throw new InvalidOperationException("The workspace close-button template part is unavailable.");
        // Dock's built-in close command targets the active leaf tool and can
        // destroy its group. Host close records the canonical slot and delegates
        // to the same non-destructive Hide path used by View > Panels.
        close.Command = null;
        close.CommandParameter = null;
        close.Tag = panel.Descriptor.PanelId;
        close.IsVisible = panel.Descriptor.Capabilities.HasFlag(
            WorkspacePanelCapabilities.CanHide);
        close.Click -= OnPanelCloseClicked;
        close.Click += OnPanelCloseClicked;
        var menu = parts.MenuButton
            ?? throw new InvalidOperationException("The workspace menu-button template part is unavailable.");
        var canHide = panel.Descriptor.Capabilities.HasFlag(
            WorkspacePanelCapabilities.CanHide);
        var canCollapse = panel.Descriptor.Capabilities.HasFlag(
            WorkspacePanelCapabilities.CanCollapseContent);
        var hasActions = _panelActions.TryGetValue(panel.Descriptor.PanelId, out var actions)
            && actions.Count > 0;
        menu.Command = null;
        menu.CommandParameter = null;
        menu.Tag = panel.Descriptor.PanelId;
        menu.IsVisible = canHide || canCollapse || hasActions;
        menu.Click -= OnToolbarCollapseClicked;
        if (canCollapse && !canHide && !hasActions)
        {
            menu.Content = CreateWorkspaceIcon(
                panel.IsContentCollapsed ? "expand.png" : "collapse.png");
            menu.Flyout = null;
            menu.Click += OnToolbarCollapseClicked;
        }
        else
        {
            menu.Content = CreateWorkspaceIcon("menu.png");
            menu.Flyout = CreatePanelFlyout(panel.Descriptor.PanelId, actions ?? []);
            menu.Click -= OnPanelMenuClicked;
            menu.Click += OnPanelMenuClicked;
        }
    }

    private static void OnPanelMenuClicked(
        object? sender,
        global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not PanelActionButton { Flyout: { } flyout }) return;
        // This handler owns opening the host action flyout because Dock owns the
        // surrounding chrome input lifecycle.
        if (!flyout.IsOpen && sender is Control button)
        {
            flyout.ShowAt(button);
        }
        e.Handled = true;
    }

    private void OnToolbarCollapseClicked(
        object? sender,
        global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is PanelActionButton { Tag: string panelId })
        {
            ToggleContentCollapsed(panelId);
            e.Handled = true;
        }
    }

    private static Image CreateWorkspaceIcon(string assetName)
        => new()
        {
            Width = 14,
            Height = 14,
            Source = new global::Avalonia.Media.Imaging.Bitmap(
                global::Avalonia.Platform.AssetLoader.Open(
                    new Uri($"avares://tndrft/Assets/Workspace/{assetName}")))
        };

    private void OnPanelCloseClicked(object? sender, global::Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is PanelActionButton { Tag: string panelId })
        {
            Hide(panelId);
            e.Handled = true;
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

    private string? NormalizePanelId(string? dockableId)
    {
        if (dockableId is null) return null;
        if (_panels.ContainsKey(dockableId)) return dockableId;
        const string contentSuffix = ".content";
        return dockableId.EndsWith(contentSuffix, StringComparison.Ordinal)
            && _panels.ContainsKey(dockableId[..^contentSuffix.Length])
                ? dockableId[..^contentSuffix.Length]
                : null;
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
            _layoutSaveDebounce?.Cancel();
            _layoutSaveDebounce?.Dispose();
            _layoutSaveDebounce = new CancellationTokenSource();
            _pendingLayoutSave = SaveLayoutAfterDelayAsync(
                _layoutManager.Layout,
                _layoutSaveDebounce.Token);
        }
        catch (Exception exception) when (PluginBoundaryExceptionPolicy.IsIsolatedFailure(exception))
        {
            _errors?.Report(exception, "capture workspace layout", notifyUser: false);
        }
    }

    private async Task SaveLayoutAfterDelayAsync(
        WorkspaceLayoutState state,
        CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
            await _layoutStore.SaveAsync(state, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return; }
        catch (WorkspacePersistenceException exception)
        {
            _errors?.Report(exception, "save workspace layout", notifyUser: false);
        }
    }

    public async Task FlushLayoutAsync(CancellationToken cancellationToken = default)
    {
        if (!_initialized || _root is null || _layoutManager.Layout is null) return;
        _layoutSaveDebounce?.Cancel();
        if (_dragSnapshot is { } beforeMove)
        {
            await _layoutStore.SaveAsync(beforeMove, cancellationToken).ConfigureAwait(false);
            return;
        }
        _layoutManager.SetLayout(CaptureLayout());
        await _layoutStore.SaveAsync(_layoutManager.Layout, cancellationToken).ConfigureAwait(false);
    }

    private WorkspaceDockPlacement DeterminePlacement(
        WorkspacePanelRegistration panel,
        WorkspaceDockPlacement fallback)
    {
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
        if (string.Equals(current.Id, dockableId, StringComparison.Ordinal))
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

    private static double SanitizeDimension(double dimension, double minimum)
        => double.IsFinite(dimension) && dimension > 0
            ? dimension
            : double.IsFinite(minimum) && minimum > 0
                ? minimum
                : 1;

    private WorkspacePanelRestoreSlot? NormalizeRestoreSlot(
        WorkspacePanelRegistration panel,
        WorkspacePanelRestoreSlot? slot)
    {
        if (slot is null) return null;
        var placement = IsDockedPlacement(slot.Placement)
            ? slot.Placement
            : IsDockedPlacement(panel.Descriptor.DefaultPlacement)
                ? panel.Descriptor.DefaultPlacement
                : WorkspaceDockPlacement.Right;
        var sibling = slot.SiblingPanelId;
        if (sibling is not null
            && (!_panels.ContainsKey(sibling)
                || string.Equals(sibling, panel.Descriptor.PanelId, StringComparison.Ordinal)))
        {
            sibling = null;
        }
        return slot with
        {
            GroupId = string.IsNullOrWhiteSpace(slot.GroupId)
                ? $"tndrft.workspace.group.{panel.Descriptor.PanelId}"
                : slot.GroupId,
            TabIndex = Math.Max(slot.TabIndex, 0),
            Placement = placement,
            Proportion = SanitizeProportion(slot.Proportion),
            Width = SanitizeDimension(slot.Width, panel.Descriptor.MinWidth),
            Height = SanitizeDimension(slot.Height, panel.Descriptor.MinHeight),
            SiblingPanelId = sibling
        };
    }

    private static string SanitizeNodeId(string? nodeId, string fallback)
        => string.IsNullOrWhiteSpace(nodeId) ? fallback : nodeId;

    private static DockAlignment ToDockAlignment(WorkspaceDockPlacement placement)
        => placement switch
        {
            WorkspaceDockPlacement.Left => DockAlignment.Left,
            WorkspaceDockPlacement.Top => DockAlignment.Top,
            WorkspaceDockPlacement.Bottom => DockAlignment.Bottom,
            WorkspaceDockPlacement.Right => DockAlignment.Right,
            _ => DockAlignment.Unset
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
        if (panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanCollapseContent))
        {
            if (panel.Content is WorkspaceToolbarPanel toolbar)
            {
                toolbar.ApplyPlacement(placement);
            }
            ApplyPanelDockSize(panel, placement);
        }
        panel.Content.IsVisible = !panel.IsContentCollapsed;
    }

    private static void ApplyPanelDockSize(
        WorkspacePanelRegistration panel,
        WorkspaceDockPlacement placement)
    {
        if (panel.Dockable.Owner is not IDock dock)
        {
            return;
        }

        var isHorizontal = placement is WorkspaceDockPlacement.Top
            or WorkspaceDockPlacement.Bottom;
        if (panel.IsContentCollapsed)
        {
            dock.Proportion = CollapsedPanelProportion;
            dock.CollapsedProportion = CollapsedPanelProportion;
            panel.Dockable.Proportion = CollapsedPanelProportion;
            panel.Dockable.CollapsedProportion = CollapsedPanelProportion;
            SetPanelBounds(dock, isHorizontal, PanelHeaderHeight, HorizontalCollapsedPanelHeight);
            SetPanelBounds(panel.Dockable, isHorizontal, PanelHeaderHeight, HorizontalCollapsedPanelHeight);
            return;
        }

        var expandedProportion = SanitizeProportion(panel.ExpandedProportion);
        dock.Proportion = expandedProportion;
        dock.CollapsedProportion = expandedProportion;
        panel.Dockable.Proportion = expandedProportion;
        panel.Dockable.CollapsedProportion = expandedProportion;
        SetPanelBounds(
            dock,
            isHorizontal,
            panel.Descriptor.MinWidth,
            panel.Descriptor.MinHeight,
            collapsed: false);
        SetPanelBounds(
            panel.Dockable,
            isHorizontal,
            panel.Descriptor.MinWidth,
            panel.Descriptor.MinHeight,
            collapsed: false);
    }

    private static void SetPanelBounds(
        IDockable dockable,
        bool isHorizontal,
        double minWidth,
        double minHeight,
        bool collapsed = true)
    {
        if (isHorizontal)
        {
            dockable.MinWidth = Math.Max(minWidth, 1);
            dockable.MaxWidth = double.PositiveInfinity;
            dockable.MinHeight = collapsed ? HorizontalCollapsedPanelHeight : Math.Max(minHeight, HorizontalCollapsedPanelHeight);
            dockable.MaxHeight = collapsed ? HorizontalCollapsedPanelHeight : double.PositiveInfinity;
        }
        else
        {
            dockable.MinWidth = collapsed ? PanelHeaderHeight : Math.Max(minWidth, PanelHeaderHeight);
            dockable.MaxWidth = collapsed ? PanelHeaderHeight : double.PositiveInfinity;
            dockable.MinHeight = Math.Max(minHeight, 1);
            dockable.MaxHeight = double.PositiveInfinity;
        }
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

    private static WorkspaceTool CreatePanel(WorkspacePanelRegistration panel)
    {
        var tool = new WorkspaceTool();
        ConfigureTool(tool, panel);
        panel.Dockable = tool;
        return tool;
    }

    private IToolDock CreatePanelGroup(
        string groupId,
        IReadOnlyCollection<WorkspacePanelRegistration> panels,
        IDockable activeDockable,
        double proportion)
    {
        var group = _factory.CreateToolDock();
        group.Id = groupId;
        group.Title = panels.First().Descriptor.Title;
        group.VisibleDockables = _factory.CreateList<IDockable>(
            panels.Select(panel => panel.Dockable).ToArray());
        group.ActiveDockable = activeDockable;
        group.DefaultDockable = activeDockable;
        group.Alignment = ToDockAlignment(GetLastDockedPlacement(panels.First()));
        group.CanClose = panels.Any(panel =>
            panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanClose));
        group.CanFloat = false;
        group.CanPin = false;
        group.CanDockAsDocument = false;
        group.CanDrag = panels.Any(panel =>
            panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove));
        group.CanDrop = panels.Any(panel =>
            panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanJoinTabGroup));
        if (group is IDockableDockingRestrictions groupRestrictions)
        {
            groupRestrictions.AllowedDockOperations = GetAllowedDockOperations(panels);
            groupRestrictions.AllowedDropOperations = DockOperationMask.Left
                | DockOperationMask.Right
                | DockOperationMask.Top
                | DockOperationMask.Bottom
                | (group.CanDrop ? DockOperationMask.Fill : DockOperationMask.None);
        }
        // Structural groups can be removed when empty even if they formerly
        // contained a required panel. Requiredness belongs to the leaf panel,
        // not to an obsolete group left behind by a tab move.
        group.IsCollapsable = true;
        group.Proportion = SanitizeProportion(proportion);
        group.MinWidth = panels.Max(panel => panel.Descriptor.MinWidth);
        group.MinHeight = panels.Max(panel => panel.Descriptor.MinHeight);
        return group;
    }

    private static void ApplyRequestedSplitProportion(
        IDock target,
        IDock inserted,
        double requestedProportion)
    {
        if (target.Owner is not IProportionalDock targetOwner
            || !ReferenceEquals(targetOwner, inserted.Owner)) return;
        var targetShare = SanitizeProportion(target.Proportion);
        var insertedShare = SanitizeProportion(inserted.Proportion);
        var combined = targetShare + insertedShare;
        var requested = Math.Clamp(
            SanitizeProportion(requestedProportion),
            Math.Min(0.1, combined / 2),
            Math.Max(combined - 0.1, combined / 2));
        inserted.Proportion = requested;
        inserted.CollapsedProportion = requested;
        target.Proportion = combined - requested;
        target.CollapsedProportion = target.Proportion;
    }

    private static void ConfigureTool(WorkspaceTool tool, WorkspacePanelRegistration panel)
    {
        tool.IsWorkspaceEdgeBand = panel.Descriptor.Capabilities.HasFlag(
            WorkspacePanelCapabilities.IsWorkspaceEdgeBand);
        tool.Id = panel.Descriptor.PanelId;
        tool.Title = panel.Descriptor.Title;
        // Context is the single ownership path for the host-owned view. Assigning
        // the same Control to another Dock content property creates competing
        // presenters during a drop and causes Avalonia's visual-parent exception.
        tool.Context = panel.ViewContext;
        tool.CanClose = panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanClose);
        tool.CanFloat = false;
        tool.CanDockAsDocument = false;
        tool.CanDrag = panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanMove);
        tool.CanDrop = panel.Descriptor.Capabilities.HasFlag(WorkspacePanelCapabilities.CanJoinTabGroup);
        tool.CanPin = false;
        if (tool is IDockableDockingRestrictions toolRestrictions)
        {
            toolRestrictions.AllowedDockOperations = GetAllowedDockOperations([panel]);
            toolRestrictions.AllowedDropOperations = DockOperationMask.Left
                | DockOperationMask.Right
                | DockOperationMask.Top
                | DockOperationMask.Bottom
                | (tool.CanDrop ? DockOperationMask.Fill : DockOperationMask.None);
        }
        tool.IsCollapsable = !panel.Descriptor.Capabilities.HasFlag(
            WorkspacePanelCapabilities.IsRequired);
        tool.Proportion = Math.Max(panel.Descriptor.Proportion, 0.1);
        tool.MinWidth = panel.Descriptor.MinWidth;
        tool.MinHeight = panel.Descriptor.MinHeight;
    }

    private static DockOperationMask GetAllowedDockOperations(
        IReadOnlyCollection<WorkspacePanelRegistration> panels)
    {
        var operations = DockOperationMask.None;
        foreach (var panel in panels)
        {
            foreach (var placement in panel.Policy.AllowedPlacements)
            {
                if (!panel.Policy.AllowsMoveTo(placement)) continue;
                operations |= placement switch
                {
                    WorkspaceDockPlacement.Left => DockOperationMask.Left,
                    WorkspaceDockPlacement.Right => DockOperationMask.Right,
                    WorkspaceDockPlacement.Top => DockOperationMask.Top,
                    WorkspaceDockPlacement.Bottom => DockOperationMask.Bottom,
                    WorkspaceDockPlacement.Center => DockOperationMask.Fill,
                    _ => throw new ArgumentOutOfRangeException(nameof(panels), placement, "Invalid move placement.")
                };
            }
        }
        return operations;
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
        _layoutSaveDebounce?.Cancel();
        _layoutSaveDebounce?.Dispose();
        _layoutStore.Dispose();
        _dockPointerTrackingTimer.Stop();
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
        _chromeParts.Clear();
        _dockTargetLayers.Clear();
        _resizeSplitters.Clear();
        _activeResizeSplitter = null;
        Cursor = null;
        _factory.WindowAdded -= OnWindowAdded;
        DockSurface.PropertyChanged -= OnDockSurfacePropertyChanged;
        _dockSettingsScope.Dispose();
        AttachedToVisualTree -= OnAttachedToVisualTree;
    }

    private sealed class WorkspaceDockFactory : Factory
    {
        // A workspace panel is never promoted to a DockWindow. Returning null
        // here also closes the last defensive escape hatch in Dock.Avalonia if
        // a stale gesture or an external command asks for a floating window.
        public override IDockWindow? CreateWindowFrom(IDockable dockable) => null;

        public override IDockWindow? CreateWindowFrom(
            IDockable dockable,
            DockWindowOptions? options)
            => null;
    }

    private sealed class DockSettingsScope : IDisposable
    {
        private static readonly object Gate = new();
        private static int s_activeScopes;
        private static bool s_useFloatingDockAdorner;
        private static bool s_usePinnedDockWindow;
        private static bool s_useManagedWindows;
        private static bool s_selectorEnabled;
        private static bool s_showDockablePreviewOnDrag;
        private static bool s_commandBarMergingEnabled;
        private bool _disposed;

        private DockSettingsScope()
        {
        }

        public static DockSettingsScope Acquire()
        {
            lock (Gate)
            {
                if (s_activeScopes++ == 0)
                {
                    s_useFloatingDockAdorner = DockSettings.UseFloatingDockAdorner;
                    s_usePinnedDockWindow = DockSettings.UsePinnedDockWindow;
                    s_useManagedWindows = DockSettings.UseManagedWindows;
                    s_selectorEnabled = DockSettings.SelectorEnabled;
                    s_showDockablePreviewOnDrag = DockSettings.ShowDockablePreviewOnDrag;
                    s_commandBarMergingEnabled = DockSettings.CommandBarMergingEnabled;

                    DockSettings.UseFloatingDockAdorner = false;
                    DockSettings.UsePinnedDockWindow = false;
                    DockSettings.UseManagedWindows = false;
                    DockSettings.SelectorEnabled = false;
                    DockSettings.ShowDockablePreviewOnDrag = false;
                    DockSettings.CommandBarMergingEnabled = false;
                }
                return new DockSettingsScope();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            lock (Gate)
            {
                if (_disposed) return;
                _disposed = true;
                if (--s_activeScopes != 0) return;

                DockSettings.UseFloatingDockAdorner = s_useFloatingDockAdorner;
                DockSettings.UsePinnedDockWindow = s_usePinnedDockWindow;
                DockSettings.UseManagedWindows = s_useManagedWindows;
                DockSettings.SelectorEnabled = s_selectorEnabled;
                DockSettings.ShowDockablePreviewOnDrag = s_showDockablePreviewOnDrag;
                DockSettings.CommandBarMergingEnabled = s_commandBarMergingEnabled;
            }
        }
    }

    private sealed class WorkspacePanelRegistration(PanelRegistration registration)
    {
        public PanelRegistration Descriptor { get; } = registration;
        public PanelDefinition Definition { get; } = registration.Instance.Definition;
        public PanelHostingPolicy Policy { get; } = registration.Policy;
        public Control Content { get; } = registration.Instance.Content;
        public WorkspacePanelViewContext ViewContext { get; } = new(registration.Instance.Content);
        public IDisposable Lifetime { get; } = registration.Instance.Lifetime;
        public WorkspaceTool Dockable { get; set; } = null!;
        public bool IsContentCollapsed { get; set; }
        public double ExpandedProportion { get; set; }
    }

    private sealed class WorkspaceTool : Dock.Model.Mvvm.Controls.Tool, IDeferredContentPresentation
    {
        public bool IsWorkspaceEdgeBand { get; set; }

        // Native WebView surfaces must be materialized immediately when their
        // panel becomes active. Deferring the presenter across a Dock tree
        // mutation can cancel native-controller creation and leave a blank pane.
        public bool DeferContentPresentation => false;
    }

    private sealed class WorkspaceDockableViewTemplate : IDataTemplate
    {
        public Control? Build(object? parameter)
            => parameter is IDockable { Context: WorkspacePanelViewContext context }
                ? new WorkspacePanelContentHost(context)
                : null;

        public bool Match(object? data)
            => data is ITool and IDockable { Context: WorkspacePanelViewContext };
    }

    private sealed class WorkspacePanelViewContext(Control content)
    {
        private WorkspacePanelContentHost? _owner;

        public void Attach(WorkspacePanelContentHost owner)
        {
            if (ReferenceEquals(_owner, owner)) return;
            _owner?.ReleaseContent();
            _owner = owner;
            owner.Present(content);
        }

        public void Detach(WorkspacePanelContentHost owner)
        {
            if (!ReferenceEquals(_owner, owner)) return;
            owner.ReleaseContent();
            _owner = null;
        }
    }

    private sealed class WorkspacePanelContentHost(WorkspacePanelViewContext context) : ContentControl
    {
        protected override void OnAttachedToVisualTree(
            VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            context.Attach(this);
        }

        protected override void OnDetachedFromVisualTree(
            VisualTreeAttachmentEventArgs e)
        {
            context.Detach(this);
            base.OnDetachedFromVisualTree(e);
        }

        public void Present(Control content) => Content = content;

        public void ReleaseContent() => Content = null;
    }

    private sealed class DockControlDataTemplate<TModel, TControl> : IDataTemplate
        where TModel : class
        where TControl : Control, new()
    {
        public Control Build(object? parameter) => new TControl();

        public bool Match(object? data) => data is TModel;
    }

    private sealed class ProportionalSplitterDataTemplate(
        Action<PanelAdjacencyBoundary> register,
        Action<PanelAdjacencyBoundary> unregister) : IDataTemplate
    {
        public Control Build(object? parameter)
        {
            var splitter = new PanelAdjacencyBoundary(register, unregister);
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
