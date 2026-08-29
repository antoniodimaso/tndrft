using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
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
    private IErrorHandler? _errors;
    private IRootDock? _root;
    private IDocumentDock? _documentDock;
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
        RegisterWorkspaceContentTemplate();
    }

    private static void RegisterWorkspaceContentTemplate()
    {
        if (global::Avalonia.Application.Current is not { } application
            || application.DataTemplates.Any(template => template is WorkspaceDockableViewTemplate))
        {
            return;
        }

        // Floating host windows have a separate visual tree and cannot inherit
        // DataTemplates declared on DockWorkspaceHost. Register the generic leaf
        // template application-wide so the same panel view is resolved in docked,
        // tabbed and native floating hosts.
        application.DataTemplates.Add(new WorkspaceDockableViewTemplate());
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

    public void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        var editor = _panels.Values.SingleOrDefault(panel => panel.Descriptor.Kind == WorkspacePanelKind.Editor);
        var toolbar = _panels.Values.SingleOrDefault(panel => panel.Descriptor.Kind == WorkspacePanelKind.Toolbar);
        if (editor is null || toolbar is null)
        {
            throw new InvalidOperationException(
                "The workspace requires an editor and a toolbar panel.");
        }

        _restoring = true;
        var persisted = _layoutStore.Load();
        var layout = persisted is null
            ? _layoutManager.Initialize()
            : _layoutManager.Initialize(persisted);

        foreach (var panel in _panels.Values)
        {
            if (panel.Descriptor.Kind == WorkspacePanelKind.Editor)
            {
                CreateDocument(panel);
            }
            else
            {
                CreateTool(panel);
            }
        }

        var dockedPanelIds = new HashSet<string>(StringComparer.Ordinal);
        var contentRoot = BuildDockNode(layout.Root, dockedPanelIds);
        if (contentRoot is null || _documentDock is null)
        {
            _documentDock = null;
            dockedPanelIds.Clear();
            contentRoot = BuildDockNode(
                WorkspaceLayoutState.CreateDefault(_panels.Values.Select(panel => panel.Descriptor)).Root,
                dockedPanelIds);
        }
        if (contentRoot is null || _documentDock is null)
        {
            throw new InvalidOperationException("The workspace layout could not create an editor dock.");
        }

        _root = _factory.CreateRootDock();
        _root.Id = "merd.workspace.root";
        _root.VisibleDockables = _factory.CreateList<IDockable>(contentRoot);
        _root.DefaultDockable = contentRoot;
        _root.HiddenDockables = _factory.CreateList<IDockable>(
            _panels.Values
                .Where(panel => !dockedPanelIds.Contains(panel.Descriptor.PanelId))
                .Select(panel => panel.Dockable)
                .ToArray());

        // A closed panel must remain registered in the workspace. Dock's default
        // behavior removes tools/documents from the model, which makes the next
        // View > Panels activation operate on an orphaned dockable and can also
        // make a floating panel disappear permanently.
        _factory.HideToolsOnClose = true;
        _factory.HideDocumentsOnClose = true;
        _factory.InitLayout(_root);
        DockSurface.Factory = _factory;
        DockSurface.Layout = _root;
        SubscribeToDockEvents();
        RestoreFloatingWindows(layout, dockedPanelIds);
        foreach (var panel in _panels.Values.Where(panel => IsPanelVisible(panel.Descriptor.PanelId)))
        {
            ApplyPanelPlacement(panel, DeterminePlacement(panel, panel.Descriptor.DefaultPlacement));
            NotifyPanelShown(panel);
        }
        _restoring = false;
        PersistLayout();
    }

    public bool IsPanelVisible(string panelId)
        => _panels.TryGetValue(panelId, out var panel)
            && panel.Dockable is { } dockable
            && FindVisibleDockable(dockable);

    public void Show(string panelId)
    {
        if (!_panels.TryGetValue(panelId, out var panel) || panel.Descriptor.Kind == WorkspacePanelKind.Editor)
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
        if (!_panels.TryGetValue(panelId, out var panel) || panel.Descriptor.Kind == WorkspacePanelKind.Editor)
        {
            return;
        }
        EnsureInitialized();
        if (!IsPanelVisible(panelId)) return;
        NotifyPanelHiding(panel);
        _factory.HideDockable(panel.Dockable);
        NotifyLayoutChanged();
    }

    public void Toggle(string panelId)
    {
        if (IsPanelVisible(panelId)) Hide(panelId);
        else Show(panelId);
    }

    public void ResetLayout()
    {
        EnsureInitialized();
        foreach (var panel in _panels.Values.Where(panel => panel.Descriptor.Kind == WorkspacePanelKind.Tool))
        {
            if (IsPanelVisible(panel.Descriptor.PanelId))
            {
                _factory.HideDockable(panel.Dockable);
            }
        }
        var toolbar = _panels.Values.Single(panel => panel.Descriptor.Kind == WorkspacePanelKind.Toolbar);
        if (!IsPanelVisible(toolbar.Descriptor.PanelId)
            || DeterminePlacement(toolbar, WorkspaceDockPlacement.Top) != WorkspaceDockPlacement.Top)
        {
            RestorePanel(toolbar, WorkspaceDockPlacement.Top);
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
                return proportional;
            }
            case WorkspaceTabGroupNode tabs:
                return BuildTabGroup(tabs, dockedPanelIds);
            default:
                return null;
        }
    }

    private IDockable? BuildTabGroup(
        WorkspaceTabGroupNode tabs,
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
        var hasEditor = registrations.Any(panel => panel.Descriptor.Kind == WorkspacePanelKind.Editor);
        if (!hasEditor && dockables.Length == 1)
        {
            return dockables[0];
        }

        IDock dock = hasEditor
            ? _factory.CreateDocumentDock()
            : _factory.CreateToolDock();
        dock.Id = tabs.NodeId;
        dock.Proportion = SanitizeProportion(tabs.Proportion);
        dock.VisibleDockables = _factory.CreateList<IDockable>(dockables);
        dock.ActiveDockable = dockables.FirstOrDefault(candidate => candidate.Id == tabs.ActivePanelId)
            ?? dockables[0];
        dock.DefaultDockable = dock.ActiveDockable;

        if (dock is IDocumentDock documentDock)
        {
            documentDock.CanCreateDocument = false;
            _documentDock ??= documentDock;
        }
        else if (dock is IToolDock toolDock)
        {
            toolDock.Alignment = ToDockAlignment(registrations[0].Descriptor.LastDockedPlacement);
        }

        return dock;
    }

    private void RestoreFloatingWindows(
        WorkspaceLayoutState layout,
        HashSet<string> dockedPanelIds)
    {
        if (_root is null || _documentDock is null) return;
        foreach (var window in layout.FloatingWindows)
        {
            foreach (var panelId in EnumeratePanelIds(window.Layout))
            {
                if (dockedPanelIds.Contains(panelId)
                    || !_panels.TryGetValue(panelId, out var panel)
                    || !IsPersistedVisible(layout, panelId))
                {
                    continue;
                }

                _root.HiddenDockables?.Remove(panel.Dockable);
                _factory.SplitToWindow(
                    _documentDock,
                    panel.Dockable,
                    SanitizeWindowCoordinate(window.X, 120),
                    SanitizeWindowCoordinate(window.Y, 120),
                    SanitizeWindowDimension(window.Width, panel.Descriptor.MinWidth, 640),
                    SanitizeWindowDimension(window.Height, panel.Descriptor.MinHeight, 420));
            }
        }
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
                    LastDockedPlacement = lastDocked
                };
            })
            .ToImmutableArray();
        var floating = CaptureFloatingWindows();
        return new WorkspaceLayoutState(
            WorkspaceLayoutState.CurrentSchemaVersion,
            capturedRoot ?? current.Root,
            panels,
            floating,
            _factory.CurrentDockable?.Id ?? current.ActivePanelId);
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
                ? new WorkspaceTabGroupNode(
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
                return new WorkspaceTabGroupNode(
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
            return new WorkspaceTabGroupNode(
                $"merd.workspace.tabs.{panelId}",
                [panelId],
                panelId);
        }
        return null;
    }

    private ImmutableArray<WorkspaceFloatingWindowState> CaptureFloatingWindows()
    {
        if (_root?.Windows is null) return [];
        return _root.Windows
            .Select(window =>
            {
                var node = window.Layout is { } windowLayout
                    ? CaptureDockNode(
                        windowLayout,
                        new HashSet<string>(StringComparer.Ordinal))
                    : null;
                return node is null
                    ? null
                    : new WorkspaceFloatingWindowState(
                        SanitizeNodeId(window.Id, $"merd.workspace.window.{Guid.NewGuid():N}"),
                        node,
                        SanitizeWindowCoordinate(window.X, 120),
                        SanitizeWindowCoordinate(window.Y, 120),
                        SanitizeWindowDimension(window.Width, 80, 640),
                        SanitizeWindowDimension(window.Height, 80, 420),
                        null,
                        window.WindowState == DockWindowState.Maximized);
            })
            .Where(window => window is not null)
            .Cast<WorkspaceFloatingWindowState>()
            .ToImmutableArray();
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
        var documentDock = _documentDock
            ?? throw new InvalidOperationException("The editor dock is unavailable.");
        root.HiddenDockables?.Remove(panel.Dockable);

        if (placement == WorkspaceDockPlacement.Floating)
        {
            _factory.SplitToWindow(
                documentDock,
                panel.Dockable,
                120,
                120,
                Math.Max(panel.Descriptor.MinWidth, 480),
                Math.Max(panel.Descriptor.MinHeight, 360));
            return;
        }

        if (placement == WorkspaceDockPlacement.Center)
        {
            _factory.AddDockable(documentDock, panel.Dockable);
            _factory.SetActiveDockable(panel.Dockable);
            _factory.SetFocusedDockable(documentDock, panel.Dockable);
            return;
        }

        _factory.SplitToDock(GetWorkspaceDock(), panel.Dockable, ToDockOperation(placement));
    }

    private IDock GetWorkspaceDock()
        => _root?.VisibleDockables?.OfType<IDock>().FirstOrDefault()
            ?? throw new InvalidOperationException("The workspace content dock is unavailable.");

    private void SubscribeToDockEvents()
    {
        _factory.DockableDocked += OnDockableDocked;
        _factory.DockableMoved += OnDockModelChanged;
        _factory.DockableUndocked += OnDockModelChanged;
        _factory.DockableSwapped += OnDockModelChanged;
        _factory.DockableHidden += OnDockModelChanged;
        _factory.DockableRestored += OnDockModelChanged;
        _factory.WindowOpened += OnDockWindowChanged;
        _factory.WindowClosed += OnDockWindowChanged;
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
        if (e is DockableUndockedEventArgs undocked
            && undocked.Dockable is { Id: { } panelId }
            && _panels.TryGetValue(panelId, out var panel))
        {
            BeginReparenting(panel);
            ApplyPanelPlacement(panel, DeterminePlacement(panel, panel.Descriptor.DefaultPlacement));
        }
        NotifyLayoutChanged();
    }

    private void OnDockWindowChanged(object? sender, EventArgs e) => NotifyLayoutChanged();

    private void NotifyLayoutChanged()
    {
        if (_restoring) return;
        PersistLayout();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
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
        if (!IsPanelVisible(panel.Descriptor.PanelId)) return fallback;
        if (IsInFloatingWindow(panel.Dockable))
        {
            return WorkspaceDockPlacement.Floating;
        }
        if (panel.Dockable.DockingState == DockingWindowState.Floating)
        {
            return WorkspaceDockPlacement.Floating;
        }
        if (panel.Dockable.Owner is IToolDock toolDock)
        {
            return FromDockAlignment(toolDock.Alignment, fallback);
        }
        if (panel.Dockable.Owner is IDocumentDock)
        {
            return WorkspaceDockPlacement.Center;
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

    private bool IsInFloatingWindow(IDockable target)
        => _root?.Windows?.Any(window => window.Layout is { } layout
            && ContainsVisibleDockable(layout, target)) == true;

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

        return _root.Windows?.Any(window => window.Layout is { } layout
            && ContainsVisibleDockable(layout, target)) == true;
    }

    private static bool ContainsVisibleDockable(IDockable current, IDockable target)
    {
        if (ReferenceEquals(current, target)) return true;
        return current is IDock dock
            && dock.VisibleDockables?.Any(child => ContainsVisibleDockable(child, target)) == true;
    }

    private static IEnumerable<string> EnumeratePanelIds(WorkspaceLayoutNode node)
        => node switch
        {
            WorkspaceTabGroupNode tabs => tabs.PanelIds,
            WorkspaceSplitNode split => split.Children.SelectMany(EnumeratePanelIds),
            _ => []
        };

    private static bool IsPersistedVisible(WorkspaceLayoutState layout, string panelId)
        => layout.Panels.Any(panel => panel.PanelId == panelId && panel.IsVisible);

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

    private static double SanitizeWindowCoordinate(double value, double fallback)
        => double.IsFinite(value) && value >= -10000 && value <= 100000 ? value : fallback;

    private static double SanitizeWindowDimension(double value, double minimum, double fallback)
        => double.IsFinite(value) && value >= Math.Max(80, minimum) && value <= 10000
            ? value
            : fallback;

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
        if (panel.Descriptor.Kind == WorkspacePanelKind.Toolbar)
        {
            WorkspaceToolbarLayout.Apply(panel.Content, placement);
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

    private IDocument CreateDocument(WorkspacePanelRegistration panel)
    {
        var document = _factory.CreateDocument();
        ConfigureDockable(document, panel);
        panel.Dockable = document;
        return document;
    }

    private IDockable CreateTool(WorkspacePanelRegistration panel)
    {
        var tool = _factory.CreateTool();
        ConfigureDockable(tool, panel);
        tool.Id = $"{panel.Descriptor.PanelId}.content";

        var toolDock = _factory.CreateToolDock();
        toolDock.Id = panel.Descriptor.PanelId;
        toolDock.Title = panel.Descriptor.Title;
        toolDock.VisibleDockables = _factory.CreateList<IDockable>(tool);
        toolDock.ActiveDockable = tool;
        toolDock.DefaultDockable = tool;
        toolDock.Alignment = ToDockAlignment(panel.Descriptor.LastDockedPlacement);
        toolDock.CanClose = true;
        toolDock.CanFloat = true;
        toolDock.CanDrag = true;
        toolDock.CanDrop = true;
        toolDock.CanDockAsDocument = true;
        toolDock.Proportion = Math.Max(panel.Descriptor.Proportion, 0.1);
        toolDock.MinWidth = panel.Descriptor.MinWidth;
        toolDock.MinHeight = panel.Descriptor.MinHeight;

        panel.Dockable = toolDock;
        return toolDock;
    }

    private static void ConfigureDockable(IDockable dockable, WorkspacePanelRegistration panel)
    {
        dockable.Id = panel.Descriptor.PanelId;
        dockable.Title = panel.Descriptor.Title;
        // The host-level DataTemplates render Context as the existing panel view.
        // Keep the supported content factory as a fallback for Dock content hosts;
        // assigning a UserControl instance directly to the model's Content property
        // is not supported by Dock.Avalonia.
        dockable.Context = panel.Content;
        var contentFactory = new Func<IServiceProvider, object>(_ => panel.Content);
        if (dockable is IDocumentContent documentContent)
        {
            documentContent.Content = contentFactory;
        }
        else if (dockable is IToolContent toolContent)
        {
            toolContent.Content = contentFactory;
        }
        dockable.CanClose = panel.Descriptor.Kind != WorkspacePanelKind.Editor;
        dockable.CanFloat = true;
        dockable.CanDrag = true;
        dockable.CanDrop = true;
        dockable.CanDockAsDocument = true;
        dockable.Proportion = Math.Max(panel.Descriptor.Proportion, 0.1);
        dockable.MinWidth = panel.Descriptor.MinWidth;
        dockable.MinHeight = panel.Descriptor.MinHeight;
    }

    private void EnsureInitialized()
    {
        if (!_initialized || _root is null || _documentDock is null)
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
    }

    private sealed class WorkspaceDockableViewTemplate : IDataTemplate
    {
        public Control? Build(object? parameter)
            => parameter is IDockable { Context: Control content } ? content : null;

        public bool Match(object? data)
            => data is (IDocument or ITool) and IDockable { Context: Control };
    }
}
