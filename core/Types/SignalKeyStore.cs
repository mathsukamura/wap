namespace Wap.Types;

public interface ISignalKeyStore
{
    Task<KeyPair> GetIdentityKeyPair();
    Task<uint> GetRegistrationId();
    Task<PreKey?> GetPreKey(int keyId);
    Task RemovePreKey(int keyId);
    Task StorePreKey(int keyId, PreKey key);
    Task<SignedKeyPair?> GetSignedPreKey(int keyId);
    Task StoreSignedPreKey(int keyId, SignedKeyPair key);
    Task<byte[]?> GetSession(string address);
    Task StoreSession(string address, byte[] session);
    Task<byte[]?> GetSenderKey(string id);
    Task StoreSenderKey(string id, byte[] key);
}
