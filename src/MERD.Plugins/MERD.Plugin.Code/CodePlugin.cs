using System.Text.Json.Nodes;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;

namespace MERD.Plugin.Code;

public sealed class CodePlugin : IMerdContributionProvider
{
    private const string CommandId = "antoniodim.merd.code.insert";

    public void RegisterContributions(IMerdPluginRegistry registry)
    {
        registry.AddCommand(new MerdCommandContribution(
            CommandId, "Code Block", (services, _) =>
            {
                services.GetRequiredService<IMerdEditorHost>().InsertContent(new JsonObject
                {
                    ["type"] = "codeBlock",
                    ["attrs"] = new JsonObject
                    {
                        ["blockId"] = Guid.NewGuid().ToString("D"),
                        ["role"] = "code"
                    }
                });
                return ValueTask.CompletedTask;
            }, services => services.GetRequiredService<IMerdEditorHost>().IsPageSelected, 600));
        registry.AddMenuItem(new MerdMenuItemContribution(
            "antoniodim.merd.code.menu.insert", MerdMenuSlots.Insert, "Code _Block", CommandId, 600, "Ctrl+Alt+C"));
        registry.AddToolbarItem(new MerdToolbarItemContribution(
            "antoniodim.merd.code.toolbar.insert", MerdToolbarGroups.Insert, CommandId,
            "Insert code block", 600, Text: "</>"));
        registry.AddDocumentBlock(new MerdDocumentBlockContribution(
            "antoniodim.merd.code.block", "code", 1, "codeBlock",
            ToEditorNode: CodeContentAdapter.ToEditor,
            FromEditorNode: CodeContentAdapter.FromEditor,
            ProjectNativeBlock: CodeContentAdapter.Project,
            MaterializeNativeBlock: CodeContentAdapter.Materialize));
    }
}
