using Avalonia.Controls;
using tndrft.Application.Abstractions;

namespace tndrft.Avalonia.Editor;


internal sealed class EditorWebViewLifecycle(IErrorHandler errors) : IDisposable
{
    private NativeWebView? _webView;
    private Uri? _editorUri;
    private bool _disposed;

    public NativeWebView? WebView => _webView;
    public Uri? EditorUri => _editorUri;
    public bool IsReady { get; private set; }
    public bool IsTrustedNavigation { get; private set; }

    public event EventHandler<WebMessageReceivedEventArgs>? WebMessageReceived;

    public void Attach(NativeWebView webView, Uri editorUri)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(webView);
        ArgumentNullException.ThrowIfNull(editorUri);

        Detach();
        _webView = webView;
        _editorUri = editorUri;
        ResetTrust();
        _webView.WebMessageReceived += OnWebMessageReceived;
        _webView.NavigationStarted += OnNavigationStarted;
        _webView.NavigationCompleted += OnNavigationCompleted;
        _webView.NewWindowRequested += OnNewWindowRequested;
        _webView.Source = editorUri;
    }

    public void SetReady(bool ready)
    {
        IsReady = ready;
        if (!ready) IsTrustedNavigation = false;
    }

    public void SetTrustedNavigation()
        => IsTrustedNavigation = true;

    public void ResetTrust()
    {
        IsReady = false;
        IsTrustedNavigation = false;
    }

    public bool IsEditorUri(Uri candidate)
        => _editorUri is not null
            && Uri.Compare(
                candidate,
                _editorUri,
                UriComponents.AbsoluteUri,
                UriFormat.SafeUnescaped,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) == 0;

    public void ReloadEditor()
    {
        if (_webView is null || _editorUri is null)
        {
            throw new EditorRecoveryException("The embedded editor is not attached to a packaged page.");
        }

        ResetTrust();
        if (!_webView.Refresh())
        {
            throw new EditorRecoveryException("The embedded editor could not start its recovery navigation.");
        }
    }

    public void Detach()
    {
        if (_webView is null) return;
        _webView.WebMessageReceived -= OnWebMessageReceived;
        _webView.NavigationStarted -= OnNavigationStarted;
        _webView.NavigationCompleted -= OnNavigationCompleted;
        _webView.NewWindowRequested -= OnNewWindowRequested;
        _webView = null;
        _editorUri = null;
        ResetTrust();
    }

    private void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs e)
        => WebMessageReceived?.Invoke(this, e);

    private void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        ResetTrust();
        if (e.Request is null || !IsEditorUri(e.Request))
        {
            e.Cancel = true;
            errors.Report(
                new InvalidOperationException("The embedded editor blocked navigation outside its packaged page."),
                "validate editor navigation",
                notifyUser: false);
            return;
        }

        IsTrustedNavigation = true;
    }

    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess || e.Request is null || !IsEditorUri(e.Request))
        {
            ResetTrust();
            errors.Report(new EditorRecoveryException("The embedded Tiptap editor could not be loaded."), "load editor");
            return;
        }

        IsTrustedNavigation = true;
    }

    private void OnNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        errors.Report(
            new InvalidOperationException("The embedded editor blocked a new-window request."),
            "validate editor navigation",
            notifyUser: false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Detach();
        WebMessageReceived = null;
    }
}
