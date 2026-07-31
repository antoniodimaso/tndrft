namespace MERD.Domain.Documents;

public sealed record DictionaryEntryReference(
    Guid BlockId,
    string Term,
    string DefinitionText,
    Guid PageNodeId,
    string PageTitle,
    int DocumentOrder);
