using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace MERD.Plugin.UI.Contracts;

public sealed class UiThemeContractException(string message) : InvalidOperationException(message);

public static class SemanticTheme
{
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
