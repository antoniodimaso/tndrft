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
public sealed class WorkspacePageTabsStore
{
    private const long MaximumFileSize = 4L * 1024L * 1024L;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow
    };

    private readonly string _path;

    public WorkspacePageTabsStore(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MERD",
            "workspace-page-tabs.json");
    }

    public WorkspacePageTabsDocumentState? Load(Guid documentId)
        => LoadState().Documents.FirstOrDefault(document => document.DocumentId == documentId);

    public bool Save(
        Guid documentId,
        IEnumerable<Guid> pageNodeIds,
        Guid? activePageNodeId)
    {
        ArgumentNullException.ThrowIfNull(pageNodeIds);
        var pages = pageNodeIds.Distinct().ToImmutableArray();
        Guid? active = activePageNodeId is { } activeId && pages.Contains(activeId)
            ? activeId
            : null;
        var current = LoadState();
        var documents = current.Documents
            .Where(document => document.DocumentId != documentId)
            .Append(new WorkspacePageTabsDocumentState(documentId, pages, active))
            .ToImmutableArray();
        return SaveState(new WorkspacePageTabsState(
            WorkspacePageTabsState.CurrentSchemaVersion,
            documents));
    }

    private WorkspacePageTabsState LoadState()
    {
        try
        {
            if (!File.Exists(_path)) return EmptyState();
            var info = new FileInfo(_path);
            if (info.Length <= 0 || info.Length > MaximumFileSize) return EmptyState();
            var state = JsonSerializer.Deserialize<WorkspacePageTabsState>(
                File.ReadAllText(_path), JsonOptions);
            return state is not null && IsValid(state) ? state : EmptyState();
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or JsonException)
        {
            return EmptyState();
        }
    }

    private bool SaveState(WorkspacePageTabsState state)
    {
        try
        {
            var directory = System.IO.Path.GetDirectoryName(_path);
            if (string.IsNullOrWhiteSpace(directory)) return false;
            Directory.CreateDirectory(directory);
            var temporaryPath = _path + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(state, JsonOptions));
            File.Move(temporaryPath, _path, overwrite: true);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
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
}
