using System.Collections.Immutable;
using tndrft.Avalonia.Docking;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class WorkspacePersistenceTests
{
    [Fact]
    public async Task LayoutStoreRoundTripsVersionedStateAndRejectsCorruptData()
    {
        var directory = Directory.CreateTempSubdirectory("tndrft-workspace-");
        try
        {
            var path = Path.Combine(directory.FullName, "workspace-layout.json");
            var store = new WorkspaceLayoutStore(path);
            var state = WorkspaceLayoutState.CreateDefault(
            [
                new WorkspacePanelLayoutRecord(
                    "tndrft.core.toolbar", "Toolbar", WorkspaceDockPlacement.Top, true,
                    Capabilities: WorkspacePanelCapabilities.IsRequired),
                new WorkspacePanelLayoutRecord(
                    "tndrft.core.editor", "Editor", WorkspaceDockPlacement.Center, true,
                    Capabilities: WorkspacePanelCapabilities.IsRequired)
            ]);

            await store.SaveAsync(state);
            var restored = await store.LoadAsync();
            Assert.NotNull(restored);
            Assert.Equal(state.SchemaVersion, restored!.SchemaVersion);
            Assert.Equal(state.ActivePanelId, restored.ActivePanelId);
            Assert.Equal(
                state.Panels.Select(panel => panel.PanelId),
                restored.Panels.Select(panel => panel.PanelId));

            await File.WriteAllTextAsync(path, "{ not a workspace layout }");
            await Assert.ThrowsAsync<WorkspacePersistenceException>(() => store.LoadAsync());
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }

    [Fact]
    public async Task PageTabsAreStoredPerDocumentWithStableOrderAndActivePage()
    {
        var directory = Directory.CreateTempSubdirectory("tndrft-tabs-");
        try
        {
            var store = new WorkspacePageTabsStore(
                Path.Combine(directory.FullName, "workspace-page-tabs.json"));
            var firstDocument = Guid.NewGuid();
            var secondDocument = Guid.NewGuid();
            var firstPage = Guid.NewGuid();
            var secondPage = Guid.NewGuid();
            var otherPage = Guid.NewGuid();

            await store.SaveAsync(firstDocument, [firstPage, secondPage], secondPage);
            await store.SaveAsync(secondDocument, [otherPage], otherPage);

            var first = await store.LoadAsync(firstDocument);
            Assert.NotNull(first);
            Assert.True(first!.PageNodeIds.SequenceEqual([firstPage, secondPage]));
            Assert.Equal(secondPage, first.ActivePageNodeId);
            Assert.True((await store.LoadAsync(secondDocument))!.PageNodeIds.SequenceEqual([otherPage]));
        }
        finally
        {
            Directory.Delete(directory.FullName, recursive: true);
        }
    }
}
