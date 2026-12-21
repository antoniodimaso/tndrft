using Avalonia.Controls;
using tndrft.Application.Abstractions;

namespace tndrft.Avalonia.Docking;

public enum ToolPanelPlacement
{
    Left = 0,
    Right = 1,
    Bottom = 2,
    Hidden = 3,
    Top = 4,
    Center = 5
}

/// <summary>
/// tndrft-facing panel registry. This preserves the host's stable panel operations
/// while keeping the Dock.Avalonia object graph inside <see cref="DockWorkspaceHost"/>.
/// </summary>
public sealed class WorkspacePanelManager : IDisposable
{
    private readonly DockWorkspaceHost _host;
    private readonly Dictionary<string, PanelRegistration> _registrations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _actionIds = new(StringComparer.Ordinal);
    private bool _disposed;

    public WorkspacePanelManager(DockWorkspaceHost host, IErrorHandler errors)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        ArgumentNullException.ThrowIfNull(errors);
        _host.ErrorHandler = errors;
        _host.LayoutChanged += OnLayoutChanged;
    }

    public event EventHandler? LayoutChanged;

    public IReadOnlyList<PanelRegistration> Registrations
        => _registrations.Values.ToArray();

    public void Register(
        string id,
        string title,
        Control content,
        IDisposable lifetime,
        ToolPanelPlacement defaultPlacement,
        double defaultSize,
        WorkspacePanelCapabilities capabilities = WorkspacePanelCapabilities.CanMove
            | WorkspacePanelCapabilities.CanHide
            | WorkspacePanelCapabilities.CanClose
            | WorkspacePanelCapabilities.CanJoinTabGroup,
        double proportion = 1)
    {
        var isHorizontalDock = defaultPlacement is ToolPanelPlacement.Top or ToolPanelPlacement.Bottom;
        var placement = ToPlacement(defaultPlacement);
        var allowedPlacements = capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
            ? new[]
            {
                WorkspaceDockPlacement.Left,
                WorkspaceDockPlacement.Right,
                WorkspaceDockPlacement.Top,
                WorkspaceDockPlacement.Bottom
            }
            : new[]
            {
                WorkspaceDockPlacement.Left,
                WorkspaceDockPlacement.Right,
                WorkspaceDockPlacement.Top,
                WorkspaceDockPlacement.Bottom,
                WorkspaceDockPlacement.Center,
                WorkspaceDockPlacement.Hidden
            };
        var definition = new PanelDefinition(
            id,
            title,
            isHorizontalDock ? 160 : Math.Max(defaultSize, 160),
            isHorizontalDock ? Math.Max(defaultSize, 42) : 120);
        var policy = new PanelHostingPolicy(
            PanelHostingMode.Workspace,
            placement,
            allowedPlacements,
            capabilities,
            Math.Max(proportion, 0.01));
        RegisterPanel(new PanelRegistration(new PanelInstance(definition, content, lifetime), policy));
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => _host.InitializeAsync(cancellationToken);

    public bool IsVisible(string id) => _host.IsPanelVisible(id);

    public void Show(string id) => _host.Show(id);

    public void Hide(string id) => _host.Hide(id);

    public void Toggle(string id) => _host.Toggle(id);

    public void RegisterAction(string panelId, WorkspacePanelActionDescriptor action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(panelId);
        ArgumentNullException.ThrowIfNull(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(action.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(action.Label);
        ArgumentException.ThrowIfNullOrWhiteSpace(action.CommandId);
        if (!_registrations.ContainsKey(panelId))
        {
            throw new InvalidOperationException($"Workspace panel '{panelId}' is not registered.");
        }
        if (!_actionIds.TryGetValue(panelId, out var ids))
        {
            ids = new HashSet<string>(StringComparer.Ordinal);
            _actionIds.Add(panelId, ids);
        }
        if (!ids.Add(action.Id))
        {
            throw new InvalidOperationException(
                $"Workspace panel action '{action.Id}' is already registered for panel '{panelId}'.");
        }
        _host.RegisterAction(panelId, action);
    }

    public void ToggleContentCollapsed(string id) => _host.ToggleContentCollapsed(id);

    public void ResetLayout() => _host.ResetLayout();

    public Task PrepareOwnerCloseAsync(CancellationToken cancellationToken = default)
        => _host.PrepareOwnerCloseAsync(cancellationToken);

    private void RegisterPanel(PanelRegistration registration)
    {
        var panelId = registration.Instance.Definition.Id;
        if (!_registrations.TryAdd(panelId, registration))
        {
            throw new InvalidOperationException(
                $"Workspace panel '{panelId}' is already registered.");
        }
        _host.Register(registration);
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
            ToolPanelPlacement.Center => WorkspaceDockPlacement.Center,
            _ => WorkspaceDockPlacement.Hidden
        };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _host.LayoutChanged -= OnLayoutChanged;
        _actionIds.Clear();
        _host.Dispose();
    }
}
