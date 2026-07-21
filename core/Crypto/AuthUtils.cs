using Wap.Types;

namespace Wap.Crypto;

public static class AuthUtils
{
    public static AuthenticationCreds InitAuthCreds()
    {
        var noiseKey = CryptoUtils.GenerateCurveKeyPair();
        var pairingEphemeral = CryptoUtils.GenerateCurveKeyPair();

        var signingKey = CryptoUtils.GenerateSigningKeyPair();
        var signedIdentity = CryptoUtils.Ed25519ToCurve25519(signingKey);
        var signedPreKey = CryptoUtils.GenerateSignedPreKey(signingKey, 1);

        return new AuthenticationCreds
        {
            NoiseKey = noiseKey,
            PairingEphemeralKeyPair = pairingEphemeral,
            SignedIdentityKey = signedIdentity,
            SigningKey = signingKey,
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
