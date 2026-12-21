using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace tndrft.Plugin.UI.Contracts;

public sealed class UiThemeContractException(string message) : InvalidOperationException(message);

public readonly record struct SemanticResourceKey<T>
{
    public SemanticResourceKey(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    public string Name { get; }
}

public static class PluginSemanticResources
{
    public static SemanticResourceKey<double> BodyFontSize { get; } = new("PluginBodyFontSize");
    public static SemanticResourceKey<double> SectionTitleFontSize { get; } = new("PluginSectionTitleFontSize");
    public static SemanticResourceKey<double> CompactControlHeight { get; } = new("PluginCompactControlHeight");
    public static SemanticResourceKey<double> CompactIconSize { get; } = new("PluginCompactIconSize");
    public static SemanticResourceKey<double> CompactSpacing { get; } = new("PluginCompactSpacing");
    public static SemanticResourceKey<double> StandardSpacing { get; } = new("PluginStandardSpacing");
    public static SemanticResourceKey<double> SectionSpacing { get; } = new("PluginSectionSpacing");
    public static SemanticResourceKey<double> ListIndent { get; } = new("PluginListIndent");
    public static SemanticResourceKey<double> ActionSpacing { get; } = new("PluginActionSpacing");
    public static SemanticResourceKey<double> PopupListMaxHeight { get; } = new("PluginPopupListMaxHeight");
    public static SemanticResourceKey<Thickness> CompactPadding { get; } = new("PluginCompactPadding");
    public static SemanticResourceKey<Thickness> ContentPadding { get; } = new("PluginContentPadding");
    public static SemanticResourceKey<Thickness> DetailPadding { get; } = new("PluginDetailPadding");
    public static SemanticResourceKey<Thickness> IndentedItemPadding { get; } = new("PluginIndentedItemPadding");
    public static SemanticResourceKey<Thickness> PanelMargin { get; } = new("PluginPanelMargin");
    public static SemanticResourceKey<Thickness> StatusMargin { get; } = new("PluginStatusMargin");
    public static SemanticResourceKey<Thickness> TreeRowMargin { get; } = new("PluginTreeRowMargin");
    public static SemanticResourceKey<Thickness> ToolbarButtonPadding { get; } = new("PluginToolbarButtonPadding");
    public static SemanticResourceKey<CornerRadius> ControlCornerRadius { get; } = new("ControlCornerRadius");
}

public static class SemanticTheme
{
    public static void BindRequired<T>(
        Control control,
        StyledProperty<T> property,
        SemanticResourceKey<T> resourceKey)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(property);
        var initialValue = Require(control, resourceKey);
        control.Bind(property, control.GetResourceObservable(resourceKey.Name));
        control.SetCurrentValue(property, initialValue);
    }

    public static T Require<T>(Control control, SemanticResourceKey<T> resourceKey)
    {
        ArgumentNullException.ThrowIfNull(control);
        object? resource;
        if (!control.TryFindResource(resourceKey.Name, out resource)
            && Application.Current?.TryGetResource(resourceKey.Name, null, out var applicationResource) == true)
        {
            resource = applicationResource;
        }
        return resource is T value
            ? value
            : throw new UiThemeContractException(
                $"Required semantic resource '{resourceKey.Name}' is missing or has the wrong type; expected '{typeof(T).Name}'.");
    }

    public static void BindBrush(
        Control control,
        StyledProperty<IBrush?> property,
        string resourceKey)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentNullException.ThrowIfNull(property);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceKey);
        control.Bind(property, control.GetResourceObservable(resourceKey));
    }

    public static IBrush RequireBrush(Control control, string resourceKey)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceKey);
        return control.FindResource(resourceKey) is IBrush brush
            ? brush
            : throw new UiThemeContractException(
                $"Required semantic brush resource '{resourceKey}' is missing or has the wrong type.");
    }

}
