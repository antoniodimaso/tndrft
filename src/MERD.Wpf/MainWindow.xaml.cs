using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MERD.Application.Abstractions;
using MERD.Domain.Styling;
using MERD.Presentation.ViewModels;
using MERD.Wpf.Controls;
using MERD.Wpf.Services;

namespace MERD.Wpf;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly RichDocumentEditor _editor;
    private readonly DispatcherTimer _autosaveTimer;
    private bool _allowClose;
    private bool _initializingControls = true;

    public MainWindow(
        MainWindowViewModel viewModel,
        PageEditorGateway editorGateway,
        RichDocumentEditor editor)
    {
        InitializeComponent();

        // Wire the routed TreeView selection event in code instead of XAML.
        // This avoids a generated BAML connection for the document tree and
        // makes the startup path resilient to stale incremental WPF artifacts.
        AddHandler(
            TreeView.SelectedItemChangedEvent,
            new RoutedPropertyChangedEventHandler<object>(DocumentTree_OnSelectedItemChanged));
        AddHandler(
            UIElement.PreviewMouseRightButtonDownEvent,
            new MouseButtonEventHandler(TreeViewItem_OnPreviewMouseRightButtonDown),
            handledEventsToo: true);

        _viewModel = viewModel;
        _editor = editor;
        DataContext = viewModel;
        EditorHost.Content = editor;
        editorGateway.Attach(editor);

        FontFamilyBox.ItemsSource = RichDocumentEditor.AvailableFonts;
        FontFamilyBox.DisplayMemberPath = "Source";
        FontFamilyBox.SelectedValuePath = "Source";
        FontFamilyBox.SelectedValue = "Segoe UI";
        FontSizeBox.ItemsSource = new[] { 8d, 9d, 10d, 11d, 12d, 14d, 16d, 18d, 20d, 24d, 28d, 32d, 36d, 48d, 72d };
        FontSizeBox.SelectedItem = 11d;
        ParagraphRoleBox.ItemsSource = Enum.GetValues<ParagraphRole>();
        ParagraphRoleBox.SelectedItem = ParagraphRole.Normal;
        _initializingControls = false;

        _autosaveTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _autosaveTimer.Tick += async (_, _) => await _viewModel.AutosaveAsync().ConfigureAwait(true);
        _autosaveTimer.Start();

        Closing += MainWindow_OnClosing;
        PreviewKeyDown += MainWindow_OnPreviewKeyDown;
    }

    public async Task InitializeAsync() => await _viewModel.InitializeAsync().ConfigureAwait(true);

    private async void DocumentTree_OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> eventArgs)
    {
        if (eventArgs.NewValue is DocumentNodeViewModel node)
        {
            await _viewModel.NavigateAsync(node).ConfigureAwait(true);
        }
    }

    private async void MainWindow_OnClosing(object? sender, System.ComponentModel.CancelEventArgs eventArgs)
    {
        if (_allowClose)
        {
            return;
        }

        eventArgs.Cancel = true;
        _autosaveTimer.Stop();
        if (await _viewModel.RequestCloseAsync().ConfigureAwait(true))
        {
            _allowClose = true;
            Close();
        }
        else
        {
            _autosaveTimer.Start();
        }
    }

    private void MainWindow_OnPreviewKeyDown(object sender, KeyEventArgs eventArgs)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (eventArgs.Key)
            {
                case Key.N:
                    _viewModel.NewCommand.Execute(null);
                    eventArgs.Handled = true;
                    break;
                case Key.O:
                    _viewModel.OpenCommand.Execute(null);
                    eventArgs.Handled = true;
                    break;
                case Key.S:
                    _viewModel.SaveCommand.Execute(null);
                    eventArgs.Handled = true;
                    break;
            }
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && eventArgs.Key == Key.S)
        {
            _viewModel.SaveAsCommand.Execute(null);
            eventArgs.Handled = true;
        }
    }

    private void Window_OnDragOver(object sender, DragEventArgs eventArgs)
    {
        eventArgs.Effects = eventArgs.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        eventArgs.Handled = true;
    }

    private async void Window_OnDrop(object sender, DragEventArgs eventArgs)
    {
        if (eventArgs.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            return;
        }

        await _viewModel.HandleDroppedFileAsync(files[0]).ConfigureAwait(true);
    }


    private void TreeViewItem_OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs eventArgs)
    {
        if (eventArgs.OriginalSource is not DependencyObject source)
        {
            return;
        }

        var item = FindVisualParent<TreeViewItem>(source);
        if (item is null)
        {
            return;
        }

        item.IsSelected = true;
        item.Focus();
    }

    private void AddPageContext_OnClick(object sender, RoutedEventArgs eventArgs)
        => _viewModel.AddPageCommand.Execute(null);

    private void AddSubchapterContext_OnClick(object sender, RoutedEventArgs eventArgs)
        => _viewModel.AddSubchapterCommand.Execute(null);

    private void RenameNodeContext_OnClick(object sender, RoutedEventArgs eventArgs)
        => _viewModel.RenameNodeCommand.Execute(null);

    private void DeleteNodeContext_OnClick(object sender, RoutedEventArgs eventArgs)
        => _viewModel.DeleteNodeCommand.Execute(null);

    private static T? FindVisualParent<T>(DependencyObject child) where T : DependencyObject
    {
        var current = child;
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private void Exit_OnClick(object sender, RoutedEventArgs eventArgs) => Close();
    private void Undo_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.Undo();
    private void Redo_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.Redo();
    private void Cut_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.Cut();
    private void Copy_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.Copy();
    private void Paste_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.Paste();
    private void SelectAll_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.SelectAll();
    private void Bold_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.ToggleBold();
    private void Italic_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.ToggleItalic();
    private void Underline_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.ToggleUnderline();
    private void Strikethrough_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.ToggleStrikethrough();
    private void Foreground_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.ChooseForegroundColor();
    private void Highlight_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.ChooseHighlightColor();
    private void ClearHighlight_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.ClearHighlight();
    private void AlignLeft_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.AlignLeft();
    private void AlignCenter_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.AlignCenter();
    private void AlignRight_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.AlignRight();
    private void AlignJustify_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.AlignJustify();
    private void Bullets_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.ToggleBullets();
    private void Numbering_OnClick(object sender, RoutedEventArgs eventArgs) => _editor.ToggleNumbering();

    private void FontFamily_OnSelectionChanged(object sender, SelectionChangedEventArgs eventArgs)
    {
        if (!_initializingControls)
        {
            var family = FontFamilyBox.SelectedValue?.ToString() ?? FontFamilyBox.Text;
            _editor.SetFontFamily(family);
        }
    }

    private void FontSize_OnSelectionChanged(object sender, SelectionChangedEventArgs eventArgs) => ApplyFontSize();
    private void FontSize_OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs eventArgs) => ApplyFontSize();

    private void ApplyFontSize()
    {
        if (!_initializingControls && double.TryParse(FontSizeBox.Text, out var value))
        {
            _editor.SetFontSize(value);
        }
    }

    private void ParagraphRole_OnSelectionChanged(object sender, SelectionChangedEventArgs eventArgs)
    {
        if (!_initializingControls && ParagraphRoleBox.SelectedItem is ParagraphRole role)
        {
            _editor.SetParagraphRole(role);
        }
    }

    private void ZoomSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> eventArgs)
    {
        if (!_initializingControls && IsLoaded)
        {
            _viewModel.SetZoom(eventArgs.NewValue);
        }
    }

    private void ToggleNavigation_OnClick(object sender, RoutedEventArgs eventArgs) => _viewModel.ToggleNavigation();
    private void Zoom100_OnClick(object sender, RoutedEventArgs eventArgs) => ZoomSlider.Value = 100d;

    private void About_OnClick(object sender, RoutedEventArgs eventArgs)
    {
        MessageBox.Show(
            "MERD 0.1.5\nMinimal Editor for Rich Documents\n\nA local, modular editor with no backend.\nNo bullshit. Just documents.",
            "About MERD",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }
}
