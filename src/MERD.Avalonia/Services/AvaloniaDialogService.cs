using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using MERD.Application.Abstractions;

namespace MERD.Avalonia.Services;

public enum SaveBeforeExitChoice
{
    Cancel,
    Save,
    Discard
}

public sealed class AvaloniaDialogService(Window owner) : IFileDialogService, IMessageService
{
    private static IBrush DialogBackgroundBrush => UiThemeService.GetBrush("MerdSurfaceBrush", "#FFFFFF");
    private static IBrush DialogTextBrush => UiThemeService.GetBrush("MerdTextBrush", "#202020");
    private static IBrush DialogInputBrush => UiThemeService.GetBrush("MerdInputBrush", "#FFFFFF");
    private static IBrush DialogBorderBrush => UiThemeService.GetBrush("MerdBorderBrush", "#D1D1D1");
    private static IBrush DialogErrorBrush => UiThemeService.GetBrush("MerdErrorBrush", "#B42318");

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

    private static readonly FilePickerFileType PdfFiles = new("PDF documents")
    {
        Patterns = ["*.pdf"],
        AppleUniformTypeIdentifiers = ["com.adobe.pdf"],
        MimeTypes = ["application/pdf"]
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

    public Task<string?> OpenPdfAsync(CancellationToken cancellationToken = default)
        => OpenAsync([PdfFiles], cancellationToken);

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

    public async Task<SaveBeforeExitChoice> ShowSaveBeforeExitAsync()
    {
        var save = CreateDialogButton("Save", isDefault: true);
        var discard = CreateDialogButton("Don't save");
        var cancel = CreateDialogButton("Cancel", isCancel: true);
        var buttonPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { save, discard, cancel }
        };

        var dialog = CreateDialogWindow("MERD", 500, canResize: false);
        dialog.Content = new Border
        {
            Padding = new Thickness(20),
            Background = DialogBackgroundBrush,
            Child = new StackPanel
            {
                Spacing = 18,
                Background = Brushes.Transparent,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Save the document before exiting?",
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = 620,
                        FontSize = 14,
                        LineHeight = 20,
                        Foreground = DialogTextBrush,
                        Background = Brushes.Transparent
                    },
                    buttonPanel
                }
            }
        };

        save.Click += (_, _) => dialog.Close(SaveBeforeExitChoice.Save);
        discard.Click += (_, _) => dialog.Close(SaveBeforeExitChoice.Discard);
        cancel.Click += (_, _) => dialog.Close(SaveBeforeExitChoice.Cancel);
        return await dialog.ShowDialog<SaveBeforeExitChoice>(owner);
    }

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
        var yes = buttons == MessageButtons.YesNo ? CreateDialogButton("Yes", isDefault: true) : null;
        var no = buttons == MessageButtons.YesNo ? CreateDialogButton("No", isCancel: true) : null;
        var ok = buttons == MessageButtons.Ok ? CreateDialogButton("OK", isDefault: true, isCancel: true) : null;
        var buttonPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };
        if (yes is not null) buttonPanel.Children.Add(yes);
        if (no is not null) buttonPanel.Children.Add(no);
        if (ok is not null) buttonPanel.Children.Add(ok);

        var dialog = CreateDialogWindow(title, 470, canResize: false);
        dialog.Content = new Border
        {
            Padding = new Thickness(20),
            Background = DialogBackgroundBrush,
            Child = new StackPanel
            {
                Spacing = 18,
                Background = Brushes.Transparent,
                Children =
                {
                    new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(message) ? "No message was provided." : message,
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = 620,
                        FontSize = 14,
                        LineHeight = 20,
                        Foreground = isError ? DialogErrorBrush : DialogTextBrush,
                        Background = Brushes.Transparent
                    },
                    buttonPanel
                }
            }
        };

        yes?.AddHandler(Button.ClickEvent, (_, _) => dialog.Close(MessageResult.Yes));
        no?.AddHandler(Button.ClickEvent, (_, _) => dialog.Close(MessageResult.No));
        ok?.AddHandler(Button.ClickEvent, (_, _) => dialog.Close(MessageResult.Ok));
        return await dialog.ShowDialog<MessageResult>(owner);
    }

    private async Task<string?> ShowPromptAsync(string title, string message, string initialValue, bool multiline)
    {
        var input = new TextBox
        {
            Text = initialValue,
            AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            MinHeight = multiline ? 150 : 0,
            MinWidth = 430,
            Foreground = DialogTextBrush,
            Background = DialogInputBrush,
            BorderBrush = DialogBorderBrush
        };
        ScrollViewer.SetVerticalScrollBarVisibility(
            input,
            multiline
                ? global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
                : global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);

        var ok = CreateDialogButton("OK", isDefault: true);
        var cancel = CreateDialogButton("Cancel", isCancel: true);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { ok, cancel }
        };

        var dialog = CreateDialogWindow(title, 520, canResize: multiline);
        dialog.Content = new Border
        {
            Padding = new Thickness(20),
            Background = DialogBackgroundBrush,
            Child = new StackPanel
            {
                Spacing = 12,
                Background = Brushes.Transparent,
                Children =
                {
                    new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(message) ? "Enter a value." : message,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = DialogTextBrush,
                        Background = Brushes.Transparent
                    },
                    input,
                    buttons
                }
            }
        };

        ok.Click += (_, _) => dialog.Close(input.Text);
        cancel.Click += (_, _) => dialog.Close(null);
        dialog.Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
        return await dialog.ShowDialog<string?>(owner);
    }

    private static Window CreateDialogWindow(string title, double width, bool canResize) => new()
    {
        Title = title,
        Width = width,
        MinWidth = 360,
        SizeToContent = SizeToContent.Height,
        CanResize = canResize,
        ShowInTaskbar = false,
        Background = DialogBackgroundBrush,
        Foreground = DialogTextBrush,
        WindowStartupLocation = WindowStartupLocation.CenterOwner
    };

    private static Button CreateDialogButton(string text, bool isDefault = false, bool isCancel = false) => new()
    {
        Content = text,
        MinWidth = 82,
        IsDefault = isDefault,
        IsCancel = isCancel
    };

    private enum MessageButtons { Ok, YesNo }
    private enum MessageResult { None, Ok, Yes, No }
}
