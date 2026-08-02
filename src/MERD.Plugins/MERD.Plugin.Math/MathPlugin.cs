using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;

namespace MERD.Plugin.Math;

public sealed class MathPlugin : IMerdContributionProvider
{
    private const string FormulaCommandId = "antoniodim.merd.math.formula.insert";
    private const string InlineCommandId = "antoniodim.merd.math.inline.insert";

    public void RegisterContributions(IMerdPluginRegistry registry)
    {
        registry.AddCommand(new MerdCommandContribution(
            FormulaCommandId, "Math Formula",
            InsertFormulaAsync,
            services => services.GetRequiredService<IMerdEditorHost>().IsPageSelected, 400));
        registry.AddCommand(new MerdCommandContribution(
            InlineCommandId, "Inline Math",
            InsertInlineAsync,
            services => services.GetRequiredService<IMerdEditorHost>().IsPageSelected, 500));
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
            ToEditorNode: MathContentAdapter.ToEditorBlock,
            FromEditorNode: MathContentAdapter.FromEditorBlock,
            ProjectNativeBlock: MathContentAdapter.ProjectBlock,
            MaterializeNativeBlock: MathContentAdapter.MaterializeBlock));
        registry.AddInlineContent(new MerdInlineContentContribution(
            "antoniodim.merd.math.inline", "formula", 1, "inlineMath",
            ToEditorNode: MathContentAdapter.ToEditorInline,
            FromEditorNode: MathContentAdapter.FromEditorInline,
            ProjectNativeContent: MathContentAdapter.ProjectInline,
            MaterializeNativeContent: MathContentAdapter.MaterializeInline));
    }

    private static async ValueTask InsertFormulaAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var latex = await services.GetRequiredService<IMessageService>()
            .PromptMultilineAsync("LaTeX formula:", @"f(x) = \frac{x^2 + 1}{x - 3}");
        if (string.IsNullOrWhiteSpace(latex)) return;

        services.GetRequiredService<IMerdEditorHost>().InsertContent(new JsonObject
        {
            ["type"] = "mathBlock",
            ["attrs"] = new JsonObject
            {
                ["latex"] = latex.Trim(),
                ["displayMode"] = true,
                ["align"] = "center"
            }
        });
    }

    private static async ValueTask InsertInlineAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var latex = await services.GetRequiredService<IMessageService>()
            .PromptAsync("Inline LaTeX:", @"n \in \mathbb{N}^*", "Inline Math");
        if (string.IsNullOrWhiteSpace(latex)) return;

        services.GetRequiredService<IMerdEditorHost>().InsertContent(new JsonObject
        {
            ["type"] = "inlineMath",
            ["attrs"] = new JsonObject { ["latex"] = latex.Trim() }
        });
    }
}
