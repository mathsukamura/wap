using Google.Protobuf;
using Wap.Core;
using Wap.Crypto;
using Wap.Proto;
using Wap.Signal;
using Wap.Types;
using Wap.WABinary;

namespace Wap.Socket;

public class MessageSendLayer
{
    private readonly WapSocket _socket;
    private readonly SignalRepository _signal;
    private readonly SocketConfig _config;

    public MessageSendLayer(WapSocket socket, SignalRepository signal, SocketConfig config)
    {
        _socket = socket;
        _signal = signal;
        _config = config;
    }

    public async Task<MessageInfo> SendTextMessage(Jid to, string text, MessageOptions? options = null)
    {
        var message = new Message { Conversation = text };
        return await SendMessage(to, message, options);
    }

    public async Task<MessageInfo> SendExtendedText(Jid to, string text, string? title = null, string? description = null, MessageOptions? options = null)
    {
        var message = new Message
        {
            ExtendedTextMessage = new ExtendedTextMessage
            {
                Text = text,
                Title = title ?? "",
                Description = description ?? ""
            }
        };
        return await SendMessage(to, message, options);
    }

    public async Task<MessageInfo> SendReaction(Jid to, string messageId, string emoji, MessageOptions? options = null)
    {
        var message = new Message
        {
            ReactionMessage = new ReactionMessage
            {
                Key = new Proto.MessageKey
                {
                    RemoteJid = to.ToString(),
                    Id = messageId,
                    FromMe = false
                },
                Text = emoji,
                SenderTimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            }
        };
        return await SendMessage(to, message, options);
    }

    public async Task<MessageInfo> SendContactMessage(Jid to, string displayName, string vcard, MessageOptions? options = null)
    {
        var message = new Message
        {
            ContactMessage = new ContactMessage
            {
                DisplayName = displayName,
                Vcard = vcard
            }
        };
        return await SendMessage(to, message, options);
    }

    public async Task<MessageInfo> SendLocationMessage(Jid to, double lat, double lng, string? name = null, string? address = null, MessageOptions? options = null)
    {
        var message = new Message
        {
            LocationMessage = new LocationMessage
            {
                DegreesLatitude = lat,
                DegreesLongitude = lng,
                Name = name ?? "",
                Address = address ?? ""
            }
        };
        return await SendMessage(to, message, options);
    }

    public async Task<MessageInfo> SendMessage(Jid to, Message message, MessageOptions? options = null)
    {
        var msgId = GenerateMessageId();
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        if (options?.QuotedMessage != null)
            ApplyQuotedContext(message, options.QuotedMessage);

        var encodedMessage = message.ToByteArray();
        var encryptedNode = await EncryptForRecipient(to, encodedMessage);

        var messageNode = BuildMessageNode(to, msgId, encryptedNode);
        var result = await _socket.SendQueryAsync(messageNode);

        return new MessageInfo
        {
            Key = new Types.MessageKey(to, true, msgId),
            Participant = null,
            Timestamp = DateTimeOffset.FromUnixTimeSeconds(timestamp),
            Status = MessageStatus.Pending
        };
    }

    private async Task<BinaryNode> EncryptForRecipient(Jid to, byte[] plaintext)
    {
        if (to.IsGroup)
            return await EncryptForGroup(to, plaintext);

        return await EncryptForUser(to, plaintext);
    }

    private async Task<BinaryNode> EncryptForUser(Jid to, byte[] plaintext)
    {
        var encrypted = await _signal.EncryptMessage(to, plaintext);
        var isPreKey = encrypted[0] >> 4 == 3;

        return new BinaryNode
        {
            Tag = Tags.Enc,
            Attrs = new Dictionary<string, string>
            {
                [Global.V] = "2",
                [Global.Type] = isPreKey ? "pkmsg" : "msg"
            },
            Content = new BinaryNodeBytes(encrypted)
        };
    }

    private async Task<BinaryNode> EncryptForGroup(Jid groupJid, byte[] plaintext)
    {
        var encrypted = await _signal.EncryptGroupMessage(groupJid.ToString(), plaintext);

        return new BinaryNode
        {
            Tag = Tags.Enc,
            Attrs = new Dictionary<string, string>
            {
                [Global.V] = "2",
                [Global.Type] = "skmsg"
            },
            Content = new BinaryNodeBytes(encrypted)
        };
    }

    private static BinaryNode BuildMessageNode(Jid to, string msgId, BinaryNode encryptedNode)
    {
        return new BinaryNode
        {
            Tag = Tags.Message,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = msgId,
                [Global.To] = to.ToString(),
                [Global.Type] = "text"
            },
            Content = new BinaryNodeList([encryptedNode])
        };
    }

    private static void ApplyQuotedContext(Message message, QuotedInfo quoted)
    {
        var contextInfo = new ContextInfo
        {
            StanzaId = quoted.MessageId,
            Participant = quoted.Participant?.ToString() ?? "",
            QuotedMessage = quoted.Message
        };

        if (message.Conversation != null && message.Conversation.Length > 0)
        {
            var text = message.Conversation;
            message.Conversation = "";
            message.ExtendedTextMessage = new ExtendedTextMessage
            {
                Text = text,
                ContextInfo = contextInfo
            };
        }
        else if (message.ExtendedTextMessage != null)
        {
            message.ExtendedTextMessage.ContextInfo = contextInfo;
        }
        else if (message.ImageMessage != null)
        {
            message.ImageMessage.ContextInfo = contextInfo;
        }
        else if (message.VideoMessage != null)
        {
            message.VideoMessage.ContextInfo = contextInfo;
        }
        else if (message.DocumentMessage != null)
        {
            message.DocumentMessage.ContextInfo = contextInfo;
        }
        else if (message.AudioMessage != null)
        {
            message.AudioMessage.ContextInfo = contextInfo;
        }
    }

    private static string GenerateMessageId() =>
        $"WAP{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():X}{Random.Shared.Next():X}";
}

public class MessageOptions
{
    public QuotedInfo? QuotedMessage { get; set; }
    public uint? EphemeralExpiration { get; set; }
}

public class QuotedInfo
{
    public required string MessageId { get; set; }
    public Jid? Participant { get; set; }
    public Message? Message { get; set; }
}
