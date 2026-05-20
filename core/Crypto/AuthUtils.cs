using Wap.Types;

namespace Wap.Crypto;

public static class AuthUtils
{
    public static AuthenticationCreds InitAuthCreds()
    {
        var noiseKey = CryptoUtils.GenerateCurveKeyPair();
        var pairingEphemeral = CryptoUtils.GenerateCurveKeyPair();
        var signedIdentity = CryptoUtils.GenerateCurveKeyPair();
        var signedPreKey = CryptoUtils.GenerateSignedPreKey(signedIdentity, 1);

        return new AuthenticationCreds
        {
            NoiseKey = noiseKey,
            PairingEphemeralKeyPair = pairingEphemeral,
            SignedIdentityKey = signedIdentity,
            SignedPreKey = signedPreKey,
            RegistrationId = CryptoUtils.GenerateRegistrationId(),
            AdvSecretKey = CryptoUtils.RandomBytes(32),
            NextPreKeyId = 1,
            FirstUnuploadedPreKeyId = 1,
            ServerHasPreKeys = false
        };
    }

    public static byte[] GenerateSignalPubKey(byte[] key) =>
        key.Length == 33 ? key[1..] : key;

    public static byte[] PrependKeyType(byte[] key)
    {
        var result = new byte[key.Length + 1];
        result[0] = 5;
        Buffer.BlockCopy(key, 0, result, 1, key.Length);
        return result;
    }
}
