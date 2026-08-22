using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MERD.Kernel;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Hyperlinks;

internal sealed class HyperlinksPanel : UserControl, IDisposable
{
    private readonly PluginContext _context;
    private readonly TextBox _search = new() { PlaceholderText = "Search hyperlinks and anchors…" };
    private readonly ListBox _list = new();
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ObservableCollection<HyperlinkItem> _visibleItems = [];
    private HyperlinkItem[] _allItems = [];
    private bool _disposed;

    public HyperlinksPanel(PluginContext context)
    {
        _context = context;
        _list.ItemsSource = _visibleItems;
        _list.SelectionChanged += OnSelectionChanged;
        _search.TextChanged += OnSearchChanged;

        var navigate = new Button { Content = "Navigate" };
        navigate.Click += OnNavigateClick;
        var edit = new Button { Content = "Edit…" };
        edit.Click += OnEditClick;
        var remove = new Button { Content = "Remove" };
        remove.Click += OnRemoveClick;
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { navigate, edit, remove }
        };

        Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(10),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Hyperlinks", FontSize = 18 },
                new TextBlock
                {
                    Text = "Manage page links, external URLs and named anchors.",
                    TextWrapping = TextWrapping.Wrap
                },
                _search,
                _summary,
                _list,
                actions,
                _status
            }
        };
        _context.Documents.Changed += OnDocumentChanged;
        _ = RefreshAsync();
    }

    private void OnDocumentChanged(object? sender, PluginDocumentChangedEventArgs e)
    {
        if (e.Changes.AffectsEntireDocument
            || e.Changes.StructureChanged
            || e.Changes.ContentIds.Count != 0)
        {
            _ = RefreshAsync();
        }
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
        => ApplyFilter();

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
        try
        {
            var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
            _allItems = BuildItems(snapshot);
            ApplyFilter();
            _status.Text = _allItems.Length == 0
                ? "No hyperlinks or named anchors in this document."
                : "Select an item to manage it.";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "refresh hyperlinks panel");
            _status.Text = "The hyperlink list could not be refreshed.";
        }
    }

    private void ApplyFilter()
    {
        var query = _search.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(query)
            ? _allItems
            : _allItems.Where(item => item.SearchText.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        _visibleItems.Clear();
        foreach (var item in filtered) _visibleItems.Add(item);
        _summary.Text = filtered.Length == _allItems.Length
            ? $"{_allItems.Length} hyperlink{(_allItems.Length == 1 ? string.Empty : "s")}"
            : $"{filtered.Length} of {_allItems.Length} hyperlinks";
    }

    private async Task NavigateAsync(HyperlinkItem item)
    {
        var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
        if (item.Value is { Kind: "link", Target: "url" })
        {
            var result = await _context.Interactions.OpenExternalUriAsync(
                item.Value.Url,
                _context.ShutdownToken);
            SetOperationStatus(result);
            return;
        }

        var target = ResolveNavigationTarget(item, snapshot);
        if (target is null)
        {
            _status.Text = "The target is no longer present in the document.";
            return;
        }
        await NavigateAndRevealAsync(target.Value.PageNodeId, target.Value.AnnotationId);
    }

    private async Task EditAsync(HyperlinkItem item)
    {
        if (item.Value is null) return;
        var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
        var payload = await PromptEditedPayloadAsync(item, snapshot);
        if (payload is null) return;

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
        if (!confirmed) return;

        var result = await _context.Editor.ExecuteAsync(new RemovePluginInlineMarkRequest(
            item.AnnotationId), _context.ShutdownToken);
        SetOperationStatus(result);
        if (result.Succeeded) await RefreshAsync();
    }

    private async ValueTask<PluginPayload?> PromptEditedPayloadAsync(
        HyperlinkItem item,
        PluginDocumentSnapshot snapshot)
    {
        if (item.Value is { Kind: "anchor" })
        {
            var name = await _context.Interactions.PromptAsync(
                new PluginPromptRequest("Anchor name", item.Value.Name, "Edit Named Anchor"),
                _context.ShutdownToken);
            name = HyperlinkPayload.NormalizeName(name);
            return name.Length is > 0 and <= HyperlinkPayload.MaxNameLength
                ? HyperlinkPayload.Anchor(item.AnnotationId, name)
                : null;
        }

        if (item.Value is { Target: "url" })
        {
            var url = await _context.Interactions.PromptAsync(
                new PluginPromptRequest("URL", item.Value.Url, "Edit External Hyperlink"),
                _context.ShutdownToken);
            return string.IsNullOrWhiteSpace(url) ? null : HyperlinkPayload.LinkToUrl(url.Trim());
        }

        if (item.Value is { Target: "page" })
        {
            var page = await PromptPageAsync(snapshot, item.Value.PageNodeId);
            return page is null ? null : HyperlinkPayload.LinkToPage(page.Value);
        }

        if (item.Value is { Target: "anchor" })
        {
            var target = await PromptAnchorAsync(snapshot, item.Value.AnchorId, item.Value.AnchorName);
            return target is null ? null : HyperlinkPayload.LinkToAnchor(target.Id, target.Name);
        }
        return null;
    }

    private async ValueTask<Guid?> PromptPageAsync(
        PluginDocumentSnapshot snapshot,
        Guid? currentPage)
    {
        var pages = EnumeratePages(snapshot.Nodes).ToArray();
        var value = await _context.Interactions.PromptAsync(
            new PluginPromptRequest(
                $"Page title or identifier (available: {string.Join(", ", pages.Select(page => page.Title))})",
                currentPage?.ToString("D") ?? string.Empty,
                "Edit Page Hyperlink"),
            _context.ShutdownToken);
        var page = ResolvePage(pages, value);
        return page?.NodeId;
    }

    private async ValueTask<AnchorTarget?> PromptAnchorAsync(
        PluginDocumentSnapshot snapshot,
        Guid? currentAnchor,
        string currentName)
    {
        var value = await _context.Interactions.PromptAsync(
            new PluginPromptRequest(
                "Anchor name or identifier",
                currentName,
                "Edit Anchor Hyperlink"),
            _context.ShutdownToken);
        if (Guid.TryParse(value?.Trim(), out var id))
        {
            var byId = FindAnchor(snapshot, id);
            return byId;
        }
        return FindAnchor(snapshot, value);
    }

    private async Task NavigateAndRevealAsync(Guid pageNodeId, Guid annotationId)
    {
        var selected = await _context.Documents.ExecuteAsync(
            new SelectPluginPageRequest(pageNodeId),
            _context.ShutdownToken);
        if (!selected.Succeeded)
        {
            SetOperationStatus(selected);
            return;
        }
        var revealed = await _context.Editor.ExecuteAsync(
            new RevealPluginAnnotationRequest(pageNodeId, annotationId),
            _context.ShutdownToken);
        SetOperationStatus(revealed);
    }

    private static (Guid PageNodeId, Guid AnnotationId)? ResolveNavigationTarget(
        HyperlinkItem item,
        PluginDocumentSnapshot snapshot)
    {
        if (item.Value is { Kind: "anchor" })
            return (item.PageNodeId, item.AnnotationId);
        if (item.Value is { Target: "page", PageNodeId: Guid pageNodeId })
            return (pageNodeId, item.AnnotationId);
        if (item.Value is { Target: "anchor", AnchorId: Guid anchorId })
        {
            var anchor = FindAnchor(snapshot, anchorId);
            return anchor is null ? null : (anchor.PageNodeId, anchor.Id);
        }
        return null;
    }

    private static AnchorTarget? FindAnchor(PluginDocumentSnapshot snapshot, Guid id)
        => snapshot.InlineAnnotations
            .Where(annotation => annotation.AnnotationId == id
                && HyperlinkPayload.TryRead(annotation.Payload, out var value)
                && value.Kind == "anchor")
            .Select(annotation => new AnchorTarget(annotation.AnnotationId, annotation.PageNodeId, annotation.Text))
            .FirstOrDefault();

    private static AnchorTarget? FindAnchor(PluginDocumentSnapshot snapshot, string? name)
    {
        var normalized = HyperlinkPayload.NormalizeName(name);
        if (normalized.Length == 0) return null;
        return snapshot.InlineAnnotations
            .Where(annotation => HyperlinkPayload.TryRead(annotation.Payload, out var value)
                && value.Kind == "anchor"
                && string.Equals(value.Name, normalized, StringComparison.OrdinalIgnoreCase))
            .Select(annotation => new AnchorTarget(annotation.AnnotationId, annotation.PageNodeId, normalized))
            .FirstOrDefault();
    }

    private void SetOperationStatus(PluginOperationResult result)
        => _status.Text = result.Succeeded ? "Operation completed." : result.Error ?? "Operation failed.";

    private async Task RunPanelOperationAsync(string operation, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, operation);
            _status.Text = "The operation could not be completed.";
        }
    }

    private static HyperlinkItem[] BuildItems(PluginDocumentSnapshot snapshot)
    {
        var pages = EnumeratePages(snapshot.Nodes).ToDictionary(page => page.NodeId);
        return snapshot.InlineAnnotations
            .Where(annotation => string.Equals(annotation.PluginId, HyperlinksPlugin.PluginId, StringComparison.Ordinal)
                && string.Equals(annotation.TypeId, HyperlinkPayload.TypeId, StringComparison.Ordinal))
            .GroupBy(annotation => annotation.AnnotationId)
            .Select(group =>
            {
                var first = group.First();
                var valid = HyperlinkPayload.TryRead(first.Payload, out var value);
                var display = valid ? Describe(value, pages) : "Unavailable hyperlink";
                var source = string.Concat(group.Select(annotation => annotation.Text));
                var location = pages.TryGetValue(first.PageNodeId, out var page) ? page.Title : "Unknown page";
                return new HyperlinkItem(
                    first.AnnotationId,
                    first.PageNodeId,
                    first.Payload,
                    valid ? value : null,
                    display,
                    location,
                    source,
                    group.Count());
            })
            .OrderBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string Describe(HyperlinkValue value, IReadOnlyDictionary<Guid, PageItem> pages)
        => value.Kind == "anchor"
            ? $"Anchor · {value.Name}"
            : value.Target switch
            {
                "url" => $"URL · {value.Url}",
                "page" when value.PageNodeId is Guid id && pages.TryGetValue(id, out var page)
                    => $"Page · {page.Title}",
                "page" => "Page · missing target",
                "anchor" => $"Anchor link · {(value.AnchorName.Length > 0
                    ? value.AnchorName
                    : value.AnchorId?.ToString("D") ?? "missing")}",
                _ => "Unknown hyperlink"
            };

    private static IEnumerable<PageItem> EnumeratePages(IEnumerable<PluginDocumentNodeSnapshot> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.Kind == PluginDocumentNodeKind.Page)
                yield return new PageItem(node.NodeId, node.Title);
            foreach (var child in EnumeratePages(node.Children))
                yield return child;
        }
    }

    private static PageItem? ResolvePage(IEnumerable<PageItem> pages, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (Guid.TryParse(value.Trim(), out var id))
            return pages.FirstOrDefault(page => page.NodeId == id);
        return pages.FirstOrDefault(page => string.Equals(
            page.Title.Trim(), value.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _context.Documents.Changed -= OnDocumentChanged;
        _list.SelectionChanged -= OnSelectionChanged;
        _search.TextChanged -= OnSearchChanged;
    }

    private sealed record PageItem(Guid NodeId, string Title);

    private sealed record AnchorTarget(Guid Id, Guid PageNodeId, string Name);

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
        public string SearchText
            => $"{DisplayName} {Location} {SourceText} {Payload.ToJson()}";

        public string Description
            => $"{DisplayName}\n{Location} · “{SourceText}” · {Occurrences} occurrence(s)";

        public override string ToString()
            => $"{DisplayName}\n{Location} · “{SourceText}” · {Occurrences} occurrence(s)";
    }
}
