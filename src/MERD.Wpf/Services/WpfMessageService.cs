using System.Windows;
using System.Windows.Controls;
using MERD.Application.Abstractions;

namespace MERD.Wpf.Services;

public sealed class WpfMessageService : IMessageService
{
    public void ShowInfo(string message, string title = "MERD")
        => Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowError(string message, string title = "MERD")
        => Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    public bool Confirm(string message, string title = "MERD")
        => Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public string? Prompt(string message, string initialValue = "", string title = "MERD")
        => PromptWindow.Show(GetOwner(), title, message, initialValue, multiline: false);

    public string? PromptMultiline(string message, string initialValue = "", string title = "MERD")
        => PromptWindow.Show(GetOwner(), title, message, initialValue, multiline: true);

    private static MessageBoxResult Show(
        string message,
        string title,
        MessageBoxButton buttons,
        MessageBoxImage image)
    {
        var owner = GetOwner();
        return owner is null
            ? MessageBox.Show(message, title, buttons, image)
            : MessageBox.Show(owner, message, title, buttons, image);
    }

    private static Window? GetOwner() => System.Windows.Application.Current?.MainWindow;

    private sealed class PromptWindow : Window
    {
        private readonly TextBox _textBox;

        private PromptWindow(string title, string message, string initialValue, bool multiline)
        {
            Title = title;
            Width = multiline ? 620 : 430;
            Height = multiline ? 360 : 170;
            MinWidth = 340;
            MinHeight = multiline ? 250 : 150;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = multiline ? ResizeMode.CanResizeWithGrip : ResizeMode.NoResize;
            ShowInTaskbar = false;

            var grid = new Grid { Margin = new Thickness(12) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var label = new TextBlock { Text = message, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(label, 0);
            grid.Children.Add(label);

            _textBox = new TextBox
            {
                Text = initialValue,
                AcceptsReturn = multiline,
                AcceptsTab = multiline,
                TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
                VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center
            };
            Grid.SetRow(_textBox, 1);
            grid.Children.Add(_textBox);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            var ok = new Button { Content = "OK", Width = 82, IsDefault = true };
            ok.Click += (_, _) => { DialogResult = true; Close(); };
            var cancel = new Button { Content = "Cancel", Width = 82, IsCancel = true };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            Grid.SetRow(buttons, 2);
            grid.Children.Add(buttons);

            Content = grid;
            Loaded += (_, _) =>
            {
                _textBox.Focus();
                _textBox.SelectAll();
            };
        }

        public static string? Show(Window? owner, string title, string message, string initialValue, bool multiline)
        {
            var window = new PromptWindow(title, message, initialValue, multiline) { Owner = owner };
            return window.ShowDialog() == true ? window._textBox.Text : null;
        }
    }
}
