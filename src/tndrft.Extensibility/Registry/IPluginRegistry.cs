using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Contributions;

namespace tndrft.Extensibility.Registry;

public interface IPluginRegistry
{
    void AddCommand(HostCommandContribution contribution);
    void AddMenuItem(HostMenuItemContribution contribution);
    void AddToolbarGroup(HostToolbarGroupContribution contribution);
    void AddPanel(HostPanelContribution contribution);
    void AddPanelAction(HostPanelActionContribution contribution);
    void AddImporter(HostImporterContribution contribution);
    void AddExporter(HostExporterContribution contribution);
    void AddMarkdownProjection(MarkdownProjectionContribution contribution);
    void AddPdfProjection(PdfProjectionContribution contribution);
    void AddDocumentBlock(ProjectDocumentBlockContribution contribution);
    void AddInlineContent(HostInlineContentContribution contribution);
    void AddInlineMark(HostInlineMarkContribution contribution);
    void AddDocumentState(ProjectDocumentStateContribution contribution);
    void AddEditorExtension(HostEditorExtensionContribution contribution);
    void AddFileDropHandler(HostFileDropContribution contribution);
    void AddAppearance(HostAppearanceContribution contribution);
}

public interface IReadOnlyPluginRegistry
{
    IReadOnlyList<RegisteredContribution<HostCommandContribution>> Commands { get; }
    IReadOnlyList<RegisteredContribution<HostMenuItemContribution>> MenuItems { get; }
    IReadOnlyList<RegisteredContribution<HostToolbarGroupContribution>> ToolbarGroups { get; }
    IReadOnlyList<RegisteredContribution<HostPanelContribution>> Panels { get; }
    IReadOnlyList<RegisteredContribution<HostPanelActionContribution>> PanelActions { get; }
    IReadOnlyList<RegisteredContribution<HostImporterContribution>> Importers { get; }
    IReadOnlyList<RegisteredContribution<HostExporterContribution>> Exporters { get; }
    IReadOnlyList<RegisteredContribution<MarkdownProjectionContribution>> MarkdownProjections { get; }
    IReadOnlyList<RegisteredContribution<PdfProjectionContribution>> PdfProjections { get; }
    IReadOnlyList<RegisteredContribution<ProjectDocumentBlockContribution>> DocumentBlocks { get; }
    IReadOnlyList<RegisteredContribution<HostInlineContentContribution>> InlineContents { get; }
    IReadOnlyList<RegisteredContribution<HostInlineMarkContribution>> InlineMarks { get; }
    IReadOnlyList<RegisteredContribution<ProjectDocumentStateContribution>> DocumentStates { get; }
    IReadOnlyList<RegisteredContribution<HostEditorExtensionContribution>> EditorExtensions { get; }
    IReadOnlyList<RegisteredContribution<HostFileDropContribution>> FileDropHandlers { get; }
    IReadOnlyList<RegisteredContribution<HostAppearanceContribution>> Appearances { get; }
    IReadOnlyList<PluginStatus> Plugins { get; }

    bool TryGetCommand(string id, out RegisteredContribution<HostCommandContribution>? command);
    bool TryGetDocumentBlock(string pluginId, string typeId, out RegisteredContribution<ProjectDocumentBlockContribution>? contribution);
    bool TryGetInlineContent(string pluginId, string typeId, out RegisteredContribution<HostInlineContentContribution>? contribution);
    bool TryGetInlineMark(string pluginId, string typeId, out RegisteredContribution<HostInlineMarkContribution>? contribution);
    bool TryGetDocumentState(string pluginId, string typeId, out RegisteredContribution<ProjectDocumentStateContribution>? contribution);
    string CreateDiagnosticSnapshot();
}
