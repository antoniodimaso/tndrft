using Avalonia.Controls;
using Avalonia.Interactivity;
using MERD.Plugin.Dictionary.ViewModels;

namespace MERD.Plugin.Dictionary.Views;

public sealed partial class DictionaryView : UserControl
{
    private readonly DictionaryPlugin _viewModel;

    public DictionaryView(DictionaryPlugin viewModel)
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
            _viewModel.SelectEntryCommand.Execute(entry);
        }
    }
}
