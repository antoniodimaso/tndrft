using System.Reflection;
using tndrft.Avalonia.Editor;
using tndrft.Avalonia.Views;
using tndrft.Presentation.Abstractions;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact]
    public void MainWindowViewModelHasBoundedDisposableLifetime()
    {
        var type = typeof(tndrft.Presentation.ViewModels.MainWindowViewModel);
        Assert(typeof(IDisposable).IsAssignableFrom(type),
            "MainWindowViewModel does not release its event subscriptions.");
        Assert(type.GetConstructors().Single().GetParameters().Length <= 4,
            "MainWindowViewModel still coordinates too many collaborators directly.");
    }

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
    }

    [Fact]
    public void PublicFacadesDoNotExposeExtractedImplementationTypes()
    {
        Xunit.Assert.DoesNotContain(
            typeof(NativeWebEditorGateway).GetMethods(BindingFlags.Public | BindingFlags.Instance),
            method => method.ReturnType.Name.Contains("Coordinator", StringComparison.Ordinal));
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
