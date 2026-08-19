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
    }
}
