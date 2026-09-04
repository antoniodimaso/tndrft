using MERD.Application.Abstractions;

namespace MERD.Avalonia.Composition;

internal static class DesktopProduct
{
    public static ProductIdentity Identity { get; } = new(
        "MERD",
        "MERD documents",
        "MERD Core",
        "MERD");
}
