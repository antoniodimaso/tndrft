using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Documents;
using MERD.Application.Results;

namespace MERD.Plugin.Lectern;

internal static class LecternDocumentStateStore
{
    private const string PluginId = "antoniodim.merd.lectern";
    private const string TypeId = "state";
    private const int SchemaVersion = 2;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static LecternState Read(MerdDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var stored = Find(document);
        if (stored is null) return new LecternState();
        if (stored.SchemaVersion != SchemaVersion)
        {
            throw new InvalidDataException($"Unsupported Lectern state schema {stored.SchemaVersion}.");
        }
        var state = stored.Data.Deserialize<LecternState>(Json)
            ?? throw new InvalidDataException("The Lectern document state could not be read.");
        state.ExtensionData?.Remove("pdfPath");
        state.Validate();
        return state;
    }

    public static IDocumentCommand<bool> CreateWriteCommand(LecternState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        return new UpsertPluginDocumentStateCommand(
            PluginId,
            TypeId,
            SchemaVersion,
            JsonSerializer.SerializeToNode(state, Json) as JsonObject ?? [],
            state.PdfAssetId is { } assetId ? [assetId] : []);
    }

    private static PluginDocumentState? Find(MerdDocument document)
        => document.PluginStates.FirstOrDefault(state =>
            string.Equals(state.PluginId, PluginId, StringComparison.Ordinal)
            && string.Equals(state.TypeId, TypeId, StringComparison.Ordinal));

}
