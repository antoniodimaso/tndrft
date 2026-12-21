using tndrft.Avalonia.Docking;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class ToolbarPreviewPlannerTests
{
    [Theory]
    [InlineData(5, "drag", "first", "second", "third")]
    [InlineData(15, "first", "drag", "second", "third")]
    [InlineData(35, "first", "second", "drag", "third")]
    [InlineData(90, "first", "second", "drag", "third")]
    public void PreviewPlacesWholeGroupAtMeasuredInsertionSlot(
        double pointerCoordinate, params string[] expected)
    {
        string[] original = ["first", "drag", "second", "third"];
        (string Item, double Center)[] visible = [("first", 10), ("second", 30)];

        var preview = ToolbarPreviewPlanner.Place(original, "drag", visible, pointerCoordinate);

        Assert.Equal(expected, preview);
        Assert.Equal(["first", "drag", "second", "third"], original);
    }

    [Fact]
    public void PreviewCanInsertIntoAnotherPageWithoutChangingTheSourceOrder()
    {
        string[] original = ["drag", "first", "second", "third"];
        (string Item, double Center)[] nextPage = [("second", 24), ("third", 72)];

        var preview = ToolbarPreviewPlanner.Place(original, "drag", nextPage, 60);

        Assert.Equal(["first", "second", "drag", "third"], preview);
        Assert.Equal(["drag", "first", "second", "third"], original);
    }

    [Fact]
    public void PreviewWithOnlyTheDraggedGroupOnThePageKeepsItsSlot()
    {
        string[] current = ["first", "drag", "last"];

        var preview = ToolbarPreviewPlanner.Place(current, "drag", [], 100);

        Assert.Equal(current, preview);
    }
}
