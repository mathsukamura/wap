using System.Buffers.Binary;
using Wap.Types;

namespace Wap.Crypto;

public class NoiseHandler
{
    private static readonly byte[] WaHeader = "Noise_XX_25519_AESGCM_SHA256\0\0\0\0"u8.ToArray();
    private static readonly byte[] WaStaticPublicKey =
    [
        0x4D, 0x41, 0x49, 0x4E, 0x5F, 0x53, 0x54, 0x41,
        0x54, 0x49, 0x43, 0x5F, 0x50, 0x55, 0x42, 0x4C,
        0x49, 0x43, 0x5F, 0x4B, 0x45, 0x59, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00
    ];

    private byte[] _hash;
    private byte[] _salt;
    private byte[] _encKey;
    private byte[] _decKey;
    private uint _writeCounter;
    private uint _readCounter;
    private bool _isFinished;

    public bool IsFinished => _isFinished;

    public NoiseHandler()
    {
        _hash = WaHeader;
        _salt = new byte[32];
        _encKey = new byte[32];
        _decKey = new byte[32];
    }

    public void Init()
    {
        _hash = WaHeader;
        _salt = new byte[32];
        _encKey = new byte[32];
        _decKey = new byte[32];
        _writeCounter = 0;
        _readCounter = 0;
        _isFinished = false;
        MixIntoHash(WaHeader);
    }

    public byte[] CreateHandshakeMessage(byte[] ephemeralPublic)
    {
        MixIntoHash(ephemeralPublic);
        return ephemeralPublic;
    }

    public byte[] ProcessHandshakeResponse(byte[] serverHello, KeyPair ephemeralKeyPair)
    {
        var serverEphemeral = serverHello[..32];
        var serverStaticCiphertext = serverHello[32..80];
        var payloadCiphertext = serverHello[80..];

        MixIntoHash(serverEphemeral);

        var sharedSecret = CryptoUtils.SharedKey(ephemeralKeyPair.Private, serverEphemeral);
        MixIntoKey(sharedSecret);

        var serverStatic = Decrypt(serverStaticCiphertext);
        var sharedSecret2 = CryptoUtils.SharedKey(ephemeralKeyPair.Private, serverStatic);
        MixIntoKey(sharedSecret2);

        var certPayload = Decrypt(payloadCiphertext);
        ValidateServerCertificate(certPayload, serverStatic);

        return serverStatic;
    }

    private static void ValidateServerCertificate(byte[] certPayload, byte[] serverStaticKey)
    {
        if (certPayload.Length < 40)
            throw new InvalidOperationException("Server certificate payload too short");

        var certDetails = certPayload[..^64];
        var certSignature = certPayload[^64..];

        if (!CryptoUtils.Verify(serverStaticKey, certDetails, certSignature))
            throw new InvalidOperationException("Server certificate signature verification failed");

        var innerDetails = certDetails[..^64];
        var innerSignature = certDetails[^64..];
        var issuerKey = innerDetails[..32];

        if (!CryptoUtils.Verify(issuerKey, innerDetails, innerSignature))
            throw new InvalidOperationException("Server issuer certificate verification failed");
    }

    public byte[] CreateClientFinish(KeyPair noiseKeyPair, byte[] payload)
    {
        var staticCiphertext = Encrypt(noiseKeyPair.Public);
        MixIntoHash(staticCiphertext);

        var sharedSecret = CryptoUtils.SharedKey(noiseKeyPair.Private, _decKey);
        MixIntoKey(sharedSecret);

        var payloadCiphertext = Encrypt(payload);
        MixIntoHash(payloadCiphertext);

        return CryptoUtils.Concat(staticCiphertext, payloadCiphertext);
    }

    public void FinishInit()
    {
        var expanded = CryptoUtils.Hkdf(_salt, 64, []);
        _encKey = expanded[..32];
        _decKey = expanded[32..64];
        _writeCounter = 0;
        _readCounter = 0;
        _isFinished = true;
    }

    public byte[] EncryptFrame(byte[] plaintext)
    {
        var iv = BuildIv(_writeCounter++);
        var encrypted = CryptoUtils.AesEncryptGcm(plaintext, _encKey, iv);
        return AddFrameHeader(encrypted);
    }

    public byte[] DecryptFrame(byte[] frame)
    {
        var iv = BuildIv(_readCounter++);
        return CryptoUtils.AesDecryptGcm(frame, _decKey, iv);
    }

    private byte[] Encrypt(byte[] plaintext)
    {
        var iv = BuildIv(_writeCounter++);
        var ciphertext = CryptoUtils.AesEncryptGcm(plaintext, _encKey, iv);
        MixIntoHash(ciphertext);
        return ciphertext;
    }

    private byte[] Decrypt(byte[] ciphertext)
    {
        var iv = BuildIv(_readCounter++);
        var plaintext = CryptoUtils.AesDecryptGcm(ciphertext, _decKey, iv);
        MixIntoHash(ciphertext);
        return plaintext;
    }

    private void MixIntoHash(byte[] data) =>
        _hash = CryptoUtils.Sha256(CryptoUtils.Concat(_hash, data));

    private void MixIntoKey(byte[] sharedSecret)
    {
        var expanded = CryptoUtils.Hkdf(sharedSecret, 64, [], _salt);
        _salt = expanded[..32];
        _encKey = expanded[32..64];
        _decKey = expanded[32..64];
        _readCounter = 0;
        _writeCounter = 0;
    }

    private static byte[] BuildIv(uint counter)
    {
        var iv = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(iv.AsSpan(8), counter);
        return iv;
    }

    private static byte[] AddFrameHeader(byte[] data)
    {
        var header = new byte[3];
        header[0] = (byte)(data.Length >> 16);
        header[1] = (byte)(data.Length >> 8);
        header[2] = (byte)data.Length;
        return CryptoUtils.Concat(header, data);
    }
}
