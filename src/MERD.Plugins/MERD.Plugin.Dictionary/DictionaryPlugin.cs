using MERD.Plugin.Dictionary.Views;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Presentation.ViewModels;

namespace MERD.Plugin.Dictionary;

public sealed class DictionaryPlugin : IMerdContributionProvider
{
    private const string CommandId = "antoniodim.merd.dictionary.insert";

    public void RegisterContributions(IMerdPluginRegistry registry)
    {
        registry.AddCommand(new MerdCommandContribution(
            CommandId, "Dictionary Entry",
            (services, _) => new ValueTask(services.GetRequiredService<MainWindowViewModel>().InsertDefinitionCommand.ExecuteAsync(null)),
            services => services.GetRequiredService<MainWindowViewModel>().IsPageSelected, 100));
        registry.AddMenuItem(new MerdMenuItemContribution(
            "antoniodim.merd.dictionary.menu.insert", MerdMenuSlots.Insert, "_Dictionary Entry…", CommandId, 100, "Ctrl+Alt+D"));
        registry.AddToolbarItem(new MerdToolbarItemContribution(
            "antoniodim.merd.dictionary.toolbar.insert", MerdToolbarGroups.Insert, CommandId,
            "Insert dictionary entry", 100, "avares://MERD.Plugin.Dictionary/Assets/dictionary.png"));
        registry.AddPanel(new MerdPanelContribution(
            "dictionary", "Dictionary", MerdPanelPlacement.Right, 320,
            services => new DictionaryView(services.GetRequiredService<MainWindowViewModel>()), 200));
        registry.AddDocumentBlock(new MerdDocumentBlockContribution(
            "antoniodim.merd.dictionary.definition", "definition", 1, "definitionBlock",
            ProjectNativeBlock: DefinitionContentAdapter.Project,
            MaterializeNativeBlock: DefinitionContentAdapter.Materialize));
    }
}
