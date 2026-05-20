using Wap.Core;
using Wap.Crypto;
using Wap.Types;

namespace Wap.Signal;

public class PreKeyManager
{
    private readonly ISignalKeyStore _store;
    private readonly AuthenticationCreds _creds;
    private readonly Func<BinaryNode, Task<BinaryNode>> _sendQuery;
    private const int PreKeyBatchSize = 30;
    private const int MinPreKeyThreshold = 5;

    public PreKeyManager(
        ISignalKeyStore store,
        AuthenticationCreds creds,
        Func<BinaryNode, Task<BinaryNode>> sendQuery)
    {
        _store = store;
        _creds = creds;
        _sendQuery = sendQuery;
    }

    public async Task UploadIfNeeded(int serverCount)
    {
        if (serverCount >= MinPreKeyThreshold && _creds.ServerHasPreKeys)
            return;

        await UploadPreKeys();
    }

    public async Task UploadPreKeys()
    {
        var startId = (int)_creds.NextPreKeyId;
        var preKeys = GeneratePreKeyBatch(startId);
        var preKeyNodes = BuildPreKeyNodes(preKeys);

        var identityKeyPair = await _store.GetIdentityKeyPair();
        var registrationId = await _store.GetRegistrationId();

        var node = new BinaryNode
        {
            Tag = Tags.Iq,
            Attrs = new Dictionary<string, string>
            {
                [Global.Id] = GenerateId(),
                [Global.Xmlns] = Global.XmlnsEncrypt,
                [Global.Type] = Global.TypeSet,
                [Global.To] = Global.ServerWhatsapp
            },
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Registration,
                    Content = new BinaryNodeBytes(EncodeRegistrationId(registrationId))
                },
                new BinaryNode
                {
                    Tag = Tags.Type,
                    Content = new BinaryNodeBytes([5])
                },
                new BinaryNode
                {
                    Tag = Tags.Identity,
                    Content = new BinaryNodeBytes(identityKeyPair.Public)
                },
                new BinaryNode
                {
                    Tag = Tags.List,
                    Content = new BinaryNodeList(preKeyNodes)
                },
                BuildSignedPreKeyNode()
            ])
        };

        await _sendQuery(node);
        await StorePreKeys(preKeys);

        _creds.NextPreKeyId = (uint)(startId + PreKeyBatchSize);
        _creds.ServerHasPreKeys = true;
    }

    private PreKey[] GeneratePreKeyBatch(int startId)
    {
        var keys = new PreKey[PreKeyBatchSize];
        for (var i = 0; i < PreKeyBatchSize; i++)
            keys[i] = CryptoUtils.GeneratePreKey(startId + i);
        return keys;
    }

    private static BinaryNode[] BuildPreKeyNodes(PreKey[] preKeys)
    {
        return preKeys.Select(pk => new BinaryNode
        {
            Tag = Tags.Key,
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Id,
                    Content = new BinaryNodeBytes(EncodeKeyId(pk.KeyId))
                },
                new BinaryNode
                {
                    Tag = Tags.Value,
                    Content = new BinaryNodeBytes(pk.Public)
                }
            ])
        }).ToArray();
    }

    private BinaryNode BuildSignedPreKeyNode()
    {
        var spk = _creds.SignedPreKey;
        return new BinaryNode
        {
            Tag = Tags.Skey,
            Content = new BinaryNodeList(
            [
                new BinaryNode
                {
                    Tag = Tags.Id,
                    Content = new BinaryNodeBytes(EncodeKeyId(spk.KeyId))
                },
                new BinaryNode
                {
                    Tag = Tags.Value,
                    Content = new BinaryNodeBytes(spk.Public)
                },
                new BinaryNode
                {
                    Tag = Tags.Signature,
                    Content = new BinaryNodeBytes(spk.Signature)
                }
            ])
        };
    }

    private async Task StorePreKeys(PreKey[] preKeys)
    {
        foreach (var pk in preKeys)
            await _store.StorePreKey(pk.KeyId, pk);
    }

    private static byte[] EncodeRegistrationId(uint id) =>
        [(byte)(id >> 24), (byte)(id >> 16), (byte)(id >> 8), (byte)id];

    private static byte[] EncodeKeyId(int id) =>
        [(byte)(id >> 16), (byte)(id >> 8), (byte)id];

    private static string GenerateId() =>
        $"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():X}"[..12];
}
