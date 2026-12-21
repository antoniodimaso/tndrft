using tndrft.Application.Abstractions;

namespace tndrft.Avalonia.Composition;

internal static class DesktopProduct
{
    public static ProductIdentity Identity { get; } = new(
        "Typendraft",
        "Typendraft documents",
        "Typendraft Core",
        "tndrft");
}
