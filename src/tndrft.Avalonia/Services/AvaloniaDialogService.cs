using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using tndrft.Application.Abstractions;

namespace tndrft.Avalonia.Services;

public sealed class AvaloniaDialogService(DesktopWindowContext windows, ProductIdentity identity) : IFileDialogService, IMessageService
{
    private static IBrush DialogBackgroundBrush => UiThemeService.GetBrush("SurfaceBrush");
    private static IBrush DialogTextBrush => UiThemeService.GetBrush("TextBrush");
    private static IBrush DialogInputBrush => UiThemeService.GetBrush("InputBrush");
    private static IBrush DialogBorderBrush => UiThemeService.GetBrush("ControlOutlineBrush");
    private static IBrush DialogErrorBrush => UiThemeService.GetBrush("ErrorBrush");

    private readonly FilePickerFileType _projectFiles = new(identity.DocumentTypeLabel)
    {
        Patterns = ["*" + DocumentFileFormat.Extension],
        AppleUniformTypeIdentifiers = ["public.data"],
        MimeTypes = ["application/octet-stream"]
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


    public Task<string?> OpenFileAsync(
        string title,
        IReadOnlyList<FileDialogFilter> filters,
        CancellationToken cancellationToken = default)
        => OpenAsync(ToPickerTypes(filters), cancellationToken, title);

    public Task<string?> SaveFileAsync(
        string title,
        string suggestedFileName,
        string defaultExtension,
        IReadOnlyList<FileDialogFilter> filters,
        CancellationToken cancellationToken = default)
        => SaveAsync(suggestedFileName, NormalizeExtension(defaultExtension), ToPickerTypes(filters), cancellationToken, title);

    public Task<string?> OpenProjectAsync(CancellationToken cancellationToken = default)
        => OpenAsync([_projectFiles], cancellationToken);

    public Task<string?> SaveProjectAsync(string suggestedFileName, CancellationToken cancellationToken = default)
        => SaveAsync(suggestedFileName, DocumentFileFormat.ExtensionWithoutDot, [_projectFiles], cancellationToken);

    public Task<string?> OpenImageAsync(CancellationToken cancellationToken = default)
        => OpenAsync([ImageFiles], cancellationToken);

    public Task<string?> OpenPdfAsync(CancellationToken cancellationToken = default)
        => OpenAsync([PdfFiles], cancellationToken);

    public Task ShowInfoAsync(string message, string? title = null)
        => ShowMessageAsync(title ?? identity.DisplayName, message, MessageButtons.Ok);

    public Task ShowErrorAsync(string message, string? title = null)
        => ShowMessageAsync(title ?? identity.DisplayName, message, MessageButtons.Ok, isError: true);

    public async Task<bool> ConfirmAsync(string message, string? title = null)
        => await ShowMessageAsync(title ?? identity.DisplayName, message, MessageButtons.YesNo) == MessageResult.Yes;

    public Task<string?> PromptAsync(string message, string initialValue = "", string? title = null)
        => ShowPromptAsync(title ?? identity.DisplayName, message, initialValue, multiline: false);

    public Task<string?> PromptMultilineAsync(string message, string initialValue = "", string? title = null)
        => ShowPromptAsync(title ?? identity.DisplayName, message, initialValue, multiline: true);

    public async Task<UnsavedChangesChoice> AskSaveChangesAsync(
        string message = "Save changes before continuing?",
        string? title = null)
    {
        var yes = CreateDialogButton("Yes", isDefault: true);
        var no = CreateDialogButton("No");
        var cancel = CreateDialogButton("Cancel", isCancel: true);
        var buttonPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { yes, no, cancel }
        };

        var dialog = CreateDialogWindow(title ?? identity.DisplayName, 500, canResize: false);
        dialog.Content = new Border
        {
            Padding = new Thickness(20),
            Background = DialogBackgroundBrush,
            Child = new StackPanel
            {
                Spacing = 18,
                Background = UiThemeService.GetBrush("TransparentBrush"),
                Children =
                {
                    new TextBlock
                    {
                        Text = message,
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = 620,
                        FontSize = 14,
                        LineHeight = 20,
                        Foreground = DialogTextBrush,
                        Background = UiThemeService.GetBrush("TransparentBrush")
                    },
                    buttonPanel
                }
            }
        };

        yes.Click += (_, _) => dialog.Close(UnsavedChangesChoice.Save);
        no.Click += (_, _) => dialog.Close(UnsavedChangesChoice.Discard);
        cancel.Click += (_, _) => dialog.Close(UnsavedChangesChoice.Cancel);
        return await dialog.ShowDialog<UnsavedChangesChoice>(windows.RequireMainWindow());
    }

    private async Task<string?> OpenAsync(IReadOnlyList<FilePickerFileType> filters, CancellationToken cancellationToken, string title = "Open")
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files = await windows.RequireMainWindow().StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            FileTypeFilter = filters,
            Title = title
        });
        cancellationToken.ThrowIfCancellationRequested();
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    private async Task<string?> SaveAsync(string fileName, string extension, IReadOnlyList<FilePickerFileType> filters, CancellationToken cancellationToken, string title = "Save")
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = await windows.RequireMainWindow().StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = fileName,
            DefaultExtension = extension,
            FileTypeChoices = filters,
            ShowOverwritePrompt = true,
            Title = title
        });
        cancellationToken.ThrowIfCancellationRequested();
        return file?.TryGetLocalPath();
    }


    private static FilePickerFileType[] ToPickerTypes(IReadOnlyList<FileDialogFilter> filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        return filters
            .Where(filter => !string.IsNullOrWhiteSpace(filter.Name) && filter.Extensions.Count != 0)
            .Select(filter => new FilePickerFileType(filter.Name)
            {
                Patterns = filter.Extensions
                    .Select(extension => $"*.{NormalizeExtension(extension)}")
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray()
            })
            .ToArray();
    }

    private static string NormalizeExtension(string extension)
        => extension.Trim().TrimStart('.').ToLowerInvariant();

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
                Background = UiThemeService.GetBrush("TransparentBrush"),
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
                        Background = UiThemeService.GetBrush("TransparentBrush")
                    },
                    buttonPanel
                }
            }
        };

        yes?.AddHandler(Button.ClickEvent, (_, _) => dialog.Close(MessageResult.Yes));
        no?.AddHandler(Button.ClickEvent, (_, _) => dialog.Close(MessageResult.No));
        ok?.AddHandler(Button.ClickEvent, (_, _) => dialog.Close(MessageResult.Ok));
        return await dialog.ShowDialog<MessageResult>(windows.RequireMainWindow());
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
                Background = UiThemeService.GetBrush("TransparentBrush"),
                Children =
                {
                    new TextBlock
                    {
                        Text = string.IsNullOrWhiteSpace(message) ? "Enter a value." : message,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = DialogTextBrush,
                        Background = UiThemeService.GetBrush("TransparentBrush")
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
        return await dialog.ShowDialog<string?>(windows.RequireMainWindow());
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
