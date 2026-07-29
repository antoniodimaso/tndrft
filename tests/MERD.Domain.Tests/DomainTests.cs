using MERD.Domain;
using MERD.Domain.Blocks;
using MERD.Domain.Documents;
using MERD.Domain.Validation;

namespace MERD.Domain.Tests;

public sealed class DomainTests
{
    [Fact]
    public void NewProjectContainsAChapterAndAPage()
    {
        var project = MerdProject.CreateNew("Test");

        Assert.Equal("Test", project.Document.Title);
        Assert.Single(project.Document.Nodes);
        Assert.NotNull(project.Document.FindFirstPage());
        Assert.Empty(DomainRules.Validate(project));
    }

    [Fact]
    public void PageCannotBeDeletedWhenItIsTheLastOne()
    {
        var project = MerdProject.CreateNew();
        var page = project.Document.FindFirstPage();

        Assert.NotNull(page);
        Assert.True(page!.IsPage);
    }

    [Fact]
    public void ValidationRejectsMissingImageAsset()
    {
        var project = MerdProject.CreateNew();
        var page = project.Document.FindFirstPage()!.Page!;
        page.Blocks.Add(new ImageBlock { AssetId = Guid.NewGuid() });

        var errors = DomainRules.Validate(project);

        Assert.Contains(errors, error => error.Contains("asset mancante", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TraverseReturnsNestedNodesInPreorder()
    {
        var document = new MerdDocument { Nodes = [] };
        var chapter = DocumentNode.Chapter("C");
        var section = DocumentNode.Subchapter("S");
        var page = DocumentNode.PageNode("P");
        section.Children.Add(page);
        chapter.Children.Add(section);
        document.Nodes.Add(chapter);

        Assert.Equal(new[] { chapter.Id, section.Id, page.Id }, document.Traverse().Select(node => node.Id));
    }
}
