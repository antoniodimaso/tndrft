using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MERD.Kernel;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Hyperlinks;

internal sealed class HyperlinksPanel :
    UserControl,
    IDisposable,
    IPluginPanelHeaderActionProvider
{
    private readonly PluginContext _context;
    private readonly HyperlinkPanelCoordinator _coordinator;
    private readonly TextBox _search = new() { PlaceholderText = "Search hyperlinks and bookmarks…" };
    private readonly ListBox _list = new();
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ObservableCollection<HyperlinkItem> _visibleItems = [];
    private readonly Grid _manageView = new();
    private readonly StackPanel _creationView = new() { Margin = new Thickness(10), Spacing = 8, IsVisible = false };
    private readonly TextBlock _creationTitle = new() { FontSize = 16, FontWeight = FontWeight.SemiBold };
    private readonly TextBox _value = new();
    private readonly TextBox _displayText = new();
    private readonly TextBox _targetSearch = new() { PlaceholderText = "Search…" };
    private readonly ListBox _targetList = new() { MaxHeight = 240 };
    private readonly ObservableCollection<object> _visibleTargets = [];
    private readonly StackPanel _creationFields = new() { Spacing = 7 };
    private HyperlinkItem[] _allItems = [];
    private object[] _allTargets = [];
    private PluginDocumentSnapshot? _creationSnapshot;
    private PluginEditorSelectionSnapshot? _creationSelection;
    private HyperlinkCreationMode? _creationMode;
    private readonly object _refreshRequestGate = new();
    private Task? _refreshLoop;
    private long _refreshRequestVersion;
    private long _builtRevision = -1;
    private bool _refreshRequested;
    private bool _disposed;

    public HyperlinksPanel(PluginContext context, HyperlinkPanelCoordinator coordinator)
    {
        _context = context;
        _coordinator = coordinator;
        _list.ItemsSource = _visibleItems;
        _targetList.ItemsSource = _visibleTargets;
        _list.SelectionChanged += OnSelectionChanged;
        _search.TextChanged += OnSearchChanged;
        _targetSearch.TextChanged += OnTargetSearchChanged;
        Content = BuildView();
        _context.Documents.Changed += OnDocumentChanged;
        _coordinator.CreationRequested += OnCreationRequested;
        _ = RefreshAsync();
        if (_coordinator.ConsumePendingMode() is { } pending) _ = StartCreationAsync(pending);
    }

    public Control CreateHeaderAction()
    {
        var flyout = new MenuFlyout();
        AddCreationMenuItem(flyout, "New external link", HyperlinkCreationMode.ExternalLink);
        AddCreationMenuItem(flyout, "New page link", HyperlinkCreationMode.PageLink);
        AddCreationMenuItem(flyout, "New bookmark link", HyperlinkCreationMode.BookmarkLink);
        flyout.Items.Add(new Separator());
        AddCreationMenuItem(flyout, "New bookmark", HyperlinkCreationMode.Bookmark);
        var button = LinkButton("+", "Hyperlink actions");
        button.FontSize = 16;
        button.MinWidth = 20;
        button.Flyout = flyout;
        return button;
    }

    private Grid BuildView()
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children =
            {
                ActionButton("Navigate", OnNavigateClick),
                ActionButton("Edit…", OnEditClick),
                ActionButton("Remove", OnRemoveClick)
            }
        };
        _manageView.RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto");
        _manageView.Margin = new Thickness(10);
        _manageView.RowSpacing = 8;
        _manageView.Children.Add(new TextBlock
        {
            Text = "Manage external links, page links and named bookmarks.",
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetRow(_search, 1);
        _manageView.Children.Add(_search);
        Grid.SetRow(_list, 2);
        _manageView.Children.Add(_list);
        Grid.SetRow(_summary, 3);
        _manageView.Children.Add(_summary);
        Grid.SetRow(actions, 4);
        _manageView.Children.Add(actions);

        var create = ActionButton("Create", OnCreateClick);
        var cancel = ActionButton("Cancel", OnCancelCreationClick);
        _creationView.Children.Add(_creationTitle);
        _creationView.Children.Add(_creationFields);
        _creationView.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { create, cancel }
        });

        var views = new Grid();
        views.Children.Add(_manageView);
        views.Children.Add(_creationView);
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        root.Children.Add(views);
        Grid.SetRow(_status, 1);
        _status.Margin = new Thickness(10, 4, 10, 8);
        root.Children.Add(_status);
        return root;
    }

    private void AddCreationMenuItem(MenuFlyout flyout, string label, HyperlinkCreationMode mode)
    {
        var item = new MenuItem { Header = label, Tag = mode };
        item.Click += (_, _) => _coordinator.Request(mode);
        flyout.Items.Add(item);
    }

    private static Button LinkButton(string text, string tooltip)
    {
        var button = new Button
        {
            Content = new TextBlock { Text = text, Foreground = Brushes.DodgerBlue },
            Padding = new Thickness(3, 0),
            MinHeight = 20,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0)
        };
        ToolTip.SetTip(button, tooltip);
        return button;
    }

    private static Button ActionButton(
        string text,
        EventHandler<Avalonia.Interactivity.RoutedEventArgs> handler)
    {
        var button = LinkButton(text, text);
        button.Click += handler;
        return button;
    }

    private void OnCreationRequested(object? sender, HyperlinkCreationMode mode)
        => Dispatcher.UIThread.Post(() => _ = StartCreationAsync(mode));

    private async Task StartCreationAsync(HyperlinkCreationMode mode)
    {
        try
        {
            var selectionResult = await _context.Editor.GetSelectionAsync(_context.ShutdownToken);
            if (!selectionResult.Succeeded || selectionResult.Value is null)
            {
                _status.Text = selectionResult.Error ?? "The editor selection is unavailable.";
                return;
            }
            if (mode == HyperlinkCreationMode.Bookmark
                && (selectionResult.Value.IsCollapsed || selectionResult.Value.Text.Length == 0))
            {
                _status.Text = "Select existing text before creating a bookmark.";
                return;
            }

            _creationSnapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
            _creationSelection = selectionResult.Value;
            _creationMode = mode;
            _creationFields.Children.Clear();
            _value.Text = string.Empty;
            _displayText.Text = string.Empty;
            _targetSearch.Text = string.Empty;
            _targetList.SelectedItem = null;
            _allTargets = [];

            switch (mode)
            {
                case HyperlinkCreationMode.ExternalLink:
                    _creationTitle.Text = "New external link";
                    AddField("URL", _value);
                    _value.Text = "https://";
                    break;
                case HyperlinkCreationMode.PageLink:
                    _creationTitle.Text = "New page link";
                    AddTargetFields(HyperlinkWorkflow.Pages(_creationSnapshot).Cast<object>().ToArray(), "Search pages");
                    break;
                case HyperlinkCreationMode.BookmarkLink:
                    _creationTitle.Text = "New bookmark link";
                    AddTargetFields(HyperlinkWorkflow.Bookmarks(_creationSnapshot).Cast<object>().ToArray(), "Search bookmarks");
                    break;
                case HyperlinkCreationMode.Bookmark:
                    _creationTitle.Text = "New bookmark";
                    AddField("Bookmark name", _value);
                    break;
            }
            if (mode != HyperlinkCreationMode.Bookmark && selectionResult.Value.IsCollapsed)
                AddField("Text to display", _displayText);

            _manageView.IsVisible = false;
            _creationView.IsVisible = true;
            _status.Text = selectionResult.Value.IsCollapsed
                ? "Enter the link details and display text."
                : $"The selected text will remain unchanged: “{selectionResult.Value.Text}”";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "start hyperlink creation");
            _status.Text = "The hyperlink form could not be opened.";
        }
    }

    private void AddField(string label, Control field)
    {
        _creationFields.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold });
        _creationFields.Children.Add(field);
    }

    private void AddTargetFields(object[] targets, string placeholder)
    {
        _allTargets = targets;
        _targetSearch.PlaceholderText = placeholder;
        AddField("Target", _targetSearch);
        _creationFields.Children.Add(_targetList);
        ApplyTargetFilter();
    }

    private async void OnCreateClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        => await RunPanelOperationAsync("create hyperlink", CreateAsync);

    private async Task CreateAsync()
    {
        if (_creationMode is not { } mode
            || _creationSnapshot is null
            || _creationSelection is null) return;
        var value = mode switch
        {
            HyperlinkCreationMode.PageLink when _targetList.SelectedItem is HyperlinkPageTarget page
                => page.NodeId.ToString("D"),
            HyperlinkCreationMode.BookmarkLink when _targetList.SelectedItem is HyperlinkBookmarkTarget bookmark
                => bookmark.TargetId.ToString("D"),
            _ => _value.Text ?? string.Empty
        };
        var result = await HyperlinkWorkflow.CreateAsync(
            _context,
            _creationSnapshot,
            _creationSelection,
            mode,
            value,
            _displayText.Text,
            _context.ShutdownToken);
        if (!result.Succeeded)
        {
            _status.Text = result.Error ?? "The hyperlink could not be created.";
            return;
        }
        ShowManagement();
        _status.Text = mode == HyperlinkCreationMode.Bookmark
            ? "Bookmark created."
            : "Hyperlink created.";
        await RefreshAsync();
    }

    private void OnCancelCreationClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ShowManagement();
        _status.Text = "Creation cancelled.";
    }

    private void ShowManagement()
    {
        _creationMode = null;
        _creationSnapshot = null;
        _creationSelection = null;
        _creationView.IsVisible = false;
        _manageView.IsVisible = true;
    }

    private void OnDocumentChanged(object? sender, PluginDocumentChangedEventArgs eventArgs)
    {
        if (eventArgs.Changes.AffectsEntireDocument
            || eventArgs.Changes.StructureChanged
            || eventArgs.Changes.ContentIds.Count != 0
            || eventArgs.Changes.PageIds.Count != 0)
            Dispatcher.UIThread.Post(() => _ = RefreshAsync());
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) => ApplyFilter();
    private void OnTargetSearchChanged(object? sender, TextChangedEventArgs e) => ApplyTargetFilter();

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
        => _status.Text = _list.SelectedItem is HyperlinkItem item
            ? item.Description
            : "Select an item to navigate, edit or remove it.";

    private async void OnNavigateClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_list.SelectedItem is HyperlinkItem item)
            await RunPanelOperationAsync("navigate hyperlink", () => NavigateAsync(item));
    }

    private async void OnEditClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_list.SelectedItem is HyperlinkItem item)
            await RunPanelOperationAsync("edit hyperlink", () => EditAsync(item));
    }

    private async void OnRemoveClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_list.SelectedItem is HyperlinkItem item)
            await RunPanelOperationAsync("remove hyperlink", () => RemoveAsync(item));
    }

    private async Task RefreshAsync()
    {
        Task refreshLoop;
        lock (_refreshRequestGate)
        {
            if (_disposed) return;
            _refreshRequested = true;
            _refreshRequestVersion++;
            refreshLoop = _refreshLoop ??= ProcessRefreshQueueAsync();
        }
        await refreshLoop.ConfigureAwait(true);
    }

    private async Task ProcessRefreshQueueAsync()
    {
        try
        {
            await Task.Yield();
            while (true)
            {
                long requestVersion;
                lock (_refreshRequestGate)
                {
                    if (!_refreshRequested) return;
                    _refreshRequested = false;
                    requestVersion = _refreshRequestVersion;
                }

                try
                {
                    var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
                    HyperlinkItem[] items;
                    lock (_refreshRequestGate)
                    {
                        items = snapshot.Revision == _builtRevision
                            ? _allItems
                            : BuildItems(snapshot);
                    }
                    lock (_refreshRequestGate)
                    {
                        if (_disposed || _refreshRequested || requestVersion != _refreshRequestVersion)
                            continue;
                        _allItems = items;
                        _builtRevision = snapshot.Revision;
                        ApplyFilter();
                        if (_allItems.Length == 0)
                            _status.Text = "No hyperlinks or bookmarks in this document.";
                    }
                }
                catch (OperationCanceledException) when (_context.ShutdownToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    _context.Logger.LogError(exception, "refresh hyperlinks panel");
                    _status.Text = "The hyperlink list could not be refreshed.";
                }
            }
        }
        finally
        {
            lock (_refreshRequestGate)
            {
                _refreshLoop = null;
                if (_refreshRequested && !_disposed)
                    _refreshLoop = ProcessRefreshQueueAsync();
            }
        }
    }

    private void ApplyFilter()
    {
        var query = _search.Text?.Trim() ?? string.Empty;
        var filtered = query.Length == 0
            ? _allItems
            : _allItems.Where(item => item.SearchText.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        _visibleItems.Clear();
        foreach (var item in filtered) _visibleItems.Add(item);
        _summary.Text = filtered.Length == _allItems.Length
            ? $"{_allItems.Length} item{(_allItems.Length == 1 ? string.Empty : "s")}"
            : $"{filtered.Length} of {_allItems.Length} items";
    }

    private void ApplyTargetFilter()
    {
        var query = _targetSearch.Text?.Trim() ?? string.Empty;
        _visibleTargets.Clear();
        foreach (var item in _allTargets.Where(item => query.Length == 0 || TargetSearchText(item)
                     .Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            _visibleTargets.Add(item);
    }

    private static string TargetSearchText(object item) => item switch
    {
        HyperlinkPageTarget page => page.SearchText,
        HyperlinkBookmarkTarget bookmark => bookmark.SearchText,
        _ => item.ToString() ?? string.Empty
    };

    private async Task NavigateAsync(HyperlinkItem item)
    {
        var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
        if (item.Value is { Kind: "link", Target: "url" })
        {
            SetOperationStatus(await _context.Interactions.OpenExternalUriAsync(
                item.Value.Url, _context.ShutdownToken));
            return;
        }

        NavigationTarget? target = item.Value switch
        {
            { Kind: "anchor" } => new NavigationTarget(item.PageNodeId, item.AnnotationId),
            { Kind: "link", Target: "page", PageNodeId: Guid pageNodeId }
                => new NavigationTarget(pageNodeId, null),
            { Kind: "link", Target: "anchor", AnchorId: Guid bookmarkId }
                => HyperlinkWorkflow.Bookmarks(snapshot).FirstOrDefault(bookmark => bookmark.TargetId == bookmarkId)
                    is { } bookmark
                    ? new NavigationTarget(bookmark.PageNodeId, bookmark.AnnotationId)
                    : null,
            _ => null
        };
        if (target is null)
        {
            _status.Text = "The target is no longer present in the document.";
            return;
        }
        await SelectAndRevealAsync(target.PageNodeId, target.AnnotationId);
    }

    private async Task EditAsync(HyperlinkItem item)
    {
        if (item.Value is null) return;
        var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
        var payload = await PromptEditedPayloadAsync(item, snapshot);
        if (payload is null) return;
        if (!await SelectPageAsync(item.PageNodeId)) return;
        var result = await _context.Editor.ExecuteAsync(new UpdatePluginInlineMarkRequest(
            item.AnnotationId,
            HyperlinkPayload.TypeId,
            HyperlinkPayload.CurrentSchemaVersion,
            payload), _context.ShutdownToken);
        SetOperationStatus(result);
        if (result.Succeeded) await RefreshAsync();
    }

    private async Task RemoveAsync(HyperlinkItem item)
    {
        var confirmed = await _context.Interactions.ConfirmAsync(
            $"Remove “{item.DisplayName}” from all occurrences?",
            "Remove Hyperlink",
            _context.ShutdownToken);
        if (!confirmed || !await SelectPageAsync(item.PageNodeId)) return;
        var result = await _context.Editor.ExecuteAsync(
            new RemovePluginInlineMarkRequest(item.AnnotationId), _context.ShutdownToken);
        SetOperationStatus(result);
        if (result.Succeeded) await RefreshAsync();
    }

    private async ValueTask<PluginPayload?> PromptEditedPayloadAsync(
        HyperlinkItem item,
        PluginDocumentSnapshot snapshot)
    {
        if (item.Value is { Kind: "anchor" })
        {
            var name = HyperlinkPayload.NormalizeName(await _context.Interactions.PromptAsync(
                new PluginPromptRequest("Bookmark name", item.Value.Name, "Edit Bookmark"),
                _context.ShutdownToken));
            if (name.Length is 0 or > HyperlinkPayload.MaxNameLength) return null;
            if (!HyperlinkWorkflow.IsBookmarkNameAvailable(snapshot, name, item.AnnotationId))
            {
                _status.Text = "Bookmark names must be unique in the document.";
                return null;
            }
            return HyperlinkPayload.Anchor(item.Value.AnchorId ?? item.AnnotationId, name);
        }
        if (item.Value is { Target: "url" })
        {
            var url = await _context.Interactions.PromptAsync(
                new PluginPromptRequest("URL", item.Value.Url, "Edit External Link"),
                _context.ShutdownToken);
            return string.IsNullOrWhiteSpace(url) ? null : HyperlinkPayload.LinkToUrl(url.Trim());
        }
        if (item.Value is { Target: "page" })
        {
            var pages = HyperlinkWorkflow.Pages(snapshot);
            var value = await _context.Interactions.PromptAsync(new PluginPromptRequest(
                $"Page path, title or identifier ({string.Join(", ", pages.Select(page => page.Path))})",
                item.Value.PageNodeId?.ToString("D") ?? string.Empty,
                "Edit Page Link"), _context.ShutdownToken);
            var page = ResolvePage(pages, value);
            return page is null ? null : HyperlinkPayload.LinkToPage(page.NodeId);
        }
        if (item.Value is { Target: "anchor" })
        {
            var bookmarks = HyperlinkWorkflow.Bookmarks(snapshot);
            var value = await _context.Interactions.PromptAsync(new PluginPromptRequest(
                "Bookmark name or identifier",
                item.Value.AnchorName,
                "Edit Bookmark Link"), _context.ShutdownToken);
            var bookmark = ResolveBookmark(bookmarks, value);
            return bookmark is null ? null : HyperlinkPayload.LinkToAnchor(bookmark.TargetId, bookmark.Name);
        }
        return null;
    }

    private async Task SelectAndRevealAsync(Guid pageNodeId, Guid? annotationId)
    {
        if (!await SelectPageAsync(pageNodeId)) return;
        if (annotationId is null)
        {
            _status.Text = "Page selected.";
            return;
        }
        SetOperationStatus(await _context.Editor.ExecuteAsync(new RevealPluginAnnotationRequest(
            pageNodeId, annotationId.Value), _context.ShutdownToken));
    }

    private async ValueTask<bool> SelectPageAsync(Guid pageNodeId)
    {
        var result = await _context.Documents.ExecuteAsync(
            new SelectPluginPageRequest(pageNodeId), _context.ShutdownToken);
        SetOperationStatus(result);
        return result.Succeeded;
    }

    private void SetOperationStatus(PluginOperationResult result)
        => _status.Text = result.Succeeded ? "Operation completed." : result.Error ?? "Operation failed.";

    private async Task RunPanelOperationAsync(string operation, Func<Task> action)
    {
        try { await action(); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, operation);
            _status.Text = "The operation could not be completed.";
        }
    }

    private static HyperlinkItem[] BuildItems(PluginDocumentSnapshot snapshot)
    {
        var pages = HyperlinkWorkflow.Pages(snapshot).ToDictionary(page => page.NodeId);
        var bookmarks = HyperlinkWorkflow.Bookmarks(snapshot).ToDictionary(bookmark => bookmark.TargetId);
        return snapshot.InlineAnnotations
            .Where(annotation => string.Equals(annotation.PluginId, HyperlinksPlugin.PluginId, StringComparison.Ordinal)
                && string.Equals(annotation.TypeId, HyperlinkPayload.TypeId, StringComparison.Ordinal))
            .GroupBy(annotation => annotation.AnnotationId)
            .Select(group =>
            {
                var first = group.First();
                var valid = HyperlinkPayload.TryRead(first.Payload, out var value);
                var display = valid ? Describe(value, pages, bookmarks) : "Unavailable hyperlink";
                var source = string.Concat(group.Select(annotation => annotation.Text));
                var location = pages.TryGetValue(first.PageNodeId, out var page) ? page.Path : "Unknown page";
                return new HyperlinkItem(
                    first.AnnotationId, first.PageNodeId, first.Payload,
                    valid ? value : null, display, location, source, group.Count());
            })
            .OrderBy(item => item.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    private static string Describe(
        HyperlinkValue value,
        Dictionary<Guid, HyperlinkPageTarget> pages,
        Dictionary<Guid, HyperlinkBookmarkTarget> bookmarks)
        => value.Kind == "anchor"
            ? $"Bookmark · {value.Name}"
            : value.Target switch
            {
                "url" => $"URL · {value.Url}",
                "page" when value.PageNodeId is Guid id && pages.TryGetValue(id, out var page)
                    => $"Page · {page.Path}",
                "page" => "Page · missing target",
                "anchor" when value.AnchorId is Guid id && bookmarks.TryGetValue(id, out var bookmark)
                    => $"Bookmark link · {bookmark.Name}",
                "anchor" => "Bookmark link · missing target",
                _ => "Unknown hyperlink"
            };

    private static HyperlinkPageTarget? ResolvePage(
        IEnumerable<HyperlinkPageTarget> pages,
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (Guid.TryParse(value.Trim(), out var id)) return pages.FirstOrDefault(page => page.NodeId == id);
        return pages.FirstOrDefault(page => string.Equals(page.Path, value.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? pages.FirstOrDefault(page => string.Equals(page.Title, value.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static HyperlinkBookmarkTarget? ResolveBookmark(
        IEnumerable<HyperlinkBookmarkTarget> bookmarks,
        string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (Guid.TryParse(value.Trim(), out var id))
            return bookmarks.FirstOrDefault(bookmark => bookmark.TargetId == id);
        var key = HyperlinkPayload.NormalizeNameKey(value);
        return bookmarks.FirstOrDefault(bookmark => HyperlinkPayload.NormalizeNameKey(bookmark.Name) == key);
    }

    public void Dispose()
    {
        lock (_refreshRequestGate)
        {
            if (_disposed) return;
            _disposed = true;
            _refreshRequested = false;
        }
        _context.Documents.Changed -= OnDocumentChanged;
        _coordinator.CreationRequested -= OnCreationRequested;
        _list.SelectionChanged -= OnSelectionChanged;
        _search.TextChanged -= OnSearchChanged;
        _targetSearch.TextChanged -= OnTargetSearchChanged;
    }

    private sealed record NavigationTarget(Guid PageNodeId, Guid? AnnotationId);

    private sealed record HyperlinkItem(
        Guid AnnotationId,
        Guid PageNodeId,
        PluginPayload Payload,
        HyperlinkValue? Value,
        string DisplayName,
        string Location,
        string SourceText,
        int Occurrences)
    {
        public string SearchText => $"{DisplayName} {Location} {SourceText} {Payload.ToJson()}";
        public string Description
            => $"{DisplayName}\n{Location} · “{SourceText}” · {Occurrences} occurrence(s)";
        public override string ToString() => Description;
    }
}
