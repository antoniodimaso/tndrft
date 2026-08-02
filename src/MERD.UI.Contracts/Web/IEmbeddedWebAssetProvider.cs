using MERD.Extensibility.Registry;

namespace MERD.UI.Contracts;

public interface IEmbeddedWebAssetProvider
{
    Uri GetEditorUri(IReadOnlyMerdPluginRegistry plugins);
    Uri GetLecternUri();
}
