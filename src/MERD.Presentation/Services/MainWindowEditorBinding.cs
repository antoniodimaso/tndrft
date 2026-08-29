using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Extensibility.Contracts;
using MERD.Presentation.Abstractions;

namespace MERD.Presentation.Services;

public sealed class MainWindowEditorBinding : IDisposable
{
    private readonly DocumentSession _session;
    private readonly IPageEditorGateway _editor;
    private readonly IErrorHandler _errors;
    private readonly IMerdWorkspaceNavigator _navigator;
    private bool _disposed;

    public MainWindowEditorBinding(
        DocumentSession session,
        IPageEditorGateway editor,
        IErrorHandler errors,
        IMerdWorkspaceNavigator navigator)
    {
        _session = session;
        _editor = editor;
        _errors = errors;
        _navigator = navigator;
        _editor.ContentChanged += OnContentChanged;
        _editor.SnapshotCommitted += OnSnapshotCommitted;
        _editor.StatusChanged += OnStatusChanged;
        _navigator.NavigationChanged += OnNavigationChanged;
    }

    public bool IsPageSelected => _navigator.IsPageSelected;
    public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;
    public event EventHandler<MerdWorkspaceNavigationChangedEventArgs>? NavigationChanged;

    public void ExecuteCommand(string command, object? argument = null)
        => _editor.ExecuteCommand(command, argument);

    public void SetZoom(double factor) => _editor.SetZoom(factor);

    public void InsertContent(
        JsonObject node,
        JsonObject? assets,
        MerdEditorInsertionPlacement placement)
        => _editor.InsertContent(node, assets, placement);

    private void OnContentChanged(object? sender, EventArgs e)
        => _session.NotifyPendingEditorChanges();

    private void OnSnapshotCommitted(object? sender, EditorPageSnapshotEventArgs snapshot)
    {
        var result = _session.Execute(
            new ReplacePageContentCommand(snapshot.PageContentId, snapshot.Content));
        if (!result.Succeeded)
        {
            _editor.CompleteSnapshotPersistence(snapshot.PageContentId, succeeded: false);
            _errors.Report(
                new InvalidDataException(result.Error ?? "The editor snapshot could not be committed."),
                "commit editor snapshot");
        }
        else
        {
            _editor.CompleteSnapshotPersistence(snapshot.PageContentId, succeeded: true);
        }
    }

    private void OnStatusChanged(object? sender, EditorStatusChangedEventArgs e)
        => StatusChanged?.Invoke(this, e);

    private void OnNavigationChanged(object? sender, MerdWorkspaceNavigationChangedEventArgs e)
        => NavigationChanged?.Invoke(this, e);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _editor.ContentChanged -= OnContentChanged;
        _editor.SnapshotCommitted -= OnSnapshotCommitted;
        _editor.StatusChanged -= OnStatusChanged;
        _navigator.NavigationChanged -= OnNavigationChanged;
        GC.SuppressFinalize(this);
    }
}
