using System.Buffers.Binary;
using System.Security.Cryptography;
using Wap.Crypto;

namespace Wap.Sync;

public class LTHash
{
    private readonly byte[] _hash;
    private readonly int _size;

    public LTHash(int size = 128)
    {
        _size = size;
        _hash = new byte[size];
    }

    public LTHash(byte[] existingHash)
    {
        _size = existingHash.Length;
        _hash = (byte[])existingHash.Clone();
    }

    public byte[] Value => (byte[])_hash.Clone();

    public void Add(byte[] data)
    {
        var expanded = ExpandToSize(data);
        for (var i = 0; i < _size; i++)
            _hash[i] ^= expanded[i];
    }

    public void Subtract(byte[] data)
    {
        Add(data);
    }

    public static byte[] ComputeHash(byte[] indexMac, byte[] valueMac)
    {
        return CryptoUtils.HmacSign(
            CryptoUtils.Concat(indexMac, valueMac),
            new byte[32],
            HashAlgorithmName.SHA256
        );
    }

    private byte[] ExpandToSize(byte[] data)
    {
        if (data.Length >= _size)
            return data[.._size];

        var result = new byte[_size];
        var hkdfResult = CryptoUtils.Hkdf(data, _size, "WhatsApp Mutation Keys"u8.ToArray());
        Buffer.BlockCopy(hkdfResult, 0, result, 0, Math.Min(hkdfResult.Length, _size));
        return result;
    }
}
