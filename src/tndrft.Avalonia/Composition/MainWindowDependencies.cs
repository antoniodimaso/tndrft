using tndrft.Application.Abstractions;
using tndrft.Application.Services;
using tndrft.Avalonia.Editor;
using tndrft.Avalonia.Docking;
using tndrft.Avalonia.Services;
using tndrft.Extensibility.Contracts;
using tndrft.Extensibility.Loading;
using tndrft.Extensibility.Registry;
using tndrft.Presentation.Services;
using tndrft.Presentation.ViewModels;
using tndrft.UI.Contracts;
using tndrft.Plugin.UI.Contracts;

namespace tndrft.Avalonia.Composition;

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
