using System.Text.Json;
using tndrft.Plugin.SDK;

namespace tndrft.Plugin.Math;

public sealed class MathPlugin : IPluginContributionProvider
{
    private const string FormulaCommandId = "antoniodim.tndrft.math.formula.insert";
    private const string InlineCommandId = "antoniodim.tndrft.math.inline.insert";

    public void RegisterContributions(IPluginContributionRegistry registry)
    {
        registry.AddCommand(new PluginCommandContribution(
            FormulaCommandId, "Math Formula", InsertFormulaAsync,
            static context => context.Editor.IsPageSelected, 400));
        registry.AddCommand(new PluginCommandContribution(
            InlineCommandId, "Inline Math", InsertInlineAsync,
            static context => context.Editor.IsPageSelected, 500));
        registry.AddMenuItem(new PluginMenuItemContribution(
            "antoniodim.tndrft.math.menu.formula", PluginMenuSlot.Insert,
            "_Math Formula…", FormulaCommandId, 400));
        registry.AddMenuItem(new PluginMenuItemContribution(
            "antoniodim.tndrft.math.menu.inline", PluginMenuSlot.Insert,
            "Math _Inline…", InlineCommandId, 500));
        registry.AddToolbarGroup(new PluginToolbarGroupContribution(
            "antoniodim.tndrft.math.toolbar", "Math",
            [
                new PluginToolbarButtonContribution(
                    "antoniodim.tndrft.math.toolbar.formula", FormulaCommandId,
                    "Insert math formula", 400, Icon: "Assets/math-formula.png")
                {
                    Layout = PluginToolbarButtonLayout.Compact
                },
                new PluginToolbarButtonContribution(
                    "antoniodim.tndrft.math.toolbar.inline", InlineCommandId,
                    "Insert inline math", 500, Icon: "Assets/math-function.png")
                {
                    Layout = PluginToolbarButtonLayout.Compact
                }
            ]));
        registry.AddBlock(new PluginContentContribution(
            "antoniodim.tndrft.math.formula", "formula", 1, "mathBlock",
            MathContentAdapter.ToEditorBlock, MathContentAdapter.FromEditorBlock,
            Validate: MathContentAdapter.ValidateBlock));
        registry.AddInline(new PluginContentContribution(
            "antoniodim.tndrft.math.inline", "formula", 1, "inlineMath",
            MathContentAdapter.ToEditorInline, MathContentAdapter.FromEditorInline,
            Validate: MathContentAdapter.ValidateInline));
        registry.AddMarkdownProjection(new PluginMarkdownProjectionContribution(
            "antoniodim.tndrft.math.markdown", "formula",
            RenderBlock: RenderBlock,
            RenderInline: RenderInline,
            ParseBlock: ParseBlock,
            ParseInline: ParseInline));
        registry.AddPdfProjection(new PluginPdfProjectionContribution(
            "antoniodim.tndrft.math.pdf", "formula",
            RenderBlock: content => new tndrft.ImportExport.Contracts.PdfRenderFragment(
                tndrft.ImportExport.Contracts.PdfFragmentKind.Box,
                content.Data["latex"]?.GetValue<string>() ?? content.RecoveryRepresentation?.PlainText ?? string.Empty),
            RenderInline: content => new tndrft.ImportExport.Contracts.PdfRenderFragment(
                tndrft.ImportExport.Contracts.PdfFragmentKind.Text,
                $"${content.Data["latex"]?.GetValue<string>() ?? content.RecoveryRepresentation?.PlainText ?? string.Empty}$")));
    }

    private static async ValueTask InsertFormulaAsync(PluginContext context, CancellationToken cancellationToken)
    {
        var latex = await context.Interactions.PromptAsync(new PluginPromptRequest(
            "LaTeX formula:", @"f(x) = \frac{x^2 + 1}{x - 3}", Multiline: true), cancellationToken);
        if (string.IsNullOrWhiteSpace(latex)) return;
        var node = Payload(new
        {
            type = "mathBlock",
            attrs = new { latex = latex.Trim(), displayMode = true, align = "center" }
        });
        await context.Editor.ExecuteAsync(new InsertPluginContentRequest(node), cancellationToken);
    }

    private static async ValueTask InsertInlineAsync(PluginContext context, CancellationToken cancellationToken)
    {
        var latex = await context.Interactions.PromptAsync(new PluginPromptRequest(
            "LaTeX", @"n \in \mathbb{N}^*", "Inline math"), cancellationToken);
        if (string.IsNullOrWhiteSpace(latex)) return;
        var node = Payload(new { type = "inlineMath", attrs = new { latex = latex.Trim() } });
        await context.Editor.ExecuteAsync(new InsertPluginContentRequest(node), cancellationToken);
    }

    private static PluginPayload Payload<T>(T value)
        => PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(value));

    private static string? RenderBlock(PluginContentValue content)
        => $"$$\n{content.Data["latex"]?.GetValue<string>() ?? content.RecoveryRepresentation?.PlainText ?? string.Empty}\n$$";

    private static string? RenderInline(PluginContentValue content)
        => $"${content.Data["latex"]?.GetValue<string>() ?? content.RecoveryRepresentation?.PlainText ?? string.Empty}$";

    private static PluginContentValue? ParseBlock(string text)
        => new(Guid.Empty, Payload(new { latex = text.Trim() }), [], new PluginRecoveryPresentation("Math Formula", text.Trim()));

    private static PluginContentValue? ParseInline(string text)
        => new(Guid.Empty, Payload(new { latex = text.Trim() }), [], new PluginRecoveryPresentation("Inline Math", $"${text.Trim()}$"));
}
