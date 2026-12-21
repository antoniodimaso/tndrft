using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class NavigationPanelBehaviorTests
{
    [Fact]
    public void EmptyTreeContextCreatesNodesAtDocumentRootThroughSdkRequests()
    {
        var navigation = ReadNavigationPanel();

        Assert.Contains("CreateContextMenu(rootContext: true)", navigation, StringComparison.Ordinal);
        Assert.Contains("if (rootContext) ClearSelection()", navigation, StringComparison.Ordinal);
        Assert.Contains("PluginDocumentNodeMovePlacement.Root", navigation, StringComparison.Ordinal);
        Assert.DoesNotContain("DocumentStructureService", navigation, StringComparison.Ordinal);
        Assert.DoesNotContain("tndrft.Domain", navigation, StringComparison.Ordinal);
        Assert.DoesNotContain("tndrft.Application", navigation, StringComparison.Ordinal);
    }

    [Fact]
    public void NavigationDragDropUsesGenericSdkMovePlacements()
    {
        var navigation = ReadNavigationPanel();

        Assert.Contains("DragDrop.DoDragDropAsync", navigation, StringComparison.Ordinal);
        Assert.Contains("new MovePluginNodeRequest", navigation, StringComparison.Ordinal);
        Assert.Contains("PluginDocumentNodeMovePlacement.Before", navigation, StringComparison.Ordinal);
        Assert.Contains("PluginDocumentNodeMovePlacement.Inside", navigation, StringComparison.Ordinal);
        Assert.Contains("PluginDocumentNodeMovePlacement.After", navigation, StringComparison.Ordinal);
        Assert.Contains("PluginDocumentNodeMovePlacement.Root", navigation, StringComparison.Ordinal);
        Assert.DoesNotContain("DocumentStructureService", navigation, StringComparison.Ordinal);
        Assert.DoesNotContain("tndrft.Domain", navigation, StringComparison.Ordinal);
        Assert.DoesNotContain("tndrft.Application", navigation, StringComparison.Ordinal);
    }

    [Fact]
    public void NavigationDragLookupUsesAnIndexAndParentChain()
    {
        var navigation = ReadNavigationPanel();

        Assert.Contains("_itemsById", navigation, StringComparison.Ordinal);
        Assert.Contains("_draggedItem", navigation, StringComparison.Ordinal);
        Assert.Contains("Parent", navigation, StringComparison.Ordinal);
        Assert.Contains("IsDescendant", navigation, StringComparison.Ordinal);
        Assert.DoesNotContain("source.Traverse().Any", navigation, StringComparison.Ordinal);
    }

    [Fact]
    public void NavigationRefreshPublishesTreeChangesOnTheUiDispatcher()
    {
        var navigation = ReadNavigationPanel();

        Assert.Contains("Dispatcher.UIThread.InvokeAsync", navigation, StringComparison.Ordinal);
        Assert.Contains("_tree.SelectedItem = _selected", navigation, StringComparison.Ordinal);
        Assert.Contains("Dispatcher.UIThread.Post(() => _ = RefreshAsync(_selected?.NodeId))", navigation,
            StringComparison.Ordinal);
    }

    private static string ReadNavigationPanel()
    {
        return File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "src",
            "tndrft.Plugins",
            "tndrft.Plugin.Navigation",
            "NavigationPanel.cs"));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "tndrft.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the tndrft repository root.");
    }
}
