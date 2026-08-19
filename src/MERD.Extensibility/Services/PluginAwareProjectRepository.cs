using System.Collections.Immutable;
using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Validation;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;

namespace MERD.Extensibility.Services;

public sealed class PluginAwareProjectRepository(
    IProjectRepository inner,
    IReadOnlyMerdPluginRegistry plugins,
    IErrorHandler? errors = null) : IProjectRepository
{
    public async Task<MerdProject> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        var project = await inner.LoadAsync(path, cancellationToken).ConfigureAwait(false);
        project = PluginContentMigration.Apply(project, plugins,
            (exception, operation) => errors?.Report(exception, operation, notifyUser: false));
        project = ValidateRegisteredDocumentStates(project, plugins, errors);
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

    private static MerdProject ValidateRegisteredDocumentStates(
        MerdProject project, IReadOnlyMerdPluginRegistry plugins, IErrorHandler? errors)
    {
        var quarantine = project.Document.PluginQuarantine.ToBuilder();
        foreach (var state in project.Document.PluginStates)
        {
            if (!plugins.TryGetDocumentState(state.PluginId, state.TypeId, out var registration) || registration is null) continue;
            IReadOnlyList<string> issues;
            if (state.SchemaVersion != registration.Contribution.CurrentSchemaVersion)
                issues = [$"Unsupported document-state schema {state.SchemaVersion}."];
            else
            {
                try
                {
                    issues = registration.Contribution.ValidateState is null
                        ? []
                        : registration.Contribution.ValidateState(state).Issues;
                }
                catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
                { issues = [$"Plug-in validation failed: {exception.Message}"]; }
            }
            foreach (var issue in issues)
            {
                AddQuarantine(quarantine, "document-state", state.PluginId, state.TypeId, state.SchemaVersion, state.Data.ToJsonObject(), issue);
                errors?.Report(new InvalidDataException(issue), $"validate plug-in state '{state.PluginId}:{state.TypeId}'", notifyUser: false);
            }
        }
        return project with { Document = project.Document with { PluginQuarantine = quarantine.ToImmutable() } };
    }

    internal static void AddQuarantine(
        ImmutableArray<PluginQuarantineEntry>.Builder entries, string kind, string pluginId,
        string typeId, int schemaVersion, JsonObject data, string reason)
    {
        if (entries.Any(item => item.Kind == kind && item.PluginId == pluginId && item.TypeId == typeId
            && item.SchemaVersion == schemaVersion && item.Reason == reason)) return;
        entries.Add(new PluginQuarantineEntry
        {
            Kind = kind, PluginId = pluginId, TypeId = typeId,
            SchemaVersion = schemaVersion, Reason = reason, Data = PluginPayload.FromJsonObject(data)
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
            PluginAwareProjectRepository.AddQuarantine(quarantine, "document-state-migration", state.PluginId,
                state.TypeId, state.SchemaVersion, original, exception.Message);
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
        { PluginContent = MigrateInline(run.PluginContent, plugins, quarantine, reportError) }).ToImmutableArray();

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
            PluginAwareProjectRepository.AddQuarantine(quarantine, "block-migration", block.PluginId,
                block.TypeId, block.SchemaVersion, original, exception.Message);
            reportError?.Invoke(exception, $"migrate plug-in block '{block.PluginId}:{block.TypeId}' from schema {block.SchemaVersion}");
            return block;
        }
    }

    private static PluginInlineContent MigrateInline(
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
            PluginAwareProjectRepository.AddQuarantine(quarantine, "inline-migration", content.PluginId,
                content.TypeId, content.SchemaVersion, original, exception.Message);
            reportError?.Invoke(exception, $"migrate plug-in inline content '{content.PluginId}:{content.TypeId}' from schema {content.SchemaVersion}");
            return content;
        }
    }
}
