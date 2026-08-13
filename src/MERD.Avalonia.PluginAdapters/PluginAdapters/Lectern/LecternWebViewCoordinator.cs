
using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Application.Services;
using MERD.Domain.Assets;
using MERD.Domain.Documents;
using MERD.Domain.Validation;
using MERD.Extensibility.Contracts;
using MERD.UI.Contracts;

namespace MERD.Avalonia.PluginAdapters.Lectern;

public sealed partial class LecternView
{
    private void OnWebViewLoaded(object? sender, RoutedEventArgs e)
        => EnsureViewerStarted();

    private void EnsureViewerStarted()
    {
        if (_disposed || _viewerStarted)
        {
            return;
        }

        _navigationCompleted = false;
        _navigationCompletion = CreateNavigationCompletion();
        _viewerStarted = true;
        LecternWebView.Source = _viewerUri;
    }

    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            _viewerStarted = false;
            _navigationCompleted = false;
            _viewerStartupError = "The embedded Lectern viewer could not be loaded.";
            var exception = new InvalidOperationException(_viewerStartupError);
            _navigationCompletion.TrySetException(exception);
            _errors.Report(exception, "load Lectern");
            return;
        }

        _trustedNavigation = LecternWebView.Source is { } source && IsViewerUri(source);
        _navigationCompleted = true;
        _navigationCompletion.TrySetResult(true);

        // Ask for the ready handshake only after native navigation has completed.
        // The page also retries on its side, so neither bridge nor module timing can
        // silently leave Lectern in an uninitialized state.
        _tasks.Run(RequestLecternReadyAsync(), "initialize Lectern bridge");
    }

    private Task RequestLecternReadyAsync()
        => InvokeScriptAsync(
            """
            (() => {
              if (window.lecternHost && typeof window.lecternHost.announceReady === 'function') {
                window.lecternHost.announceReady();
                return;
              }
              if (window.__lecternFatalMessage && typeof window.invokeCSharpAction === 'function') {
                window.invokeCSharpAction(JSON.stringify({
                  type: 'boot-error',
                  message: String(window.__lecternFatalMessage)
                }));
              }
            })();
            """);

    private async Task EnsureLecternReadyAsync(CancellationToken cancellationToken)
    {
        EnsureViewerStarted();
        Interlocked.Increment(ref _loadsWaitingForReady);
        try
        {
            for (var attempt = 0; attempt < ViewerReadyAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_ready)
                {
                    return;
                }
                if (!string.IsNullOrWhiteSpace(_viewerStartupError))
                {
                    throw new InvalidOperationException(_viewerStartupError);
                }

                if (attempt % 10 == 0)
                {
                    try
                    {
                        await RequestLecternReadyAsync();
                    }
                    catch (Exception exception) when (exception is not OutOfMemoryException
                        and not StackOverflowException and not AccessViolationException)
                    {
                        // Navigation or bridge injection may still be completing. Retry below.
                    }
                }
                await Task.Delay(ViewerReadyRetryDelay, cancellationToken);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _loadsWaitingForReady);

        }

        throw new InvalidOperationException(
            "Lectern did not initialize its PDF viewer. The viewer startup error was written to the MERD diagnostic log.");
    }

    private void MarkLecternReady()
    {
        if (_disposed)
        {
            return;
        }

        var firstReady = !_ready;
        _ready = true;
        _viewerStartupError = null;
        if (_pendingTheme is not null)
        {
            _tasks.Run(SendThemeAsync(_pendingTheme), "apply Lectern theme");
        }
        if (firstReady && Volatile.Read(ref _loadsWaitingForReady) == 0)
        {
            _tasks.Run(LoadPdfAsync(CurrentState()), "restore Lectern PDF");
        }
    }

    private void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
    {
        if (!_trustedNavigation)
        {
            _errors.Report(
                new InvalidDataException("A message from an untrusted Lectern navigation was rejected."),
                "process Lectern message",
                notifyUser: false);
            return;
        }
        if (string.IsNullOrWhiteSpace(e.Body) || e.Body.Length > 1024 * 1024)
        {
            _errors.Report(
                new InvalidDataException("Lectern sent an empty or oversized message."),
                "process Lectern message",
                notifyUser: false);
            return;
        }
        if (Dispatcher.UIThread.CheckAccess()) ProcessMessage(e.Body);
        else Dispatcher.UIThread.Post(() => ProcessMessage(e.Body));
    }

    private void ProcessMessage(string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException("Lectern sent a non-object message.");
            }
            var type = root.TryGetProperty("type", out var typeElement) ? typeElement.GetString() : null;
            switch (type)
            {
                case "ready":
                    MarkLecternReady();
                    break;

                case "loading":
                    PageStatusText.Text = "Loading...";
                    break;

                case "state":
                    ApplyViewerState(root);
                    break;

                case "loaded":
                    ApplyViewerState(root);
                    CompleteViewerLoad(root, null);
                    break;

                case "boot-error":
                    {
                        var message = ReadMessage(root, "Lectern could not initialize its PDF viewer.");
                        _viewerStartupError = message;
                        var exception = new InvalidOperationException(message);
                        if (!CompleteViewerLoad(root, exception))
                        {
                            _errors.Report(exception, "initialize Lectern");
                        }
                        break;
                    }

                case "error":
                    {
                        _loadedAssetId = null;
                        _pageCount = 0;
                        PageStatusText.Text = "PDF error";
                        var message = ReadMessage(root, "PDF.js could not open the selected document.");
                        var exception = new InvalidOperationException(message);
                        if (!CompleteViewerLoad(root, exception))
                        {
                            _errors.Report(exception, "render a PDF in Lectern");
                        }
                        break;
                    }

                default:
                    throw new InvalidDataException($"Lectern sent an unsupported message type '{type ?? "<missing>"}'.");
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            _errors.Report(exception, "process Lectern message", notifyUser: false);
        }
    }


    private static string ReadMessage(JsonElement root, string fallback)
        => root.TryGetProperty("message", out var messageElement)
            ? messageElement.GetString() ?? fallback
            : fallback;

    private bool CompleteViewerLoad(JsonElement root, Exception? exception)
    {
        var loadId = root.TryGetProperty("loadId", out var loadIdElement)
            ? loadIdElement.GetString()
            : null;
        if (_viewerLoadCompletion is null || _activeLoadId is null)
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(loadId) && !string.Equals(loadId, _activeLoadId, StringComparison.Ordinal))
        {
            // A superseded JavaScript load may finish after a newer request. Ignore it.
            return true;
        }

        if (exception is null)
        {
            _viewerLoadCompletion.TrySetResult(true);
        }
        else
        {
            _viewerLoadCompletion.TrySetException(exception);
        }
        return true;
    }

    private void ApplyViewerState(JsonElement root)
    {
        if (root.TryGetProperty("pageCount", out var pageCountElement) && pageCountElement.TryGetInt32(out var pageCount))
        {
            _pageCount = Math.Max(0, pageCount);
        }

        var state = CurrentState();
        var changed = false;
        if (root.TryGetProperty("pageNumber", out var pageElement) && pageElement.TryGetInt32(out var pageNumber))
        {
            pageNumber = Math.Max(1, pageNumber);
            if (state.PageNumber != pageNumber)
            {

                state.PageNumber = pageNumber;
                changed = true;
            }
        }
        if (root.TryGetProperty("pageOffsetRatio", out var offsetElement) && offsetElement.TryGetDouble(out var offset))
        {
            offset = Math.Clamp(offset, 0, 1);
            if (Math.Abs(state.PageOffsetRatio - offset) > 0.002)
            {
                state.PageOffsetRatio = offset;
                changed = true;
            }
        }
        if (root.TryGetProperty("zoomPercent", out var zoomElement) && zoomElement.TryGetDouble(out var zoom))
        {
            zoom = ClosestZoom(zoom);
            if (Math.Abs(state.ZoomPercent - zoom) > 0.1)
            {
                state.ZoomPercent = zoom;
                changed = true;
            }
            SetZoomSelection(zoom);
        }

        UpdatePageStatus(state.PageNumber);
        if (changed)
        {
            PersistState();
        }
        _stateSnapshotCompletion?.TrySetResult(true);
    }

    private async Task LoadPdfAsync(LecternViewState state, ProjectAsset? preparedAsset = null)
    {
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = new CancellationTokenSource();
        var cancellationToken = _loadCancellation.Token;

        await EnsureLecternReadyAsync(cancellationToken);

        var asset = preparedAsset ?? (state.PdfAssetId is { } assetId ? _document.FindAsset(assetId) : null);
        if (asset is null)
        {
            _loadedAssetId = null;
            _pageCount = 0;
            UpdateChrome(state);
            await InvokeScriptAsync("window.lecternHost && window.lecternHost.clear();", cancellationToken);
            return;
        }

        if (asset.Length <= 0 || asset.Length > DomainRules.MaxAssetBytes)
        {
            throw new InvalidDataException("Lectern supports PDF files between 1 byte and 100 MiB.");
        }

        state.PdfAssetId = asset.Id;
        state.PdfFileName = string.IsNullOrWhiteSpace(state.PdfFileName) ? asset.FileName : state.PdfFileName;
        UpdateChrome(state);
        PageStatusText.Text = "Loading...";

        var loadId = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _viewerLoadCompletion?.TrySetCanceled();
        _viewerLoadCompletion = completion;
        _activeLoadId = loadId;

        try
        {
            var options = JsonSerializer.Serialize(new
            {
                loadId,
                fileName = state.PdfFileName,
                pageNumber = Math.Max(1, state.PageNumber),
                pageOffsetRatio = Math.Clamp(state.PageOffsetRatio, 0, 1),
                zoomPercent = ClosestZoom(state.ZoomPercent)
            }, JsonOptions);
            await InvokeScriptAsync(
                $"if (!window.lecternHost) throw new Error('Lectern host is unavailable.'); window.lecternHost.beginLoad({options});",
                cancellationToken);

            await using var assetStream = await asset.Content.OpenReadAsync(cancellationToken);
            var buffer = new byte[TransferChunkBytes];
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var count = await assetStream.ReadAsync(buffer, cancellationToken);
                if (count == 0) break;
                var base64 = Convert.ToBase64String(buffer, 0, count);
                var encoded = JsonSerializer.Serialize(base64, JsonOptions);
                await InvokeScriptAsync($"window.lecternHost.appendChunk({encoded});", cancellationToken);
            }
            await InvokeScriptAsync("window.lecternHost.commitLoad();", cancellationToken);
            await completion.Task.WaitAsync(ViewerLoadTimeout, cancellationToken);
            _loadedAssetId = asset.Id;
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException(
                "Lectern transferred the PDF but PDF.js did not confirm that its pages were rendered.",
                exception);
        }
        finally
        {
            if (ReferenceEquals(_viewerLoadCompletion, completion))
            {
                _viewerLoadCompletion = null;
                _activeLoadId = null;
            }
        }
    }

}
