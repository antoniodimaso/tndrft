using Avalonia.Controls;
using Dock.Model.Controls;
using Dock.Model.Core;
using Dock.Model.Mvvm;
using MERD.Application.Abstractions;
using MERD.Extensibility.Loading;
using MERD.Plugin.UI.Contracts;
using MERD.Avalonia.Services;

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
    private IErrorHandler? _errors;
    private IRootDock? _root;
    private IDocumentDock? _documentDock;
    private bool _initialized;
    private bool _disposed;

    public DockWorkspaceHost()
    {
        InitializeComponent();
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

        var editorDocument = CreateDocument(editor);
        var toolbarTool = CreateTool(toolbar);
        foreach (var panel in _panels.Values.Where(panel => panel != editor && panel != toolbar))
        {
            CreateTool(panel);
        }
        _documentDock = _factory.CreateDocumentDock();
        _documentDock.Id = "merd.workspace.document-dock";
        _documentDock.CanCreateDocument = false;
        _documentDock.VisibleDockables = _factory.CreateList<IDockable>(editorDocument);
        _documentDock.ActiveDockable = editorDocument;
        _documentDock.DefaultDockable = editorDocument;

        var toolbarDock = _factory.CreateToolDock();
        toolbarDock.Id = "merd.workspace.toolbar-dock";
        toolbarDock.Alignment = Alignment.Top;
        toolbarDock.VisibleDockables = _factory.CreateList<IDockable>(toolbarTool);
        toolbarDock.ActiveDockable = toolbarTool;

        var splitter = _factory.CreateProportionalDockSplitter();
        splitter.Proportion = 0.02;

        var workspaceSplit = _factory.CreateProportionalDock();
        workspaceSplit.Id = "merd.workspace.root-split";
        workspaceSplit.Orientation = Orientation.Vertical;
        workspaceSplit.VisibleDockables = _factory.CreateList<IDockable>(
            toolbarDock,
            splitter,
            _documentDock);

        _root = _factory.CreateRootDock();
        _root.Id = "merd.workspace.root";
        _root.VisibleDockables = _factory.CreateList<IDockable>(workspaceSplit);
        _root.DefaultDockable = workspaceSplit;
        _root.HiddenDockables = _factory.CreateList<IDockable>(
            _panels.Values
                .Where(panel => panel != editor && panel != toolbar)
                .Select(panel => panel.Dockable)
                .ToArray());

        _factory.InitLayout(_root);
        DockSurface.Factory = _factory;
        DockSurface.Layout = _root;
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

        var root = _root ?? throw new InvalidOperationException("The workspace root is unavailable.");
        root.HiddenDockables?.Remove(panel.Dockable);
        _factory.SplitToDock(
            _documentDock!,
            panel.Dockable,
            ToDockOperation(panel.Descriptor.DefaultPlacement));
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Hide(string panelId)
    {
        if (!_panels.TryGetValue(panelId, out var panel) || panel.Descriptor.Kind == WorkspacePanelKind.Editor)
        {
            return;
        }
        EnsureInitialized();
        if (!IsPanelVisible(panelId)) return;
        _factory.HideDockable(panel.Dockable);
        LayoutChanged?.Invoke(this, EventArgs.Empty);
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
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    public void PrepareOwnerClose()
    {
        // Dock owns the live floating-window bounds. Reading the layout here keeps
        // this lifecycle hook explicit; persistence is wired in the next phase.
        _ = DockSurface.Layout;
    }

    private IDocument CreateDocument(WorkspacePanelRegistration panel)
    {
        var document = _factory.CreateDocument();
        ConfigureDockable(document, panel);
        panel.Dockable = document;
        return document;
    }

    private ITool CreateTool(WorkspacePanelRegistration panel)
    {
        var tool = _factory.CreateTool();
        ConfigureDockable(tool, panel);
        panel.Dockable = tool;
        return tool;
    }

    private static void ConfigureDockable(IDockable dockable, WorkspacePanelRegistration panel)
    {
        dockable.Id = panel.Descriptor.PanelId;
        dockable.Title = panel.Descriptor.Title;
        dockable.Context = panel.Content;
        dockable.CanClose = panel.Descriptor.Kind != WorkspacePanelKind.Editor;
        dockable.CanFloat = true;
        dockable.CanDrag = true;
        dockable.CanDrop = true;
        dockable.CanDockAsDocument = true;
        dockable.Proportion = Math.Max(panel.Descriptor.Proportion, 0.1);
        dockable.MinWidth = panel.Descriptor.MinWidth;
        dockable.MinHeight = panel.Descriptor.MinHeight;
    }

    private bool FindVisibleDockable(IDockable target)
        => _factory.Find(dockable => ReferenceEquals(dockable, target)).Any(
            dockable => dockable.Owner is not IRootDock root
                || root.HiddenDockables is null
                || !root.HiddenDockables.Contains(target));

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
            WorkspaceDockPlacement.Bottom => DockOperation.Bottom,
            WorkspaceDockPlacement.Center => DockOperation.Fill,
            _ => DockOperation.Right
        };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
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
}
