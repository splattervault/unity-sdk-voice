# Changelog

All notable changes to `com.splattervault.sdk.voice` are listed here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the package uses [Semantic Versioning](https://semver.org/).

## [0.2.0] - Unreleased

### Pilot packaging
- Delivered as a tarball with `libsvvoice.so` (Quest) and an Editor-only `svvoice.dll` (not a production Windows
  build); see `voice-client/tools/release/README.md`. The `audioplugin_svvoice` mixer effect isn't included yet.
- The Editor check no longer asks for the `com.splattervault.sdk` core package (nothing in this package uses
  it), and it now also warns when Vivox is in the project.
- Install docs describe the tarball install; the old `splattervault/unity-sdk*.git` URLs are gone.
- Declares `com.unity.modules.imgui`: the Quickstart sample's panel didn't compile in a project without that module.
- `svvoice.dll` is imported for the Editor only: a Win64 player build no longer picks up the development DLL, and
  `ConnectAsync` there fails with `native_load_failed`.

Lobby voice: voice rooms that aren't tied to a SplatterVault game session, for studios whose home lobby lives on
their own backend, and a clean way to move a player lobby → match → lobby.

### Added
- `SvVoice.Muted` (self-mute): stops sending and shows in the roster (`SvVoiceParticipant.IsSelfMuted`, including
  `SvVoice.Self`) while the microphone and echo cancellation keep running. Works before connecting and is kept
  across reconnects and `SwitchGrantAsync`, like `Deafened`.
- Lobby grants: `{ "v": 1, "voiceKey": "svv1.…", "lobbyId": "home-1", "expiresAt": "…" }`, minted by your backend
  through `POST /organizations/{orgId}/voice/lobbies/{lobbyId}/grants`. `SvVoiceGrant.LobbyId`, `IsLobby` and
  `FromLobbyParts(voiceKey, lobbyId, expiresAtUtc)`; `SessionId` is 0 for a lobby grant. `FromJson` accepts exactly
  one of a positive `sessionId` or a `lobbyId` (`^[A-Za-z0-9][A-Za-z0-9_.:-]{0,63}$`); both, neither or a bad lobby id
  is `invalid_grant`.
- `SvVoiceScope.Lobby` (5): the one flat channel of a lobby grant, named `"lobby"` in the API's token response
  (the relay token carries it as a party-scope channel). The token response's additive `lobbyId` is read and
  cross-checked against the grant (a mismatch is logged).
- `SvVoice.SwitchGrantAsync(grant, options = null, ct = default)`: leaves the current grant exactly as
  `DisconnectAsync` does (relay LEAVE, `POST /voice/leave` signed with the current device key), then connects with
  the new grant using the key from the latest `NewDeviceKey()` (taken when the switch starts) or a fresh key.
  Settings carry over, joined channels don't, null options keep the previous connection's options, `StateChanged`
  reports `Connecting` throughout (no `Disconnected` in between), the left grant is retired with its device key,
  and handing in the grant already in use throws `invalid_grant`.
- `lobby_closed` error code (`SvVoiceErrorCodes.LobbyClosed`), fatal like `session_ended`: from `POST /voice/token`,
  and when the relay ends the room (`SESSION_ENDED`) on a lobby connection.
- `lobby_full` error code (`SvVoiceErrorCodes.LobbyFull`, the API's 503 `voice_lobby_full`): a lobby grant whose seat
  was given away while the player was gone, with the lobby at its participant limit. Not fatal, like
  `capacity_reached`: `ConnectAsync` / `JoinAsync` throw it and leave voice `Disconnected` (the grant stays valid).
  A reconnect that gets `lobby_full` or `capacity_reached` asks again at most every 5 s and, after its 8 tries, fails
  with that code instead of `relay_unreachable`.
- `SvVoiceError.Reason`: the API's detail next to the code when it gives one (`capacity_reached` for a lobby:
  `lobby_limit` or `no_room_set_relay`); also appended to the message.
- Native ABI 1.3 bindings (platform device layer). Any ABI 1 plug-in still loads; with an older one these stay off
  and the new native fields are not read (they report 0):
  - `SvVoiceStats.DeviceOutputXruns`, `DeviceInputXruns`, `DeviceReopens`, `InputDigitalSilenceMs`,
    `OutputBurstFrames`, `OutputBufferFrames`, `InputBurstFrames` and `DeviceFlags` (`[Flags] SvAudioDeviceFlags`,
    including `OutputStarting` / `InputStarting` until a start's outcome arrives and Android's
    `InputPresetFallback`, which is also logged once as a warning).
  - `SvVoice.AudioDeviceChanged` (`SvAudioDeviceEvent`: `IsInput`, `State`, `Reason`, `PlatformCode`, `Route`), with
    `SvAudioDeviceState`, `SvAudioDeviceReason` (watchdog, paused, reopened, default device changed, route changed,
    platform error; values 0-5 are native's, `PlatformError` is 100) and `SvAudioRoute` (the route of a
    `RouteChanged` event, read from the event's flags).
  - On Android, a microphone or output stream that native has given up on recovers when an audio device is connected
    or removed, instead of waiting for a resume or for focus. While a stream voice wants is failed, the package reads
    `AudioManager.getDevices` every 2 s; a change against the list at the time of the failure is reported to native
    once (`SV_PLATFORM_ROUTE_CHANGED`, with the route of what appeared), and a start that failed at once is started
    again. `AudioDeviceChanged` shows it as `Reopening` with reason `RouteChanged`. Nothing is read while audio is
    healthy, and normal route changes stay inside native as before.
  - Asynchronous device starts (svvoice.h "DEVICE START CONTRACT"): starting the microphone or voice output returns
    once native accepted it, and `AudioDeviceChanged` brings the outcome (`Started`, or `Failed`); a start made while
    the app is paused or the headset is off reports `Started` with reason `Paused` on resume. Each failed start
    raises exactly one `SvVoice.Error`, from native's `SV_EVENT_ERROR`, whether the open failed within the call's
    ~30 ms or later (the start's return value is never raised when native reports it). A start that failed at once
    is not wanted natively; voice starts it again when the app regains focus. `SvVoice.SetInputDeviceAsync` completes
    when the restarted microphone reports `Started` or `Failed` (at most 5 s; at once when it isn't running).
  - Windows loopback echo reference: `SvGameReferenceState.Loopback` and `SvVoiceOptions.UseLoopbackEchoReference`
    (default true; `Auto`/`MixerEffect` only). Native picks the loopback per 10 ms block while it is in use (it taps
    the default output device Unity plays to, voice plays there too, sound is playing); the mixer effect or the
    AudioListener tap keeps feeding all along, so native falls back to it at once. `GameReference` reads `Loopback`
    and no missing-reference warning is logged while the loopback is in use.
  - `SvVoice.SetHeadsetWorn(bool)`, and in players the runner follows XR `CommonUsages.userPresence`: headset off reaches
    native separately from app pause, so putting the headset back on never resumes a paused app (with a 1.2 plug-in
    it is folded into the app pause instead).
  - `SvVoice.InputDevices` lists the platform's microphones before `ConnectAsync`; Android's own "System default"
    entry is `SvAudioDevice.SystemDefault`.

### Changed
- Tearing voice down without `DisconnectAsync` (domain reload, leaving Play Mode, application quit) now sends the
  relay a best-effort LEAVE from the native library, so other players see the person go at once instead of after the
  relay's timeouts. It never holds up the teardown and changes no native API.
- With a 1.3 plug-in, a device that fails raises one error, from native's error event: `mic_permission_denied`
  when the system refused the microphone (Windows privacy settings, Android `RECORD_AUDIO`), else
  `audio_device_error`. A stream that had been accepted stays wanted (`CaptureRunning` stays true) and is retried by
  starting it again when the app regains focus (native also retries it on resume and route changes). Older plug-ins
  keep raising `audio_device_error` from the device event (also for a start that failed: never twice).
- The microphone permission reaches native as soon as the client exists, on every platform and Android API level:
  Android's "not granted yet" counts as denied (needed by 1.3 on Android 10/11, which can't ask the permission
  manager).
- `TransmitTo`, until the game sets it, follows the grant: the first speakable granted channel of Proximity, Lobby,
  Session, Party, Team (Lobby on a lobby grant; still Proximity on a usual session grant).
- `ConnectAsync` with a different grant while connected now reports `Connecting` while it leaves the old grant
  (it reported `Disconnected` in between), ignores the old connection's late events and timers meanwhile, and throws
  `cancelled` if `DisconnectAsync` or another connect runs during that leave. A bad `ApiBaseUrl` is now refused before
  the current grant is left.
- Reports about someone heard only in a lobby room are sent without a `scope` (the API takes proximity, session or
  team, or none).

## [0.1.0] - Unreleased

First scaffold of the voice package. Not for production: the native libraries are not yet built and the
voice API routes are still in development.

### Added
- `SvVoice` static API: connect from a voice grant, join and leave session/team/proximity channels,
  push-to-talk (default), open mic and off, deafen, output mode (native or Unity mixer), listener and speaker
  poses, per-player volume, local mute, block, report, recent speakers, input devices, microphone permission,
  connection state, stats and main-thread events.
- `SvVoiceRunner` (hidden; created on demand): polls native events once a frame, feeds poses from
  `Application.onBeforeRender`, mirrors `AudioListener.volume`/`pause` and the Editor's Game-view mute, and
  handles pause and focus.
- `SvVoiceSpeaker` component (positions a speaker; in Unity-mixer mode plays the voice through an `AudioSource`
  with one native pull per audio block) and `SvVoiceListenerTap` (echo-reference fallback on the `AudioListener`).
- Small UnityWebRequest HTTP client for `POST /voice/token`, `POST /voice/leave`, `PUT`/`DELETE /voice/blocks/:id`
  and `POST /voice/reports`, every request signed by the per-session device key held in native memory
  (`X-SV-Voice-Timestamp`, `X-SV-Voice-Device-Key`, `X-SV-Voice-Signature`, as defined by the API's
  `voiceRequestSignature.ts`), with clock-skew correction from the `Date` header and a one-time re-sign.
- A grant is never re-signed by a second device key (the API would revoke it): same-grant reconnects reuse the
  native client's keys, and a grant whose keys were lost to a shutdown is refused locally with `invalid_grant`.
- Android: `SplatterVaultVoice.aar` declaring `RECORD_AUDIO`, `WAKE_LOCK` and `ACCESS_WIFI_STATE` (never
  Bluetooth); runtime permission flow that never loops; low-latency Wi-Fi lock; silenced-capture detection.
- Editor: link.xml through `IUnityLinkerProcessor`, native shutdown before assembly reload / on leaving Play Mode /
  on quit, Editor pause handling, Gradle manifest check, core-version and Dissonance checks.
- Pre-authored plug-in import settings for `libsvvoice.so` (Android arm64), `svvoice.dll` (Windows x64) and the
  `audioplugin_svvoice` echo-reference mixer effect. The binaries themselves are added by CI.
- EditMode tests for the managed logic, a Quickstart sample and documentation.
- Native ABI 1.1 and 1.2 bindings (`sv_get_abi_minor`, `sv_get_git_sha`, device-key export/import (test builds),
  `sv_sign_api_request`, `sv_sha256`, `sv_report_host_telemetry`, `sv_set_reference_target`,
  `sv_get_reference_status`, `sv_set_server_clock_offset`, `SV_ERR_MIC_PERMISSION_DENIED` and the capture /
  reference-rate details); older plug-ins still load with the newer features off.
- With a 1.2 plug-in, API requests are signed by `sv_sign_api_request`, used only while it builds exactly the
  package's canonical message (otherwise the package's form is signed with `sv_sign_with_device_key`), and native
  judges token expiry on the API's clock (`sv_set_server_clock_offset`).
- Echo reference: the active client is the mixer effect's reference target; the AudioListener tap takes over when
  the effect isn't feeding the canceller. `SvVoiceStats.GameReference` and `echo_reference_unavailable` (Unity
  output rate other than 48000 Hz).
- Microphone permission is forwarded to native (`SV_PLATFORM_MIC_PERMISSION`); host telemetry (DSP buffer,
  audio-thread stalls, frame rate, device) is reported every 5 s.

### Security
- A token response without a recognised `policy.age` is treated as under 13 (listen-only), never as a teen.
- A plug-in built with test modes is refused (`native_load_failed`) outside the Editor and development builds.

### Fixed
- A token refresh that names another relay reconnects to it instead of being refused natively and counted as a
  token rejection.
