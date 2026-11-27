using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Windows.Chrome;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class DataDirectoryResolverTests
{
    [Fact]
    public void CombinesFixedRelativePathsWithRoot()
    {
        var resolver = new DataDirectoryResolver(@"D:\Local");
        Assert.Equal(@"D:\Local\Google\Chrome\User Data", resolver.Resolve("Personal"));
        Assert.Equal(@"D:\Local\Google\Chrome-Work", resolver.Resolve(new BrowserProfile("Work", "Work", "#005C96", Archived: false, DataDirectory: "Chrome-Work")));
        Assert.Equal(@"D:\Local\Google\Chrome-TestProfile", resolver.Resolve(new BrowserProfile("TestProfile", "Test Profile", "#A6192D", Archived: false, DataDirectory: "Chrome-TestProfile")));
    }

    [Fact]
    public void DefaultRootIsLocalAppData()
    {
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DataDirectoryResolver.CreateDefault().Root);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative\\path")]
    [InlineData("C:relative")]
    public void RejectsNonAbsoluteRoots(string root)
    {
        Assert.ThrowsAny<ArgumentException>(() => new DataDirectoryResolver(root));
    }

    [Fact]
    public void RejectsUnknownIds()
    {
        Assert.Throws<ArgumentException>(() => new DataDirectoryResolver(@"D:\Local").Resolve("Ask"));
        // A named ID never derives a folder from its name: without the configured folder there is none.
        Assert.Throws<ArgumentException>(() => new DataDirectoryResolver(@"D:\Local").Resolve("Work"));
        Assert.Throws<ArgumentException>(() => new DataDirectoryResolver(@"D:\Local").Resolve(new BrowserProfile("Work", "Work", "#005C96", Archived: false)));
    }
}
