using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MERD.Domain.Assets;
using MERD.Domain.Blocks;

namespace MERD.Wpf.Controls;

public sealed class ImageBlockControl : Border, IDocumentBlockControl
{
    private const double DipPerMillimetre = 96d / 25.4d;
    private readonly ImageBlock _block;
    private readonly System.Windows.Controls.Image _image;
    private readonly TextBox _caption;
    private readonly Grid _imageHost;
    private double _aspectRatio;

    public ImageBlockControl(ImageBlock block, ProjectAsset? asset)
    {
        _block = block;
        BlockId = block.Id;
        HorizontalAlignment = ToHorizontalAlignment(block.Alignment);
        BorderBrush = new SolidColorBrush(Color.FromRgb(175, 175, 175));
        BorderThickness = new Thickness(1);
        Background = Brushes.White;
        Padding = new Thickness(4);
        Margin = new Thickness(0, 5, 0, 5);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _imageHost = new Grid
        {
            Width = Math.Max(40, block.WidthMm * DipPerMillimetre),
            Height = Math.Max(40, block.HeightMm * DipPerMillimetre),
            Background = Brushes.Transparent,
            ClipToBounds = true
        };

        _image = new System.Windows.Controls.Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        _imageHost.Children.Add(_image);

        var thumb = new Thumb
        {
            Width = 13,
            Height = 13,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = System.Windows.Input.Cursors.SizeNWSE,
            Background = Brushes.DimGray,
            ToolTip = "Trascina per ridimensionare"
        };
        thumb.DragDelta += Resize;
        _imageHost.Children.Add(thumb);

        Grid.SetRow(_imageHost, 0);
        root.Children.Add(_imageHost);

        _caption = new TextBox
        {
            Text = block.Caption ?? string.Empty,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            FontSize = 10,
            Foreground = Brushes.DimGray,
            ToolTip = "Didascalia (facoltativa)",
            Margin = new Thickness(0, 4, 0, 0)
        };
        _caption.TextChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        Grid.SetRow(_caption, 1);
        root.Children.Add(_caption);

        Child = root;
        ContextMenu = CreateContextMenu();
        LoadImage(asset);
    }

    public Guid BlockId { get; }
    public event EventHandler? Changed;
    public event EventHandler? DeleteRequested;

    public DocumentBlock ToDomainBlock()
    {
        _block.WidthMm = _imageHost.Width / DipPerMillimetre;
        _block.HeightMm = _imageHost.Height / DipPerMillimetre;
        _block.Caption = string.IsNullOrWhiteSpace(_caption.Text) ? null : _caption.Text.Trim();
        _block.Alignment = FromHorizontalAlignment(HorizontalAlignment);
        return _block;
    }

    private void LoadImage(ProjectAsset? asset)
    {
        if (asset is null || asset.Data.Length == 0)
        {
            _image.Source = CreateMissingImage();
            _aspectRatio = _imageHost.Width / _imageHost.Height;
            return;
        }

        try
        {
            using var stream = new MemoryStream(asset.Data, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            _image.Source = bitmap;
            _aspectRatio = bitmap.PixelHeight > 0 ? (double)bitmap.PixelWidth / bitmap.PixelHeight : 1d;

            if (_block.PreserveAspectRatio && _block.HeightMm <= 0)
            {
                _imageHost.Height = _imageHost.Width / _aspectRatio;
            }
        }
        catch
        {
            _image.Source = CreateMissingImage();
            _aspectRatio = _imageHost.Width / _imageHost.Height;
        }
    }

    private void Resize(object sender, DragDeltaEventArgs eventArgs)
    {
        var width = Math.Max(40, _imageHost.Width + eventArgs.HorizontalChange);
        var height = Math.Max(40, _imageHost.Height + eventArgs.VerticalChange);
        if (_block.PreserveAspectRatio && _aspectRatio > 0)
        {
            if (Math.Abs(eventArgs.HorizontalChange) >= Math.Abs(eventArgs.VerticalChange))
            {
                height = width / _aspectRatio;
            }
            else
            {
                width = height * _aspectRatio;
            }
        }

        _imageHost.Width = Math.Min(width, 680);
        _imageHost.Height = Math.Min(height, 900);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private ContextMenu CreateContextMenu()
    {
        var menu = new ContextMenu();
        var preserve = new MenuItem
        {
            Header = "Mantieni proporzioni",
            IsCheckable = true,
            IsChecked = _block.PreserveAspectRatio
        };
        preserve.Click += (_, _) =>
        {
            _block.PreserveAspectRatio = preserve.IsChecked;
            Changed?.Invoke(this, EventArgs.Empty);
        };

        var alignLeft = new MenuItem { Header = "Allinea a sinistra" };
        alignLeft.Click += (_, _) => SetAlignment(HorizontalAlignment.Left);
        var alignCenter = new MenuItem { Header = "Centra" };
        alignCenter.Click += (_, _) => SetAlignment(HorizontalAlignment.Center);
        var alignRight = new MenuItem { Header = "Allinea a destra" };
        alignRight.Click += (_, _) => SetAlignment(HorizontalAlignment.Right);
        var delete = new MenuItem { Header = "Elimina immagine" };
        delete.Click += (_, _) => DeleteRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(preserve);
        menu.Items.Add(new Separator());
        menu.Items.Add(alignLeft);
        menu.Items.Add(alignCenter);
        menu.Items.Add(alignRight);
        menu.Items.Add(new Separator());
        menu.Items.Add(delete);
        return menu;
    }

    private void SetAlignment(HorizontalAlignment alignment)
    {
        HorizontalAlignment = alignment;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static ImageSource CreateMissingImage()
    {
        var drawing = new DrawingGroup();
        using var context = drawing.Open();
        context.DrawRectangle(Brushes.Gainsboro, new Pen(Brushes.Gray, 1), new Rect(0, 0, 240, 120));
        context.DrawLine(new Pen(Brushes.Gray, 2), new Point(0, 0), new Point(240, 120));
        context.DrawLine(new Pen(Brushes.Gray, 2), new Point(240, 0), new Point(0, 120));
        return new DrawingImage(drawing);
    }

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
