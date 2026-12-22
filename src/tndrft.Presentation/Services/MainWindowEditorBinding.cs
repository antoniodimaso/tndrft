using System.Text.Json.Nodes;
using tndrft.Application.Abstractions;
using tndrft.Application.Results;
using tndrft.Application.Services;
using tndrft.Extensibility.Contracts;
using tndrft.Presentation.Abstractions;

namespace tndrft.Presentation.Services;

public sealed class MainWindowEditorBinding : IDisposable
{
    private readonly DocumentSession _session;
    private readonly IPageEditorGateway _editor;
    private readonly IErrorHandler _errors;
    private readonly IWorkspaceNavigator _navigator;
    private bool _disposed;

    public MainWindowEditorBinding(
        DocumentSession session,
        IPageEditorGateway editor,
        IErrorHandler errors,
        IWorkspaceNavigator navigator)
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
    public event EventHandler<WorkspaceNavigationChangedEventArgs>? NavigationChanged;

    public void ExecuteCommand(EditorCommand command)
        => _editor.ExecuteCommand(command);

    public void ExecutePluginCommand(string command, object? argument)
        => _editor.ExecutePluginCommand(command, argument);

    public void SetZoom(double factor) => _editor.SetZoom(factor);

    public void InsertContent(
        JsonObject node,
        JsonObject? assets,
        EditorInsertionPlacement placement)
        => _editor.InsertContent(node, assets, placement);

    private void OnContentChanged(object? sender, EventArgs e)
        => _session.NotifyPendingEditorChanges();

    private async void OnSnapshotCommitted(object? sender, EditorPageSnapshotEventArgs snapshot)
    {
        try
        {
            var result = await _session.ExecuteAsync(
                new ReplacePageContentCommand(snapshot.PageContentId, snapshot.Content)).ConfigureAwait(true);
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
        catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
        {
            _editor.CompleteSnapshotPersistence(snapshot.PageContentId, succeeded: false);
            _errors.Report(exception, "commit editor snapshot");
        }
    }

    private void OnStatusChanged(object? sender, EditorStatusChangedEventArgs e)
        => StatusChanged?.Invoke(this, e);

    private void OnNavigationChanged(object? sender, WorkspaceNavigationChangedEventArgs e)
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
