using System.Collections.Immutable;
using System.Text.Json.Nodes;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Plugin.SDK;

namespace MERD.Infrastructure.Storage;

internal static class MerdDocumentMigrator
{
    public static MerdDocument Migrate(MerdDocument document, int sourceVersion)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (sourceVersion is < 1 or > MerdDocument.CurrentFormatVersion)
            throw new InvalidDataException($"Unsupported MERD format version {sourceVersion}.");

        for (var version = sourceVersion; version < MerdDocument.CurrentFormatVersion; version++)
        {
            document = version switch
            {
                1 or 2 or 3 => Normalize(document),
                4 => MigrateFrom4To5(document),
                5 => SanitizeLecternState(document),
                6 => AddDeclaredLegacyAssetReferences(document),
                7 => Normalize(document),
                8 => document,
                _ => throw new InvalidDataException($"Missing migration from MERD format version {version}.")
            };
        }
        return Normalize(document) with { FormatVersion = MerdDocument.CurrentFormatVersion };
    }

    private static MerdDocument MigrateFrom4To5(MerdDocument document)
    {
        if (document.ExtensionData is null) return document;
        var extension = document.ExtensionData.ToJsonObject();
        if (extension.Remove("lectern", out var legacyLectern) && legacyLectern is JsonObject data)
        {
            var states = document.PluginStates.Add(new PluginDocumentState
            {
                PluginId = "antoniodim.merd.lectern",
                TypeId = "state",
                SchemaVersion = 1,
                Data = data
            });
            return document with { PluginStates = states, ExtensionData = PayloadOrNull(extension) };
        }
        return document;
    }

    private static MerdDocument SanitizeLecternState(MerdDocument document)
        => document with
        {
            PluginStates = document.PluginStates.Select(state =>
            {
                if (!string.Equals(state.PluginId, "antoniodim.merd.lectern", StringComparison.Ordinal)
                    || !string.Equals(state.TypeId, "state", StringComparison.Ordinal)) return state;
                var data = state.Data.ToJsonObject();
                data.Remove("pdfPath");
                return state with { Data = data, SchemaVersion = Math.Max(2, state.SchemaVersion) };
            }).ToImmutableArray()
        };

    private static MerdDocument AddDeclaredLegacyAssetReferences(MerdDocument document)
        => document with
        {
            PluginStates = document.PluginStates.Select(state =>
            {
                var ids = state.AssetIds;
                if (state.Data["pdfAssetId"]?.GetValue<string>() is { } text
                    && Guid.TryParse(text, out var id) && id != Guid.Empty && !ids.Contains(id))
                    ids = ids.Add(id);
                return state with { AssetIds = ids };
            }).ToImmutableArray()
        };

    private static MerdDocument Normalize(MerdDocument document)
        => SanitizeLecternState(document with
        {
            PluginStates = document.PluginStates
                .Select(state => state with
                {
                    SchemaVersion = Math.Max(1, state.SchemaVersion),
                    AssetIds = state.AssetIds.Where(id => id != Guid.Empty).Distinct().Order().ToImmutableArray()
                })
                .OrderBy(state => state.PluginId, StringComparer.Ordinal)
                .ThenBy(state => state.TypeId, StringComparer.Ordinal)
                .ToImmutableArray(),
            Nodes = document.Nodes.Select(NormalizeNode).ToImmutableArray()
        });

    private static DocumentNode NormalizeNode(DocumentNode node)
        => node with
        {
            Children = node.Children.Select(NormalizeNode).ToImmutableArray(),
            Page = node.Page is null ? null : NormalizePage(node.Page)
        };

    private static PageContent NormalizePage(PageContent page)
    {
        var blocks = page.Blocks.Select(NormalizeBlock).ToImmutableArray();
        if (blocks.Length == 0) blocks = [ParagraphBlock.FromText(string.Empty)];
        return page with { Blocks = blocks };
    }

    private static DocumentBlock NormalizeBlock(DocumentBlock block) => block switch
    {
        ParagraphBlock paragraph => paragraph with
        {
            Runs = NormalizeRuns(paragraph.Runs)
        },
        ListBlock list => list with
        {
            Items = list.Items.Select(item => item with
            {
                Id = item.Id == Guid.Empty ? Guid.NewGuid() : item.Id,
                Runs = NormalizeRuns(item.Runs)
            }).ToImmutableArray()
        },
        PluginBlock plugin => plugin with
        {
            SchemaVersion = Math.Max(1, plugin.SchemaVersion),
            AssetIds = plugin.AssetIds.Where(id => id != Guid.Empty).Distinct().ToImmutableArray()
        },
        _ => block
    };

    private static ImmutableArray<InlineRun> NormalizeRuns(ImmutableArray<InlineRun> runs)
    {
        if (runs.Length == 0) return [new InlineRun()];
        return runs.Select(run => run.PluginContent is null ? run : run with
        {
            PluginContent = run.PluginContent with
            {
                SchemaVersion = Math.Max(1, run.PluginContent.SchemaVersion),
                AssetIds = run.PluginContent.AssetIds.Where(id => id != Guid.Empty).Distinct().ToImmutableArray()
            }
        }).ToImmutableArray();
    }

    private static PluginPayload? PayloadOrNull(JsonObject value)
        => value.Count == 0 ? null : value;
}
