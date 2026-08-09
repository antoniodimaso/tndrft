using CommunityToolkit.Mvvm.ComponentModel;
using MERD.Domain.Documents;

namespace MERD.Plugin.Dictionary.ViewModels;

public sealed partial class DictionaryEntryViewModel(
    Guid blockId,
    string term,
    string definitionText,
    Guid pageNodeId,
    string pageTitle,
    int documentOrder) : ObservableObject
{
    public Guid BlockId { get; } = blockId;
    public string Term { get; } = term;
    public string DefinitionText { get; } = definitionText;
    public string DisplayContent => string.IsNullOrWhiteSpace(DefinitionText) ? "No definition text yet." : DefinitionText;
    public Guid PageNodeId { get; } = pageNodeId;
    public string PageTitle { get; } = pageTitle;
    public string SourceLabel => $"Defined in: {PageTitle}";
    public int DocumentOrder { get; } = documentOrder;
    public string GroupKey { get; } = DocumentDictionaryIndex.GetGroupKey(term);

    [ObservableProperty] private bool _isSelected;
}

public sealed partial class DictionaryLetterGroupViewModel(
    string letter,
    IEnumerable<DictionaryEntryViewModel> entries) : ObservableObject
{
    public string Letter { get; } = letter;
    public IReadOnlyList<DictionaryEntryViewModel> Entries { get; } = entries.ToArray();
    public int EntryCount => Entries.Count;

    [ObservableProperty] private bool _isExpanded = true;

    public event EventHandler<bool>? ExpansionChanged;

    partial void OnIsExpandedChanged(bool value) => ExpansionChanged?.Invoke(this, value);
}
