using System.Text;
using Wap.Core;
using Wap.Socket;
using Wap.Types;

namespace Wap.Sync;

public class AppStateSyncLayer
{
    private readonly WapSocket _socket;
    private readonly AppStateProcessor _processor;
    private readonly Func<byte[], MutationKeys?> _keyResolver;

    public event Action<string, List<SyncRecord>>? OnSyncUpdate;
    public event Action<List<ChatMutation>>? OnChatSync;
    public event Action<List<ContactMutation>>? OnContactSync;
    public event Action<List<PushNameMutation>>? OnPushNameSync;

    public AppStateSyncLayer(
        WapSocket socket,
        Func<byte[], MutationKeys?> keyResolver)
    {
        _socket = socket;
        _processor = new AppStateProcessor();
        _keyResolver = keyResolver;
    }

    public async Task RequestFullSync()
    {
        var collections = new[]
        {
            "critical_block",
            "critical_unblock_low",
            "regular_high",
            "regular_low",
            "regular"
        };

        foreach (var collection in collections)
            await RequestCollectionSync(collection);
    }

    public async Task RequestCollectionSync(string collection, ulong? fromVersion = null)
    {
        var version = fromVersion ?? _processor.GetSnapshot(collection).Version;

        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerWhatsapp,
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsAppStateSync
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Sync,
                    Content = new BinaryNodeList(
                    [
                        new BinaryNode
                        {
                            Tag = Tags.Collection,
                            Attrs = new Dictionary<string, string>
                            {
                                [Global.Name] = collection,
                                [Global.Version] = version.ToString(),
                                [Global.ReturnSnapshot] = version == 0 ? "true" : "false"
                            }
                        }
                    ])
                }
            ])
        };

        var response = await _socket.SendQueryAsync(node);
        ProcessSyncResponse(collection, response);
    }

    public async Task PushChatAction(string jid, ChatAction action)
    {
        var indexName = MapChatActionToIndex(action);
        var collection = IsRegularAction(action) ? "regular_low" : "regular";

        var mutation = new AppStateMutation
        {
            Operation = IsRemoveAction(action) ? MutationOperation.Remove : MutationOperation.Set,
            Index = Encoding.UTF8.GetString(AppStateProcessor.EncodeIndex(indexName, jid)),
            Value = BuildActionValue(action)
        };

        await PushMutation(collection, mutation);
    }

    public async Task PushContactUpsert(string jid, string fullName, string? firstName = null)
    {
        var mutation = new AppStateMutation
        {
            Operation = MutationOperation.Set,
            Index = Encoding.UTF8.GetString(AppStateProcessor.EncodeIndex("contact", jid)),
            Value = Encoding.UTF8.GetBytes(
                System.Text.Json.JsonSerializer.Serialize(new { fullName, firstName = firstName ?? "" })
            )
        };

        await PushMutation("regular", mutation);
    }

    private async Task PushMutation(string collection, AppStateMutation mutation)
    {
        var keyData = new byte[32];
        var keys = _keyResolver(keyData);
        if (keys == null) return;

        var patch = _processor.CreatePatch(collection, keys, [mutation]);
        await SendPatch(collection, patch);
    }

    private async Task SendPatch(string collection, AppStatePatch patch)
    {
        var patchNode = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerWhatsapp,
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsAppStateSync
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Sync,
                    Content = new BinaryNodeList(
                    [
                        new BinaryNode
                        {
                            Tag = Tags.Collection,
                            Attrs = new Dictionary<string, string>
                            {
                                [Global.Name] = collection,
                                [Global.Version] = patch.Version.ToString()
                            },
                            Content = new BinaryNodeList(
                            [
                                new BinaryNode
                                {
                                    Tag = Tags.Patch,
                                    Content = new BinaryNodeBytes(SerializePatch(patch))
                                }
                            ])
                        }
                    ])
                }
            ])
        };

        await _socket.SendQueryAsync(patchNode);
    }

    private void ProcessSyncResponse(string collection, BinaryNode response)
    {
        var syncNode = response.FindChild(Tags.Sync);
        if (syncNode == null) return;

        var collectionNode = syncNode.FindChild(Tags.Collection);
        if (collectionNode == null) return;

        var patches = ExtractPatches(collectionNode);
        if (patches.Count == 0) return;

        var keyData = new byte[32];
        var keys = _keyResolver(keyData);
        if (keys == null) return;

        var records = _processor.ApplyPatches(collection, keys, patches);
        OnSyncUpdate?.Invoke(collection, records);

        DispatchDecodedRecords(collection, records);
    }

    private void DispatchDecodedRecords(string collection, List<SyncRecord> records)
    {
        var chatMutations = new List<ChatMutation>();
        var contactMutations = new List<ContactMutation>();
        var pushNameMutations = new List<PushNameMutation>();

        foreach (var record in records)
        {
            var index = record.Index;

            if (index.Contains("\"contact\""))
                contactMutations.Add(AppStateProcessor.DecodeContactMutation(record));
            else if (index.Contains("\"pushName\""))
                pushNameMutations.Add(AppStateProcessor.DecodePushNameMutation(record));
            else
                chatMutations.Add(AppStateProcessor.DecodeChatMutation(record));
        }

        if (chatMutations.Count > 0) OnChatSync?.Invoke(chatMutations);
        if (contactMutations.Count > 0) OnContactSync?.Invoke(contactMutations);
        if (pushNameMutations.Count > 0) OnPushNameSync?.Invoke(pushNameMutations);
    }

    private static List<AppStatePatch> ExtractPatches(BinaryNode collectionNode)
    {
        var patches = new List<AppStatePatch>();
        foreach (var patchNode in collectionNode.FindChildren(Tags.Patch))
        {
            var data = patchNode.ContentBytes;
            if (data == null) continue;

            patches.Add(DeserializePatch(data));
        }
        return patches;
    }

    private static byte[] SerializePatch(AppStatePatch patch)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        writer.Write(patch.Version);
        writer.Write(patch.Mutations.Count);

        foreach (var m in patch.Mutations)
        {
            writer.Write((byte)m.Operation);
            writer.Write(m.Index.Length);
            writer.Write(Encoding.UTF8.GetBytes(m.Index));
            writer.Write(m.Value.Length);
            writer.Write(m.Value);
        }

        if (patch.SnapshotMac != null)
        {
            writer.Write((byte)1);
            writer.Write(patch.SnapshotMac);
        }

        if (patch.KeyId != null)
        {
            writer.Write((byte)2);
            writer.Write(patch.KeyId);
        }

        return ms.ToArray();
    }

    private static AppStatePatch DeserializePatch(byte[] data)
    {
        using var ms = new MemoryStream(data);
        using var reader = new BinaryReader(ms);

        var version = reader.ReadUInt64();
        var count = reader.ReadInt32();
        var mutations = new List<AppStateMutation>(count);

        for (var i = 0; i < count; i++)
        {
            var op = (MutationOperation)reader.ReadByte();
            var indexLen = reader.ReadInt32();
            var index = Encoding.UTF8.GetString(reader.ReadBytes(indexLen));
            var valueLen = reader.ReadInt32();
            var value = reader.ReadBytes(valueLen);

            mutations.Add(new AppStateMutation
            {
                Operation = op,
                Index = index,
                Value = value
            });
        }

        return new AppStatePatch { Version = version, Mutations = mutations };
    }

    private static string MapChatActionToIndex(ChatAction action) =>
        action switch
        {
            ChatAction.Archive or ChatAction.Unarchive => "archive",
            ChatAction.Pin or ChatAction.Unpin => "pin_v1",
            ChatAction.Mute or ChatAction.Unmute => "mute",
            ChatAction.Star or ChatAction.Unstar => "star",
            ChatAction.MarkRead or ChatAction.MarkUnread => "markRead",
            ChatAction.Delete => "deleteChat",
            ChatAction.Clear => "clearChat",
            _ => "unknown"
        };

    private static bool IsRemoveAction(ChatAction action) =>
        action is ChatAction.Unarchive or ChatAction.Unpin
            or ChatAction.Unmute or ChatAction.Unstar;

    private static bool IsRegularAction(ChatAction action) =>
        action is ChatAction.Star or ChatAction.Unstar;

    private static byte[] BuildActionValue(ChatAction action)
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return Encoding.UTF8.GetBytes(
            System.Text.Json.JsonSerializer.Serialize(new { action = action.ToString(), ts = timestamp })
        );
    }

    private static string GenerateId() =>
        $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():X}"[..12];
}
