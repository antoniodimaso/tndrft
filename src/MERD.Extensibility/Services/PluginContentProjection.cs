using MERD.Application.Services;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;

namespace MERD.Extensibility.Services;

public static class PluginContentProjection
{
    public static MerdProject CreatePersistableProject(
        MerdProject source,
        IReadOnlyMerdPluginRegistry plugins)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(plugins);

        var result = ProjectSnapshot.Create(source);
        ProjectInPlace(result, plugins);
        return result;
    }

    /// <summary>
    /// Projects an already isolated persistence snapshot in place. Callers must
    /// not pass the live session aggregate here; this avoids a second full clone
    /// at the repository boundary.
    /// </summary>
    public static void ProjectInPlace(
        MerdProject project,
        IReadOnlyMerdPluginRegistry plugins)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(plugins);
        foreach (var page in Pages(project.Document))
        {
            ProjectBlocks(page.Blocks, plugins);
        }
    }

    public static void Materialize(
        MerdProject project,
        IReadOnlyMerdPluginRegistry plugins,
        Action<Exception, string>? reportError = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(plugins);
        foreach (var page in Pages(project.Document))
        {
            MaterializeBlocks(page.Blocks, plugins, reportError);
        }
    }

    private static IEnumerable<PageContent> Pages(MerdDocument document)
        => document.Traverse().Where(node => node.Page is not null).Select(node => node.Page!);

    private static void ProjectBlocks(List<DocumentBlock> blocks, IReadOnlyMerdPluginRegistry plugins)
    {
        for (var index = 0; index < blocks.Count; index++)
        {
            var block = blocks[index];
            switch (block)
            {
                case DefinitionBlock definition:
                    ProjectBlocks(definition.Blocks, plugins);
                    break;
                case ParagraphBlock paragraph:
                    ProjectRuns(paragraph.Runs, plugins);
                    break;
                case ListBlock list:
                    foreach (var item in list.Items) ProjectRuns(item.Runs, plugins);
                    break;
            }

            if (block is PluginBlock)
            {
                continue;
            }

            PluginBlock? projected = null;
            RegisteredContribution<MerdDocumentBlockContribution>? owner = null;
            foreach (var registration in plugins.DocumentBlocks.Where(item => item.Contribution.ProjectNativeBlock is not null))
            {
                var candidate = registration.Contribution.ProjectNativeBlock!(block);
                if (candidate is null)
                {
                    continue;
                }
                if (projected is not null)
                {
                    throw new InvalidOperationException(
                        $"Native block '{block.GetType().Name}' is claimed by both '{owner!.Contribution.Id}' and '{registration.Contribution.Id}'.");
                }
                projected = candidate;
                owner = registration;
            }

            if (projected is null || owner is null)
            {
                continue;
            }
            projected.Id = block.Id;
            projected.PluginId = owner.Owner.Id;
            projected.TypeId = owner.Contribution.TypeId;
            projected.SchemaVersion = owner.Contribution.CurrentSchemaVersion;
            blocks[index] = projected;
        }
    }

    private static void ProjectRuns(List<InlineRun> runs, IReadOnlyMerdPluginRegistry plugins)
    {
        for (var index = 0; index < runs.Count; index++)
        {
            var run = runs[index];
            if (run.PluginContent is not null)
            {
                continue;
            }

            PluginInlineContent? projected = null;
            RegisteredContribution<MerdInlineContentContribution>? owner = null;
            foreach (var registration in plugins.InlineContents.Where(item => item.Contribution.ProjectNativeContent is not null))
            {
                var candidate = registration.Contribution.ProjectNativeContent!(run);
                if (candidate is null)
                {
                    continue;
                }
                if (projected is not null)
                {
                    throw new InvalidOperationException(
                        $"Native inline content is claimed by both '{owner!.Contribution.Id}' and '{registration.Contribution.Id}'.");
                }
                projected = candidate;
                owner = registration;
            }

            if (projected is null || owner is null)
            {
                continue;
            }
            projected.PluginId = owner.Owner.Id;
            projected.TypeId = owner.Contribution.TypeId;
            projected.SchemaVersion = owner.Contribution.CurrentSchemaVersion;
            runs[index] = new InlineRun { PluginContent = projected, Style = run.Style };
        }
    }

    private static void MaterializeBlocks(
        List<DocumentBlock> blocks,
        IReadOnlyMerdPluginRegistry plugins,
        Action<Exception, string>? reportError)
    {
        for (var index = 0; index < blocks.Count; index++)
        {
            if (blocks[index] is PluginBlock plugin
                && plugins.TryGetDocumentBlock(plugin.PluginId, plugin.TypeId, out var registration)
                && registration?.Contribution.MaterializeNativeBlock is { } materialize
                && IsSupported(plugin.SchemaVersion, registration.Contribution))
            {
                try
                {
                    var native = materialize(plugin)
                        ?? throw new InvalidDataException("Native block materialization returned no content.");
                    native.Id = plugin.Id;
                    blocks[index] = native;
                }
                catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
                {
                    reportError?.Invoke(exception, $"materialize plug-in block '{plugin.PluginId}:{plugin.TypeId}'");
                }
            }

            switch (blocks[index])
            {
                case DefinitionBlock definition:
                    MaterializeBlocks(definition.Blocks, plugins, reportError);
                    break;
                case ParagraphBlock paragraph:
                    MaterializeRuns(paragraph.Runs, plugins, reportError);
                    break;
                case ListBlock list:
                    foreach (var item in list.Items) MaterializeRuns(item.Runs, plugins, reportError);
                    break;
            }
        }
    }

    private static void MaterializeRuns(
        List<InlineRun> runs,
        IReadOnlyMerdPluginRegistry plugins,
        Action<Exception, string>? reportError)
    {
        for (var index = 0; index < runs.Count; index++)
        {
            var plugin = runs[index].PluginContent;
            if (plugin is null
                || !plugins.TryGetInlineContent(plugin.PluginId, plugin.TypeId, out var registration)
                || registration?.Contribution.MaterializeNativeContent is not { } materialize
                || !IsSupported(plugin.SchemaVersion, registration.Contribution))
            {
                continue;
            }

            try
            {
                var sourceStyle = runs[index].Style;
                var native = materialize(plugin)
                    ?? throw new InvalidDataException("Native inline materialization returned no content.");
                native.Style = sourceStyle;
                runs[index] = native;
            }
            catch (Exception exception) when (MerdPluginExceptionPolicy.IsRecoverable(exception))
            {
                reportError?.Invoke(exception, $"materialize plug-in inline content '{plugin.PluginId}:{plugin.TypeId}'");
            }
        }
    }

    private static bool IsSupported(int schemaVersion, MerdDocumentBlockContribution contribution)
        => schemaVersion >= contribution.MinimumReadableSchemaVersion
            && schemaVersion <= contribution.CurrentSchemaVersion;

    private static bool IsSupported(int schemaVersion, MerdInlineContentContribution contribution)
        => schemaVersion >= contribution.MinimumReadableSchemaVersion
            && schemaVersion <= contribution.CurrentSchemaVersion;
}
