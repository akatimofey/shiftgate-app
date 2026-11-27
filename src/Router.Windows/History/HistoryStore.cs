using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChromeUrlRouter.Core.Configuration;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Windows.History;

/// <summary>
/// One opened link. <see cref="Kind"/> says what <see cref="Url"/> holds: the link exactly as passed to Chrome
/// (<see cref="HistoryEntryKind.Full"/>), the link without query, fragment and user info
/// (<see cref="HistoryEntryKind.Sanitized"/>), or for a Safe Links wrapper only the destination host
/// (<see cref="HistoryEntryKind.SafeLinkMetadata"/>, never opened or copied).
/// </summary>
public sealed record HistoryEntry(string ProfileId, DateTimeOffset OpenedAt, string Url, HistoryEntryKind Kind = HistoryEntryKind.Full);

/// <summary>What may be saved: history on or off, and whether "Remove sensitive URL data" is on.</summary>
public sealed record HistoryPolicy(bool Enabled, bool RemoveSensitiveData);

/// <summary>Result of sanitizing saved history: counts only, never file names or contents.</summary>
/// <param name="FilesProcessed">Month files that were read and are now sanitized (rewritten or already clean).</param>
/// <param name="FilesSkipped">History files left unchanged: month files that could not be read, validated or written,
/// and set-aside or temporary copies, which are never rewritten. They may still hold full links.</param>
public sealed record HistorySanitizeReport(int FilesProcessed, int FilesSkipped)
{
    public bool ScanIncomplete { get; init; }
}

/// <summary>
/// What automatic history processing currently leaves alone (counts and profile IDs only, never file names or links).
/// </summary>
/// <param name="UnprocessedFiles">Owned history files that the retention and "Remove sensitive URL data" do not apply
/// to: month files that cannot be read or validated (damaged encryption, unsupported version, invalid rows, temporarily
/// locked) and set-aside or temporary copies. Only an explicit Clear deletes them.</param>
/// <param name="RecordingBlockedProfiles">Profiles whose current month file cannot be extended without rewriting data
/// that could not be validated, so new links are not saved for them this month.</param>
public sealed record HistoryHealth(int UnprocessedFiles, IReadOnlyList<string> RecordingBlockedProfiles)
{
    public static HistoryHealth Clean { get; } = new(0, []);

    public bool HasIssues => UnprocessedFiles > 0 || RecordingBlockedProfiles.Count > 0;
}

/// <summary>Entries and health from one read of the history (<see cref="HistoryStore.ReadAllWithHealth"/>).</summary>
public sealed record HistorySnapshot(IReadOnlyList<HistoryEntry> Entries, HistoryHealth Health);

public enum HistoryRetention
{
    /// <summary>Entries older than 12 months are deleted automatically (default).</summary>
    TwelveMonths,

    /// <summary>Entries stay until the profile is removed from the router or the history is cleared.</summary>
    UntilProfileRemoved,
}

/// <summary>Records links after they were opened. Implementations must never throw into the routing flow.</summary>
public interface ILinkHistory
{
    void Record(string profileId, string url);
}

/// <summary>
/// Link History (FR-19, SECURITY.md): the only place the router keeps URLs, and only when the user turned it on.
/// Layout: <c>history\&lt;profile id&gt;\&lt;yyyy-MM&gt;.dat</c> next to config.json, one DPAPI encrypted file per
/// profile and calendar month (UTC). Monthly files keep every write small (only the current month is rewritten)
/// and make the 12 month retention a matter of deleting old files. A named mutex serialises writers (two links
/// opened at once, Settings clearing history); see <see cref="NamedLock"/>. Nothing here logs or reports URLs;
/// exceptions carry no URL.
/// "Remove sensitive URL data": every writer reads the current <see cref="HistoryPolicy"/> inside the lock, and
/// <see cref="ChangePrivacy"/> saves a new policy and sanitizes saved entries while holding the same lock, so a
/// router process started with older settings can never add a full link after existing history was sanitized.
/// </summary>
public sealed class HistoryStore : ILinkHistory
{
    public const string FolderName = "history";

    /// <summary>Longer links are not recorded (the link itself still opens).</summary>
    public const int MaxUrlLength = Core.Routing.UrlPolicy.MaxLength;

    /// <summary>Per profile and month; the oldest entries of that month are dropped beyond it.</summary>
    public const int MaxEntriesPerMonth = 20_000;

    internal const string LockScope = "History";
    private const int FormatVersion = 1;
    private const string Extension = ".dat";
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(3);

    private const string SanitizedKind = "s";
    private const string MetadataKind = "m";

    private static readonly HistoryPolicy FullLinks = new(Enabled: true, RemoveSensitiveData: false);

    private readonly IDataProtector protector;
    private readonly TimeProvider time;
    private readonly Func<HistoryPolicy> policy;
    private readonly Func<HistoryRetention> currentRetention;
    private readonly Func<string, bool> profileExists;

    /// <param name="policy">
    /// Current policy, read again inside the lock for every new entry (from settings.json in the app). Without one,
    /// links are saved in full (tests and callers that decide themselves).
    /// </param>
    public HistoryStore(string directory, HistoryRetention retention, IDataProtector protector, TimeProvider time, Func<HistoryPolicy>? policy = null)
        : this(directory, retention, protector, time, policy, currentRetention: null, profileExists: null)
    {
    }

    public HistoryStore(string directory, HistoryRetention retention, IDataProtector protector, TimeProvider time,
        Func<HistoryPolicy>? policy, Func<HistoryRetention>? currentRetention, Func<string, bool>? profileExists)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory = Path.GetFullPath(directory);
        Retention = retention;
        this.protector = protector ?? throw new ArgumentNullException(nameof(protector));
        this.time = time ?? throw new ArgumentNullException(nameof(time));
        this.policy = policy ?? (() => FullLinks);
        this.currentRetention = currentRetention ?? (() => retention);
        this.profileExists = profileExists ?? (_ => true);
    }

    public string Directory { get; }

    public HistoryRetention Retention { get; }

    public static HistoryStore CreateDefault(string directory, HistoryRetention retention, Func<HistoryPolicy> policy) =>
        new(directory, retention, new DpapiProtector(), TimeProvider.System, policy ?? throw new ArgumentNullException(nameof(policy)));

    public static HistoryStore CreateDefault(string directory, HistoryRetention retention, Func<HistoryPolicy> policy,
        Func<HistoryRetention> currentRetention, Func<string, bool> profileExists) =>
        new(directory, retention, new DpapiProtector(), TimeProvider.System, policy, currentRetention, profileExists);

    /// <summary>Oldest moment still kept under the current retention; null when nothing expires.</summary>
    public DateTimeOffset? Cutoff => currentRetention() == HistoryRetention.TwelveMonths ? time.GetUtcNow().AddMonths(-12) : null;

    /// <summary>
    /// Adds an entry for a link that was opened, as the current policy allows: nothing when history is off, the link
    /// unchanged, or its sanitized form. Ignores invalid profile IDs, over-long URLs and links that cannot be sanitized.
    /// </summary>
    public void Record(string profileId, string url)
    {
        if (!ProfileIds.IsKnownFormat(profileId) || string.IsNullOrEmpty(url) || url.Length > MaxUrlLength)
        {
            return;
        }

        var now = time.GetUtcNow();
        WithLock(() =>
        {
            // Read inside the lock: a policy changed by Settings a moment ago applies to this entry too.
            var current = policy();
            if (!current.Enabled || !CanRecordForProfile(profileId) || !HistoryUrlSanitizer.TryPrepare(url, current.RemoveSensitiveData, out var record))
            {
                return;
            }

            string folder = ProfileFolder(profileId);
            System.IO.Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, MonthKey(now) + Extension);
            var (entries, replace) = ReadFileForRecord(file, profileId);
            if (entries.Any(entry => !HistoryDocumentReader.IsUsable(entry)))
            {
                throw new HistoryReadException(HistoryReadFailure.InvalidEntry);
            }

            entries.Add(ToStored(now.ToUnixTimeMilliseconds(), record));
            if (entries.Count > MaxEntriesPerMonth)
            {
                entries.RemoveRange(0, entries.Count - MaxEntriesPerMonth);
            }

            WriteFile(file, profileId, entries, replace);
            PruneProfile(profileId, Cutoff);
        });
    }

    private bool CanRecordForProfile(string profileId)
    {
        try
        {
            return profileExists(profileId);
        }
        catch (Exception ex) when (ex is ConfigException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Saves a new privacy policy (<paramref name="saveSettings"/>) and, when asked, sanitizes every saved entry of
    /// every profile folder on disk (archived and removed profiles too), all under the history lock. Timestamps,
    /// profiles and retention stay. Full entries become sanitized or metadata entries, and entries that cannot be
    /// sanitized are dropped. Files that cannot be read are left as they are; a file that cannot be written keeps its
    /// previous content (atomic replace). Irreversible: turning the option off later does not restore anything.
    /// Old file content is replaced, not securely erased from the disk.
    /// </summary>
    /// <exception cref="LockTimeoutException">The lock was busy; nothing was saved or changed.</exception>
    public HistorySanitizeReport ChangePrivacy(Action saveSettings, bool sanitizeExisting)
    {
        ArgumentNullException.ThrowIfNull(saveSettings);
        var report = new HistorySanitizeReport(0, 0);
        WithLock(() =>
        {
            saveSettings();
            if (sanitizeExisting)
            {
                try
                {
                    report = SanitizeAll();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The policy has committed. The scan may have changed files before reaching this error.
                    report = report with { ScanIncomplete = true };
                }
            }
        });
        return report;
    }

    /// <summary>
    /// Persists recording consent under the history lock before any requested deletion. Callers may request
    /// deletion only when saving a disabled policy. A save failure leaves history untouched.
    /// </summary>
    /// <returns>False when consent was saved but deletion could not be completed. Consent stays disabled.</returns>
    public bool ChangeRecording(Action saveSettings, bool deleteExisting) => SaveAndClean(saveSettings, deleteExisting ? ClearCore : null);

    /// <summary>Commits retention before pruning under the history lock. False means cleanup was incomplete.</summary>
    public bool ChangeRetention(Action saveSettings) => SaveAndClean(saveSettings, PruneCore);

    private bool SaveAndClean(Action saveSettings, Action? cleanup)
    {
        ArgumentNullException.ThrowIfNull(saveSettings);
        bool deletionComplete = true;
        WithLock(() =>
        {
            saveSettings();
            if (cleanup is not null)
            {
                try
                {
                    cleanup();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    deletionComplete = false;
                }
            }
        });
        return deletionComplete;
    }

    /// <summary>Number of saved entries that still hold a full link with a query or fragment, or a Safe Links wrapper.</summary>
    public int CountUnsanitized()
    {
        int count = 0;
        WithLock(() =>
        {
            foreach (string profileId in ProfileIdsOnDisk())
            {
                foreach (string file in MonthFiles(profileId))
                {
                    count += TryReadFile(file, profileId)?.Count(e => e is { Kind: null } && HistoryDocumentReader.HasTimestamp(e) && NeedsSanitizing(e.Url)) ?? 0;
                }
            }
        });
        return count;
    }

    /// <summary>
    /// True when exactly this entry (time, link, kind) is still saved within the retention.
    /// </summary>
    public bool IsStillSaved(HistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        bool found = false;
        WithLock(() => found = IsCurrentEntry(entry));
        return found;
    }

    /// <summary>Revalidates the entry and runs a synchronous handoff under the same lock as history mutations.</summary>
    public bool TryUseSavedEntry(HistoryEntry entry, Action<string> use)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(use);
        bool found = false;
        WithLock(() =>
        {
            if (entry.Kind == HistoryEntryKind.SafeLinkMetadata || !IsCurrentEntry(entry))
            {
                return;
            }

            use(entry.Url);
            found = true;
        });
        return found;
    }

    private bool IsCurrentEntry(HistoryEntry entry)
    {
        if (!ProfileIds.IsKnownFormat(entry.ProfileId) || (Cutoff is { } cutoff && entry.OpenedAt < cutoff))
        {
            return false;
        }

        long stamp = entry.OpenedAt.ToUnixTimeMilliseconds();
        string file = Path.Combine(ProfileFolder(entry.ProfileId), MonthKey(entry.OpenedAt) + Extension);
        return TryReadFile(file, entry.ProfileId)?.Any(e =>
                HistoryDocumentReader.IsUsable(e)
                && e.Time == stamp
                && string.Equals(e.Url, entry.Url, StringComparison.Ordinal)
                && TryReadKind(e.Kind, out var kind)
                && kind == entry.Kind) ?? false;
    }

    /// <summary>All entries within the retention, newest first. Unreadable files are skipped, never deleted.</summary>
    public IReadOnlyList<HistoryEntry> ReadAll()
    {
        var result = new List<HistoryEntry>();
        WithLock(() =>
        {
            var cutoff = Cutoff;
            foreach (string profileId in ProfileIdsOnDisk())
            {
                result.AddRange(ReadProfile(profileId, cutoff));
            }
        });
        result.Sort((a, b) => b.OpenedAt.CompareTo(a.OpenedAt));
        return result;
    }

    /// <summary>
    /// <see cref="ReadAll"/> and <see cref="CheckHealth"/> in one operation under one history lock (P4-HIST-01, used by
    /// the history page): every month file is read and decrypted once, and its validation result serves both. Only the
    /// per-file state is kept, and only until the call returns; no decrypted history outlives it. The result equals
    /// ReadAll followed by CheckHealth with no change in between.
    /// </summary>
    public HistorySnapshot ReadAllWithHealth()
    {
        var result = new List<HistoryEntry>();
        var health = HistoryHealth.Clean;
        WithLock(() =>
        {
            var states = new Dictionary<string, MonthFileState>(StringComparer.OrdinalIgnoreCase);
            List<StoredEntry>? ReadAndClassify(string file, string profileId)
            {
                var read = ReadMonth(file, profileId);
                states[file] = Classify(read);
                return read.Entries;
            }

            var cutoff = Cutoff;
            foreach (string profileId in ProfileIdsOnDisk())
            {
                result.AddRange(ReadProfile(profileId, cutoff, ReadAndClassify));
            }

            health = CheckHealthCore((file, profileId) => states.TryGetValue(file, out var state) ? state : Classify(ReadMonth(file, profileId)));
        });
        result.Sort((a, b) => b.OpenedAt.CompareTo(a.OpenedAt));
        return new HistorySnapshot(result, health);
    }

    /// <summary>Number of entries for a profile within the retention.</summary>
    public int Count(string profileId)
    {
        if (!ProfileIds.IsKnownFormat(profileId))
        {
            return 0;
        }

        int count = 0;
        WithLock(() => count = ReadProfile(profileId, Cutoff).Count());
        return count;
    }

    /// <summary>Number of stored entries that the 12 month retention would delete (used before switching to it).</summary>
    public int CountOlderThan(DateTimeOffset cutoff)
    {
        long limit = cutoff.ToUnixTimeMilliseconds();
        int count = 0;
        WithLock(() =>
        {
            foreach (string profileId in ProfileIdsOnDisk())
            {
                foreach (string file in MonthFiles(profileId))
                {
                    count += TryReadFile(file, profileId)?.Count(e => HistoryDocumentReader.IsUsable(e) && e.Time < limit) ?? 0;
                }
            }
        });
        return count;
    }

    /// <summary>Deletes the whole history of one profile (remove profile, clear one profile).</summary>
    public void DeleteProfile(string profileId)
    {
        if (!ProfileIds.IsKnownFormat(profileId))
        {
            return;
        }

        WithLock(() => DeleteProfileCore(profileId));
    }

    /// <summary>Removes history after configuration removal, subject to the current profile and retention policy.</summary>
    public void DeleteProfileAfterRemoval(string profileId, bool explicitlySelected)
    {
        if (!ProfileIds.IsKnownFormat(profileId))
        {
            return;
        }

        WithLock(() =>
        {
            if (!profileExists(profileId) && (explicitlySelected || currentRetention() == HistoryRetention.UntilProfileRemoved))
            {
                DeleteProfileCore(profileId);
            }
        });
    }

    private void DeleteProfileCore(string profileId)
    {
        string folder = ProfileFolder(profileId);
        if (!HasPlainHistoryRoot() || !IsPlainDirectory(folder))
        {
            return;
        }

        foreach (string file in OwnedFiles(profileId))
        {
            FileRetry.Run(() => File.Delete(file));
        }

        if (!System.IO.Directory.EnumerateFileSystemEntries(folder).Any())
        {
            System.IO.Directory.Delete(folder);
        }
    }

    /// <summary>Deletes the history of every profile, including profiles no longer in the configuration.</summary>
    public void Clear() => WithLock(ClearCore);

    private void ClearCore()
    {
        if (!HasPlainHistoryRoot())
        {
            return;
        }

        foreach (string profileId in ProfileIdsOnDisk())
        {
            DeleteProfileCore(profileId);
        }
    }

    /// <summary>Profiles with owned on-disk history, independent of the number of readable entries.</summary>
    public IReadOnlyList<string> ProfilesWithArtifacts()
    {
        string[] profiles = [];
        WithLock(() =>
        {
            if (HasPlainHistoryRoot())
            {
                profiles = ProfileIdsOnDisk().Where(id => OwnedFiles(id).Any()).ToArray();
            }
        });
        return profiles;
    }

    private bool HasPlainHistoryRoot()
    {
        for (var path = new DirectoryInfo(Directory); path is not null; path = path.Parent)
        {
            if (!IsPlainDirectory(path.FullName))
            {
                return false;
            }
        }

        return true;
    }

    private IEnumerable<string> OwnedFiles(string profileId)
    {
        string folder = ProfileFolder(profileId);
        if (!IsPlainDirectory(folder))
        {
            return [];
        }

        return System.IO.Directory.EnumerateFiles(folder)
            .Where(file => IsOwnedFileName(Path.GetFileName(file)) && !File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint));
    }

    private static bool IsOwnedFileName(string name)
    {
        if (name.Length < 11 || !IsMonthKey(name[..7]) || !name.AsSpan(7, 4).Equals(Extension, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        const string unreadable = ".unreadable-";
        var suffix = name.AsSpan(11);
        return suffix.IsEmpty
            || (suffix.StartsWith(unreadable, StringComparison.OrdinalIgnoreCase)
                && long.TryParse(suffix[unreadable.Length..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            || (suffix.Length == 37 && suffix[0] == '.' && suffix.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                && Guid.TryParseExact(suffix[1..33], "N", out _));
    }

    /// <summary>
    /// Read-only check of what automatic processing leaves alone (see <see cref="HistoryHealth"/>). Nothing is moved,
    /// rewritten or deleted. Settings shows the result on the history page.
    /// </summary>
    public HistoryHealth CheckHealth()
    {
        var health = HistoryHealth.Clean;
        WithLock(() => health = CheckHealthCore((file, profileId) => Classify(ReadMonth(file, profileId))));
        return health;
    }

    /// <summary>The body of <see cref="CheckHealth"/>; the caller holds the history lock.</summary>
    private HistoryHealth CheckHealthCore(Func<string, string, MonthFileState> stateOf)
    {
        if (!HasPlainHistoryRoot())
        {
            return HistoryHealth.Clean;
        }

        int unprocessed = 0;
        var blocked = new List<string>();
        string currentMonth = MonthKey(time.GetUtcNow()) + Extension;
        foreach (string profileId in ProfileIdsOnDisk())
        {
            foreach (string file in OwnedFiles(profileId))
            {
                string name = Path.GetFileName(file);
                if (name.Length != currentMonth.Length)
                {
                    // A set-aside (*.unreadable-*) or temporary copy: never read, pruned or sanitized.
                    unprocessed++;
                    continue;
                }

                var state = stateOf(file, profileId);
                if (state == MonthFileState.Usable)
                {
                    continue;
                }

                unprocessed++;
                if (state == MonthFileState.BlocksRecording && string.Equals(name, currentMonth, StringComparison.OrdinalIgnoreCase))
                {
                    blocked.Add(profileId);
                }
            }
        }

        return unprocessed == 0 && blocked.Count == 0 ? HistoryHealth.Clean : new HistoryHealth(unprocessed, blocked);
    }

    private enum MonthFileState
    {
        Usable,

        /// <summary>Cannot be read now; recording sets a damaged file aside, so it does not stop new entries.</summary>
        Unreadable,

        /// <summary>Readable or recognized, but holds data that recording must not rewrite (see <see cref="Record"/>).</summary>
        BlocksRecording,
    }

    /// <summary>One read of a month file: its rows, or the failure that stopped the read.</summary>
    private readonly record struct MonthRead(List<StoredEntry>? Entries, Exception? Failure);

    private MonthRead ReadMonth(string file, string profileId)
    {
        try
        {
            return new MonthRead(ReadFile(file, profileId), null);
        }
        catch (Exception ex) when (ex is CryptographicDataException or JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new MonthRead(null, ex);
        }
    }

    private static MonthFileState Classify(MonthRead read) => read switch
    {
        { Entries: { } entries } => entries.All(HistoryDocumentReader.IsUsable) ? MonthFileState.Usable : MonthFileState.BlocksRecording,
        { Failure: HistoryReadException { Failure: HistoryReadFailure.MalformedDocument } } => MonthFileState.Unreadable,
        // Unsupported version, too many entries or an invalid row: Record leaves the file as it is.
        { Failure: HistoryReadException } => MonthFileState.BlocksRecording,
        // Damaged encryption, temporary access failure: Record sets damaged files aside, so recording is not stopped.
        _ => MonthFileState.Unreadable,
    };

    /// <summary>Applies the retention to every profile now (Settings does this when the history page opens).</summary>
    public void Prune() => WithLock(PruneCore);

    private void PruneCore()
    {
        var cutoff = Cutoff;
        if (cutoff is null)
        {
            return;
        }

        foreach (string profileId in ProfileIdsOnDisk())
        {
            PruneProfile(profileId, cutoff);
        }
    }

    private IEnumerable<HistoryEntry> ReadProfile(string profileId, DateTimeOffset? cutoff) => ReadProfile(profileId, cutoff, TryReadFile);

    private IEnumerable<HistoryEntry> ReadProfile(string profileId, DateTimeOffset? cutoff, Func<string, string, List<StoredEntry>?> read)
    {
        long limit = cutoff?.ToUnixTimeMilliseconds() ?? long.MinValue;
        foreach (string file in MonthFiles(profileId))
        {
            foreach (var entry in read(file, profileId) ?? [])
            {
                if (HistoryDocumentReader.IsUsable(entry) && entry.Time >= limit && entry.Url is { } url && TryReadKind(entry.Kind, out var kind))
                {
                    yield return new HistoryEntry(profileId, DateTimeOffset.FromUnixTimeMilliseconds(entry.Time), url, kind);
                }
            }
        }
    }

    /// <summary>12 months: deletes month files that ended before the cutoff and trims the boundary month.</summary>
    private void PruneProfile(string profileId, DateTimeOffset? cutoff)
    {
        if (cutoff is not { } expiresBefore || !IsPlainDirectory(Directory) || !IsPlainDirectory(ProfileFolder(profileId)))
        {
            return;
        }

        string cutoffMonth = MonthKey(expiresBefore);
        long limit = expiresBefore.ToUnixTimeMilliseconds();
        foreach (string file in MonthFiles(profileId))
        {
            if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            int order = string.CompareOrdinal(Path.GetFileNameWithoutExtension(file), cutoffMonth);
            // Validate expired files too. An unknown or damaged document remains available for explicit clear.
            if (order > 0 || TryReadFile(file, profileId) is not { } entries || entries.Any(e => !HistoryDocumentReader.IsUsable(e)))
            {
                continue;
            }

            var kept = entries.Where(e => e.Time >= limit).ToList();
            if (kept.Count == entries.Count && (order == 0 || kept.Count > 0))
            {
                continue;
            }

            if (kept.Count == 0)
            {
                File.Delete(file);
            }
            else
            {
                WriteFile(file, profileId, kept);
            }
        }

        RemoveFolderIfEmpty(profileId);
    }

    private void RemoveFolderIfEmpty(string profileId)
    {
        string folder = ProfileFolder(profileId);
        if (System.IO.Directory.Exists(folder) && !System.IO.Directory.EnumerateFileSystemEntries(folder).Any())
        {
            System.IO.Directory.Delete(folder);
        }
    }

    private HistorySanitizeReport SanitizeAll()
    {
        int processed = 0, skipped = 0;
        foreach (string profileId in ProfileIdsOnDisk())
        {
            foreach (string file in MonthFiles(profileId))
            {
                var entries = TryReadFile(file, profileId);
                if (entries is null || entries.Any(e => e is null || !HistoryDocumentReader.HasTimestamp(e)
                    || (e.Kind is not null && !HistoryDocumentReader.IsUsable(e))))
                {
                    skipped++;
                    continue;
                }

                // Explicit sanitization retains its existing behavior of dropping unusable full links.
                var kept = new List<StoredEntry>(entries.Count);
                bool changed = false;
                foreach (var entry in entries)
                {
                    if (entry.Kind is not null)
                    {
                        kept.Add(entry);
                    }
                    else if (entry.Url is { } url && HistoryUrlSanitizer.TryPrepare(url, removeSensitiveData: true, out var record))
                    {
                        changed |= record.Kind != HistoryEntryKind.Full || !string.Equals(record.Value, url, StringComparison.Ordinal);
                        kept.Add(ToStored(entry.Time, record));
                    }
                    else
                    {
                        changed = true;
                    }
                }

                if (!changed)
                {
                    processed++;
                    continue;
                }

                try
                {
                    if (kept.Count == 0)
                    {
                        FileRetry.Run(() => File.Delete(file));
                    }
                    else
                    {
                        WriteFile(file, profileId, kept);
                    }

                    processed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped++;
                }
            }

            // Set-aside and temporary copies are never rewritten, so they may still hold full links.
            skipped += OwnedFiles(profileId).Count(file => !IsMonthKey(Path.GetFileNameWithoutExtension(file)));
            RemoveFolderIfEmpty(profileId);
        }

        return new HistorySanitizeReport(processed, skipped);
    }

    private static bool NeedsSanitizing(string? url) =>
        url is not null
        && (!HistoryUrlSanitizer.TryPrepare(url, removeSensitiveData: true, out var record)
            || record.Kind != HistoryEntryKind.Full
            || !string.Equals(record.Value, url, StringComparison.Ordinal));

    private static StoredEntry ToStored(long time, HistoryRecord record) => new()
    {
        Time = time,
        Url = record.Value,
        Kind = record.Kind switch
        {
            HistoryEntryKind.Sanitized => SanitizedKind,
            HistoryEntryKind.SafeLinkMetadata => MetadataKind,
            _ => null,
        },
    };

    /// <summary>No kind is a full link (all entries written before the option); an unknown kind is not shown.</summary>
    private static bool TryReadKind(string? code, out HistoryEntryKind kind)
    {
        switch (code)
        {
            case null:
                kind = HistoryEntryKind.Full;
                return true;
            case SanitizedKind:
                kind = HistoryEntryKind.Sanitized;
                return true;
            case MetadataKind:
                kind = HistoryEntryKind.SafeLinkMetadata;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    private IEnumerable<string> ProfileIdsOnDisk()
    {
        try
        {
            if (!File.GetAttributes(Directory).HasFlag(FileAttributes.Directory))
            {
                throw new IOException("The history path is not a directory.");
            }

            return System.IO.Directory.EnumerateDirectories(Directory)
                .Select(Path.GetFileName)
                .Where(ProfileIds.IsKnownFormat)
                .Select(name => name!)
                .ToArray();
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
        {
            return [];
        }
    }

    private IEnumerable<string> MonthFiles(string profileId)
    {
        string folder = ProfileFolder(profileId);
        if (!System.IO.Directory.Exists(folder))
        {
            return [];
        }

        return System.IO.Directory.EnumerateFiles(folder, "*" + Extension)
            .Where(f => IsMonthKey(Path.GetFileNameWithoutExtension(f)))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private string ProfileFolder(string profileId) => Path.Combine(Directory, profileId);

    private static bool IsPlainDirectory(string path)
    {
        try
        {
            return (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory;
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
        {
            return false;
        }
    }

    private static string MonthKey(DateTimeOffset moment) => moment.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static bool IsMonthKey(string name) =>
        DateTime.TryParseExact(name, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private List<StoredEntry>? TryReadFile(string file, string profileId) => ReadMonth(file, profileId).Entries;

    /// <summary>Preserves the original bytes on recovery. Unsupported or oversized files stay in place.</summary>
    private (List<StoredEntry> Entries, bool Replace) ReadFileForRecord(string file, string profileId)
    {
        try
        {
            return (ReadFile(file, profileId), true);
        }
        catch (FileNotFoundException)
        {
            return ([], false);
        }
        catch (Exception ex) when (ex is CryptographicDataException or HistoryReadException { Failure: HistoryReadFailure.MalformedDocument })
        {
            File.Move(file, file + ".unreadable-" + time.GetUtcNow().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
            return ([], false);
        }
    }

    private List<StoredEntry> ReadFile(string file, string profileId)
    {
        byte[] ciphertext;
        using (var input = FileRetry.Run(() => File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read)))
        {
            ciphertext = HistoryDocumentReader.ReadCiphertext(input);
        }

        byte[] plaintext = protector.Unprotect(ciphertext);
        try
        {
            return HistoryDocumentReader.Parse(plaintext, FormatVersion, profileId);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private void WriteFile(string file, string profileId, List<StoredEntry> entries, bool replace = true)
    {
        var document = new HistoryDocument { Version = FormatVersion, Profile = profileId, Entries = entries };
        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(document, HistoryJsonContext.Default.HistoryDocument);
        byte[] encrypted;
        try
        {
            encrypted = protector.Protect(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }

        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, encrypted);
            FileRetry.Run(() => File.Move(temporary, file, overwrite: replace));
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private void WithLock(Action action)
    {
        using var writeLock = NamedLock.Acquire(LockScope, Directory, LockTimeout);
        action();
    }
}
internal sealed class HistoryDocument
{
    [JsonPropertyName("v")]
    public int Version { get; set; }

    [JsonPropertyName("profile")]
    public string? Profile { get; set; }

    [JsonPropertyName("entries")]
    public List<StoredEntry>? Entries { get; set; }
}

internal sealed class StoredEntry
{
    private long time;

    [JsonIgnore]
    public bool HasTime { get; private set; }

    [JsonPropertyName("t")]
    public long Time
    {
        get => time;
        set
        {
            time = value;
            HasTime = true;
        }
    }

    [JsonPropertyName("u")]
    public string? Url { get; set; }

    /// <summary>Absent for a full link (the only kind before "Remove sensitive URL data"); "s" sanitized; "m" Safe Links metadata.</summary>
    [JsonPropertyName("k")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; set; }
}

[JsonSerializable(typeof(HistoryDocument))]
internal sealed partial class HistoryJsonContext : JsonSerializerContext;
