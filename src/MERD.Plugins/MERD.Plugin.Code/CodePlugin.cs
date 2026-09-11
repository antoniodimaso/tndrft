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
        registry.AddToolbarGroup(new PluginToolbarGroupContribution(
            "antoniodim.merd.code.toolbar", "Code",
            [new PluginToolbarButtonContribution(
                "antoniodim.merd.code.toolbar.insert", CommandId,
                "Insert code block", 600,
                Icon: "Assets/code-block.png",
                Text: "Code block")
            {
                Layout = PluginToolbarButtonLayout.Large
            }]));
        registry.AddBlock(new PluginContentContribution(
            "antoniodim.merd.code.block", "code", 1, "codeBlock",
            CodeContentAdapter.ToEditor, CodeContentAdapter.FromEditor,
            Validate: CodeContentAdapter.Validate));
        registry.AddAppearance(new PluginAppearanceContribution(
            "antoniodim.merd.code.appearance.editor",
            "Code blocks",
            PluginAppearanceSurfaceKind.Editor,
            "code",
            [
                new PluginThemeColorSlot(PluginThemeSlots.Background, "Block background", "Code", PluginThemeRole.Background, "#F7F5EF"),
                new PluginThemeColorSlot(PluginThemeSlots.Surface, "Line-number background", "Code", PluginThemeRole.Surface, "#F0EDE4"),
                new PluginThemeColorSlot(PluginThemeSlots.Text, "Code text", "Code", PluginThemeRole.Text),
                new PluginThemeColorSlot(PluginThemeSlots.MutedText, "Line numbers", "Code", PluginThemeRole.MutedText, "#B76C1A"),
                new PluginThemeColorSlot(PluginThemeSlots.ControlOutline, "Block outline", "Code", PluginThemeRole.ControlOutline, "#D6D0C1"),
                new PluginThemeColorSlot(PluginThemeSlots.Divider, "Line-number divider", "Code", PluginThemeRole.Divider, "#D6D0C1"),
                new PluginThemeColorSlot(PluginThemeSlots.Accent, "Selected block", "Code", PluginThemeRole.Accent, "#4A4334")
            ],
            600));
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
