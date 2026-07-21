using System.Security.Cryptography;
using Wap.Crypto;
using Wap.Types;

namespace Wap.Auth;

public class PairingCodeHandler
{
    private readonly AuthenticationCreds _creds;

    public PairingCodeHandler(AuthenticationCreds creds)
    {
        _creds = creds;
    }

    public string GeneratePairingCode()
    {
        var code = new char[8];
        for (var i = 0; i < 8; i++)
            code[i] = (char)('0' + RandomNumberGenerator.GetInt32(10));

        return new string(code);
    }

    public byte[] DerivePairingKey(string code)
    {
        var cleanCode = code.Replace("-", "").Replace(" ", "");
        return CryptoUtils.DerivePairingCodeKey(cleanCode);
    }

    public byte[] BuildPairingPayload(string code)
    {
        var pairingKey = DerivePairingKey(code);
        var ephemeralPublic = _creds.PairingEphemeralKeyPair.Public;

        return CryptoUtils.AesEncryptGcm(
            ephemeralPublic,
            pairingKey,
            CryptoUtils.RandomBytes(12)
        );
    }
}
