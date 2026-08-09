using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Domain.Documents;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using MERD.Plugin.Lectern.Views;
using MERD.UI.Contracts;

namespace MERD.Plugin.Lectern;

public sealed class LecternPlugin : IMerdContributionProvider
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void RegisterContributions(IMerdPluginRegistry registry)
    {
        registry.AddDocumentState(new MerdDocumentStateContribution(
            "antoniodim.merd.lectern.state",
            "state",
            2,
            MinimumReadableSchemaVersion: 1,
            Migrations: [new MerdJsonMigrationStep(1, MigrateState)],
            ValidateState: ValidateState));
        registry.AddPanel(new MerdPanelContribution(
            "lectern", "Lectern", MerdPanelPlacement.Right, 620,
            services => new LecternView(
                services.GetRequiredService<DocumentSession>(),
                services.GetRequiredService<AssetService>(),
                services.GetRequiredService<IFileDialogService>(),
                services.GetRequiredService<IErrorHandler>(),
                services.GetRequiredService<IEmbeddedWebAssetProvider>()),
            300));
    }

    private static JsonObject MigrateState(JsonObject source)
    {
        var migrated = source.DeepClone() as JsonObject ?? [];
        migrated.Remove("pdfPath");
        return migrated;
    }

    private static IReadOnlyList<string> ValidateState(PluginDocumentState source)
    {
        try
        {
            var state = source.Data.Deserialize<LecternState>(Json)
                ?? throw new InvalidDataException("The Lectern state is empty.");
            state.Validate();
            var expectedAssets = state.PdfAssetId is { } id ? new[] { id } : [];
            return source.AssetIds.SequenceEqual(expectedAssets)
                ? []
                : ["Lectern state and asset references do not match."];
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or InvalidOperationException)
        {
            return [$"Lectern state is invalid: {exception.Message}"];
        }
    }
}
