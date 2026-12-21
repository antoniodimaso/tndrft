using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using tndrft.Domain;
using tndrft.Domain.Documents;

namespace tndrft.Application.Results;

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
        Changes = new([], [], [], _assetIds.ToImmutableHashSet(),
            ImmutableHashSet.Create(StringComparer.Ordinal, $"{pluginId}:{typeId}"));
    }

    public UpsertPluginDocumentStateCommand(
        string pluginId, string typeId, int schemaVersion, JsonObject data,
        IReadOnlyCollection<Guid>? assetIds = null)
        : this(pluginId, typeId, schemaVersion,
            PluginPayload.FromUtf8(JsonSerializer.SerializeToUtf8Bytes(data)), assetIds) { }

    public DocumentChangeSet Changes { get; }

    public DocumentCommandResult<bool> Execute(DocumentProject project)
    {
        if (string.IsNullOrWhiteSpace(_pluginId) || string.IsNullOrWhiteSpace(_typeId) || _schemaVersion < 1)
            return DocumentCommandResult.Failure<bool>(project, "The plug-in state identity is invalid.");

        var replacement = PluginDocumentState.Create(
            _pluginId, _typeId, _schemaVersion, _data, _assetIds);
        var states = project.Document.PluginStates
            .Where(state => !string.Equals(state.PluginId, _pluginId, StringComparison.Ordinal)
                || !string.Equals(state.TypeId, _typeId, StringComparison.Ordinal))
            .Append(replacement)
            .OrderBy(state => state.PluginId, StringComparer.Ordinal)
            .ThenBy(state => state.TypeId, StringComparer.Ordinal)
            .ToImmutableArray();
        var updated = project.WithDocument(project.Document.WithPluginStates(states));
        return DocumentCommandResult.Success(updated, true);
    }
}

public sealed class RemoveUnreferencedAssetCommand(Guid assetId) : IDocumentCommand<bool>
{
    public DocumentChangeSet Changes => DocumentChangeSet.ForAsset(assetId);
    public DocumentCommandResult<bool> Execute(DocumentProject project)
    {
        if (DocumentAssetReferences.Collect(project.Document).Contains(assetId))
            return DocumentCommandResult.Failure<bool>(project, "The asset is still referenced by the document.");
        if (!project.Assets.ContainsKey(assetId))
            return DocumentCommandResult.Failure<bool>(project, "The asset no longer exists.");
        return DocumentCommandResult.Success(project.RemoveAsset(assetId), true);
    }
}
