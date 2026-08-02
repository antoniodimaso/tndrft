using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Presentation.ViewModels;

namespace MERD.Plugin.Math;

public sealed class MathPlugin : IMerdContributionProvider
{
    private const string FormulaCommandId = "antoniodim.merd.math.formula.insert";
    private const string InlineCommandId = "antoniodim.merd.math.inline.insert";

    public void RegisterContributions(IMerdPluginRegistry registry)
    {
        registry.AddCommand(new MerdCommandContribution(
            FormulaCommandId, "Math Formula",
            (services, _) => new ValueTask(services.GetRequiredService<MainWindowViewModel>().InsertMathCommand.ExecuteAsync(null)),
            services => services.GetRequiredService<MainWindowViewModel>().IsPageSelected, 400));
        registry.AddCommand(new MerdCommandContribution(
            InlineCommandId, "Inline Math",
            (services, _) => new ValueTask(services.GetRequiredService<MainWindowViewModel>().InsertInlineMathCommand.ExecuteAsync(null)),
            services => services.GetRequiredService<MainWindowViewModel>().IsPageSelected, 500));
        registry.AddMenuItem(new MerdMenuItemContribution(
            "antoniodim.merd.math.menu.formula", MerdMenuSlots.Insert, "_Math Formula…", FormulaCommandId, 400));
        registry.AddMenuItem(new MerdMenuItemContribution(
            "antoniodim.merd.math.menu.inline", MerdMenuSlots.Insert, "Math _Inline…", InlineCommandId, 500));
        registry.AddToolbarItem(new MerdToolbarItemContribution(
            "antoniodim.merd.math.toolbar.formula", MerdToolbarGroups.Insert, FormulaCommandId,
            "Insert math formula", 400, "avares://MERD.Plugin.Math/Assets/math-formula.png"));
        registry.AddToolbarItem(new MerdToolbarItemContribution(
            "antoniodim.merd.math.toolbar.inline", MerdToolbarGroups.Insert, InlineCommandId,
            "Insert inline math", 500, "avares://MERD.Plugin.Math/Assets/math-function.png"));
        registry.AddDocumentBlock(new MerdDocumentBlockContribution(
            "antoniodim.merd.math.formula", "formula", 1, "mathBlock",
            ProjectNativeBlock: MathContentAdapter.ProjectBlock,
            MaterializeNativeBlock: MathContentAdapter.MaterializeBlock));
        registry.AddInlineContent(new MerdInlineContentContribution(
            "antoniodim.merd.math.inline", "formula", 1, "inlineMath",
            ProjectNativeContent: MathContentAdapter.ProjectInline,
            MaterializeNativeContent: MathContentAdapter.MaterializeInline));
    }
}
