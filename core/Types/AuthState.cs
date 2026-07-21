namespace Wap.Types;

public class AuthenticationCreds
{
    public KeyPair NoiseKey { get; set; } = null!;
    public KeyPair PairingEphemeralKeyPair { get; set; } = null!;
    public KeyPair SignedIdentityKey { get; set; } = null!;
    public KeyPair SigningKey { get; set; } = null!;
    public SignedKeyPair SignedPreKey { get; set; } = null!;
    public uint RegistrationId { get; set; }
    public byte[] AdvSecretKey { get; set; } = null!;
    public uint NextPreKeyId { get; set; }
    public uint FirstUnuploadedPreKeyId { get; set; }
    public bool ServerHasPreKeys { get; set; }
    public AccountInfo? Account { get; set; }
    public Jid? Me { get; set; }
    public bool Registered { get; set; }
    public byte[]? PairingCode { get; set; }
    public long? LastAccountSyncTimestamp { get; set; }
    public Platform? MyAppStateKeyId { get; set; }
}

public class AccountInfo
{
    public byte[] Details { get; set; } = null!;
    public byte[] AccountSignatureKey { get; set; } = null!;
    public byte[] AccountSignature { get; set; } = null!;
    public byte[] DeviceSignature { get; set; } = null!;
}

public enum Platform
{
    Android,
    Ios,
    Web,
    Desktop
}
