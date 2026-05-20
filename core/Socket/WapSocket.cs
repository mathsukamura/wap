using System.Net.WebSockets;
using Wap.Core;
using Wap.Crypto;
using Wap.Types;
using Wap.WABinary;

namespace Wap.Socket;

public class WapSocket : IAsyncDisposable
{
    private readonly SocketConfig _config;
    private readonly NoiseHandler _noise;
    private readonly BinaryEncoder _encoder;
    private readonly BinaryDecoder _decoder;
    private readonly WapEventEmitter _events;
    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private readonly Dictionary<string, TaskCompletionSource<BinaryNode>> _pendingRequests = new();
    private uint _epoch;

    public WapEventEmitter Events => _events;
    public bool IsConnected => _ws?.State == WebSocketState.Open;

    public WapSocket(SocketConfig config)
    {
        _config = config;
        _noise = new NoiseHandler();
        _encoder = new BinaryEncoder();
        _decoder = new BinaryDecoder();
        _events = new WapEventEmitter();
    }

    public async Task ConnectAsync()
    {
        _cts = new CancellationTokenSource();
        _ws = new ClientWebSocket();
        _ws.Options.SetRequestHeader("Origin", "https://web.whatsapp.com");
        _ws.Options.SetRequestHeader("User-Agent", "Mozilla/5.0");

        EmitConnectionUpdate(ConnectionState.Connecting);

        await _ws.ConnectAsync(new Uri(_config.WaWebSocketUrl), _cts.Token);
        await PerformNoiseHandshake();

        _ = Task.Run(ReceiveLoop);
        _ = Task.Run(KeepAliveLoop);
    }

    public async Task<BinaryNode> SendQueryAsync(BinaryNode node, int? timeoutMs = null)
    {
        var id = node.GetAttr(Global.Id) ?? GenerateMessageTag();
        node.Attrs[Global.Id] = id;

        var tcs = new TaskCompletionSource<BinaryNode>();
        _pendingRequests[id] = tcs;

        await SendNodeAsync(node);

        var timeout = timeoutMs ?? _config.DefaultQueryTimeoutMs;
        using var cts = new CancellationTokenSource(timeout);
        await using var reg = cts.Token.Register(() => tcs.TrySetCanceled());

        return await tcs.Task;
    }

    public async Task SendNodeAsync(BinaryNode node)
    {
        var encoded = _encoder.Encode(node);
        var encrypted = _noise.EncryptFrame(encoded);
        await SendRawAsync(encrypted);
    }

    public async Task DisconnectAsync()
    {
        _cts?.Cancel();
        if (_ws?.State == WebSocketState.Open)
            await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        _events.RemoveAll();
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _ws?.Dispose();
        _cts?.Dispose();
    }

    private async Task PerformNoiseHandshake()
    {
        _noise.Init();
        var creds = _config.Auth ?? AuthUtils.InitAuthCreds();

        var ephemeral = CryptoUtils.GenerateCurveKeyPair();
        var handshakeMsg = _noise.CreateHandshakeMessage(ephemeral.Public);
        await SendRawAsync(BuildHandshakePayload(handshakeMsg));

        var serverHello = await ReceiveRawAsync();
        _noise.ProcessHandshakeResponse(serverHello, ephemeral);

        var clientPayload = BuildClientPayload(creds);
        var clientFinish = _noise.CreateClientFinish(creds.NoiseKey, clientPayload);
        await SendRawAsync(BuildHandshakePayload(clientFinish));

        _noise.FinishInit();
        EmitConnectionUpdate(ConnectionState.Open);
    }

    private async Task ReceiveLoop()
    {
        var buffer = new byte[1024 * 256];
        try
        {
            while (_ws?.State == WebSocketState.Open && !_cts!.Token.IsCancellationRequested)
            {
                var frame = await ReceiveFullFrame(buffer);
                if (frame == null) break;

                ProcessFrame(frame);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException)
        {
            EmitDisconnect(DisconnectReason.ConnectionLost);
        }
    }

    private void ProcessFrame(byte[] frame)
    {
        try
        {
            var decrypted = _noise.DecryptFrame(frame);
            var node = _decoder.Decode(decrypted);
            HandleNode(node);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Frame error: {ex.Message}");
        }
    }

    private void HandleNode(BinaryNode node)
    {
        var id = node.GetAttr(Global.Id);
        if (id != null && _pendingRequests.Remove(id, out var tcs))
        {
            tcs.TrySetResult(node);
            return;
        }

        RouteNode(node);
    }

    private void RouteNode(BinaryNode node)
    {
        switch (node.Tag)
        {
            case Tags.Message:
                _events.Emit("message", node);
                break;
            case Tags.Receipt:
                _events.Emit("receipt", node);
                break;
            case "notification":
                HandleNotification(node);
                break;
            case "call":
                _events.Emit("call", node);
                break;
            case Tags.Ack:
                _events.Emit("ack", node);
                break;
            case "ib":
                HandleIb(node);
                break;
            case "stream:error":
                HandleStreamError(node);
                break;
            case "success":
                _events.Emit("connection.update", new ConnectionUpdate
                {
                    Connection = ConnectionState.Open,
                    IsNewLogin = false
                });
                break;
            case "failure":
                HandleFailure(node);
                break;
        }
    }

    private void HandleNotification(BinaryNode node)
    {
        var type = node.GetAttr(Global.Type);
        _events.Emit($"notification.{type}", node);
        _ = SendAck(node);
    }

    private void HandleIb(BinaryNode node)
    {
        foreach (var child in node.Children)
        {
            if (child.Tag == "offline")
                _events.Emit("connection.update", new ConnectionUpdate
                {
                    ReceivedPendingNotifications = true
                });
        }
    }

    private void HandleStreamError(BinaryNode node)
    {
        var code = node.FindChild("conflict")?.GetAttr(Global.Type);
        if (code == "replaced")
            EmitDisconnect(DisconnectReason.ConnectionReplaced);
        else
            EmitDisconnect(DisconnectReason.BadSession);
    }

    private void HandleFailure(BinaryNode node)
    {
        var reason = node.GetAttr("reason");
        if (Enum.TryParse<DisconnectReason>(reason, out var parsed))
            EmitDisconnect(parsed);
        else
            EmitDisconnect(DisconnectReason.BadSession);
    }

    private async Task SendAck(BinaryNode node)
    {
        var ack = new BinaryNode
        {
            Tag = Tags.Ack,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = node.GetAttr(Global.Id) ?? "",
                [Global.To] = node.GetAttr(Global.From) ?? "",
                [Global.Class] = node.Tag
            }
        };

        var type = node.GetAttr(Global.Type);
        if (type != null)
            ack.Attrs[Global.Type] = type;

        var participant = node.GetAttr(Global.Participant);
        if (participant != null)
            ack.Attrs[Global.Participant] = participant;

        await SendNodeAsync(ack);
    }

    private async Task KeepAliveLoop()
    {
        try
        {
            while (!_cts!.Token.IsCancellationRequested)
            {
                await Task.Delay(_config.KeepAliveIntervalMs, _cts.Token);

                if (!IsConnected) break;

                var pingNode = new BinaryNode
                {
                    Tag = Tags.Iq,
                    Attrs = new Dictionary<string, string>
                    {
                        [Global.Id] = GenerateMessageTag(),
                        [Global.To] = Global.ServerWhatsapp,
                        [Global.Type] = Global.TypeGet,
                        [Global.Xmlns] = Global.XmlnsPing
                    },
                    Content = new BinaryNodeList([new BinaryNode { Tag = Tags.Ping }])
                };

                await SendNodeAsync(pingNode);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task<byte[]?> ReceiveFullFrame(byte[] buffer)
    {
        using var ms = new MemoryStream();
        WebSocketReceiveResult result;

        do
        {
            result = await _ws!.ReceiveAsync(buffer, _cts!.Token);
            ms.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        if (result.MessageType == WebSocketMessageType.Close)
            return null;

        return ms.ToArray();
    }

    private async Task SendRawAsync(byte[] data)
    {
        if (_ws?.State != WebSocketState.Open) return;
        await _ws.SendAsync(data, WebSocketMessageType.Binary, true, _cts!.Token);
    }

    private async Task<byte[]> ReceiveRawAsync()
    {
        var buffer = new byte[1024 * 64];
        using var ms = new MemoryStream();
        WebSocketReceiveResult result;

        do
        {
            result = await _ws!.ReceiveAsync(buffer, _cts!.Token);
            ms.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        return ms.ToArray();
    }

    private static byte[] BuildHandshakePayload(byte[] data)
    {
        var length = data.Length;
        var header = new byte[4];
        header[0] = (byte)(length >> 16);
        header[1] = (byte)(length >> 8);
        header[2] = (byte)length;
        return CryptoUtils.Concat(header, data);
    }

    private static byte[] BuildClientPayload(AuthenticationCreds creds)
    {
        return CryptoUtils.Concat(
            creds.SignedIdentityKey.Public,
            creds.SignedPreKey.Public,
            creds.SignedPreKey.Signature
        );
    }

    private void EmitConnectionUpdate(ConnectionState state) =>
        _events.Emit("connection.update", new ConnectionUpdate { Connection = state });

    private void EmitDisconnect(DisconnectReason reason) =>
        _events.Emit("connection.update", new ConnectionUpdate
        {
            Connection = ConnectionState.Close,
            DisconnectReason = reason,
            LastDisconnect = DateTimeOffset.UtcNow
        });

    private string GenerateMessageTag() =>
        $"{_epoch++}.{Guid.NewGuid():N}"[..20];
}
