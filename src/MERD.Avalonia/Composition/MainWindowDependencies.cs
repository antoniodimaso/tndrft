using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Services;
using MERD.Extensibility.Contracts;
using MERD.Extensibility.Loading;
using MERD.Extensibility.Registry;
using MERD.Presentation.Services;
using MERD.Presentation.ViewModels;
using MERD.UI.Contracts;
using MERD.Plugin.UI.Contracts;

namespace MERD.Avalonia.Composition;

public sealed record MainWindowDependencies(
    MainWindowViewModel ViewModel,
    MerdPluginUiContributionCatalog UiContributions,
    UiThemeService ThemeService,
    IMessageService Messages,
    IErrorHandler Errors,
    NativeWebEditorGateway EditorGateway,
    IEmbeddedWebAssetProvider WebAssets,
    DocumentSession Session,
    IReadOnlyMerdPluginRegistry Plugins,
    IMerdPluginCatalog PluginCatalog,
    DesktopExportCoordinator ExportCoordinator,
    IDocumentStateCoordinator StateCoordinator,
    WorkspaceNavigator Navigator,
    IDocumentRecoveryService Recovery,
    IMerdToolPanelService ToolPanels,
    MerdPluginLoader PluginRuntime,
    DocumentOperationGate DocumentOperations);
