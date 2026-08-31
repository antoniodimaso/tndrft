using System.Text.Json;
using MERD.Plugin.SDK;

namespace MERD.Plugin.Code;

public sealed class CodePlugin : IPluginContributionProvider
{
    private const string CommandId = "antoniodim.merd.code.insert";

    public void RegisterContributions(IPluginContributionRegistry registry)
    {
        registry.AddCommand(new PluginCommandContribution(
            CommandId,
            "Code Block",
            static async (context, cancellationToken) =>
            {
                var node = PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(new
                {
                    type = "codeBlock",
                    attrs = new { blockId = Guid.NewGuid().ToString("D"), role = "code" }
                }));
                await context.Editor.ExecuteAsync(new InsertPluginContentRequest(node), cancellationToken);
            },
            static context => context.Editor.IsPageSelected,
            600));
        registry.AddMenuItem(new PluginMenuItemContribution(
            "antoniodim.merd.code.menu.insert", PluginMenuSlot.Insert,
            "Code _Block", CommandId, 600, "Ctrl+Alt+C"));
        registry.AddToolbarItem(new PluginToolbarItemContribution(
            "antoniodim.merd.code.toolbar.insert", "insert", CommandId,
            "Insert code block", 600, Text: "</>"));
        registry.AddBlock(new PluginContentContribution(
            "antoniodim.merd.code.block", "code", 1, "codeBlock",
            CodeContentAdapter.ToEditor, CodeContentAdapter.FromEditor,
            Validate: CodeContentAdapter.Validate));
        registry.AddMarkdownProjection(new PluginMarkdownProjectionContribution(
            "antoniodim.merd.code.markdown", "code",
            RenderBlock: content => $"```\n{content.Data["text"]?.GetValue<string>() ?? content.RecoveryRepresentation?.PlainText ?? string.Empty}\n```",
            ParseBlock: text => new PluginContentValue(
                Guid.Empty,
                PluginPayload.FromJsonObject(new System.Text.Json.Nodes.JsonObject { ["text"] = text }),
                [], new PluginRecoveryPresentation("Code Block", text))));
        registry.AddPdfProjection(new PluginPdfProjectionContribution(
            "antoniodim.merd.code.pdf", "code",
            RenderBlock: content => new MERD.ImportExport.Contracts.PdfRenderFragment(
                MERD.ImportExport.Contracts.PdfFragmentKind.Box,
                content.Data["text"]?.GetValue<string>() ?? content.RecoveryRepresentation?.PlainText ?? string.Empty)));
    }
}
