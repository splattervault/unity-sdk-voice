# SplatterVault Voice for Unity

`com.splattervault.sdk.voice` adds in-house voice chat to SplatterVault games: push-to-talk (default), session,
team and proximity channels, lobby voice for your own home lobbies, positional audio, per-player volume and mute,
blocks and reports, on Quest (Android arm64). During the pilot the Windows x64 library is for the Editor only.

> **Status 0.2.0 (pilot):** the tarball ships `libsvvoice.so` for Quest and an **Editor-only** `svvoice.dll` so you
> can use Play Mode on Windows; it is a development build, not a production Windows release (no MSVC build,
> signing or hardening yet), so don't ship a PC player with it. The `audioplugin_svvoice` mixer effect is not
> included yet, so the echo reference uses the automatic `AudioListener` tap (section 6). The package
> manifest that comes with the tarball says exactly what was built, from which commit and with which toolchain.

## 1. Requirements

| | |
|---|---|
| Unity | **2021.3 LTS or newer** (2021.3 is the floor; tested against 2021.3.29f1 and 6000.0.34f1 reference assemblies) |
| Platforms with voice | Android arm64-v8a (Quest 2, 3, 3S, Pro; IL2CPP), Windows x64 Editor |
| Other platforms | Compile and run; voice fails safely with `native_load_failed` (macOS/Linux Editors, iOS, dedicated servers) |
| Scripting | Mono or IL2CPP; .NET Standard 2.1 API compatibility |
| Dependencies | `com.unity.nuget.newtonsoft-json` 3.2.1 (declared; resolves offline on 2021.3) and the built-in audio, IMGUI (for the Quickstart sample's panel), UnityWebRequest, AndroidJNI and XR modules |
| Core SDK | Not required. This package doesn't use the `com.splattervault.sdk` core package; add that one only if your game needs its session APIs |

## 2. Install (pilot)

During the pilot you get one file from SplatterVault, `com.splattervault.sdk.voice-0.2.0.tgz`, plus a `.sha256`
and a `.manifest.json`. Keep the tarball inside your project so every developer and build machine uses the same
binary:

1. Check the tarball's SHA-256 against the `.sha256` file.
2. Copy it into your project's `Packages/` folder, next to `manifest.json`, and commit it (or keep it in a tools
   folder of your repository and adjust the relative path below).
3. Add it to `Packages/manifest.json`. A `file:` path is relative to the `Packages/` folder:

```json
{
  "dependencies": {
    "com.splattervault.sdk.voice": "file:com.splattervault.sdk.voice-0.2.0.tgz"
  }
}
```

Unity resolves `com.unity.nuget.newtonsoft-json` and the built-in modules by itself. To update, replace the
tarball, change the version in the path, and restart the Editor (a loaded native plug-in can't be replaced).

The voice package has no dependency on the `com.splattervault.sdk` core package. If your game also uses that SDK
for sessions and credits, it's a separate install and they don't need to match versions.

The Editor warns once per session if Dissonance or Vivox is also in the project
(**Tools > SplatterVault > Voice > Run Package Checks** runs it again): two voice stacks mean two microphone users
and two echo cancellers, which fight. If you're moving from Vivox, keep the two from running at the same time and
remove Vivox once you've moved over.

## 3. How a player gets into voice

1. **Device key.** On the client, call `SvVoice.NewDeviceKey()` and send the returned public key to your
   backend along with the player's normal session (or lobby) request. The secret half never leaves native memory.
2. **Grant.** Your backend asks SplatterVault for the player's grant with a **voice-only org API key**
   (`org:issue_voice_grants`), passing each player's `devicePublicKey`, display name, team and age category, and
   hands each player **only their own** grant over your authenticated channel. A grant is for exactly one place:

   | Grant | Backend call | Grant JSON | Channels |
   |---|---|---|---|
   | Session (a SplatterVault game session) | `POST /organizations/{orgId}/voice/sessions/{sessionId}/grants` | `{ "v": 1, "voiceKey": "svv1.…", "sessionId": 98121, "expiresAt": "…" }` | `Proximity`, `Session`, `Team` (as granted) |
   | Lobby (your own home lobby, see below) | `POST /organizations/{orgId}/voice/lobbies/{lobbyId}/grants` | `{ "v": 1, "voiceKey": "svv1.…", "lobbyId": "home-1", "expiresAt": "…" }` | `Lobby` only |

   `SvVoiceGrant.FromJson` accepts exactly one of a positive `sessionId` or a `lobbyId` (a `sessionId` of 0 or
   null counts as absent; both or neither is `invalid_grant`). `SvVoiceGrant.FromParts(voiceKey, sessionId,
   expiresAt)` and `FromLobbyParts(voiceKey, lobbyId, expiresAt)` build one from separate fields. `IsLobby`,
   `LobbyId` and `SessionId` (0 for a lobby grant) say which kind it is.
3. **Connect and join.**

```csharp
using SplatterVault.Voice;

var grant = SvVoiceGrant.FromJson(grantJsonFromYourBackend);
await SvVoice.ConnectAsync(grant);                 // fetches relay, channels and policy from our API itself
await SvVoice.JoinAsync(SvVoiceScope.Session);     // flat "all chat"
await SvVoice.JoinAsync(SvVoiceScope.Team);        // team radio, if granted
SvVoice.SetListener(playerHead);                   // positions: once a frame, automatically
```

The grant carries nothing but the voice key: the client takes its relay address, channels and policy only from
its own HTTPS call to `POST /voice/token`, so a backend, game server or netcode that relays grants can't
redirect players or change their permissions. Every voice request is signed by the device key.

**One grant, one device key.** The first `POST /voice/token` binds the voice key to the device key that signed
it, and the API **revokes** a grant if a different device key ever signs for it (a leaked key). Device keys live
only in native memory, so a grant can't outlive them: after an app restart, an Editor domain reload or leaving
Play Mode, ask your backend for a **new grant** (with a new `NewDeviceKey()`). The package refuses to re-sign a
grant whose device key is gone (`invalid_grant`) instead of triggering that revocation. Reconnecting with the same
grant inside one run (after `DisconnectAsync`, an idle timeout or a network drop) reuses the same keys and is fine.
**Every new grant needs a new `NewDeviceKey()`,** including a second grant for the same lobby: the API revokes a
player's previous grant for a lobby when it issues them a new one.

### Lobby voice

Lobby voice is for players who are together somewhere that isn't a SplatterVault game session, typically your
game's home lobby on your own backend (for Paintball Playground, the MST master server's home lobby). The
`lobbyId` is yours: 1–64 ASCII characters of `A-Z a-z 0-9 _ . : -`, starting with a letter or digit,
case-sensitive. A lobby grant gets **one flat channel**, `SvVoiceScope.Lobby` (no proximity, session or team):

```csharp
await SvVoice.ConnectAsync(SvVoiceGrant.FromJson(lobbyGrantJson));
await SvVoice.JoinAsync(SvVoiceScope.Lobby);
```

`SvVoice.TransmitTo` reads `Lobby` on a lobby connection. The policy (push-to-talk default, open mic only where the
game's setting and the player's age allow it, under-13 players refused with `age_policy` unless the game allows
them listen-only) is the same as for sessions. Reports about
someone heard in a lobby are sent without a room scope. When the studio closes the lobby, or it closes for
idleness, voice stops with `lobby_closed` (fatal: the grant is dead; ask your backend for a new lobby grant if the
player is still in the lobby). `SvVoiceScope.Lobby` exists only in the package: the relay token carries the lobby
channel as a party-scope channel, and the package names it from the API's token response.

### Switching grants: lobby → match → lobby

A player usually goes from the lobby into a match and back. Use `SvVoice.SwitchGrantAsync(grant, options, ct)`:

```csharp
// In the lobby, when matchmaking finds a match: a new device key goes with the match request.
string key = SvVoice.NewDeviceKey();                  // voice keeps talking in the lobby on its own key
var matchGrant = SvVoiceGrant.FromJson(await MyBackend.JoinMatch(key));
await SvVoice.SwitchGrantAsync(matchGrant);
await SvVoice.JoinAsync(SvVoiceScope.Proximity);
await SvVoice.JoinAsync(SvVoiceScope.Team);           // if granted

// After the match: the first lobby grant is finished, so a new key and a new lobby grant.
key = SvVoice.NewDeviceKey();
var lobbyGrant = SvVoiceGrant.FromJson(await MyBackend.ReturnToLobby(key));
await SvVoice.SwitchGrantAsync(lobbyGrant);
await SvVoice.JoinAsync(SvVoiceScope.Lobby);
```

`SwitchGrantAsync`:

- **Leaves the current grant properly**, exactly as `DisconnectAsync` does: the relay is told, then the API
  (`POST /voice/leave`, signed with the current grant's device key).
- **Connects with the new grant using the device key from your latest `NewDeviceKey()`** (call it while still
  connected, and send it to your backend for the new grant). Without a `NewDeviceKey()` call it makes a fresh key,
  which the first token request binds. The switch takes that key when it starts, so a `NewDeviceKey()` call while
  it runs makes a key for the grant after this one.
- **Finishes the grant it leaves:** its device key is destroyed, so that grant is refused locally from then on
  (`invalid_grant`). Handing in the grant already in use is refused too (`invalid_grant`, nothing changes).
- **Doesn't carry joined channels over** (a lobby grant has only `Lobby`; a session grant has `Proximity`,
  `Session`, `Team`): call `JoinAsync` after it completes.
- **Keeps your settings:** `OutputMode`, `OutputVolume`, `Muted`, `Deafened`, `TransmitMode` and an explicit `TransmitTo`,
  push-to-talk state, and per-player mutes and volumes.
- **Keeps the previous connection's options** when `options` is null (API URL, log sink, echo reference, timeouts),
  so a staging setup stays on staging. Pass options to change them. (`ConnectAsync` with null options uses the
  defaults.)
- **Reports `Connecting` for the whole switch**, never `Disconnected` in between, then `Connected`; if the new
  grant can't connect, `Failed` or `Disconnected` exactly as `ConnectAsync` would. Anything still in flight for the
  old grant (a token refresh, a reconnect, a late relay event) is dropped. `DisconnectAsync` during a switch
  cancels it (`cancelled`).

`ConnectAsync` with a different grant while connected also leaves the current one first, but `SwitchGrantAsync`
is the clearer call for moving between grants.

`ConnectAsync` doesn't open the microphone. Capture and echo cancellation start when the first channel you may
speak on is joined, so the canceller has converged before the first push-to-talk. With no channel joined for the
policy's `idleDisconnectSeconds` (default 60), the connection closes; the next `JoinAsync` reconnects.

## 4. Push-to-talk, open mic, listen-only

- `SvVoice.TransmitMode` is **`PushToTalk` by default** everywhere. Call `SvVoice.SetPushToTalk(true/false)`
  from your input code (safe from any thread). The Quickstart sample binds a key and an XR controller button.
- `OpenMic` is refused unless the policy allows it (`policy.openMicAllowed`), and is a client-side default:
  only `speak=false` is enforced by the relay.
- `SvVoice.TransmitTo` picks the channel you talk on (for example `Team` while a radio button is held). Until you
  set it, it follows the grant: the first channel you may speak on of `Proximity`, `Lobby`, `Session`, `Party`,
  `Team` (so `Proximity` on a session grant, `Lobby` on a lobby grant). If that channel isn't joined, voice goes to
  the first joined channel you may speak on. A value you set is kept across reconnects and switches.
- **Listen-only:** with no microphone permission, `speak=false` (enforced by the relay) or observers, players still
  hear; `TransmitMode` reads `Off`. Under-13 (`CH`) players get no voice by default: the grant is refused with
  `age_policy`. With the game's `childVoice` setting at `listen_only` they can hear but never speak, and the
  package never captures audio for them.
- `SvVoice.Muted` is self-mute: nothing you say is sent, whatever `TransmitMode` or push-to-talk say, and other
  players see it as `SvVoiceParticipant.IsSelfMuted`. The microphone and echo cancellation keep running, so
  unmuting is instant (the headset shows the mic in use); `TransmitMode = Off` releases the microphone but tells
  nobody. Kept across reconnects and `SwitchGrantAsync`.
- `SvVoice.Deafened` stops all received voice.

## 5. Output modes

| Mode | What it does | Latency |
|---|---|---|
| `SvOutputMode.Native` (default) | Our plug-in decodes, spatializes (Steam Audio HRTF or panning) and plays voice through its **own** low-latency stream (AAudio/Oboe on Quest, WASAPI shared mode on Windows), beside Unity's. Follows `AudioListener.volume`/`pause` unless `FollowAudioListener` is off. | Independent of your Unity version and DSP buffer |
| `SvOutputMode.UnityMixer` | Each speaker plays through an `AudioSource` on its `SvVoiceSpeaker`, so **your** spatializer, reverb zones and mixer effects apply. One native pull per speaker per audio block. | Bound by Unity's DSP buffer (on 2021.3 typically ~70 ms more) |

Set `SvVoice.OutputMode` **before** `ConnectAsync`.

**Positions.** `SvVoice.SetListener(headTransform)` (else the active `AudioListener`), and either
`SvVoice.BindSpeaker(participantIdOrGameRef, mouthTransform)` or an `SvVoiceSpeaker` component on each avatar
(`GameRef` = your netcode player id, which your backend put in the grant). Poses are sent once a frame from
`Application.onBeforeRender`, so they carry the latest XR head pose.

In Unity-mixer mode with **no spatializer plug-in**, `SvVoiceSpeaker` plays an all-ones looping clip and
multiplies voice into it, because Unity's built-in panner ignores spatial blend for audio made in
`OnAudioFilterRead`. Your output sample rate must be a multiple of 100 Hz (48000 is); the package warns otherwise.

## 6. Echo cancellation reference

The canceller must hear what your game plays. Voice we play ourselves is an exact reference. For the game's own
audio:

- **Windows (1.3 plug-in):** while the microphone runs, the canceller can hear the output device's loopback:
  everything it plays (game, voice, other apps), whether or not it goes through Unity's mixer. The plug-in decides
  every 10 ms block: it uses the loopback while it taps the default output device Unity plays to, voice plays there
  too, and sound is playing (`GameReference` reads `Loopback`); otherwise it uses the mixer effect or the tap below.
  Those keep feeding all along (the plug-in drops their blocks while the loopback is in use), so the switch back is
  seamless; the missing-effect warning is not logged while the loopback is in use.
  `SvVoiceOptions.UseLoopbackEchoReference = false` turns it off; `ListenerTap` and `Off` never use it.
- **Preferred:** the native mixer effect **"SvVoice Echo Reference"** (`audioplugin_svvoice`) at the **end** of
  your root (Master) `AudioMixer` group's effects. No managed code on the audio thread, so no garbage-collection
  stalls. It only hears audio routed through that mixer.
- **Fallback:** `SvVoiceListenerTap` on the `AudioListener`. It hears the final mix, but runs managed code on the
  audio thread. In `Auto` and `MixerEffect` mode voice checks about twice a second whether the effect is feeding
  the canceller; if it isn't (effect missing, plug-in not loaded, game audio bypassing the mixer, or a plug-in
  older than ABI 1.1), the tap is added automatically. `MixerEffect` mode also logs a warning once.
- `SvVoiceOptions.EchoReference = Off` for headphone-only games.
- `SvVoice.Stats.GameReference` says which source is in use. A 1.2 plug-in resamples the reference from any
  output rate between 16000 and 192000 Hz; a 1.0/1.1 plug-in needs **48000 Hz** (44100 Hz is common on Windows).
  At a rate the plug-in can't use, voice raises `echo_reference_unavailable` once and `GameReference` reads
  `UnsupportedSampleRate`; voice still works, but game sound from speakers isn't cancelled.

## 7. Safety

- Push-to-talk by default; under-13 players are refused (`age_policy`) unless the game's `childVoice` setting is
  `listen_only`, and then the relay enforces listen-only; SplatterVault never records.
- `SvVoice.SetLocalMute(id, true)`, `SvVoice.SetVolume(id, v)` and `SvVoice.Deafened` are local and immediate.
- `await SvVoice.SetBlockedAsync(id, true)` stores the block with us; our relays enforce it **both ways** from the
  next admission without telling the other player.
- `await SvVoice.ReportAsync(id, SvReportReason.Harassment, note)` files a report to the studio's queue; only
  against someone who shared a room, within 24 hours. The receipt's `Status` is `received`; report ids are not
  shown to the reporter. `SvVoice.RecentSpeakers` (last 10 minutes) feeds report pickers, including
  Meta's report button (VRC.Content.3).
- `SvVoice.Participants` is the relay's roster: everyone who can hear. Observers are flagged. Call
  `SvVoice.SetInGamePlayers(gameRefs)` and anyone not in your game is marked `NotInGame`.

## 8. Quest and Android

- **Permissions.** The package's `SplatterVaultVoice.aar` adds `RECORD_AUDIO`, `WAKE_LOCK` and
  `ACCESS_WIFI_STATE`, and declares the microphone as not required. It **never** adds `BLUETOOTH`/
  `BLUETOOTH_CONNECT` (Meta review). The package never references `UnityEngine.Microphone`, which would make
  Unity add `BLUETOOTH`. A Gradle-time check warns if your manifest removes `RECORD_AUDIO` or something else adds
  Bluetooth.
- **Asking.** By default the permission is requested when the first speak-enabled channel is joined. To show
  your own explanation first, set `SvVoiceOptions.RequestMicPermissionOnJoin = false` and call
  `await SvVoice.RequestMicPermissionAsync()` yourself. It never loops: after "don't ask again" or a second
  denial it returns `DeniedPermanently` without prompting; send the player to system settings.
- **System contention.** Meta AI and party chat can silence app microphones. The package raises
  `mic_silenced_by_system` and keeps the session; `SvVoice.SetInputFocus(false)` (wire it to
  `OVRManager.InputFocusLost` or your OpenXR session state) stops sending and ducks voice.
- **Recording indicator.** Capture runs while connected to a speak-enabled channel, so the system's microphone
  indicator stays on; push-to-talk gates only what is sent.
- **Wi-Fi.** While connected, the package holds Android's low-latency Wi-Fi lock (API 29+, foreground only).
- **Pause.** App backgrounded: capture and output stop, the Wi-Fi lock is released, and they restart on resume.
  **Headset off** (XR `userPresence`, which voice follows itself in players, or `SvVoice.SetHeadsetWorn(false)`
  wired to `OVRManager.HMDUnmounted`): the microphone and output are released and nothing is sent until it is back on. With
  a 1.3 plug-in these are two separate signals, so putting the headset back on never resumes a paused app.
- **Player settings.** IL2CPP, ARM64, minimum API level 29 or higher (Quest). Both the classic Activity and
  GameActivity entry points are supported.

## 9. Editor

- The native DLL loads on the **first connect**, not on Editor start, and every native thread stops before an
  assembly reload, on leaving Play Mode and on quit. A loaded DLL can't be replaced until the Editor restarts;
  if the DLL and the C# code disagree, the error says to restart.
- The Game view's mute button and Editor pause apply to voice output.
- Enter Play Mode Options (no domain reload) are supported: statics reset on entering Play Mode.

## 10. Errors

`SvVoice.Error` events and `SvVoiceException.Code` use stable strings: `voice_disabled`,
`mic_permission_denied`, `mic_silenced_by_system`, `voice_key_revoked`, `capacity_reached`, `age_policy`,
`team_not_assigned`, `rate_limited`, `package_too_old`, `native_load_failed`, plus `invalid_grant`,
`grant_expired`, `channel_not_granted`, `kicked`, `voice_payment_required`, `network_error`, `timeout`,
`relay_unreachable`, `token_rejected`, `session_ended`, `lobby_closed`, `lobby_full`, `audio_device_error`,
`not_connected`, `open_mic_not_allowed`, `connection_replaced`, `cancelled`. `session_ended` and `lobby_closed` are
fatal: the grant is finished (the session ended; the lobby was closed by the studio or for idleness). Other API
refusals pass through with the API's own stable code (for example `static_key_mismatch`, `block_limit_reached`,
`cannot_block_self`). `IsFatal` tells you whether voice stopped (State `Failed`) or will recover by itself.

**Full.** `capacity_reached` (no relay can take the player; `SvVoiceError.Reason` may say `lobby_limit` or
`no_room_set_relay`) and `lobby_full` (a lobby grant whose seat was given away while the player was gone, and the
lobby is at its participant limit) are not fatal and the grant stays valid. `ConnectAsync` and `JoinAsync` throw
them and leave voice `Disconnected`: show "voice is full" and try again in a few seconds or when someone leaves.
A reconnect that hits them asks again at most every 5 s and, after 8 tries (under 2 minutes), stops with State
`Failed` and that code.

**Audio devices (1.3 plug-in).** Opening a device can take a second (the Oculus virtual microphone, an idle HDMI
output), so starting the microphone or the output is asynchronous: `ConnectAsync`, `JoinAsync` and the transmit
settings return as soon as the start is accepted, and `SvVoice.AudioDeviceChanged` reports the outcome, `Started`
(reason `None`, or `Paused` when it was started while the app was paused or the headset off and opened on resume)
or `Failed`. Every failure raises exactly one `SvVoice.Error`: `mic_permission_denied` when the system refused the
microphone (Windows privacy settings, Android `RECORD_AUDIO`), otherwise `audio_device_error`, whether the open
failed at once or later. A lost stream reopens by itself: `Reopening`, then `Started` with the reason (watchdog,
reopened, the Windows default device changed). A failed stream is tried again when the app regains focus (and, if
it had opened before, on resume). On Android it is also tried again when an audio device is connected or removed:
while a stream voice wants is failed, the package reads the system's device list every 2 s and reports a change to
the plug-in once, which `AudioDeviceChanged` shows as `Reopening` with reason `RouteChanged`; nothing is read while
audio is healthy, or while the app is paused or the headset off (the resume retries instead). `Stats.DeviceFlags`
shows `InputStarting` / `OutputStarting` until the outcome; `InputPresetFallback` (logged once) means Android gave the microphone the
VoiceRecognition preset instead of Unprocessed (more input latency on Quest). `SvVoice.InputDevices` works before
`ConnectAsync`, for a device picker in your menu (Android lists only the system default);
`SvVoice.SetInputDeviceAsync` completes once the restarted microphone reports `Started` or `Failed` (at most
5 s; at once when the microphone isn't running). `CaptureRunning` / `OutputRunning` in `Stats` mean the stream is
wanted (started, starting, paused or failed and waiting for a retry).

## 11. Latency notes

Estimates until measured on hardware (voice-design §6.2), one Quest to another in the same region:

| Path | p50 mouth-to-ear |
|---|---|
| Native output, 20 ms frames (0.1.x default) | ~115–145 ms |
| Native output, 10 ms frames (later, clean links) | ~95–120 ms |
| Unity-mixer mode on 2021.3 at "Good latency" | ~185–220 ms |

The native path removes Unity's mixer buffer from voice, so a 2021.3 game gets the same voice latency as a
Unity 6 game. In Unity-mixer mode, lower Unity's DSP buffer (**Project Settings > Audio > DSP Buffer Size: Best
latency**) to cut it. `SvVoice.Stats` reports measured mouth-to-ear on the native path, jitter-buffer delay,
loss and round-trip time. With a 1.3 plug-in it also has the platform device counters: output underruns and
microphone overruns, reopens, `InputDigitalSilenceMs` (the system feeding exact silence), burst and buffer sizes,
and `DeviceFlags` (open, starting, low-latency path, hardware timestamps, paused, headset removed, reopening,
failed, loopback, Android preset fallback).

## 12. Threading

All `SvVoice` members are main-thread only, except `SetPushToTalk` (any thread) and `Stats` (a struct copy).
Events are raised on the main thread from a hidden runner during `Update`. `async` calls resume on the main
thread through Unity's synchronization context.
