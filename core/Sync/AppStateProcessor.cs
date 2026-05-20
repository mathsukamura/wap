using System.Text;
using System.Text.Json;
using Wap.Crypto;

namespace Wap.Sync;

public class AppStateProcessor
{
    private readonly Dictionary<string, AppStateSnapshot> _snapshots = new();
    private readonly Dictionary<string, LTHash> _ltHashes = new();

    public AppStateSnapshot GetSnapshot(string collection) =>
        _snapshots.GetValueOrDefault(collection) ?? new AppStateSnapshot
        {
            Version = 0,
            Records = new Dictionary<string, byte[]>()
        };

    public List<SyncRecord> ApplyPatches(string collection, MutationKeys keys, List<AppStatePatch> patches)
    {
        var snapshot = GetSnapshot(collection);
        var ltHash = GetOrCreateLTHash(collection);
        var decoded = new List<SyncRecord>();

        foreach (var patch in patches.OrderBy(p => p.Version))
        {
            var patchRecords = ApplySinglePatch(snapshot, ltHash, keys, patch);
            decoded.AddRange(patchRecords);
            snapshot.Version = patch.Version;
        }

        _snapshots[collection] = snapshot;
        return decoded;
    }

    public AppStatePatch CreatePatch(
        string collection, MutationKeys keys, List<AppStateMutation> mutations)
    {
        var snapshot = GetSnapshot(collection);
        var ltHash = GetOrCreateLTHash(collection);
        var newVersion = snapshot.Version + 1;

        foreach (var mutation in mutations)
            ApplyMutation(snapshot, ltHash, keys, mutation);

        snapshot.Version = newVersion;
        _snapshots[collection] = snapshot;

        return new AppStatePatch
        {
            Version = newVersion,
            Mutations = mutations,
            SnapshotMac = ltHash.Value,
            KeyId = CryptoUtils.RandomBytes(16)
        };
    }

    public static ChatMutation DecodeChatMutation(SyncRecord record)
    {
        var index = DecodeIndex(record.Index);
        return new ChatMutation
        {
            Jid = index.Length > 1 ? index[1] : "",
            Action = ParseChatAction(index.FirstOrDefault() ?? "")
        };
    }

    public static ContactMutation DecodeContactMutation(SyncRecord record)
    {
        var index = DecodeIndex(record.Index);
        var value = TryParseJson(record.Value);

        return new ContactMutation
        {
            Jid = index.Length > 1 ? index[1] : "",
            FullName = value?.GetProperty("fullName").GetString(),
            FirstName = value?.GetProperty("firstName").GetString()
        };
    }

    public static PushNameMutation DecodePushNameMutation(SyncRecord record)
    {
        var index = DecodeIndex(record.Index);
        var value = TryParseJson(record.Value);

        return new PushNameMutation
        {
            Jid = index.Length > 1 ? index[1] : "",
            PushName = value?.GetProperty("pushName").GetString() ?? ""
        };
    }

    public static byte[] EncodeIndex(params string[] parts) =>
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(parts));

    private static string[] DecodeIndex(string index)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(index) ?? [];
        }
        catch
        {
            return [index];
        }
    }

    private List<SyncRecord> ApplySinglePatch(
        AppStateSnapshot snapshot, LTHash ltHash, MutationKeys keys, AppStatePatch patch)
    {
        var records = new List<SyncRecord>();

        foreach (var mutation in patch.Mutations)
        {
            var record = DecodeMutation(keys, mutation);
            ApplyMutation(snapshot, ltHash, keys, mutation);
            records.Add(record);
        }

        return records;
    }

    private static void ApplyMutation(
        AppStateSnapshot snapshot, LTHash ltHash, MutationKeys keys, AppStateMutation mutation)
    {
        var indexMac = keys.ComputeIndexMac(Encoding.UTF8.GetBytes(mutation.Index));
        var indexKey = Convert.ToBase64String(indexMac);

        if (snapshot.Records.TryGetValue(indexKey, out var existing))
        {
            var oldHash = LTHash.ComputeHash(indexMac, existing);
            ltHash.Subtract(oldHash);
        }

        if (mutation.Operation == MutationOperation.Set)
        {
            snapshot.Records[indexKey] = mutation.Value;
            var newHash = LTHash.ComputeHash(indexMac, mutation.Value);
            ltHash.Add(newHash);
        }
        else
        {
            snapshot.Records.Remove(indexKey);
        }
    }

    private static SyncRecord DecodeMutation(MutationKeys keys, AppStateMutation mutation)
    {
        byte[] value;
        try
        {
            value = keys.DecryptValue(mutation.Value);
        }
        catch
        {
            value = mutation.Value;
        }

        return new SyncRecord
        {
            Index = mutation.Index,
            Value = value,
            Operation = mutation.Operation,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
    }

    private LTHash GetOrCreateLTHash(string collection)
    {
        if (!_ltHashes.TryGetValue(collection, out var hash))
        {
            hash = new LTHash();
            _ltHashes[collection] = hash;
        }
        return hash;
    }

    private static ChatAction? ParseChatAction(string action) =>
        action switch
        {
            "archive" => ChatAction.Archive,
            "unarchive" => ChatAction.Unarchive,
            "pin_v1" => ChatAction.Pin,
            "unpin_v1" => ChatAction.Unpin,
            "mute" => ChatAction.Mute,
            "unmute" => ChatAction.Unmute,
            "star" => ChatAction.Star,
            "unstar" => ChatAction.Unstar,
            "markRead" => ChatAction.MarkRead,
            "markUnread" => ChatAction.MarkUnread,
            "deleteChat" => ChatAction.Delete,
            "clearChat" => ChatAction.Clear,
            _ => null
        };

    private static JsonElement? TryParseJson(byte[] data)
    {
        try
        {
            var json = Encoding.UTF8.GetString(data);
            return JsonDocument.Parse(json).RootElement;
        }
        catch
        {
            return null;
        }
    }
}
