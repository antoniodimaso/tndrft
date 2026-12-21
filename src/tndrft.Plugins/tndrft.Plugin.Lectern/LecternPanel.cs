using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using tndrft.Plugin.SDK;
using tndrft.Plugin.UI.Contracts;

namespace tndrft.Plugin.Lectern;

internal sealed class LecternPanel :
    UserControl,
    IDisposable,
    IPluginPanelReparentingAware,
    IPluginPanelVisibilityAware,
    IPluginThemeParticipant
{
    private const int ChunkSize = 128 * 1024;
    private static readonly JsonSerializerOptions ViewerJson = new(JsonSerializerDefaults.Web);
    private readonly PluginContext _context;
    private readonly NativeWebView _viewer = new();
    private readonly TextBlock _status = new()
    {
        TextWrapping = TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
    };
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly SemaphoreSlim _stateSaveGate = new(1, 1);
    private TaskCompletionSource<bool> _viewerReady = CreateViewerReadySource();
    private Task? _stageTask;
    private string? _bundleDirectory;
    private bool _adapterReady;
    private bool _navigationStarted;
    private bool _initializationCompleted;
    private int _documentReloadVersion;
    private int _restoreAfterRecreateScheduled;
    private int _reparentingDepth;
    private Guid? _activeDocumentId;
    private Guid? _activeAssetId;
    private string? _activeFileName;
    private string? _activeLoadId;
    private PluginPayload? _activeExtensionData;
    private PendingViewerState? _pendingViewerState;
    private PendingViewerState? _latestViewerState;
    private Task _stateCaptureTask = Task.CompletedTask;
    private int _stateWriterRunning;
    private bool _disposed;
    private PluginThemePalette? _theme;

    public LecternPanel(PluginContext context)
    {
        _context = context;
        _viewer.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        _viewer.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
        _viewer.AdapterCreated += OnAdapterCreated;
        _viewer.AdapterDestroyed += OnAdapterDestroyed;
        _viewer.NavigationCompleted += OnNavigationCompleted;
        _viewer.WebMessageReceived += OnWebMessageReceived;
        _context.Documents.Changed += OnDocumentChanged;
        SemanticTheme.BindRequired(
            _status, TextBlock.FontSizeProperty, PluginSemanticResources.BodyFontSize);

        var header = new Border
        {
            Child = _status
        };
        SemanticTheme.BindRequired(
            header, Border.PaddingProperty, PluginSemanticResources.ToolbarButtonPadding);
        SemanticTheme.BindRequired(
            header, Border.MinHeightProperty, PluginSemanticResources.CompactControlHeight);

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        layout.Children.Add(header);
        var divider = new PanelDivider();
        Grid.SetRow(divider, 1);
        layout.Children.Add(divider);
        Grid.SetRow(_viewer, 2);
        layout.Children.Add(_viewer);
        Content = layout;

        _status.Text = context.PackageAssets?.Exists("bundle/lectern.html") == true
            ? "Preparing Lectern viewer…"
            : "The Lectern viewer bundle is missing from this plugin package.";
        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            await ReloadCurrentDocumentAsync(
                Volatile.Read(ref _documentReloadVersion),
                clearWhenMissing: false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "initialize Lectern viewer");
            _status.Text = $"Lectern could not initialize: {exception.Message}";
        }
        finally
        {
            _initializationCompleted = true;
        }
    }

    internal async Task OpenPdfAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var path = await _context.Interactions.PickFileAsync(
                new PluginFilePickerRequest("Open PDF", [new PluginFileFilter("PDF", [".pdf"])]),
                cancellationToken);
            if (string.IsNullOrWhiteSpace(path)) return;

            var imported = await _context.Assets.ImportAsync(
                new PluginAssetImportRequest(path),
                _context.ShutdownToken);
            if (!imported.Succeeded || imported.Value == Guid.Empty)
            {
                _status.Text = imported.Error ?? "The PDF could not be imported.";
                return;
            }

            var assetId = imported.Value;
            var fileName = Path.GetFileName(path);
            var state = new LecternState(assetId, fileName);
            var snapshot = await _context.Documents.GetSnapshotAsync(cancellationToken);
            var saved = await _context.Documents.ExecuteAsync(
                new UpsertPluginStateRequest(
                    LecternStateCodec.TypeId,
                    LecternStateCodec.SchemaVersion,
                    LecternStateCodec.Encode(state),
                    [assetId],
                    snapshot.Revision),
                _context.ShutdownToken);
            if (!saved.Succeeded)
            {
                _status.Text = saved.Error ?? "The Lectern state could not be saved.";
                return;
            }

            await LoadPdfAsync(assetId, fileName, 1, 0, 100, null, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "open PDF in Lectern");
            _status.Text = $"Lectern could not open the PDF: {exception.Message}";
        }
    }

    private async Task LoadPdfAsync(
        Guid assetId,
        string fileName,
        int pageNumber,
        double pageOffsetRatio,
        double zoomPercent,
        PluginPayload? extensionData,
        CancellationToken cancellationToken)
    {
        await _loadGate.WaitAsync(cancellationToken);
        try
        {
            await EnsureViewerReadyAsync(cancellationToken);
            var snapshot = await _context.Documents.GetSnapshotAsync(cancellationToken);
            await using var stream = await _context.Assets.OpenReadAsync(assetId, cancellationToken)
                ?? throw new InvalidOperationException("The imported PDF could not be read.");

            var loadId = Guid.NewGuid().ToString("D");
            _activeDocumentId = snapshot.DocumentId;
            _activeAssetId = assetId;
            _activeFileName = fileName;
            _activeLoadId = loadId;
            _activeExtensionData = extensionData;
            var options = JsonSerializer.Serialize(new
            {
                loadId,
                fileName,
                pageNumber,
                pageOffsetRatio,
                zoomPercent
            });
            await _viewer.InvokeScript($"window.lecternHost.beginLoad({options});");

            var buffer = new byte[ChunkSize];
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
            {
                var base64 = Convert.ToBase64String(buffer, 0, read);
                var encoded = JsonSerializer.Serialize(base64);
                await _viewer.InvokeScript($"window.lecternHost.appendChunk({encoded});");
            }

            await _viewer.InvokeScript("window.lecternHost.commitLoad();");
            _status.Text = $"Showing {fileName}";
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private async Task EnsureViewerReadyAsync(CancellationToken cancellationToken)
    {
        _stageTask ??= StageBundleAsync(cancellationToken);
        await _stageTask;
        while (true)
        {
            var ready = _viewerReady;
            try
            {
                await ready.Task.WaitAsync(cancellationToken);
                return;
            }
            catch (InvalidOperationException) when (
                !_disposed && !ReferenceEquals(ready, _viewerReady))
            {
                // The native adapter was replaced while the panel was being reparented.
                // Wait for the new adapter's navigation cycle instead of keeping the
                // panel attached to the completed cycle of the old adapter.
            }
        }
    }

    private async Task StageBundleAsync(CancellationToken cancellationToken)
    {
        var packageAssets = _context.PackageAssets
            ?? throw new InvalidOperationException("The Lectern package assets are unavailable.");
        var files = packageAssets.EnumerateFiles("bundle");
        if (files.Count == 0)
            throw new InvalidOperationException("The Lectern viewer bundle is missing from the plugin package.");

        var directory = Path.Combine(
            Path.GetTempPath(),
            "tndrft-lectern",
            _context.PluginId,
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            foreach (var packagePath in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                const string prefix = "bundle/";
                if (!packagePath.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var relativePath = packagePath[prefix.Length..].Replace('/', Path.DirectorySeparatorChar);
                var target = Path.GetFullPath(Path.Combine(directory, relativePath));
                var root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The Lectern package contains an invalid asset path.");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await using var source = await packageAssets.OpenReadAsync(packagePath, cancellationToken)
                    ?? throw new InvalidDataException($"Lectern asset '{packagePath}' could not be read.");
                await using var destination = new FileStream(
                    target,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.Read,
                    64 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                await source.CopyToAsync(destination, cancellationToken);
            }

            _bundleDirectory = directory;
            NavigateViewerIfReady();
        }
        catch (Exception operationFailure) when (!IsFatal(operationFailure))
        {
            TemporaryArtifactCleanup.RunAfterSetupFailure(
                operationFailure,
                () => DeleteDirectoryArtifact(directory));
            throw;
        }
    }

    private void OnAdapterCreated(object? sender, EventArgs e)
    {
        _adapterReady = true;
        NavigateViewerIfReady();
    }

    private void OnAdapterDestroyed(object? sender, EventArgs e)
    {
        if (_disposed) return;

        _adapterReady = false;
        _navigationStarted = false;
        var previousReady = _viewerReady;
        _viewerReady = CreateViewerReadySource();
        previousReady.TrySetException(new InvalidOperationException(
            "The Lectern WebView adapter was recreated."));
    }

    private void NavigateViewerIfReady()
    {
        if (!_adapterReady || _bundleDirectory is null || _navigationStarted || _disposed) return;
        var htmlPath = Path.Combine(_bundleDirectory, "lectern.html");
        if (!File.Exists(htmlPath))
        {
            _viewerReady.TrySetException(new InvalidDataException("The Lectern HTML bundle is missing."));
            return;
        }
        _navigationStarted = true;
        _viewer.Navigate(new Uri(Path.GetFullPath(htmlPath), UriKind.Absolute));
    }

    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (e.IsSuccess)
        {
            _viewerReady.TrySetResult(true);
            _status.Text = "Lectern viewer ready.";
            if (_theme is not null) _ = ApplyThemeSafelyAsync();
            if (_initializationCompleted &&
                Interlocked.Exchange(ref _restoreAfterRecreateScheduled, 1) == 0)
            {
                _ = RestorePdfAfterAdapterRecreateAsync();
            }
        }
        else
        {
            _viewerReady.TrySetException(new InvalidOperationException("The Lectern viewer failed to load."));
        }
    }

    public void SetTheme(PluginThemePalette palette)
    {
        _theme = palette ?? throw new ArgumentNullException(nameof(palette));
        if (_viewerReady.Task.IsCompletedSuccessfully) _ = ApplyThemeSafelyAsync();
    }

    private async Task ApplyThemeSafelyAsync()
    {
        try
        {
            await ApplyThemeAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "apply Lectern viewer theme");
            _status.Text = $"Lectern could not apply its theme: {exception.Message}";
        }
    }

    private async Task ApplyThemeAsync()
    {
        var colors = _theme?.Colors ?? throw new InvalidOperationException("The Lectern theme is unavailable.");
        var payload = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["workspace"] = colors[PluginThemeSlots.Background],
            ["page"] = colors[PluginThemeSlots.Background],
            ["ink"] = colors[PluginThemeSlots.Text],
            ["muted"] = colors[PluginThemeSlots.MutedText],
            ["surface"] = colors[PluginThemeSlots.Surface],
            ["border"] = colors[PluginThemeSlots.ControlOutline],
            ["selection"] = colors[PluginThemeSlots.Accent],
            ["selectionText"] = colors[PluginThemeSlots.AccentText]
        };
        var json = JsonSerializer.Serialize(payload, ViewerJson);
        await _viewer.InvokeScript($"window.lecternHost.setTheme({json});");
    }

    private void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
    {
        if (_disposed || string.IsNullOrWhiteSpace(e.Body) || e.Body.Length > 16 * 1024) return;
        try
        {
            var message = JsonSerializer.Deserialize<ViewerStateMessage>(e.Body, ViewerJson);
            if (message is null
                || !string.Equals(message.Type, "state", StringComparison.Ordinal)
                || !string.Equals(message.LoadId, _activeLoadId, StringComparison.Ordinal)
                || _activeDocumentId is not { } documentId
                || _activeAssetId is not { } assetId
                || string.IsNullOrWhiteSpace(_activeFileName)
                || message.PageNumber < 1
                || !double.IsFinite(message.PageOffsetRatio)
                || message.PageOffsetRatio is < 0 or > 1
                || !double.IsFinite(message.ZoomPercent)
                || message.ZoomPercent is < 25 or > 200)
            {
                return;
            }

            var pending = new PendingViewerState(documentId, new LecternState(
                assetId,
                _activeFileName,
                message.PageNumber,
                message.PageOffsetRatio,
                message.ZoomPercent,
                _activeExtensionData));
            Volatile.Write(ref _latestViewerState, pending);
            Interlocked.Exchange(ref _pendingViewerState, pending);
            StartStateWriter();
        }
        catch (JsonException exception)
        {
            _context.Logger.LogError(exception, "read Lectern viewer state");
        }
    }

    private void StartStateWriter()
    {
        if (Interlocked.CompareExchange(ref _stateWriterRunning, 1, 0) == 0)
        {
            _ = PersistViewerStateLoopAsync();
        }
    }

    private async Task PersistViewerStateLoopAsync()
    {
        await _stateSaveGate.WaitAsync(_context.ShutdownToken);
        try
        {
            while (!_disposed && Interlocked.Exchange(ref _pendingViewerState, null) is { } pending)
            {
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
                    if (snapshot.DocumentId != pending.DocumentId) break;
                    var state = pending.State;
                    var saved = await _context.Documents.ExecuteAsync(
                        new UpsertPluginStateRequest(
                            LecternStateCodec.TypeId,
                            LecternStateCodec.SchemaVersion,
                            LecternStateCodec.Encode(state),
                            state.PdfAssetId is { } assetId ? [assetId] : [],
                            snapshot.Revision),
                        _context.ShutdownToken);
                    if (saved.Succeeded) break;
                    if (attempt == 2)
                        _context.Logger.Warn(saved.Error ?? "Lectern viewer state could not be saved.");
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "persist Lectern viewer state");
        }
        finally
        {
            _stateSaveGate.Release();
            Interlocked.Exchange(ref _stateWriterRunning, 0);
            if (!_disposed && Volatile.Read(ref _pendingViewerState) is not null) StartStateWriter();
        }
    }

    private void OnDocumentChanged(object? sender, PluginDocumentChangedEventArgs e)
    {
        if (!e.Changes.AffectsEntireDocument || _disposed) return;
        var reloadVersion = Interlocked.Increment(ref _documentReloadVersion);
        _ = ReloadCurrentDocumentAsync(reloadVersion, clearWhenMissing: true);
    }

    private async Task ReloadCurrentDocumentAsync(int reloadVersion, bool clearWhenMissing)
    {
        try
        {
            await EnsureViewerReadyAsync(_context.ShutdownToken);
            var state = await ReadStateAsync(_context.ShutdownToken);
            if (reloadVersion != Volatile.Read(ref _documentReloadVersion) || _disposed) return;

            if (state?.PdfAssetId is not { } assetId)
            {
                if (clearWhenMissing)
                {
                    await _viewer.InvokeScript("window.lecternHost.clear();");
                    _status.Text = "No PDF is open in this document.";
                }
                return;
            }

            if (await _context.Assets.FindAsync(assetId, _context.ShutdownToken) is null)
            {
                await _viewer.InvokeScript("window.lecternHost.clear();");
                _status.Text = "The previously opened PDF is no longer available.";
                return;
            }

            if (reloadVersion != Volatile.Read(ref _documentReloadVersion) || _disposed) return;
            await LoadPdfAsync(
                assetId,
                state.PdfFileName ?? "PDF document",
                state.PageNumber,
                state.PageOffsetRatio,
                state.ZoomPercent,
                state.ExtensionData,
                _context.ShutdownToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "reload Lectern after document change");
            _status.Text = $"Lectern could not reload the document PDF: {exception.Message}";
        }
    }

    private async Task RestorePdfAfterAdapterRecreateAsync()
    {
        try
        {
            var state = await ReadStateAsync(_context.ShutdownToken);
            if (state?.PdfAssetId is not { } assetId) return;
            if (await _context.Assets.FindAsync(assetId, _context.ShutdownToken) is null) return;

            await LoadPdfAsync(
                assetId,
                state.PdfFileName ?? "PDF document",
                state.PageNumber,
                state.PageOffsetRatio,
                state.ZoomPercent,
                state.ExtensionData,
                _context.ShutdownToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "restore Lectern viewer after adapter recreation");
            _status.Text = $"Lectern could not restore the PDF: {exception.Message}";
        }
        finally
        {
            Interlocked.Exchange(ref _restoreAfterRecreateScheduled, 0);
        }
    }

    public IDisposable BeginReparenting()
    {
        Interlocked.Increment(ref _reparentingDepth);
        var nativeScope = _viewer.BeginReparenting(true);
        return new ReparentingScope(this, nativeScope);
    }

    public void OnPanelHiding()
    {
        if (_disposed || !_adapterReady) return;
        _stateCaptureTask = CaptureViewerStateAsync();
    }

    public void OnPanelShown()
    {
        if (_disposed) return;
        Dispatcher.UIThread.Post(
            () => _ = RefreshVisibleViewerAsync(),
            DispatcherPriority.Loaded);
    }

    private async Task RefreshVisibleViewerAsync()
    {
        if (_disposed || !_adapterReady || Volatile.Read(ref _reparentingDepth) != 0) return;
        try
        {
            await _stateCaptureTask;
            RestartViewerNavigation();
            await EnsureViewerReadyAsync(_context.ShutdownToken);
            await _viewer.InvokeScript("window.lecternHost.refreshLayout();");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "refresh Lectern after panel show");
        }
    }

    private async Task CaptureViewerStateAsync()
    {
        try
        {
            await _viewer.InvokeScript("window.lecternHost.requestState();");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "capture Lectern state before hiding");
        }
    }

    private void RestartViewerNavigation()
    {
        if (!_adapterReady || _bundleDirectory is null || _disposed) return;
        var previousReady = _viewerReady;
        _viewerReady = CreateViewerReadySource();
        _navigationStarted = false;
        previousReady.TrySetException(new InvalidOperationException(
            "The Lectern viewer is reloading after becoming visible."));
        NavigateViewerIfReady();
    }

    private async Task<LecternState?> ReadStateAsync(CancellationToken cancellationToken)
    {
        var snapshot = await _context.Documents.GetSnapshotAsync(cancellationToken);
        var latest = Volatile.Read(ref _latestViewerState);
        if (latest?.DocumentId == snapshot.DocumentId) return latest.State;
        var state = snapshot.States.FirstOrDefault(item =>
            item.PluginId == _context.PluginId && item.TypeId == LecternStateCodec.TypeId);
        if (state is null) return null;
        try
        {
            return LecternStateCodec.Decode(state.Payload);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException)
        {
            _context.Logger.LogError(exception, "read Lectern document state");
            return null;
        }
    }

    private static void DeleteDirectoryArtifact(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }

    private static bool IsFatal(Exception exception)
        => exception is OutOfMemoryException or StackOverflowException or AccessViolationException;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _adapterReady = false;
        _viewer.AdapterCreated -= OnAdapterCreated;
        _viewer.AdapterDestroyed -= OnAdapterDestroyed;
        _viewer.NavigationCompleted -= OnNavigationCompleted;
        _viewer.WebMessageReceived -= OnWebMessageReceived;
        _context.Documents.Changed -= OnDocumentChanged;
        _viewerReady.TrySetCanceled();
        _loadGate.Dispose();
        if (_bundleDirectory is not null)
        {
            TemporaryArtifactCleanup.RunDuringDispose(
                () => DeleteDirectoryArtifact(_bundleDirectory),
                exception => _context.Logger.LogError(exception, "clean temporary Lectern viewer assets"));
        }
    }

    private static TaskCompletionSource<bool> CreateViewerReadySource()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed record ViewerStateMessage(
        string? Type,
        string? LoadId,
        int PageNumber,
        double PageOffsetRatio,
        double ZoomPercent);

    private sealed record PendingViewerState(Guid DocumentId, LecternState State);

    private sealed class ReparentingScope(LecternPanel owner, IDisposable nativeScope) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try
            {
                nativeScope.Dispose();
            }
            finally
            {
                Interlocked.Decrement(ref owner._reparentingDepth);
            }
        }
    }
}
