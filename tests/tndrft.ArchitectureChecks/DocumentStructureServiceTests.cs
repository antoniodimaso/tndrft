using tndrft.Application.Services;
using tndrft.Domain.Documents;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class DocumentStructureServiceTests
{
    [Fact]
    public async Task StructureCommandsPreserveTreeRulesAcrossEveryPlacement()
    {
        var session = new DocumentSession();
        var structure = new DocumentStructureService(session);
        var originalPage = session.Snapshot.FindFirstPage()!;

        var chapter = await structure.AddChapterAsync(null, "   ");
        Assert.Equal("New chapter", chapter.Title);
        var first = await structure.AddPageAsync(chapter, " First ");
        var second = await structure.AddPageAsync(first, new string('x', 300));
        Assert.Equal(240, second.Title.Length);
        Assert.Equal(chapter.Id, structure.FindParent(first)!.Id);
        Assert.Null(structure.FindParent(chapter));

        Assert.False(structure.CanMove(first, first, DocumentNodeMovePlacement.Before));
        Assert.False(structure.CanMove(chapter, first, DocumentNodeMovePlacement.Inside));
        Assert.False(structure.CanMove(first, null, DocumentNodeMovePlacement.Before));
        Assert.False(structure.CanMove(first, chapter, (DocumentNodeMovePlacement)999));
        Assert.True(await structure.MoveAsync(second, first, DocumentNodeMovePlacement.Before));
        Assert.True(await structure.MoveAsync(second, first, DocumentNodeMovePlacement.After));
        Assert.False(await structure.MoveAsync(second, first, DocumentNodeMovePlacement.After));
        Assert.True(await structure.MoveAsync(first, chapter, DocumentNodeMovePlacement.Inside));
        var originalChapter = structure.FindParent(originalPage)!;
        Assert.True(await structure.MoveAsync(chapter, originalChapter, DocumentNodeMovePlacement.Inside));
        Assert.True(await structure.MoveAsync(chapter, null, DocumentNodeMovePlacement.Root));

        Assert.False(await structure.RenameAsync(first, "First"));
        Assert.True(await structure.RenameAsync(first, "Renamed"));
        Assert.True(await structure.DeleteAsync(second));
        Assert.True(await structure.DeleteAsync(first));
        Assert.False(await structure.DeleteAsync(originalPage));
        Assert.False(await structure.RenameAsync(second, "stale"));
        Assert.False(await structure.MoveAsync(second, chapter, DocumentNodeMovePlacement.Inside));
    }

    [Fact]
    public async Task AddingAPageCreatesAContainerWhenTheDocumentHasOnlyARootPage()
    {
        var onlyPage = DocumentNode.PageNode("Only");
        var project = tndrft.Domain.DocumentProject.CreateNew("flat").WithDocument(
            tndrft.Domain.DocumentProject.CreateNew("flat").Document.WithNodes([onlyPage]));
        var session = new DocumentSession();
        await session.LoadDocumentAsync(project, null, false);
        var structure = new DocumentStructureService(session);

        var added = await structure.AddPageAsync(null, "Added");

        Assert.NotNull(structure.FindParent(added));
        Assert.Equal(2, session.Snapshot.Document.Traverse().Count(node => node.IsPage));
    }
}
