using System.Collections.Immutable;

namespace MERD.Application.Results;

/// <summary>
/// Describes the smallest known portion of a document changed by a command.
/// Empty identifier sets with <see cref="AffectsEntireDocument"/> set mean that
/// consumers must conservatively refresh their complete view.
/// </summary>
public sealed record DocumentChangeSet(
    ImmutableHashSet<Guid> NodeIds,
    ImmutableHashSet<Guid> PageIds,
    ImmutableHashSet<Guid> BlockIds,
    ImmutableHashSet<Guid> AssetIds,
    ImmutableHashSet<string> PluginStateKeys,
    bool StructureChanged = false,
    bool AffectsEntireDocument = false)
{
    public static DocumentChangeSet Document { get; } = new(
        [], [], [], [], ImmutableHashSet.Create<string>(StringComparer.Ordinal),
        AffectsEntireDocument: true);

    public static DocumentChangeSet Structure { get; } = Document with
    {
        StructureChanged = true
    };

    public static DocumentChangeSet ForAsset(Guid assetId) => new(
        [], [], [], [assetId], ImmutableHashSet.Create<string>(StringComparer.Ordinal));
}

public sealed class DocumentChangedEventArgs(
    long previousRevision,
    long revision,
    DocumentChangeSet changes) : EventArgs
{
    public long PreviousRevision { get; } = previousRevision;
    public long Revision { get; } = revision;
    public DocumentChangeSet Changes { get; } = changes;
}
