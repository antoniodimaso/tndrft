using System.Collections.Immutable;
using System.Text.RegularExpressions;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;

namespace tndrft.Domain.Validation;

public static partial class DomainRules
{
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

    public static IReadOnlyList<string> Validate(DocumentProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var errors = new List<string>();
        var ids = new HashSet<Guid>();
        long nodeCount = 0;
        long blockCount = 0;
        long runCount = 0;

        if (project.Document is null)
        {
            errors.Add("The project has no document.");
            return errors;
        }

        var document = project.Document;
        ValidateIdentifier(document.Id, "document", ids, errors);
        ValidatePayload(document.ExtensionData, "document extension data", errors);

        if (string.IsNullOrWhiteSpace(document.Title)
            || document.Title.Length > MaxTitleLength)
        {
            errors.Add($"The document title must contain between 1 and {MaxTitleLength} characters.");
        }

        if (document.Settings is null)
        {
            errors.Add("The document has no settings.");
        }
        else if (!IsFiniteBetween(document.Settings.DefaultFontSizePt, 1, 512)
            || string.IsNullOrWhiteSpace(document.Settings.DefaultFontFamily)
            || document.Settings.DefaultFontFamily.Length > MaxTitleLength)
        {
            errors.Add("The default font settings are invalid.");
        }
        if (document.Settings is not null)
        {
            ValidatePayload(document.Settings.ExtensionData, "document settings extension data", errors);
        }

        var pageNodeIds = new HashSet<Guid>();
        var inlineAnnotations = new Dictionary<Guid, tndrft.Kernel.PluginInlineMark>();
        if (document.Nodes.IsDefault)
        {
            errors.Add("The document node collection is not initialized.");
        }
        else
        {
            var hierarchy = new Stack<(DocumentNode Node, int Depth)>();
            for (var index = document.Nodes.Length - 1; index >= 0; index--)
            {
                var node = document.Nodes[index];
                if (node is null)
                {
                    errors.Add("The document node collection contains a null entry.");
                    continue;
                }
                hierarchy.Push((node, 1));
            }

            var depthReported = false;
            while (hierarchy.TryPop(out var item))
            {
                var node = item.Node;
                if (item.Depth > MaxNodeDepth)
                {
                    if (!depthReported)
                    {
                        errors.Add($"The document hierarchy exceeds the maximum depth of {MaxNodeDepth}.");
                        depthReported = true;
                    }
                    continue;
                }
                if (++nodeCount > MaxNodes)
                {
                    errors.Add($"The document exceeds the limit of {MaxNodes} nodes.");
                    break;
                }

                ValidateIdentifier(node.Id, "node", ids, errors);
                ValidatePayload(node.ExtensionData, "node extension data", errors);
                if (!Enum.IsDefined(node.Kind)) errors.Add("A document node has an undefined node kind.");

                if (string.IsNullOrWhiteSpace(node.Title) || node.Title.Length > MaxTitleLength)
                {
                    errors.Add("Every node must have a valid title.");
                }

                if (node.IsPage)
                {
                    pageNodeIds.Add(node.Id);
                    if (node.Page is null)
                    {
                        errors.Add($"Page '{node.Title}' does not contain page data.");
                    }
                    if (!node.Children.IsDefaultOrEmpty)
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
                    ValidatePage(node.Page, project, errors, ids, inlineAnnotations, ref blockCount, ref runCount);
                }

                if (node.Children.IsDefault)
                {
                    errors.Add($"Node '{node.Title}' has an uninitialized child collection.");
                    continue;
                }
                for (var index = node.Children.Length - 1; index >= 0; index--)
                {
                    var child = node.Children[index];
                    if (child is null)
                    {
                        errors.Add($"Node '{node.Title}' contains a null child.");
                        continue;
                    }
                    hierarchy.Push((child, item.Depth + 1));
                }
            }
        }

        if (pageNodeIds.Count == 0)
        {
            errors.Add("The document must contain at least one page.");
        }
        if (document.LastActivePageNodeId is Guid activePageId
            && (activePageId == Guid.Empty || !pageNodeIds.Contains(activePageId)))
        {
            errors.Add("The last active page identifier does not reference a page in the document.");
        }

        ValidatePluginStates(document.PluginStates, project, errors);
        ValidateQuarantine(document.PluginQuarantine, project, errors, ids);

        if (project.Assets is null)
        {
            errors.Add("The project asset collection is not initialized.");
            return errors;
        }
        if (project.Assets.Count > MaxAssets)
        {
            errors.Add($"The project exceeds the limit of {MaxAssets} assets.");
        }
        long totalAssetBytes = 0;
        foreach (var (assetKey, asset) in project.Assets)
        {
            if (asset is null)
            {
                errors.Add("The project asset collection contains a null asset.");
                continue;
            }
            if (asset.Length > long.MaxValue - totalAssetBytes)
            {
                errors.Add("The cumulative project asset length overflowed the supported range.");
                totalAssetBytes = long.MaxValue;
            }
            else
            {
                totalAssetBytes += asset.Length;
            }
            ValidateIdentifier(asset.Id, "asset", ids, errors);
            if (asset.Id == Guid.Empty || asset.Id != assetKey || string.IsNullOrWhiteSpace(asset.FileName)
                || asset.FileName.Length > 260 || Path.GetFileName(asset.FileName) != asset.FileName
                || string.IsNullOrWhiteSpace(asset.MediaType) || asset.MediaType.Length > 255)
            {
                errors.Add("The project contains an asset with invalid metadata.");
            }
            if (asset.Length > MaxAssetBytes)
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
        DocumentProject project,
        List<string> errors,
        HashSet<Guid> ids,
        Dictionary<Guid, tndrft.Kernel.PluginInlineMark> inlineAnnotations,
        ref long blockCount,
        ref long runCount)
    {
        ValidateIdentifier(page.Id, "page", ids, errors);
        ValidatePayload(page.ExtensionData, "page extension data", errors);
        if (page.Settings is null)
        {
            errors.Add("A page has no settings.");
        }
        else
        {
            ValidatePayload(page.Settings.ExtensionData, "page settings extension data", errors);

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
        }

        if (page.Blocks.IsDefault)
        {
            errors.Add("A page has an uninitialized block collection.");
            return;
        }
        ValidateBlocks(page.Blocks, project, errors, ids, inlineAnnotations, ref blockCount, ref runCount);
    }

    private static void ValidateBlocks(
        IEnumerable<DocumentBlock> blocks,
        DocumentProject project,
        List<string> errors,
        HashSet<Guid> ids,
        Dictionary<Guid, tndrft.Kernel.PluginInlineMark> inlineAnnotations,
        ref long blockCount,
        ref long runCount)
    {
        foreach (var block in blocks)
        {
            if (block is null)
            {
                errors.Add("A block collection contains a null block.");
                continue;
            }
            if (++blockCount > MaxBlocks)
            {
                errors.Add($"The document exceeds the limit of {MaxBlocks} blocks.");
                return;
            }
            ValidateIdentifier(block.Id, "block", ids, errors);
            if (!Enum.IsDefined(block.Kind)) errors.Add("A block has an undefined block kind.");

            switch (block)
            {
                case PluginBlock plugin:
                    ValidatePluginContent(
                        plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data,
                        plugin.AssetIds, plugin.RecoveryRepresentation, plugin.ExtensionData, project, errors);
                    break;

                case ParagraphBlock paragraph:
                    if (!Enum.IsDefined(paragraph.Role)) errors.Add("A paragraph has an undefined paragraph role.");
                    ValidateParagraphStyle(paragraph.Style, errors);
                    if (paragraph.Runs.IsDefault)
                    {
                        errors.Add("A paragraph has an uninitialized inline run collection.");
                    }
                    else
                    {
                        ValidateRuns(paragraph.Runs, project, errors, ids, inlineAnnotations, ref runCount);
                    }
                    break;

                case ListBlock list:
                    if (list.StartIndex < 1)
                    {
                        errors.Add("An ordered list has an invalid start index.");
                    }
                    if (list.Items.IsDefault)
                    {
                        errors.Add("A list has an uninitialized item collection.");
                        break;
                    }
                    foreach (var item in list.Items)
                    {
                        if (item is null)
                        {
                            errors.Add("A list contains a null item.");
                            continue;
                        }
                        ValidateIdentifier(item.Id, "list item", ids, errors);
                        ValidateParagraphStyle(item.Style, errors);
                        if (item.Runs.IsDefault)
                        {
                            errors.Add("A list item has an uninitialized inline run collection.");
                        }
                        else
                        {
                            ValidateRuns(item.Runs, project, errors, ids, inlineAnnotations, ref runCount);
                        }
                    }
                    break;

                case HorizontalRuleBlock rule:
                    if (!IsFiniteBetween(rule.ThicknessPt, 0.1, 1_000) || !IsColor(rule.ColorHex))
                    {
                        errors.Add("A horizontal rule has invalid styling.");
                    }
                    break;

                default:
                    errors.Add($"Unsupported block type '{block.GetType().FullName}'.");
                    break;
            }
        }
    }

    private static void ValidateRuns(
        IEnumerable<InlineRun> runs,
        DocumentProject project,
        List<string> errors,
        HashSet<Guid> ids,
        Dictionary<Guid, tndrft.Kernel.PluginInlineMark> annotations,
        ref long runCount)
    {
        foreach (var run in runs)
        {
            if (run is null)
            {
                errors.Add("An inline run collection contains a null entry.");
                continue;
            }
            if (++runCount > MaxRuns)
            {
                errors.Add($"The document exceeds the limit of {MaxRuns} inline runs.");
                return;
            }
            ValidateIdentifier(run.Id, "inline run", ids, errors);
            if (run.Text is null || run.Text.Length > MaxTextLength)
            {
                errors.Add("An inline text or math run exceeds the text limit.");
            }
            if (run.PluginContent is { } plugin)
            {
                ValidatePluginContent(
                    plugin.PluginId, plugin.TypeId, plugin.SchemaVersion, plugin.Data,
                        plugin.AssetIds, plugin.RecoveryRepresentation, plugin.ExtensionData, project, errors);
            }
            foreach (var mark in run.Marks.IsDefault ? [] : run.Marks)
            {
                if (mark is null)
                {
                    errors.Add("An inline annotation collection contains a null entry.");
                    continue;
                }
                if (!annotations.TryGetValue(mark.Id, out var existing))
                {
                    ValidateIdentifier(mark.Id, "inline annotation", ids, errors);
                    annotations[mark.Id] = mark;
                }
                else if (!existing.Equals(mark))
                {
                    errors.Add($"Inline annotation '{mark.Id}' is reused with conflicting data.");
                }
                ValidatePluginContent(
                    mark.PluginId, mark.TypeId, mark.SchemaVersion, mark.Payload,
                    [], null, null, project, errors);
            }
            if (run.Style is null)
            {
                errors.Add("An inline run has no text style.");
            }
            else if (!IsColor(run.Style.ForegroundHex) ||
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
        PluginPayload? data,
        ImmutableArray<Guid> assetIds,
        PluginRecoveryRepresentation? recoveryRepresentation,
        PluginPayload? extensionData,
        DocumentProject project,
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
            errors.Add("Plug-in content has no data payload.");
        }
        else if (data.Length > MaxPluginDataBytes)
        {
            errors.Add($"Plug-in content exceeds the {MaxPluginDataBytes}-byte data limit.");
        }
        ValidatePayload(extensionData, "plug-in content extension data", errors);
        if (recoveryRepresentation is not null
            && (string.IsNullOrWhiteSpace(recoveryRepresentation.Label) || recoveryRepresentation.Label.Length > MaxTitleLength
                || recoveryRepresentation.PlainText is { Length: > MaxTextLength }))
        {
            errors.Add("Plug-in content has an invalid recovery representation.");
        }
        if (recoveryRepresentation is not null)
        {
            ValidatePayload(recoveryRepresentation.ExtensionData, "plug-in recovery extension data", errors);
            if (recoveryRepresentation.PreviewAssetId == Guid.Empty)
            {
                errors.Add("Plug-in content has an invalid recovery preview asset reference.");
            }
        }
        if (assetIds.IsDefault
            || assetIds.Any(id => id == Guid.Empty)
            || assetIds.Distinct().Count() != assetIds.Length)
        {
            errors.Add($"Plug-in content '{pluginId}:{typeId}' has invalid asset references.");
        }
        IEnumerable<Guid> references = assetIds.IsDefault ? Array.Empty<Guid>() : assetIds;
        foreach (var assetId in references.Append(recoveryRepresentation?.PreviewAssetId ?? Guid.Empty).Where(id => id != Guid.Empty))
        {
            if (project.Assets is null || !project.Assets.ContainsKey(assetId))
            {
                errors.Add($"Plug-in content references a missing asset: {assetId}.");
            }
        }
    }

    private static void ValidatePluginStates(
        ImmutableArray<PluginDocumentState> states,
        DocumentProject project,
        List<string> errors)
    {
        if (states.IsDefault)
        {
            errors.Add("The document plug-in state collection is not initialized.");
            return;
        }

        var identifiers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var state in states)
        {
            if (state is null)
            {
                errors.Add("The plug-in state collection contains a null entry.");
                continue;
            }
            if (!PluginIdentifierRegex().IsMatch(state.PluginId ?? string.Empty)
                || !PluginIdentifierRegex().IsMatch(state.TypeId ?? string.Empty)
                || state.SchemaVersion < 1
                || state.Data is null)
            {
                errors.Add("Plug-in document state has invalid metadata or data.");
            }
            if (!identifiers.Add($"{state.PluginId}:{state.TypeId}"))
            {
                errors.Add($"Duplicate plug-in document state: {state.PluginId}:{state.TypeId}.");
            }
            if (state.Data is { Length: > MaxPluginDataBytes })
            {
                errors.Add($"Plug-in document state '{state.PluginId}:{state.TypeId}' exceeds the data limit.");
            }
            ValidatePayload(state.ExtensionData, "plug-in document state extension data", errors);
            if (state.AssetIds.IsDefault)
            {
                errors.Add($"Plug-in document state '{state.PluginId}:{state.TypeId}' has an uninitialized asset reference collection.");
            }
            else
            {
                if (state.AssetIds.Any(id => id == Guid.Empty)
                    || state.AssetIds.Distinct().Count() != state.AssetIds.Length)
                {
                    errors.Add($"Plug-in document state '{state.PluginId}:{state.TypeId}' has invalid asset references.");
                }
                foreach (var assetId in state.AssetIds.Where(id => id != Guid.Empty))
                {
                    if (project.Assets is null || !project.Assets.ContainsKey(assetId))
                    {
                        errors.Add($"Plug-in document state references a missing asset: {assetId}.");
                    }
                }
            }
        }
    }

    private static void ValidateQuarantine(
        ImmutableArray<PluginQuarantineEntry> entries,
        DocumentProject project,
        List<string> errors,
        HashSet<Guid> ids)
    {
        if (entries.IsDefault)
        {
            errors.Add("The document plug-in quarantine collection is not initialized.");
            return;
        }

        foreach (var entry in entries)
        {
            if (entry is null)
            {
                errors.Add("The plug-in quarantine collection contains a null entry.");
                continue;
            }
            ValidateIdentifier(entry.Id, "quarantine", ids, errors);
            if (!Enum.IsDefined(entry.Scope)
                || entry.Scope == PluginQuarantineScope.DocumentState && entry.ContentId is not null
                || (entry.Scope is PluginQuarantineScope.Block or PluginQuarantineScope.Inline
                    && (entry.ContentId is null || entry.ContentId == Guid.Empty))
                || !PluginIdentifierRegex().IsMatch(entry.PluginId ?? string.Empty)
                || !PluginIdentifierRegex().IsMatch(entry.TypeId ?? string.Empty)
                || entry.SchemaVersion < 1
                || string.IsNullOrWhiteSpace(entry.Reason)
                || entry.Reason.Length > 4_096
                || entry.Data is null)
            {
                errors.Add("A plug-in quarantine entry has invalid quarantine metadata.");
            }
            else if (entry.Data.Length > MaxPluginDataBytes)
            {
                errors.Add($"Plug-in quarantine entry '{entry.PluginId}:{entry.TypeId}' exceeds the data limit.");
            }
            if (entry.AssetIds.IsDefault
                || entry.AssetIds.Any(id => id == Guid.Empty)
                || entry.AssetIds.Distinct().Count() != entry.AssetIds.Length)
            {
                errors.Add($"Plug-in quarantine entry '{entry.PluginId}:{entry.TypeId}' has invalid asset references.");
            }
            else
            {
                foreach (var assetId in entry.AssetIds)
                {
                    if (project.Assets is null || !project.Assets.ContainsKey(assetId))
                        errors.Add($"Plug-in quarantine entry references a missing asset: {assetId}.");
                }
            }
            ValidatePayload(entry.ExtensionData, "plug-in quarantine extension data", errors);
            if (entry.RecoveryRepresentation is not null)
            {
                if (string.IsNullOrWhiteSpace(entry.RecoveryRepresentation.Label)
                    || entry.RecoveryRepresentation.Label.Length > MaxTitleLength
                    || entry.RecoveryRepresentation.PlainText is { Length: > MaxTextLength }
                    || entry.RecoveryRepresentation.PreviewAssetId == Guid.Empty)
                {
                    errors.Add("A plug-in quarantine entry has an invalid recovery representation.");
                }
                ValidatePayload(entry.RecoveryRepresentation.ExtensionData, "plug-in quarantine recovery extension data", errors);
                if (entry.RecoveryRepresentation.PreviewAssetId is { } previewId
                    && (project.Assets is null || !project.Assets.ContainsKey(previewId)))
                {
                    errors.Add($"Plug-in quarantine recovery references a missing asset: {previewId}.");
                }
            }
        }
    }

    private static void ValidateParagraphStyle(tndrft.Domain.Styling.ParagraphStyle? style, List<string> errors)
    {
        if (style is null)
        {
            errors.Add("A paragraph has no style.");
            return;
        }
        if (!Enum.IsDefined(style.Alignment))
        {
            errors.Add("A paragraph has an undefined alignment.");
        }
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

    private static void ValidateIdentifier(
        Guid id,
        string kind,
        HashSet<Guid> identifiers,
        List<string> errors)
    {
        if (id == Guid.Empty)
        {
            errors.Add($"A {kind} identifier cannot be empty.");
        }
        else if (!identifiers.Add(id))
        {
            errors.Add($"Duplicate {kind} identifier.");
        }
    }

    private static void ValidatePayload(PluginPayload? payload, string name, List<string> errors)
    {
        if (payload is { Length: > MaxPluginDataBytes })
        {
            errors.Add($"{name} exceeds the {MaxPluginDataBytes}-byte data limit.");
        }
    }

    private static bool IsFiniteBetween(double value, double minimum, double maximum)
        => double.IsFinite(value) && value >= minimum && value <= maximum;

    private static bool IsColor(string? value) => value is not null && ColorRegex().IsMatch(value);

    [GeneratedRegex("^#[0-9A-Fa-f]{8}$", RegexOptions.CultureInvariant)]
    private static partial Regex ColorRegex();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._:-]{0,159}$", RegexOptions.CultureInvariant)]
    private static partial Regex PluginIdentifierRegex();
}
