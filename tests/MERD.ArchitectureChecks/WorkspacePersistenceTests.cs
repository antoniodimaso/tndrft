using System.Collections.Immutable;
using MERD.Avalonia.Docking;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class WorkspacePersistenceTests
{
    [Fact]
    public void LayoutStoreRoundTripsVersionedStateAndIgnoresCorruptData()
    {
        var directory = Directory.CreateTempSubdirectory("merd-workspace-");
        try
        {
            var path = Path.Combine(directory.FullName, "workspace-layout.json");
            var store = new WorkspaceLayoutStore(path);
            var state = WorkspaceLayoutState.CreateDefault(
            [
                new WorkspacePanelDescriptor(
                    "merd.core.toolbar", "Toolbar", WorkspaceDockPlacement.Top, true,
                    Capabilities: WorkspacePanelCapabilities.IsRequired),
                new WorkspacePanelDescriptor(
                    "merd.core.editor", "Editor", WorkspaceDockPlacement.Center, true,
                    Capabilities: WorkspacePanelCapabilities.IsRequired)
            ]);

            Assert.True(store.Save(state));
            var restored = store.Load();
            Assert.NotNull(restored);
            Assert.Equal(state.SchemaVersion, restored!.SchemaVersion);
            Assert.Equal(state.ActivePanelId, restored.ActivePanelId);
            Assert.Equal(
                state.Panels.Select(panel => panel.PanelId),
                restored.Panels.Select(panel => panel.PanelId));

            File.WriteAllText(path, "{ not a workspace layout }");
            Assert.Null(store.Load());
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    [Fact]
    public void PageTabsAreStoredPerDocumentWithStableOrderAndActivePage()
    {
        var directory = Directory.CreateTempSubdirectory("merd-tabs-");
        try
        {
            var store = new WorkspacePageTabsStore(
                Path.Combine(directory.FullName, "workspace-page-tabs.json"));
            var firstDocument = Guid.NewGuid();
            var secondDocument = Guid.NewGuid();
            var firstPage = Guid.NewGuid();
            var secondPage = Guid.NewGuid();
            var otherPage = Guid.NewGuid();

            Assert.True(store.Save(firstDocument, [firstPage, secondPage], secondPage));
            Assert.True(store.Save(secondDocument, [otherPage], otherPage));

            var first = store.Load(firstDocument);
            Assert.NotNull(first);
            Assert.True(first!.PageNodeIds.SequenceEqual([firstPage, secondPage]));
            Assert.Equal(secondPage, first.ActivePageNodeId);
            Assert.True(store.Load(secondDocument)!.PageNodeIds.SequenceEqual([otherPage]));
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }
}
