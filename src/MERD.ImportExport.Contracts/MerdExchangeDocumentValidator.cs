using System.Collections.Immutable;

namespace MERD.ImportExport.Contracts;

/// <summary>Validates exchange documents before the host converts them into a MERD project.</summary>
public static class MerdExchangeDocumentValidator
{
    public static void EnsureValid(
        MerdExchangeDocument document,
        MerdFormatLimits? limits = null)
    {
        var errors = Validate(document, limits);
        if (errors.Count != 0)
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
    }

    public static IReadOnlyList<string> Validate(
        MerdExchangeDocument? document,
        MerdFormatLimits? limits = null)
    {
        limits ??= new MerdFormatLimits();
        var errors = new List<string>();
        if (document is null)
        {
            errors.Add("The exchange document is null.");
            return errors;
        }
        if (document.SchemaVersion != MerdExchangeSchema.CurrentVersion)
            errors.Add($"Unsupported exchange schema {document.SchemaVersion}; expected {MerdExchangeSchema.CurrentVersion}.");
        if (string.IsNullOrWhiteSpace(document.Title) || document.Title.Length > 240)
            errors.Add("The exchange document title is invalid.");

        var assets = document.Assets.IsDefault ? [] : document.Assets;
        var assetIds = new HashSet<Guid>();
        long assetBytes = 0;
        foreach (var asset in assets)
        {
            if (asset is null || asset.Id == Guid.Empty || !assetIds.Add(asset.Id))
            {
                errors.Add("The exchange document contains a duplicate or invalid asset.");
                continue;
            }
            if (string.IsNullOrWhiteSpace(asset.FileName)
                || asset.FileName.Length > 260
                || Path.GetFileName(asset.FileName) != asset.FileName
                || string.IsNullOrWhiteSpace(asset.MediaType)
                || asset.Length < 0
                || asset.Length > limits.MaximumInputBytes)
            {
                errors.Add($"Exchange asset '{asset.FileName}' has invalid metadata or exceeds the asset limit.");
            }
            if (asset.Length <= long.MaxValue - assetBytes) assetBytes += asset.Length;
            else errors.Add("The exchange asset length overflowed the supported range.");
            if (asset.Content is not null && asset.Content.CanSeek && asset.Content.Length != asset.Length)
                errors.Add($"Exchange asset '{asset.FileName}' has inconsistent content length.");
        }

        var referencedAssets = new HashSet<Guid>();
        var nodeIds = new HashSet<Guid>();
        var nodes = document.Nodes.IsDefault ? [] : document.Nodes;
        var nodeCount = 0;
        var blockCount = 0;
        var stack = new Stack<(MerdExchangeNode Node, int Depth)>();
        for (var index = nodes.Length - 1; index >= 0; index--) stack.Push((nodes[index], 1));
        while (stack.TryPop(out var item))
        {
            var node = item.Node;
            if (++nodeCount > limits.MaximumNodes)
            {
                errors.Add($"The exchange document exceeds the limit of {limits.MaximumNodes} nodes.");
                break;
            }
            if (node is null || node.Id == Guid.Empty || !nodeIds.Add(node.Id))
            {
                errors.Add("The exchange document contains a duplicate or invalid node.");
                continue;
            }
            if (string.IsNullOrWhiteSpace(node.Title) || node.Title.Length > 240)
                errors.Add("An exchange node has an invalid title.");
            var children = node.Children.IsDefault ? [] : node.Children;
            if (node.Kind == MerdExchangeNodeKind.Page)
            {
                if (node.Page is null || children.Length != 0)
                    errors.Add($"Exchange page '{node.Title}' has invalid hierarchy data.");
                if (node.Page is not null)
                {
                    var blocks = node.Page.Blocks.IsDefault ? [] : node.Page.Blocks;
                    foreach (var block in blocks)
                    {
                        if (++blockCount > limits.MaximumBlocks)
                        {
                            errors.Add($"The exchange document exceeds the limit of {limits.MaximumBlocks} blocks.");
                            break;
                        }
                        ValidateBlock(block, limits, errors, referencedAssets);
                    }
                }
            }
            else if (node.Kind == MerdExchangeNodeKind.Section)
            {
                if (node.Page is not null)
                    errors.Add($"Exchange section '{node.Title}' cannot contain page data.");
                for (var index = children.Length - 1; index >= 0; index--)
                    stack.Push((children[index], item.Depth + 1));
            }
            else
            {
                errors.Add("The exchange document contains an undefined node kind.");
            }
        }

        foreach (var state in document.PluginStates.IsDefault ? [] : document.PluginStates)
        {
            ValidatePlugin(state?.PluginId, state?.TypeId, state?.SchemaVersion, state?.Payload,
                state?.AssetIds, limits, errors, referencedAssets, "state");
        }
        foreach (var assetId in referencedAssets)
        {
            if (!assetIds.Contains(assetId)) errors.Add($"Exchange content references missing asset '{assetId}'.");
        }
        return errors;
    }

    private static void ValidateBlock(
        MerdExchangeBlock block,
        MerdFormatLimits limits,
        List<string> errors,
        HashSet<Guid> referencedAssets)
    {
        if (block is null || block.Id == Guid.Empty)
        {
            errors.Add("The exchange document contains an invalid block.");
            return;
        }
        switch (block.Kind)
        {
            case MerdExchangeBlockKind.Paragraph:
                if (block.Paragraph is null) errors.Add("A paragraph block has no paragraph data.");
                else ValidateParagraph(block.Paragraph, limits, errors, referencedAssets);
                break;
            case MerdExchangeBlockKind.Plugin:
                if (block.PluginContent is null) errors.Add("A plugin block has no plugin content.");
                else ValidatePlugin(block.PluginContent.PluginId, block.PluginContent.TypeId,
                    block.PluginContent.SchemaVersion, block.PluginContent.Payload,
                    block.PluginContent.AssetIds, limits, errors, referencedAssets, "block");
                if (block.PluginContent?.Fallback is { } fallback)
                    ValidateFallback(fallback, errors, referencedAssets);
                break;
            case MerdExchangeBlockKind.List:
                if (block.List is null) errors.Add("A list block has no list data.");
                else
                {
                    if (block.List.StartIndex < 1) errors.Add("A list has an invalid start index.");
                    foreach (var item in block.List.Items.IsDefault ? [] : block.List.Items)
                    {
                        if (item is null || item.Id == Guid.Empty)
                        {
                            errors.Add("A list contains an invalid item.");
                            continue;
                        }
                        ValidateRuns(item.Runs, limits, errors, referencedAssets);
                    }
                }
                break;
            case MerdExchangeBlockKind.HorizontalRule:
            case MerdExchangeBlockKind.Fallback:
                break;
            default:
                errors.Add("The exchange document contains an undefined block kind.");
                break;
        }
    }

    private static void ValidateParagraph(
        MerdExchangeParagraph paragraph,
        MerdFormatLimits limits,
        List<string> errors,
        HashSet<Guid> referencedAssets)
    {
        ValidateRuns(paragraph.Runs, limits, errors, referencedAssets);
    }

    private static void ValidateRuns(
        ImmutableArray<MerdExchangeInlineRun> runs,
        MerdFormatLimits limits,
        List<string> errors,
        HashSet<Guid> referencedAssets)
    {
        foreach (var run in runs.IsDefault ? [] : runs)
        {
            if (run is null || run.Id == Guid.Empty)
            {
                errors.Add("A paragraph contains an invalid inline run.");
                continue;
            }
            if (run.Text.Length > 1_000_000)
                errors.Add("An inline run exceeds the text limit.");
            if (run.PluginContent is { } content)
            {
                ValidatePlugin(content.PluginId, content.TypeId, content.SchemaVersion, content.Payload,
                    content.AssetIds, limits, errors, referencedAssets, "inline content");
                if (content.Fallback is { } fallback)
                    ValidateFallback(fallback, errors, referencedAssets);
            }
            foreach (var mark in run.Marks.IsDefault ? [] : run.Marks)
            {
                ValidatePlugin(mark?.PluginId, mark?.TypeId, mark?.SchemaVersion, mark?.Payload,
                    [], limits, errors, referencedAssets, "inline mark");
                if (mark is null || mark.Id == Guid.Empty)
                    errors.Add("A paragraph contains an inline annotation with an invalid identifier.");
            }
        }
    }

    private static bool ValidatePlugin(
        string? pluginId,
        string? typeId,
        int? schemaVersion,
        MERD.Kernel.PluginPayload? payload,
        ImmutableArray<Guid>? assetIds,
        MerdFormatLimits limits,
        List<string> errors,
        HashSet<Guid> referencedAssets,
        string kind)
    {
        if (!IsIdentifier(pluginId) || !IsIdentifier(typeId) || schemaVersion is null or < 1 || payload is null)
        {
            errors.Add($"The exchange {kind} has invalid plugin identity or payload.");
            return false;
        }
        if (payload.Length > limits.MaximumPluginPayloadBytes)
            errors.Add($"The exchange {kind} payload exceeds the plugin payload limit.");
        foreach (var assetId in assetIds.GetValueOrDefault())
        {
            if (assetId == Guid.Empty) errors.Add($"The exchange {kind} references an empty asset identifier.");
            else referencedAssets.Add(assetId);
        }
        return true;
    }

    private static void ValidateFallback(
        MerdExchangeFallback fallback,
        List<string> errors,
        HashSet<Guid> referencedAssets)
    {
        if (string.IsNullOrWhiteSpace(fallback.Label) || fallback.Label.Length > 240)
            errors.Add("An exchange fallback has an invalid label.");
        if (fallback.PlainText?.Length > 1_000_000)
            errors.Add("An exchange fallback exceeds the text limit.");
        if (fallback.PreviewAssetId is Guid assetId)
        {
            if (assetId == Guid.Empty) errors.Add("An exchange fallback references an empty asset identifier.");
            else referencedAssets.Add(assetId);
        }
    }

    private static bool IsIdentifier(string? value)
        => value is { Length: > 0 and <= 200 }
           && value.All(character => char.IsAsciiLetterOrDigit(character)
               || character is '.' or '-' or '_' or ':');
}
