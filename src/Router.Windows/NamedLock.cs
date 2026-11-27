using System.Security.Cryptography;
using System.Text;

namespace ChromeUrlRouter.Windows;

/// <summary>The lock could not be taken in time (another router process or Settings is writing).</summary>
public sealed class LockTimeoutException : IOException
{
    public LockTimeoutException()
        : base("Another ShiftGate process is changing this file. Try again.")
    {
    }

    public LockTimeoutException(string message)
        : base(message)
    {
    }

    public LockTimeoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Inter-process lock for one file or folder of the current Windows session: a named mutex
/// <c>Local\ChromeURLRouter.&lt;scope&gt;.&lt;hash of the full path&gt;</c>. The path is hashed so it never appears in
/// kernel object names. A mutex left by a crashed process is taken over (abandoned mutex), so a crash never blocks
/// the router permanently.
/// </summary>
internal sealed class NamedLock : IDisposable
{
    private readonly Mutex mutex;
    private bool owned;

    private NamedLock(Mutex mutex)
    {
        this.mutex = mutex;
        owned = true;
    }

    /// <exception cref="LockTimeoutException">Not acquired within <paramref name="timeout"/>.</exception>
    public static NamedLock Acquire(string scope, string path, TimeSpan timeout)
    {
        var mutex = new Mutex(initiallyOwned: false, Name(scope, path));
        bool acquired;
        try
        {
            acquired = mutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        if (!acquired)
        {
            mutex.Dispose();
            throw new LockTimeoutException();
        }

        return new NamedLock(mutex);
    }

    internal static string Name(string scope, string path)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()));
        return @"Local\ChromeURLRouter." + scope + "." + Convert.ToHexString(hash, 0, 16);
    }

    public void Dispose()
    {
        if (owned)
        {
            owned = false;
            mutex.ReleaseMutex();
        }

        mutex.Dispose();
    }
}
