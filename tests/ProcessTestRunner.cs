using System.Diagnostics;

namespace ChromeUrlRouter.Testing;

internal static class ProcessTestRunner
{
    public static (int Code, string Output) Run(ProcessStartInfo start, TimeSpan timeout, CancellationToken cancellation)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException("The test process did not start.");
        using var stdout = start.RedirectStandardOutput ? process.StandardOutput : null;
        var read = stdout?.ReadToEndAsync(cancellation) ?? Task.FromResult(string.Empty);
        try
        {
            Task.WhenAll(process.WaitForExitAsync(cancellation), read)
                .WaitAsync(timeout, cancellation).GetAwaiter().GetResult();
            return (process.ExitCode, read.GetAwaiter().GetResult());
        }
        finally
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited)
                {
                    // The process exited as the timeout was handled.
                }

                _ = process.WaitForExit(TimeSpan.FromSeconds(5));
            }
        }
    }
}
