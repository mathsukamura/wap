namespace Wap.Types;

public enum ConnectionState
{
    Close,
    Connecting,
    Open
}

public enum DisconnectReason
{
    ConnectionClosed = 428,
    ConnectionLost = 408,
    ConnectionReplaced = 440,
    LoggedOut = 401,
    RestartRequired = 515,
    Forbidden = 403,
    MultideviceMismatch = 411,
    BadSession = 500,
    TimedOut = 408
}

public class ConnectionUpdate
{
    public ConnectionState? Connection { get; set; }
    public string? Qr { get; set; }
    public DateTimeOffset? LastDisconnect { get; set; }
    public DisconnectReason? DisconnectReason { get; set; }
    public bool? IsNewLogin { get; set; }
    public bool? ReceivedPendingNotifications { get; set; }
}

public class MessageUpsert
{
    public required Jid ChatId { get; set; }
    public required MessageInfo[] Messages { get; set; }
    public MessageUpsertType Type { get; set; }
}

public enum MessageUpsertType
{
    Append,
    Notify
}

public class MessageInfo
{
    public required MessageKey Key { get; set; }
    public required Jid? Participant { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public object? Message { get; set; }
    public MessageStatus Status { get; set; }
}

public record MessageKey(Jid RemoteJid, bool FromMe, string Id, Jid? Participant = null);

public enum MessageStatus
{
    Error = -1,
    Pending = 0,
    ServerAck = 1,
    DeliveryAck = 2,
    Read = 3,
    Played = 4
}
