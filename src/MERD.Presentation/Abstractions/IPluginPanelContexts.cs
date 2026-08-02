using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using MERD.Application.Services;
using MERD.Presentation.ViewModels;

namespace MERD.Presentation.Abstractions;

public interface INavigationPanelContext
{
    ObservableCollection<DocumentNodeViewModel> RootNodes { get; }
    DocumentNodeViewModel? SelectedNode { get; set; }
    IAsyncRelayCommand AddChapterCommand { get; }
    IAsyncRelayCommand AddPageCommand { get; }
    IAsyncRelayCommand RenameNodeCommand { get; }
    IAsyncRelayCommand DeleteNodeCommand { get; }
    Task NavigateAsync(DocumentNodeViewModel? target);
    bool CanMoveNode(DocumentNodeViewModel source, DocumentNodeViewModel? target, DocumentNodeMovePlacement placement);
    Task MoveNodeAsync(DocumentNodeViewModel source, DocumentNodeViewModel? target, DocumentNodeMovePlacement placement);
}

public interface IDictionaryPanelContext
{
    ObservableCollection<DictionaryLetterGroupViewModel> DictionaryGroups { get; }
    DictionaryEntryViewModel? SelectedDictionaryEntry { get; set; }
    string DictionarySearchText { get; set; }
    bool HasDictionaryMatches { get; }
    bool HasSelectedDictionaryEntry { get; }
    string DictionaryEntryCountLabel { get; }
    string DictionaryListEmptyMessage { get; }
    IRelayCommand<DictionaryEntryViewModel> SelectDictionaryEntryCommand { get; }
    IAsyncRelayCommand OpenDictionarySourceCommand { get; }
}
