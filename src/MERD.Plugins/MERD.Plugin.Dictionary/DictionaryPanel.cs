using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Layout;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Dictionary;

internal sealed class DictionaryPanel : UserControl, IDisposable
{
    private readonly PluginContext _context;
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };

    public DictionaryPanel(PluginContext context)
    {
        _context = context;
        Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(12), Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Dictionary", FontSize = 18 },
                new TextBlock { Text = "Entries are provided by the Dictionary plugin." },
                _summary
            }
        };
        _context.Documents.Changed += OnChanged;
        _ = RefreshAsync();
    }

    private void OnChanged(object? sender, PluginDocumentChangedEventArgs e) => _ = RefreshAsync();

    private async Task RefreshAsync()
    {
        try
        {
            var snapshot = await _context.Documents.GetSnapshotAsync(_context.ShutdownToken);
            var entries = DictionaryContentIndex.Build(snapshot);
            _summary.Text = entries.Count == 0 ? "No entries." : $"{entries.Count} entries";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _context.Logger.LogError(exception, "refresh dictionary panel");
        }
    }

    public void Dispose() => _context.Documents.Changed -= OnChanged;
}
