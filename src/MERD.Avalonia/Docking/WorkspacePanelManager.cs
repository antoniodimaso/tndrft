using Avalonia.Controls;
using MERD.Application.Abstractions;

namespace MERD.Avalonia.Docking;

public enum ToolPanelPlacement
{
    Left = 0,
    Right = 1,
    Bottom = 2,
    Floating = 3,
    Hidden = 4,
    Top = 5
}

/// <summary>
/// MERD-facing panel registry. This preserves the host's stable panel operations
/// while keeping the Dock.Avalonia object graph inside <see cref="DockWorkspaceHost"/>.
/// </summary>
public sealed class WorkspacePanelManager : IDisposable
{
    private readonly DockWorkspaceHost _host;
    private readonly Dictionary<string, WorkspacePanelDescriptor> _descriptors = new(StringComparer.Ordinal);
    private bool _disposed;

    public WorkspacePanelManager(DockWorkspaceHost host, IErrorHandler errors)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        ArgumentNullException.ThrowIfNull(errors);
        _host.ErrorHandler = errors;
        _host.LayoutChanged += OnLayoutChanged;
    }

    public event EventHandler? LayoutChanged;

    public void Register(
        string id,
        string title,
        Control content,
        IDisposable lifetime,
        ToolPanelPlacement defaultPlacement,
        double defaultSize)
    {
        var descriptor = new WorkspacePanelDescriptor(
            id,
            title,
            WorkspacePanelKind.Tool,
            ToPlacement(defaultPlacement),
            false,
            Math.Max(defaultSize, 0.1),
            ToPlacement(defaultPlacement),
            Math.Max(defaultSize, 160),
            Math.Max(defaultSize, 120));
        RegisterDescriptor(descriptor, content, lifetime);
    }

    public void RegisterToolbar(Control content, IDisposable lifetime)
        => RegisterDescriptor(
            new WorkspacePanelDescriptor(
                "merd.core.toolbar",
                "Toolbar",
                WorkspacePanelKind.Toolbar,
                WorkspaceDockPlacement.Top,
                true,
                0.08,
                WorkspaceDockPlacement.Top,
                160,
                42),
            content,
            lifetime);

    public void RegisterEditor(Control content, IDisposable lifetime)
        => RegisterDescriptor(
            new WorkspacePanelDescriptor(
                "merd.core.editor",
                "Editor",
                WorkspacePanelKind.Editor,
                WorkspaceDockPlacement.Center,
                true,
                1,
                WorkspaceDockPlacement.Center,
                240,
                160),
            content,
            lifetime);

    public void Initialize() => _host.Initialize();

    public bool IsVisible(string id) => _host.IsPanelVisible(id);

    public void Show(string id) => _host.Show(id);

    public void Hide(string id) => _host.Hide(id);

    public void Toggle(string id) => _host.Toggle(id);

    public void ResetLayout() => _host.ResetLayout();

    public void PrepareOwnerClose() => _host.PrepareOwnerClose();

    private void RegisterDescriptor(
        WorkspacePanelDescriptor descriptor,
        Control content,
        IDisposable lifetime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptor.PanelId);
        if (!_descriptors.TryAdd(descriptor.PanelId, descriptor))
        {
            throw new InvalidOperationException(
                $"Workspace panel '{descriptor.PanelId}' is already registered.");
        }
        _host.Register(descriptor, content, lifetime);
    }

    private void OnLayoutChanged(object? sender, EventArgs e)
        => LayoutChanged?.Invoke(this, e);

    private static WorkspaceDockPlacement ToPlacement(ToolPanelPlacement placement)
        => placement switch
        {
            ToolPanelPlacement.Left => WorkspaceDockPlacement.Left,
            ToolPanelPlacement.Top => WorkspaceDockPlacement.Top,
            ToolPanelPlacement.Right => WorkspaceDockPlacement.Right,
            ToolPanelPlacement.Bottom => WorkspaceDockPlacement.Bottom,
            ToolPanelPlacement.Floating => WorkspaceDockPlacement.Floating,
            _ => WorkspaceDockPlacement.Hidden
        };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _host.LayoutChanged -= OnLayoutChanged;
        _host.Dispose();
    }
}
