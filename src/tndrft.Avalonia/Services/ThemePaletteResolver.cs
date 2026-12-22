using System.Collections.Immutable;
using Avalonia.Media;
using tndrft.Plugin.SDK;

namespace tndrft.Avalonia.Services;

internal sealed record ResolvedThemePalette(
    string ProfileId,
    string FontFamily,
    double CornerRadius,
    ImmutableDictionary<string, string> CoreColors,
    ImmutableDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> PluginOverrides);

internal static class ThemePaletteResolver
{
    internal static IReadOnlyList<UiColorDefinition> ColorDefinitions => Definitions;

    internal static ResolvedThemePalette Resolve(ThemeProfile profile, string fontFamily, double cornerRadius)
    {
        ThemeProfileStore.Validate(profile);
        ValidateTypography(fontFamily, cornerRadius);
        return new ResolvedThemePalette(
            profile.Id,
            fontFamily,
            cornerRadius,
            profile.CoreColors.ToImmutableDictionary(
                pair => pair.Key, pair => pair.Value.ToUpperInvariant(), StringComparer.Ordinal),
            profile.PluginColors.ToImmutableDictionary(
                pair => pair.Key,
                pair => (IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>)pair.Value.ToImmutableDictionary(
                    surface => surface.Key,
                    surface => (IReadOnlyDictionary<string, string>)surface.Value.ToImmutableDictionary(StringComparer.Ordinal),
                    StringComparer.Ordinal),
                StringComparer.Ordinal));
    }

    internal static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ResolvePlugin(
        ResolvedThemePalette palette, PluginThemeTabDefinition tab)
        => tab.Sections.ToDictionary(
            section => section.SurfaceId,
            section => ResolvePluginSection(palette, tab.PluginId, section),
            StringComparer.Ordinal);

    internal static IReadOnlyDictionary<string, string> ResolvePluginSection(
        ResolvedThemePalette palette, string pluginId, PluginThemeSectionDefinition section)
    {
        IReadOnlyDictionary<string, string>? stored = null;
        if (palette.PluginOverrides.TryGetValue(pluginId, out var overrides))
            overrides.TryGetValue(section.SurfaceId, out stored);
        return section.Colors.ToDictionary(
            color => color.Id,
            color => stored is not null && stored.TryGetValue(color.Id, out var value)
                ? value
                : ResolvePluginDefault(color, palette.CoreColors),
            StringComparer.Ordinal);
    }

    public static IReadOnlyDictionary<string, string> CreateEditorPalette(IReadOnlyDictionary<string, string> colors)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["workspace"] = colors["WorkspaceBrush"],
            ["page"] = colors["PageBrush"],
            ["ink"] = colors["TextBrush"],
            ["muted"] = colors["MutedTextBrush"],
            ["subtle"] = colors["SurfaceBrush"],
            ["surface"] = colors["SurfaceBrush"],
            ["input"] = colors["InputBrush"],
            ["border"] = colors["ControlOutlineBrush"],
            ["strongBorder"] = colors["ControlOutlineBrush"],
            ["selection"] = colors["SelectionBrush"],
            ["selectionText"] = colors["SelectionTextBrush"],
            ["accent"] = colors["SelectionBrush"],
            ["accentSubtle"] = colors["SelectionBrush"],
            ["danger"] = colors["ErrorBrush"],
            ["dangerSubtle"] = colors["SurfaceBrush"],
            ["link"] = colors["SelectionBrush"],
            ["placeholder"] = colors["MutedTextBrush"],
            ["shadow"] = colors["ShadowBrush"]
        };
    }

    private static string ResolvePluginDefault(
        PluginThemeColorDefinition definition,
        ImmutableDictionary<string, string> presetColors)
    {
        if (definition.DefaultColor is { } explicitColor)
        {
            if (!TryNormalizeColor(explicitColor, out var normalized))
                throw new ThemeContractException($"Plug-in theme default '{explicitColor}' is invalid.");
            return normalized;
        }

        var key = definition.DefaultRole switch
        {
            PluginThemeRole.Background => "SurfaceBrush",
            PluginThemeRole.Text => "TextBrush",
            PluginThemeRole.MutedText => "MutedTextBrush",
            PluginThemeRole.Surface => "SurfaceBrush",
            PluginThemeRole.Input => "InputBrush",
            PluginThemeRole.ControlOutline => "ControlOutlineBrush",
            PluginThemeRole.Divider => "PanelDividerBrush",
            PluginThemeRole.Accent => "SelectionBrush",
            PluginThemeRole.AccentText => "SelectionTextBrush",
            PluginThemeRole.Error => "ErrorBrush",
            _ => throw new ThemeContractException($"Plug-in theme role '{definition.DefaultRole}' is unsupported.")
        };
        return presetColors[key];
    }

    internal static string ToHex(Color color)
        => FormattableString.Invariant($"#{color.R:X2}{color.G:X2}{color.B:X2}");

    internal static bool TryNormalizeColor(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value)) return false;
        try
        {
            normalized = ToHex(Color.Parse(value.Trim()));
            return true;
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException)
        {
            return false;
        }
    }

    internal static void ValidateTypography(string fontFamily, double cornerRadius)
    {
        if (string.IsNullOrWhiteSpace(fontFamily))
        {
            throw new ThemeValidationException("The UI font family cannot be empty.");
        }
        if (!double.IsFinite(cornerRadius) || cornerRadius is < 0 or > 16)
        {
            throw new ThemeValidationException("The UI corner radius must be between 0 and 16.");
        }
    }

    private static readonly UiColorDefinition[] Definitions =
    [
        new("WindowBackgroundBrush", "Application background", "General"),
        new("MenuBarBrush", "Top menu bar", "Bars"),
        new("CommandBarBrush", "Toolbar", "Bars"),
        new("CommandControlBrush", "Toolbar controls", "Bars"),
        new("ToolbarGroupSurfaceBrush", "Toolbar group surface", "Bars"),
        new("ToolbarGroupBorderBrush", "Toolbar group border", "Structure"),
        new("ToolbarGroupFooterBrush", "Toolbar group footer", "Bars"),
        new("PageTabBarBrush", "Open page tabs", "Bars"),
        new("StatusBarBrush", "Bottom status bar", "Bars"),
        new("PanelHeaderBrush", "Panel headers", "Bars"),
        new("SurfaceBrush", "Menus, dialogs and surfaces", "Surfaces"),
        new("InputBrush", "Input fields", "Surfaces"),
        new("WorkspaceBrush", "Background around the sheet", "Editor"),
        new("PageBrush", "A4 sheet", "Editor"),
        new("ControlOutlineBrush", "Control outlines", "Structure"),
        new("MenuSeparatorBrush", "Menu separators", "Structure"),
        new("PanelBorderBrush", "Panel borders", "Structure"),
        new("PanelDividerBrush", "Panel dividers", "Structure"),
        new("TextBrush", "Primary text", "Text"),
        new("MutedTextBrush", "Secondary and disabled text", "Text"),
        new("ChromeTextBrush", "Text on bars and toolbar controls", "Text"),
        new("SelectionBrush", "Hover, selection and accent", "Interaction"),
        new("PanelTabAccentBrush", "Selected panel tabs", "Interaction"),
        new("SelectionTextBrush", "Text on hover and selection", "Interaction"),
        new("ErrorBrush", "Errors and destructive actions", "Feedback"),
        new("BusyOverlayBrush", "Busy overlay", "Feedback"),
        new("ShadowBrush", "Sheet shadow", "Editor"),
        new("DefaultHighlightBrush", "Default text highlighter", "Editor")
    ];
}
