using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MERD.Domain.Documents;

namespace MERD.Presentation.ViewModels;

public sealed partial class DocumentNodeViewModel : ObservableObject
{
    public DocumentNodeViewModel(
        DocumentNode model,
        DocumentNodeViewModel? parent = null,
        bool isLastSibling = true,
        Dictionary<Guid, bool>? expansionStates = null)
    {
        Model = model;
        Parent = parent;
        IsLastSibling = isLastSibling;
        HasNextSibling = !isLastSibling;
        if (expansionStates?.TryGetValue(model.Id, out var isExpanded) == true)
        {
            _isExpanded = isExpanded;
        }

        Children = new ObservableCollection<DocumentNodeViewModel>(
            model.Children.Select((child, index) =>
                new DocumentNodeViewModel(
                    child,
                    this,
                    index == model.Children.Count - 1,
                    expansionStates)));
    }

    public DocumentNode Model { get; }
    public DocumentNodeViewModel? Parent { get; }
    public ObservableCollection<DocumentNodeViewModel> Children { get; }

    public Guid Id => Model.Id;
    public DocumentNodeKind Kind => Model.Kind;
    public bool IsPage => Model.IsPage;
    public bool IsContainer => Model.IsContainer;
    public bool IsLastSibling { get; }
    public bool HasNextSibling { get; }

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

    public void RefreshTitleFromModel() => OnPropertyChanged(nameof(Title));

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
