using System.Buffers.Binary;
using System.Text;
using tndrft.Extensibility;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Loading;
using tndrft.Plugin.SDK;

namespace tndrft.Extensibility.Registry;

public sealed class PluginRegistry : IReadOnlyPluginRegistry
{
    private const long MaximumToolbarIconBytes = 1024L * 1024L;
    private readonly Dictionary<string, RegisteredContribution<HostCommandContribution>> _commands = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<HostMenuItemContribution>> _menuItems = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<HostToolbarGroupContribution>> _toolbarGroups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<HostPanelContribution>> _panels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<HostPanelActionContribution>> _panelActions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<HostImporterContribution>> _importers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<HostExporterContribution>> _exporters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<MarkdownProjectionContribution>> _markdownProjections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<PdfProjectionContribution>> _pdfProjections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<ProjectDocumentBlockContribution>> _blocks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<HostInlineContentContribution>> _inline = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<HostInlineMarkContribution>> _inlineMarks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<ProjectDocumentStateContribution>> _states = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<HostEditorExtensionContribution>> _editorExtensions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<HostFileDropContribution>> _fileDropHandlers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredContribution<HostAppearanceContribution>> _appearances = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PluginStatus> _plugins = new(StringComparer.Ordinal);
    private readonly HashSet<string> _contributionIds = new(StringComparer.Ordinal);
    private RegisteredContribution<HostCommandContribution>[]? _orderedCommands;
    private RegisteredContribution<HostMenuItemContribution>[]? _orderedMenuItems;
    private RegisteredContribution<HostToolbarGroupContribution>[]? _orderedToolbarGroups;
    private RegisteredContribution<HostPanelContribution>[]? _orderedPanels;
    private RegisteredContribution<HostPanelActionContribution>[]? _orderedPanelActions;
    private RegisteredContribution<HostImporterContribution>[]? _orderedImporters;
    private RegisteredContribution<HostExporterContribution>[]? _orderedExporters;
    private RegisteredContribution<MarkdownProjectionContribution>[]? _orderedMarkdownProjections;
    private RegisteredContribution<PdfProjectionContribution>[]? _orderedPdfProjections;
    private RegisteredContribution<ProjectDocumentBlockContribution>[]? _orderedDocumentBlocks;
    private RegisteredContribution<HostInlineContentContribution>[]? _orderedInlineContents;
    private RegisteredContribution<HostInlineMarkContribution>[]? _orderedInlineMarks;
    private RegisteredContribution<ProjectDocumentStateContribution>[]? _orderedDocumentStates;
    private RegisteredContribution<HostEditorExtensionContribution>[]? _orderedEditorExtensions;
    private RegisteredContribution<HostFileDropContribution>[]? _orderedFileDropHandlers;
    private RegisteredContribution<HostAppearanceContribution>[]? _orderedAppearances;
    private PluginStatus[]? _orderedPlugins;
    private bool _sealed;

    public IReadOnlyList<RegisteredContribution<HostCommandContribution>> Commands => Ordered(_commands.Values, ref _orderedCommands);
    public IReadOnlyList<RegisteredContribution<HostMenuItemContribution>> MenuItems => Ordered(_menuItems.Values, ref _orderedMenuItems);
    public IReadOnlyList<RegisteredContribution<HostToolbarGroupContribution>> ToolbarGroups => Ordered(_toolbarGroups.Values, ref _orderedToolbarGroups);
    public IReadOnlyList<RegisteredContribution<HostPanelContribution>> Panels => Ordered(_panels.Values, ref _orderedPanels);
    public IReadOnlyList<RegisteredContribution<HostPanelActionContribution>> PanelActions => Ordered(_panelActions.Values, ref _orderedPanelActions);
    public IReadOnlyList<RegisteredContribution<HostImporterContribution>> Importers => Ordered(_importers.Values, ref _orderedImporters);
    public IReadOnlyList<RegisteredContribution<HostExporterContribution>> Exporters => Ordered(_exporters.Values, ref _orderedExporters);
    public IReadOnlyList<RegisteredContribution<MarkdownProjectionContribution>> MarkdownProjections => Ordered(_markdownProjections.Values, ref _orderedMarkdownProjections);
    public IReadOnlyList<RegisteredContribution<PdfProjectionContribution>> PdfProjections => Ordered(_pdfProjections.Values, ref _orderedPdfProjections);
    public IReadOnlyList<RegisteredContribution<ProjectDocumentBlockContribution>> DocumentBlocks => Ordered(_blocks.Values, ref _orderedDocumentBlocks);
    public IReadOnlyList<RegisteredContribution<HostInlineContentContribution>> InlineContents => Ordered(_inline.Values, ref _orderedInlineContents);
    public IReadOnlyList<RegisteredContribution<HostInlineMarkContribution>> InlineMarks => Ordered(_inlineMarks.Values, ref _orderedInlineMarks);
    public IReadOnlyList<RegisteredContribution<ProjectDocumentStateContribution>> DocumentStates => Ordered(_states.Values, ref _orderedDocumentStates);
    public IReadOnlyList<RegisteredContribution<HostEditorExtensionContribution>> EditorExtensions => Ordered(_editorExtensions.Values, ref _orderedEditorExtensions);
    public IReadOnlyList<RegisteredContribution<HostFileDropContribution>> FileDropHandlers => Ordered(_fileDropHandlers.Values, ref _orderedFileDropHandlers);
    public IReadOnlyList<RegisteredContribution<HostAppearanceContribution>> Appearances => Ordered(_appearances.Values, ref _orderedAppearances);
    public IReadOnlyList<PluginStatus> Plugins => OrderedPlugins();

    public void Register(
        PluginMetadata metadata,
        PluginOrigin origin,
        string packagePath,
        IReadOnlyList<string> capabilities,
        IHostContributionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        EnsureMutable();
        metadata.Validate();
        if (_plugins.ContainsKey(metadata.Id))
        {
            throw new InvalidOperationException($"Plug-in '{metadata.Id}' is already registered.");
        }

        _plugins.Add(metadata.Id, new PluginStatus(
            metadata, PluginState.Discovered, origin, packagePath, capabilities));
        try
        {
            provider.RegisterContributions(new ScopedRegistry(this, ContributionOwner.FromPlugin(metadata)));
            ValidateContributions(metadata.Id);
            ValidateDeclaredCapabilities(metadata.Id, capabilities);
            ValidateReferences(metadata.Id);
            ValidateEditorNodeTypes();
            ValidateFileDropExtensions();
            _plugins[metadata.Id] = new PluginStatus(
                metadata, PluginState.Active, origin, packagePath, capabilities);
        }
        catch (Exception exception) when (PluginExceptionPolicy.IsRecoverable(exception))
        {
            RemoveContributions(metadata.Id);
            _plugins[metadata.Id] = new PluginStatus(
                metadata, PluginState.Failed, origin, packagePath, capabilities, exception.Message);
            throw new InvalidOperationException($"Plug-in '{metadata.Id}' could not be registered.", exception);
        }
    }

    public void RegisterCore(Action<IPluginRegistry> register)
    {
        ArgumentNullException.ThrowIfNull(register);
        EnsureMutable();
        register(new ScopedRegistry(this, ContributionOwner.Core));
        ValidateContributions();
        ValidateReferences();
        ValidateEditorNodeTypes();
        ValidateFileDropExtensions();
    }

    public void RecordDisabled(
        PluginMetadata metadata,
        PluginOrigin origin,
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
        _plugins.Add(metadata.Id, new PluginStatus(
            metadata, PluginState.Disabled, origin, packagePath, capabilities, diagnostic));
    }

    public void RecordUnavailable(
        PluginMetadata metadata,
        PluginState state,
        PluginOrigin origin,
        string packagePath,
        IReadOnlyList<string> capabilities,
        string diagnostic)
    {
        EnsureMutable();
        if (state is not (PluginState.Failed or PluginState.Incompatible))
        {
            throw new ArgumentOutOfRangeException(nameof(state));
        }
        metadata.Validate();
        if (!_plugins.TryAdd(metadata.Id, new PluginStatus(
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
        _plugins[pluginId] = status with { State = PluginState.Failed, Diagnostic = diagnostic };
    }

    public void Seal()
    {
        ValidateContributions();
        ValidateReferences();
        ValidateEditorNodeTypes();
        ValidateFileDropExtensions();
        _sealed = true;
    }

    public bool TryGetCommand(string id, out RegisteredContribution<HostCommandContribution>? command)
        => _commands.TryGetValue(id, out command);

    public bool TryGetDocumentBlock(string pluginId, string typeId, out RegisteredContribution<ProjectDocumentBlockContribution>? contribution)
        => _blocks.TryGetValue(ContentKey(pluginId, typeId), out contribution);

    public bool TryGetInlineContent(string pluginId, string typeId, out RegisteredContribution<HostInlineContentContribution>? contribution)
        => _inline.TryGetValue(ContentKey(pluginId, typeId), out contribution);

    public bool TryGetInlineMark(string pluginId, string typeId, out RegisteredContribution<HostInlineMarkContribution>? contribution)
        => _inlineMarks.TryGetValue(ContentKey(pluginId, typeId), out contribution);

    public bool TryGetDocumentState(string pluginId, string typeId, out RegisteredContribution<ProjectDocumentStateContribution>? contribution)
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
        AppendContributions(builder, "toolbar-groups", ToolbarGroups);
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
        AppendContributions(builder, "appearance", Appearances);
        return builder.ToString();
    }

    private static void AppendContributions<T>(StringBuilder builder, string label, IReadOnlyList<RegisteredContribution<T>> values)
        where T : HostContribution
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
            if (!HostMenuSlots.IsKnown(item.Contribution.MenuId))
            {
                throw new InvalidDataException($"Menu item '{item.Contribution.Id}' uses unknown menu slot '{item.Contribution.MenuId}'.");
            }
            RequireText(item.Contribution.Label, item.Contribution.Id, "menu label");
            RequireIdentifier(item.Contribution.CommandId, item.Contribution.Id, "command");
        }
        foreach (var item in _toolbarGroups.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireText(item.Contribution.Title, item.Contribution.Id, "toolbar group title");
            if (item.Contribution.Buttons is null || item.Contribution.Buttons.Count is < 1 or > 16)
            {
                throw new InvalidDataException(
                    $"Toolbar group '{item.Contribution.Id}' must contain between 1 and 16 buttons.");
            }
            var buttonIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var button in item.Contribution.Buttons)
            {
                button.Validate("toolbar button");
                if (!buttonIds.Add(button.Id))
                    throw new InvalidDataException($"Toolbar group '{item.Contribution.Id}' contains duplicate button '{button.Id}'.");
                RequireIdentifier(button.CommandId, button.Id, "command");
                RequireText(button.Tooltip, button.Id, "toolbar tooltip");
                if (!Enum.IsDefined(button.Layout))
                    throw new InvalidDataException($"Toolbar button '{button.Id}' uses an unknown layout value '{button.Layout}'.");
                if (button.Layout is HostToolbarButtonLayout.Large or HostToolbarButtonLayout.Wide)
                    RequireText(button.Text ?? string.Empty, button.Id, "visible toolbar text");
                if (string.IsNullOrWhiteSpace(button.Icon) && string.IsNullOrWhiteSpace(button.Text))
                    throw new InvalidDataException($"Toolbar button '{button.Id}' has no icon or text.");
                if (!item.Owner.IsCore && !string.IsNullOrWhiteSpace(button.Icon))
                    ValidateToolbarIcon(
                        item.Owner.Id,
                        button.Id,
                        button.Icon,
                        requireLargeImage: button.Layout == HostToolbarButtonLayout.Large);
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
        foreach (var item in _appearances.Values.Where(item => Included(item.Owner.Id)))
        {
            RequireText(item.Contribution.Title, item.Contribution.Id, "appearance title");
            RequireIdentifier(item.Contribution.TargetId, item.Contribution.Id, "appearance target");
            if (!Enum.IsDefined(item.Contribution.SurfaceKind))
                throw new InvalidDataException($"Appearance '{item.Contribution.Id}' has an invalid surface kind.");

            var slotIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var slot in item.Contribution.Colors)
            {
                if (!IsThemeSlotIdentifier(slot.Id))
                    throw new InvalidDataException($"Appearance '{item.Contribution.Id}' has invalid theme color identifier '{slot.Id}'.");
                RequireText(slot.Label, item.Contribution.Id, "theme color label");
                RequireText(slot.Group, item.Contribution.Id, "theme color group");
                if (!Enum.IsDefined(slot.DefaultRole))
                    throw new InvalidDataException($"Appearance '{item.Contribution.Id}' has an invalid default role for '{slot.Id}'.");
                if (!slotIds.Add(slot.Id))
                    throw new InvalidDataException($"Appearance '{item.Contribution.Id}' declares duplicate color '{slot.Id}'.");
                if (slot.DefaultColor is not null && !IsHexColor(slot.DefaultColor))
                    throw new InvalidDataException($"Appearance '{item.Contribution.Id}' has invalid default color '{slot.DefaultColor}'.");
            }
        }
    }

    private void ValidateDeclaredCapabilities(string pluginId, IReadOnlyList<string> capabilities)
    {
        var declared = capabilities.ToHashSet(StringComparer.Ordinal);

        RequireCapability(_commands.Values, "commands");
        RequireCapability(_menuItems.Values, "menus");
        RequireCapability(_toolbarGroups.Values, "toolbar");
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

        bool IsOwned<T>(RegisteredContribution<T> contribution) where T : HostContribution
            => string.Equals(contribution.Owner.Id, pluginId, StringComparison.Ordinal);

        void RequireCapability<T>(IEnumerable<RegisteredContribution<T>> contributions, string capability)
            where T : HostContribution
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

    private static void ValidateStateContribution(ProjectDocumentStateContribution contribution)
    {
        if (!ExternalIdentifierPolicy.IsValid(contribution.TypeId)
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
        IReadOnlyList<HostJsonMigrationStep>? migrations)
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
        if (!ExternalIdentifierPolicy.IsValid(value))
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

        foreach (var item in _toolbarGroups.Values.Where(item => Included(item.Owner.Id)))
        {
            if (!item.Owner.IsCore
                && !item.Contribution.Id.StartsWith(item.Owner.Id + ".", StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Toolbar group '{item.Contribution.Id}' is not owned by plug-in '{item.Owner.Id}'.");
            }
            foreach (var button in item.Contribution.Buttons)
            {
                if (!item.Owner.IsCore
                    && !button.Id.StartsWith(item.Owner.Id + ".", StringComparison.Ordinal))
                    throw new InvalidDataException($"Toolbar button '{button.Id}' is not owned by plug-in '{item.Owner.Id}'.");
                if (!_commands.TryGetValue(button.CommandId, out var command))
                    throw new InvalidOperationException(
                        $"Toolbar button '{button.Id}' references missing command '{button.CommandId}'.");
                if (!string.Equals(command.Owner.Id, item.Owner.Id, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"Toolbar button '{button.Id}' references command '{button.CommandId}' owned by another contributor.");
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
        foreach (var item in _appearances.Values.Where(item => Included(item.Owner.Id)))
        {
            var targetOwnedByPlugin = item.Contribution.SurfaceKind switch
            {
                PluginAppearanceSurfaceKind.Panel => _panels.TryGetValue(item.Contribution.TargetId, out var panel)
                    && string.Equals(panel.Owner.Id, item.Owner.Id, StringComparison.Ordinal),
                PluginAppearanceSurfaceKind.Editor => _editorExtensions.TryGetValue(item.Contribution.TargetId, out var extension)
                    && string.Equals(extension.Owner.Id, item.Owner.Id, StringComparison.Ordinal),
                _ => false
            };
            if (!targetOwnedByPlugin)
                throw new InvalidOperationException(
                    $"Appearance '{item.Contribution.Id}' references missing or foreign {item.Contribution.SurfaceKind.ToString().ToLowerInvariant()} target '{item.Contribution.TargetId}'.");
        }
        var appearanceTargets = new HashSet<(string Owner, PluginAppearanceSurfaceKind Kind, string Target)>();
        foreach (var item in _appearances.Values.Where(item => Included(item.Owner.Id)))
        {
            if (!appearanceTargets.Add((item.Owner.Id, item.Contribution.SurfaceKind, item.Contribution.TargetId)))
                throw new InvalidOperationException(
                    $"Plug-in '{item.Owner.Id}' declares more than one appearance for '{item.Contribution.TargetId}'.");
        }
    }

    private void ValidateEditorNodeTypes()
    {
        var nodeTypes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["doc"] = "tndrft Core",
            ["text"] = "tndrft Core",
            ["paragraph"] = "tndrft Core",
            ["heading"] = "tndrft Core",
            ["bulletList"] = "tndrft Core",
            ["orderedList"] = "tndrft Core",
            ["listItem"] = "tndrft Core",
            ["blockquote"] = "tndrft Core",
            ["hardBreak"] = "tndrft Core",
            ["horizontalRule"] = "tndrft Core",
            ["pluginBlock"] = "tndrft Core",
            ["pluginInline"] = "tndrft Core"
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
        foreach (var group in _toolbarGroups.Values.Where(item => item.Owner.Id == pluginId).ToArray())
        {
            foreach (var button in group.Contribution.Buttons) _contributionIds.Remove(button.Id);
        }
        RemoveOwned(_toolbarGroups, pluginId, _contributionIds);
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
        RemoveOwned(_appearances, pluginId, _contributionIds);
    }

    private static void RemoveOwned<T>(
        Dictionary<string, RegisteredContribution<T>> dictionary,
        string pluginId,
        HashSet<string> contributionIds)
        where T : HostContribution
    {
        foreach (var pair in dictionary.Where(pair => pair.Value.Owner.Id == pluginId).ToArray())
        {
            dictionary.Remove(pair.Key);
            contributionIds.Remove(pair.Value.Contribution.Id);
        }
    }

    private void Add<T>(Dictionary<string, RegisteredContribution<T>> target, ContributionOwner owner, T contribution, string kind, string? key = null)
        where T : HostContribution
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

    private void ValidateToolbarIcon(
        string pluginId,
        string contributionId,
        string relativePath,
        bool requireLargeImage)
    {
        if (!_plugins.TryGetValue(pluginId, out var plugin))
            throw new InvalidOperationException($"Toolbar contribution '{contributionId}' has no package owner.");
        var assetPath = PluginManifest.ResolveContainedPath(plugin.PackagePath, relativePath);
        var info = new FileInfo(assetPath);
        if (!info.Exists)
            throw new FileNotFoundException(
                $"Toolbar icon '{relativePath}' for '{contributionId}' was not found.",
                assetPath);
        if (info.Length <= 0 || info.Length > MaximumToolbarIconBytes)
            throw new InvalidDataException(
                $"Toolbar icon '{relativePath}' for '{contributionId}' has an invalid size.");
        if (requireLargeImage)
            ValidateLargeToolbarPng(assetPath, relativePath, contributionId);
    }

    private static void ValidateLargeToolbarPng(string assetPath, string relativePath, string contributionId)
    {
        Span<byte> header = stackalloc byte[33];
        using var stream = File.OpenRead(assetPath);
        stream.ReadExactly(header);
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (!header[..8].SequenceEqual(signature)
            || BinaryPrimitives.ReadUInt32BigEndian(header[8..12]) != 13
            || !header[12..16].SequenceEqual("IHDR"u8))
        {
            throw new InvalidDataException(
                $"Large toolbar icon '{relativePath}' for '{contributionId}' must be a valid PNG image.");
        }

        var width = BinaryPrimitives.ReadUInt32BigEndian(header[16..20]);
        var height = BinaryPrimitives.ReadUInt32BigEndian(header[20..24]);
        var colorType = header[25];
        if (width < 32 || height < 32)
        {
            throw new InvalidDataException(
                $"Large toolbar icon '{relativePath}' for '{contributionId}' must be at least 32 by 32 pixels.");
        }
        if (colorType is not 4 and not 6)
        {
            throw new InvalidDataException(
                $"Large toolbar icon '{relativePath}' for '{contributionId}' must have an alpha channel.");
        }
    }

    private void AddToolbarGroup(ContributionOwner owner, HostToolbarGroupContribution contribution)
    {
        EnsureMutable();
        ArgumentNullException.ThrowIfNull(contribution);
        contribution.Validate("toolbar group");
        if (!owner.IsCore && _toolbarGroups.Values.Any(item => item.Owner.Id == owner.Id))
            throw new InvalidOperationException($"Plug-in '{owner.Id}' may register only one toolbar group.");

        var identifiers = new[] { contribution.Id }
            .Concat(contribution.Buttons?.Select(button => button.Id) ?? [])
            .ToArray();
        if (identifiers.Distinct(StringComparer.Ordinal).Count() != identifiers.Length
            || identifiers.Any(id => !ExternalIdentifierPolicy.IsValid(id)))
        {
            throw new InvalidDataException($"Toolbar group '{contribution.Id}' contains invalid or duplicate identifiers.");
        }
        if (identifiers.Any(_contributionIds.Contains))
            throw new InvalidOperationException($"Toolbar group '{contribution.Id}' contains an identifier already in use.");

        foreach (var identifier in identifiers) _contributionIds.Add(identifier);
        if (!_toolbarGroups.TryAdd(
                contribution.Id,
                new RegisteredContribution<HostToolbarGroupContribution>(owner, contribution)))
        {
            foreach (var identifier in identifiers) _contributionIds.Remove(identifier);
            throw new InvalidOperationException($"Duplicate toolbar group identifier '{contribution.Id}'.");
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
        where T : HostContribution
    {
        if (cache is not null) return cache;

        var ordered = values.OrderBy(value => value.Contribution.Order)
            .ThenBy(value => value.Contribution.Id, StringComparer.Ordinal)
            .ToArray();
        cache = ordered;
        return ordered;
    }

    private PluginStatus[] OrderedPlugins()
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
        _orderedToolbarGroups = null;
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
        _orderedAppearances = null;
        _orderedPlugins = null;
    }

    private static string ContentKey(string pluginId, string typeId) => $"{pluginId}:{typeId}";

    private sealed class ScopedRegistry(PluginRegistry owner, ContributionOwner metadata) : IPluginRegistry
    {
        public void AddCommand(HostCommandContribution contribution) => owner.Add(owner._commands, metadata, contribution, "command");
        public void AddMenuItem(HostMenuItemContribution contribution) => owner.Add(owner._menuItems, metadata, contribution, "menu item");
        public void AddToolbarGroup(HostToolbarGroupContribution contribution)
            => owner.AddToolbarGroup(metadata, contribution);
        public void AddPanel(HostPanelContribution contribution) => owner.Add(owner._panels, metadata, contribution, "panel");
        public void AddPanelAction(HostPanelActionContribution contribution) => owner.Add(owner._panelActions, metadata, contribution, "panel action");
        public void AddImporter(HostImporterContribution contribution) => owner.Add(owner._importers, metadata, contribution, "importer");
        public void AddExporter(HostExporterContribution contribution) => owner.Add(owner._exporters, metadata, contribution, "exporter");
        public void AddMarkdownProjection(MarkdownProjectionContribution contribution)
            => owner.Add(owner._markdownProjections, metadata, contribution, "markdown projection");
        public void AddPdfProjection(PdfProjectionContribution contribution)
            => owner.Add(owner._pdfProjections, metadata, contribution, "pdf projection");
        public void AddDocumentBlock(ProjectDocumentBlockContribution contribution)
        {
            ValidateContentType(contribution.TypeId, contribution.CurrentSchemaVersion);
            owner.Add(owner._blocks, metadata, contribution, "document block", ContentKey(metadata.Id, contribution.TypeId));
        }
        public void AddInlineContent(HostInlineContentContribution contribution)
        {
            ValidateContentType(contribution.TypeId, contribution.CurrentSchemaVersion);
            owner.Add(owner._inline, metadata, contribution, "inline content", ContentKey(metadata.Id, contribution.TypeId));
        }
        public void AddInlineMark(HostInlineMarkContribution contribution)
        {
            ValidateContentType(contribution.TypeId, contribution.CurrentSchemaVersion);
            owner.Add(owner._inlineMarks, metadata, contribution with { PluginId = metadata.Id }, "inline mark", ContentKey(metadata.Id, contribution.TypeId));
        }
        public void AddDocumentState(ProjectDocumentStateContribution contribution)
        {
            ValidateContentType(contribution.TypeId, contribution.CurrentSchemaVersion);
            owner.Add(owner._states, metadata, contribution, "document state", ContentKey(metadata.Id, contribution.TypeId));
        }
        public void AddEditorExtension(HostEditorExtensionContribution contribution) => owner.Add(owner._editorExtensions, metadata, contribution, "editor extension");
        public void AddFileDropHandler(HostFileDropContribution contribution) => owner.Add(owner._fileDropHandlers, metadata, contribution, "file-drop handler");
        public void AddAppearance(HostAppearanceContribution contribution) => owner.Add(owner._appearances, metadata, contribution, "appearance");

        private static void ValidateContentType(string typeId, int schemaVersion)
        {
            if (!ExternalIdentifierPolicy.IsValid(typeId))
            {
                throw new InvalidDataException($"Invalid content type identifier '{typeId}'.");
            }
            if (schemaVersion < 1)
            {
                throw new InvalidDataException($"Invalid schema version {schemaVersion} for '{typeId}'.");
            }
        }
    }

    private static bool IsHexColor(string value)
    {
        if (value.Length is not (7 or 9) || value[0] != '#') return false;
        for (var index = 1; index < value.Length; index++)
        {
            if (!Uri.IsHexDigit(value[index])) return false;
        }
        return true;
    }

    private static bool IsThemeSlotIdentifier(string value)
    {
        if (string.IsNullOrEmpty(value) || !char.IsAsciiLetterLower(value[0])) return false;
        return value.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-');
    }
}
