using MERD.Extensibility.Contracts;
using MERD.Extensibility.Loading;
using MERD.Extensibility.Registry;
using MERD.Plugin.SDK;

namespace MERD.Avalonia.Services;

internal sealed record PluginThemeColorDefinition(
    string Id,
    string Label,
    string Group,
    PluginThemeRole DefaultRole,
    string? DefaultColor,
    int Order);

internal sealed record PluginThemeSectionDefinition(
    string SurfaceId,
    string Title,
    PluginAppearanceSurfaceKind SurfaceKind,
    IReadOnlyList<PluginThemeColorDefinition> Colors,
    int Order);

internal sealed record PluginThemeTabDefinition(
    string PluginId,
    string Title,
    IReadOnlyList<PluginThemeSectionDefinition> Sections,
    int LoadOrder);

internal sealed class PluginThemeCatalog
{
    private static readonly PluginThemeColorDefinition[] StandardPanelColors =
    [
        Standard(PluginThemeSlots.Background, "Content background", "Content", PluginThemeRole.Background, 0),
        Standard(PluginThemeSlots.Text, "Primary text", "Text", PluginThemeRole.Text, 10),
        Standard(PluginThemeSlots.MutedText, "Secondary text", "Text", PluginThemeRole.MutedText, 20),
        Standard(PluginThemeSlots.Surface, "Controls and surfaces", "Content", PluginThemeRole.Surface, 30),
        Standard(PluginThemeSlots.Input, "Input fields", "Content", PluginThemeRole.Input, 40),
        Standard(PluginThemeSlots.ControlOutline, "Control outlines", "Structure", PluginThemeRole.ControlOutline, 50),
        Standard(PluginThemeSlots.Divider, "Internal dividers", "Structure", PluginThemeRole.Divider, 60),
        Standard(PluginThemeSlots.Accent, "Selection and accent", "Interaction", PluginThemeRole.Accent, 60),
        Standard(PluginThemeSlots.AccentText, "Selected text", "Interaction", PluginThemeRole.AccentText, 70),
        Standard(PluginThemeSlots.Error, "Errors and destructive actions", "Feedback", PluginThemeRole.Error, 80)
    ];

    public PluginThemeCatalog(IReadOnlyPluginRegistry plugins, IPluginCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(catalog);

        var active = plugins.Plugins
            .Where(plugin => plugin.State == PluginState.Active)
            .ToDictionary(plugin => plugin.Metadata.Id, StringComparer.Ordinal);
        var loadOrder = catalog.Entries.ToDictionary(
            entry => entry.Metadata.Id,
            entry => entry.LoadOrder,
            StringComparer.Ordinal);
        var sections = new Dictionary<(string PluginId, PluginAppearanceSurfaceKind Kind, string TargetId), PluginThemeSectionDefinition>();

        foreach (var panel in plugins.Panels.Where(panel => !panel.Owner.IsCore && active.ContainsKey(panel.Owner.Id)))
        {
            sections.Add(
                (panel.Owner.Id, PluginAppearanceSurfaceKind.Panel, panel.Contribution.Id),
                new PluginThemeSectionDefinition(
                    panel.Contribution.Id,
                    panel.Contribution.Title,
                    PluginAppearanceSurfaceKind.Panel,
                    StandardPanelColors,
                    panel.Contribution.Order));
        }

        foreach (var registered in plugins.Appearances.Where(item => active.ContainsKey(item.Owner.Id)))
        {
            var contribution = registered.Contribution;
            var key = (registered.Owner.Id, contribution.SurfaceKind, contribution.TargetId);
            var declared = contribution.Colors.Select(ToDefinition).ToArray();
            if (sections.TryGetValue(key, out var automatic))
            {
                var overrides = declared.ToDictionary(color => color.Id, StringComparer.Ordinal);
                var combined = new List<PluginThemeColorDefinition>(automatic.Colors.Count + overrides.Count);
                foreach (var color in automatic.Colors)
                {
                    if (overrides.Remove(color.Id, out var replacement)) combined.Add(replacement);
                    else combined.Add(color);
                }
                combined.AddRange(overrides.Values);
                var merged = combined
                    .OrderBy(color => color.Order)
                    .ThenBy(color => color.Id, StringComparer.Ordinal)
                    .ToArray();
                sections[key] = automatic with
                {
                    Title = contribution.Title,
                    Colors = merged,
                    Order = contribution.Order
                };
            }
            else
            {
                sections.Add(key, new PluginThemeSectionDefinition(
                    contribution.TargetId,
                    contribution.Title,
                    contribution.SurfaceKind,
                    declared.OrderBy(color => color.Order).ThenBy(color => color.Id, StringComparer.Ordinal).ToArray(),
                    contribution.Order));
            }
        }

        Tabs = sections
            .GroupBy(pair => pair.Key.PluginId, StringComparer.Ordinal)
            .Select(group => new PluginThemeTabDefinition(
                group.Key,
                active[group.Key].Metadata.Name,
                group.Select(pair => pair.Value)
                    .OrderBy(section => section.Order)
                    .ThenBy(section => section.Title, StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                loadOrder.TryGetValue(group.Key, out var order) ? order : int.MaxValue))
            .OrderBy(tab => tab.LoadOrder)
            .ThenBy(tab => tab.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(tab => tab.PluginId, StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyList<PluginThemeTabDefinition> Tabs { get; }

    public PluginThemeColorDefinition RequireColor(string pluginId, string surfaceId, string slotId)
        => Tabs.FirstOrDefault(tab => string.Equals(tab.PluginId, pluginId, StringComparison.Ordinal))?
               .Sections.FirstOrDefault(section => string.Equals(section.SurfaceId, surfaceId, StringComparison.Ordinal))?
               .Colors.FirstOrDefault(color => string.Equals(color.Id, slotId, StringComparison.Ordinal))
           ?? throw new ThemeValidationException(
               $"Plug-in theme color '{pluginId}/{surfaceId}/{slotId}' is not declared.");

    private static PluginThemeColorDefinition Standard(
        string id,
        string label,
        string group,
        PluginThemeRole role,
        int order)
        => new(id, label, group, role, null, order);

    private static PluginThemeColorDefinition ToDefinition(PluginThemeColorSlot slot)
        => new(
            slot.Id,
            slot.Label,
            slot.Group,
            slot.DefaultRole,
            slot.DefaultColor,
            slot.Order);
}
