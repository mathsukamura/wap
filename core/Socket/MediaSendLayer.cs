using Google.Protobuf;
using Wap.Proto;
using Wap.Types;

namespace Wap.Socket;

public class MediaSendLayer
{
    private readonly MessageSendLayer _messageSender;
    private string _authToken;

    public MediaSendLayer(MessageSendLayer messageSender, string authToken)
    {
        _messageSender = messageSender;
        _authToken = authToken;
    }

    public void UpdateAuthToken(string token) => _authToken = token;

    public async Task<MessageInfo> SendImage(Jid to, byte[] imageData, string? caption = null, string mimetype = "image/jpeg", MessageOptions? options = null)
    {
        var encrypted = MediaHandler.EncryptMedia(imageData, MediaType.Image);
        var uploaded = await MediaHandler.UploadMedia(encrypted.Ciphertext, MediaType.Image, _authToken);
        var thumbnail = GenerateThumbnail(imageData);

        var message = new Message
        {
            ImageMessage = new ImageMessage
            {
                Url = uploaded.Url,
                DirectPath = uploaded.DirectPath,
                Mimetype = mimetype,
                Caption = caption ?? "",
                MediaKey = ByteString.CopyFrom(encrypted.MediaKey),
                FileLength = encrypted.FileLength,
                FileSha256 = ByteString.CopyFrom(encrypted.FileSha256),
                FileEncSha256 = ByteString.CopyFrom(encrypted.FileEncSha256),
                MediaKeyTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                JpegThumbnail = ByteString.CopyFrom(thumbnail)
            }
        };

        return await _messageSender.SendMessage(to, message, options, isMedia: true);
    }

    public async Task<MessageInfo> SendVideo(Jid to, byte[] videoData, string? caption = null, string mimetype = "video/mp4", uint seconds = 0, MessageOptions? options = null)
    {
        var encrypted = MediaHandler.EncryptMedia(videoData, MediaType.Video);
        var uploaded = await MediaHandler.UploadMedia(encrypted.Ciphertext, MediaType.Video, _authToken);

        var message = new Message
        {
            VideoMessage = new VideoMessage
            {
                Url = uploaded.Url,
                DirectPath = uploaded.DirectPath,
                Mimetype = mimetype,
                Caption = caption ?? "",
                Seconds = seconds,
                MediaKey = ByteString.CopyFrom(encrypted.MediaKey),
                FileLength = encrypted.FileLength,
                FileSha256 = ByteString.CopyFrom(encrypted.FileSha256),
                FileEncSha256 = ByteString.CopyFrom(encrypted.FileEncSha256),
                MediaKeyTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            }
        };

        return await _messageSender.SendMessage(to, message, options, isMedia: true);
    }

    public async Task<MessageInfo> SendAudio(Jid to, byte[] audioData, bool ptt = false, uint seconds = 0, string mimetype = "audio/ogg; codecs=opus", MessageOptions? options = null)
    {
        var encrypted = MediaHandler.EncryptMedia(audioData, MediaType.Audio);
        var uploaded = await MediaHandler.UploadMedia(encrypted.Ciphertext, MediaType.Audio, _authToken);

        var message = new Message
        {
            AudioMessage = new AudioMessage
            {
                Url = uploaded.Url,
                DirectPath = uploaded.DirectPath,
                Mimetype = mimetype,
                Ptt = ptt,
                Seconds = seconds,
                MediaKey = ByteString.CopyFrom(encrypted.MediaKey),
                FileLength = encrypted.FileLength,
                FileSha256 = ByteString.CopyFrom(encrypted.FileSha256),
                FileEncSha256 = ByteString.CopyFrom(encrypted.FileEncSha256),
                MediaKeyTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            }
        };

        return await _messageSender.SendMessage(to, message, options, isMedia: true);
    }

    public async Task<MessageInfo> SendDocument(Jid to, byte[] docData, string fileName, string mimetype = "application/octet-stream", string? caption = null, MessageOptions? options = null)
    {
        var encrypted = MediaHandler.EncryptMedia(docData, MediaType.Document);
        var uploaded = await MediaHandler.UploadMedia(encrypted.Ciphertext, MediaType.Document, _authToken);

        var message = new Message
        {
            DocumentMessage = new DocumentMessage
            {
                Url = uploaded.Url,
                DirectPath = uploaded.DirectPath,
                Mimetype = mimetype,
                FileName = fileName,
                Title = fileName,
                Caption = caption ?? "",
                MediaKey = ByteString.CopyFrom(encrypted.MediaKey),
                FileLength = encrypted.FileLength,
                FileSha256 = ByteString.CopyFrom(encrypted.FileSha256),
                FileEncSha256 = ByteString.CopyFrom(encrypted.FileEncSha256),
                MediaKeyTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            }
        };

        return await _messageSender.SendMessage(to, message, options, isMedia: true);
    }

    public async Task<MessageInfo> SendSticker(Jid to, byte[] stickerData, string mimetype = "image/webp", MessageOptions? options = null)
    {
        var encrypted = MediaHandler.EncryptMedia(stickerData, MediaType.Sticker);
        var uploaded = await MediaHandler.UploadMedia(encrypted.Ciphertext, MediaType.Sticker, _authToken);

        var message = new Message
        {
            StickerMessage = new StickerMessage
            {
                Url = uploaded.Url,
                DirectPath = uploaded.DirectPath,
                Mimetype = mimetype,
                MediaKey = ByteString.CopyFrom(encrypted.MediaKey),
                FileLength = encrypted.FileLength,
                FileSha256 = ByteString.CopyFrom(encrypted.FileSha256),
                FileEncSha256 = ByteString.CopyFrom(encrypted.FileEncSha256),
                MediaKeyTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            }
        };

        return await _messageSender.SendMessage(to, message, options, isMedia: true);
    }

    public static async Task<byte[]> DownloadImage(ImageMessage msg) =>
        await MediaHandler.DownloadMedia(msg.DirectPath, msg.MediaKey.ToByteArray(), MediaType.Image);

    public static async Task<byte[]> DownloadVideo(VideoMessage msg) =>
        await MediaHandler.DownloadMedia(msg.DirectPath, msg.MediaKey.ToByteArray(), MediaType.Video);

    public static async Task<byte[]> DownloadAudio(AudioMessage msg) =>
        await MediaHandler.DownloadMedia(msg.DirectPath, msg.MediaKey.ToByteArray(), MediaType.Audio);

    public static async Task<byte[]> DownloadDocument(DocumentMessage msg) =>
        await MediaHandler.DownloadMedia(msg.DirectPath, msg.MediaKey.ToByteArray(), MediaType.Document);

    private static byte[] GenerateThumbnail(byte[] imageData) =>
        imageData.Length > 1024 ? imageData[..1024] : imageData;
}
