using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace tndrft.ImportExport.Pdf;

public static class PdfPageAssembler
{
    public static void Merge(IReadOnlyList<string> pageFiles, string destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pageFiles);
        if (pageFiles.Count == 0) throw new InvalidDataException("There are no printable pages.");
        QuestPDF.Settings.License = LicenseType.Community;
        var pdf = DocumentOperation.LoadFile(pageFiles[0]);
        foreach (var pageFile in pageFiles.Skip(1))
        {
            cancellationToken.ThrowIfCancellationRequested();
            pdf.MergeFile(pageFile);
        }
        cancellationToken.ThrowIfCancellationRequested();
        pdf.Save(destination);
    }
}
