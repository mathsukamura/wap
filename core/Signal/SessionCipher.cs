using System.Buffers.Binary;
using Wap.Crypto;

namespace Wap.Signal;

public class SessionCipher
{
    private const byte WhisperMessageVersion = 3;
    private const byte WhisperMessageType = 1;
    private const byte PreKeyMessageType = 3;

    private SignalSession _session;

    public SessionCipher(SignalSession session)
    {
        _session = session;
    }

    public SignalSession Session => _session;

    public byte[] Encrypt(byte[] plaintext)
    {
        var chain = _session.SendingChain
            ?? throw new InvalidOperationException("No sending chain");

        var messageKeys = SignalKeys.DeriveMessageKeys(chain.ChainKey);
        chain.ChainKey = SignalKeys.NextChainKey(chain.ChainKey);

        var ciphertext = CryptoUtils.AesEncryptCbc(plaintext, messageKeys.CipherKey, messageKeys.Iv);

        var whisperMessage = BuildWhisperMessage(
            chain.SenderRatchetKey,
            messageKeys.Counter,
            _session.PreviousCounter ?? 0,
            ciphertext
        );

        var mac = ComputeMac(
            _session.LocalIdentityPublic!,
            _session.RemoteIdentityPublic!,
            messageKeys.MacKey,
            whisperMessage
        );

        var signedMessage = CryptoUtils.Concat(whisperMessage, mac[..8]);

        if (_session.PendingPreKey != null)
            return WrapInPreKeyMessage(signedMessage);

        return signedMessage;
    }

    public byte[] Decrypt(byte[] ciphertext, bool isPreKeyMessage)
    {
        if (isPreKeyMessage)
            return DecryptPreKeyMessage(ciphertext);

        return DecryptWhisperMessage(ciphertext);
    }

    private byte[] DecryptPreKeyMessage(byte[] data)
    {
        var (_, preKeyMessage) = ParsePreKeyMessage(data);
        PerformRatchetIfNeeded(preKeyMessage.BaseKey);
        return DecryptFromChain(preKeyMessage.Message);
    }

    private byte[] DecryptWhisperMessage(byte[] data)
    {
        return DecryptFromChain(data);
    }

    private byte[] DecryptFromChain(byte[] rawMessage)
    {
        var (ratchetKey, counter, _, ciphertext) = ParseWhisperMessage(rawMessage);

        var chain = FindOrCreateReceivingChain(ratchetKey);
        AdvanceChainToCounter(chain, counter);

        if (!chain.MessageKeys.Remove(counter, out var storedKey))
            throw new InvalidOperationException($"Message key not found for counter {counter}");

        var messageKeys = new MessageKeySet
        {
            CipherKey = storedKey[..32],
            MacKey = storedKey[32..64],
            Iv = storedKey[64..80],
            Counter = counter
        };

        return CryptoUtils.AesDecryptCbc(ciphertext, messageKeys.CipherKey, messageKeys.Iv);
    }

    private void PerformRatchetIfNeeded(byte[] theirRatchetKey)
    {
        var existingChain = _session.ReceivingChains
            .FirstOrDefault(c => c.SenderRatchetKey.SequenceEqual(theirRatchetKey));

        if (existingChain != null)
            return;

        var sharedReceiving = CryptoUtils.SharedKey(
            _session.SendingChain!.SenderRatchetKeyPrivate!,
            theirRatchetKey
        );

        var (newRootKey, receivingChainKey) = SignalKeys.DeriveNextRootKey(
            _session.RootKey!,
            sharedReceiving
        );

        _session.PreviousCounter = _session.SendingChain!.ChainKey.Index;
        _session.RootKey = newRootKey;

        _session.ReceivingChains.Add(new RatchetChain
        {
            SenderRatchetKey = theirRatchetKey,
            ChainKey = new ChainKey { Index = 0, Key = receivingChainKey }
        });

        var newRatchetKeyPair = CryptoUtils.GenerateCurveKeyPair();
        var sharedSending = CryptoUtils.SharedKey(newRatchetKeyPair.Private, theirRatchetKey);
        var (finalRootKey, sendingChainKey) = SignalKeys.DeriveNextRootKey(_session.RootKey, sharedSending);

        _session.RootKey = finalRootKey;
        _session.SendingChain = new RatchetChain
        {
            SenderRatchetKey = newRatchetKeyPair.Public,
            SenderRatchetKeyPrivate = newRatchetKeyPair.Private,
            ChainKey = new ChainKey { Index = 0, Key = sendingChainKey }
        };

        TrimReceivingChains();
    }

    private RatchetChain FindOrCreateReceivingChain(byte[] ratchetKey)
    {
        return _session.ReceivingChains
            .FirstOrDefault(c => c.SenderRatchetKey.SequenceEqual(ratchetKey))
            ?? throw new InvalidOperationException("No receiving chain for ratchet key");
    }

    private static void AdvanceChainToCounter(RatchetChain chain, uint targetCounter)
    {
        while (chain.ChainKey.Index < targetCounter)
        {
            var messageKeys = SignalKeys.DeriveMessageKeys(chain.ChainKey);
            var keyMaterial = CryptoUtils.Concat(
                messageKeys.CipherKey,
                messageKeys.MacKey,
                messageKeys.Iv
            );
            chain.MessageKeys[chain.ChainKey.Index] = keyMaterial;
            chain.ChainKey = SignalKeys.NextChainKey(chain.ChainKey);
        }

        if (chain.ChainKey.Index == targetCounter)
        {
            var messageKeys = SignalKeys.DeriveMessageKeys(chain.ChainKey);
            var keyMaterial = CryptoUtils.Concat(
                messageKeys.CipherKey,
                messageKeys.MacKey,
                messageKeys.Iv
            );
            chain.MessageKeys[chain.ChainKey.Index] = keyMaterial;
            chain.ChainKey = SignalKeys.NextChainKey(chain.ChainKey);
        }
    }

    private void TrimReceivingChains()
    {
        const int maxChains = 5;
        while (_session.ReceivingChains.Count > maxChains)
            _session.ReceivingChains.RemoveAt(0);
    }

    private byte[] WrapInPreKeyMessage(byte[] whisperMessage)
    {
        var pending = _session.PendingPreKey!;

        using var ms = new MemoryStream();
        var version = (byte)((WhisperMessageVersion << 4) | WhisperMessageVersion);
        ms.WriteByte(version);

        WriteVarint(ms, (uint)_session.RemoteRegistrationId);

        if (pending.PreKeyId.HasValue)
            WriteVarint(ms, (uint)pending.PreKeyId.Value);

        WriteVarint(ms, (uint)pending.SignedPreKeyId);
        WriteLengthPrefixed(ms, pending.BaseKey);
        WriteLengthPrefixed(ms, _session.LocalIdentityPublic!);
        WriteLengthPrefixed(ms, whisperMessage);

        _session.PendingPreKey = null;

        var result = ms.ToArray();
        result = CryptoUtils.Concat([(byte)((PreKeyMessageType << 4) | WhisperMessageVersion)], result);
        return result;
    }

    private static byte[] BuildWhisperMessage(
        byte[] ratchetKey, uint counter, uint previousCounter, byte[] ciphertext)
    {
        using var ms = new MemoryStream();
        var version = (byte)((WhisperMessageVersion << 4) | WhisperMessageVersion);
        ms.WriteByte(version);

        WriteLengthPrefixed(ms, ratchetKey);
        WriteVarint(ms, counter);
        WriteVarint(ms, previousCounter);
        WriteLengthPrefixed(ms, ciphertext);

        return ms.ToArray();
    }

    private static byte[] ComputeMac(
        byte[] senderIdentity, byte[] receiverIdentity, byte[] macKey, byte[] serialized)
    {
        var data = CryptoUtils.Concat(senderIdentity, receiverIdentity, serialized);
        return CryptoUtils.HmacSign(data, macKey, System.Security.Cryptography.HashAlgorithmName.SHA256);
    }

    private static (byte[] ratchetKey, uint counter, uint previousCounter, byte[] ciphertext)
        ParseWhisperMessage(byte[] data)
    {
        using var ms = new MemoryStream(data);
        ms.ReadByte();

        var ratchetKey = ReadLengthPrefixed(ms);
        var counter = ReadVarint(ms);
        var previousCounter = ReadVarint(ms);
        var ciphertext = ReadLengthPrefixed(ms);

        return (ratchetKey, counter, previousCounter, ciphertext);
    }

    private static (uint registrationId, PreKeyMessageData message)
        ParsePreKeyMessage(byte[] data)
    {
        using var ms = new MemoryStream(data);
        ms.ReadByte();
        ms.ReadByte();

        var registrationId = ReadVarint(ms);
        var preKeyId = ReadVarint(ms);
        var signedPreKeyId = ReadVarint(ms);
        var baseKey = ReadLengthPrefixed(ms);
        var identityKey = ReadLengthPrefixed(ms);
        var message = ReadLengthPrefixed(ms);

        return (registrationId, new PreKeyMessageData
        {
            PreKeyId = (int)preKeyId,
            SignedPreKeyId = (int)signedPreKeyId,
            BaseKey = baseKey,
            IdentityKey = identityKey,
            Message = message
        });
    }

    private static void WriteVarint(Stream stream, uint value)
    {
        while (value > 0x7F)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    private static uint ReadVarint(Stream stream)
    {
        uint result = 0;
        var shift = 0;
        int b;
        do
        {
            b = stream.ReadByte();
            result |= (uint)(b & 0x7F) << shift;
            shift += 7;
        } while ((b & 0x80) != 0);
        return result;
    }

    private static void WriteLengthPrefixed(Stream stream, byte[] data)
    {
        WriteVarint(stream, (uint)data.Length);
        stream.Write(data);
    }

    private static byte[] ReadLengthPrefixed(Stream stream)
    {
        var length = (int)ReadVarint(stream);
        var data = new byte[length];
        stream.ReadExactly(data);
        return data;
    }
}

public class PreKeyMessageData
{
    public int PreKeyId { get; set; }
    public int SignedPreKeyId { get; set; }
    public byte[] BaseKey { get; set; } = null!;
    public byte[] IdentityKey { get; set; } = null!;
    public byte[] Message { get; set; } = null!;
}
