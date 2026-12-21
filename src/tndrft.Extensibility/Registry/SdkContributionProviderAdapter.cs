using System.Collections.Immutable;
using tndrft.Domain.Blocks;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Contracts;
using tndrft.ImportExport.Contracts;
using tndrft.Plugin.SDK;

namespace tndrft.Extensibility.Registry;

internal sealed class SdkContributionProviderAdapter(
    string pluginId,
    PluginContext context,
    IPluginContributionProvider provider) : IHostContributionProvider
{
    public void RegisterContributions(IPluginRegistry registry)
        => provider.RegisterContributions(new Registry(pluginId, context, registry));

    private sealed class Registry(
        string pluginId,
        PluginContext context,
        IPluginRegistry registry) : IPluginContributionRegistry
    {
        public void AddCommand(PluginCommandContribution contribution)
            => registry.AddCommand(new HostCommandContribution(
                contribution.Id, contribution.Title,
                cancellationToken => contribution.ExecuteAsync(context, cancellationToken),
                contribution.CanExecute is null ? null : () => contribution.CanExecute(context),
                contribution.Order));

        public void AddMenuItem(PluginMenuItemContribution contribution)
            => registry.AddMenuItem(new HostMenuItemContribution(
                contribution.Id,
                contribution.Menu switch
                {
                    PluginMenuSlot.File => HostMenuSlots.File,
                    PluginMenuSlot.Edit => HostMenuSlots.Edit,
                    PluginMenuSlot.Insert => HostMenuSlots.Insert,
                    PluginMenuSlot.View => HostMenuSlots.View,
                    PluginMenuSlot.Plugins => HostMenuSlots.Plugins,
                    _ => throw new ArgumentOutOfRangeException(nameof(contribution))
                },
                contribution.Label, contribution.CommandId, contribution.Order,
                contribution.Shortcut, contribution.BeginGroup));

        public void AddToolbarGroup(PluginToolbarGroupContribution contribution)
            => registry.AddToolbarGroup(new HostToolbarGroupContribution(
                contribution.Id,
                contribution.Title,
                contribution.Buttons.Select(button => new HostToolbarButtonContribution(
                    button.Id,
                    button.CommandId,
                    button.Tooltip,
                    button.Order,
                    button.Icon,
                    button.Text)
                {
                    Layout = button.Layout switch
                    {
                        PluginToolbarButtonLayout.Compact => HostToolbarButtonLayout.Compact,
                        PluginToolbarButtonLayout.Large => HostToolbarButtonLayout.Large,
                        PluginToolbarButtonLayout.Wide => HostToolbarButtonLayout.Wide,
                        _ => throw new InvalidDataException(
                            $"Toolbar button '{button.Id}' uses an unknown layout value '{button.Layout}'.")
                    }
                }).ToArray()));

        public void AddPanel(PluginPanelContribution contribution)
            => registry.AddPanel(new HostPanelContribution(
                contribution.Id, contribution.Title,
                (HostPanelPlacement)contribution.DefaultPlacement,
                contribution.DefaultSize, contribution.Order));

        public void AddPanelAction(PluginPanelActionContribution contribution)
            => registry.AddPanelAction(new HostPanelActionContribution(
                contribution.Id, contribution.PanelId, contribution.Label,
                contribution.CommandId, contribution.Order, contribution.BeginGroup));

        public void AddImporter(PluginImporterContribution contribution)
            => registry.AddImporter(new HostImporterContribution(
                contribution.Id, contribution.Title,
                () => new SdkDocumentImporterAdapter(contribution.CreateImporter(), context),
                contribution.Order));

        public void AddExporter(PluginExporterContribution contribution)
            => registry.AddExporter(new HostExporterContribution(
                contribution.Id, contribution.Title, contribution.DefaultExtension,
                () => new SdkDocumentExporterAdapter(contribution.CreateExporter(), context),
                contribution.Order));

        public void AddMarkdownProjection(PluginMarkdownProjectionContribution contribution)
            => registry.AddMarkdownProjection(new MarkdownProjectionContribution(
                contribution.Id,
                pluginId,
                contribution.TypeId,
                new MarkdownProjection(
                    pluginId,
                    contribution.TypeId,
                    contribution.RenderBlock is null ? null : content => contribution.RenderBlock(ToSdk(content)),
                    contribution.RenderInline is null ? null : content => contribution.RenderInline(ToSdk(content)),
                    contribution.ParseBlock is null ? null : text => ToExchange(contribution.ParseBlock(text), pluginId, contribution.TypeId),
                    contribution.ParseInline is null ? null : text => ToExchange(contribution.ParseInline(text), pluginId, contribution.TypeId),
                    contribution.RenderMark is null ? null : (mark, text) => contribution.RenderMark(ToSdk(mark), text)),
                contribution.Order));

        public void AddPdfProjection(PluginPdfProjectionContribution contribution)
            => registry.AddPdfProjection(new PdfProjectionContribution(
                contribution.Id,
                pluginId,
                contribution.TypeId,
                new PdfProjection(
                    pluginId,
                    contribution.TypeId,
                    contribution.RenderBlock is null ? null : content => contribution.RenderBlock(ToSdk(content)),
                    contribution.RenderInline is null ? null : content => contribution.RenderInline(ToSdk(content)),
                    contribution.RenderMark is null ? null : (mark, text) => contribution.RenderMark(ToSdk(mark), text)),
                contribution.Order));

        public void AddBlock(PluginContentContribution contribution)
            => registry.AddDocumentBlock(new ProjectDocumentBlockContribution(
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
            => registry.AddInlineContent(new HostInlineContentContribution(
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
            => registry.AddInlineMark(new HostInlineMarkContribution(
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
            => registry.AddDocumentState(new ProjectDocumentStateContribution(
                contribution.Id, contribution.TypeId, contribution.CurrentSchemaVersion,
                contribution.MinimumReadableSchemaVersion,
                contribution.Migrations.IsDefaultOrEmpty
                    ? null
                    : contribution.Migrations.Select(step => new HostJsonMigrationStep(
                        step.FromVersion,
                        payload => step.Apply(PluginPayload.FromJsonObject(payload)).ToJsonObject())).ToArray(),
                contribution.Validate is null
                    ? null
                    : state => contribution.Validate(new PluginStateValue(state.Data, state.AssetIds)),
                contribution.Order));

        public void AddEditorExtension(PluginEditorExtensionContribution contribution)
            => registry.AddEditorExtension(new HostEditorExtensionContribution(
                contribution.Id, contribution.ScriptPath, contribution.StylePath, contribution.Order));

        public void AddFileDropHandler(PluginFileDropContribution contribution)
            => registry.AddFileDropHandler(new HostFileDropContribution(
                contribution.Id, contribution.Extensions,
                (path, cancellationToken) => contribution.HandleAsync(context, path, cancellationToken),
                contribution.Order));

        public void AddAppearance(PluginAppearanceContribution contribution)
            => registry.AddAppearance(new HostAppearanceContribution(
                contribution.Id,
                contribution.Title,
                contribution.SurfaceKind,
                contribution.SurfaceKind == PluginAppearanceSurfaceKind.Editor
                    ? $"{pluginId}.{contribution.TargetId}"
                    : contribution.TargetId,
                contribution.Colors.IsDefault ? [] : contribution.Colors,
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
                block.RecoveryRepresentation is null ? null : new PluginRecoveryPresentation(block.RecoveryRepresentation.Label, block.RecoveryRepresentation.PlainText),
                block.ExtensionData);

        private static PluginContentValue ToSdk(PluginInlineContent content)
            => new(Guid.Empty, content.Data, content.AssetIds,
                content.RecoveryRepresentation is null ? null : new PluginRecoveryPresentation(content.RecoveryRepresentation.Label, content.RecoveryRepresentation.PlainText),
                content.ExtensionData);

        private static ExchangePluginContent? ToExchange(
            PluginContentValue? content, string pluginId, string typeId)
            => content is null ? null : new(
                pluginId, typeId, 1, content.Data, content.AssetIds,
                content.RecoveryRepresentation is null ? null : new ExchangePluginRecoveryRepresentation(
                    content.RecoveryRepresentation.Label ?? "Plug-in content", content.RecoveryRepresentation.PlainText),
                content.ExtensionData);

        private static PluginContentValue ToSdk(ExchangePluginContent content)
            => new(
                Guid.Empty,
                content.Payload,
                content.AssetIds,
                content.Fallback is null
                    ? null
                    : new PluginRecoveryPresentation(content.Fallback.Label, content.Fallback.PlainText),
                content.ExtensionData);

        private static PluginInlineMarkValue ToSdk(ExchangeInlineMark mark)
            => new(mark.Id, mark.PluginId, mark.TypeId, mark.SchemaVersion, mark.Payload);

        private static PluginBlock ToDomainBlock(
            string pluginId, string typeId, int schemaVersion, PluginContentValue content)
            => PluginBlock.Create(
                content.Id == Guid.Empty ? Guid.NewGuid() : content.Id,
                pluginId, typeId, schemaVersion, content.Data, content.AssetIds,
                ToDomainRecovery(content.RecoveryRepresentation), content.ExtensionData);

        private static PluginInlineContent ToDomainInline(
            string pluginId, string typeId, int schemaVersion, PluginContentValue content)
            => PluginInlineContent.Create(
                pluginId, typeId, schemaVersion, content.Data, content.AssetIds,
                ToDomainRecovery(content.RecoveryRepresentation), content.ExtensionData);

        private static tndrft.Domain.Blocks.PluginRecoveryRepresentation? ToDomainRecovery(
            PluginRecoveryPresentation? recovery)
            => recovery is null ? null : tndrft.Domain.Blocks.PluginRecoveryRepresentation.Create(
                recovery.Label ?? "Plug-in content", recovery.PlainText);
    }
}
