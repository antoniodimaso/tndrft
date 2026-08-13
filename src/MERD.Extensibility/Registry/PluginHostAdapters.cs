using MERD.Extensibility.Contracts;

namespace MERD.Extensibility.Registry;

public sealed record PluginHostAdapters(
    IMerdPluginPanelAdapterRegistry Panels,
    IMerdPluginFormatAdapterRegistry Formats,
    IMerdPluginContentAdapterRegistry Content);
