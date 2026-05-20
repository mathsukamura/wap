namespace Wap.Types;

public record KeyPair(byte[] Public, byte[] Private);

public record SignedKeyPair(int KeyId, byte[] Public, byte[] Private, byte[] Signature);

public record PreKey(int KeyId, byte[] Public, byte[] Private);
