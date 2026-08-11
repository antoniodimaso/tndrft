using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Extensibility.Contributions;

namespace MERD.Avalonia.Services;

public sealed class DesktopExportCoordinator(
    IReadOnlyDictionary<string, IDocumentExporter> exporters,
    ImportExportCoordinator conversion,
    DocumentSession session,
    IDocumentStateCoordinator stateCoordinator,
    IFileDialogService files,
    IMessageService messages,
    IErrorHandler errors)
{
    public bool IsAvailable(string contributionId)
        => exporters.ContainsKey(contributionId);

    public async Task<bool> ExportAsync(
        MerdExporterContribution contribution,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(contribution);
        if (!exporters.TryGetValue(contribution.Id, out var exporter)) return false;

        var succeeded = false;
        await errors.RunAsync($"export with '{contribution.Id}'", async () =>
        {
            await stateCoordinator.FlushAsync(cancellationToken);
            var extensions = exporter.SupportedExtensions
                .Where(extension => !string.IsNullOrWhiteSpace(extension))
                .Select(NormalizeExtension)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var defaultExtension = NormalizeExtension(contribution.DefaultExtension);
            var path = await files.SaveFileAsync(
                $"Export {contribution.Title}",
                SanitizeFileName(session.Snapshot.Title) + defaultExtension,
                defaultExtension,
                [new FileDialogFilter(contribution.Title, extensions)],
                cancellationToken);
            if (path is null) return;

            if (exporter is IDocumentExportAnalyzer analyzer)
            {
                var warnings = analyzer.Analyze(session.Snapshot.Project);
                if (warnings.Count > 0 && !await ConfirmLimitationsAsync(warnings)) return;
            }

            var result = await conversion.ExportAsync(exporter, path, cancellationToken);
            if (!result.Succeeded)
            {
                await messages.ShowErrorAsync(result.Error ?? "Could not export the document.");
                return;
            }
            succeeded = true;
        });
        return succeeded;
    }

    private Task<bool> ConfirmLimitationsAsync(IReadOnlyList<DocumentExportWarning> warnings)
    {
        var details = string.Join(Environment.NewLine, warnings.Select(warning => $"- {warning.Message}"));
        return messages.ConfirmAsync(
            $"This format cannot preserve all document data:{Environment.NewLine}{Environment.NewLine}{details}{Environment.NewLine}{Environment.NewLine}Continue?",
            "Export limitations");
    }

    private static string NormalizeExtension(string extension)
        => extension.StartsWith('.') ? extension : $".{extension}";

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var result = new string(value.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(result) ? "Untitled" : result;
    }
}
