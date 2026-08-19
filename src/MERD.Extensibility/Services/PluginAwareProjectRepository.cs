using System.Collections.Immutable;
using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Validation;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Plugin.SDK;

namespace MERD.Extensibility.Services;

public sealed class PluginAwareProjectRepository(
    IProjectRepository inner,
    IReadOnlyMerdPluginRegistry plugins,
    IErrorHandler? errors = null) : IProjectRepository
{
    private const int MaxQuarantineReasonLength = 4_096;

    public async Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        var project = await inner.LoadAsync(path, cancellationToken).ConfigureAwait(false);
        project = PluginContentMigration.Apply(project, plugins,
            (exception, operation) => errors?.Report(exception, operation, notifyUser: false));
        project = QuarantineInvalidRegisteredContent(project, plugins, errors);
        ThrowIfInvalid(project);
        return project;
    }

    public Task SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default)
    {
        ThrowIfInvalid(project);
        return inner.SaveAsync(path, project, cancellationToken);
    }

    private static void ThrowIfInvalid(MerdProject project)
    {
        var validationErrors = DomainRules.Validate(project);
        if (validationErrors.Count != 0) throw new InvalidDataException(string.Join(Environment.NewLine, validationErrors));
    }

    private static MerdProject QuarantineInvalidRegisteredContent(
        MerdProject project, IReadOnlyMerdPluginRegistry plugins, IErrorHandler? errors)
    {
        var quarantine = project.Document.PluginQuarantine.ToBuilder();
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
        return project with
        {
            Document = project.Document with
            {
                PluginStates = states.ToImmutable(),
                Nodes = nodes,
                PluginQuarantine = quarantine.ToImmutable()
            }
        };
    }

    private static DocumentNode QuarantineNode(
        DocumentNode node,
        IReadOnlyMerdPluginRegistry plugins,
        ImmutableArray<PluginQuarantineEntry>.Builder quarantine,
        IErrorHandler? errors)
        => node with
        {
            Children = node.Children
                .Select(child => QuarantineNode(child, plugins, quarantine, errors))
                .ToImmutableArray(),
            Page = node.Page is null
                ? null
                : node.Page with
                {
                    Blocks = node.Page.Blocks
                        .Select(block => QuarantineBlock(block, plugins, quarantine, errors))
                        .ToImmutableArray()
                }
        };

    private static DocumentBlock QuarantineBlock(
        DocumentBlock block,
        IReadOnlyMerdPluginRegistry plugins,
        ImmutableArray<PluginQuarantineEntry>.Builder quarantine,
        IErrorHandler? errors)
        => block switch
        {
            PluginBlock plugin => QuarantinePluginBlock(plugin, plugins, quarantine, errors),
            ParagraphBlock paragraph => paragraph with
            {
                Runs = QuarantineRuns(paragraph.Runs, plugins, quarantine, errors)
            },
            ListBlock list => list with
            {
                Items = list.Items.Select(item => item with
                {
                    Runs = QuarantineRuns(item.Runs, plugins, quarantine, errors)
                }).ToImmutableArray()
            },
            _ => block
        };

    private static DocumentBlock QuarantinePluginBlock(
        PluginBlock block,
        IReadOnlyMerdPluginRegistry plugins,
        ImmutableArray<PluginQuarantineEntry>.Builder quarantine,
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
            block.AssetIds, block.Fallback, block.ExtensionData, reason);
        Report(errors, reason, $"validate plug-in block '{block.PluginId}:{block.TypeId}'");
        return new ParagraphBlock
        {
            Id = block.Id,
            Runs = [new InlineRun { Text = FallbackText(block.PluginId, block.TypeId, block.Fallback) }]
        };
    }

    private static ImmutableArray<InlineRun> QuarantineRuns(
        ImmutableArray<InlineRun> runs,
        IReadOnlyMerdPluginRegistry plugins,
        ImmutableArray<PluginQuarantineEntry>.Builder quarantine,
        IErrorHandler? errors)
        => runs.Select(run => QuarantineRun(run, plugins, quarantine, errors)).ToImmutableArray();

    private static InlineRun QuarantineRun(
        InlineRun run,
        IReadOnlyMerdPluginRegistry plugins,
        ImmutableArray<PluginQuarantineEntry>.Builder quarantine,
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
            content.AssetIds, content.Fallback, content.ExtensionData, reason);
        Report(errors, reason, $"validate plug-in inline content '{content.PluginId}:{content.TypeId}'");
        return run with
        {
            Text = FallbackText(content.PluginId, content.TypeId, content.Fallback),
            PluginContent = null
        };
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
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            return NormalizeReason($"Plug-in validation failed: {exception.Message}");
        }
    }

    private static string NormalizeReason(string reason)
        => reason.Length <= MaxQuarantineReasonLength
            ? reason
            : reason[..MaxQuarantineReasonLength];

    private static string FallbackText(
        string pluginId,
        string typeId,
        PluginContentFallback? fallback)
        => !string.IsNullOrWhiteSpace(fallback?.PlainText)
            ? fallback.PlainText
            : !string.IsNullOrWhiteSpace(fallback?.Label)
                ? fallback.Label
                : $"[{pluginId}:{typeId}]";

    private static void Report(IErrorHandler? errors, string reason, string operation)
        => errors?.Report(new InvalidDataException(reason), operation, notifyUser: false);

    internal static void AddQuarantine(
        ImmutableArray<PluginQuarantineEntry>.Builder entries,
        PluginQuarantineScope scope,
        Guid? contentId,
        string pluginId,
        string typeId,
        int schemaVersion,
        PluginPayload data,
        ImmutableArray<Guid> assetIds,
        PluginContentFallback? fallback,
        PluginPayload? extensionData,
        string reason)
    {
        if (entries.Any(item =>
                item.Scope == scope
                && item.ContentId == contentId
                && item.PluginId == pluginId
                && item.TypeId == typeId))
            return;
        entries.Add(new PluginQuarantineEntry
        {
            Scope = scope,
            ContentId = contentId,
            PluginId = pluginId,
            TypeId = typeId,
            SchemaVersion = schemaVersion,
            Reason = reason,
            Data = data,
            AssetIds = assetIds,
            Fallback = fallback,
            ExtensionData = extensionData
        });
    }
}

public static class PluginContentMigration
{
    public static MerdProject Apply(
        MerdProject project, IReadOnlyMerdPluginRegistry plugins,
        Action<Exception, string>? reportError = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(plugins);
        var quarantine = project.Document.PluginQuarantine.ToBuilder();
        var states = project.Document.PluginStates
            .Select(state => MigrateState(state, plugins, quarantine, reportError))
            .ToImmutableArray();
        var nodes = project.Document.Nodes
            .Select(node => MigrateNode(node, plugins, quarantine, reportError))
            .ToImmutableArray();
        return project with
        {
            Document = project.Document with
            {
                PluginStates = states,
                Nodes = nodes,
                PluginQuarantine = quarantine.ToImmutable()
            }
        };
    }

    private static PluginDocumentState MigrateState(
        PluginDocumentState state, IReadOnlyMerdPluginRegistry plugins,
        ImmutableArray<PluginQuarantineEntry>.Builder quarantine, Action<Exception, string>? reportError)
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
            return state with { Data = PluginPayload.FromJsonObject(current), SchemaVersion = version };
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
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
        DocumentNode node, IReadOnlyMerdPluginRegistry plugins,
        ImmutableArray<PluginQuarantineEntry>.Builder quarantine, Action<Exception, string>? reportError)
        => node with
        {
            Children = node.Children.Select(child => MigrateNode(child, plugins, quarantine, reportError)).ToImmutableArray(),
            Page = node.Page is null ? null : node.Page with
            {
                Blocks = node.Page.Blocks.Select(block => MigrateBlock(block, plugins, quarantine, reportError)).ToImmutableArray()
            }
        };

    private static DocumentBlock MigrateBlock(
        DocumentBlock block, IReadOnlyMerdPluginRegistry plugins,
        ImmutableArray<PluginQuarantineEntry>.Builder quarantine, Action<Exception, string>? reportError)
        => block switch
        {
            PluginBlock plugin => MigratePluginBlock(plugin, plugins, quarantine, reportError),
            ParagraphBlock paragraph => paragraph with { Runs = MigrateRuns(paragraph.Runs, plugins, quarantine, reportError) },
            ListBlock list => list with
            {
                Items = list.Items.Select(item => item with
                { Runs = MigrateRuns(item.Runs, plugins, quarantine, reportError) }).ToImmutableArray()
            },
            _ => block
        };

    private static ImmutableArray<InlineRun> MigrateRuns(
        ImmutableArray<InlineRun> runs, IReadOnlyMerdPluginRegistry plugins,
        ImmutableArray<PluginQuarantineEntry>.Builder quarantine, Action<Exception, string>? reportError)
        => runs.Select(run => run.PluginContent is null ? run : run with
        { PluginContent = MigrateInline(run.Id, run.PluginContent, plugins, quarantine, reportError) }).ToImmutableArray();

    private static PluginBlock MigratePluginBlock(
        PluginBlock block, IReadOnlyMerdPluginRegistry plugins,
        ImmutableArray<PluginQuarantineEntry>.Builder quarantine, Action<Exception, string>? reportError)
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
            return block with { Data = PluginPayload.FromJsonObject(migrated), SchemaVersion = registration.Contribution.CurrentSchemaVersion };
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            PluginAwareProjectRepository.AddQuarantine(
                quarantine, PluginQuarantineScope.Block, block.Id,
                block.PluginId, block.TypeId, block.SchemaVersion, block.Data,
                block.AssetIds, block.Fallback, block.ExtensionData, exception.Message);
            reportError?.Invoke(exception, $"migrate plug-in block '{block.PluginId}:{block.TypeId}' from schema {block.SchemaVersion}");
            return block;
        }
    }

    private static PluginInlineContent MigrateInline(
        Guid contentId,
        PluginInlineContent content, IReadOnlyMerdPluginRegistry plugins,
        ImmutableArray<PluginQuarantineEntry>.Builder quarantine, Action<Exception, string>? reportError)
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
            return content with { Data = PluginPayload.FromJsonObject(migrated), SchemaVersion = registration.Contribution.CurrentSchemaVersion };
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            PluginAwareProjectRepository.AddQuarantine(
                quarantine, PluginQuarantineScope.Inline, contentId,
                content.PluginId, content.TypeId, content.SchemaVersion, content.Data,
                content.AssetIds, content.Fallback, content.ExtensionData, exception.Message);
            reportError?.Invoke(exception, $"migrate plug-in inline content '{content.PluginId}:{content.TypeId}' from schema {content.SchemaVersion}");
            return content;
        }
    }
}
