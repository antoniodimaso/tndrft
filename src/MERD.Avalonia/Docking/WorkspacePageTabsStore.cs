using System.Collections.Immutable;
using System.Text.Json;

namespace MERD.Avalonia.Docking;

public sealed record WorkspacePageTabsDocumentState(
    Guid DocumentId,
    ImmutableArray<Guid> PageNodeIds,
    Guid? ActivePageNodeId);

public sealed record WorkspacePageTabsState(
    int SchemaVersion,
    ImmutableArray<WorkspacePageTabsDocumentState> Documents)
{
    public const int CurrentSchemaVersion = 1;
}

/// <summary>Stores page-tab order separately from the document and docking layout.</summary>
public sealed class WorkspacePageTabsStore : IDisposable
{
    private const long MaximumFileSize = 4L * 1024L * 1024L;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow
    };

    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public WorkspacePageTabsStore(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MERD",
            "workspace-page-tabs.json");
    }

    public async Task<WorkspacePageTabsDocumentState?> LoadAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
        => (await LoadStateAsync(cancellationToken).ConfigureAwait(false)).Documents
            .FirstOrDefault(document => document.DocumentId == documentId);

    public async Task SaveAsync(
        Guid documentId,
        IEnumerable<Guid> pageNodeIds,
        Guid? activePageNodeId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pageNodeIds);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
        var pages = pageNodeIds.Distinct().ToImmutableArray();
        Guid? active = activePageNodeId is { } activeId && pages.Contains(activeId)
            ? activeId
            : null;
        var current = await LoadStateAsync(cancellationToken).ConfigureAwait(false);
        var documents = current.Documents
            .Where(document => document.DocumentId != documentId)
            .Append(new WorkspacePageTabsDocumentState(documentId, pages, active))
            .ToImmutableArray();
        await SaveStateAsync(new WorkspacePageTabsState(
            WorkspacePageTabsState.CurrentSchemaVersion,
            documents), cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task<WorkspacePageTabsState> LoadStateAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path)) return EmptyState();
        var info = new FileInfo(_path);
        if (info.Length <= 0 || info.Length > MaximumFileSize)
            throw new WorkspacePersistenceException($"Workspace page tabs '{_path}' have an invalid size.");
        try
        {
            var state = JsonSerializer.Deserialize<WorkspacePageTabsState>(
                await File.ReadAllTextAsync(_path, cancellationToken).ConfigureAwait(false), JsonOptions);
            return state is not null && IsValid(state)
                ? state
                : throw new WorkspacePersistenceException($"Workspace page tabs '{_path}' are invalid.");
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or JsonException)
        {
            throw new WorkspacePersistenceException($"Workspace page tabs '{_path}' could not be read.", exception);
        }
    }

    private async Task SaveStateAsync(WorkspacePageTabsState state, CancellationToken cancellationToken)
    {
        var directory = System.IO.Path.GetDirectoryName(_path);
        if (string.IsNullOrWhiteSpace(directory))
            throw new WorkspacePersistenceException("The workspace page-tab path has no parent directory.");
        var temporaryPath = _path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(
                temporaryPath,
                JsonSerializer.Serialize(state, JsonOptions),
                cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, _path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new WorkspacePersistenceException($"Workspace page tabs '{_path}' could not be saved.", exception);
        }
        finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
    }

    private static WorkspacePageTabsState EmptyState()
        => new(WorkspacePageTabsState.CurrentSchemaVersion, []);

    private static bool IsValid(WorkspacePageTabsState state)
        => state.SchemaVersion == WorkspacePageTabsState.CurrentSchemaVersion
            && state.Documents.Select(document => document.DocumentId).Distinct().Count()
                == state.Documents.Length
            && state.Documents.All(document =>
                document.DocumentId != Guid.Empty
                && !document.PageNodeIds.IsDefault
                && document.PageNodeIds.Distinct().Count() == document.PageNodeIds.Length
                && (document.ActivePageNodeId is null
                    || document.PageNodeIds.Contains(document.ActivePageNodeId.Value)));

    public void Dispose() => _gate.Dispose();
}
