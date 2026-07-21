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
    private readonly HashSet<string> _skdmSentTo = new();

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

    public async Task<MessageInfo> SendReaction(Jid to, string messageId, string emoji, bool fromMe = false, MessageOptions? options = null)
    {
        var message = new Message
        {
            ReactionMessage = new ReactionMessage
            {
                Key = new Proto.MessageKey
                {
                    RemoteJid = to.ToString(),
                    Id = messageId,
                    FromMe = fromMe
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

    public async Task<MessageInfo> SendMessage(Jid to, Message message, MessageOptions? options = null, bool isMedia = false)
    {
        var msgId = GenerateMessageId();
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        if (options?.QuotedMessage != null)
            ApplyQuotedContext(message, options.QuotedMessage);

        var encodedMessage = message.ToByteArray();
        var encryptedNodes = await EncryptForRecipient(to, encodedMessage);

        var messageNode = BuildMessageNode(to, msgId, encryptedNodes, isMedia);
        await _socket.SendQueryAsync(messageNode);

        return new MessageInfo
        {
            Key = new Types.MessageKey(to, true, msgId),
            Participant = null,
            Timestamp = DateTimeOffset.FromUnixTimeSeconds(timestamp),
            Status = MessageStatus.Pending
        };
    }

    private async Task<BinaryNode[]> EncryptForRecipient(Jid to, byte[] plaintext)
    {
        if (to.IsGroup)
            return [await EncryptForGroup(to, plaintext)];

        return await EncryptForAllDevices(to, plaintext);
    }

    private async Task<BinaryNode[]> EncryptForAllDevices(Jid to, byte[] plaintext)
    {
        var devices = await FetchDeviceList(to);
        var encNodes = new List<BinaryNode>();

        foreach (var device in devices)
        {
            try
            {
                var enc = await EncryptForSingleDevice(device, plaintext);
                encNodes.Add(enc);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Failed to encrypt for device {device}: {ex.Message}");
            }
        }

        if (encNodes.Count == 0)
            throw new InvalidOperationException($"Failed to encrypt for any device of {to}");

        return encNodes.ToArray();
    }

    private async Task<BinaryNode> EncryptForSingleDevice(Jid deviceJid, byte[] plaintext)
    {
        byte[] encrypted;
        try
        {
            encrypted = await _signal.EncryptMessage(deviceJid, plaintext);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("No session"))
        {
            await FetchAndInjectSession(deviceJid);
            encrypted = await _signal.EncryptMessage(deviceJid, plaintext);
        }

        var isPreKey = encrypted[0] >> 4 == 3;

        var attrs = new Dictionary<string, string>
        {
            [Global.V] = "2",
            [Global.Type] = isPreKey ? "pkmsg" : "msg"
        };

        if (deviceJid.Device is > 0)
            attrs[Global.To] = deviceJid.ToString();

        return new BinaryNode
        {
            Tag = Tags.Enc,
            Attrs = attrs,
            Content = new BinaryNodeBytes(encrypted)
        };
    }

    private async Task<List<Jid>> FetchDeviceList(Jid to)
    {
        var usyncNode = BuildUsyncNode(to);
        var response = await _socket.SendQueryAsync(usyncNode);
        var userNode = response.FindChild("usync")?.FindChild("list")?.FindChild("user");

        var devices = new List<Jid> { to.WithoutDevice() };

        var devicesNode = userNode?.FindChild("devices")?.FindChild("device-list");
        if (devicesNode != null)
        {
            foreach (var deviceChild in devicesNode.Children)
            {
                var idStr = deviceChild.GetAttr("id");
                if (idStr != null && int.TryParse(idStr, out var deviceId) && deviceId > 0)
                    devices.Add(new Jid(to.User, to.Server, deviceId));
            }
        }

        // Inject sessions for devices that need it
        var encryptNode = userNode?.FindChild("encrypt");
        if (encryptNode != null)
            await InjectSessionFromEncryptNode(to.WithoutDevice(), userNode!);

        return devices;
    }

    private async Task FetchAndInjectSession(Jid to)
    {
        var usyncNode = BuildUsyncNode(to.WithoutDevice());
        var response = await _socket.SendQueryAsync(usyncNode);
        var userNode = response.FindChild("usync")?.FindChild("list")?.FindChild("user");
        if (userNode == null)
            throw new InvalidOperationException($"Failed to fetch pre-key bundle for {to}");

        await InjectSessionFromEncryptNode(to, userNode);
    }

    private async Task InjectSessionFromEncryptNode(Jid targetJid, BinaryNode userNode)
    {
        var encryptNode = userNode.FindChild("encrypt");
        if (encryptNode == null)
            throw new InvalidOperationException($"No encrypt data in usync response for {targetJid}");

        var identityNode = encryptNode.FindChild("identity");
        var skeyNode = encryptNode.FindChild("skey");
        var keyNode = encryptNode.FindChild("key");

        var identityKey = identityNode?.ContentBytes
            ?? throw new InvalidOperationException("Missing identity key in usync response");
        var signedPreKeyId = ParseKeyId(skeyNode?.FindChild("id")?.ContentBytes);
        var signedPreKeyValue = skeyNode?.FindChild("value")?.ContentBytes
            ?? throw new InvalidOperationException("Missing signed pre-key value");
        var signedPreKeySig = skeyNode?.FindChild("signature")?.ContentBytes
            ?? throw new InvalidOperationException("Missing signed pre-key signature");

        byte[]? preKey = null;
        int? preKeyId = null;
        if (keyNode != null)
        {
            preKeyId = ParseKeyId(keyNode.FindChild("id")?.ContentBytes);
            preKey = keyNode.FindChild("value")?.ContentBytes;
        }

        var registrationNode = userNode.FindChild("registration");
        var registrationId = registrationNode?.ContentBytes != null
            ? ParseRegistrationId(registrationNode.ContentBytes)
            : 0u;

        await _signal.InjectE2ESession(
            targetJid,
            AuthUtils.GenerateSignalPubKey(identityKey),
            AuthUtils.GenerateSignalPubKey(signedPreKeyValue),
            signedPreKeySig,
            signedPreKeyId,
            preKey != null ? AuthUtils.GenerateSignalPubKey(preKey) : null,
            preKeyId,
            registrationId
        );
    }

    private BinaryNode BuildUsyncNode(Jid to)
    {
        return new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateMessageId(),
                [Global.To] = Global.ServerWhatsapp,
                [Global.Type] = Global.TypeGet,
                [Global.Xmlns] = "usync"
            },
            Content = new BinaryNodeList([
                new BinaryNode
                {
                    Tag = "usync",
                    Attrs = new Dictionary<string, string>
                    {
                        ["sid"] = GenerateMessageId(),
                        ["mode"] = "query",
                        ["last"] = "true",
                        ["index"] = "0",
                        ["context"] = "message"
                    },
                    Content = new BinaryNodeList([
                        new BinaryNode
                        {
                            Tag = "query",
                            Content = new BinaryNodeList([
                                new BinaryNode { Tag = "devices", Attrs = new Dictionary<string, string> { [Global.Version] = "2" } },
                                new BinaryNode { Tag = "encrypt" }
                            ])
                        },
                        new BinaryNode
                        {
                            Tag = "list",
                            Content = new BinaryNodeList([
                                new BinaryNode { Tag = "user", Attrs = new Dictionary<string, string> { [Global.Jid] = to.ToString() } }
                            ])
                        }
                    ])
                }
            ])
        };
    }

    private static int ParseKeyId(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0) return 0;
        return bytes.Length switch
        {
            3 => (bytes[0] << 16) | (bytes[1] << 8) | bytes[2],
            4 => (bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3],
            _ => BitConverter.ToInt32(bytes.Reverse().ToArray())
        };
    }

    private static uint ParseRegistrationId(byte[] bytes)
    {
        if (bytes.Length == 4)
            return (uint)((bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3]);
        return 0;
    }

    private async Task<BinaryNode> EncryptForGroup(Jid groupJid, byte[] plaintext)
    {
        // Distribute sender key to participants that don't have it
        await DistributeSenderKey(groupJid);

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

    private async Task DistributeSenderKey(Jid groupJid)
    {
        var skdm = await _signal.CreateSenderKeyDistribution(groupJid.ToString());
        var participants = await FetchGroupParticipants(groupJid);

        foreach (var participant in participants)
        {
            // Skip self
            if (_config.Auth?.Me != null && participant.User == _config.Auth.Me.User)
                continue;

            var devices = await FetchDeviceList(participant);
            foreach (var device in devices)
            {
                var key = $"{groupJid}::{device}";
                if (!_skdmSentTo.Add(key)) continue;

                try
                {
                    var skdmMessage = new Message
                    {
                        SenderKeyDistributionMessage = new SenderKeyDistributionMessage
                        {
                            GroupId = groupJid.ToString(),
                            AxolotlSenderKeyDistributionMessage = ByteString.CopyFrom(skdm)
                        }
                    };

                    var encNode = await EncryptForSingleDevice(device, skdmMessage.ToByteArray());
                    var msgNode = new BinaryNode
                    {
                        Tag = Tags.Message,
                        Attrs = new Dictionary<string, string>
                        {
                            [Global.Id] = GenerateMessageId(),
                            [Global.To] = participant.WithoutDevice().ToString(),
                            [Global.Type] = "text"
                        },
                        Content = new BinaryNodeList([encNode])
                    };

                    await _socket.SendNodeAsync(msgNode);
                }
                catch (Exception ex)
                {
                    _skdmSentTo.Remove(key);
                    Console.Error.WriteLine($"Failed to send SKDM to {device}: {ex.Message}");
                }
            }
        }
    }

    private async Task<List<Jid>> FetchGroupParticipants(Jid groupJid)
    {
        var queryNode = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateMessageId(),
                [Global.To] = groupJid.ToString(),
                [Global.Type] = Global.TypeGet,
                [Global.Xmlns] = Global.XmlnsGroup
            },
            Content = new BinaryNodeList([
                new BinaryNode
                {
                    Tag = "query",
                    Attrs = new Dictionary<string, string> { [Global.Request] = "interactive" }
                }
            ])
        };

        var response = await _socket.SendQueryAsync(queryNode);
        var groupNode = response.FindChild("group") ?? response;

        return groupNode.Children
            .Where(c => c.Tag == "participant")
            .Select(c => Jid.Parse(c.GetAttr(Global.Jid) ?? ""))
            .ToList();
    }

    private static BinaryNode BuildMessageNode(Jid to, string msgId, BinaryNode[] encryptedNodes, bool isMedia = false)
    {
        return new BinaryNode
        {
            Tag = Tags.Message,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = msgId,
                [Global.To] = to.ToString(),
                [Global.Type] = isMedia ? "media" : "text"
            },
            Content = new BinaryNodeList(encryptedNodes)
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
