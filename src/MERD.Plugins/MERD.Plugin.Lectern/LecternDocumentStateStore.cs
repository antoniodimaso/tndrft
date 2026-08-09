using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Domain.Documents;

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

    public static void Write(MerdDocument document, LecternState state)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        var stored = Find(document);
        if (stored is null)
        {
            stored = new PluginDocumentState { PluginId = PluginId, TypeId = TypeId };
            document.PluginStates.Add(stored);
            document.PluginStates.Sort(CompareStates);
        }
        stored.SchemaVersion = SchemaVersion;
        stored.Data = JsonSerializer.SerializeToNode(state, Json) as JsonObject ?? [];
        stored.AssetIds = state.PdfAssetId is { } assetId ? [assetId] : [];
    }

    private static PluginDocumentState? Find(MerdDocument document)
        => document.PluginStates.FirstOrDefault(state =>
            string.Equals(state.PluginId, PluginId, StringComparison.Ordinal)
            && string.Equals(state.TypeId, TypeId, StringComparison.Ordinal));

    private static int CompareStates(PluginDocumentState left, PluginDocumentState right)
    {
        var byPlugin = string.Compare(left.PluginId, right.PluginId, StringComparison.Ordinal);
        return byPlugin != 0 ? byPlugin : string.Compare(left.TypeId, right.TypeId, StringComparison.Ordinal);
    }
}
