using System.Reflection;
using MERD.Avalonia.Editor;
using MERD.Avalonia.PluginAdapters.Lectern;
using MERD.Avalonia.Views;
using MERD.Presentation.Abstractions;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed partial class MerdArchitectureTests
{
    [Fact]
    public void EditorGatewayPublicContractIsCharacterized()
    {
        var gateway = typeof(NativeWebEditorGateway);
        Xunit.Assert.True(typeof(IPageEditorGateway).IsAssignableFrom(gateway));
        Xunit.Assert.True(typeof(IEditorTransport).IsAssignableFrom(gateway));
        Xunit.Assert.True(typeof(IEditorTransferManager).IsAssignableFrom(gateway));

        AssertPublicMethods(gateway,
            "Attach", "ShowPage", "Clear", "FlushAsync", "Focus", "InsertContent",
            "ExecuteCommand", "SetZoom", "TryApplyIncrementalUpdate", "Send", "SendAsync",
            "TransferAssetAsync", "SetTheme", "Dispose");
        AssertPublicEvents(gateway, "ContentChanged", "SnapshotCommitted", "StatusChanged", "MessageReceived");
    }

    [Fact]
    public void MapperAndViewPublicContractsAreCharacterized()
    {
        AssertPublicMethods(typeof(TiptapDocumentMapper), "CreateLoadPayload", "ToTiptapDocument", "ApplyTiptapDocument", "ToNode", "FromNode");
        AssertPublicMethods(typeof(MainWindow), "Dispose");
        AssertPublicMethods(typeof(LecternView), "CreateHeaderAction", "BeginReparenting", "OnPanelHiding", "OnPanelShown", "SetTheme", "FlushStateAsync", "Dispose");
    }

    [Fact]
    public void ExistingEditorDecompositionBoundariesRemainDiscoverable()
    {
        var root = FindRepositoryRoot();
        var editorRoot = Path.Combine(root, "src", "MERD.Avalonia", "Editor");
        var lecternRoot = Path.Combine(root, "src", "MERD.Avalonia.PluginAdapters", "PluginAdapters", "Lectern");

        foreach (var file in new[]
                 {
                     "EditorPageSession.cs", "EditorUiTaskRunner.cs", "EditorSnapshotTransferBuffer.cs",
                     "NativeWebEditorMessageRouter.cs", "NativeWebEditorTransferCoordinator.cs",
                     "TiptapInlineMapper.cs", "TiptapPluginContentMapper.cs", "TiptapStyleMapper.cs"
                 })
        {
            Xunit.Assert.True(File.Exists(Path.Combine(editorRoot, file)), $"Missing existing editor boundary: {file}");
        }

        foreach (var file in new[] { "LecternDocumentController.cs", "LecternWebViewCoordinator.cs", "LecternDocumentStateStore.cs" })
        {
            Xunit.Assert.True(File.Exists(Path.Combine(lecternRoot, file)), $"Missing existing Lectern boundary: {file}");
        }

        Xunit.Assert.True(File.Exists(Path.Combine(root, "src", "MERD.Avalonia", "Views", "PluginUiCoordinator.cs")));
        Xunit.Assert.True(File.Exists(Path.Combine(root, "src", "MERD.Avalonia", "Views", "MainWindowLifecycleCoordinator.cs")));
    }

    private static void AssertPublicMethods(Type type, params string[] names)
    {
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(method => !method.IsSpecialName)
            .Select(method => method.Name)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var name in names)
        {
            Xunit.Assert.Contains(name, methods);
        }
    }

    private static void AssertPublicEvents(Type type, params string[] names)
    {
        var events = type.GetEvents(BindingFlags.Public | BindingFlags.Instance)
            .Select(eventInfo => eventInfo.Name)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var name in names)
        {
            Xunit.Assert.Contains(name, events);
        }
    }
}
