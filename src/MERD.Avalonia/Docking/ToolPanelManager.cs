using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using MERD.UI.Contracts;
using Avalonia.Threading;
using MERD.Application.Abstractions;

namespace MERD.Avalonia.Docking;

public enum ToolPanelPlacement
{
    Left = 0,
    Right = 1,
    Bottom = 2,
    Floating = 3,
    Hidden = 4,
    Top = 5
}

public sealed class ToolPanelManager : IDisposable
{
    private readonly Window _owner;
    private readonly ToolPanelHost _leftHost;
    private readonly ToolPanelHost _topHost;
    private readonly ToolPanelHost _rightHost;
    private readonly ToolPanelHost _bottomHost;
    private readonly Panel _parkingHost;
    private readonly ColumnDefinition _leftColumn;
    private readonly ColumnDefinition _leftSplitterColumn;
    private readonly ColumnDefinition _rightSplitterColumn;
    private readonly ColumnDefinition _rightColumn;
    private readonly RowDefinition _topRow;
    private readonly RowDefinition _topSplitterRow;
    private readonly RowDefinition _bottomSplitterRow;
    private readonly RowDefinition _bottomRow;
    private readonly Dictionary<string, ToolPanelRegistration> _panels = new(StringComparer.Ordinal);
    private readonly ToolPanelLayoutStore _store;
    private bool _initialized;
    private bool _disposed;

    public ToolPanelManager(
        Window owner,
        ToolPanelHost leftHost,
        ToolPanelHost topHost,
        ToolPanelHost rightHost,
        ToolPanelHost bottomHost,
        Panel parkingHost,
        ColumnDefinition leftColumn,
        ColumnDefinition leftSplitterColumn,
        ColumnDefinition rightSplitterColumn,
        ColumnDefinition rightColumn,
        RowDefinition topRow,
        RowDefinition topSplitterRow,
        RowDefinition bottomSplitterRow,
        RowDefinition bottomRow,
        IErrorHandler errors)
    {
        _owner = owner;
        _leftHost = leftHost;
        _topHost = topHost;
        _rightHost = rightHost;
        _bottomHost = bottomHost;
        _parkingHost = parkingHost;
        _leftColumn = leftColumn;
        _leftSplitterColumn = leftSplitterColumn;
        _rightSplitterColumn = rightSplitterColumn;
        _rightColumn = rightColumn;
        _topRow = topRow;
        _topSplitterRow = topSplitterRow;
        _bottomSplitterRow = bottomSplitterRow;
        _bottomRow = bottomRow;
        _store = new ToolPanelLayoutStore(errors);

        _leftHost.ActionRequested += OnHostActionRequested;
        _topHost.ActionRequested += OnHostActionRequested;
        _rightHost.ActionRequested += OnHostActionRequested;
        _bottomHost.ActionRequested += OnHostActionRequested;
    }

    public event EventHandler? LayoutChanged;

    public void Register(
        string id,
        string title,
        Control content,
        IDisposable lifetime,
        ToolPanelPlacement defaultPlacement,
        double defaultSize)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(lifetime);
        if (_panels.ContainsKey(id))
        {
            throw new InvalidOperationException($"Tool panel '{id}' is already registered.");
        }

        _panels.Add(id, new ToolPanelRegistration(
            id, title, content, lifetime, defaultPlacement, defaultPlacement, defaultSize));
    }

    public void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        var saved = _store.Load();
        foreach (var panel in _panels.Values)
        {
            if (saved.TryGetValue(panel.Id, out var state))
            {
                panel.Size = SanitizePanelSize(state.Size, panel.Size);
                panel.LastDockedPlacement = state.LastDockedPlacement is ToolPanelPlacement.Left or ToolPanelPlacement.Top or ToolPanelPlacement.Right or ToolPanelPlacement.Bottom
                    ? state.LastDockedPlacement
                    : panel.DefaultPlacement;
                panel.FloatingBounds = state.FloatingBounds;
                var placement = IsValidPlacement(state.Placement) ? state.Placement : panel.DefaultPlacement;
                Place(panel, placement, save: false, force: true);
            }
            else
            {
                Place(panel, panel.DefaultPlacement, save: false, force: true);
            }
        }

        UpdateGrid();
        SaveLayout();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool IsVisible(string id)
        => _panels.TryGetValue(id, out var panel) && panel.Placement != ToolPanelPlacement.Hidden;

    public ToolPanelPlacement GetPlacement(string id)
        => _panels.TryGetValue(id, out var panel) ? panel.Placement : ToolPanelPlacement.Hidden;

    public void Toggle(string id)
    {
        if (!_panels.TryGetValue(id, out var panel)) return;
        if (panel.Placement == ToolPanelPlacement.Hidden)
        {
            Show(id);
        }
        else
        {
            Hide(id);
        }
    }

    public void Show(string id)
    {
        if (!_panels.TryGetValue(id, out var panel))
        {
            return;
        }

        if (panel.Placement != ToolPanelPlacement.Hidden)
        {
            if (panel.Placement == ToolPanelPlacement.Floating)
            {
                panel.FloatingWindow?.Activate();
            }
            else
            {
                HostFor(panel.Placement)?.Activate(id);
            }
            return;
        }

        Place(panel, panel.LastDockedPlacement, save: true);
        HostFor(panel.LastDockedPlacement)?.Activate(id);
    }

    public void Hide(string id)
    {
        if (_panels.TryGetValue(id, out var panel))
        {
            Place(panel, ToolPanelPlacement.Hidden, save: true);
        }
    }

    public void ResetLayout()
    {
        foreach (var panel in _panels.Values)
        {
            panel.Size = panel.DefaultSize;
            panel.LastDockedPlacement = panel.DefaultPlacement;
            panel.FloatingBounds = null;
            Place(panel, panel.DefaultPlacement, save: false, force: true);
        }
        UpdateGrid();
        SaveLayout();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    public void PrepareOwnerClose()
    {
        foreach (var panel in _panels.Values)
        {
            CaptureCurrentSize(panel);
            if (panel.FloatingWindow is { } floating)
            {
                panel.FloatingBounds = ReadBounds(floating);
                floating.AllowManagerClose = true;
            }
        }

        SaveLayout();
    }

    private void OnHostActionRequested(object? sender, ToolPanelActionEventArgs e)
    {
        if (!_panels.TryGetValue(e.PanelId, out var panel)) return;
        var placement = e.Action switch
        {
            ToolPanelAction.DockLeft => ToolPanelPlacement.Left,
            ToolPanelAction.DockTop => ToolPanelPlacement.Top,
            ToolPanelAction.DockRight => ToolPanelPlacement.Right,
            ToolPanelAction.DockBottom => ToolPanelPlacement.Bottom,
            ToolPanelAction.Detach => ToolPanelPlacement.Floating,
            _ => ToolPanelPlacement.Hidden
        };
        Place(panel, placement, save: true);
    }

    private void Place(
        ToolPanelRegistration panel,
        ToolPanelPlacement placement,
        bool save,
        bool force = false)
    {
        if (!force && panel.Placement == placement && placement != ToolPanelPlacement.Hidden)
        {
            if (placement == ToolPanelPlacement.Floating)
            {
                panel.FloatingWindow?.Activate();
            }
            else
            {
                HostFor(placement)?.Activate(panel.Id);
            }
            return;
        }

        CaptureCurrentSize(panel);
        var wasHidden = panel.Placement == ToolPanelPlacement.Hidden;
        if (placement == ToolPanelPlacement.Hidden && panel.Content is IToolPanelVisibilityAware hidingAware)
        {
            hidingAware.OnPanelHiding();
        }

        IDisposable? reparenting = null;
        if ((panel.Placement != ToolPanelPlacement.Hidden || panel.IsParked)
            && panel.Content is IToolPanelReparentingAware reparentingAware)
        {
            reparenting = reparentingAware.BeginReparenting();
        }

        try
        {
            Detach(panel);

            if (placement is ToolPanelPlacement.Left or ToolPanelPlacement.Top or ToolPanelPlacement.Right or ToolPanelPlacement.Bottom)
            {
                panel.LastDockedPlacement = placement;
                HostFor(placement)!.AddPanel(panel.Id, panel.Title, panel.Content);
            }
            else if (placement == ToolPanelPlacement.Floating)
            {
                panel.FloatingWindow = CreateFloatingWindow(panel);
                panel.FloatingWindow.Show(_owner);
            }
            else if (placement == ToolPanelPlacement.Hidden)
            {
                _parkingHost.Children.Add(panel.Content);
                panel.IsParked = true;
            }
        }
        finally
        {
            reparenting?.Dispose();
        }

        panel.Placement = placement;
        if (wasHidden && placement != ToolPanelPlacement.Hidden && panel.Content is IToolPanelVisibilityAware shownAware)
        {
            shownAware.OnPanelShown();
        }
        UpdateGrid();
        if (save) SaveLayout();
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Detach(ToolPanelRegistration panel)
    {
        if (panel.IsParked)
        {
            _parkingHost.Children.Remove(panel.Content);
            panel.IsParked = false;
        }

        _leftHost.RemovePanel(panel.Id);
        _topHost.RemovePanel(panel.Id);
        _rightHost.RemovePanel(panel.Id);
        _bottomHost.RemovePanel(panel.Id);

        if (panel.FloatingWindow is { } floating)
        {
            panel.FloatingBounds = ReadBounds(floating);
            floating.AllowManagerClose = true;
            floating.DetachContent();
            floating.Close();
            panel.FloatingWindow = null;
        }
    }

    private FloatingToolPanelWindow CreateFloatingWindow(ToolPanelRegistration panel)
    {
        var bounds = panel.FloatingBounds;
        var width = bounds is { } savedBounds && double.IsFinite(savedBounds.Width) && savedBounds.Width > 260
            ? Math.Max(savedBounds.Width, 260)
            : Math.Max(panel.Size, 340);
        var height = bounds is { } savedHeight && double.IsFinite(savedHeight.Height) && savedHeight.Height > 220
            ? Math.Max(savedHeight.Height, 220)
            : 520;
        var window = new FloatingToolPanelWindow(panel.Id, panel.Title, panel.Content)
        {
            Width = width,
            Height = height
        };
        if (bounds is { } value
            && value.X is { } x
            && value.Y is { } y
            && double.IsFinite(x)
            && double.IsFinite(y)
            && x >= int.MinValue
            && x <= int.MaxValue
            && y >= int.MinValue
            && y <= int.MaxValue)
        {
            window.Position = new PixelPoint((int)x, (int)y);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        window.ActionRequested += (_, args) =>
        {
            if (!_panels.TryGetValue(panel.Id, out var current)) return;
            var target = args.Action switch
            {
                ToolPanelAction.DockLeft => ToolPanelPlacement.Left,
                ToolPanelAction.DockTop => ToolPanelPlacement.Top,
                ToolPanelAction.DockRight => ToolPanelPlacement.Right,
                ToolPanelAction.DockBottom => ToolPanelPlacement.Bottom,
                _ => ToolPanelPlacement.Hidden
            };
            Place(current, target, save: true);
        };
        window.UserClosing += (_, _) =>
            Dispatcher.UIThread.Post(() =>
            {
                if (_panels.TryGetValue(panel.Id, out var current) && current.Placement == ToolPanelPlacement.Floating)
                {
                    Place(current, ToolPanelPlacement.Hidden, save: true);
                }
            });
        return window;
    }

    private void CaptureCurrentSize(ToolPanelRegistration panel)
    {
        panel.Size = panel.Placement switch
        {
            ToolPanelPlacement.Left when _leftHost.Bounds.Width > 80 => _leftHost.Bounds.Width,
            ToolPanelPlacement.Top when _topHost.Bounds.Height > 80 => _topHost.Bounds.Height,
            ToolPanelPlacement.Right when _rightHost.Bounds.Width > 80 => _rightHost.Bounds.Width,
            ToolPanelPlacement.Bottom when _bottomHost.Bounds.Height > 80 => _bottomHost.Bounds.Height,
            _ => panel.Size
        };
    }

    private void UpdateGrid()
    {
        var leftPanels = _panels.Values.Where(panel => panel.Placement == ToolPanelPlacement.Left).ToArray();
        var topPanels = _panels.Values.Where(panel => panel.Placement == ToolPanelPlacement.Top).ToArray();
        var rightPanels = _panels.Values.Where(panel => panel.Placement == ToolPanelPlacement.Right).ToArray();
        var bottomPanels = _panels.Values.Where(panel => panel.Placement == ToolPanelPlacement.Bottom).ToArray();

        _leftColumn.MinWidth = leftPanels.Length == 0 ? 0 : 180;
        _leftColumn.Width = leftPanels.Length == 0 ? new GridLength(0) : new GridLength(leftPanels.Max(panel => panel.Size));
        _leftSplitterColumn.Width = leftPanels.Length == 0 ? new GridLength(0) : new GridLength(5);

        _rightSplitterColumn.Width = rightPanels.Length == 0 ? new GridLength(0) : new GridLength(5);
        _rightColumn.MinWidth = rightPanels.Length == 0 ? 0 : 180;
        _rightColumn.Width = rightPanels.Length == 0 ? new GridLength(0) : new GridLength(rightPanels.Max(panel => panel.Size));

        _topRow.MinHeight = topPanels.Length == 0 ? 0 : 120;
        _topRow.Height = topPanels.Length == 0 ? new GridLength(0) : new GridLength(topPanels.Max(panel => panel.Size));
        _topSplitterRow.Height = topPanels.Length == 0 ? new GridLength(0) : new GridLength(5);

        _bottomSplitterRow.Height = bottomPanels.Length == 0 ? new GridLength(0) : new GridLength(5);
        _bottomRow.MinHeight = bottomPanels.Length == 0 ? 0 : 140;
        _bottomRow.Height = bottomPanels.Length == 0 ? new GridLength(0) : new GridLength(bottomPanels.Max(panel => panel.Size));
    }

    private static double SanitizePanelSize(double value, double fallback)
        => double.IsFinite(value) ? Math.Max(value, 120) : fallback;

    private static bool IsValidPlacement(ToolPanelPlacement placement)
        => placement is ToolPanelPlacement.Left or ToolPanelPlacement.Top or ToolPanelPlacement.Right
            or ToolPanelPlacement.Bottom or ToolPanelPlacement.Floating or ToolPanelPlacement.Hidden;

    private ToolPanelHost? HostFor(ToolPanelPlacement placement) => placement switch
    {
        ToolPanelPlacement.Left => _leftHost,
        ToolPanelPlacement.Top => _topHost,
        ToolPanelPlacement.Right => _rightHost,
        ToolPanelPlacement.Bottom => _bottomHost,
        _ => null
    };

    private void SaveLayout()
    {
        var state = _panels.Values.ToDictionary(
            panel => panel.Id,
            panel => new ToolPanelState
            {
                Placement = panel.Placement,
                LastDockedPlacement = panel.LastDockedPlacement,
                Size = panel.Size,
                FloatingBounds = panel.FloatingWindow is null ? panel.FloatingBounds : ReadBounds(panel.FloatingWindow)
            },
            StringComparer.Ordinal);
        _store.Save(state);
    }

    private static FloatingBounds ReadBounds(Window window)
        => new(window.Position.X, window.Position.Y, window.Bounds.Width, window.Bounds.Height);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var panel in _panels.Values)
        {
            CaptureCurrentSize(panel);
        }
        SaveLayout();
        _leftHost.ActionRequested -= OnHostActionRequested;
        _topHost.ActionRequested -= OnHostActionRequested;
        _rightHost.ActionRequested -= OnHostActionRequested;
        _bottomHost.ActionRequested -= OnHostActionRequested;
        foreach (var panel in _panels.Values)
        {
            Detach(panel);
            panel.Lifetime.Dispose();
        }
    }

    private sealed class ToolPanelRegistration(
        string id,
        string title,
        Control content,
        IDisposable lifetime,
        ToolPanelPlacement defaultPlacement,
        ToolPanelPlacement lastDockedPlacement,
        double defaultSize)
    {
        public string Id { get; } = id;
        public string Title { get; } = title;
        public Control Content { get; } = content;
        public IDisposable Lifetime { get; } = lifetime;
        public ToolPanelPlacement DefaultPlacement { get; } = defaultPlacement;
        public ToolPanelPlacement LastDockedPlacement { get; set; } = lastDockedPlacement;
        public ToolPanelPlacement Placement { get; set; } = ToolPanelPlacement.Hidden;
        public double DefaultSize { get; } = defaultSize;
        public double Size { get; set; } = defaultSize;
        public FloatingBounds? FloatingBounds { get; set; }
        public FloatingToolPanelWindow? FloatingWindow { get; set; }
        public bool IsParked { get; set; }
    }
}

public readonly record struct FloatingBounds(double? X, double? Y, double Width, double Height);

public sealed class ToolPanelState
{
    public ToolPanelPlacement Placement { get; set; }
    public ToolPanelPlacement LastDockedPlacement { get; set; }
    public double Size { get; set; }
    public FloatingBounds? FloatingBounds { get; set; }
}

internal sealed class ToolPanelLayoutStore(IErrorHandler errors)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MERD",
        "workspace-layout.json");

    public Dictionary<string, ToolPanelState> Load()
    {
        try
        {
            if (!File.Exists(_path)) return new(StringComparer.Ordinal);
            var info = new FileInfo(_path);
            if (info.Length > 1024L * 1024L)
            {
                throw new InvalidDataException("The workspace layout file is too large.");
            }
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<Dictionary<string, ToolPanelState>>(json, JsonOptions)
                ?? new Dictionary<string, ToolPanelState>(StringComparer.Ordinal);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            errors.Report(exception, "load workspace panel layout", notifyUser: false);
            return new Dictionary<string, ToolPanelState>(StringComparer.Ordinal);
        }
    }

    public void Save(IReadOnlyDictionary<string, ToolPanelState> state)
    {
        try
        {
            var directory = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(directory);
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            errors.Report(exception, "save workspace panel layout", notifyUser: false);
        }
    }
}
