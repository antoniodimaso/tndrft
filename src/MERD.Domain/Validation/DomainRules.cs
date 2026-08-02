using System.Text.RegularExpressions;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;

namespace MERD.Domain.Validation;

public static partial class DomainRules
{
    public const int MaxTitleLength = 240;
    public const long MaxAssetBytes = 100L * 1024L * 1024L;

    public static IReadOnlyList<string> Validate(MerdProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var errors = new List<string>();
        var ids = new HashSet<Guid>();
        var dictionaryTerms = new HashSet<string>(StringComparer.Ordinal);

        if (string.IsNullOrWhiteSpace(project.Document.Title))
        {
            errors.Add("The document must have a title.");
        }

        if (project.Document.FormatVersion is < 1 or > MerdDocument.CurrentFormatVersion)
        {
            errors.Add($"Unsupported format version: {project.Document.FormatVersion}.");
        }

        foreach (var node in project.Document.Traverse())
        {
            if (!ids.Add(node.Id))
            {
                errors.Add($"Duplicate identifier in node '{node.Title}'.");
            }

            if (string.IsNullOrWhiteSpace(node.Title) || node.Title.Length > MaxTitleLength)
            {
                errors.Add("Every node must have a valid title.");
            }

            if (node.IsPage)
            {
                if (node.Page is null)
                {
                    errors.Add($"Page '{node.Title}' does not contain page data.");
                }

                if (node.Children.Count != 0)
                {
                    errors.Add($"Page '{node.Title}' cannot contain child nodes.");
                }
            }
            else if (node.Page is not null)
            {
                errors.Add($"Container '{node.Title}' cannot contain page data.");
            }

            if (node.Page is not null)
            {
                ValidatePage(node.Page, project, errors, ids, dictionaryTerms);
            }
        }

        if (project.Document.FindFirstPage() is null)
        {
            errors.Add("The document must contain at least one page.");
        }

        ValidatePluginStates(project.Document.PluginStates, errors);

        foreach (var asset in project.Assets.Values)
        {
            if (asset.Data.LongLength > MaxAssetBytes)
            {
                errors.Add($"Asset '{asset.FileName}' exceeds the {MaxAssetBytes}-byte limit.");
            }
        }

        return errors;
    }

    private static void ValidatePage(
        PageContent page,
        MerdProject project,
        List<string> errors,
        HashSet<Guid> ids,
        HashSet<string> dictionaryTerms)
    {
        if (!ids.Add(page.Id))
        {
            errors.Add("Duplicate page identifier.");
        }

        if (page.Settings.WidthMm <= 0 || page.Settings.HeightMm <= 0)
        {
            errors.Add("Page dimensions must be positive.");
        }

        ValidateBlocks(page.Blocks, project, errors, ids, dictionaryTerms, insideDefinition: false);
    }

    private static void ValidateBlocks(
        IEnumerable<DocumentBlock> blocks,
        MerdProject project,
        List<string> errors,
        HashSet<Guid> ids,
        HashSet<string> dictionaryTerms,
        bool insideDefinition)
    {
        foreach (var block in blocks)
        {
            if (!ids.Add(block.Id))
            {
                errors.Add("Duplicate block identifier.");
            }

            switch (block)
            {
                case ImageBlock image when !project.Assets.ContainsKey(image.AssetId):
                    errors.Add($"Image references a missing asset: {image.AssetId}.");
                    break;

                case MathBlock math when string.IsNullOrWhiteSpace(math.Latex):
                    errors.Add("A math formula cannot be empty.");
                    break;

                case DrawingBlock drawing:
                    foreach (var point in drawing.Strokes.SelectMany(stroke => stroke.Points))
                    {
                        if (point.X is < 0 or > 1 || point.Y is < 0 or > 1)
                        {
                            errors.Add("A drawing point is outside the normalized 0..1 range.");
                            break;
                        }
                    }
                    break;

                case PluginBlock plugin:
                    ValidatePluginContent(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data, plugin.AssetIds, plugin.Fallback, project, errors);
                    break;

                case ParagraphBlock paragraph:
                    ValidateRuns(paragraph.Runs, project, errors);
                    break;

                case ListBlock list:
                    foreach (var item in list.Items)
                    {
                        ValidateRuns(item.Runs, project, errors);
                    }
                    break;

                case DefinitionBlock definition:
                    var term = DocumentDictionaryIndex.NormalizeDisplayTerm(definition.Term);
                    if (insideDefinition)
                    {
                        errors.Add("Dictionary entries cannot be nested inside other dictionary entries.");
                    }
                    if (term.Length == 0 || term.Length > DocumentDictionaryIndex.MaxTermLength)
                    {
                        errors.Add($"Dictionary terms must contain between 1 and {DocumentDictionaryIndex.MaxTermLength} characters.");
                    }
                    else if (!dictionaryTerms.Add(DocumentDictionaryIndex.NormalizeKey(term)))
                    {
                        errors.Add($"The dictionary term '{term}' is defined more than once.");
                    }

                    ValidateBlocks(definition.Blocks, project, errors, ids, dictionaryTerms, insideDefinition: true);
                    break;
            }
        }
    }

    private static void ValidateRuns(IEnumerable<InlineRun> runs, MerdProject project, List<string> errors)
    {
        foreach (var run in runs)
        {
            if (run.MathLatex is not null && string.IsNullOrWhiteSpace(run.MathLatex))
            {
                errors.Add("An inline math formula cannot be empty.");
            }
            if (run.PluginContent is { } plugin)
            {
                ValidatePluginContent(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data, plugin.AssetIds, plugin.Fallback, project, errors);
            }
            if (!IsColor(run.Style.ForegroundHex) ||
                (run.Style.HighlightHex is not null && !IsColor(run.Style.HighlightHex)))
            {
                errors.Add("Invalid text color.");
            }
        }
    }

    private static void ValidatePluginContent(
        string pluginId,
        string typeId,
        int schemaVersion,
        System.Text.Json.Nodes.JsonObject? data,
        IEnumerable<Guid>? assetIds,
        PluginContentFallback? fallback,
        MerdProject project,
        List<string> errors)
    {
        if (!PluginIdentifierRegex().IsMatch(pluginId ?? string.Empty)
            || !PluginIdentifierRegex().IsMatch(typeId ?? string.Empty))
        {
            errors.Add("Plug-in content has an invalid identifier.");
        }
        if (schemaVersion < 1)
        {
            errors.Add("Plug-in content has an invalid schema version.");
        }
        if (data is null)
        {
            errors.Add("Plug-in content has no data object.");
        }
        if (assetIds is null)
        {
            errors.Add("Plug-in content has no asset reference collection.");
            assetIds = [];
        }
        if (fallback is not null
            && (string.IsNullOrWhiteSpace(fallback.Label) || fallback.Label.Length > MaxTitleLength
                || fallback.PlainText is { Length: > 1_000_000 }))
        {
            errors.Add("Plug-in content has an invalid fallback representation.");
        }
        foreach (var assetId in assetIds.Append(fallback?.PreviewAssetId ?? Guid.Empty).Where(id => id != Guid.Empty))
        {
            if (!project.Assets.ContainsKey(assetId))
            {
                errors.Add($"Plug-in content references a missing asset: {assetId}.");
            }
        }
    }

    private static void ValidatePluginStates(IEnumerable<PluginDocumentState>? states, List<string> errors)
    {
        if (states is null)
        {
            errors.Add("The document has no plug-in state collection.");
            return;
        }

        var identifiers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var state in states)
        {
            if (!PluginIdentifierRegex().IsMatch(state.PluginId ?? string.Empty)
                || !PluginIdentifierRegex().IsMatch(state.TypeId ?? string.Empty)
                || state.SchemaVersion < 1
                || state.Data is null)
            {
                errors.Add("Plug-in document state has invalid metadata or data.");
                continue;
            }
            if (!identifiers.Add($"{state.PluginId}:{state.TypeId}"))
            {
                errors.Add($"Duplicate plug-in document state: {state.PluginId}:{state.TypeId}.");
            }
        }
    }

    private static bool IsColor(string value) => ColorRegex().IsMatch(value);

    [GeneratedRegex("^#[0-9A-Fa-f]{8}$", RegexOptions.CultureInvariant)]
    private static partial Regex ColorRegex();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:-]{0,159}$", RegexOptions.CultureInvariant)]
    private static partial Regex PluginIdentifierRegex();
}
