
using System.Text.Json;
using System.Text.Json.Nodes;
using MERD.Application.Abstractions;
using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Styling;
using MERD.Extensibility.Contributions;
using MERD.Extensibility.Registry;
using static MERD.Avalonia.Editor.TiptapStyleMapper;

namespace MERD.Avalonia.Editor;

/// <summary>
/// Converts the platform-neutral MERD document model to and from Tiptap JSON.
/// No Avalonia or WebView types cross this boundary.
/// </summary>
public sealed class TiptapDocumentMapper : IMerdEditorMappingContext
{
    private readonly TiptapPluginContentMapper _pluginContent;
    private readonly TiptapInlineMapper _inline;
    private readonly TiptapStructureMapper _structure;

    public TiptapDocumentMapper(IReadOnlyMerdPluginRegistry plugins, IErrorHandler? errors = null)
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

    public JsonObject ToTiptapDocument(PageContent page) => _structure.ToDocument(page);

    public PageContent ApplyTiptapDocument(JsonNode? document, PageContent target)
        => _structure.ApplyDocument(document, target);

    public JsonObject ToNode(DocumentBlock block) => _structure.ToNode(block);

    JsonObject IMerdEditorMappingContext.ToEditorNode(DocumentBlock block) => ToNode(block);

    public DocumentBlock? FromNode(JsonObject node) => _structure.FromNode(node);

    DocumentBlock? IMerdEditorMappingContext.FromEditorNode(JsonObject node) => FromNode(node);

}
