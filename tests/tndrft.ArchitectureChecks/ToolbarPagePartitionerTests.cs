using tndrft.Avalonia.Docking;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed partial class ArchitectureComplianceTests
{
    [Fact]
    public void ToolbarPaginationKeepsGroupsWholeAndOrdered()
    {
        var pages = ToolbarPagePartitioner.Partition([40, 35, 50, 20], 80);

        Xunit.Assert.Equal(
            [new ToolbarPageRange(0, 2), new ToolbarPageRange(2, 2)],
            pages);
    }

    [Fact]
    public void OversizedToolbarGroupOccupiesOnePage()
    {
        var pages = ToolbarPagePartitioner.Partition([120, 30, 30], 80);

        Xunit.Assert.Equal(
            [new ToolbarPageRange(0, 1), new ToolbarPageRange(1, 2)],
            pages);
    }

    [Fact]
    public void EmptyToolbarStillHasOnePage()
    {
        var pages = ToolbarPagePartitioner.Partition([], 80);

        Xunit.Assert.Equal([new ToolbarPageRange(0, 0)], pages);
    }
}
