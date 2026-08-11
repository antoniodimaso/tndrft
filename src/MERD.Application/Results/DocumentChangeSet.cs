namespace MERD.Application.Results;

/// <summary>
/// Describes the smallest known portion of a document changed by a command.
/// Empty identifier sets with <see cref="AffectsEntireDocument"/> set mean that
/// consumers must conservatively refresh their complete view.
/// </summary>
public sealed record DocumentChangeSet(
    IReadOnlySet<Guid> NodeIds,
    IReadOnlySet<Guid> PageIds,
    IReadOnlySet<Guid> BlockIds,
    IReadOnlySet<Guid> AssetIds,
    IReadOnlySet<string> PluginStateKeys,
    bool StructureChanged = false,
    bool AffectsEntireDocument = false)
{
    public static DocumentChangeSet Document { get; } = new(
        new HashSet<Guid>(),
        new HashSet<Guid>(),
        new HashSet<Guid>(),
        new HashSet<Guid>(),
        new HashSet<string>(StringComparer.Ordinal),
        AffectsEntireDocument: true);

    public static DocumentChangeSet Structure { get; } = Document with
    {
        StructureChanged = true
    };

    public static DocumentChangeSet ForAsset(Guid assetId) => new(
        new HashSet<Guid>(),
        new HashSet<Guid>(),
        new HashSet<Guid>(),
        new HashSet<Guid> { assetId },
        new HashSet<string>(StringComparer.Ordinal));
}

public sealed record DocumentChangedEventArgs(
    long PreviousRevision,
    long Revision,
    DocumentChangeSet Changes);
