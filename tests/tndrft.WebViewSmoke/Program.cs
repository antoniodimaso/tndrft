using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using System.Runtime.InteropServices;
using System.Text.Json;
using Dock.Avalonia.Controls;
using Dock.Avalonia.Themes.Fluent;
using Dock.Controls.ProportionalStackPanel;
using Dock.Model.Core;
using Dock.Settings;
using tndrft.Application.Abstractions;
using tndrft.Avalonia.Docking;
using tndrft.Avalonia.Editor;
using tndrft.Editor.Contracts;
using tndrft.Plugin.UI.Contracts;

namespace tndrft.WebViewSmoke;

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
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly string[] WorkspaceEdgeClasses =
    [
        "workspace-dock-edge-top",
        "workspace-dock-edge-bottom",
        "workspace-dock-edge-left",
        "workspace-dock-edge-right"
    ];
    private int _completed;
    private bool _adapterCreated;
    private bool _navigationCompleted;
    private int _navigationCompletionCount;
    private bool _workspaceContentAttached;
    private int _workspaceContentChecks;
    private NativeWebView? _webView;
    private EditorWebViewLifecycle? _editorLifecycle;
    private DockWorkspaceHost? _workspace;
    private Control? _toolbarContent;
    private WorkspaceToolbarPanel? _toolbarPanel;
    private Control? _toolContent;
    private Control? _rightContent;
    private Control? _tabbedContent;
    private int _desktopWindowCount;
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private string? _layoutPath;

    public static int ExitCode { get; private set; } = 1;

    public override void Initialize()
    {
        Resources["TransparentBrush"] = Brushes.Transparent;
        Resources["DropTargetHighlightBrush"] = new SolidColorBrush(Color.FromArgb(36, 30, 144, 255));
        Resources["DockThemeAccentBrush"] = Brushes.DodgerBlue;
        Resources["DockThemeBackgroundBrush"] = Brushes.LightGray;
        Resources["DockThemeForegroundBrush"] = Brushes.Black;
        Resources["DockToolChromeIconBrush"] = Brushes.Gray;
        Resources["DockChromeButtonHoverBackgroundBrush"] = Brushes.LightGray;
        Resources["DockChromeButtonPressedBackgroundBrush"] = Brushes.LightGray;
        Resources["DockSurfaceHeaderBrush"] = Brushes.White;
        Resources["DockSurfacePanelBrush"] = Brushes.White;
        Resources["DockSurfaceWorkbenchBrush"] = Brushes.LightGray;
        Resources["DockTabBackgroundBrush"] = Brushes.White;
        Resources["DockTabActiveBackgroundBrush"] = Brushes.White;
        Resources["DockTabActiveIndicatorBrush"] = Brushes.DodgerBlue;
        Resources["DockBorderSubtleBrush"] = Brushes.LightGray;
        Resources["DockSeparatorBrush"] = Brushes.LightGray;
        Resources["PanelBorderBrush"] = Brushes.LightGray;
        Resources["PanelDividerBrush"] = Brushes.LightGray;
        Resources["AccentBrush"] = Brushes.DodgerBlue;
        Resources["DockTabForegroundBrush"] = Brushes.Gray;
        Resources["DockTabActiveForegroundBrush"] = Brushes.Black;
        Resources["DockChromeButtonForegroundBrush"] = Brushes.Gray;
        Resources["DockChromeButtonHoverBackgroundBrush"] = Brushes.LightGray;
        Resources["DockChromeButtonPressedBackgroundBrush"] = Brushes.DarkGray;
        Resources["DockChromeButtonDangerHoverBrush"] = Brushes.LightGray;
        Resources["DockTabHoverBackgroundBrush"] = Brushes.LightGray;
        Resources["DockHeaderHeight"] = 22d;
        Resources["DockFontSizeNormal"] = 11d;
        Resources["DockChromeButtonWidth"] = 18d;
        Resources["DockChromeButtonHeight"] = 18d;
        Resources["DockChromeIconSize"] = 12d;
        Resources["DockCompactTabHeight"] = 18d;
        Resources["DockResizeHitThickness"] = 4d;
        Resources["DockHorizontalResizeInset"] = new Thickness(-2, 0);
        Resources["DockVerticalResizeInset"] = new Thickness(0, -2);
        Resources["DockResizeHandleZIndex"] = 10;
        Resources["DockChromeFocusBorderThickness"] = new Thickness(1);
        Resources["DockSelectedTabBorderThickness"] = new Thickness(0, 0, 0, 2);
        Resources["WorkspaceDockEdgeTargetThickness"] = 18d;
        Resources["WorkspaceDockTargetZIndex"] = 10;
        Resources["DockActionButtonPadding"] = new Thickness(3);
        Resources["DockActionButtonCornerRadius"] = new CornerRadius(2);
        Resources[PluginSemanticResources.BodyFontSize.Name] = 13d;
        Resources[PluginSemanticResources.PanelMargin.Name] = new Thickness(10);
        Resources["WorkspaceDockIndicatorThickness"] = 3d;
        Resources["DockToolChromeHeaderMargin"] = new Thickness(6, 0);
        Resources["DockToolChromeTitleMargin"] = new Thickness(0, 2, 6, 2);
        Styles.Add(new FluentTheme());
        Styles.Add(new DockFluentTheme());
    }

    public override async void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            Console.Error.WriteLine("A desktop application lifetime is required.");
            return;
        }

        _desktop = desktop;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (desktop.Args?.SequenceEqual(["--pdf"]) is true)
        {
            try
            {
                await EditorPdfSmoke.VerifyAsync();
                Console.WriteLine("The native WebView printed the expected page sizes and preserved the previous PDF on failure.");
                ExitCode = 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
            }
            Dispatcher.UIThread.Post(() => desktop.Shutdown());
            return;
        }

        var detachedText = new TextBlock();
        SemanticTheme.BindRequired(
            detachedText,
            TextBlock.FontSizeProperty,
            PluginSemanticResources.BodyFontSize);
        var detachedPanel = new Border();
        SemanticTheme.BindRequired(
            detachedPanel,
            Border.MarginProperty,
            PluginSemanticResources.PanelMargin);
        if (detachedText.FontSize != 13 || detachedPanel.Margin != new Thickness(10))
        {
            Finish("Detached plug-in controls could not resolve host semantic resources during panel creation.");
            return;
        }
        _webView = new NativeWebView();
        _editorLifecycle = new EditorWebViewLifecycle(new SmokeErrorHandler());
        _webView.AdapterCreated += OnAdapterCreated;
        _webView.NavigationCompleted += OnNavigationCompleted;

        _layoutPath = Path.Combine(
            Path.GetTempPath(),
            $"tndrft-workspace-smoke-{Guid.NewGuid():N}.json");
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
        var toolbarGroups = new[]
        {
            CreateToolbarGroup("smoke.toolbar.first", "First"),
            CreateToolbarGroup("smoke.toolbar.second", "Second"),
            CreateToolbarGroup("smoke.toolbar.third", "Third")
        };
        _toolbarPanel = new WorkspaceToolbarPanel
        {
            Background = Brushes.LightGray,
            Child = new StackPanel { Children = { toolbarGroups[0], toolbarGroups[1], toolbarGroups[2] } }
        };
        _toolbarPanel.InitializeCoreGroups(toolbarGroups);
        _toolbarContent = _toolbarPanel;
        RegisterPanel(
            "tndrft.core.toolbar", "Toolbar", WorkspaceDockPlacement.Top, 0.08, 160, 110,
            WorkspacePanelCapabilities.IsRequired
                | WorkspacePanelCapabilities.CanCollapseContent
                | WorkspacePanelCapabilities.CanMove
                | WorkspacePanelCapabilities.IsWorkspaceEdgeBand,
            _toolbarContent);
        RegisterPanel(
            "tndrft.core.editor", "Editor", WorkspaceDockPlacement.Center, 1, 240, 160,
            WorkspacePanelCapabilities.IsRequired
                | WorkspacePanelCapabilities.CanMove
                | WorkspacePanelCapabilities.CanJoinTabGroup,
            editorContent);
        RegisterPanel(
            "test.tabbed", "Tabbed test tool", WorkspaceDockPlacement.Center, 0.3, 160, 120,
            WorkspacePanelCapabilities.CanMove
                | WorkspacePanelCapabilities.CanHide
                | WorkspacePanelCapabilities.CanClose
                | WorkspacePanelCapabilities.CanJoinTabGroup,
            _tabbedContent);
        RegisterPanel(
            "test.tool", "Test tool", WorkspaceDockPlacement.Left, 0.3, 160, 120,
            WorkspacePanelCapabilities.CanMove
                | WorkspacePanelCapabilities.CanHide
                | WorkspacePanelCapabilities.CanClose
                | WorkspacePanelCapabilities.CanJoinTabGroup,
            _toolContent);
        RegisterPanel(
            "test.right", "Right test tool", WorkspaceDockPlacement.Right, 0.3, 160, 120,
            WorkspacePanelCapabilities.CanMove
                | WorkspacePanelCapabilities.CanHide
                | WorkspacePanelCapabilities.CanClose
                | WorkspacePanelCapabilities.CanJoinTabGroup,
            _rightContent);
        _workspace.RegisterAction(
            "test.tool",
            new WorkspacePanelActionDescriptor(
                "test.action",
                "Test action",
                "test.action",
                ExecuteAsync: () => ValueTask.CompletedTask));
        await _workspace.InitializeAsync();

        var window = new Window
        {
            Title = "tndrft workspace and WebView smoke test",
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ShowInTaskbar = false,
            Topmost = true,
            Content = _workspace
        };
        var screen = window.Screens.Primary
            ?? throw new InvalidOperationException("The WebView smoke test requires an interactive desktop screen.");
        // Keep the native drag targets inside the visible desktop, including on hosted runners.
        // The margin leaves room for the window frame and title bar.
        const double windowChromeMargin = 48;
        window.Width = Math.Min(1200, screen.WorkingArea.Width / screen.Scaling - windowChromeMargin);
        window.Height = Math.Min(720, screen.WorkingArea.Height / screen.Scaling - windowChromeMargin);
        desktop.MainWindow = window;
        window.Show();
        _desktopWindowCount = desktop.Windows.Count;

        // Match tndrft's real lifecycle: assigning Source initiates native
        // controller creation; AdapterCreated is an observation, not the trigger.
        _editorLifecycle.Attach(
            _webView,
            new Uri(Path.Combine(AppContext.BaseDirectory, "editor", "index.html"), UriKind.Absolute));

        Dispatcher.UIThread.Post(ExerciseWorkspacePanels, DispatcherPriority.Loaded);

        _ = FailOnTimeoutAsync();
        base.OnFrameworkInitializationCompleted();
    }

    private async void ExerciseWorkspacePanels()
    {
        try
        {
            await Task.Delay(200).ConfigureAwait(true);
            if (!_workspace!.IsPanelVisible("tndrft.core.toolbar"))
            {
                Finish("The default workspace did not show the toolbar panel.");
                return;
            }
            if (_desktop!.Windows.Count != _desktopWindowCount)
            {
                Finish("The workspace created an unexpected native window.");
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
            if (toolbar.Bounds.Height is < 80 or > 130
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
            if (!VerifyInsetWorkspaceSplitters()) return;
            if (!await VerifyEditorGenerationReplacementAndRecoveryAsync()) return;
            await EditorPdfSmoke.VerifyAsync();
            if (!await VerifyTabRestoreAsync()) return;

            _workspace!.Show("test.tool");
            if (!_workspace.IsPanelVisible("test.tool"))
            {
                Finish("The workspace did not show a left-docked tool panel.");
                return;
            }
            if (!await VerifyPanelActionsAsync()) return;
            if (!VerifyCompactPanelChrome()) return;
            if (!VerifyToolbarGroupMenuReorder()) return;
            if (!await VerifyToolbarDragGestureAsync()) return;
            if (!await VerifyInsetSplitterResizeAsync()) return;
            if (!VerifyDockInteractionSurface()) return;
            if (!await VerifyPanelDragGestureAsync()) return;

            _workspace.Show("test.right");
            if (!_workspace.IsPanelVisible("test.right"))
            {
                Finish("The workspace did not show a second side-docked tool panel.");
                return;
            }
            await Task.Delay(50).ConfigureAwait(true);
            if (!VerifySlotLocalPanelSelection()) return;

            Dispatcher.UIThread.Post(CheckWorkspaceContent, DispatcherPriority.Loaded);
        }
        catch (Exception exception)
        {
            Finish($"The workspace could not show, hide and reopen a tool panel: {exception.Message}");
        }
    }

    private async Task<bool> VerifyTabRestoreAsync()
    {
        const string panelId = "test.tabbed";
        var workspace = _workspace!;
        workspace.Show(panelId);
        await Dispatcher.UIThread.InvokeAsync(workspace.UpdateLayout, DispatcherPriority.Loaded);

        IDockable? FindTab() => workspace.GetVisualDescendants().OfType<ToolTabStripItem>()
            .Select(item => item.DataContext as IDockable).FirstOrDefault(item => item?.Id == panelId);

        var tab = FindTab();
        if (tab?.Owner is not IDock group || group.VisibleDockables is not { } items
            || TopLevel.GetTopLevel(_tabbedContent!) is null)
        {
            Finish("The workspace did not attach the test tab to the Editor group.");
            return false;
        }

        int tabIndex = items.IndexOf(tab);
        double proportion = group.Proportion;
        workspace.Hide(panelId);
        workspace.Show(panelId);
        await Dispatcher.UIThread.InvokeAsync(workspace.UpdateLayout, DispatcherPriority.Loaded);

        var reopened = FindTab();
        int viewCount = workspace.GetVisualDescendants().Count(visual => ReferenceEquals(visual, _tabbedContent));
        if (!ReferenceEquals(tab, reopened) || !ReferenceEquals(tab.Owner, group)
            || group.VisibleDockables?.IndexOf(tab) != tabIndex || Math.Abs(group.Proportion - proportion) > 0.000001
            || viewCount != 1)
        {
            Finish($"The reopened tab lost its group, order, proportion, or original view. "
                + $"Dockable reused={ReferenceEquals(tab, reopened)}, group reused={ReferenceEquals(tab.Owner, group)}, "
                + $"index={group.VisibleDockables?.IndexOf(tab)}/{tabIndex}, "
                + $"proportion={group.Proportion}/{proportion}, views={viewCount}.");
            return false;
        }

        workspace.Hide(panelId);
        return true;
    }

    private bool VerifyInsetWorkspaceSplitters()
    {
        var splitters = _workspace!.GetVisualDescendants()
            .OfType<ProportionalStackPanelSplitter>()
            .ToArray();
        if (splitters.Length == 0)
        {
            Finish("The workspace did not create the adjacency boundaries required by the panel layout.");
            return false;
        }

        if (splitters.Any(splitter =>
                splitter.Thickness != 0
                || splitter.Background is not ISolidColorBrush { Color.A: 0 }
                || splitter.BorderBrush is not ISolidColorBrush { Color.A: > 0 }
                || splitter.Bounds.Width > 0 && splitter.Bounds.Height > 0
                    && Math.Min(splitter.Bounds.Width, splitter.Bounds.Height) is < 3.5 or > 4.5))
        {
            Finish("A panel border lost its single visible line or inset resize target.");
            return false;
        }
        return true;
    }

    private async Task<bool> VerifyEditorGenerationReplacementAndRecoveryAsync()
    {
        var first = EditorLoadEnvelope("First generation", 1);
        var second = EditorLoadEnvelope("Second generation", 2);
        await _webView!.InvokeScript($"window.documentHost.receive({first});").ConfigureAwait(true);
        await Task.Delay(100).ConfigureAwait(true);
        var firstText = await _webView.InvokeScript("document.querySelector('.ProseMirror')?.textContent ?? '';")
            .ConfigureAwait(true);
        if (firstText?.Contains("First generation", StringComparison.Ordinal) != true)
        {
            Finish("The native editor did not render the first document generation.");
            return false;
        }

        await _webView.InvokeScript($"window.documentHost.receive({second});").ConfigureAwait(true);
        await Task.Delay(100).ConfigureAwait(true);
        var secondText = await _webView.InvokeScript("document.querySelector('.ProseMirror')?.textContent ?? '';")
            .ConfigureAwait(true);
        if (secondText?.Contains("Second generation", StringComparison.Ordinal) != true
            || secondText.Contains("First generation", StringComparison.Ordinal))
        {
            Finish("Replacing the editor generation left the previous page visible.");
            return false;
        }

        var completionCount = _navigationCompletionCount;
        _editorLifecycle!.SetReady(true);
        _editorLifecycle.ReloadEditor();
        for (var attempt = 0; attempt < 50 && _navigationCompletionCount == completionCount; attempt++)
        {
            await Task.Delay(100).ConfigureAwait(true);
        }
        if (_navigationCompletionCount == completionCount || !_editorLifecycle.IsTrustedNavigation)
        {
            Finish("Refreshing the editor did not complete a new trusted navigation.");
            return false;
        }
        return true;
    }

    private static string EditorLoadEnvelope(string text, int generation)
        => JsonSerializer.Serialize(new
        {
            type = "loadDocument",
            version = EditorProtocol.CurrentVersion,
            payload = new
            {
                pageId = Guid.NewGuid().ToString("D"),
                generation,
                document = new
                {
                    type = "doc",
                    content = new[]
                    {
                        new
                        {
                            type = "paragraph",
                            attrs = new { blockId = Guid.NewGuid().ToString("D"), role = "normal" },
                            content = new[] { new { type = "text", text } }
                        }
                    }
                }
            }
        });

    private bool VerifyCompactPanelChrome()
    {
        var workspace = _workspace!;
        var headers = workspace.GetVisualDescendants().OfType<PanelHeader>().ToArray();
        foreach (var header in headers)
        {
            if (header.Parent is not Grid grid
                || grid.Children.OfType<PanelDivider>().SingleOrDefault() is not { } divider
                || Math.Abs(divider.Bounds.Height - 1) > 0.1
                || divider.Bounds.Y + 0.1 < header.Bounds.Bottom)
            {
                Finish("A panel header lost its internal one-pixel divider.");
                return false;
            }
        }
        var controls = workspace.GetVisualDescendants()
            .OfType<Control>()
            .Where(control => control is PanelActionButton or ToolTabStripItem)
            .ToArray();
        foreach (var control in controls)
        {
            var header = control.FindAncestorOfType<PanelHeader>();
            var origin = header is null ? null : control.TranslatePoint(default, header);
            if (header is null || origin is null
                || origin.Value.X < -0.5 || origin.Value.Y < -0.5
                || origin.Value.X + control.Bounds.Width > header.Bounds.Width + 0.5
                || origin.Value.Y + control.Bounds.Height > header.Bounds.Height + 0.5
                || control.Bounds.Height > 18.5)
            {
                Finish($"Panel chrome escaped its compact header: {control.GetType().Name}:{control.Bounds}.");
                return false;
            }
            if (control is PanelActionButton action
                && (!action.Focusable || !action.IsTabStop))
            {
                Finish("A compact panel action is no longer keyboard focusable.");
                return false;
            }
        }
        return true;
    }

    private bool VerifySlotLocalPanelSelection()
    {
        var selectedPanelIds = _workspace!.GetVisualDescendants()
            .OfType<PanelTabChrome>()
            .Where(chrome => chrome.IsSelected)
            .Select(chrome => (chrome.DataContext as Dock.Model.Core.IDockable)?.Id)
            .Where(id => id is not null)
            .ToHashSet(StringComparer.Ordinal);
        if (!selectedPanelIds.Contains("test.tool") || !selectedPanelIds.Contains("test.right"))
        {
            Finish(
                "Activating a panel cleared the selected tab in another workspace slot. "
                + $"Selected={string.Join(',', selectedPanelIds)}");
            return false;
        }
        return true;
    }

    private async Task<bool> VerifyInsetSplitterResizeAsync()
    {
        var splitter = _workspace!.GetVisualDescendants()
            .OfType<ProportionalStackPanelSplitter>()
            .FirstOrDefault(candidate => candidate.IsResizingEnabled
                && candidate.Bounds.Width is >= 3.5 and <= 4.5
                && candidate.Bounds.Height > 100);
        if (splitter is null)
        {
            var bounds = string.Join(", ", _workspace!.GetVisualDescendants()
                .OfType<ProportionalStackPanelSplitter>()
                .Select(candidate => candidate.Bounds.ToString()));
            Finish($"The workspace did not expose an inset vertical resize target. Splitters={bounds}");
            return false;
        }

        var before = _toolContent!.Bounds.Width;
        var start = splitter.PointToScreen(new Point(1, splitter.Bounds.Height / 2));
        if (TopLevel.GetTopLevel(splitter) is Window owner
            && owner.TryGetPlatformHandle() is { } platformHandle)
        {
            NativeMouse.SetForegroundWindow(platformHandle.Handle);
            await Task.Delay(100).ConfigureAwait(true);
        }
        if (!NativeMouse.SetCursorPos(start.X, start.Y))
        {
            Finish("The pointer could not be positioned over the panel adjacency boundary.");
            return false;
        }
        await Task.Delay(100).ConfigureAwait(true);
        NativeMouse.mouse_event(NativeMouse.LeftDown, 0, 0, 0, UIntPtr.Zero);
        try
        {
            NativeMouse.SetCursorPos(start.X + 30, start.Y);
            await Task.Delay(180).ConfigureAwait(true);
        }
        finally
        {
            NativeMouse.mouse_event(NativeMouse.LeftUp, 0, 0, 0, UIntPtr.Zero);
        }
        await Task.Delay(180).ConfigureAwait(true);
        if (Math.Abs(_toolContent.Bounds.Width - before) < 10)
        {
            Finish(
                "Dragging the panel adjacency boundary did not resize the adjacent panel. "
                + $"enabled={splitter.IsResizingEnabled}, "
                + $"before={before}, after={_toolContent.Bounds.Width}.");
            return false;
        }
        _workspace!.ResetLayout();
        _workspace.Show("test.tool");
        await Task.Delay(250).ConfigureAwait(true);
        if (TopLevel.GetTopLevel(_toolContent) is null)
        {
            Finish("Resetting after the inset resize test did not restore the panel tree.");
            return false;
        }
        return true;
    }

    private async Task<bool> VerifyPanelActionsAsync()
    {
        await Task.Delay(150).ConfigureAwait(true);
        var actionButtons = _workspace!.GetVisualDescendants()
            .OfType<PanelActionButton>()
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
            .OfType<PanelActionButton>()
            .FirstOrDefault(button =>
                button.Name == "PART_MenuButton"
                && string.Equals(button.Tag as string, "tndrft.core.toolbar", StringComparison.Ordinal));
        if (toolbarMenu is null)
        {
            Finish("The Toolbar did not receive its functional collapse action.");
            return false;
        }
        toolbarMenu.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(150).ConfigureAwait(true);
        if (_toolbarContent!.IsVisible)
        {
            Finish("The Toolbar collapse action did not collapse its content.");
            return false;
        }
        var collapsedHeight = GetToolbarHostHeight();
        if (collapsedHeight is <= 0 or > 30)
        {
            Finish(
                "The collapsed Toolbar kept its old dock height instead of releasing the workspace. "
                + $"height={collapsedHeight}.");
            return false;
        }
        toolbarMenu.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(150).ConfigureAwait(true);
        if (!_toolbarContent.IsVisible)
        {
            Finish("The Toolbar collapse action did not restore its content.");
            return false;
        }
        if (GetToolbarHostHeight() < 36)
        {
            Finish("The Toolbar did not restore a usable expanded dock height.");
            return false;
        }
        return true;
    }

    private double GetToolbarHostHeight()
    {
        if (_toolbarContent is not { } content) return -1;
        var hostHeight = content.GetVisualAncestors()
            .OfType<ToolControl>()
            .Select(control => control.Bounds.Height)
            .FirstOrDefault(height => height > 0);
        return hostHeight > 0 ? hostHeight : content.Bounds.Height;
    }

    private bool VerifyDockInteractionSurface()
    {
        var workspace = _workspace!;
        var headers = workspace.GetVisualDescendants()
            .OfType<PanelHeader>()
            .ToArray();
        var toolHeader = headers.FirstOrDefault(header =>
            string.Equals(header.Tag as string, "test.tool", StringComparison.Ordinal));
        if (toolHeader is null)
        {
            Finish("The shared panel header was not created for a movable panel.");
            return false;
        }
        var dragSurface = toolHeader.GetVisualDescendants()
            .OfType<Border>()
            .FirstOrDefault(border => border.Name == "PART_HeaderBorder");
        if (dragSurface is null
            || !DockProperties.GetIsDragArea(dragSurface)
            || !DockProperties.GetIsDragEnabled(dragSurface))
        {
            Finish("The shared panel header did not expose a real Dock drag surface.");
            return false;
        }

        var headerTabStrips = workspace.GetVisualDescendants()
            .OfType<ToolTabStrip>()
            .ToArray();
        if (headerTabStrips.Length != headers.Length
            || headerTabStrips.Any(strip => strip.FindAncestorOfType<PanelHeader>() is null))
        {
            Finish("A panel rendered a duplicate ToolTabStrip outside the shared header.");
            return false;
        }

        var dropTarget = workspace.GetVisualDescendants()
            .OfType<PanelHeader>()
            .FirstOrDefault(header => DockProperties.GetIsDockTarget(header)
                && DockProperties.GetIsDropArea(header));
        if (dropTarget is null)
        {
            Finish("The shared panel header did not expose a tab docking target.");
            return false;
        }
        if (workspace.GetVisualDescendants()
            .OfType<WorkspaceDockTargetLayer>()
            .Any(layer => layer.IsVisible))
        {
            Finish("A host-owned docking target remained visible outside a drag operation.");
            return false;
        }
        var actionButtonBlocker = workspace.GetVisualDescendants()
            .OfType<StackPanel>()
            .FirstOrDefault(panel => panel.GetVisualDescendants()
                .OfType<PanelActionButton>()
                .Any());
        if (actionButtonBlocker is null
            || !DockProperties.GetIsDropArea(actionButtonBlocker)
            || DockProperties.GetIsDockTarget(actionButtonBlocker))
        {
            Finish("Panel header actions were not excluded from the tab drop surface.");
            return false;
        }
        if (workspace.GetVisualDescendants()
            .OfType<Control>()
            .Any(control => control.Name?.Contains("Selector", StringComparison.Ordinal) == true
                && control.IsVisible))
        {
            Finish("The workspace still exposed Dock.Avalonia selector icons during idle state.");
            return false;
        }
        if (workspace.GetVisualDescendants()
            .Any(visual => visual.GetType().Name.Contains("ManagedWindowLayer", StringComparison.Ordinal)))
        {
            Finish("The workspace still rendered a managed floating-window layer.");
            return false;
        }
        return true;
    }

    private async Task<bool> VerifyPanelDragGestureAsync()
    {
        var workspace = _workspace!;
        var header = workspace.GetVisualDescendants()
            .OfType<PanelHeader>()
            .FirstOrDefault(candidate =>
                string.Equals(candidate.Tag as string, "test.tool", StringComparison.Ordinal));
        var tab = workspace.GetVisualDescendants()
            .OfType<ToolTabStripItem>()
            .FirstOrDefault(candidate => candidate.DataContext is Dock.Model.Core.IDockable
            {
                Id: "test.tool"
            });
        var dockControl = workspace.GetVisualDescendants().OfType<DockControl>().SingleOrDefault();
        var toolContent = _toolContent!;
        if (header is null || tab is null || dockControl is null || tab.Bounds.Width < 20)
        {
            var tabChrome = string.Join(
                ";",
                workspace.GetVisualDescendants()
                    .OfType<PanelTabChrome>()
                    .Select(chrome => $"{chrome.Title ?? "null"}:{chrome.Bounds.Width:0.##}"));
            Finish(
                $"The movable test panel did not expose a usable drag header. "
                + $"header={header is not null}; tab={tab is not null}; "
                + $"dock={dockControl is not null}; width={tab?.Bounds.Width ?? 0:0.##}; "
                + $"chrome={tabChrome}.");
            return false;
        }

        var start = tab.PointToScreen(new Point(tab.Bounds.Width / 2, tab.Bounds.Height / 2));
        var editor = _webView!;
        var target = editor.PointToScreen(new Point(
            Math.Max(editor.Bounds.Width / 2, 1),
            Math.Max(editor.Bounds.Height / 2, 1)));
        var before = start;
        var buttonDown = false;
        try
        {
            if (TopLevel.GetTopLevel(header) is Window owner
                && owner.TryGetPlatformHandle() is { } platformHandle)
            {
                NativeMouse.SetForegroundWindow(platformHandle.Handle);
                await Task.Delay(100).ConfigureAwait(true);
            }
            if (!NativeMouse.SetCursorPos(start.X, start.Y))
            {
                Finish("The real drag smoke test could not position the mouse pointer.");
                return false;
            }
            await Task.Delay(80).ConfigureAwait(true);
            NativeMouse.mouse_event(NativeMouse.LeftDown, 0, 0, 0, UIntPtr.Zero);
            buttonDown = true;
            await Task.Delay(40).ConfigureAwait(true);
            // Tool tabs reorder horizontally while the pointer remains inside
            // their strip. Moving vertically outside starts Dock's panel drag.
            NativeMouse.SetCursorPos(start.X + 8, start.Y + 32);
            await Task.Delay(180).ConfigureAwait(true);
            if (!dockControl.IsDraggingDock)
            {
                Finish("Dragging the shared panel header did not start Dock's real drag operation.");
                return false;
            }
            NativeMouse.SetCursorPos(target.X, target.Y);
            await Task.Delay(240).ConfigureAwait(true);
            var rightDropZone = _workspace!.GetVisualDescendants()
                .OfType<Control>()
                .Where(control => control.Classes.Contains("workspace-dock-edge-right")
                    && control.IsVisible
                    && control.IsEffectivelyVisible
                    && control.Bounds.Width > 0
                    && control.Bounds.Height > 0)
                .LastOrDefault();
            if (rightDropZone is null)
            {
                Finish("Dock did not display the host-owned right-side drop zone during a real panel drag.");
                return false;
            }
            var rightDrop = rightDropZone.PointToScreen(new Point(
                rightDropZone.Bounds.Width / 2,
                rightDropZone.Bounds.Height / 2));
            NativeMouse.SetCursorPos(rightDrop.X, rightDrop.Y);
            await Task.Delay(180).ConfigureAwait(true);
            var visibleIndicators = _desktop!.Windows
                .SelectMany(window => window.GetVisualDescendants())
                .OfType<Control>()
                .Where(control => control.Name?.EndsWith("Indicator", StringComparison.Ordinal) == true
                    && control.IsEffectivelyVisible
                    && control.Opacity > 0)
                .ToArray();
            if (visibleIndicators.Length != 1)
            {
                var details = string.Join(", ", visibleIndicators.Select(indicator =>
                    $"{indicator.Name}:{indicator.Bounds}:{indicator.GetType().Name}"));
                Finish($"A panel edge exposed {visibleIndicators.Length} simultaneous docking indicators instead of one. {details}");
                return false;
            }
            NativeMouse.mouse_event(NativeMouse.LeftUp, 0, 0, 0, UIntPtr.Zero);
            buttonDown = false;
            await Task.Delay(500).ConfigureAwait(true);
        }
        finally
        {
            if (buttonDown)
            {
                NativeMouse.mouse_event(NativeMouse.LeftUp, 0, 0, 0, UIntPtr.Zero);
            }
        }

        if (!workspace.IsPanelVisible("test.tool") || TopLevel.GetTopLevel(toolContent) is null)
        {
            Finish("A real panel drag lost the panel instead of docking it in the workspace.");
            return false;
        }
        if (_desktop!.Windows.Count != _desktopWindowCount)
        {
            Finish("Dragging a panel created a native workspace window.");
            return false;
        }
        var movedTab = workspace.GetVisualDescendants()
            .OfType<ToolTabStripItem>()
            .FirstOrDefault(candidate => candidate.DataContext is Dock.Model.Core.IDockable
            {
                Id: "test.tool"
            });
        if (movedTab is null)
        {
            Finish("A real panel drag removed the panel tab from the workspace.");
            return false;
        }
        var after = movedTab.PointToScreen(new Point(movedTab.Bounds.Width / 2, movedTab.Bounds.Height / 2));
        if (Math.Abs(after.X - before.X) >= 20)
        {
            // Continue the remaining WebView/reopen checks from a deterministic
            // layout after proving that a physical drag changed the Dock graph.
            workspace.ResetLayout();
            workspace.Show("test.tool");
            for (var attempt = 0; attempt < 20
                 && (TopLevel.GetTopLevel(toolContent) is null
                     || TopLevel.GetTopLevel(editor) is null);
                 attempt++)
            {
                await Task.Delay(100).ConfigureAwait(true);
            }
            if (TopLevel.GetTopLevel(toolContent) is null || TopLevel.GetTopLevel(editor) is null)
            {
                Finish("Resetting after a real panel drag did not restore the panel views.");
                return false;
            }
        }
        return true;
    }

    private static ToolbarCommandGroup CreateToolbarGroup(string id, string title)
    {
        var commands = new ToolbarCommandLayout
        {
            LaneExtent = 30,
            CompactMinimumWidth = 32,
            LargeMinimumWidth = 56,
            LargeMinimumDepth = 60,
            WideMinimumWidth = 96,
            WideMaximumWidth = 180,
            CommandSpacing = 2
        };
        commands.Children.Add(new Button { Content = title, Width = 72, Height = 30 });
        var group = new ToolbarCommandGroup
        {
            GroupId = id,
            Title = title,
            Child = commands,
            Background = Brushes.White,
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
        };
        group.InitializeChrome();
        var root = (Grid)group.Child!;
        var chrome = root.Children.OfType<Grid>().Single();
        chrome.Children.OfType<Grid>().Single().Height = 20;
        var options = chrome.Children.OfType<Grid>().Single().Children.OfType<Button>().Single();
        options.Width = 18;
        options.Height = 18;
        return group;
    }

    private bool VerifyToolbarGroupMenuReorder()
    {
        var toolbar = _toolbarPanel!;
        var groups = toolbar.GetVisualDescendants().OfType<ToolbarCommandGroup>().ToArray();
        if (groups.Length != 3 || toolbar.OrderedGroupIds.Count != 3)
        {
            Finish("The real Toolbar did not attach three independent command-group boxes.");
            return false;
        }
        var footer = groups[0].GetVisualDescendants().OfType<Grid>()
            .SingleOrDefault(control => control.Classes.Contains("toolbar-command-group-footer"));
        var options = footer?.Children.OfType<Button>().SingleOrDefault();
        var menu = options?.Flyout as MenuFlyout;
        var moveNext = menu?.Items.OfType<MenuItem>().LastOrDefault();
        if (footer is null || footer.Bounds.Width < 20 || options is null || moveNext?.IsEnabled != true)
        {
            Finish("The first Toolbar group did not expose its move menu in the footer.");
            return false;
        }
        moveNext.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (!toolbar.OrderedGroupIds.SequenceEqual(
                ["smoke.toolbar.second", "smoke.toolbar.first", "smoke.toolbar.third"],
                StringComparer.Ordinal))
        {
            Finish("The Toolbar group menu did not reorder whole groups.");
            return false;
        }
        return true;
    }

    private async Task<bool> VerifyToolbarDragGestureAsync()
    {
        var placements = new[]
        {
            (ClassName: "workspace-dock-edge-bottom", Placement: WorkspaceDockPlacement.Bottom),
            (ClassName: "workspace-dock-edge-left", Placement: WorkspaceDockPlacement.Left),
            (ClassName: "workspace-dock-edge-right", Placement: WorkspaceDockPlacement.Right)
        };
        foreach (var target in placements)
        {
            if (!await DragToolbarToEdgeAsync(target.ClassName, target.Placement).ConfigureAwait(true))
                return false;
            _workspace!.ResetLayout();
            _workspace.Show("test.tool");
            await Task.Delay(250).ConfigureAwait(true);
        }
        var toolbar = _toolbarContent!;
        var workspace = _workspace!;
        var toolbarOrigin = toolbar.PointToScreen(new Point(1, 1));
        var editorOrigin = _webView!.PointToScreen(new Point(1, 1));
        if (toolbarOrigin.Y >= editorOrigin.Y
            || Math.Abs(toolbar.Bounds.Width - workspace.Bounds.Width) > 4)
        {
            Finish("Resetting the Toolbar did not restore the complete top workspace edge.");
            return false;
        }
        return true;
    }

    private async Task<bool> DragToolbarToEdgeAsync(
        string edgeClass,
        WorkspaceDockPlacement placement)
    {
        await Task.Delay(250).ConfigureAwait(true);
        var workspace = _workspace!;
        var toolbarTab = workspace.GetVisualDescendants()
            .OfType<ToolTabStripItem>()
            .FirstOrDefault(candidate => candidate.DataContext is Dock.Model.Core.IDockable
            {
                Id: "tndrft.core.toolbar"
            });
        var dockControl = workspace.GetVisualDescendants().OfType<DockControl>().SingleOrDefault();
        if (toolbarTab?.FindAncestorOfType<PanelHeader>() is null || dockControl is null)
        {
            Finish("The Toolbar did not expose the shared movable panel header.");
            return false;
        }

        var start = toolbarTab.PointToScreen(new Point(
            Math.Max(toolbarTab.Bounds.Width / 2, 1),
            Math.Max(toolbarTab.Bounds.Height / 2, 1)));
        var buttonDown = false;
        try
        {
            if (TopLevel.GetTopLevel(toolbarTab)?.TryGetPlatformHandle() is { } platformHandle)
                NativeMouse.SetForegroundWindow(platformHandle.Handle);
            NativeMouse.SetCursorPos(start.X, start.Y);
            await Task.Delay(80).ConfigureAwait(true);
            NativeMouse.mouse_event(NativeMouse.LeftDown, 0, 0, 0, UIntPtr.Zero);
            buttonDown = true;
            NativeMouse.SetCursorPos(start.X + 8, start.Y + 32);
            await Task.Delay(180).ConfigureAwait(true);
            if (!dockControl.IsDraggingDock)
            {
                Finish("Dragging the Toolbar header did not start a Dock operation.");
                return false;
            }

            var rootEdges = workspace.GetVisualDescendants()
                .OfType<Control>()
                .Where(control => control.IsVisible
                    && control.FindAncestorOfType<WorkspaceDockTargetLayer>() is
                    {
                        IsWorkspaceRoot: true
                    })
                .ToArray();
            var target = rootEdges.FirstOrDefault(control => control.Classes.Contains(edgeClass));
            if (target is null
                || !WorkspaceEdgeClasses.All(name =>
                    rootEdges.Any(control => control.Classes.Contains(name))))
            {
                Finish("Dragging the Toolbar did not expose all four workspace edges.");
                return false;
            }
            if (workspace.GetVisualDescendants()
                .OfType<WorkspaceDockTargetLayer>()
                .Where(layer => layer.IsVisible)
                .Any(layer => !layer.IsWorkspaceRoot))
            {
                Finish("Dragging the Toolbar exposed panel-local docking targets.");
                return false;
            }

            var targetPoint = target.PointToScreen(new Point(
                target.Bounds.Width / 2,
                target.Bounds.Height / 2));
            if (TopLevel.GetTopLevel(target)?.Screens?.Primary is not { } targetScreen
                || !targetScreen.WorkingArea.Contains(targetPoint)
                || !NativeMouse.SetCursorPos(targetPoint.X, targetPoint.Y))
            {
                Finish($"The real Toolbar drag could not reach the {placement} target at {targetPoint}.");
                return false;
            }
            await Task.Delay(180).ConfigureAwait(true);
            NativeMouse.mouse_event(NativeMouse.LeftUp, 0, 0, 0, UIntPtr.Zero);
            buttonDown = false;
            await Task.Delay(500).ConfigureAwait(true);
        }
        finally
        {
            if (buttonDown) NativeMouse.mouse_event(NativeMouse.LeftUp, 0, 0, 0, UIntPtr.Zero);
        }

        var toolbarContent = _toolbarContent!;
        var editor = _webView!;
        var toolbarOrigin = toolbarContent.PointToScreen(new Point(1, 1));
        var editorOrigin = editor.PointToScreen(new Point(1, 1));
        var correctlyPlaced = placement switch
        {
            WorkspaceDockPlacement.Top => toolbarOrigin.Y < editorOrigin.Y,
            WorkspaceDockPlacement.Bottom => toolbarOrigin.Y > editorOrigin.Y,
            WorkspaceDockPlacement.Left => toolbarOrigin.X < editorOrigin.X,
            WorkspaceDockPlacement.Right => toolbarOrigin.X > editorOrigin.X,
            _ => false
        };
        if (!correctlyPlaced)
        {
            Finish($"Dropping the Toolbar on {placement} did not move the structural edge band.");
            return false;
        }
        var isHorizontal = placement is WorkspaceDockPlacement.Top or WorkspaceDockPlacement.Bottom;
        if (isHorizontal && Math.Abs(toolbarContent.Bounds.Width - workspace.Bounds.Width) > 4
            || !isHorizontal && toolbarContent.Bounds.Height < workspace.Bounds.Height * 0.7
            || !isHorizontal && Math.Abs(toolbarContent.Bounds.Width - 220) > 40)
        {
            Finish($"The {placement}-docked Toolbar did not occupy the complete workspace edge.");
            return false;
        }
        return true;
    }

    private static class NativeMouse
    {
        public const uint LeftDown = 0x0002;
        public const uint LeftUp = 0x0004;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        public static extern void mouse_event(
            uint flags,
            uint dx,
            uint dy,
            uint data,
            UIntPtr extraInfo);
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
        var widthBeforeHide = toolContent.Bounds.Width;
        _workspace!.Hide("test.tool");
        _workspace.Show("test.tool");
        await Task.Delay(300).ConfigureAwait(true);
        if (TopLevel.GetTopLevel(_toolContent) is null)
        {
            Finish("The workspace could not reopen a hidden panel.");
            return;
        }
        if (Math.Abs(_toolContent!.Bounds.Width - widthBeforeHide) > 8)
        {
            Finish(
                "The workspace did not restore a hidden panel at its previous width. "
                + $"before={widthBeforeHide}, after={_toolContent.Bounds.Width}.");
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
            _navigationCompletionCount++;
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
                "Dock workspace rendered and reopened real panel content; the native WebView loaded and printed the packaged editor.");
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
        _editorLifecycle?.Dispose();
        _editorLifecycle = null;
        Dispose();
        if (_layoutPath is not null)
        {
            try
            {
                File.Delete(_layoutPath);
            }
            catch (IOException)
            {
                Console.Error.WriteLine($"The smoke-test layout artifact could not be deleted: {_layoutPath}");
            }
        }
        _desktop?.Shutdown();
    }

    public void Dispose()
    {
        _toolbarPanel?.Dispose();
        _toolbarPanel = null;
        _workspace?.Dispose();
        _workspace = null;
        GC.SuppressFinalize(this);
    }

    private void RegisterPanel(
        string id,
        string title,
        WorkspaceDockPlacement placement,
        double proportion,
        double minimumWidth,
        double minimumHeight,
        WorkspacePanelCapabilities capabilities,
        Control content)
    {
        var allowedPlacements = capabilities.HasFlag(WorkspacePanelCapabilities.IsWorkspaceEdgeBand)
            ? new[]
            {
                WorkspaceDockPlacement.Left,
                WorkspaceDockPlacement.Right,
                WorkspaceDockPlacement.Top,
                WorkspaceDockPlacement.Bottom
            }
            : new[]
            {
                WorkspaceDockPlacement.Left,
                WorkspaceDockPlacement.Right,
                WorkspaceDockPlacement.Top,
                WorkspaceDockPlacement.Bottom,
                WorkspaceDockPlacement.Center
            };
        _workspace!.Register(new PanelRegistration(
            new PanelInstance(
                new PanelDefinition(id, title, minimumWidth, minimumHeight),
                content,
                new NoopLifetime()),
            new PanelHostingPolicy(
                PanelHostingMode.Workspace,
                placement,
                allowedPlacements,
                capabilities,
                proportion)));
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
