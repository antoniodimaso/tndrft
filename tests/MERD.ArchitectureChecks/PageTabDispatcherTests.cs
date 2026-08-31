using Xunit;

namespace MERD.ArchitectureChecks;

public sealed class PageTabDispatcherTests
{
    [Fact]
    public void SessionAndNavigationEventsMarshalPageTabUpdatesToTheUiDispatcher()
    {
        var controller = ReadPageTabController();

        Assert.Contains("Dispatcher.UIThread.CheckAccess()", controller, StringComparison.Ordinal);
        Assert.Contains("Dispatcher.UIThread.Post(() => OnNavigationChanged(sender, e))", controller,
            StringComparison.Ordinal);
        Assert.Contains("Dispatcher.UIThread.Post(() => OnProjectChanged(sender, e))", controller,
            StringComparison.Ordinal);
        Assert.Contains("Dispatcher.UIThread.Post(() => OnStructureChanged(sender, e))", controller,
            StringComparison.Ordinal);
        Assert.Contains("_view.SetTabs(rendered)", controller, StringComparison.Ordinal);
    }

    private static string ReadPageTabController()
    {
        return File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            "src",
            "MERD.Avalonia",
            "Views",
            "PageTabController.cs"));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MERD.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the MERD repository root.");
    }
}
