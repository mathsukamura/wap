using Wap.Crypto;
using Wap.Types;

namespace Wap.Signal;

public class SessionBuilder
{
    private readonly ISignalKeyStore _store;

    public SessionBuilder(ISignalKeyStore store)
    {
        _store = store;
    }

    public async Task<SignalSession> BuildOutgoingSession(
        byte[] remoteIdentityKey,
        byte[] remoteSignedPreKey,
        byte[] remoteSignedPreKeySignature,
        int remoteSignedPreKeyId,
        byte[]? remotePreKey,
        int? remotePreKeyId,
        uint remoteRegistrationId)
    {
        var identityKeyPair = await _store.GetIdentityKeyPair();
        var localRegistrationId = await _store.GetRegistrationId();
        var baseKeyPair = CryptoUtils.GenerateCurveKeyPair();

        VerifySignedPreKey(remoteIdentityKey, remoteSignedPreKey, remoteSignedPreKeySignature);

        var session = InitializeSession(
            identityKeyPair,
            baseKeyPair,
            remoteIdentityKey,
            remoteSignedPreKey,
            remotePreKey
        );

        session.LocalRegistrationId = localRegistrationId;
        session.RemoteRegistrationId = remoteRegistrationId;
        session.LocalIdentityPublic = identityKeyPair.Public;
        session.RemoteIdentityPublic = remoteIdentityKey;

        session.PendingPreKey = new PendingPreKey
        {
            PreKeyId = remotePreKeyId,
            SignedPreKeyId = remoteSignedPreKeyId,
            BaseKey = baseKeyPair.Public
        };

        return session;
    }

    private static SignalSession InitializeSession(
        KeyPair identityKeyPair,
        KeyPair baseKeyPair,
        byte[] remoteIdentityKey,
        byte[] remoteSignedPreKey,
        byte[]? remotePreKey)
    {
        var secrets = ComputeSharedSecrets(
            identityKeyPair,
            baseKeyPair,
            remoteIdentityKey,
            remoteSignedPreKey,
            remotePreKey
        );

        var (rootKey, chainKey) = SignalKeys.DeriveNextRootKey(
            new byte[32],
            secrets
        );

        var sendingRatchetKeyPair = CryptoUtils.GenerateCurveKeyPair();
        var sendingShared = CryptoUtils.SharedKey(sendingRatchetKeyPair.Private, remoteSignedPreKey);
        var (newRootKey, sendingChainKey) = SignalKeys.DeriveNextRootKey(rootKey, sendingShared);

        return new SignalSession
        {
            RootKey = newRootKey,
            SendingChain = new RatchetChain
            {
                SenderRatchetKey = sendingRatchetKeyPair.Public,
                SenderRatchetKeyPrivate = sendingRatchetKeyPair.Private,
                ChainKey = new ChainKey { Index = 0, Key = sendingChainKey }
            },
            ReceivingChains =
            [
                new RatchetChain
                {
                    SenderRatchetKey = remoteSignedPreKey,
                    ChainKey = new ChainKey { Index = 0, Key = chainKey }
                }
            ]
        };
    }

    private static byte[] ComputeSharedSecrets(
        KeyPair identityKeyPair,
        KeyPair baseKeyPair,
        byte[] remoteIdentityKey,
        byte[] remoteSignedPreKey,
        byte[]? remotePreKey)
    {
        var discontinuity = new byte[32];
        Array.Fill(discontinuity, (byte)0xFF);

        var dh1 = CryptoUtils.SharedKey(identityKeyPair.Private, remoteSignedPreKey);
        var dh2 = CryptoUtils.SharedKey(baseKeyPair.Private, remoteIdentityKey);
        var dh3 = CryptoUtils.SharedKey(baseKeyPair.Private, remoteSignedPreKey);

        if (remotePreKey != null)
        {
            var dh4 = CryptoUtils.SharedKey(baseKeyPair.Private, remotePreKey);
            return CryptoUtils.Concat(discontinuity, dh1, dh2, dh3, dh4);
        }

        return CryptoUtils.Concat(discontinuity, dh1, dh2, dh3);
    }

    private static void VerifySignedPreKey(
        byte[] identityKey,
        byte[] signedPreKey,
        byte[] signature)
    {
        if (!CryptoUtils.Verify(identityKey, signedPreKey, signature))
            throw new InvalidOperationException("Invalid signed pre-key signature");
    }
}
