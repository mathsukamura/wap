namespace Wap.Sync;

public enum AppStateCollection
{
    Critical_block,
    Critical_unblock_low,
    Regular_high,
    Regular_low,
    Regular
}

public class AppStateMutation
{
    public required MutationOperation Operation { get; set; }
    public required string Index { get; set; }
    public required byte[] Value { get; set; }
}

public enum MutationOperation
{
    Set = 0,
    Remove = 1
}

public class AppStatePatch
{
    public required ulong Version { get; set; }
    public required List<AppStateMutation> Mutations { get; set; }
    public byte[]? SnapshotMac { get; set; }
    public byte[]? PatchMac { get; set; }
    public byte[]? KeyId { get; set; }
}

public class AppStateSnapshot
{
    public required ulong Version { get; set; }
    public required Dictionary<string, byte[]> Records { get; set; }
    public byte[]? Mac { get; set; }
}

public class SyncRecord
{
    public required string Index { get; set; }
    public required byte[] Value { get; set; }
    public MutationOperation Operation { get; set; }
    public long Timestamp { get; set; }
}

public class ChatMutation
{
    public required string Jid { get; set; }
    public ChatAction? Action { get; set; }
}

public enum ChatAction
{
    Archive,
    Unarchive,
    Pin,
    Unpin,
    Mute,
    Unmute,
    Star,
    Unstar,
    MarkRead,
    MarkUnread,
    Delete,
    Clear
}

public class ContactMutation
{
    public required string Jid { get; set; }
    public string? FullName { get; set; }
    public string? FirstName { get; set; }
}

public class PushNameMutation
{
    public required string Jid { get; set; }
    public required string PushName { get; set; }
}

public class SettingMutation
{
    public string? Key { get; set; }
    public byte[]? Value { get; set; }
}
