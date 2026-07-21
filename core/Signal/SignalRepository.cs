using System.Text.Json;
using Wap.Crypto;
using Wap.Types;

namespace Wap.Signal;

public class SignalRepository
{
    private readonly ISignalKeyStore _store;
    private readonly SessionBuilder _sessionBuilder;
    private readonly SemaphoreSlim _mutex = new(1, 1);
    private readonly Dictionary<string, SenderKeyState> _senderKeyCache = new();

    public SignalRepository(ISignalKeyStore store)
    {
        _store = store;
        _sessionBuilder = new SessionBuilder(store);
    }

    public async Task<byte[]> EncryptMessage(Jid jid, byte[] plaintext)
    {
        await _mutex.WaitAsync();
        try
        {
            var session = await LoadOrCreateSession(jid);
            var cipher = new SessionCipher(session);
            var encrypted = cipher.Encrypt(plaintext);
            await SaveSession(jid, cipher.Session);
            return encrypted;
        }
        finally
        {
            _mutex.Release();
        }
    }

    public async Task<byte[]> DecryptMessage(Jid jid, byte[] ciphertext, bool isPreKeyMessage)
    {
        await _mutex.WaitAsync();
        try
        {
            var session = await LoadSession(jid)
                ?? throw new InvalidOperationException($"No session for {jid}");

            var cipher = new SessionCipher(session);
            var decrypted = cipher.Decrypt(ciphertext, isPreKeyMessage);
            await SaveSession(jid, cipher.Session);
            return decrypted;
        }
        finally
        {
            _mutex.Release();
        }
    }

    public async Task<byte[]> EncryptGroupMessage(string groupId, byte[] plaintext)
    {
        await _mutex.WaitAsync();
        try
        {
            var state = await GetOrCreateSenderKey(groupId);
            var cipher = new GroupCipher(state);
            var encrypted = cipher.Encrypt(plaintext);
            await StoreSenderKey(groupId, cipher.State);
            return encrypted;
        }
        finally
        {
            _mutex.Release();
        }
    }

    public async Task<byte[]> DecryptGroupMessage(string senderKeyId, byte[] ciphertext)
    {
        await _mutex.WaitAsync();
        try
        {
            var state = await LoadSenderKey(senderKeyId)
                ?? throw new InvalidOperationException($"No sender key for {senderKeyId}");

            var cipher = new GroupCipher(state);
            var decrypted = cipher.Decrypt(ciphertext);
            await StoreSenderKey(senderKeyId, cipher.State);
            return decrypted;
        }
        finally
        {
            _mutex.Release();
        }
    }

    public async Task<byte[]> CreateSenderKeyDistribution(string groupId)
    {
        await _mutex.WaitAsync();
        try
        {
            var state = await GetOrCreateSenderKey(groupId);
            var cipher = new GroupCipher(state);
            return cipher.CreateDistributionMessage();
        }
        finally
        {
            _mutex.Release();
        }
    }

    public async Task ProcessSenderKeyDistribution(string senderKeyId, byte[] distribution)
    {
        await _mutex.WaitAsync();
        try
        {
            var state = GroupCipher.ProcessDistributionMessage(distribution);
            await StoreSenderKey(senderKeyId, state);
        }
        finally
        {
            _mutex.Release();
        }
    }

    public async Task InjectE2ESession(Jid jid, byte[] remoteIdentityKey, byte[] remoteSignedPreKey,
        byte[] remoteSignedPreKeySignature, int remoteSignedPreKeyId, byte[]? remotePreKey,
        int? remotePreKeyId, uint remoteRegistrationId)
    {
        var session = await _sessionBuilder.BuildOutgoingSession(
            remoteIdentityKey, remoteSignedPreKey, remoteSignedPreKeySignature,
            remoteSignedPreKeyId, remotePreKey, remotePreKeyId, remoteRegistrationId
        );

        await SaveSession(jid, session);
    }

    private async Task<SignalSession> LoadOrCreateSession(Jid jid)
    {
        var existing = await LoadSession(jid);
        if (existing != null) return existing;

        throw new InvalidOperationException(
            $"No session for {jid}. Session must be established first via key exchange."
        );
    }

    private async Task<SignalSession?> LoadSession(Jid jid)
    {
        var data = await _store.GetSession(jid.ToString());
        if (data == null) return null;

        var json = System.Text.Encoding.UTF8.GetString(data);
        return JsonSerializer.Deserialize<SignalSession>(json);
    }

    private async Task SaveSession(Jid jid, SignalSession session)
    {
        var json = JsonSerializer.Serialize(session);
        var data = System.Text.Encoding.UTF8.GetBytes(json);
        await _store.StoreSession(jid.ToString(), data);
    }

    private async Task<SenderKeyState> GetOrCreateSenderKey(string groupId)
    {
        var existing = await LoadSenderKey(groupId);
        if (existing != null) return existing;

        var identityKeyPair = await _store.GetIdentityKeyPair();
        var chainKey = CryptoUtils.RandomBytes(32);
        var keyId = BitConverter.ToUInt32(CryptoUtils.RandomBytes(4));

        return GroupCipher.CreateSenderKeyState(
            keyId, 0, chainKey,
            identityKeyPair.Public,
            identityKeyPair.Private
        );
    }

    private async Task<SenderKeyState?> LoadSenderKey(string id)
    {
        if (_senderKeyCache.TryGetValue(id, out var cached))
            return cached;

        var data = await _store.GetSenderKey(id);
        if (data == null) return null;

        var json = System.Text.Encoding.UTF8.GetString(data);
        var state = JsonSerializer.Deserialize<SenderKeyState>(json);

        if (state != null)
            _senderKeyCache[id] = state;

        return state;
    }

    private async Task StoreSenderKey(string id, SenderKeyState state)
    {
        _senderKeyCache[id] = state;
        var json = JsonSerializer.Serialize(state);
        var data = System.Text.Encoding.UTF8.GetBytes(json);
        await _store.StoreSenderKey(id, data);
    }
}
