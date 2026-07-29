using System.IO.Compression;
using System.Text.Json;
using MERD.Application.Abstractions;
using MERD.Domain;

namespace MERD.Infrastructure.Storage;

public sealed class AutosaveStore(
    IAppPaths paths,
    MerdPackageRepository repository) : IAutosaveStore
{
    private readonly JsonSerializerOptions _json = JsonConfiguration.Create();

    public async Task SaveAsync(MerdProject project, string? originalPath, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(paths.AutosaveDirectory);
        var target = GetPath(project.Document.Id);
        var temporary = target + ".tmp";
        if (File.Exists(temporary))
        {
            File.Delete(temporary);
        }

        await repository.WritePackageAsync(temporary, project, originalPath, cancellationToken).ConfigureAwait(false);
        File.Move(temporary, target, overwrite: true);
    }

    public async Task<AutosaveCandidate?> FindLatestAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(paths.AutosaveDirectory))
        {
            return null;
        }

        var files = Directory.EnumerateFiles(paths.AutosaveDirectory, "*.autosave.merd")
            .Select(path => new FileInfo(path))
            .OrderByDescending(info => info.LastWriteTimeUtc)
            .Take(20);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
                using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
                var entry = archive.GetEntry("manifest.json");
                if (entry is null)
                {
                    continue;
                }

                await using var manifestStream = entry.Open();
                var manifest = await JsonSerializer.DeserializeAsync<MerdManifest>(manifestStream, _json, cancellationToken).ConfigureAwait(false);
                if (manifest is not null)
                {
                    return new AutosaveCandidate(file.FullName, manifest.OriginalPath, manifest.DocumentId, manifest.SavedUtc);
                }
            }
            catch (Exception exception) when (exception is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
            {
                // Ignore damaged or inaccessible autosaves and continue with older candidates.
            }
        }

        return null;
    }

    public Task DeleteAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = GetPath(documentId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string GetPath(Guid documentId) => Path.Combine(paths.AutosaveDirectory, $"{documentId:N}.autosave.merd");
}
