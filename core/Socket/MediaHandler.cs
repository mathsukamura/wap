using System.Net.Http.Headers;
using System.Security.Cryptography;
using Wap.Crypto;

namespace Wap.Socket;

public class MediaHandler
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    private static readonly Dictionary<MediaType, string> MediaPaths = new()
    {
        [MediaType.Image] = "/mms/image",
        [MediaType.Video] = "/mms/video",
        [MediaType.Audio] = "/mms/audio",
        [MediaType.Document] = "/mms/document",
        [MediaType.Sticker] = "/mms/image"
    };

    private static readonly Dictionary<MediaType, string> MediaHkdfInfo = new()
    {
        [MediaType.Image] = "WhatsApp Image Keys",
        [MediaType.Video] = "WhatsApp Video Keys",
        [MediaType.Audio] = "WhatsApp Audio Keys",
        [MediaType.Document] = "WhatsApp Document Keys",
        [MediaType.Sticker] = "WhatsApp Image Keys"
    };

    public static MediaEncryptResult EncryptMedia(byte[] plaintext, MediaType type)
    {
        var mediaKey = CryptoUtils.RandomBytes(32);
        return EncryptMediaWithKey(plaintext, mediaKey, type);
    }

    public static MediaEncryptResult EncryptMediaWithKey(byte[] plaintext, byte[] mediaKey, MediaType type)
    {
        var info = System.Text.Encoding.UTF8.GetBytes(MediaHkdfInfo[type]);
        var expanded = CryptoUtils.Hkdf(mediaKey, 112, info);

        var iv = expanded[..16];
        var cipherKey = expanded[16..48];
        var macKey = expanded[48..80];

        var enc = CryptoUtils.AesEncryptCbc(plaintext, cipherKey, iv);
        var mac = ComputeMediaMac(iv, enc, macKey);
        var ciphertext = CryptoUtils.Concat(enc, mac[..10]);

        return new MediaEncryptResult
        {
            MediaKey = mediaKey,
            Ciphertext = ciphertext,
            FileSha256 = SHA256.HashData(plaintext),
            FileEncSha256 = SHA256.HashData(ciphertext),
            FileLength = (ulong)plaintext.Length
        };
    }

    public static byte[] DecryptMedia(byte[] ciphertext, byte[] mediaKey, MediaType type)
    {
        var info = System.Text.Encoding.UTF8.GetBytes(MediaHkdfInfo[type]);
        var expanded = CryptoUtils.Hkdf(mediaKey, 112, info);

        var iv = expanded[..16];
        var cipherKey = expanded[16..48];
        var macKey = expanded[48..80];

        var mac = ciphertext[^10..];
        var enc = ciphertext[..^10];

        var expectedMac = ComputeMediaMac(iv, enc, macKey);
        if (!mac.SequenceEqual(expectedMac[..10]))
            throw new InvalidOperationException("Media MAC verification failed");

        return CryptoUtils.AesDecryptCbc(enc, cipherKey, iv);
    }

    public static async Task<MediaUploadResult> UploadMedia(
        byte[] encryptedData, MediaType type, string authToken)
    {
        var mediaPath = MediaPaths[type];
        var uploadUrl = $"https://mmg.whatsapp.net{mediaPath}";

        var fileEncSha256 = Convert.ToBase64String(SHA256.HashData(encryptedData))
            .Replace("+", "-").Replace("/", "_").TrimEnd('=');

        var requestUrl = $"{uploadUrl}/{fileEncSha256}?auth={authToken}&token={fileEncSha256}";

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUrl);
        request.Content = new ByteArrayContent(encryptedData);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Headers.Add("Origin", "https://web.whatsapp.com");

        var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync();
        return ParseUploadResponse(json, fileEncSha256);
    }

    public static async Task<byte[]> DownloadMedia(string directPath, byte[] mediaKey, MediaType type)
    {
        var url = $"https://mmg.whatsapp.net{directPath}";
        var encrypted = await Http.GetByteArrayAsync(url);
        return DecryptMedia(encrypted, mediaKey, type);
    }

    public static async Task<byte[]> DownloadMediaFromUrl(string url, byte[] mediaKey, MediaType type)
    {
        var encrypted = await Http.GetByteArrayAsync(url);
        return DecryptMedia(encrypted, mediaKey, type);
    }

    private static byte[] ComputeMediaMac(byte[] iv, byte[] ciphertext, byte[] macKey)
    {
        var data = CryptoUtils.Concat(iv, ciphertext);
        return CryptoUtils.HmacSign(data, macKey, HashAlgorithmName.SHA256);
    }

    private static MediaUploadResult ParseUploadResponse(string json, string fileEncSha256)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;

        return new MediaUploadResult
        {
            Url = root.TryGetProperty("url", out var url) ? url.GetString() ?? "" : "",
            DirectPath = root.TryGetProperty("direct_path", out var dp) ? dp.GetString() ?? "" : "",
            FileEncSha256 = fileEncSha256
        };
    }
}

public enum MediaType
{
    Image,
    Video,
    Audio,
    Document,
    Sticker
}

public class MediaEncryptResult
{
    public byte[] MediaKey { get; set; } = null!;
    public byte[] Ciphertext { get; set; } = null!;
    public byte[] FileSha256 { get; set; } = null!;
    public byte[] FileEncSha256 { get; set; } = null!;
    public ulong FileLength { get; set; }
}

public class MediaUploadResult
{
    public string Url { get; set; } = "";
    public string DirectPath { get; set; } = "";
    public string FileEncSha256 { get; set; } = "";
}
