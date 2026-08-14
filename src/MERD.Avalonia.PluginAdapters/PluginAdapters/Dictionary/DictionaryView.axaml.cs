using Avalonia.Controls;
using Avalonia.Interactivity;
using MERD.Extensibility.Contracts;
using MERD.Plugin.SDK;

namespace MERD.Avalonia.PluginAdapters.Dictionary;

internal sealed partial class DictionaryView : UserControl, IMerdStateFlushParticipant, IDisposable
{
    private readonly DictionaryPanelViewModel _viewModel;

    public DictionaryView(PluginContext context)
    {
        _viewModel = new DictionaryPanelViewModel(context);
        InitializeComponent();
        DataContext = _viewModel;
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

    public Task FlushStateAsync(CancellationToken cancellationToken = default)
        => _viewModel.FlushStateAsync(cancellationToken);
}
