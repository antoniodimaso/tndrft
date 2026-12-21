using System.Collections.Immutable;
using System.Text.Json.Nodes;
using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;
using tndrft.Domain.Validation;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Registry;
using tndrft.Plugin.SDK;

namespace tndrft.Extensibility.Services;

public sealed class PluginAwareProjectRepository(
    IProjectRepository inner,
    IReadOnlyPluginRegistry plugins,
    IErrorHandler? errors = null) : IProjectRepository
{
    private const int MaxQuarantineReasonLength = 4_096;

    public async Task<DocumentProject> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        var project = await inner.LoadAsync(path, cancellationToken).ConfigureAwait(false);
        project = PluginContentMigration.Apply(project, plugins,
            (exception, operation) => errors?.Report(exception, operation, notifyUser: false));
        project = QuarantineInvalidRegisteredContent(project, plugins, errors);
        ThrowIfInvalid(project);
        return project;
    }

    public Task<ProjectSaveResult> SaveAsync(string path, DocumentProject project, CancellationToken cancellationToken = default)
    {
        ThrowIfInvalid(project);
        return inner.SaveAsync(path, project, cancellationToken);
    }

    private static void ThrowIfInvalid(DocumentProject project)
    {
        var validationErrors = DomainRules.Validate(project);
        if (validationErrors.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, validationErrors));
    }

    private static DocumentProject QuarantineInvalidRegisteredContent(
        DocumentProject project, IReadOnlyPluginRegistry plugins, IErrorHandler? errors)
    {
        var quarantine = new PluginQuarantineAccumulator(project.Document.PluginQuarantine);
        var states = ImmutableArray.CreateBuilder<PluginDocumentState>();
        foreach (var state in project.Document.PluginStates)
        {
            if (!plugins.TryGetDocumentState(state.PluginId, state.TypeId, out var registration)
                || registration is null)
            {
                states.Add(state);
                continue;
            }
            var reason = Validate(
                state.SchemaVersion,
                registration.Contribution.CurrentSchemaVersion,
                registration.Contribution.ValidateState is null
                    ? null
                    : () => registration.Contribution.ValidateState(state),
                "document state");
            if (reason is null)
            {
                states.Add(state);
                continue;
            }
            AddQuarantine(
                quarantine, PluginQuarantineScope.DocumentState, null,
                state.PluginId, state.TypeId, state.SchemaVersion, state.Data,
                state.AssetIds, null, state.ExtensionData, reason);
            Report(errors, reason, $"validate plug-in state '{state.PluginId}:{state.TypeId}'");
        }

        var nodes = project.Document.Nodes
            .Select(node => QuarantineNode(node, plugins, quarantine, errors))
            .ToImmutableArray();
        return project.WithDocument(project.Document.WithPluginContent(
            states.ToImmutable(), nodes, quarantine.ToImmutable()));
    }

    private static DocumentNode QuarantineNode(
        DocumentNode node,
        IReadOnlyPluginRegistry plugins,
        PluginQuarantineAccumulator quarantine,
        IErrorHandler? errors)
        => node.WithTree(
            node.Children.Select(child => QuarantineNode(child, plugins, quarantine, errors)),
            node.Page?.WithBlocks(node.Page.Blocks.Select(
                block => QuarantineBlock(block, plugins, quarantine, errors))));

    private static DocumentBlock QuarantineBlock(
        DocumentBlock block,
        IReadOnlyPluginRegistry plugins,
        PluginQuarantineAccumulator quarantine,
        IErrorHandler? errors)
        => block switch
        {
            PluginBlock plugin => QuarantinePluginBlock(plugin, plugins, quarantine, errors),
            ParagraphBlock paragraph => paragraph.WithRuns(
                QuarantineRuns(paragraph.Runs, plugins, quarantine, errors)),
            ListBlock list => list.WithItems(list.Items.Select(item => item.WithRuns(
                QuarantineRuns(item.Runs, plugins, quarantine, errors)))),
            _ => block
        };

    private static DocumentBlock QuarantinePluginBlock(
        PluginBlock block,
        IReadOnlyPluginRegistry plugins,
        PluginQuarantineAccumulator quarantine,
        IErrorHandler? errors)
    {
        if (!plugins.TryGetDocumentBlock(block.PluginId, block.TypeId, out var registration)
            || registration is null)
            return block;
        var reason = Validate(
            block.SchemaVersion,
            registration.Contribution.CurrentSchemaVersion,
            registration.Contribution.ValidateContent is null
                ? null
                : () => registration.Contribution.ValidateContent(block),
            "block");
        if (reason is null) return block;

        AddQuarantine(
            quarantine, PluginQuarantineScope.Block, block.Id,
            block.PluginId, block.TypeId, block.SchemaVersion, block.Data,
            block.AssetIds, block.RecoveryRepresentation, block.ExtensionData, reason);
        Report(errors, reason, $"validate plug-in block '{block.PluginId}:{block.TypeId}'");
        return ParagraphBlock.Create(
            block.Id,
            ParagraphRole.Normal,
            ParagraphStyle.Default,
            [InlineRun.FromText(RecoveryText(block.PluginId, block.TypeId, block.RecoveryRepresentation))]);
    }

    private static ImmutableArray<InlineRun> QuarantineRuns(
        ImmutableArray<InlineRun> runs,
        IReadOnlyPluginRegistry plugins,
        PluginQuarantineAccumulator quarantine,
        IErrorHandler? errors)
        => runs.Select(run => QuarantineRun(run, plugins, quarantine, errors)).ToImmutableArray();

    private static InlineRun QuarantineRun(
        InlineRun run,
        IReadOnlyPluginRegistry plugins,
        PluginQuarantineAccumulator quarantine,
        IErrorHandler? errors)
    {
        var content = run.PluginContent;
        if (content is null
            || !plugins.TryGetInlineContent(content.PluginId, content.TypeId, out var registration)
            || registration is null)
            return run;
        var reason = Validate(
            content.SchemaVersion,
            registration.Contribution.CurrentSchemaVersion,
            registration.Contribution.ValidateContent is null
                ? null
                : () => registration.Contribution.ValidateContent(content),
            "inline content");
        if (reason is null) return run;

        AddQuarantine(
            quarantine, PluginQuarantineScope.Inline, run.Id,
            content.PluginId, content.TypeId, content.SchemaVersion, content.Data,
            content.AssetIds, content.RecoveryRepresentation, content.ExtensionData, reason);
        Report(errors, reason, $"validate plug-in inline content '{content.PluginId}:{content.TypeId}'");
        return run.AsText(RecoveryText(content.PluginId, content.TypeId, content.RecoveryRepresentation));
    }

    private static string? Validate(
        int schemaVersion,
        int currentSchemaVersion,
        Func<PluginValidationResult>? validator,
        string kind)
    {
        if (schemaVersion != currentSchemaVersion)
            return NormalizeReason($"Unsupported {kind} schema {schemaVersion}; expected {currentSchemaVersion}.");
        if (validator is null) return null;
        try
        {
            var result = validator();
            return result.IsValid
                ? null
                : NormalizeReason(string.Join(Environment.NewLine, result.Issues));
        }
        catch (Exception exception) when (PluginExceptionPolicy.IsRecoverable(exception))
        {
            return NormalizeReason($"Plug-in validation failed: {exception.Message}");
        }
    }

    private static string NormalizeReason(string reason)
        => reason.Length <= MaxQuarantineReasonLength
            ? reason
            : reason[..MaxQuarantineReasonLength];

    private static string RecoveryText(
        string pluginId,
        string typeId,
        tndrft.Domain.Blocks.PluginRecoveryRepresentation? recovery)
        => !string.IsNullOrWhiteSpace(recovery?.PlainText)
            ? recovery.PlainText
            : !string.IsNullOrWhiteSpace(recovery?.Label)
                ? recovery.Label
                : $"[{pluginId}:{typeId}]";

    private static void Report(IErrorHandler? errors, string reason, string operation)
        => errors?.Report(new InvalidDataException(reason), operation, notifyUser: false);

    internal static void AddQuarantine(
        PluginQuarantineAccumulator quarantine,
        PluginQuarantineScope scope,
        Guid? contentId,
        string pluginId,
        string typeId,
        int schemaVersion,
        PluginPayload data,
        ImmutableArray<Guid> assetIds,
        tndrft.Domain.Blocks.PluginRecoveryRepresentation? recoveryRepresentation,
        PluginPayload? extensionData,
        string reason)
    {
        quarantine.Add(PluginQuarantineEntry.Create(
            Guid.NewGuid(), scope, contentId, pluginId, typeId, schemaVersion,
            reason, data, assetIds, recoveryRepresentation, extensionData));
    }
}

internal readonly record struct PluginQuarantineKey(
    PluginQuarantineScope Scope,
    Guid? ContentId,
    string PluginId,
    string TypeId);

internal sealed class PluginQuarantineAccumulator
{
    private readonly HashSet<PluginQuarantineKey> _keys;

    public PluginQuarantineAccumulator(ImmutableArray<PluginQuarantineEntry> existing)
    {
        Entries = existing.ToBuilder();
        _keys = existing
            .Select(entry => new PluginQuarantineKey(
                entry.Scope, entry.ContentId, entry.PluginId, entry.TypeId))
            .ToHashSet();
    }

    public ImmutableArray<PluginQuarantineEntry>.Builder Entries { get; }

    public void Add(PluginQuarantineEntry entry)
    {
        var key = new PluginQuarantineKey(entry.Scope, entry.ContentId, entry.PluginId, entry.TypeId);
        if (_keys.Add(key)) Entries.Add(entry);
    }

    public ImmutableArray<PluginQuarantineEntry> ToImmutable()
        => Entries.ToImmutable();
}

public static class PluginContentMigration
{
    public static DocumentProject Apply(
        DocumentProject project, IReadOnlyPluginRegistry plugins,
        Action<Exception, string>? reportError = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(plugins);
        var quarantine = new PluginQuarantineAccumulator(project.Document.PluginQuarantine);
        var states = project.Document.PluginStates
            .Select(state => MigrateState(state, plugins, quarantine, reportError))
            .ToImmutableArray();
        var nodes = project.Document.Nodes
            .Select(node => MigrateNode(node, plugins, quarantine, reportError))
            .ToImmutableArray();
        return project.WithDocument(project.Document.WithPluginContent(
            states, nodes, quarantine.ToImmutable()));
    }

    private static PluginDocumentState MigrateState(
        PluginDocumentState state, IReadOnlyPluginRegistry plugins,
        PluginQuarantineAccumulator quarantine, Action<Exception, string>? reportError)
    {
        if (!plugins.TryGetDocumentState(state.PluginId, state.TypeId, out var registration)
            || registration is null || state.SchemaVersion >= registration.Contribution.CurrentSchemaVersion
            || state.SchemaVersion < registration.Contribution.MinimumReadableSchemaVersion) return state;
        var original = state.Data.ToJsonObject();
        try
        {
            var current = original.DeepClone().AsObject();
            var version = state.SchemaVersion;
            var migrations = registration.Contribution.Migrations ?? [];
            while (version < registration.Contribution.CurrentSchemaVersion)
            {
                var step = migrations.Single(item => item.FromVersion == version);
                current = step.Apply(current) ?? throw new InvalidDataException("Plug-in state migration returned no data.");
                version++;
            }
            return state.WithPayload(PluginPayload.FromJsonObject(current), version);
        }
        catch (Exception exception) when (PluginExceptionPolicy.IsRecoverable(exception))
        {
            PluginAwareProjectRepository.AddQuarantine(
                quarantine, PluginQuarantineScope.DocumentState, null,
                state.PluginId, state.TypeId, state.SchemaVersion, state.Data,
                state.AssetIds, null, state.ExtensionData, exception.Message);
            reportError?.Invoke(exception, $"migrate plug-in state '{state.PluginId}:{state.TypeId}' from schema {state.SchemaVersion}");
            return state;
        }
    }

    private static DocumentNode MigrateNode(
        DocumentNode node, IReadOnlyPluginRegistry plugins,
        PluginQuarantineAccumulator quarantine, Action<Exception, string>? reportError)
        => node.WithTree(
            node.Children.Select(child => MigrateNode(child, plugins, quarantine, reportError)),
            node.Page?.WithBlocks(node.Page.Blocks.Select(
                block => MigrateBlock(block, plugins, quarantine, reportError))));

    private static DocumentBlock MigrateBlock(
        DocumentBlock block, IReadOnlyPluginRegistry plugins,
        PluginQuarantineAccumulator quarantine, Action<Exception, string>? reportError)
        => block switch
        {
            PluginBlock plugin => MigratePluginBlock(plugin, plugins, quarantine, reportError),
            ParagraphBlock paragraph => paragraph.WithRuns(MigrateRuns(paragraph.Runs, plugins, quarantine, reportError)),
            ListBlock list => list.WithItems(list.Items.Select(item => item.WithRuns(
                MigrateRuns(item.Runs, plugins, quarantine, reportError)))),
            _ => block
        };

    private static ImmutableArray<InlineRun> MigrateRuns(
        ImmutableArray<InlineRun> runs, IReadOnlyPluginRegistry plugins,
        PluginQuarantineAccumulator quarantine, Action<Exception, string>? reportError)
        => runs.Select(run => run.PluginContent is null
            ? run
            : run.WithPluginContent(MigrateInline(run.Id, run.PluginContent, plugins, quarantine, reportError)))
            .ToImmutableArray();

    private static PluginBlock MigratePluginBlock(
        PluginBlock block, IReadOnlyPluginRegistry plugins,
        PluginQuarantineAccumulator quarantine, Action<Exception, string>? reportError)
    {
        if (!plugins.TryGetDocumentBlock(block.PluginId, block.TypeId, out var registration) || registration is null
            || block.SchemaVersion >= registration.Contribution.CurrentSchemaVersion
            || block.SchemaVersion < registration.Contribution.MinimumReadableSchemaVersion
            || registration.Contribution.Migrate is null) return block;
        var original = block.Data.ToJsonObject();
        try
        {
            var migrated = registration.Contribution.Migrate(block.SchemaVersion, original.DeepClone().AsObject())
                ?? throw new InvalidDataException("Plug-in migration returned no data.");
            return block.WithPayload(
                PluginPayload.FromJsonObject(migrated), registration.Contribution.CurrentSchemaVersion);
        }
        catch (Exception exception) when (PluginExceptionPolicy.IsRecoverable(exception))
        {
            PluginAwareProjectRepository.AddQuarantine(
                quarantine, PluginQuarantineScope.Block, block.Id,
                block.PluginId, block.TypeId, block.SchemaVersion, block.Data,
                block.AssetIds, block.RecoveryRepresentation, block.ExtensionData, exception.Message);
            reportError?.Invoke(exception, $"migrate plug-in block '{block.PluginId}:{block.TypeId}' from schema {block.SchemaVersion}");
            return block;
        }
    }

    private static PluginInlineContent MigrateInline(
        Guid contentId,
        PluginInlineContent content, IReadOnlyPluginRegistry plugins,
        PluginQuarantineAccumulator quarantine, Action<Exception, string>? reportError)
    {
        if (!plugins.TryGetInlineContent(content.PluginId, content.TypeId, out var registration) || registration is null
            || content.SchemaVersion >= registration.Contribution.CurrentSchemaVersion
            || content.SchemaVersion < registration.Contribution.MinimumReadableSchemaVersion
            || registration.Contribution.Migrate is null) return content;
        var original = content.Data.ToJsonObject();
        try
        {
            var migrated = registration.Contribution.Migrate(content.SchemaVersion, original.DeepClone().AsObject())
                ?? throw new InvalidDataException("Plug-in migration returned no data.");
            return content.WithPayload(
                PluginPayload.FromJsonObject(migrated), registration.Contribution.CurrentSchemaVersion);
        }
        catch (Exception exception) when (PluginExceptionPolicy.IsRecoverable(exception))
        {
            PluginAwareProjectRepository.AddQuarantine(
                quarantine, PluginQuarantineScope.Inline, contentId,
                content.PluginId, content.TypeId, content.SchemaVersion, content.Data,
                content.AssetIds, content.RecoveryRepresentation, content.ExtensionData, exception.Message);
            reportError?.Invoke(exception, $"migrate plug-in inline content '{content.PluginId}:{content.TypeId}' from schema {content.SchemaVersion}");
            return content;
        }
    }
}
