using System.Collections.Immutable;
using System.Text.Json;
using MERD.Plugin.SDK;

namespace MERD.Plugin.Dictionary;

public sealed class DictionaryPlugin : IPluginContributionProvider
{
    public const string PluginId = "antoniodim.merd.dictionary";
    private const string CommandId = PluginId + ".insert";

    public void RegisterContributions(IPluginContributionRegistry registry)
    {
        registry.AddCommand(new PluginCommandContribution(
            CommandId, "Dictionary Entry", InsertDefinitionAsync,
            static context => context.Editor.IsPageSelected, 100));
        registry.AddMenuItem(new PluginMenuItemContribution(
            PluginId + ".menu.insert", PluginMenuSlot.Insert,
            "_Dictionary Entry…", CommandId, 100, "Ctrl+Alt+D"));
        registry.AddToolbarItem(new PluginToolbarItemContribution(
            PluginId + ".toolbar.insert", "insert", CommandId,
            "New dictionary entry", 100, Icon: "Assets/dictionary.png"));
        registry.AddPanel(new PluginPanelContribution(
            "dictionary", "Dictionary", PluginPanelPlacement.Right, 320, 200));
        registry.AddHostBlock(new PluginHostContentContribution(
            PluginId + ".definition", "definition", 1,
            "definitionBlock", "dictionary-definition",
            Validate: DictionaryContentIndex.Validate));
    }

    private static async ValueTask InsertDefinitionAsync(
        PluginContext context,
        CancellationToken cancellationToken)
    {
        var rawTerm = await context.Interactions.PromptAsync(
            new PluginPromptRequest("Term", Title: "New entry"), cancellationToken);
        if (rawTerm is null) return;
        var term = DictionaryContentIndex.NormalizeDisplayTerm(rawTerm);
        if (term.Length == 0)
        {
            await context.Interactions.ShowInfoAsync("Enter a term.", cancellationToken: cancellationToken);
            return;
        }
        if (term.Length > DictionaryContentIndex.MaxTermLength)
        {
            await context.Interactions.ShowInfoAsync(
                $"Terms are limited to {DictionaryContentIndex.MaxTermLength} characters.",
                cancellationToken: cancellationToken);
            return;
        }

        var snapshot = await context.Documents.GetSnapshotAsync(cancellationToken);
        var normalized = DictionaryContentIndex.NormalizeKey(term);
        var duplicate = DictionaryContentIndex.Build(snapshot)
            .FirstOrDefault(item => DictionaryContentIndex.NormalizeKey(item.Term) == normalized);
        if (duplicate is not null)
        {
            await context.Interactions.ShowInfoAsync(
                $"“{duplicate.Term}” already exists.", cancellationToken: cancellationToken);
            return;
        }

        var node = PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "definitionBlock",
            attrs = new { blockId = Guid.NewGuid().ToString("D"), term },
            content = new[] { new { type = "paragraph" } }
        }));
        await context.Editor.ExecuteAsync(new InsertPluginContentRequest(
            node, PluginEditorInsertionPlacement.TopLevelAfterSelection,
            ImmutableArray<Guid>.Empty), cancellationToken);
    }
}
