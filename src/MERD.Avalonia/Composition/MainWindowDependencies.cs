using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Services;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Registry;
using MERD.Presentation.ViewModels;
using MERD.UI.Contracts;

namespace MERD.Avalonia.Composition;

public sealed record MainWindowDependencies(
    MainWindowViewModel ViewModel,
    UiThemeService ThemeService,
    IFileDialogService FileDialogs,
    IMessageService Messages,
    IErrorHandler Errors,
    NativeWebEditorGateway EditorGateway,
    IEmbeddedWebAssetProvider WebAssets,
    DocumentSession Session,
    IReadOnlyMerdPluginRegistry Plugins,
    IServiceProvider PluginServices,
    IMerdPluginCatalog PluginCatalog,
    IReadOnlyDictionary<string, IDocumentExporter> Exporters,
    IDocumentStateCoordinator StateCoordinator,
    IDocumentRecoveryService Recovery,
    IMerdToolPanelService ToolPanels,
    IDisposable PluginRuntime,
    DocumentOperationGate DocumentOperations);
