using tndrft.Plugin.SDK;
using Xunit;

namespace tndrft.ArchitectureChecks;

public sealed class PageTabContractTests
{
    [Fact]
    public void SelectPageRequestKeepsActivateExistingSemantics()
    {
        var pageId = Guid.NewGuid();
        var request = new SelectPluginPageRequest(pageId);

        Assert.Equal(pageId, request.PageNodeId);
        Assert.Equal(1, request.ContractVersion);
    }

    [Fact]
    public void OpenPageRequestDefaultsToNewTabWithoutAvaloniaTypes()
    {
        var request = new OpenPluginPageRequest(Guid.NewGuid());

        Assert.Equal(PluginPageOpenMode.NewTab, request.Mode);
        Assert.Equal(1, request.ContractVersion);
    }

    [Fact]
    public void OpenPageRequestCanExplicitlyActivateAnExistingTab()
    {
        var pageId = Guid.NewGuid();
        var request = new OpenPluginPageRequest(
            pageId,
            PluginPageOpenMode.ActivateExisting,
            ContractVersion: 1);

        Assert.Equal(pageId, request.PageNodeId);
        Assert.Equal(PluginPageOpenMode.ActivateExisting, request.Mode);
    }
}
