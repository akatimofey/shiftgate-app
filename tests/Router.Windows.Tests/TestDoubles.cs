using System.Diagnostics;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Windows.Chrome;
using ChromeUrlRouter.Windows.Routing;

namespace ChromeUrlRouter.Windows.Tests;

internal sealed class StubLocator(string path) : IChromeLocator
{
    public string Find() => path;
}

internal sealed class ThrowingLocator(Exception exception) : IChromeLocator
{
    public string Find() => throw exception;
}

internal sealed class RecordingStarter : IProcessStarter
{
    public List<ProcessStartInfo> Started { get; } = [];

    public void Start(ProcessStartInfo startInfo) => Started.Add(startInfo);
}

internal sealed class AllowPolicy : IChromePolicyGuard
{
    public void EnsureUserDataDirNotManaged()
    {
    }
}

internal sealed class DenyPolicy : IChromePolicyGuard
{
    public void EnsureUserDataDirNotManaged() => throw new ChromePolicyException();
}

internal sealed class FakeChooser(string? answer, bool remember = false) : IProfileChooser
{
    public int Calls { get; private set; }

    public ChooserDecision? Choose(RouterConfiguration configuration, Uri url)
    {
        Calls++;
        return answer is null ? null : new ChooserDecision(answer, remember);
    }
}
