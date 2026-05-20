using Wap.Auth;
using Wap.Core;
using Wap.Crypto;
using Wap.Proto;
using Wap.Signal;
using Wap.Socket;
using Wap.Store;
using Wap.Sync;
using Wap.Types;

namespace Wap;

public class WapClient : IAsyncDisposable
{
    private readonly SocketConfig _config;
    private readonly WapSocket _socket;
    private readonly FileAuthState? _authState;
    private readonly SignalRepository? _signal;
    private readonly MessageSendLayer? _messageSender;
    private readonly MessageRecvLayer? _messageReceiver;
    private readonly MediaSendLayer? _mediaSender;
    private readonly QrCodeHandler _qrHandler;
    private readonly ReconnectHandler _reconnect;
    private readonly HistorySyncHandler _historySync;

    public GroupLayer Groups { get; }
    public ChatLayer Chats { get; }
    public ChannelLayer Channels { get; }
    public WapEventEmitter Events => _socket.Events;
    public bool IsConnected => _socket.IsConnected;

    private WapClient(
        SocketConfig config,
        WapSocket socket,
        FileAuthState? authState,
        SignalRepository? signal)
    {
        _config = config;
        _socket = socket;
        _authState = authState;
        _signal = signal;
        _qrHandler = new QrCodeHandler(config.Auth!, config);
        _reconnect = new ReconnectHandler(() => _socket.ConnectAsync(), config, _socket.Events);
        _historySync = new HistorySyncHandler(socket);

        Groups = new GroupLayer(socket);
        Chats = new ChatLayer(socket);
        Channels = new ChannelLayer(socket);

        if (signal != null)
        {
            _messageSender = new MessageSendLayer(socket, signal, config);
            _messageReceiver = new MessageRecvLayer(socket, signal, config.MaxMsgRetryCount);
            _mediaSender = new MediaSendLayer(_messageSender, "");
        }

        _socket.Events.On<ConnectionUpdate>("connection.update", _reconnect.HandleDisconnect);
        _historySync.RegisterHandlers();
    }

    public static async Task<WapClient> CreateAsync(SocketConfig? config = null, string? authFolder = null)
    {
        config ??= new SocketConfig();
        FileAuthState? authState = null;
        SignalRepository? signal = null;

        if (authFolder != null)
        {
            authState = new FileAuthState(authFolder);
            config.Auth = await authState.LoadCreds();
        }
        else
        {
            config.Auth ??= AuthUtils.InitAuthCreds();
        }

        if (config.Keys != null)
            signal = new SignalRepository(config.Keys);

        var socket = new WapSocket(config);
        return new WapClient(config, socket, authState, signal);
    }

    public async Task ConnectAsync()
    {
        _reconnect.Reset();
        await _socket.ConnectAsync();
    }

    public async Task DisconnectAsync() => await _socket.DisconnectAsync();

    public async Task<MessageInfo> SendTextAsync(Jid to, string text, MessageOptions? options = null) =>
        await GetMessageSender().SendTextMessage(to, text, options);

    public async Task<MessageInfo> SendReactionAsync(Jid to, string messageId, string emoji) =>
        await GetMessageSender().SendReaction(to, messageId, emoji);

    public async Task<MessageInfo> SendContactAsync(Jid to, string displayName, string vcard) =>
        await GetMessageSender().SendContactMessage(to, displayName, vcard);

    public async Task<MessageInfo> SendLocationAsync(Jid to, double lat, double lng, string? name = null) =>
        await GetMessageSender().SendLocationMessage(to, lat, lng, name);

    public async Task<MessageInfo> SendImageAsync(Jid to, byte[] data, string? caption = null, MessageOptions? options = null) =>
        await GetMediaSender().SendImage(to, data, caption, options: options);

    public async Task<MessageInfo> SendVideoAsync(Jid to, byte[] data, string? caption = null, MessageOptions? options = null) =>
        await GetMediaSender().SendVideo(to, data, caption, options: options);

    public async Task<MessageInfo> SendAudioAsync(Jid to, byte[] data, bool ptt = false, MessageOptions? options = null) =>
        await GetMediaSender().SendAudio(to, data, ptt, options: options);

    public async Task<MessageInfo> SendDocumentAsync(Jid to, byte[] data, string fileName, MessageOptions? options = null) =>
        await GetMediaSender().SendDocument(to, data, fileName, options: options);

    public async Task<MessageInfo> SendStickerAsync(Jid to, byte[] data, MessageOptions? options = null) =>
        await GetMediaSender().SendSticker(to, data, options: options);

    public async Task<byte[]> DownloadImageAsync(ImageMessage msg) =>
        await MediaSendLayer.DownloadImage(msg);

    public async Task<byte[]> DownloadVideoAsync(VideoMessage msg) =>
        await MediaSendLayer.DownloadVideo(msg);

    public async Task<byte[]> DownloadAudioAsync(AudioMessage msg) =>
        await MediaSendLayer.DownloadAudio(msg);

    public async Task<byte[]> DownloadDocumentAsync(DocumentMessage msg) =>
        await MediaSendLayer.DownloadDocument(msg);

    public async Task SendReadReceiptAsync(Jid remoteJid, string[] messageIds, Jid? participant = null)
    {
        var attrs = new Dictionary<string, string>
        {
            [Global.Id] = messageIds[0],
            [Global.To] = remoteJid.ToString(),
            [Global.Type] = "read"
        };

        if (participant != null)
            attrs[Global.Participant] = participant.ToString();

        var node = new BinaryNode
        {
            Tag = Tags.Receipt,
            Attrs = attrs
        };

        if (messageIds.Length > 1)
        {
            var keys = messageIds[1..].Select(id => new BinaryNode
            {
                Tag = Tags.Item,
                Attrs = new Dictionary<string, string> { [Global.Id] = id }
            }).ToArray();

            node.Content = new BinaryNodeList(keys);
        }

        await _socket.SendNodeAsync(node);
    }

    public async Task<BinaryNode> QueryProfilePictureAsync(Jid jid)
    {
        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.To] = jid.ToString(),
                [Global.Type] = Global.TypeGet,
                [Global.Xmlns] = Global.XmlnsProfilePicture
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Picture,
                    Attrs = new Dictionary<string, string> { [Global.Type] = "image", [Global.Query] = "url" }
                }
            ])
        };

        return await _socket.SendQueryAsync(node);
    }

    public void OnMessage(Action<DecryptedMessage> handler)
    {
        if (_messageReceiver != null)
            _messageReceiver.OnMessageReceived += handler;
    }

    public void OnConnectionUpdate(Action<ConnectionUpdate> handler) =>
        Events.On("connection.update", handler);

    public void OnReceipt(Action<BinaryNode> handler) =>
        Events.On("receipt", handler);

    public void OnDecryptionError(Action<string, Exception> handler)
    {
        if (_messageReceiver != null)
            _messageReceiver.OnDecryptionError += handler;
    }

    public void OnHistorySync(Action<HistorySyncData> handler) =>
        _historySync.OnHistorySync += handler;

    public void OnIdentityChanged(Action<IdentityChangeEvent> handler)
    {
        if (_messageReceiver != null)
            _messageReceiver.OnIdentityChanged += handler;
    }

    public static async Task<LinkPreview?> GenerateLinkPreviewAsync(string url) =>
        await LinkPreviewGenerator.GenerateAsync(url);

    public async ValueTask DisposeAsync() => await _socket.DisposeAsync();

    private MessageSendLayer GetMessageSender() =>
        _messageSender ?? throw new InvalidOperationException("Signal keys not configured");

    private MediaSendLayer GetMediaSender() =>
        _mediaSender ?? throw new InvalidOperationException("Signal keys not configured");
}
