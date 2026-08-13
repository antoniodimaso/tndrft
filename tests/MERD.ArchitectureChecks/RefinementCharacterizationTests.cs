using System.Text.Json;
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
    public void RefinementBaselineIsVersioned()
    {
        var path = Path.Combine(FindRepositoryRoot(), "tests", "MERD.ArchitectureChecks", "decomposition-baseline.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        Xunit.Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
        Xunit.Assert.Equal(20, document.RootElement.GetProperty("regressionThresholdPercent").GetInt32());
        foreach (var facade in new[] { "MainWindow", "NativeWebEditorGateway", "TiptapDocumentMapper", "LecternView" })
        {
            Xunit.Assert.True(document.RootElement.GetProperty("facades").TryGetProperty(facade, out _),
                $"Missing decomposition baseline for {facade}.");
        }
    }

    [Fact]
    public void RefinementPublicFacadeContractsRemainStable()
    {
        AssertFacadePublicMethods(typeof(NativeWebEditorGateway),
            "Attach", "ShowPage", "Clear", "FlushAsync", "Focus", "InsertContent",
            "ExecuteCommand", "SetZoom", "TryApplyIncrementalUpdate", "Send", "SendAsync",
            "TransferAssetAsync", "SetTheme", "Dispose");
        AssertFacadePublicEvents(typeof(NativeWebEditorGateway),
            "ContentChanged", "SnapshotCommitted", "StatusChanged", "MessageReceived");
        AssertFacadePublicMethods(typeof(TiptapDocumentMapper),
            "CreateLoadPayload", "ToTiptapDocument", "ApplyTiptapDocument", "ToNode", "FromNode");
        AssertFacadePublicMethods(typeof(MainWindow), "Dispose");
        AssertFacadePublicMethods(typeof(LecternView),
            "CreateHeaderAction", "BeginReparenting", "OnPanelHiding", "OnPanelShown",
            "SetTheme", "FlushStateAsync", "Dispose");
    }

    [Fact]
    public void ManualProductionPartialsHaveBeenRemoved()
    {
        var root = FindRepositoryRoot();
        var expected = new[]
        {
            Path.Combine(root, "src", "MERD.Avalonia", "Editor", "EditorMessageRouter.cs"),
            Path.Combine(root, "src", "MERD.Avalonia", "Editor", "TiptapPluginContentMapper.cs"),
            Path.Combine(root, "src", "MERD.Avalonia.PluginAdapters", "PluginAdapters", "Lectern", "LecternWorkflowCoordinator.cs")
        };

        foreach (var path in expected)
        {
            Xunit.Assert.False(File.ReadAllText(path).Contains("partial class", StringComparison.Ordinal),
                $"The extracted collaborator still uses a manual partial declaration: {path}");
        }
    }

    [Fact]
    public void FacadesDoNotRetainObsoletePrivateDelegates()
    {
        var root = FindRepositoryRoot();
        var gateway = File.ReadAllText(Path.Combine(root, "src", "MERD.Avalonia", "Editor", "NativeWebEditorGateway.cs"));
        Xunit.Assert.DoesNotContain("CancelPageLoad", gateway, StringComparison.Ordinal);
        Xunit.Assert.DoesNotContain("_editorUri", gateway, StringComparison.Ordinal);
    }

    private static void AssertFacadePublicMethods(Type type, params string[] names)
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

    private static void AssertFacadePublicEvents(Type type, params string[] names)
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
