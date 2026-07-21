using System.Collections.Concurrent;
using Google.Protobuf;
using Wap.Core;
using Wap.Proto;
using Wap.Signal;
using Wap.Types;

namespace Wap.Socket;

public class MessageRecvLayer
{
    private readonly WapSocket _socket;
    private readonly SignalRepository _signal;
    private readonly ConcurrentDictionary<string, int> _retryCounters = new();
    private readonly int _maxRetryCount;

    public event Action<DecryptedMessage>? OnMessageReceived;
    public event Action<string, Exception>? OnDecryptionError;
    public event Action<IdentityChangeEvent>? OnIdentityChanged;

    public MessageRecvLayer(WapSocket socket, SignalRepository signal, int maxRetryCount = 5)
    {
        _socket = socket;
        _signal = signal;
        _maxRetryCount = maxRetryCount;
        _socket.Events.On<BinaryNode>("message", HandleIncomingMessage);
    }

    private void HandleIncomingMessage(BinaryNode node)
    {
        _ = ProcessMessageAsync(node).ContinueWith(t =>
            OnDecryptionError?.Invoke("", t.Exception!.InnerException!),
            TaskContinuationOptions.OnlyOnFaulted);
    }

    private async Task ProcessMessageAsync(BinaryNode node)
    {
        var msgId = node.GetAttr(Global.Id) ?? "";
        var from = node.GetAttr(Global.From) ?? "";
        var participant = node.GetAttr(Global.Participant);
        var type = node.GetAttr(Global.Type);

        try
        {
            var encNode = node.FindChild(Tags.Enc);
            if (encNode == null) return;

            var decrypted = await DecryptMessageNode(from, participant, encNode);
            var message = Message.Parser.ParseFrom(decrypted);

            await HandleSenderKeyDistribution(from, participant, message);

            _retryCounters.TryRemove(msgId, out _);

            var result = BuildDecryptedMessage(msgId, from, participant, type, message);
            OnMessageReceived?.Invoke(result);

            await SendMessageAck(node);
        }
        catch (Exception ex)
        {
            await HandleDecryptionFailure(node, msgId, ex);
        }
    }

    private async Task<byte[]> DecryptMessageNode(string from, string? participant, BinaryNode encNode)
    {
        var encType = encNode.GetAttr(Global.Type) ?? "";
        var ciphertext = encNode.ContentBytes
            ?? throw new InvalidOperationException("Empty enc content");

        var senderJid = Jid.Parse(participant ?? from);

        return encType switch
        {
            "pkmsg" => await _signal.DecryptMessage(senderJid, ciphertext, true),
            "msg" => await _signal.DecryptMessage(senderJid, ciphertext, false),
            "skmsg" => await DecryptGroupMessage(from, senderJid, ciphertext),
            _ => throw new InvalidOperationException($"Unknown enc type: {encType}")
        };
    }

    private async Task<byte[]> DecryptGroupMessage(string groupId, Jid senderJid, byte[] ciphertext)
    {
        var senderKeyId = $"{groupId}::{senderJid}";
        return await _signal.DecryptGroupMessage(senderKeyId, ciphertext);
    }

    private async Task HandleSenderKeyDistribution(string from, string? participant, Message message)
    {
        if (message.SenderKeyDistributionMessage == null) return;

        var skdm = message.SenderKeyDistributionMessage;
        var senderJid = Jid.Parse(participant ?? from);
        var senderKeyId = $"{skdm.GroupId}::{senderJid}";

        try
        {
            await _signal.ProcessSenderKeyDistribution(
                senderKeyId,
                skdm.AxolotlSenderKeyDistributionMessage.ToByteArray()
            );
        }
        catch (Exception ex)
        {
            OnDecryptionError?.Invoke($"skdm:{senderKeyId}", ex);
        }
    }

    private static DecryptedMessage BuildDecryptedMessage(
        string msgId, string from, string? participant, string? type, Message message)
    {
        var fromJid = Jid.Parse(from);
        var participantJid = participant != null ? Jid.Parse(participant) : null;

        return new DecryptedMessage
        {
            Id = msgId,
            From = fromJid,
            Participant = participantJid,
            Type = type ?? "text",
            Timestamp = DateTimeOffset.UtcNow,
            Message = message,
            IsGroup = fromJid.IsGroup,
            TextContent = ExtractTextContent(message)
        };
    }

    private static string? ExtractTextContent(Message message)
    {
        if (message.Conversation is { Length: > 0 })
            return message.Conversation;

        if (message.ExtendedTextMessage?.Text is { Length: > 0 })
            return message.ExtendedTextMessage.Text;

        if (message.ImageMessage?.Caption is { Length: > 0 })
            return message.ImageMessage.Caption;

        if (message.VideoMessage?.Caption is { Length: > 0 })
            return message.VideoMessage.Caption;

        if (message.DocumentMessage?.Caption is { Length: > 0 })
            return message.DocumentMessage.Caption;

        return null;
    }

    private async Task HandleDecryptionFailure(BinaryNode node, string msgId, Exception ex)
    {
        var from = node.GetAttr(Global.From) ?? "";
        var participant = node.GetAttr(Global.Participant);
        var senderJid = Jid.Parse(participant ?? from);

        if (IsIdentityChangeError(ex))
        {
            OnIdentityChanged?.Invoke(new IdentityChangeEvent
            {
                Jid = senderJid,
                Timestamp = DateTimeOffset.UtcNow
            });
        }

        OnDecryptionError?.Invoke(msgId, ex);

        var retryCount = _retryCounters.AddOrUpdate(msgId, 1, (_, c) => c + 1);

        if (retryCount > _maxRetryCount)
        {
            _retryCounters.TryRemove(msgId, out _);
            return;
        }

        await SendRetryReceipt(node, retryCount);
    }

    private static bool IsIdentityChangeError(Exception ex) =>
        ex.Message.Contains("identity", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("No session", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("pre-key", StringComparison.OrdinalIgnoreCase);

    private async Task SendRetryReceipt(BinaryNode node, int retryCount)
    {
        var receipt = new BinaryNode
        {
            Tag = Tags.Receipt,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = node.GetAttr(Global.Id) ?? "",
                [Global.To] = node.GetAttr(Global.From) ?? "",
                [Global.Type] = "retry"
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Retry,
                    Attrs = new Dictionary<string, string>
                    {
                        [Global.Count] = retryCount.ToString(),
                        [Global.V] = "1",
                        [Global.Id] = node.GetAttr(Global.Id) ?? "",
                        [Global.T] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString()
                    }
                }
            ])
        };

        var participant = node.GetAttr(Global.Participant);
        if (participant != null)
            receipt.Attrs[Global.Participant] = participant;

        await _socket.SendNodeAsync(receipt);
    }

    private async Task SendMessageAck(BinaryNode node)
    {
        var ack = new BinaryNode
        {
            Tag = Tags.Ack,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = node.GetAttr(Global.Id) ?? "",
                [Global.To] = node.GetAttr(Global.From) ?? "",
                [Global.Class] = "message"
            }
        };

        var participant = node.GetAttr(Global.Participant);
        if (participant != null)
            ack.Attrs[Global.Participant] = participant;

        await _socket.SendNodeAsync(ack);
    }
}

public class DecryptedMessage
{
    public required string Id { get; set; }
    public required Jid From { get; set; }
    public Jid? Participant { get; set; }
    public required string Type { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public required Message Message { get; set; }
    public bool IsGroup { get; set; }
    public string? TextContent { get; set; }

    public Jid Sender => Participant ?? From;
}

public class IdentityChangeEvent
{
    public required Jid Jid { get; set; }
    public DateTimeOffset Timestamp { get; set; }
}
