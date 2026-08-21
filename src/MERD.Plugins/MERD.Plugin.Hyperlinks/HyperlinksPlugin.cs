using MERD.Plugin.SDK;
using MERD.Kernel;

namespace MERD.Plugin.Hyperlinks;

/// <summary>
/// Native hyperlink provider. All document and editor communication goes through SDK contracts.
/// </summary>
public sealed class HyperlinksPlugin : IPluginContributionProvider
{
    public const string PluginId = "antoniodim.merd.hyperlinks";

    private const string CreateUrlCommandId = PluginId + ".create-url";
    private const string CreatePageCommandId = PluginId + ".create-page";
    private const string CreateAnchorCommandId = PluginId + ".create-anchor";

    public void RegisterContributions(IPluginContributionRegistry registry)
    {
        registry.AddInlineMark(new PluginInlineMarkContribution(
            PluginId + ".inline-mark",
            HyperlinkPayload.TypeId,
            HyperlinkPayload.CurrentSchemaVersion,
            Order: 150,
            Validate: HyperlinkPayload.Validate));

        registry.AddCommand(new PluginCommandContribution(
            CreateUrlCommandId,
            "External Hyperlink…",
            CreateUrlAsync,
            static context => context.Editor.IsPageSelected,
            150));
        registry.AddCommand(new PluginCommandContribution(
            CreatePageCommandId,
            "Page Hyperlink…",
            CreatePageAsync,
            static context => context.Editor.IsPageSelected,
            151));
        registry.AddCommand(new PluginCommandContribution(
            CreateAnchorCommandId,
            "Named Anchor…",
            CreateAnchorAsync,
            static context => context.Editor.IsPageSelected,
            152));

        registry.AddMenuItem(new PluginMenuItemContribution(
            PluginId + ".menu.create-url", PluginMenuSlot.Insert,
            "External _Hyperlink…", CreateUrlCommandId, 150));
        registry.AddMenuItem(new PluginMenuItemContribution(
            PluginId + ".menu.create-page", PluginMenuSlot.Insert,
            "_Page Hyperlink…", CreatePageCommandId, 151));
        registry.AddMenuItem(new PluginMenuItemContribution(
            PluginId + ".menu.create-anchor", PluginMenuSlot.Insert,
            "Named _Anchor…", CreateAnchorCommandId, 152));
        registry.AddToolbarItem(new PluginToolbarItemContribution(
            PluginId + ".toolbar.create-url", "insert", CreateUrlCommandId,
            "Create external hyperlink", 150, Text: "Link"));
    }

    private static async ValueTask CreateUrlAsync(
        PluginContext context,
        CancellationToken cancellationToken)
    {
        var url = await context.Interactions.PromptAsync(
            new PluginPromptRequest("URL", "https://", "External Hyperlink"), cancellationToken);
        if (string.IsNullOrWhiteSpace(url)) return;

        var selection = await context.Editor.GetSelectionAsync(cancellationToken);
        if (!selection.Succeeded || selection.Value is null)
        {
            await ReportSelectionFailureAsync(context, selection.Error, cancellationToken);
            return;
        }
        await ApplyOrInsertAsync(context, selection.Value, HyperlinkPayload.LinkToUrl(url.Trim()), cancellationToken);
    }

    private static async ValueTask CreatePageAsync(
        PluginContext context,
        CancellationToken cancellationToken)
    {
        var snapshot = await context.Documents.GetSnapshotAsync(cancellationToken);
        var pages = EnumeratePages(snapshot.Nodes).ToArray();
        var pageText = string.Join(", ", pages.Select(page => page.Title));
        var selectedPage = await context.Interactions.PromptAsync(
            new PluginPromptRequest(
                $"Page title or identifier (available: {pageText})",
                snapshot.CurrentPageNodeId?.ToString("D") ?? string.Empty,
                "Page Hyperlink"), cancellationToken);
        if (string.IsNullOrWhiteSpace(selectedPage)) return;

        var page = ResolvePage(pages, selectedPage);
        if (page is null)
        {
            await context.Interactions.ShowInfoAsync(
                "No page matched that title or identifier.",
                "Page Hyperlink",
                cancellationToken);
            return;
        }

        var selection = await context.Editor.GetSelectionAsync(cancellationToken);
        if (!selection.Succeeded || selection.Value is null)
        {
            await ReportSelectionFailureAsync(context, selection.Error, cancellationToken);
            return;
        }
        await ApplyOrInsertAsync(context, selection.Value, HyperlinkPayload.LinkToPage(page.NodeId), cancellationToken);
    }

    private static async ValueTask CreateAnchorAsync(
        PluginContext context,
        CancellationToken cancellationToken)
    {
        var name = await context.Interactions.PromptAsync(
            new PluginPromptRequest("Anchor name", string.Empty, "Named Anchor"), cancellationToken);
        name = HyperlinkPayload.NormalizeName(name);
        if (name.Length == 0) return;
        if (name.Length > HyperlinkPayload.MaxNameLength)
        {
            await context.Interactions.ShowInfoAsync(
                $"Anchor names are limited to {HyperlinkPayload.MaxNameLength} characters.",
                "Named Anchor",
                cancellationToken);
            return;
        }

        var selection = await context.Editor.GetSelectionAsync(cancellationToken);
        if (!selection.Succeeded || selection.Value is null)
        {
            await ReportSelectionFailureAsync(context, selection.Error, cancellationToken);
            return;
        }
        await ApplyOrInsertAsync(context, selection.Value, HyperlinkPayload.Anchor(Guid.NewGuid(), name), cancellationToken);
    }

    private static async ValueTask ApplyOrInsertAsync(
        PluginContext context,
        PluginEditorSelectionSnapshot selection,
        PluginPayload payload,
        CancellationToken cancellationToken)
    {
        var annotationId = Guid.NewGuid();
        if (!selection.IsCollapsed && selection.Text.Length != 0)
        {
            await context.Editor.ExecuteAsync(new ApplyPluginInlineMarkRequest(
                annotationId, HyperlinkPayload.TypeId, HyperlinkPayload.CurrentSchemaVersion, payload), cancellationToken);
            return;
        }

        var text = await context.Interactions.PromptAsync(
            new PluginPromptRequest("Text to display", Title: "Hyperlink Text"), cancellationToken);
        if (string.IsNullOrEmpty(text)) return;
        await context.Editor.ExecuteAsync(new InsertPluginInlineMarkTextRequest(
            text, annotationId, HyperlinkPayload.TypeId, HyperlinkPayload.CurrentSchemaVersion,
            payload, PluginEditorInsertionPlacement.Selection), cancellationToken);
    }

    private static async ValueTask ReportSelectionFailureAsync(
        PluginContext context,
        string? error,
        CancellationToken cancellationToken)
        => await context.Interactions.ShowInfoAsync(
            error ?? "The editor selection is unavailable.",
            "Hyperlinks",
            cancellationToken);

    private static PageItem? ResolvePage(IEnumerable<PageItem> pages, string value)
    {
        if (Guid.TryParse(value.Trim(), out var id))
            return pages.FirstOrDefault(page => page.NodeId == id);
        return pages.FirstOrDefault(page => string.Equals(
            page.Title.Trim(), value.Trim(), StringComparison.OrdinalIgnoreCase));
    }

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

    private sealed record PageItem(Guid NodeId, string Title);
}
