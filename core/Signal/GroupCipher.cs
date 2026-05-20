using System.Security.Cryptography;
using Wap.Crypto;

namespace Wap.Signal;

public class GroupCipher
{
    private static readonly byte[] MessageKeySeed = [0x01];
    private static readonly byte[] ChainKeySeed = [0x02];
    private static readonly byte[] SenderKeyName = "WhisperGroup"u8.ToArray();

    private SenderKeyState _state;

    public GroupCipher(SenderKeyState state)
    {
        _state = state;
    }

    public SenderKeyState State => _state;

    public byte[] Encrypt(byte[] plaintext)
    {
        var messageKey = DeriveMessageKey(_state.ChainKey);
        AdvanceChainKey();

        var iv = messageKey[..16];
        var cipherKey = messageKey[16..48];

        var ciphertext = CryptoUtils.AesEncryptCbc(plaintext, cipherKey, iv);
        var signature = SignMessage(ciphertext);

        return BuildSenderKeyMessage(ciphertext, signature);
    }

    public byte[] Decrypt(byte[] data)
    {
        var (keyId, iteration, ciphertext) = ParseSenderKeyMessage(data);
        AdvanceToIteration(iteration);

        var messageKey = DeriveMessageKey(_state.ChainKey);
        AdvanceChainKey();

        var iv = messageKey[..16];
        var cipherKey = messageKey[16..48];

        return CryptoUtils.AesDecryptCbc(ciphertext, cipherKey, iv);
    }

    public static SenderKeyState CreateSenderKeyState(uint keyId, uint iteration, byte[] chainKey, byte[] signingKey, byte[]? signingKeyPrivate = null)
    {
        return new SenderKeyState
        {
            KeyId = keyId,
            ChainKey = new SenderChainKey { Iteration = iteration, Seed = chainKey },
            SigningKeyPublic = signingKey,
            SigningKeyPrivate = signingKeyPrivate
        };
    }

    public byte[] CreateDistributionMessage()
    {
        using var ms = new MemoryStream();
        WriteUint32(ms, _state.KeyId);
        WriteUint32(ms, _state.ChainKey.Iteration);
        WriteLengthPrefixed(ms, _state.ChainKey.Seed);
        WriteLengthPrefixed(ms, _state.SigningKeyPublic);
        return ms.ToArray();
    }

    public static SenderKeyState ProcessDistributionMessage(byte[] data)
    {
        using var ms = new MemoryStream(data);
        var keyId = ReadUint32(ms);
        var iteration = ReadUint32(ms);
        var chainKey = ReadLengthPrefixed(ms);
        var signingKey = ReadLengthPrefixed(ms);

        return new SenderKeyState
        {
            KeyId = keyId,
            ChainKey = new SenderChainKey { Iteration = iteration, Seed = chainKey },
            SigningKeyPublic = signingKey
        };
    }

    private static byte[] DeriveMessageKey(SenderChainKey chainKey)
    {
        return CryptoUtils.HmacSign(MessageKeySeed, chainKey.Seed, HashAlgorithmName.SHA256);
    }

    private void AdvanceChainKey()
    {
        _state.ChainKey.Seed = CryptoUtils.HmacSign(
            ChainKeySeed, _state.ChainKey.Seed, HashAlgorithmName.SHA256
        );
        _state.ChainKey.Iteration++;
    }

    private void AdvanceToIteration(uint targetIteration)
    {
        if (_state.ChainKey.Iteration > targetIteration)
            throw new InvalidOperationException("Chain key already advanced past target");

        while (_state.ChainKey.Iteration < targetIteration)
        {
            _state.ChainKey.Seed = CryptoUtils.HmacSign(
                ChainKeySeed, _state.ChainKey.Seed, HashAlgorithmName.SHA256
            );
            _state.ChainKey.Iteration++;
        }
    }

    private byte[] SignMessage(byte[] data)
    {
        if (_state.SigningKeyPrivate == null)
            return [];

        return CryptoUtils.Sign(_state.SigningKeyPrivate, data);
    }

    private byte[] BuildSenderKeyMessage(byte[] ciphertext, byte[] signature)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(3);
        WriteUint32(ms, _state.KeyId);
        WriteUint32(ms, _state.ChainKey.Iteration - 1);
        WriteLengthPrefixed(ms, ciphertext);
        ms.Write(signature);
        return ms.ToArray();
    }

    private static (uint keyId, uint iteration, byte[] ciphertext) ParseSenderKeyMessage(byte[] data)
    {
        using var ms = new MemoryStream(data);
        ms.ReadByte();
        var keyId = ReadUint32(ms);
        var iteration = ReadUint32(ms);
        var ciphertext = ReadLengthPrefixed(ms);
        return (keyId, iteration, ciphertext);
    }

    private static void WriteUint32(Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    private static uint ReadUint32(Stream stream)
    {
        var b1 = (uint)stream.ReadByte() << 24;
        var b2 = (uint)stream.ReadByte() << 16;
        var b3 = (uint)stream.ReadByte() << 8;
        var b4 = (uint)stream.ReadByte();
        return b1 | b2 | b3 | b4;
    }

    private static void WriteLengthPrefixed(Stream stream, byte[] data)
    {
        WriteUint32(stream, (uint)data.Length);
        stream.Write(data);
    }

    private static byte[] ReadLengthPrefixed(Stream stream)
    {
        var length = (int)ReadUint32(stream);
        var data = new byte[length];
        stream.ReadExactly(data);
        return data;
    }
}
