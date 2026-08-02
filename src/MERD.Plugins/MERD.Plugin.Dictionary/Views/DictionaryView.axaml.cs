using Avalonia.Controls;
using Avalonia.Interactivity;
using MERD.Presentation.ViewModels;

namespace MERD.Plugin.Dictionary.Views;

public sealed partial class DictionaryView : UserControl
{
    private readonly MainWindowViewModel _viewModel;

    public DictionaryView(MainWindowViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        DataContext = viewModel;
    }


    private void OnLetterClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DictionaryLetterGroupViewModel group })
        {
            group.IsExpanded = !group.IsExpanded;
        }
    }

    private void OnEntryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DictionaryEntryViewModel entry })
        {
            _viewModel.SelectDictionaryEntryCommand.Execute(entry);
        }
    }
}

