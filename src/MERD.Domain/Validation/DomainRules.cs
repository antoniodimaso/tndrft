using System.Text.Json;
using System.Text.RegularExpressions;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;

namespace MERD.Domain.Validation;

public static partial class DomainRules
{
    private static readonly JsonSerializerOptions PluginDataJson = new() { MaxDepth = 128 };
    public const int MaxTitleLength = 240;
    public const long MaxAssetBytes = 100L * 1024L * 1024L;
    public const long MaxProjectAssetBytes = 256L * 1024L * 1024L;
    public const int MaxAssets = 5_000;
    public const int MaxNodes = 100_000;
    public const int MaxNodeDepth = 256;
    public const int MaxBlocks = 200_000;
    public const int MaxRuns = 1_000_000;
    public const int MaxTextLength = 1_000_000;
    public const int MaxPluginDataBytes = 16 * 1024 * 1024;
    public const int MaxDefinitionDepth = 32;
    public const int MaxDrawingStrokes = 4_096;
    public const int MaxDrawingPointsPerStroke = 16_384;
    public const int MaxDrawingPoints = 65_536;

    public static IReadOnlyList<string> Validate(MerdProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var errors = new List<string>();
        var ids = new HashSet<Guid>();
        var dictionaryTerms = new HashSet<string>(StringComparer.Ordinal);
        var nodeCount = 0;
        var blockCount = 0;
        var runCount = 0;

        if (string.IsNullOrWhiteSpace(project.Document.Title)
            || project.Document.Title.Length > MaxTitleLength)
        {
            errors.Add($"The document title must contain between 1 and {MaxTitleLength} characters.");
        }

        if (!IsFiniteBetween(project.Document.Settings.DefaultFontSizePt, 1, 512)
            || string.IsNullOrWhiteSpace(project.Document.Settings.DefaultFontFamily)
            || project.Document.Settings.DefaultFontFamily.Length > MaxTitleLength)
        {
            errors.Add("The default font settings are invalid.");
        }

        if (project.Document.FormatVersion is < 1 or > MerdDocument.CurrentFormatVersion)
        {
            errors.Add($"Unsupported format version: {project.Document.FormatVersion}.");
        }

        var hierarchy = new Stack<(DocumentNode Node, int Depth)>(
            project.Document.Nodes.AsEnumerable().Reverse().Select(node => (node, 1)));
        while (hierarchy.TryPop(out var item))
        {
            if (item.Depth > MaxNodeDepth)
            {
                errors.Add($"The document hierarchy exceeds the maximum depth of {MaxNodeDepth}.");
                break;
            }
            for (var index = item.Node.Children.Count - 1; index >= 0; index--)
            {
                hierarchy.Push((item.Node.Children[index], item.Depth + 1));
            }
        }

        foreach (var node in project.Document.Traverse())
        {
            if (++nodeCount > MaxNodes)
            {
                errors.Add($"The document exceeds the limit of {MaxNodes} nodes.");
                break;
            }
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
                ValidatePage(node.Page, project, errors, ids, dictionaryTerms, ref blockCount, ref runCount);
            }
        }

        if (project.Document.FindFirstPage() is null)
        {
            errors.Add("The document must contain at least one page.");
        }

        ValidatePluginStates(project.Document.PluginStates, project, errors);

        if (project.Assets.Count > MaxAssets)
        {
            errors.Add($"The project exceeds the limit of {MaxAssets} assets.");
        }
        long totalAssetBytes = 0;
        foreach (var (assetKey, asset) in project.Assets)
        {
            totalAssetBytes = checked(totalAssetBytes + asset.Data.Length);
            if (asset.Id == Guid.Empty || asset.Id != assetKey || string.IsNullOrWhiteSpace(asset.FileName)
                || asset.FileName.Length > 260 || Path.GetFileName(asset.FileName) != asset.FileName
                || string.IsNullOrWhiteSpace(asset.MediaType) || asset.MediaType.Length > 255)
            {
                errors.Add("The project contains an asset with invalid metadata.");
            }
            if (asset.Data.Length > MaxAssetBytes)
            {
                errors.Add($"Asset '{asset.FileName}' exceeds the {MaxAssetBytes}-byte limit.");
            }
        }
        if (totalAssetBytes > MaxProjectAssetBytes)
        {
            errors.Add($"Project assets exceed the {MaxProjectAssetBytes}-byte total limit.");
        }

        return errors;
    }

    private static void ValidatePage(
        PageContent page,
        MerdProject project,
        List<string> errors,
        HashSet<Guid> ids,
        HashSet<string> dictionaryTerms,
        ref int blockCount,
        ref int runCount)
    {
        if (!ids.Add(page.Id))
        {
            errors.Add("Duplicate page identifier.");
        }

        if (!IsFiniteBetween(page.Settings.WidthMm, 1, 10_000)
            || !IsFiniteBetween(page.Settings.HeightMm, 1, 10_000))
        {
            errors.Add("Page dimensions must be finite and between 1 and 10000 mm.");
        }

        var margins = new[]
        {
            page.Settings.MarginTopMm,
            page.Settings.MarginRightMm,
            page.Settings.MarginBottomMm,
            page.Settings.MarginLeftMm
        };
        if (margins.Any(value => !IsFiniteBetween(value, 0, 10_000))
            || page.Settings.MarginLeftMm + page.Settings.MarginRightMm >= page.Settings.WidthMm
            || page.Settings.MarginTopMm + page.Settings.MarginBottomMm >= page.Settings.HeightMm)
        {
            errors.Add("Page margins are invalid or leave no usable page area.");
        }
        if (!IsColor(page.Settings.BackgroundHex))
        {
            errors.Add("The page background color is invalid.");
        }

        ValidateBlocks(page.Blocks, project, errors, ids, dictionaryTerms, insideDefinition: false, depth: 0, ref blockCount, ref runCount);
    }

    private static void ValidateBlocks(
        IEnumerable<DocumentBlock> blocks,
        MerdProject project,
        List<string> errors,
        HashSet<Guid> ids,
        HashSet<string> dictionaryTerms,
        bool insideDefinition,
        int depth,
        ref int blockCount,
        ref int runCount)
    {
        foreach (var block in blocks)
        {
            if (++blockCount > MaxBlocks)
            {
                errors.Add($"The document exceeds the limit of {MaxBlocks} blocks.");
                return;
            }
            if (!ids.Add(block.Id))
            {
                errors.Add("Duplicate block identifier.");
            }

            switch (block)
            {
                case ImageBlock image:
                    if (!project.Assets.ContainsKey(image.AssetId))
                    {
                        errors.Add($"Image references a missing asset: {image.AssetId}.");
                    }
                    if (!IsFiniteBetween(image.WidthMm, 0.1, 10_000)
                        || !IsFiniteBetween(image.HeightMm, 0.1, 10_000)
                        || image.AltText.Length > MaxTextLength
                        || image.Caption is { Length: > MaxTextLength })
                    {
                        errors.Add("An image has invalid dimensions or text metadata.");
                    }
                    break;

                case MathBlock math:
                    if (string.IsNullOrWhiteSpace(math.Latex) || math.Latex.Length > MaxTextLength
                        || math.Caption is { Length: > MaxTextLength })
                    {
                        errors.Add("A math formula must be non-empty and within the text limit.");
                    }
                    break;

                case DrawingBlock drawing:
                    if (!IsFiniteBetween(drawing.WidthMm, 0.1, 10_000)
                        || !IsFiniteBetween(drawing.HeightMm, 0.1, 10_000)
                        || !IsColor(drawing.BackgroundHex)
                        || drawing.Caption is { Length: > MaxTextLength })
                    {
                        errors.Add("A drawing has invalid dimensions or background color.");
                    }
                    if (drawing.Strokes.Count > MaxDrawingStrokes)
                    {
                        errors.Add($"A drawing cannot contain more than {MaxDrawingStrokes} strokes.");
                    }
                    var drawingPointCount = 0;
                    foreach (var stroke in drawing.Strokes)
                    {
                        if (!IsColor(stroke.ColorHex) || !IsFiniteBetween(stroke.ThicknessMm, 0.01, 1_000))
                        {
                            errors.Add("A drawing stroke has invalid styling.");
                        }
                        if (stroke.Points.Count > MaxDrawingPointsPerStroke)
                        {
                            errors.Add($"A drawing stroke cannot contain more than {MaxDrawingPointsPerStroke} points.");
                        }
                        drawingPointCount += stroke.Points.Count;
                    }
                    if (drawingPointCount > MaxDrawingPoints)
                    {
                        errors.Add($"A drawing cannot contain more than {MaxDrawingPoints} points.");
                    }
                    foreach (var point in drawing.Strokes.SelectMany(stroke => stroke.Points))
                    {
                        if (!IsFiniteBetween(point.X, 0, 1) || !IsFiniteBetween(point.Y, 0, 1))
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
                    ValidateParagraphStyle(paragraph.Style, errors);
                    ValidateRuns(paragraph.Runs, project, errors, ref runCount);
                    break;

                case ListBlock list:
                    if (list.StartIndex < 1)
                    {
                        errors.Add("An ordered list has an invalid start index.");
                    }
                    foreach (var item in list.Items)
                    {
                        if (!ids.Add(item.Id))
                        {
                            errors.Add("Duplicate list item identifier.");
                        }
                        ValidateParagraphStyle(item.Style, errors);
                        ValidateRuns(item.Runs, project, errors, ref runCount);
                    }
                    break;

                case HorizontalRuleBlock rule:
                    if (!IsFiniteBetween(rule.ThicknessPt, 0.1, 1_000) || !IsColor(rule.ColorHex))
                    {
                        errors.Add("A horizontal rule has invalid styling.");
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

                    if (depth >= MaxDefinitionDepth)
                    {
                        errors.Add($"Dictionary entries exceed the maximum nesting depth of {MaxDefinitionDepth}.");
                        break;
                    }
                    ValidateBlocks(definition.Blocks, project, errors, ids, dictionaryTerms, insideDefinition: true, depth + 1, ref blockCount, ref runCount);
                    break;
            }
        }
    }

    private static void ValidateRuns(IEnumerable<InlineRun> runs, MerdProject project, List<string> errors, ref int runCount)
    {
        foreach (var run in runs)
        {
            if (++runCount > MaxRuns)
            {
                errors.Add($"The document exceeds the limit of {MaxRuns} inline runs.");
                return;
            }
            if (run.Text.Length > MaxTextLength || run.MathLatex is { Length: > MaxTextLength })
            {
                errors.Add("An inline text or math run exceeds the text limit.");
            }
            if (run.MathLatex is not null && string.IsNullOrWhiteSpace(run.MathLatex))
            {
                errors.Add("An inline math formula cannot be empty.");
            }
            if (run.PluginContent is { } plugin)
            {
                ValidatePluginContent(plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data, plugin.AssetIds, plugin.Fallback, project, errors);
            }
            if (!IsColor(run.Style.ForegroundHex) ||
                (run.Style.HighlightHex is not null && !IsColor(run.Style.HighlightHex))
                || !IsFiniteBetween(run.Style.FontSizePt, 1, 512)
                || string.IsNullOrWhiteSpace(run.Style.FontFamily)
                || run.Style.FontFamily.Length > MaxTitleLength)
            {
                errors.Add("Invalid text styling.");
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
        else if (!TryGetPluginDataLength(data, out var dataLength))
        {
            errors.Add("Plug-in content contains invalid or excessively nested JSON data.");
        }
        else if (dataLength > MaxPluginDataBytes)
        {
            errors.Add($"Plug-in content exceeds the {MaxPluginDataBytes}-byte data limit.");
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

    private static void ValidatePluginStates(
        IEnumerable<PluginDocumentState>? states,
        MerdProject project,
        List<string> errors)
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
                || state.Data is null
                || state.AssetIds is null)
            {
                errors.Add("Plug-in document state has invalid metadata or data.");
                continue;
            }
            if (!identifiers.Add($"{state.PluginId}:{state.TypeId}"))
            {
                errors.Add($"Duplicate plug-in document state: {state.PluginId}:{state.TypeId}.");
            }
            if (!TryGetPluginDataLength(state.Data, out var dataLength))
            {
                errors.Add($"Plug-in document state '{state.PluginId}:{state.TypeId}' contains invalid JSON data.");
            }
            else if (dataLength > MaxPluginDataBytes)
            {
                errors.Add($"Plug-in document state '{state.PluginId}:{state.TypeId}' exceeds the data limit.");
            }
            if (state.AssetIds is not null)
            {
                if (state.AssetIds.Any(id => id == Guid.Empty)
                    || state.AssetIds.Distinct().Count() != state.AssetIds.Count)
                {
                    errors.Add($"Plug-in document state '{state.PluginId}:{state.TypeId}' has invalid asset references.");
                }
                foreach (var assetId in state.AssetIds.Where(id => id != Guid.Empty))
                {
                    if (!project.Assets.ContainsKey(assetId))
                    {
                        errors.Add($"Plug-in document state references a missing asset: {assetId}.");
                    }
                }
            }
        }
    }

    private static void ValidateParagraphStyle(MERD.Domain.Styling.ParagraphStyle style, List<string> errors)
    {
        if (!IsFiniteBetween(style.LineSpacing, 0.1, 100)
            || !IsFiniteBetween(style.SpaceBeforePt, 0, 10_000)
            || !IsFiniteBetween(style.SpaceAfterPt, 0, 10_000)
            || !IsFiniteBetween(style.FirstLineIndentMm, -10_000, 10_000)
            || !IsFiniteBetween(style.LeftIndentMm, 0, 10_000)
            || !IsFiniteBetween(style.RightIndentMm, 0, 10_000))
        {
            errors.Add("A paragraph has invalid spacing or indentation.");
        }
    }

    private static bool IsFiniteBetween(double value, double minimum, double maximum)
        => double.IsFinite(value) && value >= minimum && value <= maximum;

    private static bool TryGetPluginDataLength(System.Text.Json.Nodes.JsonObject data, out int length)
    {
        try
        {
            length = JsonSerializer.SerializeToUtf8Bytes(data, PluginDataJson).Length;
            return true;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            length = 0;
            return false;
        }
    }

    private static bool IsColor(string value) => ColorRegex().IsMatch(value);

    [GeneratedRegex("^#[0-9A-Fa-f]{8}$", RegexOptions.CultureInvariant)]
    private static partial Regex ColorRegex();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:-]{0,159}$", RegexOptions.CultureInvariant)]
    private static partial Regex PluginIdentifierRegex();
}
