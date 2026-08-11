using System.Text.Json.Nodes;
using MERD.Domain;
using MERD.Domain.Documents;

namespace MERD.Application.Results;

public sealed class UpsertPluginDocumentStateCommand(
    string pluginId,
    string typeId,
    int schemaVersion,
    JsonObject data,
    IReadOnlyCollection<Guid>? assetIds = null) : IDocumentCommand<bool>
{
    public DocumentChangeSet Changes { get; } = new(
        new HashSet<Guid>(),
        new HashSet<Guid>(),
        new HashSet<Guid>(),
        assetIds?.ToHashSet() ?? new HashSet<Guid>(),
        new HashSet<string>(StringComparer.Ordinal) { $"{pluginId}:{typeId}" });

    public OperationResult<bool> Execute(MerdProject project)
    {
        if (string.IsNullOrWhiteSpace(pluginId) || string.IsNullOrWhiteSpace(typeId) || schemaVersion < 1)
            return OperationResult.Failure<bool>("The plug-in state identity is invalid.");
        var stored = project.Document.PluginStates.FirstOrDefault(state =>
            string.Equals(state.PluginId, pluginId, StringComparison.Ordinal)
            && string.Equals(state.TypeId, typeId, StringComparison.Ordinal));
        if (stored is null)
        {
            stored = new PluginDocumentState { PluginId = pluginId, TypeId = typeId };
            project.Document.PluginStates.Add(stored);
            project.Document.PluginStates.Sort(CompareStates);
        }
        stored.SchemaVersion = schemaVersion;
        stored.Data = data.DeepClone().AsObject();
        stored.AssetIds = assetIds?.Where(id => id != Guid.Empty).Distinct().ToList() ?? [];
        return OperationResult.Success(true);
    }

    private static int CompareStates(PluginDocumentState left, PluginDocumentState right)
    {
        var byPlugin = string.Compare(left.PluginId, right.PluginId, StringComparison.Ordinal);
        return byPlugin != 0 ? byPlugin : string.Compare(left.TypeId, right.TypeId, StringComparison.Ordinal);
    }
}

public sealed class RemoveUnreferencedAssetCommand(Guid assetId) : IDocumentCommand<bool>
{
    public DocumentChangeSet Changes => DocumentChangeSet.ForAsset(assetId);

    public OperationResult<bool> Execute(MerdProject project)
    {
        if (DocumentAssetReferences.Collect(project.Document).Contains(assetId))
            return OperationResult.Failure<bool>("The asset is still referenced by the document.");
        return project.Assets.Remove(assetId)
            ? OperationResult.Success(true)
            : OperationResult.Failure<bool>("The asset no longer exists.");
    }
}
