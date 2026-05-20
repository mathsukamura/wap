namespace Wap.Signal;

public class SignalSession
{
    public int Version { get; set; } = 3;
    public byte[]? LocalIdentityPublic { get; set; }
    public byte[]? RemoteIdentityPublic { get; set; }
    public byte[]? RootKey { get; set; }
    public RatchetChain? SendingChain { get; set; }
    public List<RatchetChain> ReceivingChains { get; set; } = [];
    public uint? PreviousCounter { get; set; }
    public PendingPreKey? PendingPreKey { get; set; }
    public uint RemoteRegistrationId { get; set; }
    public uint LocalRegistrationId { get; set; }
}

public class RatchetChain
{
    public byte[] SenderRatchetKey { get; set; } = null!;
    public byte[]? SenderRatchetKeyPrivate { get; set; }
    public ChainKey ChainKey { get; set; } = null!;
    public Dictionary<uint, byte[]> MessageKeys { get; set; } = new();
}

public class ChainKey
{
    public uint Index { get; set; }
    public byte[] Key { get; set; } = null!;
}

public class PendingPreKey
{
    public int? PreKeyId { get; set; }
    public int SignedPreKeyId { get; set; }
    public byte[] BaseKey { get; set; } = null!;
}
