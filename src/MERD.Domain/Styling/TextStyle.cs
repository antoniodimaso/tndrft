namespace MERD.Domain.Styling;

public sealed class TextStyle
{
    public const string DefaultFontFamily = "Segoe UI";
    public const double DefaultFontSizePt = 11d;

    public string FontFamily { get; set; } = DefaultFontFamily;
    public double FontSizePt { get; set; } = DefaultFontSizePt;
    public string ForegroundHex { get; set; } = "#FF000000";
    public string? HighlightHex { get; set; }
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    public bool Strikethrough { get; set; }
    public bool Superscript { get; set; }
    public bool Subscript { get; set; }

    public TextStyle Clone() => new()
    {
        FontFamily = FontFamily,
        FontSizePt = FontSizePt,
        ForegroundHex = ForegroundHex,
        HighlightHex = HighlightHex,
        Bold = Bold,
        Italic = Italic,
        Underline = Underline,
        Strikethrough = Strikethrough,
        Superscript = Superscript,
        Subscript = Subscript
    };
}

public sealed class ParagraphStyle
{
    public ParagraphAlignment Alignment { get; set; } = ParagraphAlignment.Left;
    public double SpaceBeforePt { get; set; }
    public double SpaceAfterPt { get; set; } = 6d;
    public double LineSpacing { get; set; } = 1.15d;
    public double FirstLineIndentMm { get; set; }
    public double LeftIndentMm { get; set; }
    public double RightIndentMm { get; set; }
}

public enum ParagraphAlignment
{
    Left,
    Center,
    Right,
    Justify
}

public enum ParagraphRole
{
    Normal,
    Title,
    Heading1,
    Heading2,
    Heading3,
    Quote,
    Code,
    Caption
}
