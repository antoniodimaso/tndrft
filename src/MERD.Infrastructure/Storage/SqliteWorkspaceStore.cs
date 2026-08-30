using System.Text.Json;
using MERD.Application.Abstractions;
using MERD.Application.Results;
using MERD.Domain;
using MERD.Domain.Documents;
using MERD.Infrastructure.Platform;
using Microsoft.Data.Sqlite;

namespace MERD.Infrastructure.Storage;

/// <summary>
/// Keeps the durable working copy separate from the published .merd package.
/// The database commit is synchronous by design: DocumentSession publishes its
/// change event only after this method has returned successfully.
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
    private readonly object _gate = new();

    public string? WorkspaceDirectory { get; private set; }
    public int CachedPageCount => _pageCache.Count;

    public void Open(string? sourcePath, DocumentProject project, long revision)
    {
        ArgumentNullException.ThrowIfNull(project);
        lock (_gate) OpenCore(sourcePath, project, revision);
    }

    private void OpenCore(string? sourcePath, DocumentProject project, long revision)
    {
        var directory = Path.Combine(paths.WorkspacesDirectory, project.Document.Id.ToString("N"));
        var databasePath = Path.Combine(directory, "workspace.db");
        var assetsDirectory = Path.Combine(directory, "assets");
        Directory.CreateDirectory(directory);
        SqliteProjectDatabase.CreateOrReplace(databasePath, project, revision, assetsDirectory, _searchTextProvider);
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
        WriteMetadata();
    }

    public void Commit(DocumentProject project, long revision)
    {
        ArgumentNullException.ThrowIfNull(project);
        lock (_gate) CommitCore(project, revision, changes: null);
    }

    public void Commit(DocumentProject project, long revision, DocumentChangeSet changes)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(changes);
        lock (_gate) CommitCore(project, revision, changes);
    }

    private void CommitCore(DocumentProject project, long revision, DocumentChangeSet? changes)
    {
        EnsureOpen(project.Document.Id);
        if (TryGetSinglePageChange(changes, project, out var pageContentId))
        {
            SqliteProjectDatabase.UpdatePage(
                _databasePath!, project, revision, pageContentId, _searchTextProvider);
        }
        else
        {
            SqliteProjectDatabase.ReplaceProject(_databasePath!, project, revision, _assetsDirectory!, _searchTextProvider);
        }
        InvalidatePageCache(changes);
        _metadata = (_metadata ?? throw new InvalidOperationException("The workspace metadata is not initialized.")) with
        {
            Revision = revision,
            PackageStatus = "working-copy-saved",
            LastUpdatedUtc = _clock.UtcNow
        };
        WriteMetadata();
    }

    public void SetActivePage(Guid? pageNodeId)
    {
        lock (_gate) SetActivePageCore(pageNodeId);
    }

    private void SetActivePageCore(Guid? pageNodeId)
    {
        if (_metadata is null || _databasePath is null) return;
        _metadata = _metadata with { ActivePageNodeId = pageNodeId, LastUpdatedUtc = _clock.UtcNow };
        WriteMetadata();
    }

    public DocumentProject? TryRecover(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        lock (_gate) return TryRecoverCore(sourcePath);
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
            try
            {
                var metadata = JsonSerializer.Deserialize<WorkspaceMetadata>(File.ReadAllText(metadataPath), _json);
                if (metadata is null || !string.Equals(metadata.SourcePackagePath, requested, PathComparison)) continue;
                if (string.Equals(metadata.PackageStatus, "updated", StringComparison.Ordinal)) continue;
                WorkspaceDirectory = directory;
                _databasePath = databasePath;
                _assetsDirectory = Path.Combine(directory, "assets");
                _metadata = metadata with { SessionActive = true, LastUpdatedUtc = _clock.UtcNow };
                _pageCache.Clear();
                WriteMetadata();
                return SqliteProjectDatabase.Load(databasePath, _assetsDirectory, null);
            }
            catch (Exception exception) when (ExceptionPolicy.IsOperational(exception))
            {
                continue;
            }
        }
        return null;
    }

    public void MarkPackagePublished(string path, long revision)
    {
        lock (_gate) MarkPackagePublishedCore(path, revision);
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
        WriteMetadata();
    }

    public void MarkPackageStatus(string status, long revision)
    {
        lock (_gate) MarkPackageStatusCore(status, revision);
    }

    private void MarkPackageStatusCore(string status, long revision)
    {
        if (_metadata is null) return;
        var currentRevision = Math.Max(_metadata.Revision, revision);
        var effectiveStatus = revision < _metadata.Revision && string.Equals(status, "updated", StringComparison.Ordinal)
            ? "working-copy-saved"
            : status;
        _metadata = _metadata with { Revision = currentRevision, PackageStatus = effectiveStatus, LastUpdatedUtc = _clock.UtcNow };
        WriteMetadata();
    }

    public DocumentProject LoadWorkingCopy()
    {
        lock (_gate) return LoadWorkingCopyCore();
    }

    private DocumentProject LoadWorkingCopyCore()
    {
        if (_databasePath is null || _assetsDirectory is null) throw new InvalidOperationException("No MERD workspace is open.");
        return SqliteProjectDatabase.Load(_databasePath, _assetsDirectory);
    }

    public PageContent? LoadPage(Guid pageNodeId)
    {
        lock (_gate)
        {
            if (_pageCache.TryGet(pageNodeId, out var cached)) return cached;
            if (_databasePath is null) return null;
            var page = SqliteProjectDatabase.LoadPage(_databasePath, pageNodeId);
            if (page is not null) _pageCache.Set(page);
            return page;
        }
    }

    public void Dispose()
    {
        _pageCache.Clear();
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

    private void WriteMetadata()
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
