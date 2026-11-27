using System.Text.Json;
using ChromeUrlRouter.Core.Profiles;
using ChromeUrlRouter.Core.Routing;

namespace ChromeUrlRouter.Windows.History;

internal enum HistoryReadFailure
{
    MalformedDocument,
    UnsupportedFormat,
    InvalidEntry,
    Oversized,
}

internal sealed class HistoryReadException(HistoryReadFailure failure) : IOException("The history file could not be read: " + failure + ".")
{
    public HistoryReadFailure Failure { get; } = failure;
}

internal static class HistoryDocumentReader
{
    private static readonly long Earliest = DateTimeOffset.MinValue.ToUnixTimeMilliseconds();
    private static readonly long Latest = DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();

    internal static byte[] ReadCiphertext(Stream input)
    {
        long length = input.Length;
        if (length > Array.MaxLength)
        {
            throw new HistoryReadException(HistoryReadFailure.Oversized);
        }

        var bytes = new byte[(int)length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1)
        {
            throw new IOException("The history file changed while it was being read.");
        }

        return bytes;
    }

    internal static List<StoredEntry> Parse(ReadOnlySpan<byte> plaintext, int version, string profileId)
    {
        try
        {
            var (offset, count) = CheckEnvelope(plaintext, version, profileId);
            var reader = new Utf8JsonReader(plaintext[offset..]);
            reader.Read(); // The first token is the validated entries array.
            var entries = new List<StoredEntry>(count);
            for (int index = 0; index < count; index++)
            {
                reader.Read();
                int rowStart = (int)reader.TokenStartIndex;
                reader.Skip();
                int rowEnd = (int)reader.BytesConsumed;
                try
                {
                    entries.Add(JsonSerializer.Deserialize(
                        plaintext.Slice(offset + rowStart, rowEnd - rowStart), HistoryJsonContext.Default.StoredEntry)!);
                }
                catch (JsonException)
                {
                    // Mark a well-formed JSON row of the wrong type as unusable. Keep readable siblings.
                    entries.Add(null!);
                }
            }

            return entries;
        }
        catch (JsonException)
        {
            throw new HistoryReadException(HistoryReadFailure.MalformedDocument);
        }
    }

    private static (int EntriesOffset, int EntryCount) CheckEnvelope(ReadOnlySpan<byte> plaintext, int version, string profileId)
    {
        var reader = new Utf8JsonReader(plaintext);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            throw new HistoryReadException(HistoryReadFailure.MalformedDocument);
        }

        bool sawVersion = false, sawProfile = false;
        int entriesOffset = -1, entries = 0;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            bool isVersion = reader.ValueTextEquals("v"u8);
            bool isProfile = reader.ValueTextEquals("profile"u8);
            bool isEntries = reader.ValueTextEquals("entries"u8);
            if (!reader.Read() || (isVersion && sawVersion) || (isEntries && entriesOffset >= 0) || (isProfile && sawProfile))
            {
                throw new HistoryReadException(HistoryReadFailure.MalformedDocument);
            }

            if (isVersion)
            {
                if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out int actualVersion))
                {
                    throw new HistoryReadException(HistoryReadFailure.MalformedDocument);
                }

                if (actualVersion != version)
                {
                    throw new HistoryReadException(HistoryReadFailure.UnsupportedFormat);
                }

                sawVersion = true;
            }
            else if (isEntries)
            {
                if (reader.TokenType != JsonTokenType.StartArray)
                {
                    throw new HistoryReadException(HistoryReadFailure.MalformedDocument);
                }

                entriesOffset = (int)reader.TokenStartIndex;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (++entries > HistoryStore.MaxEntriesPerMonth)
                    {
                        throw new HistoryReadException(HistoryReadFailure.Oversized);
                    }

                    reader.Skip();
                }

            }
            else if (isProfile)
            {
                if (reader.TokenType != JsonTokenType.String || !ProfileIds.IsKnownFormat(profileId) || !reader.ValueTextEquals(profileId))
                {
                    throw new HistoryReadException(HistoryReadFailure.MalformedDocument);
                }

                sawProfile = true;
            }
            else
            {
                reader.Skip();
            }
        }

        if (!sawVersion || entriesOffset < 0 || !sawProfile || reader.TokenType != JsonTokenType.EndObject || reader.Read())
        {
            throw new HistoryReadException(HistoryReadFailure.MalformedDocument);
        }

        return (entriesOffset, entries);
    }

    internal static bool HasTimestamp(StoredEntry? entry) => entry is { HasTime: true }
        && entry.Time >= Earliest && entry.Time <= Latest;

    internal static bool IsUsable(StoredEntry? entry)
    {
        if (!HasTimestamp(entry) || entry?.Url is not { Length: > 0 and <= HistoryStore.MaxUrlLength } value)
        {
            return false;
        }

        return entry.Kind switch
        {
            null => UrlPolicy.TryParse(value, out _),
            "s" => value.AsSpan().IndexOfAny('?', '#') < 0 && UrlPolicy.TryParse(value, out var link) && !SafeLinks.IsWrapper(link),
            "m" => Uri.CheckHostName(value) == UriHostNameType.Dns
                && string.Equals(value, HostNormalizer.Normalize(value), StringComparison.Ordinal),
            _ => false,
        };
    }
}
