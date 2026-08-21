using Avalonia.Controls;
using MERD.Plugin.SDK;
using MERD.Plugin.UI.Contracts;

namespace MERD.Plugin.Lectern;

internal sealed class LecternPanel : UserControl, IDisposable
{
    private readonly PluginContext _context;
    private readonly TextBlock _status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    public LecternPanel(PluginContext context)
    {
        _context = context;
        var open = new Button { Content = "Open PDF…" };
        open.Click += OnOpenClick;
        Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(12), Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Lectern", FontSize = 18 },
                open,
                _status
            }
        };
        _status.Text = context.PackageAssets?.Exists("bundle/lectern.html") == true
            ? "Lectern package assets are available."
            : "No embedded viewer bundle is installed yet.";
    }

    private async void OnOpenClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var path = await _context.Interactions.PickFileAsync(
            new PluginFilePickerRequest("Open PDF", [new PluginFileFilter("PDF", [".pdf"])]),
            _context.ShutdownToken);
        if (!string.IsNullOrWhiteSpace(path))
        {
            var asset = await _context.Assets.ImportAsync(new PluginAssetImportRequest(path), _context.ShutdownToken);
            _status.Text = asset.Succeeded ? "PDF loaded into the Lectern plugin." : asset.Error;
        }
    }

    public void Dispose() { }
}
