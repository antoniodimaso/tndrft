using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MERD.Application.Abstractions;

namespace MERD.Avalonia.Services;

public sealed class AvaloniaDialogService(Window owner) : IFileDialogService, IMessageService
{
    private static readonly IBrush DialogBackgroundBrush = new SolidColorBrush(Color.Parse("#F3F3F3"));
    private static readonly IBrush DialogSurfaceBrush = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private static readonly IBrush DialogTextBrush = new SolidColorBrush(Color.Parse("#202020"));
    private static readonly IBrush DialogErrorBrush = new SolidColorBrush(Color.Parse("#A4262C"));

    private static readonly FilePickerFileType MerdFiles = new("MERD documents")
    {
        Patterns = ["*.merd"],
        AppleUniformTypeIdentifiers = ["public.data"],
        MimeTypes = ["application/zip", "application/octet-stream"]
    };

    private static readonly FilePickerFileType ImportFiles = new("Documents")
    {
        Patterns = ["*.md", "*.markdown", "*.docx"]
    };

    private static readonly FilePickerFileType ImageFiles = new("Images")
    {
        Patterns = ["*.png", "*.jpg", "*.jpeg", "*.gif", "*.bmp", "*.webp"]
    };

    public Task<string?> OpenProjectAsync(CancellationToken cancellationToken = default)
        => OpenAsync([MerdFiles], cancellationToken);

    public Task<string?> SaveProjectAsync(string suggestedFileName, CancellationToken cancellationToken = default)
        => SaveAsync(suggestedFileName, "merd", [MerdFiles], cancellationToken);

    public Task<string?> OpenImportFileAsync(CancellationToken cancellationToken = default)
        => OpenAsync([ImportFiles], cancellationToken);

    public Task<string?> SavePdfAsync(string suggestedFileName, CancellationToken cancellationToken = default)
        => SaveAsync(suggestedFileName, "pdf", [new FilePickerFileType("PDF document") { Patterns = ["*.pdf"], MimeTypes = ["application/pdf"] }], cancellationToken);

    public Task<string?> SaveMarkdownAsync(string suggestedFileName, CancellationToken cancellationToken = default)
        => SaveAsync(suggestedFileName, "md", [new FilePickerFileType("Markdown document") { Patterns = ["*.md"], MimeTypes = ["text/markdown", "text/plain"] }], cancellationToken);

    public Task<string?> OpenImageAsync(CancellationToken cancellationToken = default)
        => OpenAsync([ImageFiles], cancellationToken);

    public Task ShowInfoAsync(string message, string title = "MERD")
        => ShowMessageAsync(title, message, MessageButtons.Ok);

    public Task ShowErrorAsync(string message, string title = "MERD")
        => ShowMessageAsync(title, message, MessageButtons.Ok, isError: true);

    public async Task<bool> ConfirmAsync(string message, string title = "MERD")
        => await ShowMessageAsync(title, message, MessageButtons.YesNo) == MessageResult.Yes;

    public Task<string?> PromptAsync(string message, string initialValue = "", string title = "MERD")
        => ShowPromptAsync(title, message, initialValue, multiline: false);

    public Task<string?> PromptMultilineAsync(string message, string initialValue = "", string title = "MERD")
        => ShowPromptAsync(title, message, initialValue, multiline: true);

    private async Task<string?> OpenAsync(IReadOnlyList<FilePickerFileType> filters, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = filters,
            Title = "Open"
        });
        cancellationToken.ThrowIfCancellationRequested();
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    private async Task<string?> SaveAsync(string fileName, string extension, IReadOnlyList<FilePickerFileType> filters, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = fileName,
            DefaultExtension = extension,
            FileTypeChoices = filters,
            ShowOverwritePrompt = true,
            Title = "Save"
        });
        cancellationToken.ThrowIfCancellationRequested();
        return file?.TryGetLocalPath();
    }

    private async Task<MessageResult> ShowMessageAsync(string title, string message, MessageButtons buttons, bool isError = false)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 470,
            MinWidth = 360,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            Background = DialogBackgroundBrush,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = BuildMessageContent(message, buttons, isError, out var yes, out var no, out var ok)
        };
        yes?.AddHandler(Button.ClickEvent, (_, _) => dialog.Close(MessageResult.Yes));
        no?.AddHandler(Button.ClickEvent, (_, _) => dialog.Close(MessageResult.No));
        ok?.AddHandler(Button.ClickEvent, (_, _) => dialog.Close(MessageResult.Ok));
        return await dialog.ShowDialog<MessageResult>(owner);
    }

    private static StackPanel BuildMessageContent(string message, MessageButtons buttons, bool isError, out Button? yes, out Button? no, out Button? ok)
    {
        yes = null; no = null; ok = null;
        var text = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(message) ? "No message was provided." : message,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 620,
            FontSize = 14,
            LineHeight = 20,
            Foreground = isError ? DialogErrorBrush : DialogTextBrush
        };
        var buttonPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        if (buttons == MessageButtons.YesNo)
        {
            yes = new Button { Content = "Yes", MinWidth = 82, IsDefault = true };
            no = new Button { Content = "No", MinWidth = 82, IsCancel = true };
            buttonPanel.Children.Add(yes);
            buttonPanel.Children.Add(no);
        }
        else
        {
            ok = new Button { Content = "OK", MinWidth = 82, IsDefault = true, IsCancel = true };
            buttonPanel.Children.Add(ok);
        }
        return new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 18,
            Background = DialogSurfaceBrush,
            Children = { text, buttonPanel }
        };
    }

    private async Task<string?> ShowPromptAsync(string title, string message, string initialValue, bool multiline)
    {
        var input = new TextBox
        {
            Text = initialValue,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? global::Avalonia.Media.TextWrapping.Wrap : global::Avalonia.Media.TextWrapping.NoWrap,
            MinHeight = multiline ? 150 : 0,
            MinWidth = 430,
            Foreground = DialogTextBrush
        };
        ScrollViewer.SetVerticalScrollBarVisibility(
            input,
            multiline
                ? global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
                : global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        var ok = new Button { Content = "OK", MinWidth = 82, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 82, IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { ok, cancel } };
        var dialog = new Window
        {
            Title = title,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            CanResize = multiline,
            ShowInTaskbar = false,
            Background = DialogBackgroundBrush,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 12,
                Background = DialogSurfaceBrush,
                Children =
                {
                    new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(message) ? "Enter a value." : message,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = DialogTextBrush
                    },
                    input,
                    buttons
                }
            }
        };
        ok.Click += (_, _) => dialog.Close(input.Text);
        cancel.Click += (_, _) => dialog.Close(null);
        dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        return await dialog.ShowDialog<string?>(owner);
    }

    private enum MessageButtons { Ok, YesNo }
    private enum MessageResult { None, Ok, Yes, No }
}
