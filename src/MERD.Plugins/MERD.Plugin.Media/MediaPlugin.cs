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
            (services, cancellationToken) => services.GetRequiredService<IMerdEditorHost>().InsertImageAsync(cancellationToken),
            services => services.GetRequiredService<IMerdEditorHost>().IsPageSelected, 200));
        registry.AddCommand(new MerdCommandContribution(
            CanvasCommandId, "Canvas", (services, _) =>
            {
                services.GetRequiredService<IMerdEditorHost>().InsertCanvas();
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
            "antoniodim.merd.media.image", "image", 1, "merdImage"));
        registry.AddDocumentBlock(new MerdDocumentBlockContribution(
            "antoniodim.merd.media.canvas", "canvas", 1, "drawingBlock",
            ProjectNativeBlock: CanvasContentAdapter.Project,
            MaterializeNativeBlock: CanvasContentAdapter.Materialize));
    }
}
