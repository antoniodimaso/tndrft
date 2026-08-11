using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain;
using MERD.Domain.Documents;
using MERD.Plugin.SDK;

namespace MERD.Application.Results;

public sealed class UpsertPluginDocumentStateCommand : IDocumentCommand<bool>
{
    private readonly string _pluginId;
    private readonly string _typeId;
    private readonly int _schemaVersion;
    private readonly PluginPayload _data;
    private readonly ImmutableArray<Guid> _assetIds;

    public UpsertPluginDocumentStateCommand(
        string pluginId, string typeId, int schemaVersion, PluginPayload data,
        IReadOnlyCollection<Guid>? assetIds = null)
    {
        _pluginId = pluginId;
        _typeId = typeId;
        _schemaVersion = schemaVersion;
        _data = data;
        _assetIds = assetIds?.Where(id => id != Guid.Empty).Distinct().ToImmutableArray() ?? [];
        Changes = new(new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(),
            _assetIds.ToHashSet(), new HashSet<string>(StringComparer.Ordinal) { $"{pluginId}:{typeId}" });
    }

    public UpsertPluginDocumentStateCommand(
        string pluginId, string typeId, int schemaVersion, JsonObject data,
        IReadOnlyCollection<Guid>? assetIds = null)
        : this(pluginId, typeId, schemaVersion,
            PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(data)), assetIds) { }

    public DocumentChangeSet Changes { get; }

    public DocumentCommandResult<bool> Execute(MerdProject project)
    {
        if (string.IsNullOrWhiteSpace(_pluginId) || string.IsNullOrWhiteSpace(_typeId) || _schemaVersion < 1)
            return DocumentCommandResult<bool>.Failure(project, "The plug-in state identity is invalid.");

        var replacement = new PluginDocumentState
        {
            PluginId = _pluginId,
            TypeId = _typeId,
            SchemaVersion = _schemaVersion,
            Data = _data,
            AssetIds = _assetIds
        };
        var states = project.Document.PluginStates
            .Where(state => !string.Equals(state.PluginId, _pluginId, StringComparison.Ordinal)
                || !string.Equals(state.TypeId, _typeId, StringComparison.Ordinal))
            .Append(replacement)
            .OrderBy(state => state.PluginId, StringComparer.Ordinal)
            .ThenBy(state => state.TypeId, StringComparer.Ordinal)
            .ToImmutableArray();
        var updated = project with { Document = project.Document with { PluginStates = states } };
        return DocumentCommandResult<bool>.Success(updated, true);
    }
}

public sealed class RemoveUnreferencedAssetCommand(Guid assetId) : IDocumentCommand<bool>
{
    public DocumentChangeSet Changes => DocumentChangeSet.ForAsset(assetId);
    public DocumentCommandResult<bool> Execute(MerdProject project)
    {
        if (DocumentAssetReferences.Collect(project.Document).Contains(assetId))
            return DocumentCommandResult<bool>.Failure(project, "The asset is still referenced by the document.");
        if (!project.Assets.ContainsKey(assetId))
            return DocumentCommandResult<bool>.Failure(project, "The asset no longer exists.");
        return DocumentCommandResult<bool>.Success(project with { Assets = project.Assets.Remove(assetId) }, true);
    }
}
