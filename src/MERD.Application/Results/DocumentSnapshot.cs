using System.Text.Json;
using System.Collections.ObjectModel;
using MERD.Application.Services;
using MERD.Domain;
using MERD.Domain.Assets;

namespace MERD.Application.Results;

/// <summary>
/// Immutable boundary view of the active document. The mutable aggregate used
/// by the legacy application is kept private and can only be materialized by
/// application services that own persistence or recovery.
/// </summary>
public sealed class DocumentSnapshot
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 128,
        WriteIndented = false
    };

    private readonly MerdProject _project;

    private DocumentSnapshot(MerdProject project, long revision)
    {
        _project = project;
        Revision = revision;
        DocumentId = project.Document.Id;
        Title = project.Document.Title;
        ModifiedUtc = project.Document.ModifiedUtc;
        DocumentJson = JsonSerializer.SerializeToUtf8Bytes(project.Document, Json);
        Assets = new ReadOnlyDictionary<Guid, ProjectAsset>(
            new Dictionary<Guid, ProjectAsset>(project.Assets));
    }

    public long Revision { get; }
    public Guid DocumentId { get; }
    public string Title { get; }
    public DateTimeOffset ModifiedUtc { get; }
    public ReadOnlyMemory<byte> DocumentJson { get; }
    public IReadOnlyDictionary<Guid, ProjectAsset> Assets { get; }

    /// <summary>
    /// Detached project view for legacy read-only consumers. Mutating this value
    /// never changes the active DocumentSession aggregate.
    /// </summary>
    public MerdProject Project => _project;

    public static DocumentSnapshot Create(MerdProject source, long revision = 0)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new DocumentSnapshot(ProjectSnapshot.Create(source), revision);
    }

    internal MerdProject MaterializeForPersistence() => _project;
}
