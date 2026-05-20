using System.Security.Cryptography;
using Wap.Crypto;

namespace Wap.Signal;

public static class SignalKeys
{
    private static readonly byte[] MessageKeySeed = [0x01];
    private static readonly byte[] ChainKeySeed = [0x02];
    private static readonly byte[] WhisperMessageKeys = "WhisperMessageKeys"u8.ToArray();
    private static readonly byte[] WhisperRatchet = "WhisperRatchet"u8.ToArray();

    public static ChainKey NextChainKey(ChainKey current)
    {
        var nextKey = CryptoUtils.HmacSign(ChainKeySeed, current.Key, HashAlgorithmName.SHA256);
        return new ChainKey { Index = current.Index + 1, Key = nextKey };
    }

    public static MessageKeySet DeriveMessageKeys(ChainKey chainKey)
    {
        var input = CryptoUtils.HmacSign(MessageKeySeed, chainKey.Key, HashAlgorithmName.SHA256);
        var derived = CryptoUtils.Hkdf(input, 80, WhisperMessageKeys);

        return new MessageKeySet
        {
            CipherKey = derived[..32],
            MacKey = derived[32..64],
            Iv = derived[64..80],
            Counter = chainKey.Index
        };
    }

    public static (byte[] rootKey, byte[] chainKey) DeriveNextRootKey(byte[] rootKey, byte[] sharedSecret)
    {
        var derived = CryptoUtils.Hkdf(sharedSecret, 64, WhisperRatchet, rootKey);
        return (derived[..32], derived[32..64]);
    }
}

public class MessageKeySet
{
    public byte[] CipherKey { get; set; } = null!;
    public byte[] MacKey { get; set; } = null!;
    public byte[] Iv { get; set; } = null!;
    public uint Counter { get; set; }
}
