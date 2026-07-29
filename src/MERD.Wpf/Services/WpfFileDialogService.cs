using MERD.Application.Abstractions;
using Microsoft.Win32;

namespace MERD.Wpf.Services;

public sealed class WpfFileDialogService : IFileDialogService
{
    public string? OpenProject() => ShowOpen("MERD files (*.merd)|*.merd|All files (*.*)|*.*", ".merd");

    public string? SaveProject(string suggestedFileName) => ShowSave(
        "MERD files (*.merd)|*.merd",
        ".merd",
        suggestedFileName);

    public string? OpenImportFile() => ShowOpen(
        "Supported documents (*.md;*.markdown;*.docx)|*.md;*.markdown;*.docx|Markdown (*.md;*.markdown)|*.md;*.markdown|Word (*.docx)|*.docx",
        ".md");

    public string? SavePdf(string suggestedFileName) => ShowSave("PDF document (*.pdf)|*.pdf", ".pdf", suggestedFileName);

    public string? SaveMarkdown(string suggestedFileName) => ShowSave("Markdown (*.md)|*.md", ".md", suggestedFileName);

    public string? OpenImage() => ShowOpen(
        "Images (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp)|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp",
        ".png");

    private static string? ShowOpen(string filter, string defaultExtension)
    {
        var dialog = new OpenFileDialog
        {
            Filter = filter,
            DefaultExt = defaultExtension,
            CheckFileExists = true,
            Multiselect = false,
            AddExtension = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private static string? ShowSave(string filter, string defaultExtension, string suggestedFileName)
    {
        var dialog = new SaveFileDialog
        {
            Filter = filter,
            DefaultExt = defaultExtension,
            FileName = suggestedFileName,
            AddExtension = true,
            OverwritePrompt = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
