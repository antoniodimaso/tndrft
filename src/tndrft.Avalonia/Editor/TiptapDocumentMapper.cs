
using System.Text.Json;
using System.Text.Json.Nodes;
using tndrft.Application.Abstractions;
using tndrft.Domain;
using tndrft.Domain.Blocks;
using tndrft.Domain.Documents;
using tndrft.Domain.Styling;
using tndrft.Extensibility.Contributions;
using tndrft.Extensibility.Registry;
using static tndrft.Avalonia.Editor.TiptapStyleMapper;

namespace tndrft.Avalonia.Editor;





public sealed class TiptapDocumentMapper : IEditorMappingContext
{
    private readonly TiptapPluginContentMapper _pluginContent;
    private readonly TiptapInlineMapper _inline;
    private readonly TiptapStructureMapper _structure;

    public TiptapDocumentMapper(IReadOnlyPluginRegistry plugins, IErrorHandler? errors = null)
    {
        _pluginContent = new TiptapPluginContentMapper(plugins, errors, this);
        _inline = new TiptapInlineMapper(_pluginContent);
        _structure = new TiptapStructureMapper(
            _inline,
            _pluginContent.ToPluginBlockNode,
            _pluginContent.FromRegisteredPluginNode,
            TiptapPluginContentMapper.FromPluginBlockNode);
    }
    public JsonObject CreateLoadPayload(PageContent page)
    {
        return new JsonObject
        {
            ["pageId"] = page.Id.ToString("D"),
            ["document"] = ToTiptapDocument(page),
            ["page"] = new JsonObject
            {
                ["widthMm"] = page.Settings.WidthMm,
                ["heightMm"] = page.Settings.HeightMm,
                ["marginTopMm"] = page.Settings.MarginTopMm,
                ["marginRightMm"] = page.Settings.MarginRightMm,
                ["marginBottomMm"] = page.Settings.MarginBottomMm,
                ["marginLeftMm"] = page.Settings.MarginLeftMm,
                ["background"] = ToCssColor(page.Settings.BackgroundHex)
            }
        };
    }

    internal long MappingVersion => _pluginContent.LookupVersion;

    public JsonObject ToTiptapDocument(PageContent page) => _structure.ToDocument(page);

    public PageContent ApplyTiptapDocument(JsonNode? document, PageContent target)
        => _structure.ApplyDocument(document, target);

    public JsonObject ToNode(DocumentBlock block) => _structure.ToNode(block);

    JsonObject IEditorMappingContext.ToEditorNode(DocumentBlock block) => ToNode(block);

    public DocumentBlock? FromNode(JsonObject node) => _structure.FromNode(node);

    DocumentBlock? IEditorMappingContext.FromEditorNode(JsonObject node) => FromNode(node);

}
