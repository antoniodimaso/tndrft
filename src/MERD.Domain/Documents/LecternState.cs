namespace MERD.Domain.Documents;

public sealed class LecternState
{
    public string? PdfPath { get; set; }
    public string? PdfFileName { get; set; }
    public int PageNumber { get; set; } = 1;
    public double PageOffsetRatio { get; set; }
    public double ZoomPercent { get; set; } = 100;
}
