using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Lectern;

internal sealed class LecternPanel :
    UserControl,
    IDisposable,
    IPluginPanelHeaderActionProvider,
    IPluginPanelReparentingAware,
    IPluginPanelVisibilityAware
{
    private const int ChunkSize = 128 * 1024;
    private readonly PluginContext _context;
    private readonly NativeWebView _viewer = new();
    private readonly TextBlock _status = new()
    {
        FontSize = 12,
        TextWrapping = TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
    };
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private TaskCompletionSource<bool> _viewerReady = CreateViewerReadySource();
    private Task? _stageTask;
    private string? _bundleDirectory;
    private bool _adapterReady;
    private bool _navigationStarted;
    private bool _initializationCompleted;
    private int _documentReloadVersion;
    private int _restoreAfterRecreateScheduled;
    private int _reparentingDepth;
    private bool _disposed;

    public LecternPanel(PluginContext context)
    {
        _context = context;
        _viewer.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        _viewer.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
        _viewer.AdapterCreated += OnAdapterCreated;
        _viewer.AdapterDestroyed += OnAdapterDestroyed;
        _viewer.NavigationCompleted += OnNavigationCompleted;
        _context.Documents.Changed += OnDocumentChanged;

        var header = new Border
        {
            Padding = new Thickness(6, 2),
            MinHeight = 22,
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = _status
        };

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        layout.Children.Add(header);
        Grid.SetRow(_viewer, 1);
        layout.Children.Add(_viewer);
        Content = layout;

        _status.Text = context.PackageAssets?.Exists("bundle/lectern.html") == true
            ? "Preparing Lectern viewer…"
            : "The Lectern viewer bundle is missing from this plugin package.";
        _ = InitializeAsync();
    }

    public Control CreateHeaderAction()
    {
        var open = new Button
        {
            Content = new TextBlock
            {
                Text = "Open PDF…",
                FontSize = 12,
                Foreground = Brushes.DodgerBlue,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            },
            Padding = new Thickness(4, 0),
            MinHeight = 20,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0)
        };
        open.Click += OnOpenClick;
        ToolTip.SetTip(open, "Open PDF");
        return open;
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

    private async void OnOpenClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        try
        {
            var path = await _context.Interactions.PickFileAsync(
                new PluginFilePickerRequest("Open PDF", [new PluginFileFilter("PDF", [".pdf"])]),
                _context.ShutdownToken);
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
            var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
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

            await LoadPdfAsync(assetId, fileName, 1, 0, 100, _context.ShutdownToken);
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
        CancellationToken cancellationToken)
    {
        await _loadGate.WaitAsync(cancellationToken);
        try
        {
            await EnsureViewerReadyAsync(cancellationToken);
            await using var stream = await _context.Assets.OpenReadAsync(assetId, cancellationToken)
                ?? throw new InvalidOperationException("The imported PDF could not be read.");

            var options = JsonSerializer.Serialize(new
            {
                loadId = Guid.NewGuid().ToString("D"),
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
            "merd-lectern",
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
        catch
        {
            TryDeleteDirectory(directory);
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
        // The reparenting scope preserves the native WebView while the host parks the panel.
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
            RestartViewerNavigation();
            await EnsureViewerReadyAsync(_context.ShutdownToken);
            await _viewer.InvokeScript("window.lecternHost.refreshLayout();");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "refresh Lectern after panel show");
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

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Temporary viewer files are best-effort cleanup only.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _adapterReady = false;
        _viewer.AdapterCreated -= OnAdapterCreated;
        _viewer.AdapterDestroyed -= OnAdapterDestroyed;
        _viewer.NavigationCompleted -= OnNavigationCompleted;
        _context.Documents.Changed -= OnDocumentChanged;
        _viewerReady.TrySetCanceled();
        _loadGate.Dispose();
        if (_bundleDirectory is not null) TryDeleteDirectory(_bundleDirectory);
    }

    private static TaskCompletionSource<bool> CreateViewerReadySource()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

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
