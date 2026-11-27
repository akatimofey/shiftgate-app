using System.Diagnostics;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Windows.Chrome;

namespace ChromeUrlRouter.Windows.Tests;

public sealed class ProfileIsolationGuardTests
{
    private const string Root = @"C:\Local";

    private static ProfileIsolationGuard LinkAt(string linkPath) => new(path =>
        string.Equals(path, linkPath, StringComparison.OrdinalIgnoreCase)
            ? FileAttributes.Directory | FileAttributes.ReparsePoint
            : FileAttributes.Directory);

    [Theory]
    [InlineData(@"C:\Local\Google")]
    [InlineData(@"C:\Local\Google\Chrome")]
    [InlineData(@"C:\Local\Google\Chrome\User Data")]
    public void ReparsePointAnywhereBelowRootFailsClosed(string link)
    {
        Assert.Throws<ProfileIsolationException>(() => LinkAt(link).EnsureNoLinks(Root, @"C:\Local\Google\Chrome\User Data"));
    }

    [Fact]
    public void RootItselfIsNotChecked()
    {
        LinkAt(@"C:\Local").EnsureNoLinks(Root, @"C:\Local\Google\Chrome\User Data");
    }

    [Fact]
    public void MissingFoldersArePermitted()
    {
        new ProfileIsolationGuard(_ => null).EnsureNoLinks(Root, @"C:\Local\Google\Chrome-Clients\client-0123456789abcdef0123456789abcdef");
    }

    [Theory]
    [InlineData(@"C:\Other\Google\Chrome-Work")]
    [InlineData(@"C:\Local")]
    [InlineData(@"C:\LocalX\Google\Chrome-Work")]
    [InlineData(@"C:\Local\..\Other\Chrome")]
    public void DirectoryOutsideRootFailsClosed(string dataDirectory)
    {
        Assert.Throws<ProfileIsolationException>(() => new ProfileIsolationGuard(_ => null).EnsureNoLinks(Root, dataDirectory));
    }

    [Fact]
    public void RealJunctionIsDetected()
    {
        using var folder = new TempFolder();
        string shared = Directory.CreateDirectory(folder.File("Shared")).FullName;
        Directory.CreateDirectory(folder.File("Google"));
        string junction = folder.File(@"Google\Chrome-Work");

        var mklink = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in new[] { "/d", "/c", "mklink", "/J", junction, shared })
        {
            mklink.ArgumentList.Add(argument);
        }

        using (var process = Process.Start(mklink)!)
        {
            Assert.True(process.WaitForExit(TimeSpan.FromSeconds(30)));
            Assert.SkipUnless(process.ExitCode == 0 && Directory.Exists(junction), "Could not create a junction in %TEMP%.");
        }

        var guard = ProfileIsolationGuard.CreateDefault();
        Assert.Throws<ProfileIsolationException>(() => guard.EnsureNoLinks(folder.Path, junction));
        guard.EnsureNoLinks(folder.Path, folder.File(@"Google\Chrome-TestProfile"));

        Directory.Delete(junction); // removes the link only, never the target
        Assert.True(Directory.Exists(shared));
    }

    [Fact]
    public void OrdinaryTemporaryProfileFoldersPass()
    {
        using var folder = new TempFolder();
        var resolver = new DataDirectoryResolver(folder.Path);
        var guard = ProfileIsolationGuard.CreateDefault();

        foreach (var profile in new BrowserProfile[]
        {
            new(ProfileIds.Personal, ProfileIds.Personal, "#375C41", Archived: false),
            new("Work", "Work", "#005C96", Archived: false, DataDirectory: "Chrome-Work"),
            new("TestProfile", "Test Profile", "#A6192D", Archived: false, DataDirectory: "Chrome-TestProfile"),
        })
        {
            string path = resolver.Resolve(profile);
            Directory.CreateDirectory(path);
            guard.EnsureNoLinks(resolver.Root, path);
        }
    }

    [Fact(Explicit = true)]
    public void RealProfileFoldersOnThisMachinePassReadOnly()
    {
        // Read-only: attributes of the standard profile folder. Fails if it is a junction or symbolic link.
        var resolver = DataDirectoryResolver.CreateDefault();
        var guard = ProfileIsolationGuard.CreateDefault();
        guard.EnsureNoLinks(resolver.Root, resolver.Resolve(ProfileIds.Personal));
    }
}
