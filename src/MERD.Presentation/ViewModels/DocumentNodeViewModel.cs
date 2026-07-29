using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MERD.Domain.Documents;

namespace MERD.Presentation.ViewModels;

public sealed partial class DocumentNodeViewModel : ObservableObject
{
    public DocumentNodeViewModel(DocumentNode model, DocumentNodeViewModel? parent = null)
    {
        Model = model;
        Parent = parent;
        Children = new ObservableCollection<DocumentNodeViewModel>(
            model.Children.Select(child => new DocumentNodeViewModel(child, this)));
    }

    public DocumentNode Model { get; }
    public DocumentNodeViewModel? Parent { get; }
    public ObservableCollection<DocumentNodeViewModel> Children { get; }

    public Guid Id => Model.Id;
    public DocumentNodeKind Kind => Model.Kind;
    public bool IsPage => Model.IsPage;
    public string DisplayPrefix => Kind switch
    {
        DocumentNodeKind.Chapter => "C",
        DocumentNodeKind.Subchapter => "S",
        DocumentNodeKind.Page => "P",
        _ => string.Empty
    };

    public string Title
    {
        get => Model.Title;
        set
        {
            if (Model.Title == value)
            {
                return;
            }

            Model.Title = value;
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    private bool _isExpanded = true;

    [ObservableProperty]
    private bool _isSelected;

    public IEnumerable<DocumentNodeViewModel> Traverse()
    {
        yield return this;
        foreach (var child in Children)
        {
            foreach (var descendant in child.Traverse())
            {
                yield return descendant;
            }
        }
    }
}
