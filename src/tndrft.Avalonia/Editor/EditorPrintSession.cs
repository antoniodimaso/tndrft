using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using tndrft.Domain.Assets;
using tndrft.Domain.Documents;
using tndrft.Editor.Contracts;

namespace tndrft.Avalonia.Editor;

internal sealed class EditorPrintSession : IDisposable
{
    private static readonly JsonSerializerOptions ProtocolJson = new(JsonSerializerDefaults.Web);
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Exception> _failure = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly NativeWebView _view = new() { Focusable = false };
    private readonly Window _surface;
    private readonly Uri _editorUri;
    private readonly EditorPageTransferWriter _writer;
    private TaskCompletionSource? _pageReady;
    private Guid _pageId;
    private int _generation;
    private bool _trusted;

    public EditorPrintSession(Uri editorUri, TiptapDocumentMapper mapper)
    {
        Dispatcher.UIThread.VerifyAccess();
        _editorUri = new UriBuilder(editorUri) { Fragment = "print" }.Uri;
        _writer = new EditorPageTransferWriter(mapper, (envelope, _, token) => SendAsync(envelope, token));
        _surface = new Window
        {
            // The native renderer needs a real surface. Keep it off-screen and out of the editing workspace.
            Position = new PixelPoint(-32000, -32000),
            Width = 1024,
            Height = 768,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowDecorations = WindowDecorations.None,
            Content = _view
        };
        _view.NavigationStarted += OnNavigationStarted;
        _view.NavigationCompleted += OnNavigationCompleted;
        _view.NewWindowRequested += OnNewWindowRequested;
        _view.WebMessageReceived += OnWebMessageReceived;
    }

    public async Task InitializeAsync(JsonObject? theme, CancellationToken cancellationToken)
    {
        _view.Source = _editorUri;
        _surface.Show();
        await WaitAsync(_ready.Task, cancellationToken);
        if (theme is not null)
            await SendAsync(new EditorEnvelope(EditorMessageTypes.SetTheme, theme), cancellationToken);
    }

    public async Task PrintAsync(
        PageContent page, IReadOnlyDictionary<Guid, ProjectAsset> assets, string outputPath,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _pageId = page.Id;
        _pageReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(EditorProtocol.OperationTimeout);
        try
        {
            await _writer.SendPageAsync(page, assets, ++_generation, timeout.Token);
            await WaitAsync(_pageReady.Task, timeout.Token);
            EnsureNoFailure();
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("Editor PDF printing requires the Windows WebView.");
            var pdf = await WindowsEditorPdfPrinter.PrintAsync(_view, timeout.Token);
            await using var output = new FileStream(
                outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
            await output.WriteAsync(pdf, timeout.Token);
            EnsureNoFailure();
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The editor did not finish printing the page in time.", exception);
        }
        finally
        {
            _pageReady = null;
        }
    }

    private async Task SendAsync(EditorEnvelope envelope, CancellationToken cancellationToken)
    {
        EnsureNoFailure();
        if (!_trusted) throw new InvalidDataException("The print editor has no trusted navigation.");
        var json = JsonSerializer.Serialize(envelope, ProtocolJson);
        if (json.Length > EditorProtocol.MaxMessageCharacters)
            throw new InvalidDataException("The print editor message exceeds the transfer limit.");
        await _view.InvokeScript($"window.documentHost.receive({json});").WaitAsync(cancellationToken);
    }

    private async Task WaitAsync(Task expected, CancellationToken cancellationToken)
    {
        await Task.WhenAny(expected, _failure.Task).WaitAsync(EditorProtocol.OperationTimeout, cancellationToken);
        EnsureNoFailure();
        await expected;
    }

    private void EnsureNoFailure()
    {
        if (_failure.Task.IsCompletedSuccessfully) throw _failure.Task.Result;
    }

    private void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        _trusted = e.Request is { } request && request == _editorUri;
        if (_trusted) return;
        e.Cancel = true;
        _failure.TrySetResult(new InvalidDataException("The print editor blocked unexpected navigation."));
    }

    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
            _failure.TrySetResult(new InvalidDataException("The packaged print editor could not be loaded."));
    }

    private void OnNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        _failure.TrySetResult(new InvalidDataException("The print editor blocked a new window."));
    }

    private void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess()) ProcessMessage(e.Body);
        else Dispatcher.UIThread.Post(() => ProcessMessage(e.Body));
    }

    private void ProcessMessage(string? body)
    {
        try
        {
            if (!_trusted || string.IsNullOrEmpty(body) || body.Length > EditorProtocol.MaxMessageCharacters)
                throw new InvalidDataException("The print editor sent an invalid message.");
            var envelope = JsonSerializer.Deserialize<EditorEnvelope>(body, ProtocolJson);
            if (envelope?.Version != EditorProtocol.CurrentVersion)
                throw new InvalidDataException("The print editor sent an incompatible message.");
            switch (envelope.Type)
            {
                case EditorMessageTypes.Ready:
                    _ready.TrySetResult();
                    break;
                case EditorMessageTypes.PrintPageReady:
                    if (_pageReady is null ||
                        !Guid.TryParse(envelope.Payload?["pageId"]?.GetValue<string>(), out var pageId) || pageId != _pageId)
                        throw new InvalidDataException("The print editor completed an unexpected page.");
                    _pageReady.TrySetResult();
                    break;
                case EditorMessageTypes.Error:
                    throw new InvalidDataException(envelope.Payload?["message"]?.GetValue<string>()
                        ?? "The editor could not render the print document.");
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or InvalidOperationException)
        {
            _failure.TrySetResult(exception);
        }
    }

    public void Dispose()
    {
        _view.NavigationStarted -= OnNavigationStarted;
        _view.NavigationCompleted -= OnNavigationCompleted;
        _view.NewWindowRequested -= OnNewWindowRequested;
        _view.WebMessageReceived -= OnWebMessageReceived;
        _surface.Close();
    }
}
