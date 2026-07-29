using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using MERD.Domain.Blocks;

namespace MERD.Wpf.Controls;

public sealed class DrawingBlockControl : Border, IDocumentBlockControl
{
    private const double DipPerMillimetre = 96d / 25.4d;
    private readonly DrawingBlock _block;
    private readonly InkCanvas _canvas;
    private readonly Grid _canvasHost;
    private bool _loadingStrokes;

    public DrawingBlockControl(DrawingBlock block)
    {
        _block = block;
        BlockId = block.Id;
        HorizontalAlignment = ToHorizontalAlignment(block.Alignment);
        BorderBrush = Brushes.Gray;
        BorderThickness = new Thickness(1);
        Background = Brushes.White;
        Margin = new Thickness(0, 5, 0, 5);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Background = new SolidColorBrush(Color.FromRgb(238, 238, 238)),
            Height = 27
        };
        toolbar.Children.Add(CreateButton("Penna", (_, _) => SetPenMode(), "Disegna a mano libera"));
        toolbar.Children.Add(CreateButton("Gomma", (_, _) => _canvas.EditingMode = InkCanvasEditingMode.EraseByStroke, "Cancella interi tratti"));
        toolbar.Children.Add(CreateButton("Pulisci", (_, _) => { _canvas.Strokes.Clear(); Changed?.Invoke(this, EventArgs.Empty); }, "Cancella il disegno"));
        toolbar.Children.Add(CreateButton("×", (_, _) => DeleteRequested?.Invoke(this, EventArgs.Empty), "Elimina il box"));
        Grid.SetRow(toolbar, 0);
        root.Children.Add(toolbar);

        _canvasHost = new Grid
        {
            Width = Math.Max(120, block.WidthMm * DipPerMillimetre),
            Height = Math.Max(80, block.HeightMm * DipPerMillimetre),
            Background = ParseBrush(block.BackgroundHex)
        };
        _canvas = new InkCanvas
        {
            Background = Brushes.Transparent,
            EditingMode = InkCanvasEditingMode.Ink,
            DefaultDrawingAttributes = new DrawingAttributes
            {
                Color = Colors.Black,
                Width = 2.5,
                Height = 2.5,
                FitToCurve = true,
                StylusTip = StylusTip.Ellipse
            }
        };
        _canvasHost.Children.Add(_canvas);

        var thumb = new Thumb
        {
            Width = 13,
            Height = 13,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = Brushes.DimGray,
            Cursor = Cursors.SizeNWSE,
            ToolTip = "Ridimensiona box"
        };
        thumb.DragDelta += (_, args) =>
        {
            _canvasHost.Width = Math.Clamp(_canvasHost.Width + args.HorizontalChange, 120, 690);
            _canvasHost.Height = Math.Clamp(_canvasHost.Height + args.VerticalChange, 80, 900);
            Changed?.Invoke(this, EventArgs.Empty);
        };
        _canvasHost.Children.Add(thumb);
        Grid.SetRow(_canvasHost, 1);
        root.Children.Add(_canvasHost);

        Child = root;
        _canvas.Strokes.StrokesChanged += (_, _) =>
        {
            if (!_loadingStrokes)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        };
        Loaded += (_, _) => LoadStrokes();
        ContextMenu = CreateContextMenu();
    }

    public Guid BlockId { get; }
    public event EventHandler? Changed;
    public event EventHandler? DeleteRequested;

    public DocumentBlock ToDomainBlock()
    {
        var width = Math.Max(1d, _canvas.ActualWidth);
        var height = Math.Max(1d, _canvas.ActualHeight);
        _block.WidthMm = _canvasHost.Width / DipPerMillimetre;
        _block.HeightMm = _canvasHost.Height / DipPerMillimetre;
        _block.Alignment = FromHorizontalAlignment(HorizontalAlignment);
        _block.Strokes = _canvas.Strokes.Select(stroke => new DrawingStroke
        {
            ColorHex = ToHex(stroke.DrawingAttributes.Color),
            ThicknessMm = stroke.DrawingAttributes.Width / DipPerMillimetre,
            Points = stroke.StylusPoints.Select(point => new NormalizedPoint(point.X / width, point.Y / height).Clamp()).ToList()
        }).ToList();
        return _block;
    }

    private void LoadStrokes()
    {
        if (_canvas.Strokes.Count != 0 || _block.Strokes.Count == 0)
        {
            return;
        }

        var width = Math.Max(1d, _canvas.ActualWidth);
        var height = Math.Max(1d, _canvas.ActualHeight);
        _loadingStrokes = true;
        try
        {
            foreach (var source in _block.Strokes.Where(stroke => stroke.Points.Count > 1))
            {
                var points = new StylusPointCollection(source.Points.Select(point => new StylusPoint(point.X * width, point.Y * height)));
                var stroke = new Stroke(points)
                {
                    DrawingAttributes = new DrawingAttributes
                    {
                        Color = ParseColor(source.ColorHex),
                        Width = Math.Max(0.5, source.ThicknessMm * DipPerMillimetre),
                        Height = Math.Max(0.5, source.ThicknessMm * DipPerMillimetre),
                        FitToCurve = true,
                        StylusTip = StylusTip.Ellipse
                    }
                };
                _canvas.Strokes.Add(stroke);
            }
        }
        finally
        {
            _loadingStrokes = false;
        }
    }

    private void SetPenMode()
    {
        _canvas.EditingMode = InkCanvasEditingMode.Ink;
        _canvas.DefaultDrawingAttributes.Color = Colors.Black;
    }

    private static Button CreateButton(string content, RoutedEventHandler handler, string toolTip)
    {
        var button = new Button { Content = content, Height = 23, MinWidth = 42, ToolTip = toolTip, Margin = new Thickness(1, 1, 0, 1) };
        button.Click += handler;
        return button;
    }

    private ContextMenu CreateContextMenu()
    {
        var menu = new ContextMenu();
        var left = new MenuItem { Header = "Allinea a sinistra" };
        left.Click += (_, _) => SetAlignment(HorizontalAlignment.Left);
        var center = new MenuItem { Header = "Centra" };
        center.Click += (_, _) => SetAlignment(HorizontalAlignment.Center);
        var right = new MenuItem { Header = "Allinea a destra" };
        right.Click += (_, _) => SetAlignment(HorizontalAlignment.Right);
        var delete = new MenuItem { Header = "Elimina box" };
        delete.Click += (_, _) => DeleteRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(left);
        menu.Items.Add(center);
        menu.Items.Add(right);
        menu.Items.Add(new Separator());
        menu.Items.Add(delete);
        return menu;
    }

    private void SetAlignment(HorizontalAlignment alignment)
    {
        HorizontalAlignment = alignment;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static Brush ParseBrush(string value) => new SolidColorBrush(ParseColor(value));

    private static Color ParseColor(string value)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(value);
        }
        catch
        {
            return Colors.White;
        }
    }

    private static string ToHex(Color color) => $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";

    private static HorizontalAlignment ToHorizontalAlignment(BlockAlignment alignment) => alignment switch
    {
        BlockAlignment.Left => HorizontalAlignment.Left,
        BlockAlignment.Right => HorizontalAlignment.Right,
        BlockAlignment.Stretch => HorizontalAlignment.Stretch,
        _ => HorizontalAlignment.Center
    };

    private static BlockAlignment FromHorizontalAlignment(HorizontalAlignment alignment) => alignment switch
    {
        HorizontalAlignment.Left => BlockAlignment.Left,
        HorizontalAlignment.Right => BlockAlignment.Right,
        HorizontalAlignment.Stretch => BlockAlignment.Stretch,
        _ => BlockAlignment.Center
    };
}
