using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SplatterVault.Voice.Core;
using SplatterVault.Voice.Native;
using SplatterVault.Voice.Unity;
using UnityEngine;

namespace SplatterVault.Voice
{
    /// <summary>
    /// SplatterVault voice chat. Main thread only, except <see cref="SetPushToTalk"/> (any thread) and
    /// <see cref="Stats"/> (a struct copy). Events are raised on the main thread during Update.
    /// <code>
    /// await SvVoice.ConnectAsync(SvVoiceGrant.FromJson(json));
    /// await SvVoice.JoinAsync(SvVoiceScope.Session);
    /// SvVoice.SetListener(head);
    /// SvVoice.SetPushToTalk(buttonHeld);
    /// </code>
    /// </summary>
    public static class SvVoice
    {
        /// <summary>This package's version (sent to the API, which can refuse versions that are too old).</summary>
        public const string PackageVersion = SvVoiceClient.PackageVersion;

        private static NativeHost _host;
        private static SvVoiceClient _client;
        private static Transform _listener;
        private static bool _manualListenerSet;
        private static PoseInput _manualListener = PoseInput.Identity;
        private static readonly Dictionary<string, Transform> SpeakerBindings = new Dictionary<string, Transform>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Vector3> SpeakerPositions = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        private static readonly List<SvVoiceSpeaker> Speakers = new List<SvVoiceSpeaker>();
        private static bool _appFocus = true;
        private static bool _xrFocus = true;
        private static bool _xrHeadsetWorn = true;   // XR userPresence, read by the runner
        private static bool _gameHeadsetWorn = true; // SetHeadsetWorn

        // ---------------------------------------------------------------------------------------------
        // Events (main thread)
        // ---------------------------------------------------------------------------------------------

        public static event Action<SvVoiceState> StateChanged;
        public static event Action<SvVoiceParticipant> ParticipantJoined;
        public static event Action<SvVoiceParticipant> ParticipantLeft;
        /// <summary>Flags, channels, mute or block state of a participant changed.</summary>
        public static event Action<SvVoiceParticipant> ParticipantUpdated;
        public static event Action<SvVoiceParticipant, bool> SpeakingChanged;
        /// <summary>Muted, unmuted, kicked, moved team, speak denied or revoked (server, backend or staff).</summary>
        public static event Action<SvModerationNotice> Moderated;
        /// <summary>Errors with stable codes (SvVoiceErrorCodes). IsFatal means State is Failed.</summary>
        public static event Action<SvVoiceError> Error;
        /// <summary>The microphone or voice output stream started, stopped, was lost and reopened, or failed, with the
        /// reason (1.3 plug-ins). Device starts are asynchronous: ConnectAsync, JoinAsync and the transmit settings return
        /// once the start is accepted, and this event brings the outcome (Started, or Failed). Each failure also raises
        /// exactly one Error; this is for UI such as "microphone reconnected".</summary>
        public static event Action<SvAudioDeviceEvent> AudioDeviceChanged;

        // ---------------------------------------------------------------------------------------------
        // Lifecycle
        // ---------------------------------------------------------------------------------------------

        /// <summary>
        /// Generates a fresh device key for the next grant and returns its public half (base64url).
        /// Send it to your backend with the player's session (or lobby) request; the backend passes it as
        /// devicePublicKey when it asks for the grant. The secret half never leaves native memory. Safe while
        /// connected: the current grant keeps its own key, and the next ConnectAsync or SwitchGrantAsync uses this one.
        /// </summary>
        public static string NewDeviceKey()
        {
            MainThread.Assert(nameof(NewDeviceKey));
            return Client.NewDeviceKey();
        }

        /// <summary>
        /// Connects with a grant from your backend: fetches the relay, channels and policy from the API over
        /// TLS, then handshakes with the relay. Completes when admitted. Set OutputMode first. While another grant is
        /// connected it leaves that one first; to move between grants (lobby → match → lobby) prefer SwitchGrantAsync.
        /// Throws SvVoiceException (see SvVoiceErrorCodes).
        /// </summary>
        public static Task ConnectAsync(SvVoiceGrant grant, SvVoiceOptions options = null, CancellationToken ct = default)
        {
            MainThread.Assert(nameof(ConnectAsync));
            SvVoiceRunner.Ensure();
            return Client.ConnectAsync(grant, options, ct);
        }

        /// <summary>
        /// Moves voice to another grant, for example lobby → match → lobby. Leaves the current grant exactly as
        /// DisconnectAsync does (the relay and the API are told, signed with the current device key), then connects with
        /// <paramref name="grant"/> using the device key from your latest NewDeviceKey() call, which you made while still
        /// connected and sent to your backend for this grant (no NewDeviceKey() call: a fresh key, bound by the first token).
        /// <list type="bullet">
        /// <item>Joined channels are not carried over (a lobby grant has only Lobby; a session grant has Proximity,
        /// Session, Team): call JoinAsync after it completes.</item>
        /// <item>OutputMode, OutputVolume, Muted, Deafened, TransmitMode/TransmitTo choices, push-to-talk and per-player
        /// mutes and volumes are kept.</item>
        /// <item><paramref name="options"/> null keeps the previous connection's options (API URL, log sink, echo
        /// reference); ConnectAsync's null means defaults.</item>
        /// <item>StateChanged reports Connecting for the whole switch (never Disconnected in between), then Connected;
        /// Failed or Disconnected as ConnectAsync would when the new grant can't connect.</item>
        /// <item>The grant you leave is finished: its device key is destroyed. To go back to a lobby, call NewDeviceKey()
        /// again and ask your backend for a new lobby grant. Handing in the grant already in use throws invalid_grant.</item>
        /// </list>
        /// Throws SvVoiceException (see SvVoiceErrorCodes).
        /// </summary>
        public static Task SwitchGrantAsync(SvVoiceGrant grant, SvVoiceOptions options = null, CancellationToken ct = default)
        {
            MainThread.Assert(nameof(SwitchGrantAsync));
            SvVoiceRunner.Ensure();
            return Client.SwitchGrantAsync(grant, options, ct);
        }

        /// <summary>Leaves every channel, closes the relay connection and tells the API.</summary>
        public static Task DisconnectAsync()
        {
            MainThread.Assert(nameof(DisconnectAsync));
            return _client == null ? Task.CompletedTask : _client.DisconnectAsync();
        }

        public static SvVoiceState State => _client?.State ?? SvVoiceState.Disconnected;

        /// <summary>The error that put State into Failed, if any.</summary>
        public static SvVoiceError LastError => _client?.LastError ?? _host?.LoadError;

        /// <summary>
        /// Joins a granted channel (connecting first if voice idled out). Joining a channel you may speak on
        /// starts the microphone (asking for permission on Android unless turned off in the options).
        /// </summary>
        public static Task<SvVoiceChannel> JoinAsync(SvVoiceScope scope, CancellationToken ct = default)
        {
            MainThread.Assert(nameof(JoinAsync));
            SvVoiceRunner.Ensure();
            return Client.JoinAsync(scope, ct);
        }

        public static Task LeaveAsync(SvVoiceScope scope)
        {
            MainThread.Assert(nameof(LeaveAsync));
            return _client == null ? Task.CompletedTask : _client.LeaveAsync(scope);
        }

        /// <summary>Channels this player was granted, with their join state.</summary>
        public static IReadOnlyList<SvVoiceChannel> Channels => _client?.Channels ?? Array.Empty<SvVoiceChannel>();

        /// <summary>The policy from the last token (push-to-talk default, open mic allowed, age, distances).</summary>
        public static SvVoicePolicy Policy => _client?.Policy;

        // ---------------------------------------------------------------------------------------------
        // Transmit
        // ---------------------------------------------------------------------------------------------

        /// <summary>PushToTalk (default) | OpenMic | Off. Reads Off while listen-only. Policy may refuse OpenMic.</summary>
        public static SvTransmitMode TransmitMode
        {
            get => _client?.TransmitMode ?? SvTransmitMode.Off;
            set
            {
                MainThread.Assert(nameof(TransmitMode));
                Client.TransmitMode = value;
            }
        }

        /// <summary>
        /// The channel you talk on, e.g. Team while a radio button is held. Until you set it, it follows the grant: the
        /// first channel you may speak on of Proximity, Lobby, Session, Party, Team (Proximity for a session grant, Lobby
        /// for a lobby grant). If the chosen channel isn't joined, voice goes to the first joined channel you may speak on.
        /// </summary>
        public static SvVoiceScope TransmitTo
        {
            get => _client?.TransmitTo ?? SvVoiceScope.Proximity;
            set
            {
                MainThread.Assert(nameof(TransmitTo));
                Client.TransmitTo = value;
            }
        }

        /// <summary>Push-to-talk button state. Safe from any thread (input callbacks); lock-free.</summary>
        public static void SetPushToTalk(bool pressed) => _client?.SetPushToTalk(pressed);

        /// <summary>
        /// Self-mute: while true nothing you say is sent, whatever the transmit mode or push-to-talk says, and the other
        /// players see it (<see cref="SvVoiceParticipant.IsSelfMuted"/>). The microphone and echo cancellation keep running,
        /// so unmuting takes effect at once (the headset shows the mic in use); <see cref="TransmitMode"/> = Off releases
        /// the microphone instead, but other players aren't told. Works before connecting and is kept across grants and
        /// reconnects, like <see cref="Deafened"/>.
        /// </summary>
        public static bool Muted
        {
            get => _client?.Muted ?? false;
            set
            {
                MainThread.Assert(nameof(Muted));
                Client.Muted = value;
            }
        }

        public static bool Deafened
        {
            get => _client?.Deafened ?? false;
            set
            {
                MainThread.Assert(nameof(Deafened));
                Client.Deafened = value;
            }
        }

        /// <summary>
        /// XR input focus (system menu, Guardian, overlays). Unity's focus callback may miss these, so wire
        /// OVRManager.InputFocusLost/Acquired or your OpenXR session state here. Without focus, voice stops
        /// transmitting and ducks.
        /// </summary>
        public static void SetInputFocus(bool hasFocus)
        {
            MainThread.Assert(nameof(SetInputFocus));
            _xrFocus = hasFocus;
            ApplyFocus();
        }

        internal static void AppFocusChanged(bool hasFocus)
        {
            _appFocus = hasFocus;
            ApplyFocus();
        }

        private static void ApplyFocus() => _client?.SetInputFocus(_appFocus && _xrFocus);

        /// <summary>
        /// Headset on or off (Quest proximity sensor). In players voice already follows XR <c>CommonUsages.userPresence</c>
        /// when the runtime reports it; wire OVRManager.HMDMounted/HMDUnmounted here if yours doesn't. While the headset is off
        /// the microphone and voice output are released and nothing is sent. This is separate from app pause: putting
        /// the headset back on never resumes a paused app.
        /// </summary>
        public static void SetHeadsetWorn(bool worn)
        {
            MainThread.Assert(nameof(SetHeadsetWorn));
            _gameHeadsetWorn = worn;
            ApplyHeadset();
        }

        internal static void XrHeadsetPresenceChanged(bool worn)
        {
            _xrHeadsetWorn = worn;
            ApplyHeadset();
        }

        private static void ApplyHeadset() => _client?.SetHeadsetWorn(_xrHeadsetWorn && _gameHeadsetWorn);

        // ---------------------------------------------------------------------------------------------
        // Output and positions
        // ---------------------------------------------------------------------------------------------

        /// <summary>Native (default) | UnityMixer. Set before ConnectAsync.</summary>
        public static SvOutputMode OutputMode
        {
            get => _client?.OutputMode ?? _pendingOutputMode;
            set
            {
                MainThread.Assert(nameof(OutputMode));
                if (_client == null) _pendingOutputMode = value;
                else _client.OutputMode = value;
            }
        }
        private static SvOutputMode _pendingOutputMode = SvOutputMode.Native;

        /// <summary>Master voice volume 0..1 (native path; also follows AudioListener.volume unless turned off).</summary>
        public static float OutputVolume
        {
            get => _client?.OutputVolume ?? 1f;
            set
            {
                MainThread.Assert(nameof(OutputVolume));
                Client.OutputVolume = value;
            }
        }

        /// <summary>The listener's head. Default: the active AudioListener's transform.</summary>
        public static void SetListener(Transform head)
        {
            MainThread.Assert(nameof(SetListener));
            _listener = head;
            _manualListenerSet = false;
        }

        /// <summary>Sets the listener pose directly (when there is no head Transform). Kept until changed.</summary>
        public static void SetListenerPose(Vector3 position, Quaternion rotation)
        {
            MainThread.Assert(nameof(SetListenerPose));
            _listener = null;
            _manualListenerSet = true;
            _manualListener = new PoseInput(position.x, position.y, position.z, rotation.x, rotation.y, rotation.z, rotation.w);
        }

        /// <summary>Binds a speaker (participant id or your game reference from the grant) to a mouth Transform.</summary>
        public static void BindSpeaker(string participantIdOrGameRef, Transform mouth)
        {
            MainThread.Assert(nameof(BindSpeaker));
            if (string.IsNullOrEmpty(participantIdOrGameRef)) throw new ArgumentNullException(nameof(participantIdOrGameRef));
            SpeakerPositions.Remove(participantIdOrGameRef);
            if (mouth == null) SpeakerBindings.Remove(participantIdOrGameRef);
            else SpeakerBindings[participantIdOrGameRef] = mouth;
        }

        /// <summary>Sets a speaker's position directly (no Transform). Kept until UnbindSpeaker.</summary>
        public static void SetSpeakerPose(string participantIdOrGameRef, Vector3 position)
        {
            MainThread.Assert(nameof(SetSpeakerPose));
            if (string.IsNullOrEmpty(participantIdOrGameRef)) throw new ArgumentNullException(nameof(participantIdOrGameRef));
            SpeakerBindings.Remove(participantIdOrGameRef);
            SpeakerPositions[participantIdOrGameRef] = position;
        }

        public static void UnbindSpeaker(string participantIdOrGameRef)
        {
            MainThread.Assert(nameof(UnbindSpeaker));
            if (participantIdOrGameRef == null) return;
            SpeakerBindings.Remove(participantIdOrGameRef);
            SpeakerPositions.Remove(participantIdOrGameRef);
        }

        // ---------------------------------------------------------------------------------------------
        // People and safety
        // ---------------------------------------------------------------------------------------------

        /// <summary>The relay's roster: everyone who can hear you. Rebuilt on roster changes, never per frame.</summary>
        public static IReadOnlyList<SvVoiceParticipant> Participants => _client?.Participants ?? Array.Empty<SvVoiceParticipant>();

        /// <summary>You, as the token describes you (id, display name, game reference, speaking).</summary>
        public static SvVoiceParticipant Self => _client?.Self;

        public static SvVoiceParticipant FindParticipant(string participantIdOrGameRef) => _client?.FindParticipant(participantIdOrGameRef);

        /// <summary>Per-player volume 0..1, local only. Remembered for this player while the session lasts.</summary>
        public static void SetVolume(string participantId, float volume01)
        {
            MainThread.Assert(nameof(SetVolume));
            Client.SetVolume(participantId, volume01);
        }

        /// <summary>Local mute: you stop hearing them at once (the relay stops sending them to you).</summary>
        public static void SetLocalMute(string participantId, bool muted)
        {
            MainThread.Assert(nameof(SetLocalMute));
            Client.SetLocalMute(participantId, muted);
        }

        /// <summary>Stored by SplatterVault and enforced by our relays both ways, without telling the other player.</summary>
        public static Task SetBlockedAsync(string participantId, bool blocked, CancellationToken ct = default)
        {
            MainThread.Assert(nameof(SetBlockedAsync));
            return Client.SetBlockedAsync(participantId, blocked, ct);
        }

        /// <summary>This player's own block list (participant ids), for your UI.</summary>
        public static IReadOnlyCollection<string> MyBlocks => _client?.MyBlocks ?? (IReadOnlyCollection<string>)Array.Empty<string>();

        /// <summary>Files a report to the studio's queue. Only against someone who shared a room with you.</summary>
        public static Task<SvReportReceipt> ReportAsync(string participantId, SvReportReason reason, string note = null,
            CancellationToken ct = default)
        {
            MainThread.Assert(nameof(ReportAsync));
            return Client.ReportAsync(participantId, reason, note, ct);
        }

        /// <summary>Who spoke in the last 10 minutes, newest first (for report pickers and Meta's report button).</summary>
        public static IReadOnlyList<SvRecentSpeaker> RecentSpeakers => _client?.RecentSpeakers ?? Array.Empty<SvRecentSpeaker>();

        /// <summary>
        /// Tells voice which game references are real players in your game; anyone else on the roster is
        /// marked NotInGame (for example an observer grant). Pass null to stop marking.
        /// </summary>
        public static void SetInGamePlayers(IEnumerable<string> gameRefs)
        {
            MainThread.Assert(nameof(SetInGamePlayers));
            Client.SetInGamePlayers(gameRefs);
        }

        // ---------------------------------------------------------------------------------------------
        // Devices, permission, stats
        // ---------------------------------------------------------------------------------------------

        /// <summary>Microphones (first entry: the system default, id ""). Loads the native library if needed. With a 1.3
        /// plug-in this works before ConnectAsync (a device picker in your menu); Android can't enumerate and lists only
        /// the system default. An older plug-in lists the devices once connected.</summary>
        public static IReadOnlyList<SvAudioDevice> InputDevices
        {
            get
            {
                MainThread.Assert(nameof(InputDevices));
                return Client.GetInputDevices();
            }
        }

        /// <summary>Chooses the microphone (SystemDefault follows the system). Before connecting it applies to the first
        /// start. While the microphone runs it is restarted on the new device, and the task completes when that start's
        /// outcome arrives (AudioDeviceChanged Started or Failed; a failure also raises Error, the task never throws for
        /// it), at most 5 s later; at once when the microphone isn't running or with a plug-in older than 1.3.</summary>
        public static Task SetInputDeviceAsync(SvAudioDevice device)
        {
            MainThread.Assert(nameof(SetInputDeviceAsync));
            return Client.SetInputDeviceAsync(device);
        }

        /// <summary>Current microphone permission without prompting.</summary>
        public static SvMicPermission MicPermission => SvVoiceAndroid.Current;

        /// <summary>Asks for RECORD_AUDIO on Android/Quest (after your own explanation). Never loops.</summary>
        public static Task<SvMicPermission> RequestMicPermissionAsync()
        {
            MainThread.Assert(nameof(RequestMicPermissionAsync));
            SvVoiceRunner.Ensure(); // permission callbacks complete through the runner's queue
            return Client.RequestMicPermissionAsync();
        }

        /// <summary>Quality and pipeline numbers. A struct copy; any thread.</summary>
        public static SvVoiceStats Stats => _client?.Stats ?? default;

        /// <summary>The loaded native library (null before first use or when it failed to load).</summary>
        public static string NativeLibraryDescription => _host?.Build?.ToString();

        // ---------------------------------------------------------------------------------------------
        // Internals: runner, components, Editor
        // ---------------------------------------------------------------------------------------------

        internal static SvVoiceClient ClientOrNull => _client;

        /// <summary>Audio-thread access: the live native client handle (0 when none) and the native API.</summary>
        internal static uint AudioHandle => _client?.AudioHandle ?? 0u;
        internal static ISvvNative NativeForAudio => _host?.Native;

        private static SvVoiceClient Client
        {
            get
            {
                if (_client != null) return _client;
                // A plug-in built with test modes (loopback transport, in-process relay) loads only in the Editor and
                // development builds; a release player refuses it with native_load_failed.
                _host ??= new NativeHost(SvvNativeLibrary.Instance, SvvNativeLibrary.IsPlatformSupported,
                    Application.isEditor, SvVoiceClient.ExpectedNativeVersion, SvVoiceClient.ExpectedNativeGitSha,
                    new VoiceLog(UnityLog, SvVoiceLogLevel.Info), allowTestModes: Application.isEditor || Debug.isDebugBuild);
                var c = new SvVoiceClient(_host, new UnityWebRequestVoiceHttp(), new SystemVoiceClock(), new UnityVoicePlatform(), UnityLog);
                c.OutputMode = _pendingOutputMode;
                c.StateChanged += s => StateChanged?.Invoke(s);
                c.ParticipantJoined += p => ParticipantJoined?.Invoke(p);
                c.ParticipantLeft += p => ParticipantLeft?.Invoke(p);
                c.ParticipantUpdated += p => ParticipantUpdated?.Invoke(p);
                c.SpeakingChanged += (p, s) => SpeakingChanged?.Invoke(p, s);
                c.Moderated += m => Moderated?.Invoke(m);
                c.Error += e => Error?.Invoke(e);
                c.AudioDeviceChanged += e => AudioDeviceChanged?.Invoke(e);
                _client = c;
                ApplyFocus();
                ApplyHeadset();
                return c;
            }
        }

        private static void UnityLog(SvVoiceLogLevel level, string message)
        {
            switch (level)
            {
                case SvVoiceLogLevel.Error: Debug.LogError(message); break;
                case SvVoiceLogLevel.Warning: Debug.LogWarning(message); break;
                default: Debug.Log(message); break;
            }
        }

        internal static void RegisterSpeaker(SvVoiceSpeaker s)
        {
            if (s != null && !Speakers.Contains(s)) Speakers.Add(s);
        }

        internal static void UnregisterSpeaker(SvVoiceSpeaker s) => Speakers.Remove(s);

        /// <summary>Once a frame from Application.onBeforeRender (latest XR head pose).</summary>
        internal static void PushPoses(Transform fallbackListener)
        {
            var c = _client;
            if (c == null || c.State != SvVoiceState.Connected) return;
            c.BeginPoses();
            if (_listener != null) c.SetListenerPose(ToPose(_listener));
            else if (_manualListenerSet) c.SetListenerPose(_manualListener);
            else if (fallbackListener != null) c.SetListenerPose(ToPose(fallbackListener));

            foreach (var kv in SpeakerBindings)
                if (kv.Value != null)
                {
                    var p = kv.Value.position;
                    c.AddSpeakerPose(kv.Key, p.x, p.y, p.z);
                }
            foreach (var kv in SpeakerPositions)
                c.AddSpeakerPose(kv.Key, kv.Value.x, kv.Value.y, kv.Value.z);
            for (int i = 0; i < Speakers.Count; i++)
            {
                var s = Speakers[i];
                if (s == null || !s.isActiveAndEnabled || string.IsNullOrEmpty(s.ParticipantIdOrGameRef)) continue;
                var p = s.MouthPosition;
                c.AddSpeakerPose(s.ParticipantIdOrGameRef, p.x, p.y, p.z);
            }
            c.SubmitPoses();
        }

        /// <summary>Main thread, once a frame: speaker components learn their member index for audio-thread pulls.</summary>
        internal static void UpdateSpeakers()
        {
            var c = _client;
            for (int i = Speakers.Count - 1; i >= 0; i--)
            {
                var s = Speakers[i];
                if (s == null) { Speakers.RemoveAt(i); continue; }
                s.FrameUpdate(c);
            }
        }

        private static PoseInput ToPose(Transform t)
        {
            var p = t.position;
            var r = t.rotation;
            return new PoseInput(p.x, p.y, p.z, r.x, r.y, r.z, r.w);
        }

        /// <summary>Editor and quit hooks: stop every native thread now. Safe when voice never ran.</summary>
        internal static void ShutdownForHost(string reason)
        {
            if (_client != null) _client.Shutdown(reason);
            else _host?.ShutdownAll();
            SvVoiceAndroid.ReleaseWifiLock();
        }

        internal static void HostPausedChanged(bool paused) => _client?.SetEditorPaused(paused);

        /// <summary>Enter Play Mode without a domain reload keeps statics: start clean.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ShutdownForHost("entering play mode");
            _client = null;
            _listener = null;
            _manualListenerSet = false;
            SpeakerBindings.Clear();
            SpeakerPositions.Clear();
            Speakers.Clear();
            _appFocus = _xrFocus = true;
            _xrHeadsetWorn = _gameHeadsetWorn = true;
            _pendingOutputMode = SvOutputMode.Native;
            StateChanged = null;
            ParticipantJoined = null;
            ParticipantLeft = null;
            ParticipantUpdated = null;
            SpeakingChanged = null;
            Moderated = null;
            Error = null;
            AudioDeviceChanged = null;
            SvVoiceAndroid.ResetStatics();
        }
    }
}
