using System.Text.Json.Nodes;
using MERD.ImportExport.Contracts;
using MERD.Kernel;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Hyperlinks;

/// <summary>
/// Native hyperlink provider. The host only transports generic inline annotations and UI panels.
/// </summary>
public sealed class HyperlinksPlugin :
    IPluginContributionProvider,
    IPluginLifecycle,
    IPluginUiContributionProvider
{
    public const string PluginId = "antoniodim.merd.hyperlinks";

    private const string OpenPanelCommandId = PluginId + ".open-panel";
    private const string CreateUrlCommandId = PluginId + ".create-url";
    private const string CreatePageCommandId = PluginId + ".create-page";
    private const string CreateBookmarkLinkCommandId = PluginId + ".create-bookmark-link";
    private const string CreateBookmarkCommandId = PluginId + ".create-bookmark";
    private readonly HyperlinkPanelCoordinator _panelCoordinator = new();
    private PluginContext? _context;

    public void RegisterContributions(IPluginContributionRegistry registry)
    {
        registry.AddInlineMark(new PluginInlineMarkContribution(
            PluginId + ".inline-mark",
            HyperlinkPayload.TypeId,
            HyperlinkPayload.CurrentSchemaVersion,
            Order: 150,
            Validate: HyperlinkPayload.Validate));

        AddPanelCommand(registry, OpenPanelCommandId, "Hyperlinks", null, 149);
        AddPanelCommand(registry, CreateUrlCommandId, "New External Link", HyperlinkCreationMode.ExternalLink, 150);
        AddPanelCommand(registry, CreatePageCommandId, "New Page Link", HyperlinkCreationMode.PageLink, 151);
        AddPanelCommand(registry, CreateBookmarkLinkCommandId, "New Bookmark Link", HyperlinkCreationMode.BookmarkLink, 152);
        AddPanelCommand(registry, CreateBookmarkCommandId, "New Bookmark", HyperlinkCreationMode.Bookmark, 153);

        registry.AddMenuItem(new PluginMenuItemContribution(
            PluginId + ".menu.create-url", PluginMenuSlot.Insert,
            "New External _Link…", CreateUrlCommandId, 150));
        registry.AddMenuItem(new PluginMenuItemContribution(
            PluginId + ".menu.create-page", PluginMenuSlot.Insert,
            "New _Page Link…", CreatePageCommandId, 151));
        registry.AddMenuItem(new PluginMenuItemContribution(
            PluginId + ".menu.create-bookmark-link", PluginMenuSlot.Insert,
            "New Bookmark L_ink…", CreateBookmarkLinkCommandId, 152));
        registry.AddMenuItem(new PluginMenuItemContribution(
            PluginId + ".menu.create-bookmark", PluginMenuSlot.Insert,
            "New _Bookmark…", CreateBookmarkCommandId, 153));
        registry.AddToolbarGroup(new PluginToolbarGroupContribution(
            PluginId + ".toolbar", "Hyperlinks",
            [new PluginToolbarButtonContribution(
                PluginId + ".toolbar.open", OpenPanelCommandId,
                "Open Hyperlinks", 250,
                Icon: "Assets/hyperlinks.png",
                Text: "Hyperlinks")
            {
                Layout = PluginToolbarButtonLayout.Large
            }]));
        registry.AddPanel(new PluginPanelContribution(
            "hyperlinks", "Hyperlinks", PluginPanelPlacement.Right, 360, 150));
        registry.AddPanelAction(new PluginPanelActionContribution(
            PluginId + ".panel-action.external", "hyperlinks", "New external link", CreateUrlCommandId, 150));
        registry.AddPanelAction(new PluginPanelActionContribution(
            PluginId + ".panel-action.page", "hyperlinks", "New page link", CreatePageCommandId, 151));
        registry.AddPanelAction(new PluginPanelActionContribution(
            PluginId + ".panel-action.bookmark-link", "hyperlinks", "New bookmark link", CreateBookmarkLinkCommandId, 152));
        registry.AddPanelAction(new PluginPanelActionContribution(
            PluginId + ".panel-action.bookmark", "hyperlinks", "New bookmark", CreateBookmarkCommandId, 153, BeginGroup: true));
        registry.AddMarkdownProjection(new PluginMarkdownProjectionContribution(
            PluginId + ".markdown", HyperlinkPayload.TypeId,
            RenderMark: RenderMarkdownMark));
        registry.AddPdfProjection(new PluginPdfProjectionContribution(
            PluginId + ".pdf", HyperlinkPayload.TypeId,
            RenderMark: RenderPdfMark));
    }

    public void RegisterUiContributions(IPluginUiContributionRegistry registry)
        => registry.AddPanel(new PluginPanelProviderContribution("hyperlinks", context =>
        {
            var panel = new HyperlinksPanel(context, _panelCoordinator);
            return new PluginPanelInstance(panel, null, panel);
        }));

    public ValueTask InitializeAsync(
        PluginContext context,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _context = context;
        context.Editor.MessageReceived += OnEditorMessageReceived;
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_context is not null) _context.Editor.MessageReceived -= OnEditorMessageReceived;
        _context = null;
        return ValueTask.CompletedTask;
    }

    private void AddPanelCommand(
        IPluginContributionRegistry registry,
        string commandId,
        string title,
        HyperlinkCreationMode? mode,
        int order)
        => registry.AddCommand(new PluginCommandContribution(
            commandId,
            title,
            async (context, cancellationToken) =>
            {
                if (mode is { } creationMode) _panelCoordinator.Request(creationMode);
                await context.Interactions.ShowPanelAsync("hyperlinks", cancellationToken);
            },
            static context => context.Editor.IsPageSelected,
            order));

    private static string? RenderMarkdownMark(PluginInlineMarkValue mark, string text)
    {
        if (!HyperlinkPayload.TryRead(mark.Payload, out var value)) return text;
        return value is { Kind: "link", Target: "url" }
            ? $"[{text}](<{value.Url.Replace(">", "\\>", StringComparison.Ordinal)}>)"
            : text;
    }

    private static PdfRenderFragment? RenderPdfMark(PluginInlineMarkValue mark, string text)
    {
        if (!HyperlinkPayload.TryRead(mark.Payload, out var value))
            return new PdfRenderFragment(PdfFragmentKind.Text, text);
        return value is { Kind: "link", Target: "url" }
            ? new PdfRenderFragment(
                PdfFragmentKind.Text,
                text,
                Foreground: "#FF315F8F",
                Underlined: true,
                LinkUri: value.Url)
            : new PdfRenderFragment(PdfFragmentKind.Text, text);
    }

    private void OnEditorMessageReceived(object? sender, PluginEditorMessageReceivedEventArgs message)
    {
        if (message.ContractVersion != 1
            || !string.Equals(message.MessageType, "hyperlinkActivated", StringComparison.Ordinal)) return;
        _ = HandleEditorMessageAsync(message);
    }

    private async Task HandleEditorMessageAsync(PluginEditorMessageReceivedEventArgs message)
    {
        var context = _context;
        if (context is null) return;
        try
        {
            if (message.Payload["data"] is not JsonObject data
                || message.Payload["pageId"]?.GetValue<string>() is not { } pageText
                || !Guid.TryParse(pageText, out var sourcePageId)
                || sourcePageId != message.PageId)
            {
                context.Logger.Warn("Hyperlink activation did not contain a valid page-scoped payload.");
                return;
            }
            var payload = PluginPayload.FromJsonObject(data);
            if (!HyperlinkPayload.TryRead(payload, out var hyperlink) || hyperlink.Kind != "link")
            {
                context.Logger.Warn("Hyperlink activation contained an invalid link payload.");
                return;
            }

            switch (hyperlink.Target)
            {
                case "url":
                    var opened = await context.Interactions.OpenExternalUriAsync(
                        hyperlink.Url, context.ShutdownToken);
                    if (!opened.Succeeded) context.Logger.Warn(opened.Error ?? "Could not open external URI.");
                    break;
                case "page" when hyperlink.PageNodeId is Guid pageNodeId:
                    await SelectPageAsync(context, pageNodeId);
                    break;
                case "anchor" when hyperlink.AnchorId is Guid anchorId:
                    await NavigateToBookmarkAsync(context, anchorId);
                    break;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            context.Logger.LogError(exception, "handle hyperlink activation");
        }
    }

    private static async ValueTask<bool> SelectPageAsync(PluginContext context, Guid pageNodeId)
    {
        var result = await context.Documents.ExecuteAsync(
            new SelectPluginPageRequest(pageNodeId), context.ShutdownToken);
        if (!result.Succeeded) context.Logger.Warn(result.Error ?? "Could not navigate to the target page.");
        return result.Succeeded;
    }

    private static async ValueTask NavigateToBookmarkAsync(PluginContext context, Guid bookmarkId)
    {
        var snapshot = await context.Documents.GetSnapshotAsync(context.ShutdownToken);
        var bookmark = HyperlinkWorkflow.Bookmarks(snapshot)
            .FirstOrDefault(item => item.TargetId == bookmarkId);
        if (bookmark is null)
        {
            context.Logger.Warn("The target bookmark is no longer present in the document.");
            return;
        }
        if (!await SelectPageAsync(context, bookmark.PageNodeId)) return;
        var revealed = await context.Editor.ExecuteAsync(new RevealPluginAnnotationRequest(
            bookmark.PageNodeId, bookmark.AnnotationId), context.ShutdownToken);
        if (!revealed.Succeeded)
            context.Logger.Warn(revealed.Error ?? "Could not reveal the target bookmark.");
    }
}
