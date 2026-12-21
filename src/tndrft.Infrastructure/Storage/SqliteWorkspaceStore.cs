using System.Text.Json;
using tndrft.Application.Abstractions;
using tndrft.Application.Results;
using tndrft.Domain;
using tndrft.Domain.Documents;
using tndrft.Infrastructure.Platform;
using Microsoft.Data.Sqlite;

namespace tndrft.Infrastructure.Storage;

/// <summary>
/// Keeps the durable working copy separate from the published .tndrft package.
/// Database and metadata commits complete asynchronously before DocumentSession
/// publishes its change event.
/// </summary>
public sealed class SqliteWorkspaceStore(
    IAppPaths paths,
    IClock? clock = null,
    IPluginSearchTextProvider? searchTextProvider = null) : IProjectWorkspace, IDisposable
{
    private readonly IClock _clock = clock ?? new SystemClock();
    private readonly JsonSerializerOptions _json = JsonConfiguration.Create(indented: true);
    private readonly IPluginSearchTextProvider? _searchTextProvider = searchTextProvider;
    private string? _databasePath;
    private string? _assetsDirectory;
    private WorkspaceMetadata? _metadata;
    private readonly LruPageCache _pageCache = new(8);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string? WorkspaceDirectory { get; private set; }
    public int CachedPageCount => _pageCache.Count;

    public async Task OpenAsync(
        string? sourcePath,
        DocumentProject project,
        long revision,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await OpenCoreAsync(sourcePath, project, revision, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task OpenCoreAsync(
        string? sourcePath,
        DocumentProject project,
        long revision,
        CancellationToken cancellationToken)
    {
        var directory = Path.Combine(paths.WorkspacesDirectory, project.Document.Id.ToString("N"));
        var databasePath = Path.Combine(directory, "workspace.db");
        var assetsDirectory = Path.Combine(directory, "assets");
        await Task.Run(() => Directory.CreateDirectory(directory), cancellationToken).ConfigureAwait(false);
        await SqliteProjectDatabase.CreateOrReplaceAsync(
            databasePath,
            project,
            revision,
            assetsDirectory,
            _searchTextProvider,
            cancellationToken).ConfigureAwait(false);
        WorkspaceDirectory = directory;
        _databasePath = databasePath;
        _assetsDirectory = assetsDirectory;
        _pageCache.Clear();
        _metadata = new WorkspaceMetadata(
            project.Document.Id,
            sourcePath is null ? null : Path.GetFullPath(sourcePath),
            revision,
            "working-copy-saved",
            SessionActive: true,
            _clock.UtcNow);
        await WriteMetadataAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task CommitAsync(
        DocumentProject project,
        long revision,
        CancellationToken cancellationToken = default)
        => CommitWithLockAsync(project, revision, changes: null, cancellationToken);

    private async Task CommitWithLockAsync(
        DocumentProject project,
        long revision,
        DocumentChangeSet? changes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await CommitDatabaseAsync(project, revision, changes, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public Task CommitAsync(
        DocumentProject project,
        long revision,
        DocumentChangeSet changes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        return CommitWithLockAsync(project, revision, changes, cancellationToken);
    }

    private async Task CommitDatabaseAsync(
        DocumentProject project,
        long revision,
        DocumentChangeSet? changes,
        CancellationToken cancellationToken)
    {
        EnsureOpen(project.Document.Id);
        if (TryGetSinglePageChange(changes, project, out var pageContentId))
        {
            await Task.Run(
                () => SqliteProjectDatabase.UpdatePage(
                    _databasePath!, project, revision, pageContentId, _searchTextProvider),
                cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await SqliteProjectDatabase.ReplaceProjectAsync(
                _databasePath!,
                project,
                revision,
                _assetsDirectory!,
                _searchTextProvider,
                cancellationToken).ConfigureAwait(false);
        }
        InvalidatePageCache(changes);
        _metadata = (_metadata ?? throw new InvalidOperationException("The workspace metadata is not initialized.")) with
        {
            Revision = revision,
            PackageStatus = "working-copy-saved",
            LastUpdatedUtc = _clock.UtcNow
        };
        await WriteMetadataAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SetActivePageAsync(Guid? pageNodeId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SetActivePageCoreAsync(pageNodeId, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task SetActivePageCoreAsync(Guid? pageNodeId, CancellationToken cancellationToken)
    {
        if (_metadata is null || _databasePath is null) return;
        _metadata = _metadata with { ActivePageNodeId = pageNodeId, LastUpdatedUtc = _clock.UtcNow };
        await WriteMetadataAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<DocumentProject?> TryRecoverAsync(
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => TryRecoverCore(sourcePath), cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private DocumentProject? TryRecoverCore(string sourcePath)
    {
        if (!Directory.Exists(paths.WorkspacesDirectory)) return null;
        var requested = Path.GetFullPath(sourcePath);
        foreach (var directory in Directory.EnumerateDirectories(paths.WorkspacesDirectory))
        {
            var metadataPath = Path.Combine(directory, "workspace.json");
            var databasePath = Path.Combine(directory, "workspace.db");
            if (!File.Exists(metadataPath) || !File.Exists(databasePath)) continue;
            var metadata = JsonSerializer.Deserialize<WorkspaceMetadata>(File.ReadAllText(metadataPath), _json)
                ?? throw new InvalidDataException($"Workspace metadata '{metadataPath}' is empty.");
            if (!string.Equals(metadata.SourcePackagePath, requested, PathComparison)) continue;
            if (string.Equals(metadata.PackageStatus, "updated", StringComparison.Ordinal)) continue;
            WorkspaceDirectory = directory;
            _databasePath = databasePath;
            _assetsDirectory = Path.Combine(directory, "assets");
            _metadata = metadata with { SessionActive = true, LastUpdatedUtc = _clock.UtcNow };
            _pageCache.Clear();
            WriteMetadataCore();
            return SqliteProjectDatabase.Load(databasePath, _assetsDirectory, null);
        }
        return null;
    }

    public async Task MarkPackagePublishedAsync(
        string path,
        long revision,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() => MarkPackagePublishedCore(path, revision), cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private void MarkPackagePublishedCore(string path, long revision)
    {
        if (_metadata is null || revision < _metadata.Revision) return;
        _metadata = _metadata with
        {
            SourcePackagePath = Path.GetFullPath(path),
            Revision = revision,
            PackageStatus = "updated",
            LastUpdatedUtc = _clock.UtcNow
        };
        WriteMetadataCore();
    }

    public async Task MarkPackageStatusAsync(
        string status,
        long revision,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(() => MarkPackageStatusCore(status, revision), cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private void MarkPackageStatusCore(string status, long revision)
    {
        if (_metadata is null) return;
        var currentRevision = Math.Max(_metadata.Revision, revision);
        var effectiveStatus = revision < _metadata.Revision && string.Equals(status, "updated", StringComparison.Ordinal)
            ? "working-copy-saved"
            : status;
        _metadata = _metadata with { Revision = currentRevision, PackageStatus = effectiveStatus, LastUpdatedUtc = _clock.UtcNow };
        WriteMetadataCore();
    }

    public async Task<DocumentProject> LoadWorkingCopyAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(LoadWorkingCopyCore, cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private DocumentProject LoadWorkingCopyCore()
    {
        if (_databasePath is null || _assetsDirectory is null) throw new InvalidOperationException("No tndrft workspace is open.");
        return SqliteProjectDatabase.Load(_databasePath, _assetsDirectory);
    }

    public async Task<PageContent?> LoadPageAsync(Guid pageNodeId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_pageCache.TryGet(pageNodeId, out var cached)) return cached;
            if (_databasePath is null) return null;
            var page = await Task.Run(
                () => SqliteProjectDatabase.LoadPage(_databasePath, pageNodeId),
                cancellationToken).ConfigureAwait(false);
            if (page is not null) _pageCache.Set(page);
            return page;
        }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        _pageCache.Clear();
        _gate.Dispose();
        SqliteConnection.ClearAllPools();
    }

    private void EnsureOpen(Guid documentId)
    {
        if (_metadata?.DocumentId != documentId || _databasePath is null || _assetsDirectory is null)
            throw new InvalidOperationException("The requested document is not the active SQLite workspace.");
    }

    private void InvalidatePageCache(DocumentChangeSet? changes)
    {
        if (changes is null || changes.AffectsEntireDocument || changes.AffectsStructure)
        {
            _pageCache.Clear();
            return;
        }

        _pageCache.RemoveWhere(page =>
            changes.PageIds.Contains(page.Id)
            || page.Blocks.Any(block => changes.BlockIds.Contains(block.Id))
            || changes.AssetIds.Count != 0
                && DocumentAssetReferences.Collect(page).Overlaps(changes.AssetIds));
    }

    private static bool TryGetSinglePageChange(
        DocumentChangeSet? changes,
        DocumentProject project,
        out Guid pageContentId)
    {
        pageContentId = Guid.Empty;
        if (changes is null
            || changes.AffectsEntireDocument
            || changes.StructureChanged
            || changes.NodeIds.Count != 0
            || changes.BlockIds.Count != 0
            || changes.AssetIds.Count != 0
            || changes.PluginStateKeys.Count != 0
            || changes.PageIds.Count != 1)
            return false;
        pageContentId = changes.PageIds.Single();
        var candidate = pageContentId;
        return candidate != Guid.Empty
            && project.Document.Traverse().Any(node => node.Page?.Id == candidate);
    }

    private async Task WriteMetadataAsync(CancellationToken cancellationToken)
    {
        if (WorkspaceDirectory is null || _metadata is null) return;
        var path = Path.Combine(WorkspaceDirectory, "workspace.json");
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        var payload = JsonSerializer.Serialize(_metadata, _json);
        await File.WriteAllTextAsync(temporary, payload, cancellationToken).ConfigureAwait(false);
        await Task.Run(() =>
        {
            if (File.Exists(path)) File.Replace(temporary, path, null, ignoreMetadataErrors: true);
            else File.Move(temporary, path);
        }, cancellationToken).ConfigureAwait(false);
    }

    private void WriteMetadataCore()
    {
        if (WorkspaceDirectory is null || _metadata is null) return;
        var path = Path.Combine(WorkspaceDirectory, "workspace.json");
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_metadata, _json));
        if (File.Exists(path)) File.Replace(temporary, path, null, ignoreMetadataErrors: true);
        else File.Move(temporary, path);
    }

    private sealed record WorkspaceMetadata(
        Guid DocumentId,
        string? SourcePackagePath,
        long Revision,
        string PackageStatus,
        bool SessionActive,
        DateTimeOffset LastUpdatedUtc,
        Guid? ActivePageNodeId = null);

    private static StringComparison PathComparison
        => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
