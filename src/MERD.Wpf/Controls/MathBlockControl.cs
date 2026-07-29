using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MERD.Application.Abstractions;
using MERD.Domain.Blocks;
using WpfMath.Controls;

namespace MERD.Wpf.Controls;

public sealed class MathBlockControl : Border, IDocumentBlockControl
{
    private readonly MathBlock _block;
    private readonly FormulaControl _formula;
    private readonly TextBlock _error;
    private readonly IMessageService _messages;

    public MathBlockControl(MathBlock block, IMessageService messages)
    {
        _block = block;
        _messages = messages;
        BlockId = block.Id;

        BorderBrush = new SolidColorBrush(Color.FromRgb(190, 190, 190));
        BorderThickness = new Thickness(1);
        Background = Brushes.White;
        Padding = new Thickness(8);
        Margin = new Thickness(0, 5, 0, 5);
        HorizontalAlignment = ToHorizontalAlignment(block.Alignment);
        MinWidth = 180;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 5) };
        var label = new TextBlock
        {
            Text = "$$  formula",
            Foreground = Brushes.DimGray,
            FontSize = 10,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(label, Dock.Left);
        header.Children.Add(label);

        var delete = new Button { Content = "×", Width = 24, Height = 22, ToolTip = "Delete formula" };
        delete.Click += (_, _) => DeleteRequested?.Invoke(this, EventArgs.Empty);
        DockPanel.SetDock(delete, Dock.Right);
        header.Children.Add(delete);

        var edit = new Button { Content = "Edit", MinWidth = 58, Height = 22, ToolTip = "Edit LaTeX source" };
        edit.Click += (_, _) => EditFormula();
        DockPanel.SetDock(edit, Dock.Right);
        header.Children.Add(edit);

        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var content = new Grid();
        _formula = new FormulaControl
        {
            Scale = 20,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(4)
        };
        _error = new TextBlock
        {
            Foreground = Brushes.DarkRed,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            FontFamily = new FontFamily("Cascadia Mono")
        };
        content.Children.Add(_formula);
        content.Children.Add(_error);
        Grid.SetRow(content, 1);
        root.Children.Add(content);

        Child = root;
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        ContextMenu = CreateContextMenu();
        RefreshFormula();
    }

    public Guid BlockId { get; }
    public event EventHandler? Changed;
    public event EventHandler? DeleteRequested;

    public DocumentBlock ToDomainBlock()
    {
        _block.Alignment = FromHorizontalAlignment(HorizontalAlignment);
        return _block;
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs eventArgs)
    {
        if (eventArgs.ClickCount != 2)
        {
            return;
        }

        eventArgs.Handled = true;
        EditFormula();
    }

    private void EditFormula()
    {
        var value = _messages.PromptMultiline("Formula LaTeX source:", _block.Latex, "Edit formula");
        if (value is null)
        {
            return;
        }

        _block.Latex = value.Trim();
        RefreshFormula();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshFormula()
    {
        try
        {
            _formula.Formula = _block.Latex;
            if (!_formula.HasError)
            {
                _formula.Visibility = Visibility.Visible;
                _error.Visibility = Visibility.Collapsed;
                return;
            }

            ShowFormulaError("Invalid or unsupported formula.");
        }
        catch (Exception exception)
        {
            ShowFormulaError(string.IsNullOrWhiteSpace(exception.Message)
                ? "Invalid or unsupported formula."
                : exception.Message);
        }
    }

    private void ShowFormulaError(string message)
    {
        _formula.Visibility = Visibility.Collapsed;
        _error.Text = message + "\n\n$$" + _block.Latex + "$$";
        _error.Visibility = Visibility.Visible;
    }

    private ContextMenu CreateContextMenu()
    {
        var menu = new ContextMenu();
        var edit = new MenuItem { Header = "Edit formula…" };
        edit.Click += (_, _) => EditFormula();
        var delete = new MenuItem { Header = "Delete formula" };
        delete.Click += (_, _) => DeleteRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(edit);
        menu.Items.Add(new Separator());
        menu.Items.Add(delete);
        return menu;
    }

    private static HorizontalAlignment ToHorizontalAlignment(BlockAlignment alignment) => alignment switch
    {
        BlockAlignment.Left => HorizontalAlignment.Left,
        BlockAlignment.Right => HorizontalAlignment.Right,
        BlockAlignment.Stretch => HorizontalAlignment.Stretch,
        _ => HorizontalAlignment.Center
    };

    private static BlockAlignment FromHorizontalAlignment(HorizontalAlignment alignment) => alignment switch
    {
        HorizontalAlignment.Left => BlockAlignment.Left,
        HorizontalAlignment.Right => BlockAlignment.Right,
        HorizontalAlignment.Stretch => BlockAlignment.Stretch,
        _ => BlockAlignment.Center
    };
}
