namespace Wap.Types;

public class SocketConfig
{
    public string WaWebSocketUrl { get; set; } = "wss://web.whatsapp.com/ws/chat";
    public int ConnectTimeoutMs { get; set; } = 20_000;
    public int KeepAliveIntervalMs { get; set; } = 25_000;
    public int QrTimeoutMs { get; set; } = 60_000;
    public int DefaultQueryTimeoutMs { get; set; } = 60_000;
    public int MaxMsgRetryCount { get; set; } = 5;
    public bool PrintQrInTerminal { get; set; } = true;
    public bool MarkOnlineOnConnect { get; set; } = true;
    public LogLevel LogLevel { get; set; } = LogLevel.Info;
    public BrowserInfo Browser { get; set; } = BrowserInfo.Default;
    public string? MediaAuthToken { get; set; }
    public AuthenticationCreds? Auth { get; set; }
    public ISignalKeyStore? Keys { get; set; }
}

public class BrowserInfo
{
    public string Name { get; set; } = "Wap";
    public string Platform { get; set; } = "Chrome";
    public string Version { get; set; } = "10.0";

    public static BrowserInfo Default => new();

    public byte[][] ToProto() =>
    [
        System.Text.Encoding.UTF8.GetBytes(Name),
        System.Text.Encoding.UTF8.GetBytes(Platform),
        System.Text.Encoding.UTF8.GetBytes(Version)
    ];
}

public enum LogLevel
{
    Silent,
    Error,
    Warn,
    Info,
    Debug,
    Trace
}
