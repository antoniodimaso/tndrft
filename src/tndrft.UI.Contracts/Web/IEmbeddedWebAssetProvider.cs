namespace tndrft.UI.Contracts;

public interface IEmbeddedWebAssetProvider
{
    Task<Uri> GetEditorUriAsync(
        EditorPluginAssets plugins,
        CancellationToken cancellationToken = default);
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
