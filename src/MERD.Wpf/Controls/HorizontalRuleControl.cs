using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MERD.Domain.Blocks;

namespace MERD.Wpf.Controls;

public sealed class HorizontalRuleControl : Border, IDocumentBlockControl
{
    private readonly HorizontalRuleBlock _block;

    public HorizontalRuleControl(HorizontalRuleBlock block)
    {
        _block = block;
        BlockId = block.Id;
        Height = Math.Max(1, block.ThicknessPt * 96d / 72d);
        Background = ParseBrush(block.ColorHex);
        Margin = new Thickness(0, 8, 0, 8);
        HorizontalAlignment = HorizontalAlignment.Stretch;
        ContextMenu = new ContextMenu();
        var delete = new MenuItem { Header = "Delete separator" };
        delete.Click += (_, _) => DeleteRequested?.Invoke(this, EventArgs.Empty);
        ContextMenu.Items.Add(delete);
    }

    public Guid BlockId { get; }
    public event EventHandler? Changed { add { } remove { } }
    public event EventHandler? DeleteRequested;
    public DocumentBlock ToDomainBlock() => _block;

    private static SolidColorBrush ParseBrush(string value)
    {
        try
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        }
        catch
        {
            return new SolidColorBrush(Colors.Gray);
        }
    }
}
