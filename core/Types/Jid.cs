namespace Wap.Types;

public record Jid(string User, string Server, int? Device = null)
{
    public static readonly string DefaultServer = "s.whatsapp.net";
    public static readonly string GroupServer = "g.us";
    public static readonly string BroadcastServer = "broadcast";
    public static readonly string NewsletterServer = "newsletter";

    public bool IsUser => Server == DefaultServer;
    public bool IsGroup => Server == GroupServer;
    public bool IsBroadcast => Server == BroadcastServer;
    public bool IsNewsletter => Server == NewsletterServer;
    public bool IsDevice => Device.HasValue && Device.Value > 0;

    public override string ToString()
    {
        var deviceSuffix = Device.HasValue ? $":{Device.Value}" : "";
        return $"{User}{deviceSuffix}@{Server}";
    }

    public static Jid Parse(string raw)
    {
        var atIndex = raw.IndexOf('@');
        if (atIndex < 0)
            return new Jid(raw, DefaultServer);

        var server = raw[(atIndex + 1)..];
        var userPart = raw[..atIndex];

        var colonIndex = userPart.IndexOf(':');
        if (colonIndex < 0)
            return new Jid(userPart, server);

        var user = userPart[..colonIndex];
        var device = int.Parse(userPart[(colonIndex + 1)..]);
        return new Jid(user, server, device);
    }

    public Jid WithoutDevice() => this with { Device = null };
}
