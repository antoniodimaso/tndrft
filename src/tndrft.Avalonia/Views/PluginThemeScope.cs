using Avalonia.Controls;
using Avalonia.Media;
using tndrft.Avalonia.Services;
using tndrft.Plugin.SDK;
using tndrft.Plugin.UI.Contracts;

namespace tndrft.Avalonia.Views;

internal sealed class PluginThemeScope : Border, IPluginPanelReparentingAware, IPluginPanelVisibilityAware
{
    private static readonly Dictionary<string, string[]> ResourceKeys =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [PluginThemeSlots.Background] = ["PluginBackgroundBrush", "PanelBrush"],
            [PluginThemeSlots.Text] = ["PluginTextBrush", "PanelTextBrush", "TextBrush"],
            [PluginThemeSlots.MutedText] = ["PluginMutedTextBrush", "MutedTextBrush"],
            [PluginThemeSlots.Surface] = ["PluginSurfaceBrush", "SurfaceBrush"],
            [PluginThemeSlots.Input] = ["PluginInputBrush", "InputBrush"],
            [PluginThemeSlots.ControlOutline] = ["PluginControlOutlineBrush", "ControlOutlineBrush"],
            [PluginThemeSlots.Divider] = ["PluginDividerBrush", "PanelDividerBrush"],
            [PluginThemeSlots.Accent] = ["PluginAccentBrush", "SelectionBrush"],
            [PluginThemeSlots.AccentText] = ["PluginAccentTextBrush", "SelectionTextBrush"],
            [PluginThemeSlots.Error] = ["PluginErrorBrush", "ErrorBrush"]
        };

    public PluginThemeScope(Control content)
    {
        Child = content ?? throw new ArgumentNullException(nameof(content));
    }

    public void Apply(PluginThemePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        foreach (var (slotId, color) in palette.Colors)
        {
            var brush = new SolidColorBrush(Color.Parse(color));
            Resources[$"PluginTheme.{slotId}"] = brush;
            if (!ResourceKeys.TryGetValue(slotId, out var keys)) continue;
            foreach (var key in keys) Resources[key] = brush;
        }
        Background = Resources["PluginBackgroundBrush"] as IBrush
            ?? throw new ThemeContractException("A plug-in panel palette has no background brush.");
    }

    public IDisposable BeginReparenting()
        => Child is IPluginPanelReparentingAware aware
            ? aware.BeginReparenting()
            : EmptyScope.Instance;

    public void OnPanelHiding()
    {
        if (Child is IPluginPanelVisibilityAware aware) aware.OnPanelHiding();
    }

    public void OnPanelShown()
    {
        if (Child is IPluginPanelVisibilityAware aware) aware.OnPanelShown();
    }

    private sealed class EmptyScope : IDisposable
    {
        public static EmptyScope Instance { get; } = new();
        public void Dispose() { }
    }
}
