namespace MERD.Domain.Styling;

public sealed class TextStyle
{
    internal TextStyle() { }

    public const string DefaultFontFamily = "Segoe UI";
    public const double DefaultFontSizePt = 11d;
    public string FontFamily { get; internal init; } = DefaultFontFamily;
    public double FontSizePt { get; internal init; } = DefaultFontSizePt;
    public string ForegroundHex { get; internal init; } = "#FF000000";
    public string? HighlightHex { get; internal init; }
    public bool Bold { get; internal init; }
    public bool Italic { get; internal init; }
    public bool Underline { get; internal init; }
    public bool Strikethrough { get; internal init; }
    public bool Code { get; internal init; }
    public bool Superscript { get; internal init; }
    public bool Subscript { get; internal init; }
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
    internal ParagraphStyle() { }

    public ParagraphAlignment Alignment { get; internal init; } = ParagraphAlignment.Left;
    public double SpaceBeforePt { get; internal init; }
    public double SpaceAfterPt { get; internal init; } = 6d;
    public double LineSpacing { get; internal init; } = 1.15d;
    public double FirstLineIndentMm { get; internal init; }
    public double LeftIndentMm { get; internal init; }
    public double RightIndentMm { get; internal init; }
}

public enum ParagraphAlignment { Left, Center, Right, Justify }
public enum ParagraphRole { Normal, Title, Heading1, Heading2, Heading3, Quote, Code, Caption }
