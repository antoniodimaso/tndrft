using MERD.Kernel;
using MERD.Plugin.SDK;
using System.Runtime.CompilerServices;

namespace MERD.Plugin.Hyperlinks;

internal enum HyperlinkCreationMode
{
    ExternalLink,
    PageLink,
    BookmarkLink,
    Bookmark
}

internal sealed class HyperlinkPanelCoordinator
{
    private HyperlinkCreationMode? _pendingMode;

    public event EventHandler<HyperlinkCreationMode>? CreationRequested;

    public void Request(HyperlinkCreationMode mode)
    {
        var handler = CreationRequested;
        if (handler is null) _pendingMode = mode;
        else handler(this, mode);
    }

    public HyperlinkCreationMode? ConsumePendingMode()
    {
        var mode = _pendingMode;
        _pendingMode = null;
        return mode;
    }
}

internal static class HyperlinkWorkflow
{
    private static readonly ConditionalWeakTable<PluginDocumentSnapshot, HyperlinkSnapshotCatalog> Catalogs = new();

    public static IReadOnlyList<HyperlinkPageTarget> Pages(PluginDocumentSnapshot snapshot)
        => GetCatalog(snapshot).Pages;

    public static IReadOnlyList<HyperlinkBookmarkTarget> Bookmarks(PluginDocumentSnapshot snapshot)
        => GetCatalog(snapshot).Bookmarks;

    public static bool IsBookmarkNameAvailable(
        PluginDocumentSnapshot snapshot,
        string name,
        Guid? exceptAnnotationId = null)
    {
        var key = HyperlinkPayload.NormalizeNameKey(name);
        return key.Length != 0 && Bookmarks(snapshot).All(bookmark =>
            bookmark.AnnotationId == exceptAnnotationId
            || !string.Equals(HyperlinkPayload.NormalizeNameKey(bookmark.Name), key, StringComparison.Ordinal));
    }

    public static async ValueTask<HyperlinkCreationResult> CreateAsync(
        PluginContext context,
        PluginDocumentSnapshot snapshot,
        PluginEditorSelectionSnapshot selection,
        HyperlinkCreationMode mode,
        string value,
        string? displayText = null,
        CancellationToken cancellationToken = default)
    {
        if (snapshot.CurrentPageNodeId != selection.PageNodeId)
            return HyperlinkCreationResult.Failure("The editor page changed. Start the operation again.");

        PluginPayload payload;
        Guid annotationId;
        switch (mode)
        {
            case HyperlinkCreationMode.ExternalLink:
                value = value.Trim();
                if (value.Length is 0 or > HyperlinkPayload.MaxUrlLength)
                    return HyperlinkCreationResult.Failure(
                        $"URLs must contain between 1 and {HyperlinkPayload.MaxUrlLength} characters.");
                annotationId = Guid.NewGuid();
                payload = HyperlinkPayload.LinkToUrl(value);
                break;
            case HyperlinkCreationMode.PageLink:
                var pages = GetCatalog(snapshot).Pages;
                if (!Guid.TryParse(value, out var pageNodeId)
                    || pages.All(page => page.NodeId != pageNodeId))
                    return HyperlinkCreationResult.Failure("Select a page target.");
                annotationId = Guid.NewGuid();
                payload = HyperlinkPayload.LinkToPage(pageNodeId);
                break;
            case HyperlinkCreationMode.BookmarkLink:
                var bookmarks = GetCatalog(snapshot).Bookmarks;
                if (!Guid.TryParse(value, out var bookmarkId))
                    return HyperlinkCreationResult.Failure("Select a bookmark target.");
                var bookmark = bookmarks.FirstOrDefault(item => item.TargetId == bookmarkId);
                if (bookmark is null)
                    return HyperlinkCreationResult.Failure("The selected bookmark is no longer present.");
                annotationId = Guid.NewGuid();
                payload = HyperlinkPayload.LinkToAnchor(bookmark.TargetId, bookmark.Name);
                break;
            case HyperlinkCreationMode.Bookmark:
                if (selection.IsCollapsed || selection.Text.Length == 0)
                    return HyperlinkCreationResult.Failure("Select existing text before creating a bookmark.");
                var name = HyperlinkPayload.NormalizeName(value);
                if (name.Length is 0 or > HyperlinkPayload.MaxNameLength)
                    return HyperlinkCreationResult.Failure(
                        $"Bookmark names must contain between 1 and {HyperlinkPayload.MaxNameLength} characters.");
                if (!IsBookmarkNameAvailable(snapshot, name))
                    return HyperlinkCreationResult.Failure("Bookmark names must be unique in the document.");
                annotationId = Guid.NewGuid();
                payload = HyperlinkPayload.Anchor(annotationId, name);
                break;
            default:
                return HyperlinkCreationResult.Failure("Unsupported hyperlink operation.");
        }

        PluginOperationResult result;
        if (!selection.IsCollapsed && selection.Text.Length != 0)
        {
            result = await context.Editor.ExecuteAsync(new ApplyPluginInlineMarkRequest(
                annotationId,
                HyperlinkPayload.TypeId,
                HyperlinkPayload.CurrentSchemaVersion,
                payload), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            if (string.IsNullOrEmpty(displayText))
                return HyperlinkCreationResult.Failure("Enter the text to display.");
            result = await context.Editor.ExecuteAsync(new InsertPluginInlineMarkTextRequest(
                displayText,
                annotationId,
                HyperlinkPayload.TypeId,
                HyperlinkPayload.CurrentSchemaVersion,
                payload,
                PluginEditorInsertionPlacement.Selection), cancellationToken).ConfigureAwait(false);
        }
        return result.Succeeded
            ? HyperlinkCreationResult.Success(annotationId)
            : HyperlinkCreationResult.Failure(result.Error ?? "The editor rejected the hyperlink operation.");
    }

    private static HyperlinkSnapshotCatalog GetCatalog(PluginDocumentSnapshot snapshot)
        => Catalogs.GetValue(snapshot, BuildCatalog);

    private static HyperlinkSnapshotCatalog BuildCatalog(PluginDocumentSnapshot snapshot)
    {
        var pages = new List<HyperlinkPageTarget>();
        AddPages(snapshot.Nodes, [], pages);
        var pagesByNodeId = pages.ToDictionary(page => page.NodeId);
        var bookmarks = (snapshot.InlineAnnotations.IsDefault ? [] : snapshot.InlineAnnotations)
            .Where(annotation => string.Equals(annotation.PluginId, HyperlinksPlugin.PluginId, StringComparison.Ordinal)
                && string.Equals(annotation.TypeId, HyperlinkPayload.TypeId, StringComparison.Ordinal)
                && HyperlinkPayload.TryRead(annotation.Payload, out var value)
                && value.Kind == "anchor")
            .GroupBy(annotation =>
            {
                HyperlinkPayload.TryRead(annotation.Payload, out var value);
                return value.AnchorId ?? annotation.AnnotationId;
            })
            .Select(group =>
            {
                var annotation = group.First();
                HyperlinkPayload.TryRead(annotation.Payload, out var value);
                var path = pagesByNodeId.TryGetValue(annotation.PageNodeId, out var page)
                    ? page.Path
                    : "Unknown page";
                return new HyperlinkBookmarkTarget(
                    group.Key, annotation.AnnotationId, annotation.PageNodeId, value.Name, path);
            })
            .OrderBy(bookmark => bookmark.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(bookmark => bookmark.PagePath, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        return new HyperlinkSnapshotCatalog(pages.ToArray(), bookmarks);
    }

    private static void AddPages(
        IEnumerable<PluginDocumentNodeSnapshot> nodes,
        List<string> path,
        List<HyperlinkPageTarget> result)
    {
        foreach (var node in nodes)
        {
            path.Add(node.Title);
            if (node.Kind == PluginDocumentNodeKind.Page)
                result.Add(new HyperlinkPageTarget(node.NodeId, node.Title, string.Join(" / ", path)));
            AddPages(node.Children, path, result);
            path.RemoveAt(path.Count - 1);
        }
    }

    private sealed record HyperlinkSnapshotCatalog(
        IReadOnlyList<HyperlinkPageTarget> Pages,
        IReadOnlyList<HyperlinkBookmarkTarget> Bookmarks);
}

internal sealed record HyperlinkPageTarget(Guid NodeId, string Title, string Path)
{
    public string SearchText => $"{Title} {Path}";
    public override string ToString() => Path;
}

internal sealed record HyperlinkBookmarkTarget(
    Guid TargetId,
    Guid AnnotationId,
    Guid PageNodeId,
    string Name,
    string PagePath)
{
    public string SearchText => $"{Name} {PagePath}";
    public override string ToString() => $"{Name} — {PagePath}";
}

internal sealed record HyperlinkCreationResult(bool Succeeded, Guid? AnnotationId, string? Error)
{
    public static HyperlinkCreationResult Success(Guid annotationId) => new(true, annotationId, null);
    public static HyperlinkCreationResult Failure(string error) => new(false, null, error);
}
