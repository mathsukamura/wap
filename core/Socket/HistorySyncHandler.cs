using Wap.Core;
using Wap.Proto;
using Wap.Types;

namespace Wap.Socket;

public class HistorySyncHandler
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly WapSocket _socket;

    public event Action<HistorySyncData>? OnHistorySync;

    public HistorySyncHandler(WapSocket socket)
    {
        _socket = socket;
    }

    public void RegisterHandlers()
    {
        _socket.Events.On<BinaryNode>("notification.w:gp2", HandleGroupNotification);
        _socket.Events.On<BinaryNode>("notification.encrypt", HandleEncryptNotification);
    }

    public async Task ProcessHistorySyncNotification(HistorySyncNotification notification)
    {
        if (notification.DirectPath == null || notification.DirectPath.Length == 0) return;

        var encrypted = await DownloadHistoryBlob(notification.DirectPath);
        if (encrypted == null) return;

        var decrypted = MediaHandler.DecryptMedia(
            encrypted,
            notification.MediaKey.ToByteArray(),
            MediaType.Document
        );

        var data = new HistorySyncData
        {
            SyncType = MapSyncType(notification.SyncType),
            ChunkOrder = (int)notification.ChunkOrder,
            Progress = (int)notification.Progress,
            Data = decrypted
        };

        OnHistorySync?.Invoke(data);
    }

    public async Task RequestOnDemandSync(string chatJid, string? oldestMsgId = null, int count = 50)
    {
        var requestNode = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerWhatsapp,
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsHistory
            },
            Content = new BinaryNodeList(
            [
                BuildOnDemandRequestNode(chatJid, oldestMsgId, count)
            ])
        };

        await _socket.SendQueryAsync(requestNode);
    }

    private static BinaryNode BuildOnDemandRequestNode(string chatJid, string? oldestMsgId, int count)
    {
        var attrs = new Dictionary<string, string>
        {
            [Global.Jid] = chatJid,
            [Global.Count] = count.ToString()
        };

        if (oldestMsgId != null)
            attrs[Global.OldestMsgId] = oldestMsgId;

        return new BinaryNode
        {
            Tag = Tags.Request,
            Attrs = attrs
        };
    }

    private void HandleGroupNotification(BinaryNode node)
    {
        var action = DetermineGroupAction(node);
        if (action == null) return;

        _socket.Events.Emit("group.update", new GroupUpdate
        {
            GroupJid = node.GetAttr(Global.From) ?? "",
            Action = action
        });
    }

    private void HandleEncryptNotification(BinaryNode node)
    {
        var countNode = node.FindChild("count");
        if (countNode == null) return;

        var count = countNode.GetAttr(Global.Value);
        _socket.Events.Emit("prekey.count", int.TryParse(count, out var c) ? c : 0);
    }

    private static string? DetermineGroupAction(BinaryNode node)
    {
        foreach (var child in node.Children)
        {
            if (child.Tag is Tags.Add or Tags.Remove or Tags.Promote or Tags.Demote
                or Tags.Subject or Tags.Description or Tags.Locked or Tags.Unlocked
                or Tags.Announcement or Tags.NotAnnouncement)
                return child.Tag;
        }
        return null;
    }

    private static async Task<byte[]?> DownloadHistoryBlob(string directPath)
    {
        try
        {
            var url = $"https://mmg.whatsapp.net{directPath}";
            return await Http.GetByteArrayAsync(url);
        }
        catch
        {
            return null;
        }
    }

    private static HistorySyncType MapSyncType(HistorySyncNotification.Types.SyncType type) =>
        type switch
        {
            HistorySyncNotification.Types.SyncType.InitialBootstrap => HistorySyncType.InitialBootstrap,
            HistorySyncNotification.Types.SyncType.Full => HistorySyncType.Full,
            HistorySyncNotification.Types.SyncType.Recent => HistorySyncType.Recent,
            HistorySyncNotification.Types.SyncType.PushName => HistorySyncType.PushName,
            _ => HistorySyncType.InitialBootstrap
        };

    private static string GenerateId() =>
        $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():X}"[..12];
}

public class HistorySyncData
{
    public HistorySyncType SyncType { get; set; }
    public int ChunkOrder { get; set; }
    public int Progress { get; set; }
    public byte[] Data { get; set; } = null!;
}

public enum HistorySyncType
{
    InitialBootstrap,
    Full,
    Recent,
    PushName,
    NonBlockingData,
    OnDemand
}

public class GroupUpdate
{
    public string GroupJid { get; set; } = "";
    public string? Action { get; set; }
}
