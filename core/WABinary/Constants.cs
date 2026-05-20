namespace Wap.WABinary;

public static class Constants
{
    public static readonly string[] SingleByteTokens =
    [
        "", "", "", "200", "400", "404", "500", "501", "502",
        "action", "add", "after", "archive", "available", "battery",
        "before", "body", "broadcast", "chat", "chatstate", "clean",
        "code", "composing", "confirm", "contacts", "count", "create",
        "debug", "delete", "demote", "duplicate", "encoding", "encrypt",
        "error", "event", "expected", "expire", "expired", "fail",
        "failure", "false", "favorites", "feature", "features", "first",
        "from", "g.us", "gallery", "get", "group", "groups_v2",
        "hash", "id", "identity", "image", "in", "inactive",
        "index", "intent", "invite", "item", "jid", "join",
        "keep", "key", "kind", "last", "leave", "limit",
        "linked", "list", "location", "log", "master", "md",
        "media", "message", "messages", "method", "mms", "modify",
        "mute", "name", "net", "new", "news", "newsletter",
        "newsletters", "next", "none", "notification", "notify", "off",
        "offline", "ok", "on", "online", "open", "opt_in",
        "opt_out", "order", "owner", "paid", "participant", "participants",
        "paused", "picture", "pin", "ping", "platform", "pong",
        "pop", "presence", "preview", "promote", "prompt", "props",
        "protocol", "push", "query", "read", "reason", "receipt",
        "received", "recipient", "recording", "relay", "remove", "reply",
        "request", "require", "response", "result", "resume", "retry",
        "revoke", "role", "s.whatsapp.net", "scheme", "search", "secret",
        "set", "settings", "signature", "silent", "star", "starred",
        "start", "status", "store", "stream", "subject", "subscribe",
        "success", "sync", "t", "tag", "text", "thread",
        "timeout", "timer", "to", "true", "type", "unavailable",
        "unpin", "unread", "unsubscribe", "update", "upgrade", "url",
        "user", "username", "usync", "value", "version", "video",
        "w", "w:b", "w:gp2", "w:m", "w:p", "w:profile:picture",
        "w:stats", "web", "wide", "xml", "xmpp"
    ];

    public const byte ListEmpty = 0;
    public const byte StreamEnd = 2;
    public const byte Dictionary0 = 236;
    public const byte Dictionary1 = 237;
    public const byte Dictionary2 = 238;
    public const byte Dictionary3 = 239;
    public const byte AdJid = 247;
    public const byte ListEight = 248;
    public const byte ListSixteen = 249;
    public const byte JidPair = 250;
    public const byte Hex8 = 251;
    public const byte Nibble8 = 255;
    public const byte PackedMax = 254;
    public const byte Binary8 = 252;
    public const byte Binary20 = 253;
    public const byte Binary32 = 254;

    public static readonly char[] NibbleChars = ['0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '-', '.', '\0', '\0', '\0', '\0'];
    public static readonly char[] HexChars = ['0', '1', '2', '3', '4', '5', '6', '7', '8', '9', 'A', 'B', 'C', 'D', 'E', 'F'];
}
