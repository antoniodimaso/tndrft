using System.Collections.Immutable;
using System.Text.Json;
using tndrft.Plugin.SDK;

namespace tndrft.Plugin.Media;

public sealed class CanvasPlugin : IPluginContributionProvider
{
    private const string ImageCommandId = "antoniodim.tndrft.media.image.insert";
    private const string CanvasCommandId = "antoniodim.tndrft.media.canvas.insert";
    private static readonly ImmutableArray<string> ImageExtensions =
        [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp"];

    public void RegisterContributions(IPluginContributionRegistry registry)
    {
        registry.AddCommand(new PluginCommandContribution(
            ImageCommandId, "Image", InsertImageAsync,
            static context => context.Editor.IsPageSelected, 200));
        registry.AddCommand(new PluginCommandContribution(
            CanvasCommandId, "Canvas", InsertCanvasAsync,
            static context => context.Editor.IsPageSelected, 300));
        registry.AddMenuItem(new PluginMenuItemContribution(
            "antoniodim.tndrft.media.menu.image", PluginMenuSlot.Insert, "_Image…", ImageCommandId, 200));
        registry.AddMenuItem(new PluginMenuItemContribution(
            "antoniodim.tndrft.media.menu.canvas", PluginMenuSlot.Insert, "_Canvas", CanvasCommandId, 300));
        registry.AddToolbarGroup(new PluginToolbarGroupContribution(
            "antoniodim.tndrft.media.toolbar", "Media",
            [
                new PluginToolbarButtonContribution(
                    "antoniodim.tndrft.media.toolbar.image", ImageCommandId,
                    "Insert image", 200, Icon: "Assets/insert-image.png")
                {
                    Layout = PluginToolbarButtonLayout.Compact
                },
                new PluginToolbarButtonContribution(
                    "antoniodim.tndrft.media.toolbar.canvas", CanvasCommandId,
                    "Insert canvas", 300, Icon: "Assets/canvas.png")
                {
                    Layout = PluginToolbarButtonLayout.Compact
                }
            ]));
        registry.AddBlock(new PluginContentContribution(
            "antoniodim.tndrft.media.image", "image", 1, "documentImage",
            ImageContentAdapter.ToEditor, ImageContentAdapter.FromEditor,
            Validate: MediaContentValidator.ValidateImage));
        registry.AddBlock(new PluginContentContribution(
            "antoniodim.tndrft.media.canvas", "canvas", 1, "drawingBlock",
            CanvasContentAdapter.ToEditor, CanvasContentAdapter.FromEditor,
            Validate: MediaContentValidator.ValidateCanvas));
        registry.AddMarkdownProjection(new PluginMarkdownProjectionContribution(
            "antoniodim.tndrft.media.canvas.markdown", "canvas",
            RenderBlock: content => content.RecoveryRepresentation?.PlainText
                ?? "[Drawing cannot be represented in Markdown]"));
        registry.AddPdfProjection(new PluginPdfProjectionContribution(
            "antoniodim.tndrft.media.image.pdf", "image",
            RenderBlock: content => new tndrft.ImportExport.Contracts.PdfRenderFragment(
                tndrft.ImportExport.Contracts.PdfFragmentKind.Image,
                AssetId: content.AssetIds.FirstOrDefault())));
        registry.AddFileDropHandler(new PluginFileDropContribution(
            "antoniodim.tndrft.media.image.drop", ImageExtensions, InsertDroppedImageAsync, 100));
    }

    private static async ValueTask InsertImageAsync(PluginContext context, CancellationToken cancellationToken)
    {
        var path = await context.Interactions.PickFileAsync(new PluginFilePickerRequest(
            "Open image", [new PluginFileFilter("Images", ImageExtensions)]), cancellationToken);
        if (path is not null) await InsertImageFromPathAsync(context, path, cancellationToken);
    }

    private static async ValueTask InsertDroppedImageAsync(
        PluginContext context,
        string path,
        CancellationToken cancellationToken)
    {
        if (!context.Editor.IsPageSelected)
        {
            await context.Interactions.ShowInfoAsync(
                "Select a page before inserting an image.", cancellationToken: cancellationToken);
            return;
        }
        await InsertImageFromPathAsync(context, path, cancellationToken);
    }

    private static async ValueTask InsertImageFromPathAsync(
        PluginContext context,
        string path,
        CancellationToken cancellationToken)
    {
        var imported = await context.Assets.ImportAsync(new PluginAssetImportRequest(path), cancellationToken);
        if (!imported.Succeeded || imported.Value == Guid.Empty)
            throw new InvalidOperationException(imported.Error ?? "The image could not be imported.");
        var assetId = imported.Value;
        var asset = await context.Assets.FindAsync(assetId, cancellationToken);
        var node = Payload(new
        {
            type = "documentImage",
            attrs = new
            {
                assetId = assetId.ToString("D"), widthMm = 120, heightMm = 80, align = "center",
                alt = Path.GetFileNameWithoutExtension(asset?.FileName ?? path),
                caption = (string?)null, preserveAspectRatio = true
            }
        });
        await context.Editor.ExecuteAsync(
            new InsertPluginContentRequest(node, AssetIds: [assetId]), cancellationToken);
    }

    private static async ValueTask InsertCanvasAsync(PluginContext context, CancellationToken cancellationToken)
    {
        var node = Payload(new
        {
            type = "drawingBlock",
            attrs = new
            {
                widthMm = 150, heightMm = 85, align = "center", background = "#ffffff",
                strokes = Array.Empty<object>(), caption = (string?)null
            }
        });
        await context.Editor.ExecuteAsync(new InsertPluginContentRequest(node), cancellationToken);
    }

    private static PluginPayload Payload<T>(T value)
        => PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(value));
}
