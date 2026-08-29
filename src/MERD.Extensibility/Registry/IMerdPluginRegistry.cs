using MERD.Extensibility.Contracts;
using MERD.Extensibility.Contributions;

namespace MERD.Extensibility.Registry;

public interface IMerdPluginRegistry
{
    void AddCommand(MerdCommandContribution contribution);
    void AddMenuItem(MerdMenuItemContribution contribution);
    void AddToolbarItem(MerdToolbarItemContribution contribution);
    void AddPanel(MerdPanelContribution contribution);
    void AddPanelAction(MerdPanelActionContribution contribution);
    void AddImporter(MerdImporterContribution contribution);
    void AddExporter(MerdExporterContribution contribution);
    void AddMarkdownProjection(MerdMarkdownProjectionContribution contribution);
    void AddPdfProjection(MerdPdfProjectionContribution contribution);
    void AddDocumentBlock(MerdDocumentBlockContribution contribution);
    void AddInlineContent(MerdInlineContentContribution contribution);
    void AddInlineMark(MerdInlineMarkContribution contribution);
    void AddDocumentState(MerdDocumentStateContribution contribution);
    void AddEditorExtension(MerdEditorExtensionContribution contribution);
    void AddFileDropHandler(MerdFileDropContribution contribution);
}

public interface IReadOnlyMerdPluginRegistry
{
    IReadOnlyList<RegisteredContribution<MerdCommandContribution>> Commands { get; }
    IReadOnlyList<RegisteredContribution<MerdMenuItemContribution>> MenuItems { get; }
    IReadOnlyList<RegisteredContribution<MerdToolbarItemContribution>> ToolbarItems { get; }
    IReadOnlyList<RegisteredContribution<MerdPanelContribution>> Panels { get; }
    IReadOnlyList<RegisteredContribution<MerdPanelActionContribution>> PanelActions { get; }
    IReadOnlyList<RegisteredContribution<MerdImporterContribution>> Importers { get; }
    IReadOnlyList<RegisteredContribution<MerdExporterContribution>> Exporters { get; }
    IReadOnlyList<RegisteredContribution<MerdMarkdownProjectionContribution>> MarkdownProjections { get; }
    IReadOnlyList<RegisteredContribution<MerdPdfProjectionContribution>> PdfProjections { get; }
    IReadOnlyList<RegisteredContribution<MerdDocumentBlockContribution>> DocumentBlocks { get; }
    IReadOnlyList<RegisteredContribution<MerdInlineContentContribution>> InlineContents { get; }
    IReadOnlyList<RegisteredContribution<MerdInlineMarkContribution>> InlineMarks { get; }
    IReadOnlyList<RegisteredContribution<MerdDocumentStateContribution>> DocumentStates { get; }
    IReadOnlyList<RegisteredContribution<MerdEditorExtensionContribution>> EditorExtensions { get; }
    IReadOnlyList<RegisteredContribution<MerdFileDropContribution>> FileDropHandlers { get; }
    IReadOnlyList<MerdPluginStatus> Plugins { get; }

    bool TryGetCommand(string id, out RegisteredContribution<MerdCommandContribution>? command);
    bool TryGetDocumentBlock(string pluginId, string typeId, out RegisteredContribution<MerdDocumentBlockContribution>? contribution);
    bool TryGetInlineContent(string pluginId, string typeId, out RegisteredContribution<MerdInlineContentContribution>? contribution);
    bool TryGetInlineMark(string pluginId, string typeId, out RegisteredContribution<MerdInlineMarkContribution>? contribution);
    bool TryGetDocumentState(string pluginId, string typeId, out RegisteredContribution<MerdDocumentStateContribution>? contribution);
    string CreateDiagnosticSnapshot();
}
