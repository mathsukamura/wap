using System.Security.Cryptography;
using Sodium;
using Wap.Types;
using KeyPair = Wap.Types.KeyPair;

namespace Wap.Crypto;

public static class CryptoUtils
{
    public static KeyPair GenerateKeyPair()
    {
        var keyPair = PublicKeyBox.GenerateKeyPair();
        return new KeyPair(keyPair.PublicKey, keyPair.PrivateKey);
    }

    public static KeyPair GenerateCurveKeyPair()
    {
        var privateKey = new byte[32];
        RandomNumberGenerator.Fill(privateKey);
        ClampPrivateKey(privateKey);
        var publicKey = ScalarMult.Base(privateKey);
        return new KeyPair(publicKey, privateKey);
    }

    public static KeyPair GenerateSigningKeyPair()
    {
        var ed25519 = PublicKeyAuth.GenerateKeyPair();
        return new KeyPair(ed25519.PublicKey, ed25519.PrivateKey);
    }

    public static KeyPair Ed25519ToCurve25519(KeyPair ed25519KeyPair)
    {
        var curvePrivate = PublicKeyAuth.ConvertEd25519SecretKeyToCurve25519SecretKey(ed25519KeyPair.Private);
        var curvePublic = PublicKeyAuth.ConvertEd25519PublicKeyToCurve25519PublicKey(ed25519KeyPair.Public);
        return new KeyPair(curvePublic, curvePrivate);
    }

    public static byte[] SharedKey(byte[] privateKey, byte[] publicKey) =>
        ScalarMult.Mult(privateKey, publicKey);

    public static byte[] Sign(byte[] privateKey, byte[] message) =>
        PublicKeyAuth.SignDetached(message, privateKey);

    public static bool Verify(byte[] publicKey, byte[] message, byte[] signature)
    {
        try
        {
            return PublicKeyAuth.VerifyDetached(signature, message, publicKey);
        }
        catch
        {
            return false;
        }
    }

    public static byte[] AesEncryptGcm(byte[] plaintext, byte[] key, byte[] iv)
    {
        using var aes = new AesGcm(key, 16);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        aes.Encrypt(iv, plaintext, ciphertext, tag);
        return Concat(ciphertext, tag);
    }

    public static byte[] AesDecryptGcm(byte[] ciphertext, byte[] key, byte[] iv)
    {
        using var aes = new AesGcm(key, 16);
        var encrypted = ciphertext[..^16];
        var tag = ciphertext[^16..];
        var plaintext = new byte[encrypted.Length];
        aes.Decrypt(iv, encrypted, tag, plaintext);
        return plaintext;
    }

    public static byte[] AesEncryptCbc(byte[] plaintext, byte[] key, byte[] iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        return aes.EncryptCbc(plaintext, iv);
    }

    public static byte[] AesDecryptCbc(byte[] ciphertext, byte[] key, byte[] iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        return aes.DecryptCbc(ciphertext, iv);
    }

    public static byte[] AesEncryptCtr(byte[] plaintext, byte[] key, byte[] iv)
    {
        return AesCtr(plaintext, key, iv);
    }

    public static byte[] AesDecryptCtr(byte[] ciphertext, byte[] key, byte[] iv)
    {
        return AesCtr(ciphertext, key, iv);
    }

    private static byte[] AesCtr(byte[] input, byte[] key, byte[] iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.None;

        var output = new byte[input.Length];
        var counter = new byte[16];
        Array.Copy(iv, counter, Math.Min(iv.Length, 16));

        var encryptor = aes.CreateEncryptor();
        var encryptedCounter = new byte[16];

        for (var offset = 0; offset < input.Length; offset += 16)
        {
            encryptor.TransformBlock(counter, 0, 16, encryptedCounter, 0);

            var bytesToProcess = Math.Min(16, input.Length - offset);
            for (var j = 0; j < bytesToProcess; j++)
                output[offset + j] = (byte)(input[offset + j] ^ encryptedCounter[j]);

            IncrementCounter(counter);
        }

        return output;
    }

    private static void IncrementCounter(byte[] counter)
    {
        for (var i = counter.Length - 1; i >= 0; i--)
        {
            if (++counter[i] != 0) break;
        }
    }

    public static byte[] HmacSign(byte[] data, byte[] key, HashAlgorithmName algorithm)
    {
        using var hmac = algorithm == HashAlgorithmName.SHA512
            ? (HMAC)new HMACSHA512(key)
            : new HMACSHA256(key);
        return hmac.ComputeHash(data);
    }

    public static byte[] Sha256(byte[] data) =>
        SHA256.HashData(data);

    public static byte[] HkdfExpand(byte[] key, int length, byte[] info) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, key, length, info: info);

    public static byte[] HkdfExtract(byte[] key, byte[] salt) =>
        HKDF.Extract(HashAlgorithmName.SHA256, key, salt);

    public static byte[] Hkdf(byte[] ikm, int length, byte[] info, byte[]? salt = null) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, length, salt ?? [], info);

    public static byte[] RandomBytes(int length)
    {
        var bytes = new byte[length];
        RandomNumberGenerator.Fill(bytes);
        return bytes;
    }

    public static uint GenerateRegistrationId() =>
        BitConverter.ToUInt32(RandomBytes(4)) & 0x3FFF;

    public static SignedKeyPair GenerateSignedPreKey(KeyPair identityKeyPair, int keyId)
    {
        var keyPair = GenerateCurveKeyPair();
        var signature = Sign(identityKeyPair.Private, keyPair.Public);
        return new SignedKeyPair(keyId, keyPair.Public, keyPair.Private, signature);
    }

    public static PreKey GeneratePreKey(int keyId)
    {
        var keyPair = GenerateCurveKeyPair();
        return new PreKey(keyId, keyPair.Public, keyPair.Private);
    }

    public static byte[] DerivePairingCodeKey(string pairingCode)
    {
        var codeBytes = System.Text.Encoding.UTF8.GetBytes(pairingCode);
        var salt = System.Text.Encoding.UTF8.GetBytes("]U3[%<location>@#&+");
        return Rfc2898DeriveBytes.Pbkdf2(codeBytes, salt, 2 << 16, HashAlgorithmName.SHA256, 32);
    }

    public static byte[] Concat(params byte[][] arrays)
    {
        var totalLength = arrays.Sum(a => a.Length);
        var result = new byte[totalLength];
        var offset = 0;
        foreach (var array in arrays)
        {
            Buffer.BlockCopy(array, 0, result, offset, array.Length);
            offset += array.Length;
        }
        return result;
    }

    private static void ClampPrivateKey(byte[] key)
    {
        key[0] &= 248;
        key[31] &= 127;
        key[31] |= 64;
    }
}
