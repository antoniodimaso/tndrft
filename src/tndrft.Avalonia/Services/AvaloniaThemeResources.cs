using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace tndrft.Avalonia.Services;

internal sealed class AvaloniaThemeResources(IResourceDictionary resources, Dispatcher dispatcher)
{
    internal Dispatcher Dispatcher { get; } = dispatcher;

    public Action Prepare(ResolvedThemePalette palette)
    {
        Dispatcher.VerifyAccess();
        var brushes = palette.CoreColors.Keys.ToDictionary(
            key => key, key => GetRequiredSolidBrush(resources, key), StringComparer.Ordinal);
        _ = GetRequiredResource<FontFamily>(resources, "UiFontFamily");
        _ = GetRequiredResource<CornerRadius>(resources, "ControlCornerRadius");
        var transparent = GetRequiredSolidBrush(resources, "TransparentBrush");

        var colors = palette.CoreColors.ToDictionary(
            pair => pair.Key, pair => Color.Parse(pair.Value), StringComparer.Ordinal);
        var fontFamily = new FontFamily(palette.FontFamily);
        var cornerRadius = new CornerRadius(palette.CornerRadius);
        var mutableBrushes = brushes.ToDictionary(
            pair => pair.Key,
            pair => pair.Value as SolidColorBrush ?? new SolidColorBrush(colors[pair.Key]),
            StringComparer.Ordinal);
        return () =>
        {
            Dispatcher.VerifyAccess();
            foreach (var (key, brush) in mutableBrushes)
            {
                if (ReferenceEquals(brush, brushes[key])) brush.Color = colors[key];
                else resources[key] = brush;
            }
            resources["UiFontFamily"] = fontFamily;
            resources["ControlCornerRadius"] = cornerRadius;
            ApplyFluentResourceAliases(resources, mutableBrushes, transparent);
        };
    }

    private static void ApplyFluentResourceAliases(
        IResourceDictionary resources, Dictionary<string, SolidColorBrush> brushes, ISolidColorBrush transparent)
    {
        var selection = brushes["SelectionBrush"];
        var panelTabAccent = brushes["PanelTabAccentBrush"];
        var selectionText = brushes["SelectionTextBrush"];
        var surface = brushes["SurfaceBrush"];
        var input = brushes["InputBrush"];
        var border = brushes["ControlOutlineBrush"];
        var text = brushes["TextBrush"];
        var muted = brushes["MutedTextBrush"];

        SetSystemAccentColors(resources, selection.Color);

        SetAliases(resources, SelectionAliases, selection);

        SetAliases(resources, SelectionTextAliases, selectionText);

        SetAliases(resources, SurfaceAliases, surface);

        SetAliases(resources, InputAliases, input);

        SetAliases(resources, BorderAliases, border);

        SetAliases(resources, TextAliases, text);

        SetAliases(resources, MutedAliases, muted);

        resources["ChromeBrush"] = brushes["CommandBarBrush"];
        resources["ChromeControlBrush"] = brushes["CommandControlBrush"];
        SetAliases(resources, DockWorkspaceAliases, brushes["WorkspaceBrush"]);
        SetAliases(resources, DockAccentAliases, selection);
        SetAliases(resources, DockPanelTabAccentAliases, panelTabAccent);
        SetAliases(resources, DockSurfaceAliases, surface);
        SetAliases(resources, DockHeaderAliases, brushes["PanelHeaderBrush"]);
        SetAliases(resources, DockActiveSurfaceAliases, brushes["PanelHeaderBrush"]);
        SetAliases(resources, DockBorderAliases, transparent);
        SetAliases(resources, DockTextAliases, text);
        SetAliases(resources, DockMutedAliases, muted);
    }

    private static void SetSystemAccentColors(global::Avalonia.Controls.IResourceDictionary resources, Color color)
    {
        foreach (var key in SystemAccentColors)
        {
            resources[key] = color;
        }
    }

    private static void SetAliases(global::Avalonia.Controls.IResourceDictionary resources, IEnumerable<string> keys, IBrush brush)
    {
        foreach (var key in keys)
        {
            resources[key] = brush;
        }
    }

    private static ISolidColorBrush GetRequiredSolidBrush(
        global::Avalonia.Controls.IResourceDictionary resources,
        string key)
        => GetRequiredResource<ISolidColorBrush>(resources, key);

    private static T GetRequiredResource<T>(
        global::Avalonia.Controls.IResourceDictionary resources,
        string key)
        => resources.TryGetResource(key, null, out var resource) && resource is T typed
            ? typed
            : throw new ThemeContractException(
                $"Required theme resource '{key}' is missing or is not a {typeof(T).Name}.");

    private static readonly string[] SystemAccentColors =
    [
        "SystemAccentColor", "SystemAccentColorLight1", "SystemAccentColorLight2",
        "SystemAccentColorLight3", "SystemAccentColorDark1", "SystemAccentColorDark2",
        "SystemAccentColorDark3"
    ];

    private static readonly string[] SelectionAliases =
    [
        "SystemControlHighlightAccentBrush", "SystemControlForegroundAccentBrush",
        "SystemControlBackgroundAccentBrush", "SystemControlHighlightListAccentLowBrush",
        "SystemControlHighlightListAccentMediumBrush", "SystemControlHighlightListAccentHighBrush",
        "SystemControlHighlightBaseLowBrush", "SystemControlHighlightBaseMediumLowBrush",
        "SystemControlHighlightBaseMediumBrush", "SystemControlHighlightBaseHighBrush"
    ];

    private static readonly string[] SelectionTextAliases =
    ["SystemControlForegroundAltHighBrush", "SystemControlForegroundChromeWhiteBrush"];

    private static readonly string[] SurfaceAliases =
    [
        "SystemControlBackgroundAltHighBrush", "SystemControlBackgroundAltMediumHighBrush",
        "SystemControlBackgroundAltMediumBrush", "SystemControlBackgroundAltMediumLowBrush",
        "SystemControlBackgroundAltLowBrush", "SystemControlBackgroundBaseHighBrush",
        "SystemControlBackgroundBaseMediumHighBrush", "SystemControlBackgroundBaseMediumBrush",
        "SystemControlBackgroundBaseMediumLowBrush", "SystemControlBackgroundBaseLowBrush",
        "SystemControlBackgroundChromeWhiteBrush", "SystemControlBackgroundChromeMediumLowBrush",
        "SystemControlDisabledBaseLowBrush"
    ];

    private static readonly string[] InputAliases =
    ["TextControlBackground", "TextControlBackgroundFocused", "TextControlBackgroundPointerOver"];

    private static readonly string[] BorderAliases =
    [
        "SystemControlBorderBaseLowBrush", "SystemControlBorderBaseMediumLowBrush",
        "SystemControlBorderBaseMediumBrush", "SystemControlBorderBaseMediumHighBrush",
        "SystemControlBorderBaseHighBrush", "SystemControlBorderChromeBlackLowBrush",
        "SystemControlBorderChromeBlackMediumLowBrush", "SystemControlBorderChromeBlackMediumBrush",
        "SystemControlBorderChromeBlackHighBrush"
    ];

    private static readonly string[] TextAliases =
    ["SystemControlForegroundBaseHighBrush", "SystemControlForegroundChromeBlackHighBrush"];

    private static readonly string[] MutedAliases =
    [
        "SystemControlForegroundBaseMediumHighBrush", "SystemControlForegroundBaseMediumBrush",
        "SystemControlForegroundBaseMediumLowBrush", "SystemControlForegroundBaseLowBrush",
        "SystemControlDisabledBaseMediumLowBrush", "SystemControlDisabledBaseMediumBrush",
        "SystemControlDisabledChromeDisabledLowBrush"
    ];

    private static readonly string[] DockWorkspaceAliases =
    ["DockThemeBackgroundBrush", "DockSurfaceWorkbenchBrush"];

    private static readonly string[] DockAccentAliases =
    ["DockThemeAccentBrush"];

    private static readonly string[] DockPanelTabAccentAliases =
    ["DockTabActiveIndicatorBrush", "DockTabActiveForegroundBrush"];

    private static readonly string[] DockSurfaceAliases =
    ["DockSurfacePanelBrush", "DockTabBackgroundBrush"];

    private static readonly string[] DockHeaderAliases =
    ["DockSurfaceHeaderBrush"];

    private static readonly string[] DockActiveSurfaceAliases =
    ["DockSurfaceHeaderActiveBrush", "DockTabActiveBackgroundBrush"];

    private static readonly string[] DockBorderAliases =
    ["DockBorderSubtleBrush", "DockSeparatorBrush"];

    private static readonly string[] DockTextAliases =
    ["DockThemeForegroundBrush"];

    private static readonly string[] DockMutedAliases =
    ["DockToolChromeIconBrush", "DockTabForegroundBrush", "DockChromeButtonForegroundBrush"];
}
