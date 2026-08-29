using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Avalonia.Themes.Fluent;
using MERD.Avalonia.Docking;

namespace MERD.WebViewSmoke;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("The real WebView smoke test is supported on Windows only.");
            return 2;
        }

        AppBuilder.Configure<SmokeApplication>()
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime(args);
        return SmokeApplication.ExitCode;
    }
}

internal sealed class SmokeApplication : global::Avalonia.Application, IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private int _completed;
    private bool _adapterCreated;
    private bool _navigationCompleted;
    private bool _workspaceContentAttached;
    private int _workspaceContentChecks;
    private NativeWebView? _webView;
    private DockWorkspaceHost? _workspace;
    private Control? _toolContent;
    private Control? _rightContent;
    private Control? _floatingContent;
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private string? _layoutPath;

    public static int ExitCode { get; private set; } = 1;

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new DockFluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            Console.Error.WriteLine("A desktop application lifetime is required.");
            return;
        }

        _desktop = desktop;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        _webView = new NativeWebView();
        _webView.AdapterCreated += OnAdapterCreated;
        _webView.NavigationCompleted += OnNavigationCompleted;

        _layoutPath = Path.Combine(
            Path.GetTempPath(),
            $"merd-workspace-smoke-{Guid.NewGuid():N}.json");
        _workspace = new DockWorkspaceHost(new WorkspaceLayoutStore(_layoutPath));
        _toolContent = new Border
        {
            Background = Brushes.White,
            Child = new TextBlock { Text = "Docked tool content" }
        };
        _rightContent = new Border
        {
            Background = Brushes.White,
            Child = new TextBlock { Text = "Right tool content" }
        };
        _floatingContent = new Border
        {
            Background = Brushes.White,
            Child = new TextBlock { Text = "Floating tool content" }
        };
        var editorContent = new Grid
        {
            Children = { _webView }
        };
        _workspace.Register(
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
            new Border { Height = 42, Background = Brushes.LightGray },
            new NoopLifetime());
        _workspace.Register(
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
            editorContent,
            new NoopLifetime());
        _workspace.Register(
            new WorkspacePanelDescriptor(
                "test.tool",
                "Test tool",
                WorkspacePanelKind.Tool,
                WorkspaceDockPlacement.Left,
                false,
                0.3,
                WorkspaceDockPlacement.Left,
                160,
                120),
            _toolContent,
            new NoopLifetime());
        _workspace.Register(
            new WorkspacePanelDescriptor(
                "test.right",
                "Right test tool",
                WorkspacePanelKind.Tool,
                WorkspaceDockPlacement.Right,
                false,
                0.3,
                WorkspaceDockPlacement.Right,
                160,
                120),
            _rightContent,
            new NoopLifetime());
        _workspace.Register(
            new WorkspacePanelDescriptor(
                "test.floating",
                "Floating test tool",
                WorkspacePanelKind.Tool,
                WorkspaceDockPlacement.Floating,
                false,
                0.3,
                WorkspaceDockPlacement.Floating,
                160,
                120),
            _floatingContent,
            new NoopLifetime());
        _workspace.Initialize();

        var window = new Window
        {
            Title = "MERD workspace and WebView smoke test",
            Width = 640,
            Height = 480,
            ShowInTaskbar = false,
            Content = _workspace
        };
        desktop.MainWindow = window;
        window.Show();

        Dispatcher.UIThread.Post(ExerciseWorkspacePanels, DispatcherPriority.Loaded);

        _ = FailOnTimeoutAsync();
        base.OnFrameworkInitializationCompleted();
    }

    private void ExerciseWorkspacePanels()
    {
        try
        {
            if (!_workspace!.IsPanelVisible("merd.core.toolbar"))
            {
                Finish("The default workspace did not show the toolbar panel.");
                return;
            }

            _workspace!.Show("test.tool");
            if (!_workspace.IsPanelVisible("test.tool"))
            {
                Finish("The workspace did not show a left-docked tool panel.");
                return;
            }

            _workspace.Show("test.right");
            if (!_workspace.IsPanelVisible("test.right"))
            {
                Finish("The workspace did not show a second side-docked tool panel.");
                return;
            }

            _workspace.Hide("test.tool");
            _workspace.Show("test.tool");
            _workspace.Hide("merd.core.toolbar");
            if (_workspace.IsPanelVisible("merd.core.toolbar"))
            {
                Finish("The workspace could not hide the toolbar panel.");
                return;
            }
            _workspace.Show("merd.core.toolbar");
            if (!_workspace.IsPanelVisible("merd.core.toolbar"))
            {
                Finish("The workspace could not reopen the toolbar panel.");
                return;
            }
            _workspace.Show("test.floating");
            Dispatcher.UIThread.Post(CheckWorkspaceContent, DispatcherPriority.Loaded);
        }
        catch (Exception exception)
        {
            Finish($"The workspace could not show, hide and reopen a tool panel: {exception.Message}");
        }
    }

    private async void CheckWorkspaceContent()
    {
        var toolTopLevel = TopLevel.GetTopLevel(_toolContent);
        var rightTopLevel = TopLevel.GetTopLevel(_rightContent);
        var floatingTopLevel = TopLevel.GetTopLevel(_floatingContent);
        if (toolTopLevel is null || rightTopLevel is null || floatingTopLevel is null)
        {
            if (_workspaceContentChecks++ < 20)
            {
                await Task.Delay(100).ConfigureAwait(true);
                CheckWorkspaceContent();
                return;
            }
            var visualTypes = string.Join(
                ", ",
                _workspace!.GetVisualDescendants()
                    .Select(visual => visual.GetType().FullName)
                    .Where(type => type is not null)
                    .Distinct(StringComparer.Ordinal)
                    .Take(40));
            var contentTypes = string.Join(
                " | ",
                _workspace!.GetVisualDescendants()
                    .OfType<ContentControl>()
                    .Select(control =>
                        $"{control.GetType().Name}:DataContext={control.DataContext?.GetType().FullName ?? "null"},Content={control.Content?.GetType().FullName ?? "null"}")
                    .Take(20));
            Finish(
                "The workspace created a tool tab but did not attach its actual Avalonia content. "
                + $"leftAttached={toolTopLevel is not null}, rightAttached={rightTopLevel is not null}, "
                + $"floatingAttached={floatingTopLevel is not null}. "
                + $"Visual tree: {visualTypes}. Content controls: {contentTypes}");
            return;
        }

        if (floatingTopLevel is not Window
            || ReferenceEquals(floatingTopLevel, _desktop?.MainWindow))
        {
            Finish(
                "The workspace did not create a native floating window for a detached panel. "
                + $"TopLevel={floatingTopLevel.GetType().FullName}, "
                + $"sameAsMain={ReferenceEquals(floatingTopLevel, _desktop?.MainWindow)}.");
            return;
        }

        var editorTabStrip = _workspace!
            .GetVisualDescendants()
            .OfType<DocumentTabStrip>()
            .FirstOrDefault();
        if (editorTabStrip is null || !editorTabStrip.IsVisible)
        {
            Finish("The default editor panel did not expose its document bar.");
            return;
        }

        _workspaceContentAttached = true;
        _workspace!.Hide("test.floating");
        _workspace.Show("test.floating");
        await Task.Delay(300).ConfigureAwait(true);
        if (TopLevel.GetTopLevel(_floatingContent) is not Window reopenedFloating
            || ReferenceEquals(reopenedFloating, _desktop?.MainWindow))
        {
            Finish("The workspace could not reopen a hidden native floating panel.");
            return;
        }
        _workspace.Hide("test.floating");
        _workspace!.Hide("test.tool");
        _workspace.Hide("test.right");
        FinishIfComplete();
    }

    private void OnAdapterCreated(object? sender, EventArgs args)
    {
        _adapterCreated = true;
        var editorPath = Path.Combine(AppContext.BaseDirectory, "editor", "index.html");
        _webView!.Navigate(new Uri(editorPath));
    }

    private async void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess)
        {
            Finish("The native WebView failed to load the packaged editor.");
            return;
        }

        try
        {
            await _webView!.InvokeScript(
                "if (!document.documentElement || !document.body) throw new Error('editor DOM unavailable');");
            _navigationCompleted = true;
            FinishIfComplete();
        }
        catch (Exception exception)
        {
            Finish($"The native WebView could not execute JavaScript: {exception.Message}");
        }
    }

    private async Task FailOnTimeoutAsync()
    {
        await Task.Delay(Timeout).ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(() => Finish(_adapterCreated
            ? "The native WebView did not finish loading the editor within 20 seconds."
            : "The native WebView adapter was not created within 20 seconds."));
    }

    private void FinishIfComplete()
    {
        if (_workspaceContentAttached && _adapterCreated && _navigationCompleted)
        {
            Finish(null);
        }
    }

    private void Finish(string? error)
    {
        if (Interlocked.Exchange(ref _completed, 1) != 0) return;

        if (error is null)
        {
            ExitCode = 0;
            Console.WriteLine(
                "Dock workspace rendered and reopened real panel content; the native WebView loaded the packaged editor.");
        }
        else
        {
            Console.Error.WriteLine(error);
        }

        if (_webView is not null)
        {
            _webView.AdapterCreated -= OnAdapterCreated;
            _webView.NavigationCompleted -= OnNavigationCompleted;
        }
        Dispose();
        if (_layoutPath is not null)
        {
            try
            {
                File.Delete(_layoutPath);
            }
            catch (IOException)
            {
            }
        }
        _desktop?.Shutdown();
    }

    public void Dispose()
    {
        _workspace?.Dispose();
        _workspace = null;
        GC.SuppressFinalize(this);
    }

    private sealed class NoopLifetime : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
