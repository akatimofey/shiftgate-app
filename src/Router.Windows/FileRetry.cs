namespace ChromeUrlRouter.Windows;

/// <summary>
/// A file that was just written can be held for a moment by antivirus scanning or the search indexer (sharing
/// violation, access denied). Short retries cover that; a missing file or folder is never retried. Total wait is
/// about one second, so a real problem still fails quickly and closed.
/// </summary>
internal static class FileRetry
{
    private const int Attempts = 10;

    public static void Run(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (attempt < Attempts && IsTransient(ex))
            {
                Thread.Sleep(20 * attempt);
            }
        }
    }

    public static T Run<T>(Func<T> action)
    {
        T result = default!;
        Run(() => { result = action(); });
        return result;
    }

    private static bool IsTransient(Exception ex) =>
        ex is UnauthorizedAccessException
        || (ex is IOException && ex is not FileNotFoundException and not DirectoryNotFoundException and not PathTooLongException and not LockTimeoutException);
}
