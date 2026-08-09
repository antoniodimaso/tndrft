using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Validation;
using MERD.Extensibility;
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
        PluginContentMigration.Apply(
            project,
            plugins,
            (exception, operation) => errors?.Report(exception, operation, notifyUser: false));
        PluginContentProjection.Materialize(
            project,
            plugins,
            (exception, operation) => errors?.Report(exception, operation, notifyUser: false));
        ThrowIfInvalid(project);
        ValidateRegisteredDocumentStates(project, plugins, errors);
        return project;
    }

    public Task SaveAsync(string path, MerdProject project, CancellationToken cancellationToken = default)
    {
        var validationErrors = DomainRules.Validate(project);
        if (validationErrors.Count != 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, validationErrors));
        }

        var persistable = PluginContentProjection.CreatePersistableProject(project, plugins);
        ThrowIfInvalid(persistable);
        return inner.SaveAsync(path, persistable, cancellationToken);
    }

    private static void ThrowIfInvalid(MerdProject project)
    {
        var validationErrors = DomainRules.Validate(project);
        if (validationErrors.Count != 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, validationErrors));
        }
    }

    private static void ValidateRegisteredDocumentStates(
        MerdProject project,
        IReadOnlyMerdPluginRegistry plugins,
        IErrorHandler? errors)
    {
        foreach (var state in project.Document.PluginStates)
        {
            if (!plugins.TryGetDocumentState(state.PluginId, state.TypeId, out var registration)
                || registration is null)
            {
                continue;
            }

            if (state.SchemaVersion != registration.Contribution.CurrentSchemaVersion)
            {
                errors?.Report(
                    new InvalidDataException($"Unsupported document-state schema {state.SchemaVersion}."),
                    $"validate plug-in state '{state.PluginId}:{state.TypeId}'",
                    notifyUser: false);
                continue;
            }
            foreach (var issue in registration.Contribution.ValidateState?.Invoke(state) ?? [])
            {
                errors?.Report(
                    new InvalidDataException(issue),
                    $"validate plug-in state '{state.PluginId}:{state.TypeId}'",
                    notifyUser: false);
            }
        }
    }
}

public static class PluginContentMigration
{
    public static void Apply(
        MerdProject project,
        IReadOnlyMerdPluginRegistry plugins,
        Action<Exception, string>? reportError = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(plugins);
        ApplyStates(project.Document.PluginStates, plugins, reportError);
        foreach (var page in project.Document.Traverse().Where(node => node.Page is not null).Select(node => node.Page!))
        {
            ApplyBlocks(page.Blocks, plugins, reportError);
        }
    }

    private static void ApplyStates(
        IEnumerable<MERD.Domain.Documents.PluginDocumentState> states,
        IReadOnlyMerdPluginRegistry plugins,
        Action<Exception, string>? reportError)
    {
        foreach (var state in states)
        {
            if (!plugins.TryGetDocumentState(state.PluginId, state.TypeId, out var registration)
                || registration is null
                || state.SchemaVersion >= registration.Contribution.CurrentSchemaVersion
                || state.SchemaVersion < registration.Contribution.MinimumReadableSchemaVersion)
            {
                continue;
            }

            var original = state.Data.DeepClone() as JsonObject ?? [];
            var originalVersion = state.SchemaVersion;
            try
            {
                var current = original.DeepClone() as JsonObject ?? [];
                var migrations = registration.Contribution.Migrations ?? [];
                while (state.SchemaVersion < registration.Contribution.CurrentSchemaVersion)
                {
                    var step = migrations.Single(item => item.FromVersion == state.SchemaVersion);
                    current = step.Apply(current)
                        ?? throw new InvalidDataException("Plug-in state migration returned no data.");
                    state.SchemaVersion++;
                }
                state.Data = current;
            }
            catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
            {
                state.Data = original;
                state.SchemaVersion = originalVersion;
                reportError?.Invoke(
                    exception,
                    $"migrate plug-in state '{state.PluginId}:{state.TypeId}' from schema {originalVersion}");
            }
        }
    }

    private static void ApplyBlocks(
        IEnumerable<DocumentBlock> blocks,
        IReadOnlyMerdPluginRegistry plugins,
        Action<Exception, string>? reportError)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case PluginBlock plugin:
                    if (plugins.TryGetDocumentBlock(plugin.PluginId, plugin.TypeId, out var registration)
                        && registration is not null)
                    {
                        TryMigrate(plugin, registration.Contribution, reportError);
                    }
                    break;
                case ParagraphBlock paragraph:
                    ApplyRuns(paragraph.Runs, plugins, reportError);
                    break;
                case ListBlock list:
                    foreach (var item in list.Items) ApplyRuns(item.Runs, plugins, reportError);
                    break;
                case DefinitionBlock definition:
                    ApplyBlocks(definition.Blocks, plugins, reportError);
                    break;
            }
        }
    }

    private static void ApplyRuns(
        IEnumerable<InlineRun> runs,
        IReadOnlyMerdPluginRegistry plugins,
        Action<Exception, string>? reportError)
    {
        foreach (var run in runs)
        {
            if (run.PluginContent is not { } plugin
                || !plugins.TryGetInlineContent(plugin.PluginId, plugin.TypeId, out var registration)
                || registration is null)
            {
                continue;
            }
            TryMigrate(plugin, registration.Contribution, reportError);
        }
    }

    private static void TryMigrate(
        PluginBlock block,
        MerdDocumentBlockContribution contribution,
        Action<Exception, string>? reportError)
    {
        if (block.SchemaVersion >= contribution.CurrentSchemaVersion
            || block.SchemaVersion < contribution.MinimumReadableSchemaVersion
            || contribution.Migrate is null)
        {
            return;
        }

        var original = block.Data.DeepClone() as JsonObject ?? [];
        try
        {
            var migrated = contribution.Migrate(block.SchemaVersion, original.DeepClone() as JsonObject ?? []);
            block.Data = migrated ?? throw new InvalidDataException("Plug-in migration returned no data.");
            block.SchemaVersion = contribution.CurrentSchemaVersion;
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            block.Data = original;
            reportError?.Invoke(
                exception,
                $"migrate plug-in block '{block.PluginId}:{block.TypeId}' from schema {block.SchemaVersion}");
        }
    }

    private static void TryMigrate(
        PluginInlineContent content,
        MerdInlineContentContribution contribution,
        Action<Exception, string>? reportError)
    {
        if (content.SchemaVersion >= contribution.CurrentSchemaVersion
            || content.SchemaVersion < contribution.MinimumReadableSchemaVersion
            || contribution.Migrate is null)
        {
            return;
        }

        var original = content.Data.DeepClone() as JsonObject ?? [];
        try
        {
            var migrated = contribution.Migrate(content.SchemaVersion, original.DeepClone() as JsonObject ?? []);
            content.Data = migrated ?? throw new InvalidDataException("Plug-in migration returned no data.");
            content.SchemaVersion = contribution.CurrentSchemaVersion;
        }
        catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
        {
            content.Data = original;
            reportError?.Invoke(
                exception,
                $"migrate plug-in inline content '{content.PluginId}:{content.TypeId}' from schema {content.SchemaVersion}");
        }
    }
}
