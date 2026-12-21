using System.Collections.Immutable;

namespace tndrft.Application.Results;






public sealed record DocumentChangeSet(
    ImmutableHashSet<Guid> NodeIds,
    ImmutableHashSet<Guid> PageIds,
    ImmutableHashSet<Guid> BlockIds,
    ImmutableHashSet<Guid> AssetIds,
    ImmutableHashSet<string> PluginStateKeys,
    bool StructureChanged = false,
    bool AffectsEntireDocument = false)
{
    public bool AffectsPage(Guid pageId)
        => AffectsEntireDocument
            || AffectsStructure
            || PageIds.Contains(pageId)
            || (PageIds.Count == 0 && BlockIds.Count == 0 && AssetIds.Count == 0 && PluginStateKeys.Count == 0);

    public bool AffectsStructure => AffectsEntireDocument || StructureChanged || NodeIds.Count != 0;

    public bool AffectsAssets => AffectsEntireDocument || AssetIds.Count != 0;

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
