using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using MERD.Application.Abstractions;
using MERD.UI.Contracts;

namespace MERD.Avalonia.PluginAdapters.Lectern;

/// <summary>Owns Lectern WebView navigation trust, startup, and serialized script execution.</summary>
internal sealed class LecternWebViewLifecycleCoordinator : IDisposable
{
    private readonly NativeWebView _webView;
    private readonly Uri _viewerUri;
    private readonly IErrorHandler _errors;
    private readonly SemaphoreSlim _scriptLock = new(1, 1);
    private TaskCompletionSource<bool> _navigationCompletion = CreateNavigationCompletion();
    private bool _disposed;

    public LecternWebViewLifecycleCoordinator(NativeWebView webView, Uri viewerUri, IErrorHandler errors)
    {
        _webView = webView;
        _viewerUri = viewerUri;
        _errors = errors;
        _webView.NavigationCompleted += OnNavigationCompleted;
        _webView.NavigationStarted += OnNavigationStarted;
        _webView.NewWindowRequested += OnNewWindowRequested;
        _webView.Loaded += OnWebViewLoaded;
    }

    public bool IsTrustedNavigation { get; private set; }
    public bool IsNavigationCompleted { get; private set; }
    public bool ViewerStarted { get; private set; }
    public string? StartupError { get; private set; }
    public Task NavigationTask => _navigationCompletion.Task;

    public event EventHandler? NavigationReady;
    public event EventHandler? NavigationReplaced;

    public void EnsureViewerStarted()
    {
        if (_disposed || ViewerStarted) return;

        IsNavigationCompleted = false;
        _navigationCompletion = CreateNavigationCompletion();
        ViewerStarted = true;
        _webView.Source = _viewerUri;
    }

    public bool IsViewerUri(Uri candidate)
        => Uri.Compare(
            candidate,
            _viewerUri,
            UriComponents.AbsoluteUri,
            UriFormat.SafeUnescaped,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) == 0;

    public async Task InvokeScriptAsync(string script, CancellationToken cancellationToken = default)
    {
        EnsureViewerStarted();
        var navigation = _navigationCompletion;
        await navigation.Task.WaitAsync(cancellationToken);

        await _scriptLock.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsNavigationCompleted || !ReferenceEquals(navigation, _navigationCompletion))
            {
                throw new OperationCanceledException("Lectern navigation changed before the script could run.", cancellationToken);
            }
            await _webView.InvokeScript(script);
        }
        finally
        {
            _scriptLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _webView.NavigationCompleted -= OnNavigationCompleted;
        _webView.NavigationStarted -= OnNavigationStarted;
        _webView.NewWindowRequested -= OnNewWindowRequested;
        _webView.Loaded -= OnWebViewLoaded;
        _navigationCompletion.TrySetCanceled();
        _scriptLock.Dispose();
        NavigationReady = null;
        NavigationReplaced = null;
    }

    private void OnWebViewLoaded(object? sender, RoutedEventArgs e)
        => EnsureViewerStarted();

    private void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        IsTrustedNavigation = false;
        var request = e.Request;
        if (request is null || !IsViewerUri(request))
        {
            e.Cancel = true;
            if (request is not null && IsExternal(request)) OpenExternal(request);
            else
            {
                _errors.Report(
                    new InvalidOperationException("Lectern blocked navigation outside its packaged viewer."),
                    "validate Lectern navigation",
                    notifyUser: false);
            }
            return;
        }

        IsTrustedNavigation = true;
        if (IsNavigationCompleted)
        {
            NavigationReplaced?.Invoke(this, EventArgs.Empty);
        }
        IsNavigationCompleted = false;
        if (_navigationCompletion.Task.IsCompleted)
        {
            _navigationCompletion = CreateNavigationCompletion();
        }
        StartupError = null;
    }

    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess)
        {
            ViewerStarted = false;
            IsNavigationCompleted = false;
            StartupError = "The embedded Lectern viewer could not be loaded.";
            var exception = new InvalidOperationException(StartupError);
            _navigationCompletion.TrySetException(exception);
            _errors.Report(exception, "load Lectern");
            return;
        }

        IsTrustedNavigation = _webView.Source is { } source && IsViewerUri(source);
        IsNavigationCompleted = true;
        _navigationCompletion.TrySetResult(true);
        NavigationReady?.Invoke(this, EventArgs.Empty);
    }

    private void OnNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (e.Request is { } request && IsExternal(request)) OpenExternal(request);
    }

    private static TaskCompletionSource<bool> CreateNavigationCompletion()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static bool IsExternal(Uri uri)
        => uri.Scheme is "http" or "https" or "mailto";

    private void OpenExternal(Uri uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _errors.Report(exception, "open a PDF hyperlink");
        }
    }
}
