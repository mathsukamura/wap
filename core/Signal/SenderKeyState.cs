namespace Wap.Signal;

public class SenderKeyState
{
    public uint KeyId { get; set; }
    public SenderChainKey ChainKey { get; set; } = null!;
    public byte[] SigningKeyPublic { get; set; } = null!;
    public byte[]? SigningKeyPrivate { get; set; }
}

public class SenderChainKey
{
    public uint Iteration { get; set; }
    public byte[] Seed { get; set; } = null!;
}
