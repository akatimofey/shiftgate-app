using System.Globalization;

namespace ChromeUrlRouter.Windows.Shell;

/// <summary>A shortcut with this name exists but belongs to something else; it is never changed.</summary>
public sealed class ShortcutConflictException : IOException
{
    public ShortcutConflictException()
        : base("A different shortcut with this name already exists. It was not changed.")
    {
    }

    public ShortcutConflictException(string message)
        : base(message)
    {
    }

    public ShortcutConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The written shortcut did not read back as specified; nothing was replaced.</summary>
public sealed class ShortcutVerificationException : IOException
{
    public ShortcutVerificationException()
        : base("The shortcut did not verify after writing. Nothing was replaced.")
    {
    }

    public ShortcutVerificationException(string message)
        : base(message)
    {
    }

    public ShortcutVerificationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public enum ShortcutChange
{
    Created,
    Updated,
    Unchanged,
}

/// <param name="Change">What happened to the file.</param>
/// <param name="BackupPath">Copy of the previous file when it was replaced or retired.</param>
public sealed record ShortcutWriteResult(ShortcutChange Change, string? BackupPath);

public interface IShortcutService
{
    ShortcutInfo? Read(string path);

    /// <summary>
    /// Creates or updates the shortcut at <paramref name="path"/> so it holds exactly <paramref name="spec"/>.
    /// An existing file is replaced only when <paramref name="isOwned"/> accepts it (otherwise
    /// <see cref="ShortcutConflictException"/>), after a backup. Idempotent: an identical file is left alone.
    /// </summary>
    ShortcutWriteResult Write(string path, ShortcutSpec spec, Func<ShortcutInfo, bool> isOwned);

    /// <summary>Moves an owned shortcut into the backup folder (used when a profile was renamed).</summary>
    string Retire(string path, Func<ShortcutInfo, bool> isOwned);
}

/// <summary>
/// Shortcut Manager core: stage, verify, back up, replace, verify again, roll back on failure. Staging and backups
/// live in the router's data folder, never next to the user's shortcuts.
/// </summary>
public sealed class ShortcutService : IShortcutService
{
    private readonly IShortcutFile file;
    private readonly string workFolder;
    private readonly TimeProvider time;

    /// <param name="workFolder">Router data folder for staging (<c>shortcuts\staging</c>) and backups (<c>shortcuts\backup</c>).</param>
    public ShortcutService(IShortcutFile file, string workFolder, TimeProvider time)
    {
        this.file = file ?? throw new ArgumentNullException(nameof(file));
        ArgumentException.ThrowIfNullOrWhiteSpace(workFolder);
        this.workFolder = Path.GetFullPath(workFolder);
        this.time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public string BackupFolder => Path.Combine(workFolder, "backup");

    private string StagingFolder => Path.Combine(workFolder, "staging");

    public ShortcutInfo? Read(string path) => file.Read(path);

    public ShortcutWriteResult Write(string path, ShortcutSpec spec, Func<ShortcutInfo, bool> isOwned)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(isOwned);
        if (!Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(spec.TargetPath) || !Path.IsPathFullyQualified(spec.IconPath) || !Path.IsPathFullyQualified(spec.WorkingDirectory))
        {
            throw new ArgumentException("Shortcut, target, icon and folder paths must be absolute.", nameof(spec));
        }

        bool existed = File.Exists(path);
        if (existed)
        {
            var current = file.Read(path);
            if (current is null || !isOwned(current))
            {
                throw new ShortcutConflictException();
            }

            if (spec.IsSatisfiedBy(current))
            {
                return new ShortcutWriteResult(ShortcutChange.Unchanged, null);
            }
        }

        Directory.CreateDirectory(StagingFolder);
        string stage = Path.Combine(StagingFolder, Guid.NewGuid().ToString("N") + ".lnk");
        string? backup = null;
        bool copied = false;
        try
        {
            file.Write(stage, spec);
            if (file.Read(stage) is not { } staged || !spec.IsSatisfiedBy(staged))
            {
                throw new ShortcutVerificationException();
            }

            if (existed)
            {
                backup = Backup(path);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            copied = true;
            FileRetry.Run(() => File.Copy(stage, path, overwrite: true));
            if (file.Read(path) is not { } written || !spec.IsSatisfiedBy(written))
            {
                Restore(path, backup, existed);
                throw new ShortcutVerificationException();
            }

            return new ShortcutWriteResult(existed ? ShortcutChange.Updated : ShortcutChange.Created, backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && ex is not ShortcutVerificationException && ex is not ShortcutConflictException)
        {
            if (copied)
            {
                Restore(path, backup, existed);
            }

            throw;
        }
        finally
        {
            if (File.Exists(stage))
            {
                File.Delete(stage);
            }
        }
    }

    public string Retire(string path, Func<ShortcutInfo, bool> isOwned)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(isOwned);
        var current = file.Read(path);
        if (current is null || !isOwned(current))
        {
            throw new ShortcutConflictException();
        }

        string backup = Backup(path);
        FileRetry.Run(() => File.Delete(path));
        return backup;
    }

    /// <summary>
    /// Copies the file to backup\&lt;time&gt;\&lt;source folder name&gt;\&lt;file&gt;: desktop and Start menu shortcuts share
    /// a name, so each keeps its own copy; a repeat in the same millisecond gets a numbered name.
    /// </summary>
    private string Backup(string path)
    {
        string source = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(path))) ?? "root";
        string folder = Path.Combine(BackupFolder, time.GetLocalNow().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture), source);
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, Path.GetFileName(path));
        for (int n = 2; File.Exists(target); n++)
        {
            target = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + " (" + n.ToString(CultureInfo.InvariantCulture) + ")" + Path.GetExtension(path));
        }

        string copyTarget = target;
        FileRetry.Run(() => File.Copy(path, copyTarget, overwrite: false));
        return target;
    }

    /// <summary>After the target was touched: puts the previous file back, or removes a file this call created.</summary>
    private static void Restore(string path, string? backup, bool existed)
    {
        try
        {
            if (backup is not null && File.Exists(backup))
            {
                File.Copy(backup, path, overwrite: true);
            }
            else if (!existed && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The backup stays in the backup folder; the caller reports the failure.
        }
    }
}
