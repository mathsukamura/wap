using Wap.Crypto;

namespace Wap.Sync;

public class MutationKeys
{
    public byte[] IndexKey { get; }
    public byte[] ValueEncryptionKey { get; }
    public byte[] ValueMacKey { get; }
    public byte[] SnapshotMacKey { get; }
    public byte[] PatchMacKey { get; }

    private MutationKeys(byte[] indexKey, byte[] valueEncKey, byte[] valueMacKey, byte[] snapshotMacKey, byte[] patchMacKey)
    {
        IndexKey = indexKey;
        ValueEncryptionKey = valueEncKey;
        ValueMacKey = valueMacKey;
        SnapshotMacKey = snapshotMacKey;
        PatchMacKey = patchMacKey;
    }

    public static MutationKeys FromKeyData(byte[] keyData)
    {
        var expanded = CryptoUtils.Hkdf(keyData, 160, "WhatsApp Mutation Keys"u8.ToArray());

        return new MutationKeys(
            indexKey: expanded[..32],
            valueEncKey: expanded[32..64],
            valueMacKey: expanded[64..96],
            snapshotMacKey: expanded[96..128],
            patchMacKey: expanded[128..160]
        );
    }

    public byte[] EncryptValue(byte[] plaintext, byte[] iv)
    {
        var encrypted = CryptoUtils.AesEncryptCbc(plaintext, ValueEncryptionKey, iv);
        var mac = ComputeValueMac(encrypted, iv);
        return CryptoUtils.Concat(iv, encrypted, mac);
    }

    public byte[] DecryptValue(byte[] data)
    {
        var iv = data[..16];
        var mac = data[^32..];
        var ciphertext = data[16..^32];

        var expectedMac = ComputeValueMac(ciphertext, iv);
        if (!mac.SequenceEqual(expectedMac))
            throw new InvalidOperationException("Value MAC mismatch");

        return CryptoUtils.AesDecryptCbc(ciphertext, ValueEncryptionKey, iv);
    }

    public byte[] ComputeIndexMac(byte[] indexData) =>
        CryptoUtils.HmacSign(indexData, IndexKey, System.Security.Cryptography.HashAlgorithmName.SHA256);

    private byte[] ComputeValueMac(byte[] ciphertext, byte[] iv) =>
        CryptoUtils.HmacSign(
            CryptoUtils.Concat(iv, ciphertext),
            ValueMacKey,
            System.Security.Cryptography.HashAlgorithmName.SHA256
        );
}
