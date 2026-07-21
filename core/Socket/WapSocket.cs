using System.Collections.Concurrent;
using System.Net.WebSockets;
using Google.Protobuf;
using Wap.Core;
using Wap.Crypto;
using Wap.Proto;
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
    private readonly ConcurrentDictionary<string, TaskCompletionSource<BinaryNode>> _pendingRequests = new();
    private int _epoch;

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

        _ = Task.Run(async () =>
        {
            try { await ReceiveLoop(); }
            catch (Exception ex) { OnBackgroundError(ex); }
        });
        _ = Task.Run(async () =>
        {
            try { await KeepAliveLoop(); }
            catch (Exception ex) { OnBackgroundError(ex); }
        });
    }

    public async Task<BinaryNode> SendQueryAsync(BinaryNode node, int? timeoutMs = null)
    {
        var id = node.GetAttr(Global.Id) ?? GenerateMessageTag();
        node.Attrs[Global.Id] = id;

        var tcs = new TaskCompletionSource<BinaryNode>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRequests[id] = tcs;

        await SendNodeAsync(node);

        var timeout = timeoutMs ?? _config.DefaultQueryTimeoutMs;
        using var cts = new CancellationTokenSource(timeout);
        await using var reg = cts.Token.Register(() =>
        {
            tcs.TrySetCanceled();
            _pendingRequests.TryRemove(id, out _);
        });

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

        foreach (var kvp in _pendingRequests)
        {
            if (_pendingRequests.TryRemove(kvp.Key, out var tcs))
                tcs.TrySetCanceled();
        }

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

        // Step 1: Send ClientHello with ephemeral key
        var ephemeral = CryptoUtils.GenerateCurveKeyPair();
        var ephemeralPublic = _noise.CreateHandshakeMessage(ephemeral.Public);

        var clientHello = new HandshakeMessage
        {
            ClientHello = new ClientHello { Ephemeral = ByteString.CopyFrom(ephemeralPublic) }
        };
        await SendRawAsync(BuildHandshakePayload(clientHello.ToByteArray()));

        // Step 2: Receive and process ServerHello
        var serverFrame = await ReceiveRawAsync();
        var serverHandshake = HandshakeMessage.Parser.ParseFrom(serverFrame);
        var sh = serverHandshake.ServerHello;

        var serverHelloBytes = CryptoUtils.Concat(
            sh.Ephemeral.ToByteArray(),
            sh.Static.ToByteArray(),
            sh.Payload.ToByteArray()
        );
        _noise.ProcessHandshakeResponse(serverHelloBytes, ephemeral);

        // Step 3: Send ClientFinish with client payload
        var clientPayload = BuildClientPayload(creds);
        var clientFinishBytes = _noise.CreateClientFinish(creds.NoiseKey, clientPayload);

        var clientFinish = new HandshakeMessage
        {
            ClientFinish = new ClientFinish
            {
                Static = ByteString.CopyFrom(clientFinishBytes[..48]),
                Payload = ByteString.CopyFrom(clientFinishBytes[48..])
            }
        };
        await SendRawAsync(BuildHandshakePayload(clientFinish.ToByteArray()));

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
        if (id != null && _pendingRequests.TryRemove(id, out var tcs))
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
                HandleSuccess(node);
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
        _ = SendAck(node).ContinueWith(t =>
            OnBackgroundError(t.Exception!.InnerException!),
            TaskContinuationOptions.OnlyOnFaulted);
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

    private void HandleSuccess(BinaryNode node)
    {
        var isNewLogin = _config.Auth?.Registered != true;

        if (_config.Auth != null)
        {
            _config.Auth.Registered = true;

            var platform = node.GetAttr("platform");
            var pushName = node.GetAttr("push_name");
            var lid = node.GetAttr("lid");

            var deviceIdentity = node.FindChild("device-identity");
            if (deviceIdentity?.ContentBytes is { Length: > 0 } identityBytes)
            {
                try
                {
                    var advIdentity = ADVSignedDeviceIdentity.Parser.ParseFrom(identityBytes);
                    _config.Auth.Account = new AccountInfo
                    {
                        Details = advIdentity.Details.ToByteArray(),
                        AccountSignatureKey = advIdentity.AccountSignatureKey.ToByteArray(),
                        AccountSignature = advIdentity.AccountSignature.ToByteArray(),
                        DeviceSignature = advIdentity.DeviceSignature.ToByteArray()
                    };
                }
                catch { /* ignore parse errors for now */ }
            }
        }

        _events.Emit("connection.update", new ConnectionUpdate
        {
            Connection = ConnectionState.Open,
            IsNewLogin = isNewLogin
        });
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
        var spk = creds.SignedPreKey;

        var payload = new ClientPayload
        {
            ConnectType = ClientPayload.Types.ConnectType.WifiUnknown,
            ConnectReason = ClientPayload.Types.ConnectReason.UserActivated,
            Passive = creds.Registered,
            UserAgent = new UserAgent
            {
                Platform = UserAgent.Types.Platform.Web,
                AppVersion = new AppVersion { Primary = 2, Secondary = 2409, Tertiary = 2 },
                Mcc = "000",
                Mnc = "000",
                OsVersion = "0.1",
                Manufacturer = "",
                Device = "Desktop",
                OsBuildNumber = "0.1"
            },
            WebInfo = new WebInfo
            {
                WebSubPlatform = WebInfo.Types.WebSubPlatform.WebBrowser
            },
            Device = 0,
            DevicePairingData = new DevicePairingRegistrationData
            {
                ERegid = ByteString.CopyFrom(EncodeUint32BE(creds.RegistrationId)),
                EKeytype = ByteString.CopyFrom([5]),
                EIdent = ByteString.CopyFrom(creds.SignedIdentityKey.Public),
                ESkeyId = ByteString.CopyFrom(EncodeUint24BE(spk.KeyId)),
                ESkeyVal = ByteString.CopyFrom(spk.Public),
                ESkeySig = ByteString.CopyFrom(spk.Signature)
            }
        };

        if (creds.Me != null)
            payload.Username = ulong.Parse(creds.Me.User);

        return payload.ToByteArray();
    }

    private static byte[] EncodeUint32BE(uint value)
    {
        var bytes = new byte[4];
        bytes[0] = (byte)(value >> 24);
        bytes[1] = (byte)(value >> 16);
        bytes[2] = (byte)(value >> 8);
        bytes[3] = (byte)value;
        return bytes;
    }

    private static byte[] EncodeUint24BE(int value)
    {
        var bytes = new byte[3];
        bytes[0] = (byte)(value >> 16);
        bytes[1] = (byte)(value >> 8);
        bytes[2] = (byte)value;
        return bytes;
    }

    private void OnBackgroundError(Exception ex)
    {
        Console.Error.WriteLine($"Background task error: {ex}");
        EmitDisconnect(DisconnectReason.ConnectionLost);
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
        $"{Interlocked.Increment(ref _epoch)}.{Guid.NewGuid():N}"[..20];
}
