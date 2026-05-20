using Wap.Core;
using Wap.Types;

namespace Wap.Socket;

public class ChatLayer
{
    private readonly WapSocket _socket;

    public ChatLayer(WapSocket socket)
    {
        _socket = socket;
    }

    public async Task SendPresenceUpdate(PresenceType presence)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Presence,
            Attrs = new Dictionary<string, string>
            {
                [Global.Type] = presence.ToProtocolString()
            }
        };
        await _socket.SendNodeAsync(node);
    }

    public async Task SendPresenceSubscribe(Jid jid)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Presence,
            Attrs = new Dictionary<string, string>
            {
                [Global.To] = jid.ToString(),
                [Global.Type] = "subscribe"
            }
        };
        await _socket.SendNodeAsync(node);
    }

    public async Task SendTyping(Jid to, bool isComposing = true)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Chatstate,
            Attrs = new Dictionary<string, string>
            {
                [Global.To] = to.ToString()
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode { Tag = isComposing ? Tags.Composing : Tags.Paused }
            ])
        };
        await _socket.SendNodeAsync(node);
    }

    public async Task SendRecordingPresence(Jid to, bool isRecording = true)
    {
        var attrs = new Dictionary<string, string>
        {
            [Global.To] = to.ToString()
        };

        var childTag = isRecording ? Tags.Composing : Tags.Paused;
        var childAttrs = isRecording
            ? new Dictionary<string, string> { [Global.Media] = "audio" }
            : new Dictionary<string, string>();

        var node = new BinaryNode
        {
            Tag = Tags.Chatstate,
            Attrs = attrs,
            Content = new BinaryNodeList(
            [
                new BinaryNode { Tag = childTag, Attrs = childAttrs }
            ])
        };

        await _socket.SendNodeAsync(node);
    }

    public async Task ArchiveChat(Jid jid, bool archive = true)
    {
        await ModifyChatAction(jid, archive ? "archive" : "unarchive");
    }

    public async Task PinChat(Jid jid, bool pin = true)
    {
        await ModifyChatAction(jid, pin ? "pin" : "unpin");
    }

    public async Task MuteChat(Jid jid, long? muteEndTimestamp = null)
    {
        var attrs = new Dictionary<string, string>
        {
            [Global.Jid] = jid.ToString()
        };

        if (muteEndTimestamp.HasValue)
            attrs[Global.Mute] = muteEndTimestamp.Value.ToString();
        else
            attrs[Global.Mute] = "0";

        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerWhatsapp,
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsMute
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode { Tag = Tags.Mute, Attrs = attrs }
            ])
        };

        await _socket.SendQueryAsync(node);
    }

    public async Task StarMessage(Jid chatJid, string messageId, bool fromMe, bool star = true)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = chatJid.ToString(),
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsStars
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = star ? "star" : "unstar",
                    Content = new BinaryNodeList(
                    [
                        new BinaryNode
                        {
                            Tag = Tags.Message,
                            Attrs = new Dictionary<string, string>
                            {
                                [Global.Id] = messageId,
                                [Global.FromMe] = fromMe.ToString().ToLower()
                            }
                        }
                    ])
                }
            ])
        };

        await _socket.SendQueryAsync(node);
    }

    public async Task DeleteChat(Jid jid, string? lastMessageId = null)
    {
        var children = new List<BinaryNode>
        {
            new()
            {
                Tag = Tags.Chat,
                Attrs = new Dictionary<string, string>
                {
                    [Global.Jid] = jid.ToString(),
                    [Global.Action] = "delete"
                }
            }
        };

        if (lastMessageId != null)
        {
            children[0].Attrs[Global.LastMsgId] = lastMessageId;
        }

        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerWhatsapp,
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsChat
            },
            Content = new BinaryNodeList(children.ToArray())
        };

        await _socket.SendQueryAsync(node);
    }

    public async Task ClearChat(Jid jid, string? lastMessageId = null)
    {
        var chatAttrs = new Dictionary<string, string>
        {
            [Global.Jid] = jid.ToString(),
            [Global.Action] = "clear"
        };

        if (lastMessageId != null)
            chatAttrs[Global.LastMsgId] = lastMessageId;

        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerWhatsapp,
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsChat
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode { Tag = Tags.Chat, Attrs = chatAttrs }
            ])
        };

        await _socket.SendQueryAsync(node);
    }

    public async Task<ProfileStatus?> GetStatusAsync(Jid jid)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = "s.whatsapp.net",
                [Global.Type] = Global.TypeGet,
                [Global.Xmlns] = Global.XmlnsStatus
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Status,
                    Content = new BinaryNodeList(
                    [
                        new BinaryNode
                        {
                            Tag = Tags.User,
                            Attrs = new Dictionary<string, string> { [Global.Jid] = jid.ToString() }
                        }
                    ])
                }
            ])
        };

        var result = await _socket.SendQueryAsync(node);
        var statusNode = result.FindChild(Tags.Status)?.FindChild(Tags.User);
        if (statusNode == null) return null;

        return new ProfileStatus
        {
            Status = statusNode.ContentBytes != null
                ? System.Text.Encoding.UTF8.GetString(statusNode.ContentBytes)
                : null,
            SetAt = ParseTimestamp(statusNode.GetAttr(Global.T))
        };
    }

    public async Task UpdateProfileStatusAsync(string status)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = "s.whatsapp.net",
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsStatus
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Status,
                    Content = new BinaryNodeString(status)
                }
            ])
        };

        await _socket.SendQueryAsync(node);
    }

    public async Task UpdateProfileNameAsync(string name)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Presence,
            Attrs = new Dictionary<string, string>
            {
                [Global.Name] = name
            }
        };
        await _socket.SendNodeAsync(node);
    }

    public async Task BlockUserAsync(Jid jid)
    {
        await ModifyBlockList(jid, "add");
    }

    public async Task UnblockUserAsync(Jid jid)
    {
        await ModifyBlockList(jid, "remove");
    }

    public async Task<Jid[]> GetBlockListAsync()
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerWhatsapp,
                [Global.Type] = Global.TypeGet,
                [Global.Xmlns] = Global.XmlnsBlocklist
            }
        };

        var result = await _socket.SendQueryAsync(node);
        return result.FindChild(Tags.List)?.FindChildren(Tags.Item)
            .Select(i => Jid.Parse(i.GetAttr(Global.Jid) ?? ""))
            .ToArray() ?? [];
    }

    private async Task ModifyBlockList(Jid jid, string action)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerWhatsapp,
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsBlocklist
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Item,
                    Attrs = new Dictionary<string, string>
                    {
                        [Global.Jid] = jid.ToString(),
                        [Global.Action] = action
                    }
                }
            ])
        };

        await _socket.SendQueryAsync(node);
    }

    private async Task ModifyChatAction(Jid jid, string action)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.To] = Global.ServerWhatsapp,
                [Global.Type] = Global.TypeSet,
                [Global.Xmlns] = Global.XmlnsChat
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = action,
                    Attrs = new Dictionary<string, string> { [Global.Jid] = jid.ToString() }
                }
            ])
        };

        await _socket.SendQueryAsync(node);
    }

    private static DateTimeOffset? ParseTimestamp(string? ts) =>
        ts != null && long.TryParse(ts, out var epoch)
            ? DateTimeOffset.FromUnixTimeSeconds(epoch)
            : null;

    private static string GenerateId() =>
        $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():X}"[..12];
}

public enum PresenceType
{
    Available,
    Unavailable
}

public static class PresenceTypeExtensions
{
    public static string ToProtocolString(this PresenceType type) =>
        type switch
        {
            PresenceType.Available => "available",
            PresenceType.Unavailable => "unavailable",
            _ => "unavailable"
        };
}

public class ProfileStatus
{
    public string? Status { get; set; }
    public DateTimeOffset? SetAt { get; set; }
}
