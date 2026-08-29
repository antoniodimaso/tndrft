using System.Text;
using MERD.Extensibility;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;

namespace MERD.Extensibility.Registry;

public sealed class MerdPluginRegistry : IReadOnlyMerdPluginRegistry
{
    private readonly Dictionary<string, RegisteredContribution<MerdCommandContribution>> _commands = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdMenuItemContribution>> _menuItems = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdToolbarItemContribution>> _toolbarItems = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdPanelContribution>> _panels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdPanelActionContribution>> _panelActions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdImporterContribution>> _importers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdExporterContribution>> _exporters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdMarkdownProjectionContribution>> _markdownProjections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdPdfProjectionContribution>> _pdfProjections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdDocumentBlockContribution>> _blocks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdInlineContentContribution>> _inline = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdInlineMarkContribution>> _inlineMarks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdDocumentStateContribution>> _states = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdEditorExtensionContribution>> _editorExtensions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MerdFileDropContribution>> _fileDropHandlers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MerdPluginStatus> _plugins = new(StringComparer.Ordinal);
    private readonly HashSet<string> _contributionIds = new(StringComparer.Ordinal);
    private RegisteredContribution<MerdCommandContribution>[]? _orderedCommands;
    private RegisteredContribution<MerdMenuItemContribution>[]? _orderedMenuItems;
    private RegisteredContribution<MerdToolbarItemContribution>[]? _orderedToolbarItems;
    private RegisteredContribution<MerdPanelContribution>[]? _orderedPanels;
    private RegisteredContribution<MerdPanelActionContribution>[]? _orderedPanelActions;
    private RegisteredContribution<MerdImporterContribution>[]? _orderedImporters;
    private RegisteredContribution<MerdExporterContribution>[]? _orderedExporters;
    private RegisteredContribution<MerdMarkdownProjectionContribution>[]? _orderedMarkdownProjections;
    private RegisteredContribution<MerdPdfProjectionContribution>[]? _orderedPdfProjections;
    private RegisteredContribution<MerdDocumentBlockContribution>[]? _orderedDocumentBlocks;
    private RegisteredContribution<MerdInlineContentContribution>[]? _orderedInlineContents;
    private RegisteredContribution<MerdInlineMarkContribution>[]? _orderedInlineMarks;
    private RegisteredContribution<MerdDocumentStateContribution>[]? _orderedDocumentStates;
    private RegisteredContribution<MerdEditorExtensionContribution>[]? _orderedEditorExtensions;
    private RegisteredContribution<MerdFileDropContribution>[]? _orderedFileDropHandlers;
    private MerdPluginStatus[]? _orderedPlugins;
    private bool _sealed;

    public IReadOnlyList<RegisteredContribution<MerdCommandContribution>> Commands => Ordered(_commands.Values, ref _orderedCommands);
    public IReadOnlyList<RegisteredContribution<MerdMenuItemContribution>> MenuItems => Ordered(_menuItems.Values, ref _orderedMenuItems);
    public IReadOnlyList<RegisteredContribution<MerdToolbarItemContribution>> ToolbarItems => Ordered(_toolbarItems.Values, ref _orderedToolbarItems);
    public IReadOnlyList<RegisteredContribution<MerdPanelContribution>> Panels => Ordered(_panels.Values, ref _orderedPanels);
    public IReadOnlyList<RegisteredContribution<MerdPanelActionContribution>> PanelActions => Ordered(_panelActions.Values, ref _orderedPanelActions);
    public IReadOnlyList<RegisteredContribution<MerdImporterContribution>> Importers => Ordered(_importers.Values, ref _orderedImporters);
    public IReadOnlyList<RegisteredContribution<MerdExporterContribution>> Exporters => Ordered(_exporters.Values, ref _orderedExporters);
    public IReadOnlyList<RegisteredContribution<MerdMarkdownProjectionContribution>> MarkdownProjections => Ordered(_markdownProjections.Values, ref _orderedMarkdownProjections);
    public IReadOnlyList<RegisteredContribution<MerdPdfProjectionContribution>> PdfProjections => Ordered(_pdfProjections.Values, ref _orderedPdfProjections);
    public IReadOnlyList<RegisteredContribution<MerdDocumentBlockContribution>> DocumentBlocks => Ordered(_blocks.Values, ref _orderedDocumentBlocks);
    public IReadOnlyList<RegisteredContribution<MerdInlineContentContribution>> InlineContents => Ordered(_inline.Values, ref _orderedInlineContents);
    public IReadOnlyList<RegisteredContribution<MerdInlineMarkContribution>> InlineMarks => Ordered(_inlineMarks.Values, ref _orderedInlineMarks);
    public IReadOnlyList<RegisteredContribution<MerdDocumentStateContribution>> DocumentStates => Ordered(_states.Values, ref _orderedDocumentStates);
    public IReadOnlyList<RegisteredContribution<MerdEditorExtensionContribution>> EditorExtensions => Ordered(_editorExtensions.Values, ref _orderedEditorExtensions);
    public IReadOnlyList<RegisteredContribution<MerdFileDropContribution>> FileDropHandlers => Ordered(_fileDropHandlers.Values, ref _orderedFileDropHandlers);
    public IReadOnlyList<MerdPluginStatus> Plugins => OrderedPlugins();

    public void Register(
        MerdPluginMetadata metadata,
        MerdPluginOrigin origin,
        string packagePath,
        IReadOnlyList<string> capabilities,
        IMerdContributionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        EnsureMutable();
        metadata.Validate();
        if (_plugins.ContainsKey(metadata.Id))
        {
            throw new InvalidOperationException($"Plug-in '{metadata.Id}' is already registered.");
        }

        _plugins.Add(metadata.Id, new MerdPluginStatus(
            metadata, MerdPluginState.Discovered, origin, packagePath, capabilities));
        try
        {
            provider.RegisterContributions(new ScopedRegistry(this, MerdContributionOwner.FromPlugin(metadata)));
            ValidateContributions(metadata.Id);
            ValidateDeclaredCapabilities(metadata.Id, capabilities);
            ValidateReferences(metadata.Id);
            ValidateEditorNodeTypes();
            ValidateFileDropExtensions();
            _plugins[metadata.Id] = new MerdPluginStatus(
                metadata, MerdPluginState.Active, origin, packagePath, capabilities);
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            RemoveContributions(metadata.Id);
            _plugins[metadata.Id] = new MerdPluginStatus(
                metadata, MerdPluginState.Failed, origin, packagePath, capabilities, exception.Message);
            throw new InvalidOperationException($"Plug-in '{metadata.Id}' could not be registered.", exception);
        }
    }

    public void RegisterCore(Action<IMerdPluginRegistry> register)
    {
        ArgumentNullException.ThrowIfNull(register);
        EnsureMutable();
        register(new ScopedRegistry(this, MerdContributionOwner.Core));
        ValidateContributions();
        ValidateReferences();
        ValidateEditorNodeTypes();
        ValidateFileDropExtensions();
    }

    public void RecordDisabled(
        MerdPluginMetadata metadata,
        MerdPluginOrigin origin,
        string packagePath,
        IReadOnlyList<string> capabilities,
        string diagnostic)
    {
        EnsureMutable();
        metadata.Validate();
        if (_plugins.ContainsKey(metadata.Id))
        {
            throw new InvalidOperationException($"Plug-in '{metadata.Id}' is already registered.");
        }
        _plugins.Add(metadata.Id, new MerdPluginStatus(
            metadata, MerdPluginState.Disabled, origin, packagePath, capabilities, diagnostic));
    }

    public void RecordUnavailable(
        MerdPluginMetadata metadata,
        MerdPluginState state,
        MerdPluginOrigin origin,
        string packagePath,
        IReadOnlyList<string> capabilities,
        string diagnostic)
    {
        EnsureMutable();
        if (state is not (MerdPluginState.Failed or MerdPluginState.Incompatible))
        {
            throw new ArgumentOutOfRangeException(nameof(state));
        }
        metadata.Validate();
        if (!_plugins.TryAdd(metadata.Id, new MerdPluginStatus(
                metadata, state, origin, packagePath, capabilities, diagnostic)))
        {
            throw new InvalidOperationException($"Plug-in '{metadata.Id}' is already registered.");
        }
    }

    public void Fail(string pluginId, string diagnostic)
    {
        EnsureMutable();
        if (!_plugins.TryGetValue(pluginId, out var status)) return;
        RemoveContributions(pluginId);
        _plugins[pluginId] = status with { State = MerdPluginState.Failed, Diagnostic = diagnostic };
    }

    public void Seal()
    {
        ValidateContributions();
        ValidateReferences();
        ValidateEditorNodeTypes();
        ValidateFileDropExtensions();
        _sealed = true;
    }

    public bool TryGetCommand(string id, out RegisteredContribution<MerdCommandContribution>? command)
        => _commands.TryGetValue(id, out command);

    public bool TryGetDocumentBlock(string pluginId, string typeId, out RegisteredContribution<MerdDocumentBlockContribution>? contribution)
        => _blocks.TryGetValue(ContentKey(pluginId, typeId), out contribution);

    public bool TryGetInlineContent(string pluginId, string typeId, out RegisteredContribution<MerdInlineContentContribution>? contribution)
        => _inline.TryGetValue(ContentKey(pluginId, typeId), out contribution);

    public bool TryGetInlineMark(string pluginId, string typeId, out RegisteredContribution<MerdInlineMarkContribution>? contribution)
        => _inlineMarks.TryGetValue(ContentKey(pluginId, typeId), out contribution);

    public bool TryGetDocumentState(string pluginId, string typeId, out RegisteredContribution<MerdDocumentStateContribution>? contribution)
        => _states.TryGetValue(ContentKey(pluginId, typeId), out contribution);

    public string CreateDiagnosticSnapshot()
    {
        var builder = new StringBuilder();
        foreach (var plugin in Plugins)
        {
            builder.Append(plugin.Metadata.Id)
                .Append(" | ").Append(plugin.Metadata.Version)
                .Append(" | ").Append(plugin.Metadata.Author)
                .Append(" | ").Append(plugin.Origin.ToString().ToLowerInvariant())
                .Append(" | ").Append(plugin.State);
            if (!string.IsNullOrWhiteSpace(plugin.Diagnostic))
            {
                builder.Append(" | ").Append(plugin.Diagnostic);
            }
            builder.AppendLine();
        }

        AppendContributions(builder, "commands", Commands);
        AppendContributions(builder, "menu", MenuItems);
        AppendContributions(builder, "toolbar", ToolbarItems);
        AppendContributions(builder, "panels", Panels);
        AppendContributions(builder, "panel-actions", PanelActions);
        AppendContributions(builder, "importers", Importers);
        AppendContributions(builder, "exporters", Exporters);
        AppendContributions(builder, "markdown-projections", MarkdownProjections);
        AppendContributions(builder, "pdf-projections", PdfProjections);
        AppendContributions(builder, "blocks", DocumentBlocks);
        AppendContributions(builder, "inline", InlineContents);
        AppendContributions(builder, "inline-marks", InlineMarks);
        AppendContributions(builder, "state", DocumentStates);
        AppendContributions(builder, "editor", EditorExtensions);
        AppendContributions(builder, "file-drop", FileDropHandlers);
        return builder.ToString();
    }

    private static void AppendContributions<T>(StringBuilder builder, string label, IReadOnlyList<RegisteredContribution<T>> values)
        where T : MerdContribution
    {
        builder.Append(label).Append(':');
        foreach (var value in values)
        {
            builder.Append(' ').Append(value.Contribution.Id).Append('[').Append(value.Owner.Id).Append(']');
        }
        builder.AppendLine();
    }

    private void ValidateContributions(string? pluginId = null)
    {
        bool Included(string ownerId)
            => pluginId is null || string.Equals(ownerId, pluginId, StringComparison.Ordinal);

        foreach (var item in _commands.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireText(item.Contribution.Title, item.Contribution.Id, "command title");
            ArgumentNullException.ThrowIfNull(item.Contribution.ExecuteAsync);
        }
        foreach (var item in _menuItems.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireIdentifier(item.Contribution.MenuId, item.Contribution.Id, "menu");
            if (!MerdMenuSlots.IsKnown(item.Contribution.MenuId))
            {
                throw new InvalidDataException($"Menu item '{item.Contribution.Id}' uses unknown menu slot '{item.Contribution.MenuId}'.");
            }
            RequireText(item.Contribution.Label, item.Contribution.Id, "menu label");
            RequireIdentifier(item.Contribution.CommandId, item.Contribution.Id, "command");
        }
        foreach (var item in _toolbarItems.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireIdentifier(item.Contribution.GroupId, item.Contribution.Id, "toolbar group");
            RequireIdentifier(item.Contribution.CommandId, item.Contribution.Id, "command");
            RequireText(item.Contribution.Tooltip, item.Contribution.Id, "toolbar tooltip");
            if (string.IsNullOrWhiteSpace(item.Contribution.Icon) && string.IsNullOrWhiteSpace(item.Contribution.Text))
            {
                throw new InvalidDataException($"Toolbar item '{item.Contribution.Id}' has no icon or text.");
            }
        }
        foreach (var item in _panels.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireText(item.Contribution.Title, item.Contribution.Id, "panel title");
            if (!double.IsFinite(item.Contribution.DefaultSize) || item.Contribution.DefaultSize <= 0)
            {
                throw new InvalidDataException($"Panel '{item.Contribution.Id}' has an invalid default size.");
            }
        }
        foreach (var item in _panelActions.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireIdentifier(item.Contribution.PanelId, item.Contribution.Id, "panel");
            RequireText(item.Contribution.Label, item.Contribution.Id, "panel action label");
            RequireIdentifier(item.Contribution.CommandId, item.Contribution.Id, "command");
        }
        foreach (var item in _importers.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireText(item.Contribution.Title, item.Contribution.Id, "importer title");
            ArgumentNullException.ThrowIfNull(item.Contribution.CreateImporter);
        }
        foreach (var item in _exporters.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireText(item.Contribution.Title, item.Contribution.Id, "exporter title");
            RequireText(item.Contribution.DefaultExtension, item.Contribution.Id, "default extension");
            ArgumentNullException.ThrowIfNull(item.Contribution.CreateExporter);
        }
        foreach (var item in _markdownProjections.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireIdentifier(item.Contribution.PluginId, item.Contribution.Id, "projection plugin");
            RequireIdentifier(item.Contribution.TypeId, item.Contribution.Id, "projection type");
            ArgumentNullException.ThrowIfNull(item.Contribution.Projection);
        }
        foreach (var item in _pdfProjections.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireIdentifier(item.Contribution.PluginId, item.Contribution.Id, "projection plugin");
            RequireIdentifier(item.Contribution.TypeId, item.Contribution.Id, "projection type");
            ArgumentNullException.ThrowIfNull(item.Contribution.Projection);
        }
        foreach (var item in _blocks.Values.Where(item => Included(item.Owner.Id)))
        {
            ValidateContentContribution(
                item.Contribution.Id,
                item.Contribution.MinimumReadableSchemaVersion,
                item.Contribution.CurrentSchemaVersion,
                item.Contribution.ToEditorNode ?? (Delegate?)item.Contribution.ToEditorNodeWithContext,
                item.Contribution.FromEditorNode ?? (Delegate?)item.Contribution.FromEditorNodeWithContext);
            if (item.Contribution.ToEditorNode is not null && item.Contribution.ToEditorNodeWithContext is not null)
                throw new InvalidDataException($"Content contribution '{item.Contribution.Id}' provides two block editor mapper strategies.");
            if (item.Contribution.FromEditorNode is not null && item.Contribution.FromEditorNodeWithContext is not null)
                throw new InvalidDataException($"Content contribution '{item.Contribution.Id}' provides two block editor mapper strategies.");
        }
        foreach (var item in _inline.Values.Where(item => Included(item.Owner.Id)))
        {
            ValidateContentContribution(
                item.Contribution.Id,
                item.Contribution.MinimumReadableSchemaVersion,
                item.Contribution.CurrentSchemaVersion,
                item.Contribution.ToEditorNode ?? (Delegate?)item.Contribution.ToEditorNodeWithContext,
                item.Contribution.FromEditorNode ?? (Delegate?)item.Contribution.FromEditorNodeWithContext);
            if (item.Contribution.ToEditorNode is not null && item.Contribution.ToEditorNodeWithContext is not null)
                throw new InvalidDataException($"Content contribution '{item.Contribution.Id}' provides two inline editor mapper strategies.");
            if (item.Contribution.FromEditorNode is not null && item.Contribution.FromEditorNodeWithContext is not null)
                throw new InvalidDataException($"Content contribution '{item.Contribution.Id}' provides two inline editor mapper strategies.");
        }
        foreach (var item in _inlineMarks.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireIdentifier(item.Contribution.PluginId, item.Contribution.Id, "annotation plugin");
            if (item.Contribution.MinimumReadableSchemaVersion < 1
                || item.Contribution.CurrentSchemaVersion < item.Contribution.MinimumReadableSchemaVersion
                || (item.Contribution.CurrentSchemaVersion > item.Contribution.MinimumReadableSchemaVersion
                    && item.Contribution.Migrate is null))
            {
                throw new InvalidDataException($"Annotation contribution '{item.Contribution.Id}' has an invalid schema range.");
            }
            RequireText(item.Contribution.EditorMarkType, item.Contribution.Id, "annotation editor mark type");
        }
        foreach (var item in _states.Values.Where(item => Included(item.Owner.Id)))
        {
            ValidateStateContribution(item.Contribution);
        }
        foreach (var item in _editorExtensions.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireText(item.Contribution.ScriptPath, item.Contribution.Id, "editor script path");
            if (!File.Exists(item.Contribution.ScriptPath))
            {
                throw new FileNotFoundException($"Editor extension script for '{item.Contribution.Id}' was not found.", item.Contribution.ScriptPath);
            }
            if (!string.IsNullOrWhiteSpace(item.Contribution.StylePath) && !File.Exists(item.Contribution.StylePath))
            {
                throw new FileNotFoundException($"Editor extension style for '{item.Contribution.Id}' was not found.", item.Contribution.StylePath);
            }
        }
        foreach (var item in _fileDropHandlers.Values.Where(item => Included(item.Owner.Id)))
        {
            ArgumentNullException.ThrowIfNull(item.Contribution.HandleAsync);
            if (item.Contribution.Extensions.Count == 0)
            {
                throw new InvalidDataException($"File-drop contribution '{item.Contribution.Id}' has no extensions.");
            }
            foreach (var extension in item.Contribution.Extensions)
            {
                if (string.IsNullOrWhiteSpace(extension) || extension[0] != '.' || extension.Length < 2
                    || extension.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_')))
                {
                    throw new InvalidDataException(
                        $"File-drop contribution '{item.Contribution.Id}' has invalid extension '{extension}'.");
                }
            }
        }
    }

    private void ValidateDeclaredCapabilities(string pluginId, IReadOnlyList<string> capabilities)
    {
        var declared = capabilities.ToHashSet(StringComparer.Ordinal);

        RequireCapability(_commands.Values, "commands");
        RequireCapability(_menuItems.Values, "menus");
        RequireCapability(_toolbarItems.Values, "toolbar");
        RequireCapability(_panels.Values, "panels");
        RequireCapability(_panelActions.Values, "panels");
        RequireCapability(_importers.Values, "importers");
        RequireCapability(_exporters.Values, "exporters");
        RequireCapability(_editorExtensions.Values, "editor");
        RequireCapability(_fileDropHandlers.Values, "file-drop");
        RequireCapability(_states.Values, "state");

        if ((_blocks.Values.Any(IsOwned)
             || _inline.Values.Any(IsOwned)
             || _inlineMarks.Values.Any(IsOwned)
             || _markdownProjections.Values.Any(IsOwned)
             || _pdfProjections.Values.Any(IsOwned))
            && !declared.Contains("document-content"))
        {
            throw new InvalidDataException(
                $"Plug-in '{pluginId}' provides document content without declaring capability 'document-content'.");
        }

        return;

        bool IsOwned<T>(RegisteredContribution<T> contribution) where T : MerdContribution
            => string.Equals(contribution.Owner.Id, pluginId, StringComparison.Ordinal);

        void RequireCapability<T>(IEnumerable<RegisteredContribution<T>> contributions, string capability)
            where T : MerdContribution
        {
            if (contributions.Any(IsOwned) && !declared.Contains(capability))
            {
                throw new InvalidDataException(
                    $"Plug-in '{pluginId}' provides {capability} without declaring capability '{capability}'.");
            }
        }
    }

    private static void ValidateContentContribution(
        string id,
        int minimumSchemaVersion,
        int currentSchemaVersion,
        Delegate? toEditor,
        Delegate? fromEditor)
    {
        if (minimumSchemaVersion < 1 || currentSchemaVersion < minimumSchemaVersion)
        {
            throw new InvalidDataException($"Content contribution '{id}' has an invalid schema range.");
        }
        if ((toEditor is null) != (fromEditor is null))
        {
            throw new InvalidDataException($"Content contribution '{id}' must provide both editor mappers or neither.");
        }
    }

    private static void ValidateStateContribution(MerdDocumentStateContribution contribution)
    {
        if (!MerdIdentifiers.IsValid(contribution.TypeId)
            || contribution.MinimumReadableSchemaVersion < 1
            || contribution.CurrentSchemaVersion < contribution.MinimumReadableSchemaVersion)
        {
            throw new InvalidDataException($"Document-state contribution '{contribution.Id}' has an invalid schema range.");
        }

        var migrations = contribution.Migrations ?? [];
        var expected = contribution.MinimumReadableSchemaVersion;
        foreach (var migration in migrations.OrderBy(item => item.FromVersion))
        {
            if (migration.FromVersion != expected || migration.FromVersion >= contribution.CurrentSchemaVersion)
            {
                throw new InvalidDataException($"Document-state contribution '{contribution.Id}' has a non-contiguous migration sequence.");
            }
            ArgumentNullException.ThrowIfNull(migration.Apply);
            expected++;
        }
        if (expected != contribution.CurrentSchemaVersion)
        {
            throw new InvalidDataException($"Document-state contribution '{contribution.Id}' does not cover every readable schema version.");
        }
    }

    private static void ValidateSchemaRange(
        string id,
        int minimumReadableSchemaVersion,
        int currentSchemaVersion,
        IReadOnlyList<MerdJsonMigrationStep>? migrations)
    {
        if (minimumReadableSchemaVersion < 1 || currentSchemaVersion < minimumReadableSchemaVersion)
            throw new InvalidDataException($"Contribution '{id}' has an invalid schema range.");

        var expected = minimumReadableSchemaVersion;
        foreach (var migration in (migrations ?? []).OrderBy(item => item.FromVersion))
        {
            if (migration.FromVersion != expected || migration.FromVersion >= currentSchemaVersion)
                throw new InvalidDataException($"Contribution '{id}' has a non-contiguous migration sequence.");
            ArgumentNullException.ThrowIfNull(migration.Apply);
            expected++;
        }
        if (expected != currentSchemaVersion)
            throw new InvalidDataException($"Contribution '{id}' does not cover every readable schema version.");
    }

    private static void RequireIdentifier(string value, string ownerId, string label)
    {
        if (!MerdIdentifiers.IsValid(value))
        {
            throw new InvalidDataException($"Contribution '{ownerId}' has an invalid {label} identifier '{value}'.");
        }
    }

    private static void RequireText(string value, string ownerId, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidDataException($"Contribution '{ownerId}' has no {label}.");
        }
    }

    private void ValidateReferences(string? pluginId = null)
    {
        bool Included(string ownerId)
            => pluginId is null || string.Equals(ownerId, pluginId, StringComparison.Ordinal);

        foreach (var item in _menuItems.Values.Where(item => Included(item.Owner.Id)))
        {
            if (!_commands.ContainsKey(item.Contribution.CommandId))
            {
                throw new InvalidOperationException($"Menu item '{item.Contribution.Id}' references missing command '{item.Contribution.CommandId}'.");
            }
        }

        foreach (var item in _toolbarItems.Values.Where(item => Included(item.Owner.Id)))
        {
            if (!_commands.ContainsKey(item.Contribution.CommandId))
            {
                throw new InvalidOperationException($"Toolbar item '{item.Contribution.Id}' references missing command '{item.Contribution.CommandId}'.");
            }
        }

        foreach (var item in _panelActions.Values.Where(item => Included(item.Owner.Id)))
        {
            if (!_panels.TryGetValue(item.Contribution.PanelId, out var panel))
            {
                throw new InvalidOperationException($"Panel action '{item.Contribution.Id}' references missing panel '{item.Contribution.PanelId}'.");
            }
            if (!_commands.TryGetValue(item.Contribution.CommandId, out var command))
            {
                throw new InvalidOperationException($"Panel action '{item.Contribution.Id}' references missing command '{item.Contribution.CommandId}'.");
            }
            if (!string.Equals(item.Owner.Id, panel.Owner.Id, StringComparison.Ordinal)
                || !string.Equals(item.Owner.Id, command.Owner.Id, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Panel action '{item.Contribution.Id}' must reference a panel and command owned by the same contributor.");
            }
        }
    }

    private void ValidateEditorNodeTypes()
    {
        var nodeTypes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["doc"] = "MERD Core",
            ["text"] = "MERD Core",
            ["paragraph"] = "MERD Core",
            ["heading"] = "MERD Core",
            ["bulletList"] = "MERD Core",
            ["orderedList"] = "MERD Core",
            ["listItem"] = "MERD Core",
            ["blockquote"] = "MERD Core",
            ["hardBreak"] = "MERD Core",
            ["horizontalRule"] = "MERD Core",
            ["pluginBlock"] = "MERD Core",
            ["pluginInline"] = "MERD Core"
        };
        foreach (var item in DocumentBlocks.Where(item =>
                     !string.IsNullOrWhiteSpace(item.Contribution.EditorNodeType)
                     || item.Contribution.FromEditorNode is not null
                     || item.Contribution.ToEditorNode is not null
                     || item.Contribution.FromEditorNodeWithContext is not null
                     || item.Contribution.ToEditorNodeWithContext is not null))
        {
            AddEditorNodeType(nodeTypes, item.Contribution.EditorNodeType, item.Contribution.Id);
        }
        foreach (var item in InlineContents.Where(item =>
                     !string.IsNullOrWhiteSpace(item.Contribution.EditorNodeType)
                     || item.Contribution.FromEditorNode is not null
                     || item.Contribution.ToEditorNode is not null
                     || item.Contribution.FromEditorNodeWithContext is not null
                     || item.Contribution.ToEditorNodeWithContext is not null))
        {
            AddEditorNodeType(nodeTypes, item.Contribution.EditorNodeType, item.Contribution.Id);
        }
    }

    private void ValidateFileDropExtensions()
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in FileDropHandlers)
        {
            foreach (var extension in item.Contribution.Extensions)
            {
                var normalized = extension.Trim();
                if (!owners.TryAdd(normalized, item.Contribution.Id))
                {
                    throw new InvalidOperationException(
                        $"File extension '{normalized}' is handled by both '{owners[normalized]}' and '{item.Contribution.Id}'.");
                }
            }
        }
    }

    private static void AddEditorNodeType(Dictionary<string, string> nodeTypes, string? nodeType, string contributionId)
    {
        if (string.IsNullOrWhiteSpace(nodeType))
        {
            throw new InvalidOperationException($"Content contribution '{contributionId}' has no editor node type.");
        }
        if (!nodeTypes.TryAdd(nodeType, contributionId))
        {
            throw new InvalidOperationException(
                $"Editor node type '{nodeType}' is registered by both '{nodeTypes[nodeType]}' and '{contributionId}'.");
        }
    }

    private void RemoveContributions(string pluginId)
    {
        RemoveOwned(_commands, pluginId, _contributionIds);
        RemoveOwned(_menuItems, pluginId, _contributionIds);
        RemoveOwned(_toolbarItems, pluginId, _contributionIds);
        RemoveOwned(_panels, pluginId, _contributionIds);
        RemoveOwned(_panelActions, pluginId, _contributionIds);
        RemoveOwned(_importers, pluginId, _contributionIds);
        RemoveOwned(_exporters, pluginId, _contributionIds);
        RemoveOwned(_markdownProjections, pluginId, _contributionIds);
        RemoveOwned(_pdfProjections, pluginId, _contributionIds);
        RemoveOwned(_blocks, pluginId, _contributionIds);
        RemoveOwned(_inline, pluginId, _contributionIds);
        RemoveOwned(_inlineMarks, pluginId, _contributionIds);
        RemoveOwned(_states, pluginId, _contributionIds);
        RemoveOwned(_editorExtensions, pluginId, _contributionIds);
        RemoveOwned(_fileDropHandlers, pluginId, _contributionIds);
    }

    private static void RemoveOwned<T>(
        Dictionary<string, RegisteredContribution<T>> dictionary,
        string pluginId,
        HashSet<string> contributionIds)
        where T : MerdContribution
    {
        foreach (var pair in dictionary.Where(pair => pair.Value.Owner.Id == pluginId).ToArray())
        {
            dictionary.Remove(pair.Key);
            contributionIds.Remove(pair.Value.Contribution.Id);
        }
    }

    private void Add<T>(Dictionary<string, RegisteredContribution<T>> target, MerdContributionOwner owner, T contribution, string kind, string? key = null)
        where T : MerdContribution
    {
        EnsureMutable();
        contribution.Validate(kind);
        if (!_contributionIds.Add(contribution.Id))
        {
            throw new InvalidOperationException($"Duplicate contribution identifier '{contribution.Id}'.");
        }

        var resolvedKey = key ?? contribution.Id;
        if (!target.TryAdd(resolvedKey, new RegisteredContribution<T>(owner, contribution)))
        {
            _contributionIds.Remove(contribution.Id);
            throw new InvalidOperationException($"Duplicate {kind} identifier '{resolvedKey}'.");
        }
    }

    private void EnsureMutable()
    {
        if (_sealed)
        {
            throw new InvalidOperationException("The plug-in registry is sealed.");
        }

        InvalidateOrderedCaches();
    }

    private static RegisteredContribution<T>[] Ordered<T>(
        IEnumerable<RegisteredContribution<T>> values,
        ref RegisteredContribution<T>[]? cache)
        where T : MerdContribution
    {
        if (cache is not null) return cache;

        var ordered = values.OrderBy(value => value.Contribution.Order)
            .ThenBy(value => value.Contribution.Id, StringComparer.Ordinal)
            .ToArray();
        cache = ordered;
        return ordered;
    }

    private MerdPluginStatus[] OrderedPlugins()
    {
        if (_orderedPlugins is not null) return _orderedPlugins;

        var ordered = _plugins.Values
            .OrderBy(status => status.Metadata.Id, StringComparer.Ordinal)
            .ToArray();
        _orderedPlugins = ordered;
        return ordered;
    }

    private void InvalidateOrderedCaches()
    {
        _orderedCommands = null;
        _orderedMenuItems = null;
        _orderedToolbarItems = null;
        _orderedPanels = null;
        _orderedPanelActions = null;
        _orderedImporters = null;
        _orderedExporters = null;
        _orderedMarkdownProjections = null;
        _orderedPdfProjections = null;
        _orderedDocumentBlocks = null;
        _orderedInlineContents = null;
        _orderedInlineMarks = null;
        _orderedDocumentStates = null;
        _orderedEditorExtensions = null;
        _orderedFileDropHandlers = null;
        _orderedPlugins = null;
    }

    private static string ContentKey(string pluginId, string typeId) => $"{pluginId}:{typeId}";

    private sealed class ScopedRegistry(MerdPluginRegistry owner, MerdContributionOwner metadata) : IMerdPluginRegistry
    {
        public void AddCommand(MerdCommandContribution contribution) => owner.Add(owner._commands, metadata, contribution, "command");
        public void AddMenuItem(MerdMenuItemContribution contribution) => owner.Add(owner._menuItems, metadata, contribution, "menu item");
        public void AddToolbarItem(MerdToolbarItemContribution contribution) => owner.Add(owner._toolbarItems, metadata, contribution, "toolbar item");
        public void AddPanel(MerdPanelContribution contribution) => owner.Add(owner._panels, metadata, contribution, "panel");
        public void AddPanelAction(MerdPanelActionContribution contribution) => owner.Add(owner._panelActions, metadata, contribution, "panel action");
        public void AddImporter(MerdImporterContribution contribution) => owner.Add(owner._importers, metadata, contribution, "importer");
        public void AddExporter(MerdExporterContribution contribution) => owner.Add(owner._exporters, metadata, contribution, "exporter");
        public void AddMarkdownProjection(MerdMarkdownProjectionContribution contribution)
            => owner.Add(owner._markdownProjections, metadata, contribution, "markdown projection");
        public void AddPdfProjection(MerdPdfProjectionContribution contribution)
            => owner.Add(owner._pdfProjections, metadata, contribution, "pdf projection");
        public void AddDocumentBlock(MerdDocumentBlockContribution contribution)
        {
            ValidateContentType(contribution.TypeId, contribution.CurrentSchemaVersion);
            owner.Add(owner._blocks, metadata, contribution, "document block", ContentKey(metadata.Id, contribution.TypeId));
        }
        public void AddInlineContent(MerdInlineContentContribution contribution)
        {
            ValidateContentType(contribution.TypeId, contribution.CurrentSchemaVersion);
            owner.Add(owner._inline, metadata, contribution, "inline content", ContentKey(metadata.Id, contribution.TypeId));
        }
        public void AddInlineMark(MerdInlineMarkContribution contribution)
        {
            ValidateContentType(contribution.TypeId, contribution.CurrentSchemaVersion);
            owner.Add(owner._inlineMarks, metadata, contribution with { PluginId = metadata.Id }, "inline mark", ContentKey(metadata.Id, contribution.TypeId));
        }
        public void AddDocumentState(MerdDocumentStateContribution contribution)
        {
            ValidateContentType(contribution.TypeId, contribution.CurrentSchemaVersion);
            owner.Add(owner._states, metadata, contribution, "document state", ContentKey(metadata.Id, contribution.TypeId));
        }
        public void AddEditorExtension(MerdEditorExtensionContribution contribution) => owner.Add(owner._editorExtensions, metadata, contribution, "editor extension");
        public void AddFileDropHandler(MerdFileDropContribution contribution) => owner.Add(owner._fileDropHandlers, metadata, contribution, "file-drop handler");

        private static void ValidateContentType(string typeId, int schemaVersion)
        {
            if (!MerdIdentifiers.IsValid(typeId))
            {
                throw new InvalidDataException($"Invalid content type identifier '{typeId}'.");
            }
            if (schemaVersion < 1)
            {
                throw new InvalidDataException($"Invalid schema version {schemaVersion} for '{typeId}'.");
            }
        }
    }
}
