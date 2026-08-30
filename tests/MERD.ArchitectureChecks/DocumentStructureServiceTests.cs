using MERD.Application.Services;
using MERD.Domain.Documents;
using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class DocumentStructureServiceTests
{
    [Fact]
    public void StructureCommandsPreserveTreeRulesAcrossEveryPlacement()
    {
        var session = new DocumentSession();
        var structure = new DocumentStructureService(session);
        var originalPage = session.Snapshot.FindFirstPage()!;

        var chapter = structure.AddChapter(null, "   ");
        Assert.Equal("New chapter", chapter.Title);
        var first = structure.AddPage(chapter, " First ");
        var second = structure.AddPage(first, new string('x', 300));
        Assert.Equal(240, second.Title.Length);
        Assert.Equal(chapter.Id, structure.FindParent(first)!.Id);
        Assert.Null(structure.FindParent(chapter));

        Assert.False(structure.CanMove(first, first, DocumentNodeMovePlacement.Before));
        Assert.False(structure.CanMove(chapter, first, DocumentNodeMovePlacement.Inside));
        Assert.False(structure.CanMove(first, null, DocumentNodeMovePlacement.Before));
        Assert.False(structure.CanMove(first, chapter, (DocumentNodeMovePlacement)999));
        Assert.True(structure.Move(second, first, DocumentNodeMovePlacement.Before));
        Assert.True(structure.Move(second, first, DocumentNodeMovePlacement.After));
        Assert.False(structure.Move(second, first, DocumentNodeMovePlacement.After));
        Assert.True(structure.Move(first, chapter, DocumentNodeMovePlacement.Inside));
        var originalChapter = structure.FindParent(originalPage)!;
        Assert.True(structure.Move(chapter, originalChapter, DocumentNodeMovePlacement.Inside));
        Assert.True(structure.Move(chapter, null, DocumentNodeMovePlacement.Root));

        Assert.False(structure.Rename(first, "First"));
        Assert.True(structure.Rename(first, "Renamed"));
        Assert.True(structure.Delete(second));
        Assert.True(structure.Delete(first));
        Assert.False(structure.Delete(originalPage));
        Assert.False(structure.Rename(second, "stale"));
        Assert.False(structure.Move(second, chapter, DocumentNodeMovePlacement.Inside));
    }

    [Fact]
    public void AddingAPageCreatesAContainerWhenTheDocumentHasOnlyARootPage()
    {
        var onlyPage = DocumentNode.PageNode("Only");
        var project = MERD.Domain.DocumentProject.CreateNew("flat").WithDocument(
            MERD.Domain.DocumentProject.CreateNew("flat").Document.WithNodes([onlyPage]));
        var session = new DocumentSession();
        session.LoadDocument(project, null, false);
        var structure = new DocumentStructureService(session);

        var added = structure.AddPage(null, "Added");

        Assert.NotNull(structure.FindParent(added));
        Assert.Equal(2, session.Snapshot.Document.Traverse().Count(node => node.IsPage));
    }
}
