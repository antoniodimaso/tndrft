using CommunityToolkit.Mvvm.ComponentModel;
using MERD.Domain.Documents;

namespace MERD.Presentation.ViewModels;

public sealed partial class DictionaryEntryViewModel : ObservableObject
{
    public DictionaryEntryViewModel(DictionaryEntryReference entry)
    {
        BlockId = entry.BlockId;
        Term = entry.Term;
        DefinitionText = entry.DefinitionText;
        PageNodeId = entry.PageNodeId;
        PageTitle = entry.PageTitle;
        DocumentOrder = entry.DocumentOrder;
        GroupKey = DocumentDictionaryIndex.GetGroupKey(entry.Term);
    }

    public Guid BlockId { get; }
    public string Term { get; }
    public string DefinitionText { get; }
    public string DisplayContent => string.IsNullOrWhiteSpace(DefinitionText) ? "No definition text yet." : DefinitionText;
    public Guid PageNodeId { get; }
    public string PageTitle { get; }
    public string SourceLabel => $"Defined in: {PageTitle}";
    public int DocumentOrder { get; }
    public string GroupKey { get; }

    [ObservableProperty]
    private bool _isSelected;
}

public sealed partial class DictionaryLetterGroupViewModel : ObservableObject
{
    public DictionaryLetterGroupViewModel(string letter, IEnumerable<DictionaryEntryViewModel> entries)
    {
        Letter = letter;
        Entries = entries.ToArray();
    }

    public string Letter { get; }
    public IReadOnlyList<DictionaryEntryViewModel> Entries { get; }
    public int EntryCount => Entries.Count;

    [ObservableProperty]
    private bool _isExpanded = true;
}
