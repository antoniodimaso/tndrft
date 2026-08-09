using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;

namespace MERD.Plugin.Media;

// The legacy assembly namespace and contribution identifiers remain stable so existing
// .merd documents continue to materialize their image and canvas blocks.
public sealed class CanvasPlugin : IMerdContributionProvider
{
    private const string ImageCommandId = "antoniodim.merd.media.image.insert";
    private const string CanvasCommandId = "antoniodim.merd.media.canvas.insert";

    public void RegisterContributions(IMerdPluginRegistry registry)
    {
        registry.AddCommand(new MerdCommandContribution(
            ImageCommandId, "Image",
            InsertImageAsync,
            services => services.GetRequiredService<IMerdEditorHost>().IsPageSelected, 200));
        registry.AddCommand(new MerdCommandContribution(
            CanvasCommandId, "Canvas", (services, _) =>
            {
                services.GetRequiredService<IMerdEditorHost>().InsertContent(new JsonObject
                {
                    ["type"] = "drawingBlock",
                    ["attrs"] = new JsonObject
                    {
                        ["widthMm"] = 150,
                        ["heightMm"] = 85,
                        ["align"] = "center",
                        ["background"] = "#ffffff",
                        ["strokes"] = new JsonArray(),
                        ["caption"] = null
                    }
                });
                return ValueTask.CompletedTask;
            }, services => services.GetRequiredService<IMerdEditorHost>().IsPageSelected, 300));
        registry.AddMenuItem(new MerdMenuItemContribution(
            "antoniodim.merd.media.menu.image", MerdMenuSlots.Insert, "_Image…", ImageCommandId, 200));
        registry.AddMenuItem(new MerdMenuItemContribution(
            "antoniodim.merd.media.menu.canvas", MerdMenuSlots.Insert, "_Canvas", CanvasCommandId, 300));
        registry.AddToolbarItem(new MerdToolbarItemContribution(
            "antoniodim.merd.media.toolbar.image", MerdToolbarGroups.Insert, ImageCommandId,
            "Insert image", 200, "avares://MERD.Plugin.Media/Assets/insert-image.png"));
        registry.AddToolbarItem(new MerdToolbarItemContribution(
            "antoniodim.merd.media.toolbar.canvas", MerdToolbarGroups.Insert, CanvasCommandId,
            "Insert canvas", 300, "avares://MERD.Plugin.Media/Assets/canvas.png"));
        registry.AddDocumentBlock(new MerdDocumentBlockContribution(
            "antoniodim.merd.media.image", "image", 1, "merdImage",
            ToEditorNode: ImageContentAdapter.ToEditor,
            FromEditorNode: ImageContentAdapter.FromEditor,
            ProjectNativeBlock: ImageContentAdapter.Project,
            MaterializeNativeBlock: ImageContentAdapter.Materialize));
        registry.AddDocumentBlock(new MerdDocumentBlockContribution(
            "antoniodim.merd.media.canvas", "canvas", 1, "drawingBlock",
            ToEditorNode: CanvasContentAdapter.ToEditor,
            FromEditorNode: CanvasContentAdapter.FromEditor,
            ProjectNativeBlock: CanvasContentAdapter.Project,
            MaterializeNativeBlock: CanvasContentAdapter.Materialize));
        registry.AddFileDropHandler(new MerdFileDropContribution(
            "antoniodim.merd.media.image.drop",
            [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp"],
            InsertDroppedImageAsync,
            100));
    }

    private static async ValueTask InsertImageAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = await services.GetRequiredService<IFileDialogService>().OpenImageAsync(cancellationToken);
        if (path is null) return;

        await InsertImageFromPathAsync(services, path, cancellationToken);
    }

    private static async ValueTask InsertDroppedImageAsync(
        IServiceProvider services,
        string path,
        CancellationToken cancellationToken)
    {
        if (!services.GetRequiredService<IMerdEditorHost>().IsPageSelected)
        {
            await services.GetRequiredService<IMessageService>()
                .ShowInfoAsync("Select a page before inserting an image.");
            return;
        }
        await InsertImageFromPathAsync(services, path, cancellationToken);
    }

    private static async ValueTask InsertImageFromPathAsync(
        IServiceProvider services,
        string path,
        CancellationToken cancellationToken)
    {
        var asset = await services.GetRequiredService<AssetService>().AddFileAsync(path, cancellationToken);
        var assetId = asset.Id.ToString("D");
        services.GetRequiredService<IMerdEditorHost>().InsertContent(
            new JsonObject
            {
                ["type"] = "merdImage",
                ["attrs"] = new JsonObject
                {
                    ["assetId"] = assetId,
                    ["widthMm"] = 120,
                    ["heightMm"] = 80,
                    ["align"] = "center",
                    ["alt"] = Path.GetFileNameWithoutExtension(asset.FileName),
                    ["caption"] = null,
                    ["preserveAspectRatio"] = true
                }
            },
            new JsonObject
            {
                [assetId] = new JsonObject { ["projectAssetId"] = assetId }
            });
    }
}
