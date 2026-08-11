using MERD.Application.Results;
using MERD.Domain.Documents;
using MERD.Plugin.Lectern;

namespace MERD.Avalonia.PluginAdapters.Lectern;

internal sealed class LecternViewState
{
    public Guid? PdfAssetId { get; set; }
    public string? PdfFileName { get; set; }
    public int PageNumber { get; set; } = 1;
    public double PageOffsetRatio { get; set; }
    public double ZoomPercent { get; set; } = 100;
    public MERD.Plugin.SDK.PluginPayload? ExtensionData { get; set; }

    public LecternState Freeze() => new(
        PdfAssetId, PdfFileName, PageNumber, PageOffsetRatio, ZoomPercent, ExtensionData);

    public static LecternViewState From(LecternState state) => new()
    {
        PdfAssetId = state.PdfAssetId,
        PdfFileName = state.PdfFileName,
        PageNumber = state.PageNumber,
        PageOffsetRatio = state.PageOffsetRatio,
        ZoomPercent = state.ZoomPercent,
        ExtensionData = state.ExtensionData
    };
}

internal static class LecternDocumentStateStore
{
    public static LecternViewState Read(MerdDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var stored = document.PluginStates.FirstOrDefault(state =>
            string.Equals(state.PluginId, LecternPlugin.PluginId, StringComparison.Ordinal)
            && string.Equals(state.TypeId, LecternStateCodec.TypeId, StringComparison.Ordinal));
        if (stored is null) return new LecternViewState();
        if (stored.SchemaVersion != LecternStateCodec.SchemaVersion)
            throw new InvalidDataException($"Unsupported Lectern state schema {stored.SchemaVersion}.");
        return LecternViewState.From(LecternStateCodec.Decode(stored.Data));
    }

    public static IDocumentCommand<bool> CreateWriteCommand(LecternViewState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var frozen = state.Freeze();
        return new UpsertPluginDocumentStateCommand(
            LecternPlugin.PluginId,
            LecternStateCodec.TypeId,
            LecternStateCodec.SchemaVersion,
            LecternStateCodec.Encode(frozen),
            state.PdfAssetId is { } assetId ? [assetId] : []);
    }
}
