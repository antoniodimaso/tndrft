namespace MERD.Domain.Styling;

public sealed class TextStyle
{
    public const string DefaultFontFamily = "Segoe UI";
    public const double DefaultFontSizePt = 11d;
    public string FontFamily { get; init; } = DefaultFontFamily;
    public double FontSizePt { get; init; } = DefaultFontSizePt;
    public string ForegroundHex { get; init; } = "#FF000000";
    public string? HighlightHex { get; init; }
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strikethrough { get; init; }
    public bool Code { get; init; }
    public bool Superscript { get; init; }
    public bool Subscript { get; init; }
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
        Code = Code,
        Superscript = Superscript,
        Subscript = Subscript
    };

    public TextStyle WithBold(bool value) => Copy(bold: value);
    public TextStyle WithItalic(bool value) => Copy(italic: value);
    public TextStyle WithStrikethrough(bool value) => Copy(strikethrough: value);
    public TextStyle WithCode(bool value) => Copy(code: value);

    private TextStyle Copy(bool? bold = null, bool? italic = null, bool? strikethrough = null, bool? code = null) => new()
    {
        FontFamily = FontFamily,
        FontSizePt = FontSizePt,
        ForegroundHex = ForegroundHex,
        HighlightHex = HighlightHex,
        Bold = bold ?? Bold,
        Italic = italic ?? Italic,
        Underline = Underline,
        Strikethrough = strikethrough ?? Strikethrough,
        Code = code ?? Code,
        Superscript = Superscript,
        Subscript = Subscript
    };
}

public sealed record ParagraphStyle
{
    public ParagraphAlignment Alignment { get; init; } = ParagraphAlignment.Left;
    public double SpaceBeforePt { get; init; }
    public double SpaceAfterPt { get; init; } = 6d;
    public double LineSpacing { get; init; } = 1.15d;
    public double FirstLineIndentMm { get; init; }
    public double LeftIndentMm { get; init; }
    public double RightIndentMm { get; init; }
}

public enum ParagraphAlignment { Left, Center, Right, Justify }
public enum ParagraphRole { Normal, Title, Heading1, Heading2, Heading3, Quote, Code, Caption }
