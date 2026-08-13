namespace MERD.UI.Contracts;

public interface IEmbeddedWebAssetProvider
{
    Uri GetEditorUri(EditorPluginAssets plugins);
    Uri GetLecternUri();
}

public sealed record EditorPluginAssets(
    IReadOnlyList<string> BlockNodeTypes,
    IReadOnlyList<string> InlineNodeTypes,
    IReadOnlyList<EditorExtensionAsset> Extensions,
    bool HasMappedContent);

public sealed record EditorExtensionAsset(
    string PluginId,
    string ContributionId,
    int Order,
    string ScriptPath,
    string? StylePath);
