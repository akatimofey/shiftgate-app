using System.Text;

namespace ChromeUrlRouter.Windows;

/// <summary>
/// Creates a file only when nothing exists at its path (v0.7 MSI <c>--init-config</c>). The text is written to a
/// temporary file in the same folder, flushed, then moved into place without replacing (MoveFileEx without
/// MOVEFILE_REPLACE_EXISTING, atomic on one volume). A reader sees no file or the complete file, never a part. An
/// existing file, even an empty or corrupt one, or a folder with that name is never touched: when another process
/// creates the file first, the move fails and this call reports that the file was kept.
/// </summary>
internal static class AtomicFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <param name="beforePublish">Test hook: runs after the temporary file is written, before it is moved.</param>
    /// <returns>True when this call created the file; false when something already existed at the path.</returns>
    public static bool CreateIfMissing(string path, string text, Action? beforePublish = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);
        if (Path.Exists(path))
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Utf8NoBom.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }

            beforePublish?.Invoke();

            // A move that fails because the file appeared meanwhile is retried by FileRetry like a sharing
            // violation; the next attempt sees the file and keeps it.
            return FileRetry.Run(() =>
            {
                if (Path.Exists(path))
                {
                    return false;
                }

                File.Move(temporary, path, overwrite: false);
                return true;
            });
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
