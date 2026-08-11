using Avalonia.Controls;
using Avalonia.Interactivity;
using MERD.Plugin.SDK;

namespace MERD.Avalonia.PluginAdapters.Dictionary;

internal sealed partial class DictionaryView : UserControl, IDisposable
{
    private readonly DictionaryPanelViewModel _viewModel;

    public DictionaryView(PluginContext context)
    {
        _viewModel = new DictionaryPanelViewModel(context);
        InitializeComponent();
        DataContext = _viewModel;
        DetachedFromVisualTree += (_, _) => _viewModel.Dispose();
    }

    private void OnLetterClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DictionaryLetterGroupViewModel group })
            group.IsExpanded = !group.IsExpanded;
    }

    private void OnEntryClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DictionaryEntryViewModel entry })
            _viewModel.SelectEntryCommand.Execute(entry);
    }

    public void Dispose() => _viewModel.Dispose();
}
