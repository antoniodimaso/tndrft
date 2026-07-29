using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using PageContent = MERD.Domain.Documents.PageContent;
using MERD.Domain.Styling;
using MERD.Presentation.Abstractions;
using MERD.Wpf.Mapping;
using Forms = System.Windows.Forms;

namespace MERD.Wpf.Controls;

public partial class RichDocumentEditor : UserControl
{
    private const double DipPerMillimetre = 96d / 25.4d;
    private readonly WpfDocumentMapper _mapper;
    private readonly IMessageService _messages;
    private PageContent? _page;
    private MerdProject? _project;
    private bool _suppressChanges;
    private bool _convertingMath;
    private double _zoomFactor = 1d;

    public RichDocumentEditor(IMessageService messages)
    {
        InitializeComponent();
        _messages = messages;
        _mapper = new WpfDocumentMapper(messages);
        Editor.Document = CreateEmptyDocument();
    }

    public event EventHandler? ContentChanged;
    public event EventHandler<EditorStatusChangedEventArgs>? StatusChanged;

    public static IEnumerable<FontFamily> AvailableFonts => Fonts.SystemFontFamilies.OrderBy(font => font.Source);

    public void LoadPage(PageContent page, MerdProject project)
    {
        Flush();
        _suppressChanges = true;
        try
        {
            _page = page;
            _project = project;
            ConfigurePage(page);
            Editor.Document = _mapper.ToFlowDocument(page, project, OnEmbeddedBlockChanged, OnDeleteBlockRequested);
            SpellCheck.SetIsEnabled(Editor, project.Document.Settings.SpellCheckEnabled);
            EmptyOverlay.Visibility = Visibility.Collapsed;
            Editor.IsEnabled = true;
            Editor.CaretPosition = Editor.Document.ContentStart.GetNextInsertionPosition(LogicalDirection.Forward)
                ?? Editor.Document.ContentStart;
        }
        finally
        {
            _suppressChanges = false;
        }
        RaiseStatusChanged();
    }

    public void ClearPage()
    {
        Flush();
        _suppressChanges = true;
        try
        {
            _page = null;
            _project = null;
            Editor.Document = CreateEmptyDocument();
            Editor.IsEnabled = false;
            EmptyOverlay.Visibility = Visibility.Visible;
        }
        finally
        {
            _suppressChanges = false;
        }
        RaiseStatusChanged();
    }

    public void Flush()
    {
        if (_page is null)
        {
            return;
        }

        _page.Blocks = _mapper.FromFlowDocument(Editor.Document);
    }

    public void FocusEditor() => Editor.Focus();

    public void SetZoom(double zoomFactor)
    {
        _zoomFactor = Math.Clamp(zoomFactor, 0.5d, 2d);
        ZoomTransform.ScaleX = _zoomFactor;
        ZoomTransform.ScaleY = _zoomFactor;
        RaiseStatusChanged();
    }

    public void InsertImage(ImageBlock block) => InsertCustomBlock(block);
    public void InsertMath(MathBlock block) => InsertCustomBlock(block);
    public void InsertDrawing(DrawingBlock block) => InsertCustomBlock(block);

    public void Undo()
    {
        if (Editor.CanUndo) Editor.Undo();
    }

    public void Redo()
    {
        if (Editor.CanRedo) Editor.Redo();
    }

    public void Cut() => ExecuteCommand(ApplicationCommands.Cut);
    public void Copy() => ExecuteCommand(ApplicationCommands.Copy);
    public void Paste() => ExecuteCommand(ApplicationCommands.Paste);
    public void SelectAll() => ExecuteCommand(ApplicationCommands.SelectAll);
    public void ToggleBold() => ExecuteCommand(EditingCommands.ToggleBold);
    public void ToggleItalic() => ExecuteCommand(EditingCommands.ToggleItalic);
    public void ToggleUnderline() => ExecuteCommand(EditingCommands.ToggleUnderline);
    public void ToggleBullets() => ExecuteCommand(EditingCommands.ToggleBullets);
    public void ToggleNumbering() => ExecuteCommand(EditingCommands.ToggleNumbering);
    public void AlignLeft() => ExecuteCommand(EditingCommands.AlignLeft);
    public void AlignCenter() => ExecuteCommand(EditingCommands.AlignCenter);
    public void AlignRight() => ExecuteCommand(EditingCommands.AlignRight);
    public void AlignJustify() => ExecuteCommand(EditingCommands.AlignJustify);

    private void ExecuteCommand(RoutedCommand command)
    {
        if (!Editor.IsEnabled || !command.CanExecute(null, Editor))
        {
            return;
        }

        command.Execute(null, Editor);
    }

    public void ToggleStrikethrough()
    {
        var current = Editor.Selection.GetPropertyValue(Inline.TextDecorationsProperty);
        var decorations = current as TextDecorationCollection ?? [];
        var enabled = decorations.Any(item => item.Location == TextDecorationLocation.Strikethrough);
        var updated = new TextDecorationCollection(
            decorations.Where(item => item.Location != TextDecorationLocation.Strikethrough));
        if (!enabled)
        {
            updated.Add(TextDecorations.Strikethrough[0]);
        }

        Editor.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, updated);
        NotifyContentChanged();
    }

    public void SetFontFamily(string family)
    {
        if (!string.IsNullOrWhiteSpace(family))
        {
            Editor.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily(family));
            NotifyContentChanged();
        }
    }

    public void SetFontSize(double points)
    {
        if (points is >= 4 and <= 200)
        {
            Editor.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, points * 96d / 72d);
            NotifyContentChanged();
        }
    }

    public void ChooseForegroundColor()
    {
        using var dialog = new Forms.ColorDialog { FullOpen = true, AnyColor = true, Color = System.Drawing.Color.Black };
        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            var color = Color.FromArgb(dialog.Color.A, dialog.Color.R, dialog.Color.G, dialog.Color.B);
            Editor.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, new SolidColorBrush(color));
            NotifyContentChanged();
        }
    }

    public void ChooseHighlightColor()
    {
        using var dialog = new Forms.ColorDialog { FullOpen = true, AnyColor = true, Color = System.Drawing.Color.Yellow };
        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            var color = Color.FromArgb(dialog.Color.A, dialog.Color.R, dialog.Color.G, dialog.Color.B);
            Editor.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, new SolidColorBrush(color));
            NotifyContentChanged();
        }
    }

    public void ClearHighlight()
    {
        Editor.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, Brushes.Transparent);
        NotifyContentChanged();
    }

    public void SetParagraphRole(ParagraphRole role)
    {
        var start = Editor.Selection.Start.Paragraph;
        var end = Editor.Selection.End.Paragraph;
        if (start is null)
        {
            return;
        }

        var current = start;
        while (current is not null)
        {
            current.Tag = role.ToString();
            ApplyRoleVisuals(current, role);
            if (current == end)
            {
                break;
            }
            current = current.NextBlock as Paragraph;
        }
        NotifyContentChanged();
    }

    private void ConfigurePage(PageContent page)
    {
        PageBorder.Width = page.Settings.WidthMm * DipPerMillimetre;
        PageBorder.MinHeight = page.Settings.HeightMm * DipPerMillimetre;
        PageBorder.Padding = new Thickness(
            page.Settings.MarginLeftMm * DipPerMillimetre,
            page.Settings.MarginTopMm * DipPerMillimetre,
            page.Settings.MarginRightMm * DipPerMillimetre,
            page.Settings.MarginBottomMm * DipPerMillimetre);
        try
        {
            PageBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(page.Settings.BackgroundHex));
        }
        catch
        {
            PageBorder.Background = Brushes.White;
        }
    }

    private void InsertCustomBlock(DocumentBlock block)
    {
        if (_page is null || _project is null)
        {
            return;
        }

        Flush();
        var domainBlocks = _page.Blocks;
        var insertionIndex = domainBlocks.Count;
        var paragraph = Editor.CaretPosition.Paragraph;
        if (paragraph is not null)
        {
            var blockIndex = FindRootBlockIndex(paragraph);
            if (blockIndex >= 0)
            {
                insertionIndex = blockIndex + 1;
            }
        }
        domainBlocks.Insert(insertionIndex, block);
        domainBlocks.Insert(insertionIndex + 1, ParagraphBlock.FromText(string.Empty));
        ReloadCurrentPage();
        NotifyContentChanged();
    }

    private int FindRootBlockIndex(Block block)
    {
        var root = block;
        while (root.Parent is Section section)
        {
            root = section;
        }

        var index = 0;
        foreach (var candidate in Editor.Document.Blocks)
        {
            if (candidate == root)
            {
                return index;
            }
            index++;
        }
        return -1;
    }

    private void Editor_OnTextChanged(object sender, TextChangedEventArgs eventArgs)
    {
        if (_suppressChanges)
        {
            return;
        }

        TryConvertMathMarker();
        NotifyContentChanged();
    }

    private void Editor_OnSelectionChanged(object sender, RoutedEventArgs eventArgs) => RaiseStatusChanged();

    private void Editor_OnPreviewKeyDown(object sender, KeyEventArgs eventArgs)
    {
        if (eventArgs.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None)
        {
            Editor.Selection.Text = "    ";
            Editor.CaretPosition = Editor.Selection.End;
            eventArgs.Handled = true;
        }
    }

    private void TryConvertMathMarker()
    {
        if (_convertingMath || _project is null)
        {
            return;
        }

        var paragraph = Editor.CaretPosition.Paragraph;
        if (paragraph is null || paragraph.Parent is not FlowDocument)
        {
            return;
        }

        var text = new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text.TrimEnd('\r', '\n');
        var match = Regex.Match(text, @"^\s*\$\$(?<latex>[\s\S]+)\$\$\s*$", RegexOptions.CultureInvariant);
        if (!match.Success || string.IsNullOrWhiteSpace(match.Groups["latex"].Value))
        {
            return;
        }

        _convertingMath = true;
        try
        {
            var math = new MathBlock { Latex = match.Groups["latex"].Value.Trim() };
            var control = new MathBlockControl(math, _messages);
            control.Changed += OnEmbeddedBlockChanged;
            control.DeleteRequested += OnDeleteBlockRequested;
            var container = new BlockUIContainer(control) { TextAlignment = TextAlignment.Center };
            Editor.Document.Blocks.InsertBefore(paragraph, container);
            Editor.Document.Blocks.Remove(paragraph);
            var trailing = new Paragraph(new Run(string.Empty));
            Editor.Document.Blocks.InsertAfter(container, trailing);
            Editor.CaretPosition = trailing.ContentStart;
        }
        finally
        {
            _convertingMath = false;
        }
    }

    private void OnEmbeddedBlockChanged(object? sender, EventArgs eventArgs) => NotifyContentChanged();

    private void OnDeleteBlockRequested(object? sender, EventArgs eventArgs)
    {
        if (sender is not FrameworkElement element)
        {
            return;
        }

        var container = Editor.Document.Blocks
            .OfType<BlockUIContainer>()
            .FirstOrDefault(candidate => ReferenceEquals(candidate.Child, element));

        if (container is not null)
        {
            Editor.Document.Blocks.Remove(container);
            NotifyContentChanged();
        }
    }

    private void ReloadCurrentPage()
    {
        if (_page is null || _project is null)
        {
            return;
        }

        _suppressChanges = true;
        try
        {
            ConfigurePage(_page);
            Editor.Document = _mapper.ToFlowDocument(_page, _project, OnEmbeddedBlockChanged, OnDeleteBlockRequested);
            SpellCheck.SetIsEnabled(Editor, _project.Document.Settings.SpellCheckEnabled);
            Editor.CaretPosition = Editor.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward)
                ?? Editor.Document.ContentEnd;
            Editor.Focus();
        }
        finally
        {
            _suppressChanges = false;
        }
    }

    private void NotifyContentChanged()
    {
        if (_suppressChanges)
        {
            return;
        }
        ContentChanged?.Invoke(this, EventArgs.Empty);
        RaiseStatusChanged();
    }

    private void RaiseStatusChanged()
    {
        var text = new TextRange(Editor.Document.ContentStart, Editor.Document.ContentEnd).Text;
        var characters = text.Count(character => !char.IsControl(character));
        var words = Regex.Count(text, @"\b[\p{L}\p{N}'’-]+\b", RegexOptions.CultureInvariant);
        StatusChanged?.Invoke(this, new EditorStatusChangedEventArgs(words, characters, _zoomFactor));
    }

    private static FlowDocument CreateEmptyDocument()
    {
        var document = new FlowDocument();
        document.Blocks.Add(new Paragraph(new Run(string.Empty)));
        return document;
    }

    private static void ApplyRoleVisuals(Paragraph paragraph, ParagraphRole role)
    {
        paragraph.ClearValue(TextElement.FontWeightProperty);
        paragraph.ClearValue(TextElement.FontStyleProperty);
        paragraph.ClearValue(TextElement.FontFamilyProperty);
        paragraph.ClearValue(TextElement.FontSizeProperty);
        paragraph.ClearValue(Block.BackgroundProperty);
        paragraph.ClearValue(Block.PaddingProperty);
        paragraph.TextAlignment = TextAlignment.Left;
        paragraph.Margin = new Thickness(0, 0, 0, 6);

        var content = new TextRange(paragraph.ContentStart, paragraph.ContentEnd);
        content.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily(TextStyle.DefaultFontFamily));
        content.ApplyPropertyValue(TextElement.FontSizeProperty, TextStyle.DefaultFontSizePt * 96d / 72d);
        content.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Normal);
        content.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Normal);

        switch (role)
        {
            case ParagraphRole.Title:
                content.ApplyPropertyValue(TextElement.FontSizeProperty, 24d * 96d / 72d);
                content.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Bold);
                paragraph.TextAlignment = TextAlignment.Center;
                paragraph.Margin = new Thickness(0, 0, 0, 18);
                break;
            case ParagraphRole.Heading1:
                content.ApplyPropertyValue(TextElement.FontSizeProperty, 18d * 96d / 72d);
                content.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Bold);
                paragraph.Margin = new Thickness(0, 14, 0, 8);
                break;
            case ParagraphRole.Heading2:
                content.ApplyPropertyValue(TextElement.FontSizeProperty, 15d * 96d / 72d);
                content.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Bold);
                paragraph.Margin = new Thickness(0, 10, 0, 6);
                break;
            case ParagraphRole.Heading3:
                content.ApplyPropertyValue(TextElement.FontSizeProperty, 12.5d * 96d / 72d);
                content.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.SemiBold);
                paragraph.Margin = new Thickness(0, 8, 0, 4);
                break;
            case ParagraphRole.Quote:
                content.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Italic);
                paragraph.Margin = new Thickness(18, 4, 6, 8);
                break;
            case ParagraphRole.Code:
                content.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily("Cascadia Mono"));
                paragraph.Background = Brushes.WhiteSmoke;
                paragraph.Padding = new Thickness(8);
                break;
            case ParagraphRole.Caption:
                content.ApplyPropertyValue(TextElement.FontSizeProperty, 9d * 96d / 72d);
                content.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Italic);
                paragraph.TextAlignment = TextAlignment.Center;
                break;
        }
    }
}
