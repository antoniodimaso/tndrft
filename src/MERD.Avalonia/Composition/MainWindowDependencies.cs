using MERD.Application.Abstractions;
using MERD.Application.Services;
using MERD.Avalonia.Editor;
using MERD.Avalonia.Docking;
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
    ProductIdentity ProductIdentity,
    PluginUiContributionCatalog UiContributions,
    UiThemeService ThemeService,
    IMessageService Messages,
    IErrorHandler Errors,
    NativeWebEditorGateway EditorGateway,
    IEmbeddedWebAssetProvider WebAssets,
    DocumentSession Session,
    IReadOnlyPluginRegistry Plugins,
    IPluginCatalog PluginCatalog,
    DesktopExportCoordinator ExportCoordinator,
    IDocumentStateCoordinator StateCoordinator,
    WorkspaceNavigator Navigator,
    IDocumentRecoveryService Recovery,
    IToolPanelService ToolPanels,
    PluginLoader PluginRuntime,
    DocumentOperationGate DocumentOperations,
    WorkspaceLayoutStore WorkspaceLayoutStore,
    ToolbarLayoutStore ToolbarLayoutStore,
    WorkspacePageTabsStore WorkspacePageTabsStore);
