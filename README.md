<p align="center">
  <img src="core/public/logo.svg" alt="Wap" width="200" />
</p>

<h1 align="center">Wap</h1>

<p align="center">WhatsApp Web API client library for .NET.</p>

Connects directly to WhatsApp Web via WebSocket, implementing the full protocol stack: Noise handshake, Signal Protocol (Double Ratchet + Sender Key), binary XML encoding, and end-to-end encrypted messaging.

> **Disclaimer:** This project is not affiliated with WhatsApp or Meta. Using this library may violate WhatsApp's Terms of Service. Use at your own risk.

## Features

- Full Noise_XX handshake with protobuf-wrapped `ClientPayload` and certificate validation
- Signal Protocol (X3DH, Double Ratchet, Sender Key for groups)
- Ed25519 signing with Curve25519 identity key derivation
- QR Code and Pairing Code authentication with automatic ref fetch
- Multi-device message fanout (encrypts per-device)
- Sender Key distribution for group messaging
- Pre-key upload and management (`PreKeyManager` auto-wired)
- Automatic session establishment via `usync` pre-key bundle fetch
- Send/receive text, image, video, audio, document, sticker, contact, location, reaction
- End-to-end encrypted media upload/download
- Group management (create, invite, promote, demote, settings)
- Chat operations (typing, presence, archive, pin, mute, block)
- Newsletters and Communities
- Business profile and catalog
- App State Sync (contacts, chat actions, push names)
- History sync
- Auto-reconnect with exponential backoff
- Auto-save credentials on login and key updates
- Link preview generation
- Identity change detection
- File-based session persistence
- Thread-safe event emitter and concurrent data structures

## Requirements

- .NET 8.0+
- NuGet packages: `Google.Protobuf`, `Grpc.Tools`, `Sodium.Core`, `QRCoder`

## Installation

```bash
dotnet add package Wap --version 2.0.0
```

Or from source:

```bash
git clone https://github.com/mathsukamura/wap.git
cd wap
dotnet restore
dotnet build
```

## Quick Start

```csharp
using Wap;
using Wap.Types;

var client = await WapClient.CreateAsync(authFolder: "./auth_session");

client.OnConnectionUpdate(update =>
{
    Console.WriteLine($"Connection: {update.Connection}");
});

client.OnMessage(msg =>
{
    Console.WriteLine($"{msg.Sender}: {msg.TextContent}");
});

await client.ConnectAsync();

var jid = Jid.Parse("5511999999999@s.whatsapp.net");
await client.SendTextAsync(jid, "Hello from Wap!");
```

## Sending Messages

```csharp
// Text
await client.SendTextAsync(jid, "Hello!");

// Reaction (fromMe: true if reacting to own message)
await client.SendReactionAsync(jid, messageId, "\ud83d\udc4d", fromMe: false);

// Location
await client.SendLocationAsync(jid, -23.55, -46.63, "São Paulo");

// Contact
await client.SendContactAsync(jid, "John", "BEGIN:VCARD\nVERSION:3.0\nFN:John\nEND:VCARD");
```

## Sending Media

```csharp
// Image
var imgBytes = await File.ReadAllBytesAsync("photo.jpg");
await client.SendImageAsync(jid, imgBytes, "check this out");

// Video
var vidBytes = await File.ReadAllBytesAsync("clip.mp4");
await client.SendVideoAsync(jid, vidBytes);

// Audio (voice note)
var audioBytes = await File.ReadAllBytesAsync("voice.ogg");
await client.SendAudioAsync(jid, audioBytes, ptt: true);

// Document
var docBytes = await File.ReadAllBytesAsync("report.pdf");
await client.SendDocumentAsync(jid, docBytes, "report.pdf");

// Sticker
var stickerBytes = await File.ReadAllBytesAsync("sticker.webp");
await client.SendStickerAsync(jid, stickerBytes);
```

## Downloading Media

```csharp
client.OnMessage(async msg =>
{
    if (msg.Message.ImageMessage != null)
    {
        var bytes = await client.DownloadImageAsync(msg.Message.ImageMessage);
        await File.WriteAllBytesAsync("received.jpg", bytes);
    }
});
```

## Groups

```csharp
// Create
var group = await client.Groups.CreateGroupAsync("My Group", [jid1, jid2]);

// Metadata
var meta = await client.Groups.GetGroupMetadataAsync(groupJid);

// Participants
await client.Groups.AddParticipantsAsync(groupJid, [newMember]);
await client.Groups.PromoteParticipantsAsync(groupJid, [admin]);
await client.Groups.RemoveParticipantsAsync(groupJid, [member]);

// Settings
await client.Groups.UpdateGroupSubjectAsync(groupJid, "New Name");
await client.Groups.UpdateGroupDescriptionAsync(groupJid, "New description");
await client.Groups.UpdateGroupSettingsAsync(groupJid, GroupSetting.Announcement, true);

// Invite
var code = await client.Groups.GetInviteCodeAsync(groupJid);
await client.Groups.JoinGroupViaInviteAsync(code);
```

## Chat Operations

```csharp
await client.Chats.SendTyping(jid);
await client.Chats.SendRecordingPresence(jid);
await client.Chats.ArchiveChat(jid);
await client.Chats.PinChat(jid);
await client.Chats.MuteChat(jid);
await client.Chats.BlockUserAsync(jid);
await client.Chats.UpdateProfileStatusAsync("Busy");
await client.Chats.UpdateProfileNameAsync("My Name");

var blocked = await client.Chats.GetBlockListAsync();
var status = await client.Chats.GetStatusAsync(jid);
```

## Newsletters & Communities

```csharp
// Newsletters
var newsletter = await client.Channels.CreateNewsletterAsync("My Channel", "Description");
var subscribed = await client.Channels.GetSubscribedNewslettersAsync();
var results = await client.Channels.SearchNewslettersAsync("tech");
await client.Channels.SubscribeNewsletterAsync(newsletterJid);

// Communities
var community = await client.Channels.CreateCommunityAsync("My Community");
var groups = await client.Channels.GetCommunityGroupsAsync(communityJid);
await client.Channels.LinkGroupToCommunityAsync(communityJid, groupJid);
```

## Events

```csharp
client.OnConnectionUpdate(update => { });
client.OnMessage(msg => { });
client.OnReceipt(node => { });
client.OnDecryptionError((msgId, ex) => { });
client.OnHistorySync(data => { });
client.OnIdentityChanged(evt => { });
```

## Project Structure

```
core/
├── Auth/            QR Code and Pairing Code authentication
├── Crypto/          Curve25519, AES-CTR/CBC/GCM, HMAC, HKDF, Ed25519, Noise Protocol
├── Proto/           Protobuf definitions (handshake, client payload, messages, device identity)
├── Signal/          Signal Protocol (Double Ratchet, X3DH, Sender Key, PreKey management)
├── Socket/          WebSocket, message layers, multi-device fanout, media, groups, chats, channels, business
├── Store/           File-based credential and key persistence
├── Sync/            App State Sync (LTHash, mutations, patches)
├── Types/           Core types (JID, events, config, binary nodes)
├── WABinary/        WhatsApp binary XML encoder/decoder (single + double-byte token dictionaries)
└── WapClient.cs     Main entry point
```

## How It Works

1. Opens a WebSocket to WhatsApp Web
2. Performs Noise_XX handshake (Curve25519 ECDH + AES-256-GCM) with protobuf-wrapped messages
3. Sends `ClientPayload` with device registration data (identity key, signed pre-key, registration ID)
4. Authenticates via QR Code or Pairing Code
5. Uploads pre-keys to the server for session establishment
6. All frames encrypted with AES-256-GCM over Noise transport
7. Messages encoded in WhatsApp's proprietary binary XML format
8. Payloads serialized as Protocol Buffers
9. End-to-end encryption via Signal Protocol (per-device Double Ratchet for 1:1, Sender Key for groups)
10. Automatic `usync` queries to fetch recipient pre-key bundles before first message
11. Multi-device fanout: encrypts separately for each of the recipient's devices

## What's New in 2.0.0

- **Correct AES-CTR implementation** (was using AES-CFB)
- **Ed25519 signing key** with proper Curve25519 derivation for Signal identity
- **Protobuf-wrapped Noise handshake** (`HandshakeMessage` + `ClientPayload`)
- **Automatic QR flow** with server ref fetch
- **Pre-key upload** via `PreKeyManager` (auto-wired on connection)
- **`usync` pre-key bundle fetch** for automatic session establishment
- **Multi-device message fanout** (encrypts for all recipient devices)
- **Sender Key distribution** for group messages
- **Double-byte WABinary token dictionaries** (768 additional protocol tokens)
- **Thread-safe internals** (`ConcurrentDictionary`, `Interlocked`, lock-based event emitter)
- **Auto-save credentials** on login, pre-key upload, and connection events
- **Fixed resource leaks** (`IAsyncDisposable`, scope management, `HttpClient` reuse)
- **Fixed fire-and-forget tasks** (all background errors are now caught and reported)

## Contributing

Pull requests are welcome. For major changes, open an issue first.

## License

[MIT](LICENSE)
