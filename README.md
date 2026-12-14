# SplatterVault Voice (`com.splattervault.sdk.voice`)

In-house voice chat for SplatterVault games: push-to-talk by default, session, team and proximity channels,
lobby voice for your own home lobbies, positional audio, per-player volume and mute, blocks and reports, on Quest
(Android arm64) and Windows x64.

> **0.2.0 is a pilot release.** Delivered with the native libraries inside (`libsvvoice.so` for Quest,
> plus an Editor-only `svvoice.dll` for Play Mode on Windows; not a production Windows build). Quest only for
> players: don't ship a Windows player with the Editor library.

- **Unity 2021.3 LTS or newer.** Install with Package Manager → Add package from git URL:
  `https://github.com/splattervault/unity-sdk-voice.git#v0.2.0`, or in `Packages/manifest.json`:
  `"com.splattervault.sdk.voice": "https://github.com/splattervault/unity-sdk-voice.git#v0.2.0"`.
  This repository is the built release, native libraries included. More in
  [Documentation~/index.md](Documentation~/index.md). The core package `com.splattervault.sdk` is not required.
- **Native output by default:** voice plays through the plug-in's own low-latency stream and spatializer, so its
  latency doesn't depend on your Unity version or DSP buffer. Opt into `SvOutputMode.UnityMixer` to route voice
  through `AudioSource`s and your own spatializer and mixer.
- **Safety defaults:** push-to-talk; under-13 players get no voice (the grant is refused with `age_policy`) unless
  the game's `childVoice` setting is `listen_only`, and then they can only listen (enforced by the relay);
  SplatterVault never records; blocks are enforced by our relays both ways.
- **Native ABI 1.3:** asynchronous device starts (the outcome arrives as `SvVoice.AudioDeviceChanged`; each failure
  raises one `SvVoice.Error`), device statistics, the Windows loopback echo reference (picked per 10 ms block; the
  mixer effect or listener tap keeps feeding), headset-off handled separately from app pause, a microphone list
  before connecting, and on Android a failed microphone or output retried when an audio device is connected or
  removed. Older 1.x plug-ins still load with these off.

```csharp
string devicePublicKey = SvVoice.NewDeviceKey();            // send to your backend with the grant request
var grant = SvVoiceGrant.FromJson(await MyBackend.GetVoiceGrant(devicePublicKey));
await SvVoice.ConnectAsync(grant);
await SvVoice.JoinAsync(SvVoiceScope.Session);
SvVoice.SetListener(head);
SvVoice.SetPushToTalk(buttonHeld);                          // any thread
SvVoice.Muted = true;                                       // self-mute: nothing sent, others see IsSelfMuted
```

**Lobby voice** (rooms in your own home lobby, not tied to a SplatterVault game session): your backend asks for a
lobby grant (`{ "v": 1, "voiceKey": "svv1.…", "lobbyId": "home-1", "expiresAt": "…" }`) and the player joins
`SvVoiceScope.Lobby`. Move between grants with `SwitchGrantAsync`, calling `NewDeviceKey()` for every new grant:

```csharp
string key = SvVoice.NewDeviceKey();                        // while still in the lobby; send with the match request
await SvVoice.SwitchGrantAsync(SvVoiceGrant.FromJson(await MyBackend.GetMatchGrant(key)));
await SvVoice.JoinAsync(SvVoiceScope.Proximity);            // after the match: a new key, a new lobby grant, switch back
```

| Folder | Contents |
|---|---|
| `Runtime/` | `SvVoice` API, components (`SvVoiceSpeaker`, `SvVoiceListenerTap`), HTTP client, native bindings, plug-in folders |
| `Editor/` | link.xml via `IUnityLinkerProcessor`, Editor lifecycle (native shutdown on reload/play-mode exit), Gradle manifest check, package checks |
| `Tests/Editor/` | EditMode tests for the managed logic against a fake native layer and fake API |
| `Samples~/Quickstart` | Lobby → match → lobby with `SwitchGrantAsync`, push-to-talk (keyboard or XR button), mute/block/report panel |
| `Android~/` | Source and build script for `Runtime/Plugins/Android/SplatterVaultVoice.aar` (ignored by Unity) |

Licence: SplatterVault Voice SDK Pilot License (see `LICENSE.md`). Third-party components: `Third Party Notices.md`.
