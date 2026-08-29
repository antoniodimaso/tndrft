using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using Dock.Avalonia.Themes.Fluent;
using MERD.Application.Abstractions;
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
    private Control? _toolbarContent;
    private Control? _toolContent;
    private Control? _rightContent;
    private Control? _tabbedContent;
    private double _leftWidthBeforeHide;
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
        _workspace.ErrorHandler = new SmokeErrorHandler();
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
        _tabbedContent = new Border
        {
            Background = Brushes.White,
            Child = new TextBlock { Text = "Tabbed tool content" }
        };
        var editorContent = new Grid
        {
            Children = { _webView }
        };
        _toolbarContent = new Border { Height = 42, Background = Brushes.LightGray };
        _workspace.Register(
            new WorkspacePanelDescriptor(
                "merd.core.toolbar",
                "Toolbar",
                WorkspaceDockPlacement.Top,
                true,
                0.08,
                WorkspaceDockPlacement.Top,
                160,
                42,
                WorkspacePanelCapabilities.IsRequired
                    | WorkspacePanelCapabilities.CanCollapseContent
                    | WorkspacePanelCapabilities.CanMove
                    | WorkspacePanelCapabilities.CanMoveBetweenWorkspaceEdges),
            _toolbarContent,
            new NoopLifetime());
        _workspace.Register(
            new WorkspacePanelDescriptor(
                "merd.core.editor",
                "Editor",
                WorkspaceDockPlacement.Center,
                true,
                1,
                WorkspaceDockPlacement.Center,
                240,
                160,
                WorkspacePanelCapabilities.IsRequired
                    | WorkspacePanelCapabilities.CanMove
                    | WorkspacePanelCapabilities.CanJoinTabGroup),
            editorContent,
            new NoopLifetime());
        _workspace.Register(
            new WorkspacePanelDescriptor(
                "test.tabbed",
                "Tabbed test tool",
                WorkspaceDockPlacement.Center,
                false,
                0.3,
                WorkspaceDockPlacement.Center,
                160,
                120,
                WorkspacePanelCapabilities.CanMove
                    | WorkspacePanelCapabilities.CanHide
                    | WorkspacePanelCapabilities.CanClose
                    | WorkspacePanelCapabilities.CanJoinTabGroup),
            _tabbedContent,
            new NoopLifetime());
        _workspace.Register(
            new WorkspacePanelDescriptor(
                "test.tool",
                "Test tool",
                WorkspaceDockPlacement.Left,
                false,
                0.3,
                WorkspaceDockPlacement.Left,
                160,
                120,
                WorkspacePanelCapabilities.CanMove
                    | WorkspacePanelCapabilities.CanHide
                    | WorkspacePanelCapabilities.CanClose
                    | WorkspacePanelCapabilities.CanJoinTabGroup),
            _toolContent,
            new NoopLifetime());
        _workspace.Register(
            new WorkspacePanelDescriptor(
                "test.right",
                "Right test tool",
                WorkspaceDockPlacement.Right,
                false,
                0.3,
                WorkspaceDockPlacement.Right,
                160,
                120,
                WorkspacePanelCapabilities.CanMove
                    | WorkspacePanelCapabilities.CanHide
                    | WorkspacePanelCapabilities.CanClose
                    | WorkspacePanelCapabilities.CanJoinTabGroup),
            _rightContent,
            new NoopLifetime());
        _workspace.RegisterAction(
            "test.tool",
            new WorkspacePanelActionDescriptor(
                "test.action",
                "Test action",
                "test.action",
                ExecuteAsync: () => ValueTask.CompletedTask));
        _workspace.Initialize();

        var window = new Window
        {
            Title = "MERD workspace and WebView smoke test",
            // Keep a realistic desktop viewport after exercising simultaneous
            // left and right panel splits. WebView2 defers native-controller
            // creation when its host is squeezed below a viable surface.
            Width = 1200,
            Height = 720,
            ShowInTaskbar = false,
            Content = _workspace
        };
        desktop.MainWindow = window;
        window.Show();

        // Match MERD's real lifecycle: assigning Source initiates native
        // controller creation; AdapterCreated is an observation, not the trigger.
        _webView.Source = new Uri(
            Path.Combine(AppContext.BaseDirectory, "editor", "index.html"),
            UriKind.Absolute);

        Dispatcher.UIThread.Post(ExerciseWorkspacePanels, DispatcherPriority.Loaded);

        _ = FailOnTimeoutAsync();
        base.OnFrameworkInitializationCompleted();
    }

    private async void ExerciseWorkspacePanels()
    {
        try
        {
            await Task.Delay(200).ConfigureAwait(true);
            if (!_workspace!.IsPanelVisible("merd.core.toolbar"))
            {
                Finish("The default workspace did not show the toolbar panel.");
                return;
            }

            var toolbar = _toolbarContent!;
            var webView = _webView!;
            for (var attempt = 0; attempt < 50
                 && (toolbar.Bounds.Height == 0
                     || webView.Bounds.Width == 0
                     || webView.Bounds.Height == 0
                     || !_adapterCreated
                     || !_navigationCompleted);
                 attempt++)
            {
                await Task.Delay(100).ConfigureAwait(true);
            }
            if (toolbar.Bounds.Height is < 36 or > 100
                || webView.Bounds.Width < 500
                || webView.Bounds.Height < 300)
            {
                var visualTypes = string.Join(", ", _workspace.GetVisualDescendants()
                    .Select(visual => visual.GetType().Name)
                    .Distinct(StringComparer.Ordinal));
                var contents = string.Join(" | ", _workspace.GetVisualDescendants()
                    .OfType<ContentControl>()
                    .Select(control => $"{control.GetType().Name}:{control.Content?.GetType().Name ?? "null"}"));
                Finish(
                    "The required workspace panels were laid out with invalid dimensions. "
                    + $"toolbar={toolbar.Bounds}, editor={webView.Bounds}, workspace={_workspace.Bounds}. "
                    + $"Visuals={visualTypes}. Contents={contents}");
                return;
            }

            _workspace!.Show("test.tool");
            if (!_workspace.IsPanelVisible("test.tool"))
            {
                Finish("The workspace did not show a left-docked tool panel.");
                return;
            }
            if (!await VerifyPanelActionsAsync()) return;

            _workspace.Show("test.right");
            if (!_workspace.IsPanelVisible("test.right"))
            {
                Finish("The workspace did not show a second side-docked tool panel.");
                return;
            }

            _workspace.Show("test.tabbed");
            if (!_workspace.IsPanelVisible("test.tabbed"))
            {
                Finish("The workspace did not add a panel to the Editor tab group.");
                return;
            }
            _workspace.Hide("test.tabbed");

            await Task.Delay(200).ConfigureAwait(true);
            _leftWidthBeforeHide = _toolContent!.Bounds.Width;
            _workspace.Hide("test.tool");
            _workspace.Show("test.tool");
            Dispatcher.UIThread.Post(CheckWorkspaceContent, DispatcherPriority.Loaded);
        }
        catch (Exception exception)
        {
            Finish($"The workspace could not show, hide and reopen a tool panel: {exception.Message}");
        }
    }

    private async Task<bool> VerifyPanelActionsAsync()
    {
        await Task.Delay(150).ConfigureAwait(true);
        var actionButtons = _workspace!.GetVisualDescendants()
            .OfType<WorkspacePanelActionButton>()
            .ToArray();
        var menu = actionButtons.FirstOrDefault(button =>
            button.Name == "PART_MenuButton"
            && string.Equals(button.Tag as string, "test.tool", StringComparison.Ordinal));
        if (menu?.Flyout is not MenuFlyout)
        {
            Finish("A visible tool panel did not receive its functional menu flyout.");
            return false;
        }

        var close = actionButtons.FirstOrDefault(button =>
            button.Name == "PART_CloseButton"
            && string.Equals(button.Tag as string, "test.tool", StringComparison.Ordinal));
        if (close is null)
        {
            Finish("A visible tool panel did not receive its functional close action.");
            return false;
        }
        close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(150).ConfigureAwait(true);
        if (_workspace!.IsPanelVisible("test.tool"))
        {
            Finish("The panel close action did not hide the panel.");
            return false;
        }
        _workspace.Show("test.tool");
        await Task.Delay(150).ConfigureAwait(true);

        var toolbarMenu = _workspace.GetVisualDescendants()
            .OfType<WorkspacePanelActionButton>()
            .FirstOrDefault(button =>
                button.Name == "PART_MenuButton"
                && string.Equals(button.Tag as string, "merd.core.toolbar", StringComparison.Ordinal));
        if (toolbarMenu is null)
        {
            Finish("The Ribbon did not receive its functional collapse action.");
            return false;
        }
        toolbarMenu.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(150).ConfigureAwait(true);
        if (_toolbarContent!.IsVisible)
        {
            Finish("The Ribbon collapse action did not collapse its content.");
            return false;
        }
        toolbarMenu.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(150).ConfigureAwait(true);
        if (!_toolbarContent.IsVisible)
        {
            Finish("The Ribbon collapse action did not restore its content.");
            return false;
        }
        return true;
    }

    private async void CheckWorkspaceContent()
    {
        var toolTopLevel = TopLevel.GetTopLevel(_toolContent);
        var rightTopLevel = TopLevel.GetTopLevel(_rightContent);
        var editorTopLevel = TopLevel.GetTopLevel(_webView);
        if (toolTopLevel is null || rightTopLevel is null || editorTopLevel is null)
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
                + $"editorAttached={editorTopLevel is not null}. "
                + $"Visual tree: {visualTypes}. Content controls: {contentTypes}");
            return;
        }

        _workspaceContentAttached = true;
        var workspace = _workspace!;
        var toolbarContent = _toolbarContent!;
        var toolContent = _toolContent!;
        var rightContent = _rightContent!;
        var webView = _webView!;
        var chromeCount = workspace.GetVisualDescendants()
            .Count(visual => visual.GetType().Name.Contains("Chrome", StringComparison.Ordinal));
        Console.WriteLine(
            $"Workspace bounds={workspace.Bounds}; toolbar={toolbarContent.Bounds}; "
            + $"editor={webView.Bounds}; "
            + $"left={toolContent.Bounds}; right={rightContent.Bounds}; chrome={chromeCount}");
        _workspace!.Hide("test.tool");
        _workspace.Show("test.tool");
        await Task.Delay(300).ConfigureAwait(true);
        if (TopLevel.GetTopLevel(_toolContent) is null)
        {
            Finish("The workspace could not reopen a hidden panel.");
            return;
        }
        if (Math.Abs(_toolContent!.Bounds.Width - _leftWidthBeforeHide) > 8)
        {
            Finish(
                "The workspace did not restore a hidden panel at its previous width. "
                + $"before={_leftWidthBeforeHide}, after={_toolContent.Bounds.Width}.");
            return;
        }
        _workspace!.Hide("test.tool");
        _workspace.Hide("test.right");
        FinishIfComplete();
    }

    private void OnAdapterCreated(object? sender, EventArgs args)
    {
        _adapterCreated = true;
    }

    private async void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess)
        {
            Finish($"The native WebView failed to load the packaged editor from {args.Request}.");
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

    private sealed class SmokeErrorHandler : IErrorHandler
    {
        public string LogsDirectory => Path.GetTempPath();

        public void Run(string operation, Action action, bool notifyUser = true) => action();

        public Task RunAsync(string operation, Func<Task> action, bool notifyUser = true) => action();

        public void Report(Exception exception, string operation, bool notifyUser = true)
            => Console.Error.WriteLine($"{operation}: {exception}");
    }
}
