using System.Collections.Immutable;
using MERD.Domain.Blocks;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Contracts;
using MERD.ImportExport.Contracts;
using MERD.Plugin.SDK;

namespace MERD.Extensibility.Registry;

internal sealed class SdkContributionProviderAdapter(
    string pluginId,
    PluginContext context,
    IPluginContributionProvider provider) : IMerdContributionProvider
{
    public void RegisterContributions(IMerdPluginRegistry registry)
        => provider.RegisterContributions(new Registry(pluginId, context, registry));

    private sealed class Registry(
        string pluginId,
        PluginContext context,
        IMerdPluginRegistry registry) : IPluginContributionRegistry
    {
        public void AddCommand(PluginCommandContribution contribution)
            => registry.AddCommand(new MerdCommandContribution(
                contribution.Id, contribution.Title,
                cancellationToken => contribution.ExecuteAsync(context, cancellationToken),
                contribution.CanExecute is null ? null : () => contribution.CanExecute(context),
                contribution.Order));

        public void AddMenuItem(PluginMenuItemContribution contribution)
            => registry.AddMenuItem(new MerdMenuItemContribution(
                contribution.Id,
                contribution.Menu switch
                {
                    PluginMenuSlot.File => MerdMenuSlots.File,
                    PluginMenuSlot.Edit => MerdMenuSlots.Edit,
                    PluginMenuSlot.Insert => MerdMenuSlots.Insert,
                    PluginMenuSlot.View => MerdMenuSlots.View,
                    PluginMenuSlot.Plugins => MerdMenuSlots.Plugins,
                    _ => throw new ArgumentOutOfRangeException(nameof(contribution))
                },
                contribution.Label, contribution.CommandId, contribution.Order,
                contribution.Shortcut, contribution.BeginGroup));

        public void AddToolbarItem(PluginToolbarItemContribution contribution)
            => registry.AddToolbarItem(new MerdToolbarItemContribution(
                contribution.Id, contribution.GroupId, contribution.CommandId,
                contribution.Tooltip, contribution.Order, contribution.Icon,
                contribution.Text, contribution.BeginGroup));

        public void AddPanel(PluginPanelContribution contribution)
            => registry.AddPanel(new MerdPanelContribution(
                contribution.Id, contribution.Title,
                (MerdPanelPlacement)contribution.DefaultPlacement,
                contribution.DefaultSize, contribution.Order));

        public void AddPanelAction(PluginPanelActionContribution contribution)
            => registry.AddPanelAction(new MerdPanelActionContribution(
                contribution.Id, contribution.PanelId, contribution.Label,
                contribution.CommandId, contribution.Order, contribution.BeginGroup));

        public void AddImporter(PluginImporterContribution contribution)
            => registry.AddImporter(new MerdImporterContribution(
                contribution.Id, contribution.Title,
                () => new SdkDocumentImporterAdapter(contribution.CreateImporter(), context),
                contribution.Order));

        public void AddExporter(PluginExporterContribution contribution)
            => registry.AddExporter(new MerdExporterContribution(
                contribution.Id, contribution.Title, contribution.DefaultExtension,
                () => new SdkDocumentExporterAdapter(contribution.CreateExporter(), context),
                contribution.Order));

        public void AddMarkdownProjection(PluginMarkdownProjectionContribution contribution)
            => registry.AddMarkdownProjection(new MerdMarkdownProjectionContribution(
                contribution.Id,
                pluginId,
                contribution.TypeId,
                new MerdMarkdownProjection(
                    pluginId,
                    contribution.TypeId,
                    contribution.RenderBlock is null ? null : content => contribution.RenderBlock(ToSdk(content)),
                    contribution.RenderInline is null ? null : content => contribution.RenderInline(ToSdk(content)),
                    contribution.ParseBlock is null ? null : text => ToExchange(contribution.ParseBlock(text), pluginId, contribution.TypeId),
                    contribution.ParseInline is null ? null : text => ToExchange(contribution.ParseInline(text), pluginId, contribution.TypeId),
                    contribution.RenderMark is null ? null : (mark, text) => contribution.RenderMark(ToSdk(mark), text)),
                contribution.Order));

        public void AddPdfProjection(PluginPdfProjectionContribution contribution)
            => registry.AddPdfProjection(new MerdPdfProjectionContribution(
                contribution.Id,
                pluginId,
                contribution.TypeId,
                new MerdPdfProjection(
                    pluginId,
                    contribution.TypeId,
                    contribution.RenderBlock is null ? null : content => contribution.RenderBlock(ToSdk(content)),
                    contribution.RenderInline is null ? null : content => contribution.RenderInline(ToSdk(content)),
                    contribution.RenderMark is null ? null : (mark, text) => contribution.RenderMark(ToSdk(mark), text)),
                contribution.Order));

        public void AddBlock(PluginContentContribution contribution)
            => registry.AddDocumentBlock(new MerdDocumentBlockContribution(
                contribution.Id, contribution.TypeId, contribution.CurrentSchemaVersion,
                contribution.EditorNodeType,
                block => contribution.ToEditorNode(ToSdk(block)).ToJsonObject(),
                node => ToDomainBlock(
                    pluginId, contribution.TypeId, contribution.CurrentSchemaVersion,
                    contribution.FromEditorNode(PluginPayload.FromJsonObject(node))),
                contribution.Order, contribution.MinimumReadableSchemaVersion,
                Migrate: CreateMigration(contribution),
                ValidateContent: contribution.Validate is null
                    ? null
                    : block => contribution.Validate(ToSdk(block)),
                SearchText: contribution.SearchText is null
                    ? null
                    : block => contribution.SearchText(ToSdk(block))));

        public void AddInline(PluginContentContribution contribution)
            => registry.AddInlineContent(new MerdInlineContentContribution(
                contribution.Id, contribution.TypeId, contribution.CurrentSchemaVersion,
                contribution.EditorNodeType,
                content => contribution.ToEditorNode(ToSdk(content)).ToJsonObject(),
                node => ToDomainInline(
                    pluginId, contribution.TypeId, contribution.CurrentSchemaVersion,
                    contribution.FromEditorNode(PluginPayload.FromJsonObject(node))),
                contribution.Order, contribution.MinimumReadableSchemaVersion,
                Migrate: CreateMigration(contribution),
                ValidateContent: contribution.Validate is null
                    ? null
                    : content => contribution.Validate(ToSdk(content)),
                SearchText: contribution.SearchText is null
                    ? null
                    : content => contribution.SearchText(ToSdk(content))));

        public void AddInlineMark(PluginInlineMarkContribution contribution)
            => registry.AddInlineMark(new MerdInlineMarkContribution(
                contribution.Id, pluginId, contribution.TypeId, contribution.CurrentSchemaVersion,
                contribution.MinimumReadableSchemaVersion,
                CreateMigration(contribution),
                contribution.Validate is null
                    ? null
                    : mark => contribution.Validate(new PluginContentValue(
                        Guid.Empty, mark.Payload, [], null, null)),
                contribution.Order,
                contribution.EditorMarkType));

        public void AddDocumentState(PluginStateContribution contribution)
            => registry.AddDocumentState(new MerdDocumentStateContribution(
                contribution.Id, contribution.TypeId, contribution.CurrentSchemaVersion,
                contribution.MinimumReadableSchemaVersion,
                contribution.Migrations.IsDefaultOrEmpty
                    ? null
                    : contribution.Migrations.Select(step => new MerdJsonMigrationStep(
                        step.FromVersion,
                        payload => step.Apply(PluginPayload.FromJsonObject(payload)).ToJsonObject())).ToArray(),
                contribution.Validate is null
                    ? null
                    : state => contribution.Validate(new PluginStateValue(state.Data, state.AssetIds)),
                contribution.Order));

        public void AddEditorExtension(PluginEditorExtensionContribution contribution)
            => registry.AddEditorExtension(new MerdEditorExtensionContribution(
                contribution.Id, contribution.ScriptPath, contribution.StylePath, contribution.Order));

        public void AddFileDropHandler(PluginFileDropContribution contribution)
            => registry.AddFileDropHandler(new MerdFileDropContribution(
                contribution.Id, contribution.Extensions,
                (path, cancellationToken) => contribution.HandleAsync(context, path, cancellationToken),
                contribution.Order));

        private static Func<int, System.Text.Json.Nodes.JsonObject, System.Text.Json.Nodes.JsonObject>? CreateMigration(
            PluginContentContribution contribution)
            => contribution.Migrations.IsDefaultOrEmpty ? null : (version, payload) => ApplyMigrations(
                version, PluginPayload.FromJsonObject(payload), contribution.Migrations).ToJsonObject();

        private static Func<int, System.Text.Json.Nodes.JsonObject, System.Text.Json.Nodes.JsonObject>? CreateMigration(
            PluginInlineMarkContribution contribution)
            => contribution.Migrations.IsDefaultOrEmpty ? null : (version, payload) => ApplyMigrations(
                version, PluginPayload.FromJsonObject(payload), contribution.Migrations).ToJsonObject();

        private static PluginPayload ApplyMigrations(
            int version, PluginPayload payload, ImmutableArray<PluginMigrationStep> migrations)
        {
            var current = payload;
            var next = version;
            while (true)
            {
                var step = migrations.FirstOrDefault(candidate => candidate.FromVersion == next);
                if (step is null) return current;
                current = step.Apply(current);
                next++;
            }
        }

        private static PluginContentValue ToSdk(PluginBlock block)
            => new(block.Id, block.Data, block.AssetIds,
                block.Fallback is null ? null : new PluginFallback(block.Fallback.Label, block.Fallback.PlainText),
                block.ExtensionData);

        private static PluginContentValue ToSdk(PluginInlineContent content)
            => new(Guid.Empty, content.Data, content.AssetIds,
                content.Fallback is null ? null : new PluginFallback(content.Fallback.Label, content.Fallback.PlainText),
                content.ExtensionData);

        private static MerdExchangePluginContent? ToExchange(
            PluginContentValue? content, string pluginId, string typeId)
            => content is null ? null : new(
                pluginId, typeId, 1, content.Data, content.AssetIds,
                content.Fallback is null ? null : new MerdExchangeFallback(
                    content.Fallback.Label ?? "Plug-in content", content.Fallback.PlainText),
                content.ExtensionData);

        private static PluginContentValue ToSdk(MerdExchangePluginContent content)
            => new(
                Guid.Empty,
                content.Payload,
                content.AssetIds,
                content.Fallback is null
                    ? null
                    : new PluginFallback(content.Fallback.Label, content.Fallback.PlainText),
                content.ExtensionData);

        private static PluginInlineMarkValue ToSdk(MerdExchangeInlineMark mark)
            => new(mark.Id, mark.PluginId, mark.TypeId, mark.SchemaVersion, mark.Payload);

        private static PluginBlock ToDomainBlock(
            string pluginId, string typeId, int schemaVersion, PluginContentValue content)
            => PluginBlock.Create(
                content.Id == Guid.Empty ? Guid.NewGuid() : content.Id,
                pluginId, typeId, schemaVersion, content.Data, content.AssetIds,
                ToDomainFallback(content.Fallback), content.ExtensionData);

        private static PluginInlineContent ToDomainInline(
            string pluginId, string typeId, int schemaVersion, PluginContentValue content)
            => PluginInlineContent.Create(
                pluginId, typeId, schemaVersion, content.Data, content.AssetIds,
                ToDomainFallback(content.Fallback), content.ExtensionData);

        private static PluginContentFallback? ToDomainFallback(PluginFallback? fallback)
            => fallback is null ? null : PluginContentFallback.Create(
                fallback.Label ?? "Plug-in content", fallback.PlainText);
    }
}
