using System.Collections.Immutable;
using System.Text.Json;
using tndrft.Plugin.SDK;
using tndrft.Plugin.UI.Contracts;

namespace tndrft.Plugin.Dictionary;

public sealed class DictionaryPlugin :
    IPluginContributionProvider,
    IPluginLifecycle,
    IPluginUiContributionProvider
{
    public const string PluginId = "antoniodim.tndrft.dictionary";
    private const string CommandId = PluginId + ".insert";
    private DictionaryRuntime? _runtime;

    public void RegisterContributions(IPluginContributionRegistry registry)
    {
        registry.AddCommand(new PluginCommandContribution(
            CommandId, "Dictionary Entry", InsertDefinitionAsync,
            static context => context.Editor.IsPageSelected, 100));
        registry.AddMenuItem(new PluginMenuItemContribution(
            PluginId + ".menu.insert", PluginMenuSlot.Insert,
            "_Dictionary Entry…", CommandId, 100, "Ctrl+Alt+D"));
        registry.AddToolbarGroup(new PluginToolbarGroupContribution(
            PluginId + ".toolbar", "Dictionary",
            [new PluginToolbarButtonContribution(
                PluginId + ".toolbar.insert", CommandId,
                "New dictionary entry", 100,
                Icon: "Assets/dictionary.png",
                Text: "Dictionary")
            {
                Layout = PluginToolbarButtonLayout.Large
            }]));
        registry.AddPanel(new PluginPanelContribution(
            "dictionary", "Dictionary", PluginPanelPlacement.Right, 320, 200));
        registry.AddAppearance(new PluginAppearanceContribution(
            PluginId + ".appearance.editor",
            "Dictionary entries",
            PluginAppearanceSurfaceKind.Editor,
            "dictionary",
            [
                new PluginThemeColorSlot(PluginThemeSlots.Background, "Entry background", "Entry", PluginThemeRole.Background),
                new PluginThemeColorSlot(PluginThemeSlots.Text, "Entry text", "Entry", PluginThemeRole.Text),
                new PluginThemeColorSlot(PluginThemeSlots.Surface, "Action surface", "Entry", PluginThemeRole.Surface),
                new PluginThemeColorSlot(PluginThemeSlots.ControlOutline, "Entry outline", "Entry", PluginThemeRole.Error),
                new PluginThemeColorSlot(PluginThemeSlots.Divider, "Entry section divider", "Entry", PluginThemeRole.Divider),
                new PluginThemeColorSlot(PluginThemeSlots.Accent, "Reference accent", "References", PluginThemeRole.Accent),
                new PluginThemeColorSlot(PluginThemeSlots.Error, "Destructive accent", "Entry", PluginThemeRole.Error)
            ],
            201));
        registry.AddBlock(new PluginContentContribution(
            PluginId + ".definition", "definition", 1, "definitionBlock",
            DictionaryDefinitionMapping.ToEditor,
            DictionaryDefinitionMapping.FromEditor,
            Validate: DictionaryContentIndex.Validate));
        registry.AddMarkdownProjection(new PluginMarkdownProjectionContribution(
            PluginId + ".markdown", "definition",
            RenderBlock: content =>
            {
                var term = content.Data["term"]?.GetValue<string>() ?? content.RecoveryRepresentation?.Label ?? "Definition";
                var text = content.RecoveryRepresentation?.PlainText ?? string.Empty;
                return $"> **{term}**\n" + string.Join("\n", text.Split('\n').Select(line => $"> {line}"));
            }));
        registry.AddPdfProjection(new PluginPdfProjectionContribution(
            PluginId + ".pdf", "definition",
            RenderBlock: content => new tndrft.ImportExport.Contracts.PdfRenderFragment(
                tndrft.ImportExport.Contracts.PdfFragmentKind.Box,
                $"{content.Data["term"]?.GetValue<string>() ?? content.RecoveryRepresentation?.Label ?? "Definition"}\n{content.RecoveryRepresentation?.PlainText ?? string.Empty}",
                Emphasized: true)));
    }

    public void RegisterUiContributions(IPluginUiContributionRegistry registry)
        => registry.AddPanel(new PluginPanelProviderContribution("dictionary", context =>
        {
            var runtime = _runtime
                ?? throw new InvalidOperationException("Dictionary has not completed initialization.");
            var panel = new DictionaryPanel(context, runtime);
            return new PluginPanelInstance(panel, null, new DisposableAction(panel.Dispose));
        }));

    public async ValueTask InitializeAsync(
        PluginContext context,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var runtime = new DictionaryRuntime(context);
        await runtime.InitializeAsync(cancellationToken).ConfigureAwait(false);
        _runtime = runtime;
    }

    public async ValueTask ShutdownAsync(CancellationToken cancellationToken = default)
    {
        var runtime = Interlocked.Exchange(ref _runtime, null);
        if (runtime is not null)
            await runtime.DisposeAsync().ConfigureAwait(false);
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

internal sealed class DisposableAction(Action? action = null) : IDisposable
{
    private Action? _action = action;
    public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
}
