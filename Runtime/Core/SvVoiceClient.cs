using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using SplatterVault.Voice.Http;
using SplatterVault.Voice.Native;
using SplatterVault.Voice.Wire;

namespace SplatterVault.Voice.Core
{
    /// <summary>
    /// The engine-free voice controller behind the SvVoice facade. Main thread only, except SetPushToTalk,
    /// Stats and the audio-thread handle. All Unity specifics arrive through IVoicePlatform; all native calls
    /// through ISvvNative; all HTTP through IVoiceHttp. EditMode tests drive it with fakes and Tick().
    /// </summary>
    internal sealed class SvVoiceClient : IVoiceRequestSigner
    {
        /// <summary>Keep in step with package.json's "version".</summary>
        public const string PackageVersion = "0.2.0";
        /// <summary>Stamped by release CI with the svvoice git sha the package ships with; empty = don't compare.</summary>
        public const string ExpectedNativeGitSha = "079d6d8041fc";
        public const string ExpectedNativeVersion = "0.1.0";

        private const double AdmissionTimeoutSeconds = 20;
        private const int MaxReconnectAttempts = 8;
        private const int MaxTokenRejects = 3;

        private readonly NativeHost _host;
        private readonly ISvvNative _n;
        private readonly IVoiceHttp _http;
        private readonly IVoiceClock _clock;
        private readonly IVoicePlatform _platform;
        private readonly Action<SvVoiceLogLevel, string> _defaultLogSink;
        private VoiceLog _log;

        // Native clients. The pending client holds a device key from NewDeviceKey() until ConnectAsync uses it.
        private SvvClientHandle _active;
        private SvvClientHandle _pending;
        private string _activeDevicePub;
        private string _pendingDevicePub;
        private volatile uint _audioHandle; // _active.Value while live; read by the audio thread and SetPushToTalk

        // Session
        private SvVoiceGrant _grant;
        private SvVoiceOptions _options = new SvVoiceOptions();
        private VoiceApiClient _api;
        private string _voiceStaticPub;
        private byte[] _tokenBytes;
        private byte[] _admit;
        private SvVoicePolicy _policy = new SvVoicePolicy();
        private readonly List<SvVoiceChannel> _channels = new List<SvVoiceChannel>();
        private SvVoiceChannel[] _channelSnapshot = Array.Empty<SvVoiceChannel>();
        private readonly HashSet<SvVoiceScope> _desiredScopes = new HashSet<SvVoiceScope>();
        private ushort _ownMember = Svv.MemberNone;
        private SvVoiceParticipant _self;
        private int _sessionSerial;
        private bool _idleDisconnected;
        // The session serial of a leave on the way to another grant (SwitchGrantAsync, or ConnectAsync with a different
        // grant), -1 when none. While it is the current serial the native client is about to be replaced, so Tick doesn't
        // act on its late events and timers (a refresh, reconnect or admission of the grant being left). Anything that
        // moves the serial on (the new connect, DisconnectAsync, Shutdown) ends it.
        private int _replacingSerial = -1;

        // State machine
        private SvVoiceState _state = SvVoiceState.Disconnected;
        private SvVoiceError _lastError;
        private bool _wasAdmitted;
        private bool _refreshInFlight;
        private bool _refreshQueued;
        private double _refreshRetryAt = -1;
        private double _reconnectAt = -1;
        private bool _reconnectInFlight;
        private int _reconnectAttempts;
        private int _tokenRejects;
        private NativeErrors.CloseAction _lastCloseAction = NativeErrors.CloseAction.None;
        private double _idleSince = -1;
        private TaskCompletionSource<bool> _admissionWaiter;
        private double _admissionDeadline;

        // Controls
        private SvOutputMode _outputMode = SvOutputMode.Native;
        private SvTransmitMode _transmitRequested = SvTransmitMode.PushToTalk;
        private bool _transmitRequestedExplicit;
        private SvVoiceScope _transmitTo = SvVoiceScope.Proximity;
        private bool _transmitToExplicit;
        private volatile int _ptt;
        private bool _deafened;
        private bool _muted;
        private float _outputVolume = 1f;
        private float _hostListenerVolume = 1f;
        private bool _hostListenerPaused;
        private bool _hostEditorMuted;
        private bool _appPaused;
        private bool _editorPaused;
        private bool _headsetRemoved;
        private bool _inputFocus = true;
        private float _appliedGain = -1f;
        private int _appliedListenerPause = -1;
        private int _appliedPaused = -1;
        private int _appliedHeadsetRemoved = -1;
        // Native's capture_running / output_running: the stream is WANTED (ABI 1.3 DEVICE START CONTRACT: started, starting,
        // paused, or failed and waiting for a retry). sv_start_* returning SV_OK sets it; whether the device opened arrives
        // later as SV_EVENT_DEVICE STARTED or ERROR.
        private bool _captureRunning;
        private bool _outputRunning;
        // ABI 1.3: the stream's device failed (SV_DEVICE_STATE_ERROR, or a start that failed at once). Retried when the app
        // regains focus: a start on a stream native still wants retries it; one native dropped (the start call returned the
        // failure) is started afresh if C# still wants it.
        private bool _captureFailed;
        private bool _outputFailed;
        private readonly AudioRouteWatch _routeWatch; // Android: revives a failed stream when the audio devices change
        // Direction and param of the last SV_EVENT_DEVICE ERROR, to name the device in the SV_EVENT_ERROR that follows it.
        private int _lastDeviceErrorInput = -1; // 1 microphone, 0 output, -1 none
        private uint _lastDeviceErrorParam;
        private bool _presetFallbackWarned;
        // SetInputDeviceAsync's task (ABI 1.3): completes on the restarted microphone's STARTED or ERROR, or after a timeout.
        private const double InputSwitchTimeoutSeconds = 5;
        private TaskCompletionSource<bool> _inputSwitchWaiter;
        private double _inputSwitchDeadline;
        private string _inputDeviceId = "";
        private bool _micSilenced;
        private double _nextSilenceCheck;
        private bool _micRequestInFlight;
        private int _appliedMicPermission = -1; // SV_PLATFORM_MIC_PERMISSION value native has (-1: not sent)
        private double _nextMicPermissionCheck;

        // Echo reference (minor 1). In Auto/MixerEffect mode the active client is the process-wide reference target of
        // the audioplugin_svvoice mixer effect; when sv_get_reference_status shows the effect isn't feeding, the
        // AudioListener tap takes over (ListenerTapWanted). Minor 3 (Windows): native uses the output device's loopback
        // instead, per 10 ms block, while it is IN USE; the effect / tap keep feeding regardless (native drops their blocks
        // meanwhile and falls back to them within ~500 ms), so the loopback only changes what is reported.
        private const double EffectProbeSeconds = 1.5;
        private bool _refTargetSet;
        private bool _tapFallback;
        private bool _tapFallbackWarned;
        private bool _effectFeeding;
        private bool _loopbackInUse;
        private double _refProbeSince = -1;
        private double _effectLastSeen = -1;
        private double _nextRefCheck;
        private long _lastSourceConflicts = -1; // sv_reference_status.source_conflicts at the previous check (-1: none yet)
        private long _lastGameBlocks = -1;      // sv_reference_status.game_blocks (Unity pushes) at the previous check
        private int _lastTapResult = 1; // 1: the tap hasn't pushed yet
        private bool _gameRefUnsupported;
        private bool _gameRefUnsupportedRaised;

        // Host telemetry (minor 1)
        private bool _telemetryDirty = true;
        private double _nextTelemetryAt;
        private double _lastTickAt = -1;
        private int _tickCount;
        private int _stallCountedTick = -1;
        private float _frameRate;
        private uint _audioThreadStalls;
        private float _gapSinceReport;

        // The relay the current connection was made to: a refresh that names another relay reconnects instead.
        private RelayInfo _connectedRelay;
        private bool _nativeSigningMismatch; // sv_sign_api_request disagreed with the package's canonical form once

        // People
        private readonly Roster _roster = new Roster();
        private readonly RecentSpeakers _recent = new RecentSpeakers();
        private readonly Dictionary<string, float> _volumeById = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _localMuteById = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private HashSet<string> _inGame;
        private readonly Dictionary<string, ushort> _memberByKey = new Dictionary<string, ushort>(StringComparer.Ordinal);
        private bool _memberByKeyDirty = true;

        // Buffers and stats
        private readonly SvvEvent[] _eventBuf = new SvvEvent[64];
        private readonly PosePacker _poses = new PosePacker();
        private readonly object _statsLock = new object();
        private SvVoiceStats _stats;
        private double _nextStatsAt;
        private readonly List<Action> _deferred = new List<Action>();

        public event Action<SvVoiceState> StateChanged;
        public event Action<SvVoiceParticipant> ParticipantJoined;
        public event Action<SvVoiceParticipant> ParticipantLeft;
        public event Action<SvVoiceParticipant> ParticipantUpdated;
        public event Action<SvVoiceParticipant, bool> SpeakingChanged;
        public event Action<SvModerationNotice> Moderated;
        public event Action<SvVoiceError> Error;
        public event Action<SvAudioDeviceEvent> AudioDeviceChanged;

        public SvVoiceClient(NativeHost host, IVoiceHttp http, IVoiceClock clock, IVoicePlatform platform,
            Action<SvVoiceLogLevel, string> defaultLogSink)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _n = host.Native;
            _http = http ?? throw new ArgumentNullException(nameof(http));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _platform = platform ?? throw new ArgumentNullException(nameof(platform));
            _routeWatch = new AudioRouteWatch(_platform);
            _defaultLogSink = defaultLogSink;
            _log = new VoiceLog(defaultLogSink, SvVoiceLogLevel.Warning);
        }

        // ------------------------------------------------------------------------------------------------
        // Read-only state
        // ------------------------------------------------------------------------------------------------

        public SvVoiceState State => _state;
        public SvVoiceError LastError => _lastError;
        public SvVoicePolicy Policy => _policy;
        public IReadOnlyList<SvVoiceChannel> Channels => _channelSnapshot;
        public IReadOnlyList<SvVoiceParticipant> Participants => _roster.Snapshot;
        public SvVoiceParticipant Self => _self;
        public IReadOnlyList<SvRecentSpeaker> RecentSpeakers => _recent.Get(_clock.UtcNow);
        public IReadOnlyCollection<string> MyBlocks => _blocked;
        public NativeBuild NativeBuild => _host.Build;
        internal NativeHost Host => _host;
        internal SvvClientHandle ActiveHandle => _active;
        internal SvvClientHandle PendingHandle => _pending;
        internal int SessionSerial => _sessionSerial;
        internal bool CaptureRunning => _captureRunning;

        /// <summary>The live native client for [audio]/[any] calls (0 when none). Native checks the generation.</summary>
        public uint AudioHandle => _audioHandle;
        public ISvvNative Native => _n;

        public SvVoiceStats Stats
        {
            get { lock (_statsLock) return _stats; }
        }

        public SvOutputMode OutputMode
        {
            get => _outputMode;
            set
            {
                if (value == _outputMode) return;
                if (_state != SvVoiceState.Disconnected && _state != SvVoiceState.Failed)
                    throw new InvalidOperationException("Set SvVoice.OutputMode before ConnectAsync (or after DisconnectAsync)");
                _outputMode = value;
            }
        }

        /// <summary>Effective mode: Off when listen-only (no speak channel joined, under 13, no permission).</summary>
        public SvTransmitMode TransmitMode
        {
            get => EffectiveTransmit();
            set
            {
                _transmitRequested = value;
                _transmitRequestedExplicit = true;
                if (value == SvTransmitMode.OpenMic && _tokenBytes != null && !_policy.OpenMicAllowed)
                    Raise(new SvVoiceError(SvVoiceErrorCodes.OpenMicNotAllowed,
                        "open mic is not allowed for this player by the game's policy; push-to-talk stays on"));
                ApplyTransmit();
            }
        }

        public SvTransmitMode RequestedTransmitMode => _transmitRequested;

        public SvVoiceScope TransmitTo
        {
            get => _transmitTo;
            set
            {
                _transmitTo = value;
                _transmitToExplicit = true;
                ApplyTransmit();
            }
        }

        public bool Deafened
        {
            get => _deafened;
            set
            {
                _deafened = value;
                if (Live) Check(_n.SetDeafened(_active.Value, value ? 1 : 0), "sv_set_deafened");
            }
        }

        public bool Muted
        {
            get => _muted;
            set
            {
                _muted = value;
                if (_self != null) _self.IsSelfMuted = value;
                if (Live) Check(_n.SetSelfMute(_active.Value, value ? 1 : 0), "sv_set_self_mute");
            }
        }

        public float OutputVolume
        {
            get => _outputVolume;
            set
            {
                _outputVolume = Num.Clamp01(value);
                ApplyOutputGain();
            }
        }

        public bool PushToTalkPressed => _ptt != 0;
        private bool Live => _host.IsLive(_active);

        // ------------------------------------------------------------------------------------------------
        // Keys
        // ------------------------------------------------------------------------------------------------

        /// <summary>Generates a fresh Ed25519 device key in a new native client and returns its public half
        /// (base64url). The next ConnectAsync uses this key; your backend binds it into the grant.</summary>
        public string NewDeviceKey()
        {
            var err = _host.EnsureLoaded();
            if (err != null) throw new SvVoiceException(err);
            // Reuse a pending client that holds no key yet (created for device enumeration); else start fresh.
            if (!(_host.IsLive(_pending) && _pendingDevicePub == null))
            {
                _host.Destroy(_pending);
                _pending = _host.CreateClient(_platform.IsEditor);
            }
            var pub = new byte[32];
            int r = _n.GenerateDeviceKey(_pending.Value, pub);
            if (r != Svv.Ok)
            {
                _host.Destroy(_pending);
                _pending = SvvClientHandle.Null;
                throw new SvVoiceException(NativeErrors.ToError(r, "sv_generate_device_key", _n));
            }
            _pendingDevicePub = Base64Url.Encode(pub);
            return _pendingDevicePub;
        }

        string IVoiceRequestSigner.DevicePublicKey => _activeDevicePub;

        byte[] IVoiceRequestSigner.Sign(VoiceRequestToSign request)
        {
            if (!Live) throw new SvVoiceException(SvVoiceErrorCodes.NotConnected, "voice was shut down");
            if (_grant != null) _activeVoiceKeyHash ??= KeyHash(_grant.VoiceKey); // from now on this grant is bound to this device key
            var sig = new byte[64];
            byte[] canonical = request.Canonical;
            if (_host.AbiMinor >= Svv.MinorNativeRequestSigning && !_nativeSigningMismatch)
            {
                // ABI 1.2+: native builds the API's canonical message itself (svvoice.h sv_sign_api_request). Use it only
                // when it built exactly the bytes the package built; otherwise sign the package's form, which the API verifies.
                var built = new byte[canonical.Length + 1];
                byte[] body = request.Body ?? Array.Empty<byte>();
                int rs = _n.SignApiRequest(_active.Value, request.Method, request.Path, request.Timestamp, request.VoiceKey,
                    body, body.Length, sig, built, out int builtLength);
                if (rs == Svv.Ok && builtLength == canonical.Length && SameBytes(built, canonical, builtLength)) return sig;
                _nativeSigningMismatch = true;
                _log.Warn("sv_sign_api_request " + (rs == Svv.Ok ? "built a different message" : "failed: " + _n.ResultName(rs)) +
                          "; signing the package's canonical form with sv_sign_with_device_key instead");
            }
            int r = _n.SignWithDeviceKey(_active.Value, canonical, canonical.Length, sig);
            if (r != Svv.Ok) throw new SvVoiceException(NativeErrors.ToError(r, "sv_sign_with_device_key", _n));
            return sig;
        }

        private static bool SameBytes(byte[] a, byte[] b, int n)
        {
            for (int i = 0; i < n; i++) if (a[i] != b[i]) return false;
            return true;
        }

        /// <summary>ABI 1.2+: native judges token expiry on server time (the API's Date header), never on a skewed
        /// device clock alone.</summary>
        private void ForwardServerClockOffset()
        {
            if (!Live || _api == null || _host.AbiMinor < Svv.MinorNativeRequestSigning) return;
            Check(_n.SetServerClockOffset(_active.Value, _api.ClockOffsetSeconds * 1000L), "sv_set_server_clock_offset");
        }

        // ------------------------------------------------------------------------------------------------
        // Connect / disconnect
        // ------------------------------------------------------------------------------------------------

        public async Task ConnectAsync(SvVoiceGrant grant, SvVoiceOptions options, CancellationToken ct)
        {
            if (grant == null) throw new ArgumentNullException(nameof(grant));
            if (grant.IsExpired(_clock.UtcNow)) throw GrantExpired();

            bool sameGrant = _grant != null && _grant.VoiceKey == grant.VoiceKey;
            if (sameGrant && IsActive(_state))
            {
                await WaitForAdmissionAsync(ct);
                return;
            }
            // The API binds a voice key to the first device key that signs for it and REVOKES the grant if another
            // device key ever signs for it. Keys live in native memory only, so a grant whose device key is gone
            // (shutdown, domain reload, lost client, a switch to another grant) must never be retried with a fresh
            // key: ask for a new grant.
            bool reuseKeys = sameGrant && Live && _voiceStaticPub != null;
            if (!reuseKeys && IsRetired(grant.VoiceKey)) throw RetiredGrant();

            var opts = (options ?? new SvVoiceOptions()).Clone();
            var api = NewApiClient(opts); // a bad ApiBaseUrl throws here, before the current grant is left
            if (reuseKeys)
                await ConnectWithAsync(grant, opts, api, reuseKeys: true, SvvClientHandle.Null, null, ct);
            else // a different grant while one is active: leave it first, exactly as SwitchGrantAsync does
                await MoveToGrantAsync(grant, opts, api, leaveFirst: _grant != null && IsActive(_state), ct);
        }

        /// <summary>
        /// Moves voice from the current grant to another one (lobby → match → lobby). Leaves the current grant exactly as
        /// DisconnectAsync does (relay LEAVE, then POST /voice/leave signed with the current device key), then connects
        /// with <paramref name="grant"/> using the device key from the latest NewDeviceKey() (the key your backend bound
        /// into that grant), or a fresh key when there is none. Output mode, volume, deafen, push-to-talk, transmit
        /// choices and per-player mutes/volumes carry over; joined channels don't (call JoinAsync after it completes).
        /// StateChanged reports Connecting for the whole switch (no Disconnected in between), then Connected.
        /// <paramref name="options"/> null keeps the previous connection's options. Refuses the grant already in use.
        /// </summary>
        public async Task SwitchGrantAsync(SvVoiceGrant grant, SvVoiceOptions options, CancellationToken ct)
        {
            if (grant == null) throw new ArgumentNullException(nameof(grant));
            ct.ThrowIfCancellationRequested();
            if (_grant != null && _grant.VoiceKey == grant.VoiceKey)
                throw new SvVoiceException(SvVoiceErrorCodes.InvalidGrant,
                    "SwitchGrantAsync was given the grant voice is already using (" + Describe(grant) + "). To go back to the same " +
                    "lobby or session, ask your backend for a new grant bound to a new NewDeviceKey(); to reconnect the current " +
                    "grant, use ConnectAsync or JoinAsync");
            if (grant.IsExpired(_clock.UtcNow)) throw GrantExpired();
            if (IsRetired(grant.VoiceKey)) throw RetiredGrant();

            // A switch continues the same voice setup: same API, log sink and echo reference unless the game says otherwise.
            var opts = (options ?? _options ?? new SvVoiceOptions()).Clone();
            var api = NewApiClient(opts); // a bad ApiBaseUrl throws here, before the current grant is left
            await MoveToGrantAsync(grant, opts, api, leaveFirst: _grant != null, ct);
        }

        /// <summary>Leaves the current grant (when asked), then connects with a different one. The pending client from
        /// NewDeviceKey() is taken first, so a NewDeviceKey() call while the leave is in flight can't destroy the key
        /// the new grant is bound to (it makes a new pending key for the connect after this one).</summary>
        private async Task MoveToGrantAsync(SvVoiceGrant grant, SvVoiceOptions opts, VoiceApiClient api, bool leaveFirst,
            CancellationToken ct)
        {
            var next = TakePending(out string nextDevicePub);
            if (leaveFirst)
            {
                int left = await LeaveGrantAsync(SvVoiceState.Connecting, replacingClient: true);
                if (left != _sessionSerial)
                {
                    // DisconnectAsync, another connect or a shutdown ran while the old grant was being left: that call wins.
                    ReturnPending(next, nextDevicePub);
                    throw new SvVoiceException(SvVoiceErrorCodes.Cancelled,
                        "voice was disconnected or connected to another grant while leaving the previous one");
                }
            }
            await ConnectWithAsync(grant, opts, api, reuseKeys: false, next, nextDevicePub, ct);
        }

        private async Task ConnectWithAsync(SvVoiceGrant grant, SvVoiceOptions opts, VoiceApiClient api, bool reuseKeys,
            SvvClientHandle next, string nextDevicePub, CancellationToken ct)
        {
            _options = opts;
            _log = new VoiceLog(_options.Log ?? _defaultLogSink, _options.LogLevel);
            _api = api;

            ResetSession(keepKeys: reuseKeys);
            _grant = grant;
            int serial = ++_sessionSerial;

            try
            {
                if (reuseKeys) RestartAudio();
                else PrepareNativeClient(next, nextDevicePub);
                SetState(SvVoiceState.Connecting);
                await FetchTokenAndConnectAsync(serial, ct);
                await WaitForAdmissionAsync(ct);
            }
            catch (SvVoiceException e)
            {
                if (serial == _sessionSerial) EndAttempt(e.Error);
                throw;
            }
            catch (OperationCanceledException)
            {
                if (serial == _sessionSerial) EndAttempt(new SvVoiceError(SvVoiceErrorCodes.Cancelled, "connect cancelled"));
                throw;
            }
        }

        /// <summary>Fatal errors leave Failed; anything else leaves Disconnected so a later Join retries.</summary>
        private void EndAttempt(SvVoiceError e)
        {
            if (e.IsFatal) FailSession(e);
            else
            {
                StopNativeSession(sendDisconnect: true);
                _idleDisconnected = true;
                SetState(SvVoiceState.Disconnected);
                if (e.Code != SvVoiceErrorCodes.Cancelled) Raise(e);
            }
        }

        public async Task DisconnectAsync()
        {
            await LeaveGrantAsync(SvVoiceState.Disconnected, replacingClient: false);
            // The grant and device key stay until the next ConnectAsync, so reports still work after leaving.
        }

        /// <summary>
        /// Leaves the current grant: relay LEAVE (sv_disconnect), every channel, then POST /voice/leave signed with the
        /// current device key (5 s budget; a failure is only logged). StateChanged reports <paramref name="stateWhileLeaving"/>.
        /// <paramref name="replacingClient"/>: the native client is replaced right after, so its late events and timers
        /// are ignored while the leave is in flight (a refresh or reconnect of this grant must not start then).
        /// Returns the session serial this leave started; a different _sessionSerial afterwards means another call took over.
        /// </summary>
        private async Task<int> LeaveGrantAsync(SvVoiceState stateWhileLeaving, bool replacingClient)
        {
            var grant = _grant;
            var api = _api;
            bool hadToken = _tokenBytes != null;
            int serial = ++_sessionSerial;
            StopNativeSession(sendDisconnect: true);
            _desiredScopes.Clear();
            foreach (var c in _channels) c.IsJoined = false;
            _idleDisconnected = false;
            SetState(stateWhileLeaving);
            CancelAdmission(new SvVoiceException(SvVoiceErrorCodes.Cancelled, replacingClient ? "left for another grant" : "disconnected"));

            if (grant != null && api != null && hadToken && Live)
            {
                if (replacingClient) _replacingSerial = serial;
                try
                {
                    using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
                        await api.LeaveAsync(grant.VoiceKey, this, "normal", cts.Token);
                }
                catch (Exception e)
                {
                    _log.Debug("leave not acknowledged: " + e.Message);
                }
                finally
                {
                    if (_replacingSerial == serial) _replacingSerial = -1;
                }
            }
            return serial;
        }

        private static bool IsActive(SvVoiceState s) =>
            s == SvVoiceState.Connected || s == SvVoiceState.Connecting || s == SvVoiceState.Reconnecting;

        private VoiceApiClient NewApiClient(SvVoiceOptions o) =>
            new VoiceApiClient(o.ApiBaseUrl, _http, _clock, PackageVersion, o.RequestTimeoutSeconds, _platform.AllowInsecureHttp);

        private static SvVoiceException GrantExpired() =>
            new SvVoiceException(new SvVoiceError(SvVoiceErrorCodes.GrantExpired,
                "the voice grant has expired; ask your backend for a new one", isFatal: true));

        private static SvVoiceException RetiredGrant() =>
            new SvVoiceException(new SvVoiceError(SvVoiceErrorCodes.InvalidGrant,
                "this grant is bound to a device key that no longer exists (voice was shut down, or moved to another grant); " +
                "ask your backend for a new grant", isFatal: true));

        private static string Describe(SvVoiceGrant g) =>
            g.IsLobby ? "lobby " + g.LobbyId : "session " + g.SessionId.ToString(CultureInfo.InvariantCulture);

        /// <summary>Takes the pending client (NewDeviceKey's key) out of _pending for a connect that may first await a leave.</summary>
        private SvvClientHandle TakePending(out string devicePub)
        {
            var h = _pending;
            devicePub = _pendingDevicePub;
            _pending = SvvClientHandle.Null;
            _pendingDevicePub = null;
            return h;
        }

        /// <summary>A connect that took the pending client didn't happen: it is pending again, unless NewDeviceKey()
        /// made a newer key meanwhile (the newer one wins).</summary>
        private void ReturnPending(SvvClientHandle h, string devicePub)
        {
            if (!_host.IsLive(h)) return;
            if (_host.IsLive(_pending) && _pendingDevicePub != null)
            {
                _host.Destroy(h);
                return;
            }
            _host.Destroy(_pending); // a keyless client made for device enumeration, if any
            _pending = h;
            _pendingDevicePub = devicePub;
        }

        /// <summary>Stops every native thread (Editor reload, play-mode exit, quit). Synchronous.</summary>
        public void Shutdown(string reason)
        {
            _log.Info("shutdown: " + reason);
            ++_sessionSerial;
            RetireActiveKeys();
            _platform.ReleaseWifiLock();
            _host.ShutdownAll();
            _active = SvvClientHandle.Null;
            _pending = SvvClientHandle.Null;
            _activeDevicePub = _pendingDevicePub = null;
            _audioHandle = 0;
            _refTargetSet = _tapFallback = _effectFeeding = _loopbackInUse = false; // sv_shutdown_all cleared the reference target
            _appliedMicPermission = -1;
            _grant = null;
            _api = null;
            ResetSession();
            _desiredScopes.Clear();
            _deferred.Clear();
            CancelAdmission(new SvVoiceException(SvVoiceErrorCodes.Cancelled, "voice shut down: " + reason));
            CompleteInputSwitch();
            _state = SvVoiceState.Disconnected; // no StateChanged: subscribers may already be destroyed
        }

        // Voice keys (sha256 hex) whose device key is gone. Static: survives the facade's client being recreated
        // (Enter Play Mode without a domain reload); a domain reload clears it along with the game's grants.
        private static readonly HashSet<string> RetiredVoiceKeys = new HashSet<string>(StringComparer.Ordinal);
        private string _activeVoiceKeyHash; // the voice key that has signed with _active's device key

        private static string KeyHash(string voiceKey) => Sha256.HexOf(Utf8.Bytes(voiceKey));

        private static bool IsRetired(string voiceKey)
        {
            lock (RetiredVoiceKeys) return RetiredVoiceKeys.Contains(KeyHash(voiceKey));
        }

        private void RetireActiveKeys()
        {
            if (_activeVoiceKeyHash == null) return;
            lock (RetiredVoiceKeys) RetiredVoiceKeys.Add(_activeVoiceKeyHash);
            _activeVoiceKeyHash = null;
        }

        /// <summary>Tests only: forget retired keys between fixtures that reuse one voice key.</summary>
        internal static void ForgetRetiredVoiceKeys()
        {
            lock (RetiredVoiceKeys) RetiredVoiceKeys.Clear();
        }

        private void ResetSession(bool keepKeys = false)
        {
            _tokenBytes = null;
            _admit = null;
            if (!keepKeys) _voiceStaticPub = null;
            _policy = new SvVoicePolicy();
            _channels.Clear();
            _channelSnapshot = Array.Empty<SvVoiceChannel>();
            _ownMember = Svv.MemberNone;
            _self = null;
            _roster.Clear();
            _memberByKeyDirty = true;
            _wasAdmitted = false;
            _refreshInFlight = _refreshQueued = false;
            _refreshRetryAt = -1;
            _reconnectAt = -1;
            _reconnectInFlight = false;
            _reconnectAttempts = 0;
            _tokenRejects = 0;
            _lastCloseAction = NativeErrors.CloseAction.None;
            _idleSince = -1;
            _idleDisconnected = false;
            _captureRunning = _outputRunning = false;
            _captureFailed = _outputFailed = false;
            _routeWatch.Stop();
            _lastDeviceErrorInput = -1;
            _appliedGain = -1f;
            _appliedListenerPause = -1;
            _appliedPaused = -1;
            _appliedHeadsetRemoved = -1;
            _micSilenced = false;
            _lastError = null;
            _blocked.Clear();
            _connectedRelay = null;
            if (!_transmitToExplicit) _transmitTo = SvVoiceScope.Proximity;
        }

        /// <summary>Makes <paramref name="next"/> (the client NewDeviceKey() made, taken from _pending) the active client
        /// for a new grant, or a fresh client when it isn't live. The previous active client and its keys are destroyed.</summary>
        private void PrepareNativeClient(SvvClientHandle next, string nextDevicePub)
        {
            var err = _host.EnsureLoaded();
            if (err != null) throw new SvVoiceException(err);

            RetireActiveKeys(); // the previous grant can't sign again once its client is replaced
            if (_host.IsLive(next))
            {
                if (!_active.Equals(next)) _host.Destroy(_active);
                _active = next;
                _activeDevicePub = nextDevicePub;
            }
            else
            {
                // No NewDeviceKey(): a fresh key per grant; the first POST /voice/token binds it.
                _host.Destroy(_active);
                _active = _host.CreateClient(_platform.IsEditor);
                _activeDevicePub = null;
            }

            if (_activeDevicePub == null)
            {
                var dpub = new byte[32];
                CheckThrow(_n.GenerateDeviceKey(_active.Value, dpub), "sv_generate_device_key");
                _activeDevicePub = Base64Url.Encode(dpub);
            }

            var vpub = new byte[32];
            CheckThrow(_n.GenerateVoiceKey(_active.Value, vpub), "sv_generate_voice_key");
            _voiceStaticPub = Base64Url.Encode(vpub);
            _audioHandle = _active.Value;

            ConfigureAudio();
            StartOutput();
            ApplyOutputGain();
            NotifyPaused();
            if (!_inputFocus) _n.NotifyPlatform(_active.Value, Svv.PlatformInputFocus, 0);
            OnNativeClientReady();
        }

        /// <summary>Asks native for the voice output stream (DEVICE START CONTRACT): SV_OK means it is wanted and its
        /// STARTED or ERROR event follows; a failure is reported by native's events (see AcceptStart).</summary>
        private void StartOutput()
        {
            _outputFailed = false;
            _outputRunning = AcceptStart(_n.StartOutput(_active.Value), input: false);
        }

        /// <summary>Asks native for the microphone stream; same rules as StartOutput.</summary>
        private void StartCapture()
        {
            _captureFailed = false;
            _captureRunning = AcceptStart(_n.StartCapture(_active.Value), input: true);
        }

        /// <summary>
        /// The result of sv_start_capture / sv_start_output, which is provisional (svvoice.h DEVICE START CONTRACT). Returns
        /// whether the stream is now wanted natively. Every start failure is raised exactly once, from native's events,
        /// never from this result when an event reports it:
        /// <list type="bullet">
        /// <item>ABI 1.3 device failure (SV_ERR_DEVICE / SV_ERR_MIC_PERMISSION_DENIED): whether the open failed within the
        /// call's ~30 ms or later, native queues SV_EVENT_DEVICE ERROR + SV_EVENT_ERROR; the SV_EVENT_ERROR is raised.</item>
        /// <item>Refusals before any device work (SV_ERR_NOT_PERMITTED; SV_ERR_MIC_PERMISSION_DENIED while the app reported
        /// the permission denied): SV_EVENT_ERROR, raised (every ABI minor).</item>
        /// <item>Older binaries: a failed open queues SV_EVENT_DEVICE ERROR only; that event is raised.</item>
        /// <item>Anything else (SV_ERR_INVALID_STATE, ...) has no event and is raised here.</item>
        /// </list>
        /// ABI 1.3 does not remember a start that failed at once, so C# marks it failed and starts it again when the app
        /// regains focus (RetryFailedDevices), like a stream that failed later.
        /// </summary>
        private bool AcceptStart(int r, bool input)
        {
            string call = input ? "sv_start_capture" : "sv_start_output";
            switch (r)
            {
                case Svv.Ok:
                    return true;
                case Svv.ErrDevice:
                case Svv.ErrMicPermissionDenied:
                case Svv.ErrNotPermitted:
                    if (r != Svv.ErrNotPermitted && _host.AbiMinor >= Svv.MinorPlatformDevices)
                    {
                        if (input) _captureFailed = true;
                        else _outputFailed = true;
                    }
                    _log.Info(call + ": " + _n.ResultName(r) + " (raised from its event)");
                    return false;
                case Svv.ErrInvalidHandle:
                    _log.Warn(call + ": stale native handle");
                    return false;
                default:
                    Raise(new SvVoiceError(NativeErrors.CodeFor(r) ?? SvVoiceErrorCodes.Internal,
                        (input ? "the microphone" : "voice output") + " could not start (" + _n.ResultName(r) + ")" +
                        (input ? "; you can still listen" : ""), nativeCode: r));
                    return false;
            }
        }

        /// <summary>Same grant, same native client and keys: reapply the audio configuration (OutputMode may have
        /// changed while disconnected) and restart output.</summary>
        private void RestartAudio()
        {
            _n.StopCapture(_active.Value);
            _n.StopOutput(_active.Value);
            _captureRunning = _outputRunning = false;
            _captureFailed = _outputFailed = false;
            _audioHandle = _active.Value;
            ConfigureAudio();
            StartOutput();
            ApplyOutputGain();
            NotifyPaused();
            OnNativeClientReady();
        }

        /// <summary>The active client is configured: echo-reference routing, microphone permission and host telemetry
        /// (all minor 1; skipped on a minor-0 binary).</summary>
        private void OnNativeClientReady()
        {
            SetupReferenceRouting();
            _appliedMicPermission = -1;
            ForwardMicPermission();
            _telemetryDirty = true;
        }

        /// <summary>ABI 1.3, Windows: the output device's loopback may be the echo reference (Auto/MixerEffect only:
        /// ListenerTap asks for the tap alone, Off for no game reference).</summary>
        private bool LoopbackReferenceAllowed =>
            _options.UseLoopbackEchoReference &&
            (_options.EchoReference == SvEchoReference.Auto || _options.EchoReference == SvEchoReference.MixerEffect);

        private unsafe void ConfigureAudio()
        {
            // Capture is started by this class (permission, age and transmit mode gate it), never automatically.
            uint flags = Svv.AudioFlagsExplicit | Svv.AudioFlagSpatialize | Svv.AudioFlagHighPass |
                         Svv.AudioFlagNoiseSuppression | Svv.AudioFlagAgc | Svv.AudioFlagLoudnessNormalize;
            if (_host.AbiMinor >= Svv.MinorPlatformDevices && !LoopbackReferenceAllowed) flags |= Svv.AudioFlagNoLoopbackReference;
            var cfg = new SvvAudioConfig
            {
                struct_size = (uint)Marshal.SizeOf<SvvAudioConfig>(),
                backend = Svv.BackendPlatform,
                output_mode = _outputMode == SvOutputMode.UnityMixer ? Svv.OutputUnityMixer : Svv.OutputNative,
                sample_rate = _outputMode == SvOutputMode.UnityMixer ? _platform.OutputSampleRate : 0,
                frame_ms = 20,
                output_channels = 2,
                aec_mode = Svv.AecOn,
                flags = flags,
            };
            if (!SvvStrings.Write(cfg.input_device_id, 128, _inputDeviceId))
                throw new SvVoiceException(SvVoiceErrorCodes.BadRequest, "input device id too long");
            int r = _n.ConfigureAudio(_active.Value, ref cfg);
            if (r == Svv.ErrUnsupported && _outputMode == SvOutputMode.UnityMixer)
                throw new SvVoiceException(new SvVoiceError(SvVoiceErrorCodes.AudioDeviceError,
                    "Unity-mixer mode needs a 48000 Hz output (Project Settings > Audio > System Sample Rate); this project runs at " +
                    _platform.OutputSampleRate.ToString(CultureInfo.InvariantCulture) + " Hz", nativeCode: r));
            CheckThrow(r, "sv_configure_audio");
        }

        private async Task FetchTokenAndConnectAsync(int serial, CancellationToken ct)
        {
            var tr = await _api.RequestTokenAsync(_grant.VoiceKey, this, BuildTokenRequest(), ct);
            if (serial != _sessionSerial || !Live)
                throw new SvVoiceException(SvVoiceErrorCodes.Cancelled, "voice was disconnected while connecting");
            var connect = ApplyToken(tr, refresh: false);
            ForwardServerClockOffset();
            int r = _n.Connect(_active.Value, ref connect, _tokenBytes, _tokenBytes.Length);
            if (r != Svv.Ok) throw new SvVoiceException(NativeErrors.ToError(r, "sv_connect", _n));
            _connectedRelay = tr.Relay;
            ApplyTransmit();
            uint h = _audioHandle;
            if (h != 0) _n.SetPushToTalk(h, _ptt);
            if (_deafened) _n.SetDeafened(_active.Value, 1);
            if (_muted) _n.SetSelfMute(_active.Value, 1);
        }

        private TokenRequest BuildTokenRequest() => new TokenRequest
        {
            PackageVersion = PackageVersion,
            VoiceStaticKey = _voiceStaticPub, // the device key goes in the X-SV-Voice-Device-Key header
            Platform = _platform.PlatformName,
            OutputMode = _outputMode == SvOutputMode.UnityMixer ? "unity_mixer" : "native",
            UnityVersion = _platform.UnityVersion,
            NativeBuild = _host.Build?.Version,
        };

        /// <summary>Validates and applies a token response; returns the connect parameters for sv_connect.</summary>
        internal unsafe SvvConnectParams ApplyToken(TokenResponse tr, bool refresh)
        {
            string bad = ValidateTokenResponse(tr, out byte[] token, out byte[] relayKey, out byte[] admit, out byte env);
            if (bad != null)
                throw new SvVoiceException(new SvVoiceError(SvVoiceErrorCodes.ServerError, "token response: " + bad));

            string oldTeamRoom = RoomOf(SvVoiceScope.Team);
            _tokenBytes = token;
            _admit = admit;

            // Policy. The age check fails closed: a missing or unknown age is treated as under 13 (listen-only).
            string rawAge = tr.Policy?.Age;
            string age = NormalizeAge(rawAge);
            if (age != rawAge)
                _log.Warn("the token response has no recognised policy.age (" + (rawAge ?? "missing") +
                          "); treating this player as under 13: listen-only");
            var p = new SvVoicePolicy
            {
                TransmitDefault = ParseTransmit(tr.Policy?.TransmitDefault),
                OpenMicAllowed = tr.Policy?.OpenMicAllowed ?? false,
                AgeCategory = age,
                AudibleDistance = tr.Policy?.Positional?.AudibleDistance ?? 25f,
                Rolloff = tr.Policy?.Positional?.Rolloff ?? 1f,
                IdleDisconnectSeconds = tr.Policy?.IdleDisconnectSeconds ?? 60,
            };
            _policy = p;
            // The game's policy picks the default unless the game set TransmitMode itself; EffectiveTransmit
            // still refuses open mic when the policy doesn't allow it.
            if (!refresh && !_transmitRequestedExplicit) _transmitRequested = p.TransmitDefault;
            _poses.MaxDistance = p.AudibleDistance;

            // Channels (keep join state by scope)
            _channels.Clear();
            foreach (var c in tr.Channels)
            {
                var scope = ParseScope(c.Scope);
                bool speak = c.Speak && !p.IsChild;
                var ch = new SvVoiceChannel(c.Index, scope, c.Room, speak, c.Listen ?? true);
                ch.IsJoined = _desiredScopes.Contains(scope);
                _channels.Add(ch);
            }
            _channels.Sort((a, b) => a.Index.CompareTo(b.Index));
            _channelSnapshot = _channels.ToArray();
            if (!_transmitToExplicit) _transmitTo = DefaultTransmitScope();
            if (!refresh && _grant != null && !string.Equals(tr.LobbyId, _grant.LobbyId, StringComparison.Ordinal) &&
                (tr.LobbyId != null || _grant.IsLobby))
                _log.Warn("the token response is for lobby " + (tr.LobbyId ?? "(none)") + " but the grant is for " + Describe(_grant));

            // Blocks and self
            _blocked.Clear();
            if (tr.MyBlocks != null)
                foreach (var b in tr.MyBlocks)
                    if (!string.IsNullOrEmpty(b)) _blocked.Add(b);
            if (tr.Participant != null)
            {
                _self = new SvVoiceParticipant(_ownMember, tr.Participant.Id ?? "", tr.Participant.DisplayName ?? "",
                    tr.Participant.GameRef ?? "", isSelf: true)
                {
                    IsObserver = tr.Participant.Observer,
                    CanSpeak = AnyChannelSpeakable(tr, p.IsChild),
                    IsSelfMuted = _muted,
                };
            }

            if (refresh)
            {
                string newTeamRoom = RoomOf(SvVoiceScope.Team);
                if (oldTeamRoom != newTeamRoom)
                    RaiseModerated(new SvModerationNotice(SvModerationKind.TeamChanged, MaskOf(SvVoiceScope.Team), 0,
                        newTeamRoom == null ? "removed from team radio" : "moved to another team"));
            }

            var cp = new SvvConnectParams
            {
                struct_size = (uint)Marshal.SizeOf<SvvConnectParams>(),
                flags = 0,
                relay_port = (ushort)tr.Relay.UdpPort,
                protocol_version = (byte)(tr.Relay.Protocol <= 0 ? Svv.ProtocolVersion : tr.Relay.Protocol),
                env = env,
                listen_mask = (byte)DesiredMask(),
                self_flags = (byte)((_deafened ? 2 : 0) | (_muted ? 1 : 0)),
                refresh_after_s = (ushort)Num.Clamp(tr.RefreshAfterSeconds <= 0 ? 600 : tr.RefreshAfterSeconds, 30, 3600),
            };
            SvvStrings.Write(cp.relay_host, 64, tr.Relay.Host);
            SvvStrings.Write(cp.relay_id, 36, tr.Relay.Id);
            SvvStrings.Copy(cp.relay_static_public_key, relayKey, 32);
            SvvStrings.Copy(cp.admit, admit, 28);
            return cp;
        }

        private static bool AnyChannelSpeakable(TokenResponse tr, bool isChild)
        {
            if (isChild) return false;
            foreach (var c in tr.Channels) if (c.Speak) return true;
            return false;
        }

        /// <summary>"TN" and "AD" pass; anything else, a missing age included, becomes "CH" (fail closed).</summary>
        internal static string NormalizeAge(string age)
        {
            string a = age?.Trim().ToUpperInvariant();
            return a == "AD" || a == "TN" ? a : "CH";
        }

        /// <summary>True when the response names a different relay than the one we are connected to (id, host, port,
        /// key, protocol or env): sv_refresh_token would fail native's relay cross-check, so reconnect instead.</summary>
        internal static bool RelayMoved(RelayInfo current, TokenResponse tr)
        {
            var next = tr?.Relay;
            if (current == null || next == null) return false;
            return !string.Equals(current.Id, next.Id, StringComparison.Ordinal) ||
                   !string.Equals(current.Host, next.Host, StringComparison.OrdinalIgnoreCase) ||
                   current.UdpPort != next.UdpPort ||
                   !string.Equals(current.PublicKey, next.PublicKey, StringComparison.Ordinal) ||
                   (current.Protocol <= 0 ? Svv.ProtocolVersion : current.Protocol) != (next.Protocol <= 0 ? Svv.ProtocolVersion : next.Protocol) ||
                   (!string.IsNullOrEmpty(next.Env) && !string.IsNullOrEmpty(current.Env) &&
                    !string.Equals(current.Env, next.Env, StringComparison.Ordinal));
        }

        internal static string ValidateTokenResponse(TokenResponse tr, out byte[] token, out byte[] relayKey,
            out byte[] admit, out byte env)
        {
            token = relayKey = admit = null;
            env = 0;
            if (tr == null) return "empty";
            if (!Base64Url.TryDecode(tr.Token, out token) || token.Length == 0 || token.Length > Svv.MaxTokenBytes)
                return "token is not base64url or is too long";
            var r = tr.Relay;
            if (r == null) return "no relay";
            if (string.IsNullOrEmpty(r.Host) || Utf8.Bytes(r.Host).Length >= 64) return "relay.host";
            if (r.UdpPort <= 0 || r.UdpPort > 65535) return "relay.udpPort";
            if (string.IsNullOrEmpty(r.Id) || r.Id.Length > 32) return "relay.id";
            foreach (char c in r.Id) if (c < 0x21 || c > 0x7e) return "relay.id";
            if (!Base64Url.TryDecode(r.PublicKey, out relayKey) || relayKey.Length != 32) return "relay.publicKey";
            if (!Base64Url.TryDecode(r.Admit, out admit) || admit.Length != 28) return "relay.admit";
            if (tr.Channels == null || tr.Channels.Count == 0 || tr.Channels.Count > Svv.MaxChannels) return "channels";
            var seen = new HashSet<int>();
            foreach (var c in tr.Channels)
            {
                if (c == null || c.Index < 0 || c.Index >= Svv.MaxChannels || !seen.Add(c.Index)) return "channels[].index";
                if (string.IsNullOrEmpty(c.Room) || c.Room.Length > 64) return "channels[].room";
            }
            string envText = !string.IsNullOrEmpty(r.Env) ? r.Env : tr.Channels[0].Room.Substring(0, 1);
            if (envText != "p" && envText != "s" && envText != "d") return "relay.env";
            env = (byte)envText[0];
            return null;
        }

        private async Task WaitForAdmissionAsync(CancellationToken ct)
        {
            if (_state == SvVoiceState.Connected) return;
            if (_admissionWaiter == null || _admissionWaiter.Task.IsCompleted)
            {
                _admissionWaiter = new TaskCompletionSource<bool>();
                _admissionDeadline = _clock.MonotonicSeconds + AdmissionTimeoutSeconds;
            }
            var waiter = _admissionWaiter;
            using (ct.Register(() => waiter.TrySetCanceled()))
                await waiter.Task;
        }

        private void CompleteAdmission()
        {
            var w = _admissionWaiter;
            _admissionWaiter = null;
            if (w != null) _deferred.Add(() => w.TrySetResult(true));
        }

        private void CancelAdmission(Exception e)
        {
            var w = _admissionWaiter;
            _admissionWaiter = null;
            if (w != null) _deferred.Add(() => w.TrySetException(e));
        }

        private void StopNativeSession(bool sendDisconnect)
        {
            _reconnectAt = -1;
            _refreshQueued = false;
            _platform.ReleaseWifiLock();
            if (Live)
            {
                if (sendDisconnect) _n.Disconnect(_active.Value, 0);
                if (_captureRunning) _n.StopCapture(_active.Value);
            }
            _captureRunning = false;
            foreach (var p in _roster.All) p.IsSpeaking = false;
            _roster.Clear();
            _memberByKeyDirty = true;
            _ownMember = Svv.MemberNone;
        }

        private void FailSession(SvVoiceError e)
        {
            var err = e.IsFatal ? e : new SvVoiceError(e.Code, e.Message, isFatal: true, e.HttpStatus, e.NativeCode, e.Reason);
            StopNativeSession(sendDisconnect: true);
            _lastError = err;
            SetState(SvVoiceState.Failed);
            CancelAdmission(new SvVoiceException(err));
            Raise(err);
        }

        // ------------------------------------------------------------------------------------------------
        // Channels
        // ------------------------------------------------------------------------------------------------

        public async Task<SvVoiceChannel> JoinAsync(SvVoiceScope scope, CancellationToken ct)
        {
            if (_grant == null)
                throw new SvVoiceException(SvVoiceErrorCodes.NotConnected, "call ConnectAsync with a grant before JoinAsync");
            if (_state == SvVoiceState.Failed)
                throw new SvVoiceException(_lastError ?? new SvVoiceError(SvVoiceErrorCodes.NotConnected, "voice failed"));

            _desiredScopes.Add(scope);
            _idleSince = -1;

            if (_state == SvVoiceState.Disconnected)
                await ReconnectFromIdleAsync(ct); // idle timeout or an earlier DisconnectAsync: fresh token, same grant
            else if (_state != SvVoiceState.Connected)
                await WaitForAdmissionAsync(ct);

            var ch = ChannelFor(scope);
            if (ch == null)
            {
                _desiredScopes.Remove(scope);
                string hint = _grant.IsLobby ? " (a lobby grant has only the Lobby channel)"
                    : scope == SvVoiceScope.Lobby ? " (the Lobby channel comes with a lobby grant)" : "";
                throw new SvVoiceException(scope == SvVoiceScope.Team ? SvVoiceErrorCodes.TeamNotAssigned : SvVoiceErrorCodes.ChannelNotGranted,
                    "this player was not granted a " + scope + " channel" + hint);
            }
            if (!ch.CanListen)
            {
                _desiredScopes.Remove(scope);
                throw new SvVoiceException(SvVoiceErrorCodes.ChannelNotGranted, scope + " channel is not listenable");
            }

            if (Live && _state == SvVoiceState.Connected)
            {
                int r = _n.JoinChannel(_active.Value, (byte)ch.Index);
                if (r != Svv.Ok && r != Svv.ErrNotConnected)
                {
                    _desiredScopes.Remove(scope);
                    throw new SvVoiceException(NativeErrors.ToError(r, "sv_join_channel", _n));
                }
            }
            ch.IsJoined = true;

            if (ch.CanSpeak && _options.RequestMicPermissionOnJoin && !_policy.IsChild)
            {
                var perm = _platform.MicPermission;
                if ((perm == SvMicPermission.NotDetermined || perm == SvMicPermission.Denied) && !_micRequestInFlight)
                    await RequestMicPermissionAsync();
            }
            ApplyTransmit();
            return ch;
        }

        public Task LeaveAsync(SvVoiceScope scope)
        {
            _desiredScopes.Remove(scope);
            var ch = ChannelFor(scope);
            if (ch != null)
            {
                if (Live && _state == SvVoiceState.Connected)
                    Check(_n.LeaveChannel(_active.Value, (byte)ch.Index), "sv_leave_channel");
                ch.IsJoined = false;
            }
            if (_desiredScopes.Count == 0) _idleSince = _clock.MonotonicSeconds;
            ApplyTransmit();
            return Task.CompletedTask;
        }

        private async Task ReconnectFromIdleAsync(CancellationToken ct)
        {
            if (_grant.IsExpired(_clock.UtcNow))
                throw new SvVoiceException(new SvVoiceError(SvVoiceErrorCodes.GrantExpired, "the voice grant has expired", isFatal: true));
            if (!Live)
                throw new SvVoiceException(new SvVoiceError(SvVoiceErrorCodes.NotConnected,
                    "voice was shut down and its device key is gone; get a new grant and call ConnectAsync", isFatal: true));
            int serial = ++_sessionSerial;
            _idleDisconnected = false;
            if (!_outputRunning) StartOutput();
            SetState(SvVoiceState.Connecting);
            try
            {
                await FetchTokenAndConnectAsync(serial, ct);
                await WaitForAdmissionAsync(ct);
            }
            catch (SvVoiceException e)
            {
                if (serial == _sessionSerial) EndAttempt(e.Error);
                throw;
            }
        }

        private void IdleDisconnect()
        {
            _log.Info("no channel joined for " + _policy.IdleDisconnectSeconds + " s: disconnecting until the next join");
            StopNativeSession(sendDisconnect: true);
            if (Live && _outputRunning) _n.StopOutput(_active.Value);
            _outputRunning = _outputFailed = false;
            _idleDisconnected = true;
            _idleSince = -1;
            SetState(SvVoiceState.Disconnected);
        }

        private SvVoiceChannel ChannelFor(SvVoiceScope scope)
        {
            foreach (var c in _channels) if (c.Scope == scope) return c;
            return null;
        }

        // The channel a player talks on by default: the in-world channel first, then the flat lobby/session rooms, team
        // radio last (usually held on a button). A lobby grant has only Lobby; a session grant normally Proximity.
        private static readonly SvVoiceScope[] TransmitPreference =
        {
            SvVoiceScope.Proximity, SvVoiceScope.Lobby, SvVoiceScope.Session, SvVoiceScope.Party, SvVoiceScope.Team, SvVoiceScope.TryOut,
        };

        /// <summary>TransmitTo until the game sets it: the first granted channel you may speak on, in TransmitPreference
        /// order (else the first granted one; Proximity before any token).</summary>
        internal SvVoiceScope DefaultTransmitScope()
        {
            foreach (var s in TransmitPreference)
                if (ChannelFor(s)?.CanSpeak == true) return s;
            foreach (var s in TransmitPreference)
                if (ChannelFor(s) != null) return s;
            return SvVoiceScope.Proximity;
        }

        private string RoomOf(SvVoiceScope scope) => ChannelFor(scope)?.Room;
        private int MaskOf(SvVoiceScope scope) { var c = ChannelFor(scope); return c == null ? 0 : 1 << c.Index; }

        private int DesiredMask()
        {
            int m = 0;
            foreach (var c in _channels)
                if (c.CanListen && _desiredScopes.Contains(c.Scope)) m |= 1 << c.Index;
            return m;
        }

        private int ProximityMask()
        {
            int m = 0;
            foreach (var c in _channels) if (c.Scope == SvVoiceScope.Proximity) m |= 1 << c.Index;
            return m;
        }

        private void ApplyDesiredChannels()
        {
            if (!Live) return;
            foreach (var c in _channels)
            {
                bool want = c.CanListen && _desiredScopes.Contains(c.Scope);
                if (want) Check(_n.JoinChannel(_active.Value, (byte)c.Index), "sv_join_channel");
                c.IsJoined = want;
            }
            if (_desiredScopes.Count == 0 && _idleSince < 0) _idleSince = _clock.MonotonicSeconds;
        }

        // ------------------------------------------------------------------------------------------------
        // Transmit and capture
        // ------------------------------------------------------------------------------------------------

        private bool AnyJoinedSpeakable()
        {
            foreach (var c in _channels) if (c.IsJoined && c.CanSpeak) return true;
            return false;
        }

        private bool MicAllowed()
        {
            var p = _platform.MicPermission;
            return p == SvMicPermission.Granted || p == SvMicPermission.NotRequired;
        }

        private SvTransmitMode EffectiveTransmit()
        {
            if (_policy.IsChild || !AnyJoinedSpeakable() || !MicAllowed()) return SvTransmitMode.Off;
            if (_transmitRequested == SvTransmitMode.OpenMic && !_policy.OpenMicAllowed) return SvTransmitMode.PushToTalk;
            return _transmitRequested;
        }

        private SvVoiceChannel TransmitChannel()
        {
            var preferred = ChannelFor(_transmitTo);
            if (preferred != null && preferred.IsJoined && preferred.CanSpeak) return preferred;
            foreach (var c in _channels) if (c.IsJoined && c.CanSpeak) return c;
            return null;
        }

        private void ApplyTransmit()
        {
            if (!Live) return;
            var mode = EffectiveTransmit();
            var ch = TransmitChannel();
            int nativeMode = mode == SvTransmitMode.OpenMic ? Svv.TransmitOpenMic
                : mode == SvTransmitMode.PushToTalk ? Svv.TransmitPushToTalk : Svv.TransmitOff;
            if (ch == null) nativeMode = Svv.TransmitOff;
            int r = _n.SetTransmitMode(_active.Value, nativeMode, (byte)(ch?.Index ?? 0));
            if (r == Svv.ErrNotPermitted) _log.Warn("relay token forbids speaking on " + ch);
            else Check(r, "sv_set_transmit_mode");
            UpdateCapture();
        }

        /// <summary>Capture runs while a speak-enabled channel is joined and the player may and wants to talk;
        /// push-to-talk gates only what is sent, so the echo canceller converges before the first word.</summary>
        private void UpdateCapture()
        {
            if (!Live) return;
            ForwardMicPermission();
            bool want = CaptureWanted();
            // SV_OK means "wanted" (native's capture_running); whether the microphone opened is in the device events.
            if (want && !_captureRunning) StartCapture();
            else if (!want && _captureRunning)
            {
                _n.StopCapture(_active.Value); // never waits for the device; no STARTED/ERROR of the stopped start follows
                _captureRunning = false;
                _captureFailed = false;
            }
        }

        private bool CaptureWanted()
        {
            bool connected = _state == SvVoiceState.Connected || _state == SvVoiceState.Connecting || _state == SvVoiceState.Reconnecting;
            return connected && EffectiveTransmit() != SvTransmitMode.Off;
        }

        /// <summary>Whether output is still wanted after its start failed at once (native dropped it).</summary>
        private bool DroppedOutputWanted() => !_idleDisconnected && _state != SvVoiceState.Failed;

        /// <summary>ABI 1.3, when the app regains focus (for example after the player allowed the microphone in Windows
        /// privacy settings): a failed stream native still wants is retried by starting it again (DEVICE START CONTRACT 4);
        /// one whose start failed at once (native dropped it) is started afresh if voice still wants it.
        /// <paramref name="droppedOnly"/>: only the latter, for callers that already had native retry the ones it wants.</summary>
        private void RetryFailedDevices(bool droppedOnly = false)
        {
            if (!Live) return;
            if (_outputFailed && (_outputRunning ? !droppedOnly : DroppedOutputWanted()))
            {
                _log.Info("retrying the voice output device");
                StartOutput();
            }
            if (_captureFailed && (!_captureRunning || !droppedOnly))
            {
                _log.Info("retrying the microphone");
                if (_captureRunning) StartCapture();
                else
                {
                    _captureFailed = false;
                    UpdateCapture();
                }
            }
        }

        /// <summary>[any thread] Lock-free: goes straight to sv_set_push_to_talk.</summary>
        public void SetPushToTalk(bool pressed)
        {
            _ptt = pressed ? 1 : 0;
            uint h = _audioHandle;
            if (h != 0) _n.SetPushToTalk(h, _ptt);
        }

        /// <summary>Tells native the microphone permission when it changed (minor 1): while denied, native refuses
        /// capture with SV_DETAIL_MIC_PERMISSION_DENIED and stops a running one. Sent on every platform and Android API level
        /// as soon as the client exists: ABI 1.3 on Android 10/11 (API 29/30) has no native permission query and uses this
        /// report to tell a refused microphone (mic_permission_denied) from a broken one. True when a new value was sent.</summary>
        private bool ForwardMicPermission()
        {
            if (!Live || _host.AbiMinor < 1) return false;
            int v;
            switch (_platform.MicPermission)
            {
                case SvMicPermission.Granted:
                case SvMicPermission.NotRequired:
                    v = 1;
                    break;
                default:
                    // Denied, DeniedPermanently, or NotDetermined: Android hasn't granted RECORD_AUDIO (not asked yet in this
                    // process, or refused in an earlier run), which is what the OS would answer an open. C# doesn't start
                    // capture until it is granted anyway.
                    v = 0;
                    break;
            }
            if (v == _appliedMicPermission) return false;
            _appliedMicPermission = v;
            Check(_n.NotifyPlatform(_active.Value, Svv.PlatformMicPermission, v), "sv_notify_platform(mic_permission)");
            return true;
        }

        public async Task<SvMicPermission> RequestMicPermissionAsync()
        {
            _micRequestInFlight = true;
            try
            {
                var result = await _platform.RequestMicPermissionAsync();
                if (result == SvMicPermission.Denied || result == SvMicPermission.DeniedPermanently)
                    Raise(new SvVoiceError(SvVoiceErrorCodes.MicPermissionDenied,
                        result == SvMicPermission.DeniedPermanently
                            ? "microphone permission denied permanently; the player can enable it in system settings. Listening still works."
                            : "microphone permission denied; listening still works"));
                ApplyTransmit();
                return result;
            }
            finally
            {
                _micRequestInFlight = false;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Host signals (from SvVoiceRunner / Editor)
        // ------------------------------------------------------------------------------------------------

        public void SetHostOutput(float listenerVolume, bool listenerPaused, bool editorMuted)
        {
            _hostListenerVolume = Num.Clamp01(listenerVolume);
            _hostListenerPaused = listenerPaused;
            _hostEditorMuted = editorMuted;
            ApplyOutputGain();
        }

        private void ApplyOutputGain()
        {
            uint h = _audioHandle;
            if (h == 0 || !Live) return;
            bool follow = _options.FollowAudioListener;
            float gain = _outputVolume * (follow ? _hostListenerVolume : 1f) * (_hostEditorMuted ? 0f : 1f);
            if (Math.Abs(gain - _appliedGain) > 1e-4f)
            {
                _appliedGain = gain;
                _n.SetOutputVolume(h, gain);
            }
            int lp = follow && _hostListenerPaused ? 1 : 0;
            if (lp != _appliedListenerPause)
            {
                _appliedListenerPause = lp;
                _n.NotifyPlatform(_active.Value, Svv.PlatformListenerPause, lp);
            }
        }

        public void SetAppPaused(bool paused)
        {
            _appPaused = paused;
            NotifyPaused();
            if (paused) _platform.ReleaseWifiLock();
            else if (_state == SvVoiceState.Connected && _options.UseLowLatencyWifiLock) _platform.AcquireWifiLock();
        }

        public void SetEditorPaused(bool paused)
        {
            _editorPaused = paused;
            NotifyPaused();
        }

        /// <summary>Headset on or off (Quest proximity sensor). Independent of app pause: putting it back on never
        /// resumes a paused app.</summary>
        public void SetHeadsetWorn(bool worn)
        {
            _headsetRemoved = !worn;
            NotifyPaused();
        }

        /// <summary>
        /// App pause (Unity's pause or the Editor's) and headset removal reach native as two signals. ABI 1.3 keeps them
        /// as two flags (either one closes the device streams; both must clear to reopen them). Older binaries stored
        /// HEADSET_REMOVED into the app-paused flag, so a headset put back on would resume a paused app: there the headset
        /// is folded into APP_PAUSED and HEADSET_REMOVED is never sent.
        /// </summary>
        private void NotifyPaused()
        {
            if (!Live) return;
            bool separate = _host.AbiMinor >= Svv.MinorPlatformDevices;
            int v = _appPaused || _editorPaused || (!separate && _headsetRemoved) ? 1 : 0;
            if (v != _appliedPaused)
            {
                _appliedPaused = v;
                Check(_n.NotifyPlatform(_active.Value, Svv.PlatformAppPaused, v), "sv_notify_platform(app_paused)");
            }
            if (!separate) return;
            int h = _headsetRemoved ? 1 : 0;
            if (h == _appliedHeadsetRemoved) return;
            _appliedHeadsetRemoved = h;
            Check(_n.NotifyPlatform(_active.Value, Svv.PlatformHeadsetRemoved, h), "sv_notify_platform(headset_removed)");
        }

        public void SetInputFocus(bool hasFocus)
        {
            if (_inputFocus == hasFocus) return;
            _inputFocus = hasFocus;
            if (Live) Check(_n.NotifyPlatform(_active.Value, Svv.PlatformInputFocus, hasFocus ? 1 : 0), "sv_notify_platform(input_focus)");
            if (hasFocus) RetryFailedDevices();
        }

        public void SetUnityAudioInfo(int sampleRate, int dspBufferSize, int dspBufferCount)
        {
            lock (_statsLock)
            {
                _stats.UnityOutputSampleRate = sampleRate;
                _stats.UnityDspBufferSize = dspBufferSize;
                _stats.UnityDspBufferCount = dspBufferCount;
            }
            _telemetryDirty = true; // the DSP buffer seeds native's game-reference timeline
        }

        /// <summary>Main thread, once a frame per audio component: the largest gap between two audio-thread callbacks.
        /// A frame with a gap over twice the DSP period counts as one audio-thread stall (host telemetry).</summary>
        public void ReportAudioThreadGap(float maxGapMs)
        {
            float stallMs;
            lock (_statsLock)
            {
                if (maxGapMs > _stats.AudioThreadMaxGapMs) _stats.AudioThreadMaxGapMs = maxGapMs;
                int rate = _stats.UnityOutputSampleRate > 0 ? _stats.UnityOutputSampleRate : Svv.SampleRate;
                int length = _stats.UnityDspBufferSize > 0 ? _stats.UnityDspBufferSize : 1024;
                stallMs = 2000f * length / rate;
            }
            if (maxGapMs > _gapSinceReport) _gapSinceReport = maxGapMs;
            if (maxGapMs > stallMs && _stallCountedTick != _tickCount)
            {
                _stallCountedTick = _tickCount;
                _audioThreadStalls++;
            }
        }

        /// <summary>Main thread: the listener tap's latest sv_push_game_reference result, sent when it changes.
        /// SV_ERR_UNSUPPORTED means Unity's output rate can't feed the echo canceller: surfaced once.</summary>
        public void ReportListenerTapResult(int result, int sampleRate)
        {
            _lastTapResult = result;
            if (result == Svv.ErrUnsupported)
            {
                ReportReferenceRateUnsupported(sampleRate, result);
            }
            else if (result == Svv.Ok)
            {
                _gameRefUnsupported = false;
            }
            else if (result != Svv.ErrInvalidHandle)
            {
                _log.Debug("listener tap: sv_push_game_reference " + _n.ResultName(result));
            }
        }

        /// <summary>The game-audio reference can't be used at this output rate: one non-fatal error per client and
        /// Stats.GameReference = UnsupportedSampleRate. Voice keeps working.</summary>
        private void ReportReferenceRateUnsupported(int sampleRate, int nativeCode)
        {
            _gameRefUnsupported = true;
            if (_gameRefUnsupportedRaised) return;
            _gameRefUnsupportedRaised = true;
            Raise(new SvVoiceError(SvVoiceErrorCodes.EchoReferenceUnavailable,
                "the echo canceller can't use game audio at Unity's " + sampleRate.ToString(CultureInfo.InvariantCulture) +
                " Hz output with this svvoice build; use 48000 Hz (Project Settings > Audio > System Sample Rate). " +
                "Voice still works, but game sound from speakers may reach other players.", nativeCode: nativeCode));
        }

        /// <summary>
        /// The AudioListener tap runs when EchoReference is ListenerTap, or in Auto/MixerEffect mode while the native mixer
        /// effect isn't feeding the canceller (no effect on the mixer, the plug-in isn't loaded, a minor-0 binary). The
        /// Windows loopback (ABI 1.3) never turns it off: native uses the loopback per 10 ms block and needs the Unity
        /// source to fall back to the moment the loopback can't be used.
        /// </summary>
        public bool ListenerTapWanted
        {
            get
            {
                switch (_options.EchoReference)
                {
                    case SvEchoReference.ListenerTap: return true;
                    case SvEchoReference.Off: return false;
                    default: return _tapFallback;
                }
            }
        }

        /// <summary>Where the canceller's game-audio reference comes from right now (also in Stats).</summary>
        public SvGameReferenceState GameReference
        {
            get
            {
                var mode = _options.EchoReference;
                if (mode == SvEchoReference.Off || _state != SvVoiceState.Connected) return SvGameReferenceState.None;
                if (_loopbackInUse) return SvGameReferenceState.Loopback;
                if (_gameRefUnsupported) return SvGameReferenceState.UnsupportedSampleRate;
                if (mode == SvEchoReference.ListenerTap || _tapFallback)
                    return _lastTapResult == Svv.Ok ? SvGameReferenceState.ListenerTap : SvGameReferenceState.None;
                return _effectFeeding ? SvGameReferenceState.MixerEffect : SvGameReferenceState.None;
            }
        }

        /// <summary>Auto/MixerEffect: make the active client the mixer effect's reference target and give the effect
        /// EffectProbeSeconds to show up in sv_get_reference_status before the listener tap takes over.</summary>
        private void SetupReferenceRouting()
        {
            _refTargetSet = _tapFallback = _effectFeeding = _loopbackInUse = false;
            _refProbeSince = _clock.MonotonicSeconds;
            _effectLastSeen = -1;
            _nextRefCheck = 0;
            _lastSourceConflicts = -1;
            _lastGameBlocks = -1;
            var mode = _options.EchoReference;
            if (mode != SvEchoReference.Auto && mode != SvEchoReference.MixerEffect) return;
            if (_host.AbiMinor >= 1)
            {
                int r = _n.SetReferenceTarget(_active.Value);
                _refTargetSet = r == Svv.Ok;
                if (!_refTargetSet) Check(r, "sv_set_reference_target");
            }
            if (_refTargetSet) return;
            // A minor-0 binary can't route the effect's blocks to a client: the listener tap is the only reference.
            _tapFallback = true;
            if (mode == SvEchoReference.MixerEffect && !_tapFallbackWarned)
            {
                _tapFallbackWarned = true;
                _log.Warn("EchoReference is MixerEffect, but this svvoice build can't route the mixer effect (ABI 1." +
                          _host.AbiMinor + "); using the AudioListener tap");
            }
        }

        /// <summary>Every 0.5 s: is the mixer effect feeding the canceller? If not for EffectProbeSeconds, the listener tap
        /// takes over; if the effect shows up later, the tap stops (one producer per reference). ABI 1.3, Windows: while the
        /// output device's loopback is IN USE it is reported as the reference, and nothing else changes (see below).</summary>
        private void UpdateEchoReference(double now)
        {
            if (!_refTargetSet || !Live || now < _nextRefCheck) return;
            _nextRefCheck = now + 0.5;
            var st = new SvvReferenceStatus { struct_size = (uint)Marshal.SizeOf<SvvReferenceStatus>() };
            if (_n.GetReferenceStatus(_active.Value, ref st) != Svv.Ok) return;
            if (st.is_reference_target == 0)
                Check(_n.SetReferenceTarget(_active.Value), "sv_set_reference_target"); // cleared or taken: take it back

            // ABI 1.3, Windows: native decides per 10 ms block whether the loopback is the reference (IN_USE: it taps the
            // default render endpoint Unity plays to, our voice plays there too, and blocks arrive). The Unity sources must
            // keep feeding all along: native drops their blocks while the loopback is in use and falls back to them within
            // ~500 ms when it isn't. So the loopback only changes what is reported (GameReference = Loopback, and no
            // missing-reference warning while it is in use).
            bool inUse = _host.AbiMinor >= Svv.MinorPlatformDevices && (st.loopback_flags & Svv.LoopbackFlagInUse) != 0;
            if (inUse != _loopbackInUse)
                _log.Info(inUse ? "the output device's loopback is the echo reference"
                    : "the echo reference comes from Unity's audio again (mixer effect or AudioListener tap)");
            _loopbackInUse = inUse;
            bool unityPushed = _lastGameBlocks >= 0 && st.game_blocks != (uint)_lastGameBlocks;
            _lastGameBlocks = st.game_blocks;

            if (inUse)
            {
                // The status fields describe the loopback and every Unity block is dropped into source_conflicts, so only
                // game_blocks (Unity pushes, counted either way) tells anything: with the tap off, the pushes are the
                // effect's. With the tap on the sources can't be told apart: the tap keeps feeding until the loopback is out
                // of use, when the usual hand-over below applies.
                _lastSourceConflicts = -1;
                if (_tapFallback) return;
                if (unityPushed)
                {
                    _effectLastSeen = now;
                    if (!_effectFeeding) _log.Info("the SvVoice Echo Reference mixer effect is feeding (the loopback is in use meanwhile)");
                    _effectFeeding = true;
                    return;
                }
                _effectFeeding = false;
                TapTakesOverAfterProbe(now);
                return;
            }

            // ABI 1.2 lets one source own the reference: while the tap owns it, the effect's blocks are dropped and only
            // counted (source_conflicts); game_ref_source keeps saying "tap".
            bool otherSourcePushing = _lastSourceConflicts >= 0 && st.source_conflicts != (uint)_lastSourceConflicts;
            _lastSourceConflicts = st.source_conflicts;

            if (st.game_ref_active != 0 && st.game_ref_source == Svv.RefSourceMixerEffect)
            {
                _effectLastSeen = now;
                if (!_effectFeeding) _log.Info("the SvVoice Echo Reference mixer effect is feeding the echo canceller");
                _effectFeeding = true;
                _tapFallback = false;
                return;
            }
            _effectFeeding = false;
            if (_tapFallback && otherSourcePushing && st.game_ref_source == Svv.RefSourceListenerTap)
            {
                // The effect is pushing too: stop the tap. Native hands the reference to the effect after 500 ms of
                // tap silence; the effect gets EffectProbeSeconds to show up before the tap would come back.
                _tapFallback = false;
                _effectLastSeen = now;
                _log.Info("the SvVoice Echo Reference mixer effect is pushing; stopping the AudioListener tap");
                return;
            }
            TapTakesOverAfterProbe(now);
            // MixerEffect asked for the effect: say once that the tap stands in, but only while the canceller depends on it
            // (never while the loopback is in use).
            if (_tapFallback && _options.EchoReference == SvEchoReference.MixerEffect && !_tapFallbackWarned)
            {
                _tapFallbackWarned = true;
                _log.Warn("EchoReference is MixerEffect, but the \"SvVoice Echo Reference\" effect isn't feeding the echo canceller " +
                          "(put it at the end of the root mixer group and route game audio through that mixer); using the AudioListener tap");
            }
        }

        /// <summary>No effect for EffectProbeSeconds (and the app isn't paused, when nothing plays anyway): the listener tap
        /// feeds the canceller.</summary>
        private void TapTakesOverAfterProbe(double now)
        {
            if (_tapFallback || _appPaused || _editorPaused || _headsetRemoved) return;
            if (now - Math.Max(_refProbeSince, _effectLastSeen) < EffectProbeSeconds) return;
            _tapFallback = true;
            _log.Info("no mixer effect is feeding the echo canceller; using the AudioListener tap");
        }

        /// <summary>Host telemetry for native's 5 s report (minor 1): sent when the audio configuration changes and
        /// every 5 s. The DSP buffer also seeds the game-reference timeline when a block has no presentation time.</summary>
        private unsafe void ReportHostTelemetry(double now)
        {
            _telemetryDirty = false;
            _nextTelemetryAt = now + 5.0;
            if (!Live || _host.AbiMinor < 1) return;
            var t = new SvvHostTelemetry { struct_size = (uint)Marshal.SizeOf<SvvHostTelemetry>() };
            lock (_statsLock)
            {
                t.unity_dsp_buffer_size = Math.Max(0, _stats.UnityDspBufferSize);
                t.unity_dsp_num_buffers = Math.Max(0, _stats.UnityDspBufferCount);
                t.unity_output_sample_rate = Math.Max(0, _stats.UnityOutputSampleRate);
            }
            t.wifi_state = Svv.WifiUnknown;
            t.wifi_low_latency_lock = _platform.WifiLockHeld ? 1 : 0;
            t.audio_thread_stalls = _audioThreadStalls;
            t.audio_thread_max_gap_ms = _gapSinceReport;
            t.frame_rate = _frameRate;
            SvvStrings.WriteTruncated(t.device_model, 64, _platform.DeviceModel);
            SvvStrings.WriteTruncated(t.os_version, 64, _platform.OperatingSystem);
            SvvStrings.WriteTruncated(t.unity_version, 32, _platform.UnityVersion);
            int r = _n.ReportHostTelemetry(_active.Value, ref t);
            if (r == Svv.Ok) _gapSinceReport = 0f;
            else Check(r, "sv_report_host_telemetry");
        }

        // ------------------------------------------------------------------------------------------------
        // People and safety
        // ------------------------------------------------------------------------------------------------

        public SvVoiceParticipant FindParticipant(string idOrGameRef) => _roster.Find(idOrGameRef);

        public void SetVolume(string participantId, float volume01)
        {
            if (string.IsNullOrEmpty(participantId)) throw new ArgumentNullException(nameof(participantId));
            float v = Num.Clamp01(volume01);
            _volumeById[participantId] = v;
            var p = _roster.Find(participantId);
            if (p == null) return;
            p.Volume = v;
            if (Live) Check(_n.SetParticipantVolume(_active.Value, p.Member, v), "sv_set_participant_volume");
        }

        public void SetLocalMute(string participantId, bool muted)
        {
            if (string.IsNullOrEmpty(participantId)) throw new ArgumentNullException(nameof(participantId));
            if (muted) _localMuteById.Add(participantId); else _localMuteById.Remove(participantId);
            var p = _roster.Find(participantId);
            if (p == null) return;
            p.LocallyMuted = muted;
            ApplyLocalMute(p);
            InvokeSafe(ParticipantUpdated, p);
        }

        private void ApplyLocalMute(SvVoiceParticipant p)
        {
            if (!Live || p.IsSelf) return;
            bool mute = p.LocallyMuted || p.Blocked;
            Check(_n.SetParticipantLocalMute(_active.Value, p.Member, mute ? 1 : 0), "sv_set_participant_local_mute");
        }

        public async Task SetBlockedAsync(string participantId, bool blocked, CancellationToken ct)
        {
            RequireApi();
            await _api.SetBlockedAsync(_grant.VoiceKey, this, participantId, blocked, ct);
            if (blocked) _blocked.Add(participantId); else _blocked.Remove(participantId);
            var p = _roster.Find(participantId);
            if (p != null)
            {
                p.Blocked = blocked;
                ApplyLocalMute(p); // immediate locally; the relay enforces both ways from the next admission
                InvokeSafe(ParticipantUpdated, p);
            }
        }

        public async Task<SvReportReceipt> ReportAsync(string participantId, SvReportReason reason, string note, CancellationToken ct)
        {
            RequireApi();
            if (!Hex.TryParseParticipantId(participantId, out _))
                throw new SvVoiceException(SvVoiceErrorCodes.BadRequest, "participant id must be 16 hex characters");
            if (note != null && note.Length > 500) note = note.Substring(0, 500);

            DateTime occurred = _clock.UtcNow;
            foreach (var s in _recent.Get(_clock.UtcNow))
                if (string.Equals(s.ParticipantId, participantId, StringComparison.OrdinalIgnoreCase)) { occurred = s.LastSpokeUtc; break; }
            // The API accepts proximity, session or team as the room the report is about (or none): a report about someone
            // met only in a lobby room carries no scope.
            string scope = null;
            var p = _roster.Find(participantId);
            if (p != null)
                foreach (var c in _channels)
                    if ((p.ChannelMask & (1 << c.Index)) != 0 &&
                        (c.Scope == SvVoiceScope.Proximity || c.Scope == SvVoiceScope.Session || c.Scope == SvVoiceScope.Team))
                    {
                        scope = ScopeName(c.Scope);
                        break;
                    }

            var res = await _api.ReportAsync(_grant.VoiceKey, this, new ReportRequest
            {
                ParticipantId = participantId.ToLowerInvariant(),
                Reason = ReasonName(reason),
                Note = string.IsNullOrWhiteSpace(note) ? null : note,
                Scope = scope,
                OccurredAt = occurred.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            }, ct);
            // Today the API answers { received: true } and reveals no report id to the reporter.
            return new SvReportReceipt(res?.Id ?? "", res?.Status ?? (res != null && res.Received ? "received" : "sent"));
        }

        public void SetInGamePlayers(IEnumerable<string> gameRefs)
        {
            _inGame = gameRefs == null ? null : new HashSet<string>(gameRefs, StringComparer.Ordinal);
            foreach (var p in _roster.All)
            {
                bool notInGame = ComputeNotInGame(p);
                if (notInGame != p.NotInGame)
                {
                    p.NotInGame = notInGame;
                    InvokeSafe(ParticipantUpdated, p);
                }
            }
        }

        private bool ComputeNotInGame(SvVoiceParticipant p) =>
            _inGame != null && !p.IsSelf && (string.IsNullOrEmpty(p.GameRef) || !_inGame.Contains(p.GameRef));

        private void RequireApi()
        {
            if (_grant == null || _api == null || _activeDevicePub == null)
                throw new SvVoiceException(SvVoiceErrorCodes.NotConnected, "connect with a voice grant first");
            if (!Live)
                throw new SvVoiceException(SvVoiceErrorCodes.NotConnected, "voice was shut down; connect again");
        }

        // ------------------------------------------------------------------------------------------------
        // Devices
        // ------------------------------------------------------------------------------------------------

        /// <summary>SystemDefault first, then the platform's microphones. Works before connecting: ABI 1.3 lists the platform
        /// devices on a client that has no audio configuration yet (an older binary would list only its virtual test
        /// device there, so only SystemDefault is returned until voice is connected).</summary>
        public IReadOnlyList<SvAudioDevice> GetInputDevices()
        {
            var list = new List<SvAudioDevice> { SvAudioDevice.SystemDefault };
            uint h = AnyClient();
            if (h == 0) return list;
            if (!Live && _host.AbiMinor < Svv.MinorPlatformDevices) return list;
            var buf = new SvvDeviceInfo[32];
            int r = _n.EnumerateDevices(h, Svv.DirectionInput, buf, buf.Length, out int count);
            if (r != Svv.Ok) return list;
            for (int i = 0; i < Math.Min(count, buf.Length); i++)
            {
                var d = ReadDevice(ref buf[i]);
                // Android (AAudio can't enumerate) lists one "System default" entry with id "": that is SystemDefault.
                if (string.IsNullOrEmpty(d.Id)) continue;
                list.Add(d);
            }
            return list;
        }

        private static unsafe SvAudioDevice ReadDevice(ref SvvDeviceInfo d)
        {
            string id, name;
            fixed (byte* p = d.id) id = Utf8.FromFixed(p, 128);
            fixed (byte* p = d.name) name = Utf8.FromFixed(p, 128);
            return new SvAudioDevice(id, string.IsNullOrEmpty(name) ? id : name, d.is_default != 0);
        }

        private uint AnyClient()
        {
            if (Live) return _active.Value;
            if (_host.IsLive(_pending)) return _pending.Value;
            if (_host.EnsureLoaded() != null) return 0;
            try
            {
                _pending = _host.CreateClient(_platform.IsEditor);
                _pendingDevicePub = null;
                return _pending.Value;
            }
            catch (SvVoiceException)
            {
                return 0;
            }
        }

        /// <summary>
        /// Chooses the microphone (applies to the next start before connecting). While capture runs it is restarted on the new
        /// device (the audio configuration needs both streams stopped, so voice output restarts too). The task completes when
        /// the restarted microphone reports its outcome (AudioDeviceChanged Started or Failed; a failure also raises Error),
        /// at most InputSwitchTimeoutSeconds later (a start made while the app is paused opens on resume), and at once when
        /// the microphone isn't running or the plug-in is older than 1.3 (synchronous starts). It never throws for the
        /// device outcome.
        /// </summary>
        public Task SetInputDeviceAsync(SvAudioDevice device)
        {
            _inputDeviceId = device?.Id ?? "";
            CompleteInputSwitch(); // a newer choice supersedes a switch still in flight
            if (!Live) return Task.CompletedTask;
            bool capture = _captureRunning, output = _outputRunning;
            if (capture) { _n.StopCapture(_active.Value); _captureRunning = false; }
            if (output) { _n.StopOutput(_active.Value); _outputRunning = false; }
            _captureFailed = false;
            ConfigureAudio();
            if (output) StartOutput();
            UpdateCapture();
            if (!_captureRunning || _host.AbiMinor < Svv.MinorPlatformDevices) return Task.CompletedTask;
            _inputSwitchWaiter = new TaskCompletionSource<bool>();
            _inputSwitchDeadline = _clock.MonotonicSeconds + InputSwitchTimeoutSeconds;
            return _inputSwitchWaiter.Task;
        }

        private void CompleteInputSwitch()
        {
            var w = _inputSwitchWaiter;
            _inputSwitchWaiter = null;
            if (w != null) _deferred.Add(() => w.TrySetResult(true));
        }

        // ------------------------------------------------------------------------------------------------
        // Poses
        // ------------------------------------------------------------------------------------------------

        public void BeginPoses() => _poses.Begin();

        public void SetListenerPose(PoseInput listener)
        {
            uint h = _audioHandle;
            _poses.SetListener(listener, h != 0 ? _n.NowNs() : 0);
        }

        /// <summary>Adds a speaker pose by participant id or game reference. Unknown keys are ignored.</summary>
        public void AddSpeakerPose(string key, float x, float y, float z)
        {
            ushort m = ResolveMember(key);
            if (m == Svv.MemberNone) return;
            var p = _roster.ByMember(m);
            bool flat = p != null && (p.ChannelMask & ProximityMask()) == 0;
            _poses.AddSpeaker(new SpeakerInput { Member = m, Px = x, Py = y, Pz = z, Flat = flat });
        }

        public void SubmitPoses()
        {
            if (!Live || _state != SvVoiceState.Connected) return;
            if (_poses.ListenerValid) _n.SetListenerPose(_active.Value, ref _poses.Listener);
            int n = _poses.Finish();
            _n.SetSpeakerPoses(_active.Value, _poses.Speakers, n);
        }

        /// <summary>Member index for a participant id or game reference; SV_MEMBER_NONE when not on the roster.</summary>
        public ushort ResolveMember(string key)
        {
            if (string.IsNullOrEmpty(key)) return Svv.MemberNone;
            if (_memberByKeyDirty)
            {
                _memberByKey.Clear();
                foreach (var p in _roster.All)
                {
                    if (p.IsSelf) continue;
                    if (!string.IsNullOrEmpty(p.GameRef)) _memberByKey[p.GameRef] = p.Member;
                    _memberByKey[p.Id] = p.Member; // ids win over game references
                }
                _memberByKeyDirty = false;
            }
            if (_memberByKey.TryGetValue(key, out var m)) return m;
            if (key.Length == 16 && _memberByKey.TryGetValue(key.ToLowerInvariant(), out m)) return m;
            return Svv.MemberNone;
        }

        // ------------------------------------------------------------------------------------------------
        // Per-frame tick: drain native events, timers, stats
        // ------------------------------------------------------------------------------------------------

        public void Tick()
        {
            double now = _clock.MonotonicSeconds;
            if (Live && _replacingSerial != _sessionSerial)
            {
                PollEvents();

                if (_refreshQueued && !_refreshInFlight && _state != SvVoiceState.Failed && _state != SvVoiceState.Disconnected)
                    _ = RefreshTokenAsync();
                if (_refreshRetryAt >= 0 && now >= _refreshRetryAt)
                {
                    _refreshRetryAt = -1;
                    _refreshQueued = true;
                }
                if (_reconnectAt >= 0 && now >= _reconnectAt && !_reconnectInFlight)
                {
                    _reconnectAt = -1;
                    _ = ReconnectAsync();
                }
                if (_state == SvVoiceState.Connected && _desiredScopes.Count == 0 && _idleSince >= 0 &&
                    now - _idleSince >= Math.Max(5, _policy.IdleDisconnectSeconds))
                    IdleDisconnect();
                if (_admissionWaiter != null && now > _admissionDeadline && _state != SvVoiceState.Connected)
                {
                    _admissionWaiter.TrySetException(new SvVoiceException(SvVoiceErrorCodes.RelayUnreachable,
                        "the relay did not admit us within " + AdmissionTimeoutSeconds + " s"));
                    _admissionWaiter = null;
                }
                if (now >= _nextStatsAt)
                {
                    _nextStatsAt = now + 0.5;
                    RefreshStats();
                }
                if (Live) TickHostSignals(now);
                if (Live) TickAudioRouteWatch(now);
                if (_captureRunning && now >= _nextSilenceCheck)
                {
                    _nextSilenceCheck = now + 1.0;
                    bool silenced = _platform.IsCaptureSilencedBySystem();
                    if (silenced != _micSilenced)
                    {
                        _micSilenced = silenced;
                        _n.NotifyPlatform(_active.Value, Svv.PlatformMicSilenced, silenced ? 1 : 0);
                        if (silenced)
                            Raise(new SvVoiceError(SvVoiceErrorCodes.MicSilencedBySystem,
                                "the system is silencing the microphone (Meta AI, party chat or another app)"));
                    }
                }
            }
            if (_inputSwitchWaiter != null && (now >= _inputSwitchDeadline || !Live)) CompleteInputSwitch();
            RunDeferred();
        }

        /// <summary>Per frame while live: frame rate, microphone permission (1 Hz), echo-reference source (2 Hz) and
        /// host telemetry (on change and every 5 s).</summary>
        private void TickHostSignals(double now)
        {
            _tickCount++;
            if (_lastTickAt >= 0)
            {
                double dt = now - _lastTickAt;
                if (dt > 0 && dt < 1)
                {
                    float fps = (float)(1.0 / dt);
                    _frameRate = _frameRate <= 0 ? fps : _frameRate * 0.9f + fps * 0.1f;
                }
            }
            _lastTickAt = now;
            if (now >= _nextMicPermissionCheck)
            {
                _nextMicPermissionCheck = now + 1.0;
                if (ForwardMicPermission()) ApplyTransmit(); // e.g. granted from the game's own prompt or system settings
            }
            UpdateEchoReference(now);
            if (_telemetryDirty || now >= _nextTelemetryAt) ReportHostTelemetry(now);
        }

        /// <summary>
        /// ABI 1.3, Android: while a wanted stream is failed, watches the OS's audio devices (AudioRouteWatch reads them about
        /// every 2 s; two flag checks otherwise) and tells native when they change, once for both directions. ROUTE_CHANGED
        /// retries the streams native still wants; one whose start failed at once isn't among them, so it is started again
        /// here. Off while the app is paused or the headset off: native ignores route changes then, and the resume retries.
        /// </summary>
        private void TickAudioRouteWatch(double now)
        {
            if (!ShouldWatchAudioRoutes())
            {
                _routeWatch.Stop();
                return;
            }
            if (!_routeWatch.Poll(now, out int route)) return;
            _log.Info("the audio devices changed while a stream had failed: retrying it");
            Check(_n.NotifyPlatform(_active.Value, Svv.PlatformRouteChanged, route), "sv_notify_platform(route_changed)");
            RetryFailedDevices(droppedOnly: true);
        }

        private bool ShouldWatchAudioRoutes()
        {
            if (!_captureFailed && !_outputFailed) return false;
            if (_host.AbiMinor < Svv.MinorPlatformDevices || _appPaused || _editorPaused || _headsetRemoved) return false;
            return (_captureFailed && (_captureRunning || CaptureWanted())) ||
                   (_outputFailed && (_outputRunning || DroppedOutputWanted()));
        }

        private void RunDeferred()
        {
            if (_deferred.Count == 0) return;
            var batch = _deferred.ToArray();
            _deferred.Clear();
            foreach (var a in batch)
            {
                try { a(); }
                catch (Exception e) { _log.Error("deferred: " + e); }
            }
        }

        private void PollEvents()
        {
            for (int batch = 0; batch < 8; batch++)
            {
                int n = _n.PollEvents(_active.Value, _eventBuf, _eventBuf.Length);
                if (n < 0)
                {
                    if (n == Svv.ErrInvalidHandle) HandleLostClient();
                    return;
                }
                for (int i = 0; i < n; i++)
                {
                    var ev = EventDecoder.Decode(ref _eventBuf[i]);
                    try { Handle(ev); }
                    catch (Exception e) { _log.Error("event " + ev.Kind + ": " + e); }
                    if (!Live) return;
                }
                if (n < _eventBuf.Length) return;
            }
        }

        private void HandleLostClient()
        {
            _log.Warn("native client handle went stale; voice stopped");
            RetireActiveKeys();
            _active = SvvClientHandle.Null;
            _audioHandle = 0;
            FailSession(new SvVoiceError(SvVoiceErrorCodes.Internal, "native client was destroyed"));
        }

        internal void Handle(VoiceEvent ev)
        {
            switch (ev.Kind)
            {
                case VoiceEventKind.ConnectionState: OnConnectionState(ev); break;
                case VoiceEventKind.Welcome:
                    _ownMember = ev.Member;
                    if (_self != null) _self = new SvVoiceParticipant(ev.Member, _self.Id, _self.DisplayName, _self.GameRef, true) { IsSelfMuted = _muted };
                    ApplyServerMutedMask(ev.Channels);
                    _memberByKeyDirty = true;
                    break;
                case VoiceEventKind.ParticipantJoined: OnParticipantJoined(ev); break;
                case VoiceEventKind.ParticipantUpdated: OnParticipantUpdated(ev); break;
                case VoiceEventKind.ParticipantLeft:
                    if (_roster.Remove(ev.Member, out var gone))
                    {
                        _memberByKeyDirty = true;
                        gone.IsSpeaking = false;
                        InvokeSafe(ParticipantLeft, gone);
                    }
                    break;
                case VoiceEventKind.Speaking: OnSpeaking(ev); break;
                case VoiceEventKind.SpeakerPaused: break; // render detail; the native mixer fades
                case VoiceEventKind.Notice: OnNotice(ev); break;
                case VoiceEventKind.Closed: OnClosed(ev); break;
                case VoiceEventKind.TokenRefreshNeeded:
                    _refreshQueued = true;
                    break;
                case VoiceEventKind.ReconnectNeeded:
                    if (_state == SvVoiceState.Failed || _lastCloseAction == NativeErrors.CloseAction.Fail ||
                        _lastCloseAction == NativeErrors.CloseAction.RetryLater) break;
                    ScheduleReconnect("relay reconnect needed (" + ev.Code + ")");
                    break;
                case VoiceEventKind.Error: OnNativeError(ev); break;
                case VoiceEventKind.Stats:
                    lock (_statsLock)
                    {
                        _stats.RttMs = ev.F0;
                        _stats.LossPercent = ev.F1;
                        _stats.JitterDelayMs = ev.F2;
                        _stats.MouthToEarMs = ev.F3;
                    }
                    break;
                case VoiceEventKind.Device: OnDeviceEvent(ev); break;
                case VoiceEventKind.EventsDropped:
                    _log.Warn(ev.Value + " voice events were dropped (poll more often)");
                    break;
                case VoiceEventKind.ChannelsChanged:
                    ApplyServerMutedMask((int)ev.Param);
                    break;
            }
        }

        private void OnConnectionState(VoiceEvent ev)
        {
            switch (ev.Code)
            {
                case Svv.ConnConnected:
                    bool first = !_wasAdmitted;
                    _wasAdmitted = true;
                    _reconnectAttempts = 0;
                    _tokenRejects = 0;
                    _lastCloseAction = NativeErrors.CloseAction.None;
                    SetState(SvVoiceState.Connected);
                    ApplyDesiredChannels();
                    ApplyTransmit();
                    ApplyOutputGain();
                    if (_options.UseLowLatencyWifiLock && !_appPaused) _platform.AcquireWifiLock();
                    CompleteAdmission();
                    if (!first) _log.Info("reconnected");
                    break;
                case Svv.ConnConnecting:
                case Svv.ConnJoining:
                case Svv.ConnReconnecting:
                case Svv.ConnFailed:
                    if (_state != SvVoiceState.Failed && !_idleDisconnected)
                        SetState(EventDecoder.MapConnectionState(ev.Code, _wasAdmitted));
                    break;
                default: // DISCONNECTED / CLOSED: CLOSED and RECONNECT_NEEDED events decide what happens next
                    break;
            }
        }

        private void OnClosed(VoiceEvent ev)
        {
            int reason = ev.Code;
            var action = NativeErrors.ActionFor(reason, ev.Value);
            _lastCloseAction = action;
            string code = NativeErrors.CodeForClose(reason);
            // The relay ends a lobby room the way it ends a session (SESSION_ENDED): for a lobby grant that is lobby_closed.
            if (code == SvVoiceErrorCodes.SessionEnded && _grant != null && _grant.IsLobby) code = SvVoiceErrorCodes.LobbyClosed;
            _log.Info("relay closed the connection: " + NativeErrors.CloseName(reason));
            switch (action)
            {
                case NativeErrors.CloseAction.None:
                    break;
                case NativeErrors.CloseAction.Fail:
                    if (reason == Svv.CloseKicked)
                        RaiseModerated(new SvModerationNotice(SvModerationKind.Kicked, 0, 0, "removed from voice"));
                    else if (reason == Svv.CloseRevoked)
                        RaiseModerated(new SvModerationNotice(SvModerationKind.Revoked, 0, 0, "voice access revoked"));
                    FailSession(new SvVoiceError(code, "relay closed the connection: " + NativeErrors.CloseName(reason), isFatal: true));
                    break;
                case NativeErrors.CloseAction.RetryLater:
                    Raise(new SvVoiceError(code, "relay is full; retrying in " + ev.Value + " s"));
                    ScheduleReconnectAt(_clock.MonotonicSeconds + ev.Value, "capacity");
                    break;
                case NativeErrors.CloseAction.Reconnect:
                    if (code == SvVoiceErrorCodes.TokenRejected && ++_tokenRejects > MaxTokenRejects)
                    {
                        FailSession(new SvVoiceError(SvVoiceErrorCodes.TokenRejected, "the relay keeps refusing our token (" +
                                                                                       NativeErrors.CloseName(reason) + ")", isFatal: true));
                    }
                    break;
            }
        }

        private void OnNotice(VoiceEvent ev)
        {
            switch (ev.Code)
            {
                case Svv.NoticeServerMuted:
                    ApplyServerMutedMask(MutedMask() | (int)ev.Param);
                    RaiseModerated(new SvModerationNotice(SvModerationKind.Muted, (int)ev.Param, 0, "muted by the server"));
                    break;
                case Svv.NoticeServerUnmuted:
                    ApplyServerMutedMask(MutedMask() & ~(int)ev.Param);
                    RaiseModerated(new SvModerationNotice(SvModerationKind.Unmuted, (int)ev.Param, 0, "unmuted"));
                    break;
                case Svv.NoticeKicked:
                    RaiseModerated(new SvModerationNotice(SvModerationKind.Kicked, 0, 0, "removed from voice"));
                    break;
                case Svv.NoticeSpeakDenied:
                    RaiseModerated(new SvModerationNotice(SvModerationKind.SpeakDenied, 1 << ((int)ev.Param & 7), 0,
                        "not allowed to speak on this channel"));
                    break;
                case Svv.NoticeRateLimited:
                    Raise(new SvVoiceError(SvVoiceErrorCodes.RateLimited, "the relay is rate-limiting this client (limit " + ev.Param + ")"));
                    break;
                case Svv.NoticeSessionEnding:
                    _log.Info((_grant != null && _grant.IsLobby ? "lobby" : "session") + " voice ends in " + ev.Param + " s");
                    break;
                default:
                    _log.Debug("relay notice " + ev.Code + " param " + ev.Param);
                    break;
            }
        }

        /// <summary>
        /// SV_EVENT_DEVICE → SvVoice.AudioDeviceChanged. ABI 1.3 (DEVICE START CONTRACT): the device events are the
        /// authoritative outcome of every start - exactly one STARTED or ERROR per accepted start (none after a stop), and an
        /// ERROR is always followed by an SV_EVENT_ERROR, which is what gets raised (once), so nothing is raised here. Older
        /// binaries raise audio_device_error from this event (it was their only report of a failed open).
        /// </summary>
        private void OnDeviceEvent(VoiceEvent ev)
        {
            bool input = ev.Code == Svv.DeviceCapture;
            bool minor3 = _host.AbiMinor >= Svv.MinorPlatformDevices;
            int platformCode = 0;
            var reason = SvAudioDeviceReason.None; // before 1.3 param carries nothing for these events
            if (minor3) reason = DeviceReason(ev.Param, out platformCode);
            SvAudioRoute? route = reason == SvAudioDeviceReason.RouteChanged ? RouteOf(ev.Flags) : (SvAudioRoute?)null;
            string what = input ? "microphone" : "voice output";
            SvAudioDeviceState state;
            switch (ev.Value)
            {
                case Svv.DeviceStateStarted:
                    state = SvAudioDeviceState.Started;
                    if (input) _captureFailed = false;
                    else _outputFailed = false;
                    if (input) CompleteInputSwitch();
                    if (reason == SvAudioDeviceReason.Reopened || reason == SvAudioDeviceReason.DefaultDeviceChanged)
                        _log.Info(what + " reopened (" + reason + ")");
                    break;
                case Svv.DeviceStateError:
                    state = SvAudioDeviceState.Failed;
                    if (input) CompleteInputSwitch();
                    if (!minor3)
                    {
                        Raise(new SvVoiceError(SvVoiceErrorCodes.AudioDeviceError, what + " device failed"));
                        break;
                    }
                    // A start C# still counts as wanted failed later, or reopening gave up: native keeps the stream wanted
                    // and C# retries it on focus. A start whose call returned the failure was marked failed (and not
                    // running) right then.
                    if (input && _captureRunning) _captureFailed = true;
                    else if (!input && _outputRunning) _outputFailed = true;
                    _lastDeviceErrorInput = input ? 1 : 0; // names the device in the SV_EVENT_ERROR that follows
                    _lastDeviceErrorParam = ev.Param;
                    _log.Warn(what + " device failed" + (platformCode != 0 ? " (platform 0x" + platformCode.ToString("x8") + ")" : "") +
                              "; it is retried on focus" + ((input ? _captureRunning : _outputRunning) ? ", resume or route change" : ""));
                    break;
                case Svv.DeviceStateDisconnected:
                    state = SvAudioDeviceState.Reopening;
                    if (reason == SvAudioDeviceReason.RouteChanged)
                        _log.Info("audio route changed" + (route.HasValue ? " to " + route.Value : ""));
                    else
                        _log.Info(what + " lost (" + (platformCode != 0 ? "platform 0x" + platformCode.ToString("x8") : reason.ToString()) +
                                  "); reopening");
                    break;
                default:
                    state = SvAudioDeviceState.Stopped;
                    if (input && !_captureRunning) CompleteInputSwitch(); // stopped since: nothing left to wait for
                    break;
            }
            InvokeSafe(AudioDeviceChanged, new SvAudioDeviceEvent(input, state, reason, platformCode, route));
        }

        /// <summary>SV_EVENT_DEVICE.param (ABI 1.3): an SV_DEVICE_REASON_* value, or the platform's own result code, which is
        /// negative as int32 (Oboe/AAudio results are negative, HRESULT failures have bit 31 set).</summary>
        internal static SvAudioDeviceReason DeviceReason(uint param, out int platformCode)
        {
            platformCode = 0;
            int p = unchecked((int)param);
            if (p < 0)
            {
                platformCode = p;
                return SvAudioDeviceReason.PlatformError;
            }
            switch (p)
            {
                case Svv.DeviceReasonWatchdog: return SvAudioDeviceReason.Watchdog;
                case Svv.DeviceReasonPaused: return SvAudioDeviceReason.Paused;
                case Svv.DeviceReasonReopened: return SvAudioDeviceReason.Reopened;
                case Svv.DeviceReasonDefaultChanged: return SvAudioDeviceReason.DefaultDeviceChanged;
                case Svv.DeviceReasonRouteChanged: return SvAudioDeviceReason.RouteChanged;
                default: return SvAudioDeviceReason.None; // SV_DEVICE_REASON_NONE, or a reason this package doesn't know yet
            }
        }

        /// <summary>sv_event.flags of a RouteChanged device event: the SV_ROUTE_* value (null when out of range).</summary>
        internal static SvAudioRoute? RouteOf(ushort flags)
        {
            switch (flags)
            {
                case Svv.RouteSpeaker: return SvAudioRoute.Speaker;
                case Svv.RouteWiredHeadset: return SvAudioRoute.WiredHeadset;
                case Svv.RouteBluetooth: return SvAudioRoute.Bluetooth;
                case Svv.RouteUsb: return SvAudioRoute.Usb;
                case Svv.RouteLink: return SvAudioRoute.Link;
                default: return null;
            }
        }

        private void OnNativeError(VoiceEvent ev)
        {
            // Native refused or stopped capture; C# follows. Except (ABI 1.3) when the microphone's device failed while C#
            // still wants it (the SV_EVENT_DEVICE ERROR came first): native keeps capture wanted, so C# does too.
            if (ev.Value == Svv.DetailCaptureNotPermitted ||
                (ev.Value == Svv.DetailMicPermissionDenied && !_captureFailed))
                _captureRunning = false;
            if (ev.Value == Svv.DetailReferenceRate)
            {
                ReportReferenceRateUnsupported((int)ev.Param, ev.Code);
                return;
            }
            // ABI 1.3: a device-open error follows its SV_EVENT_DEVICE ERROR (same param): that event names the device.
            string device = "an audio device";
            if (ev.Value == Svv.DetailDeviceOpen && _lastDeviceErrorInput >= 0 && ev.Param == _lastDeviceErrorParam)
                device = _lastDeviceErrorInput == 1 ? "the microphone" : "voice output";
            if (ev.Value == Svv.DetailDeviceOpen || ev.Value == Svv.DetailMicPermissionDenied) _lastDeviceErrorInput = -1;
            string code = NativeErrors.CodeForDetail(ev.Code, ev.Value);
            if (ev.Value == Svv.DetailCaptureNotPermitted && _policy.IsChild) code = SvVoiceErrorCodes.AgePolicy;
            if (code == null)
            {
                _log.Debug("native detail " + ev.Value + " (" + _n.ResultName(ev.Code) + ")");
                return;
            }
            if (code == SvVoiceErrorCodes.TokenRejected && ++_tokenRejects > MaxTokenRejects)
            {
                FailSession(new SvVoiceError(code, "token refused by the client-side checks (detail " + ev.Value + ")", isFatal: true, nativeCode: ev.Code));
                return;
            }
            string message = ev.Value == Svv.DetailMicPermissionDenied
                ? "the system refused the microphone (Android RECORD_AUDIO, or Windows Settings > Privacy > Microphone); listening still works"
                : ev.Value == Svv.DetailDeviceOpen
                    ? device + " could not be opened (" + _n.ResultName(ev.Code) + ")" + (device == "the microphone" ? "; you can still listen" : "")
                    : "native: " + _n.ResultName(ev.Code) + " detail " + ev.Value;
            // ABI 1.3 puts the platform's result code in param when a device failed
            if ((ev.Value == Svv.DetailMicPermissionDenied || ev.Value == Svv.DetailDeviceOpen) && unchecked((int)ev.Param) < 0 &&
                _host.AbiMinor >= Svv.MinorPlatformDevices)
                message += " [platform 0x" + ev.Param.ToString("x8") + "]";
            Raise(new SvVoiceError(code, message, nativeCode: ev.Code));
        }

        private unsafe void OnParticipantJoined(VoiceEvent ev)
        {
            var info = new SvvParticipant { struct_size = (uint)Marshal.SizeOf<SvvParticipant>() };
            string id = ev.PidHex, name = "", gref = "";
            int r = _n.GetParticipant(_active.Value, ev.Member, ref info);
            if (r == Svv.Ok)
            {
                id = Hex.ParticipantId(SvvStrings.ReadPid(info.pid));
                name = SvvStrings.Read(info.name, 100);
                gref = SvvStrings.Read(info.gref, 68);
            }
            bool isSelf = ev.Member == _ownMember;
            var p = _roster.ByMember(ev.Member);
            if (p == null || p.Id != id) p = new SvVoiceParticipant(ev.Member, id, name, gref, isSelf);
            else { p.DisplayName = name; p.GameRef = gref; }
            ApplyFlags(p, ev.Flags, ev.Channels);
            p.Blocked = _blocked.Contains(id);
            p.LocallyMuted = _localMuteById.Contains(id) || (!string.IsNullOrEmpty(gref) && _localMuteById.Contains(gref));
            p.Volume = _volumeById.TryGetValue(id, out var v) ? v : (!string.IsNullOrEmpty(gref) && _volumeById.TryGetValue(gref, out v) ? v : 1f);
            p.NotInGame = ComputeNotInGame(p);
            _roster.Upsert(p);
            _memberByKeyDirty = true;
            if (!isSelf)
            {
                if (Math.Abs(p.Volume - 1f) > 1e-4f) _n.SetParticipantVolume(_active.Value, p.Member, p.Volume);
                if (p.LocallyMuted || p.Blocked) ApplyLocalMute(p);
            }
            InvokeSafe(ParticipantJoined, p);
        }

        private void OnParticipantUpdated(VoiceEvent ev)
        {
            var p = _roster.ByMember(ev.Member);
            if (p == null) return;
            ApplyFlags(p, ev.Flags, ev.Channels);
            InvokeSafe(ParticipantUpdated, p);
        }

        private static void ApplyFlags(SvVoiceParticipant p, int flags, int channels)
        {
            p.CanSpeak = (flags & Svv.MemberCanSpeak) != 0;
            p.IsObserver = (flags & Svv.MemberObserver) != 0;
            p.IsSelfMuted = (flags & Svv.MemberSelfMuted) != 0;
            p.IsServerMuted = (flags & Svv.MemberServerMuted) != 0;
            p.IsDeafened = (flags & Svv.MemberDeafened) != 0;
            p.ChannelMask = channels;
        }

        private void OnSpeaking(VoiceEvent ev)
        {
            bool speaking = ev.Value != 0;
            SvVoiceParticipant p = ev.IsSelf || ev.Member == _ownMember ? _self : _roster.ByMember(ev.Member);
            if (p == null || p.IsSpeaking == speaking) return;
            p.IsSpeaking = speaking;
            if (speaking) _recent.Touch(p, _clock.UtcNow);
            InvokeSafe(SpeakingChanged, p, speaking);
        }

        private int MutedMask()
        {
            int m = 0;
            foreach (var c in _channels) if (c.IsServerMuted) m |= 1 << c.Index;
            return m;
        }

        private void ApplyServerMutedMask(int mask)
        {
            foreach (var c in _channels) c.IsServerMuted = (mask & (1 << c.Index)) != 0;
        }

        // ------------------------------------------------------------------------------------------------
        // Refresh and reconnect
        // ------------------------------------------------------------------------------------------------

        private async Task RefreshTokenAsync()
        {
            _refreshInFlight = true;
            _refreshQueued = false;
            int serial = _sessionSerial;
            try
            {
                var tr = await _api.RequestTokenAsync(_grant.VoiceKey, this, BuildTokenRequest(), CancellationToken.None);
                if (serial != _sessionSerial || !Live) return;
                if (RelayMoved(_connectedRelay, tr))
                {
                    // The API moved this player to another relay. sv_refresh_token would fail native's relay cross-check
                    // and be counted as a token rejection: reconnect now instead (a full token response, then sv_connect).
                    _log.Info("the API moved voice to relay " + tr.Relay.Id + "; reconnecting there");
                    _lastCloseAction = NativeErrors.CloseAction.None;
                    ScheduleReconnectAt(_clock.MonotonicSeconds, "relay moved");
                    return;
                }
                ApplyToken(tr, refresh: true);
                ForwardServerClockOffset();
                int r = _n.RefreshToken(_active.Value, _tokenBytes, _tokenBytes.Length, _admit);
                if (r == Svv.ErrTokenInvalid) { ScheduleReconnect("refreshed token refused"); return; }
                if (r == Svv.ErrNotConnected) { ScheduleReconnect("refresh while not connected"); return; }
                Check(r, "sv_refresh_token");
                ApplyDesiredChannels();
                ApplyTransmit();
            }
            catch (SvVoiceException e)
            {
                if (serial != _sessionSerial) return;
                if (e.Error.IsFatal) FailSession(e.Error);
                else
                {
                    Raise(e.Error);
                    _refreshRetryAt = _clock.MonotonicSeconds + 5; // the relay allows ~20 min on the old token
                }
            }
            catch (Exception e)
            {
                _log.Error("token refresh: " + e);
            }
            finally
            {
                _refreshInFlight = false;
            }
        }

        /// <summary>Reconnect backoff: 0.5 s doubling to 30 s, MaxReconnectAttempts tries, then Failed (relay_unreachable, or
        /// the "full" error that kept it from connecting: see FullRetrySeconds).</summary>
        private void ScheduleReconnect(string why, SvVoiceError cause = null)
        {
            if (_state == SvVoiceState.Failed || _grant == null) return;
            bool full = cause != null && IsFull(cause.Code);
            if (++_reconnectAttempts > MaxReconnectAttempts)
            {
                FailSession(full
                    ? new SvVoiceError(cause.Code, "gave up reconnecting: " + cause.Message, isFatal: true, cause.HttpStatus, reason: cause.Reason)
                    : new SvVoiceError(SvVoiceErrorCodes.RelayUnreachable, "gave up reconnecting: " + why, isFatal: true));
                return;
            }
            double delay = Math.Min(30.0, 0.5 * Math.Pow(2, _reconnectAttempts - 1));
            if (full) delay = Math.Max(delay, FullRetrySeconds);
            ScheduleReconnectAt(_clock.MonotonicSeconds + delay, why);
        }

        /// <summary>The API said voice is full (503 capacity_reached, or lobby_full for a lobby whose seat was given away).
        /// Not fatal - a seat or relay may free up - but a reconnect asks again at most every FullRetrySeconds.</summary>
        private const double FullRetrySeconds = 5;

        internal static bool IsFull(string code) => code == SvVoiceErrorCodes.CapacityReached || code == SvVoiceErrorCodes.LobbyFull;

        private void ScheduleReconnectAt(double at, string why)
        {
            _reconnectAt = at;
            _log.Info("reconnecting (" + why + ")");
            if (_state != SvVoiceState.Failed) SetState(SvVoiceState.Reconnecting);
        }

        private async Task ReconnectAsync()
        {
            _reconnectInFlight = true;
            int serial = _sessionSerial;
            try
            {
                if (_grant.IsExpired(_clock.UtcNow))
                {
                    FailSession(new SvVoiceError(SvVoiceErrorCodes.GrantExpired, "the voice grant expired", isFatal: true));
                    return;
                }
                _lastCloseAction = NativeErrors.CloseAction.None;
                await FetchTokenAndConnectAsync(serial, CancellationToken.None);
                // admission arrives as SV_CONN_CONNECTED
            }
            catch (SvVoiceException e)
            {
                if (serial != _sessionSerial) return;
                if (e.Error.IsFatal) FailSession(e.Error);
                else
                {
                    Raise(e.Error);
                    ScheduleReconnect(e.Error.Code, e.Error);
                }
            }
            catch (Exception e)
            {
                _log.Error("reconnect: " + e);
            }
            finally
            {
                _reconnectInFlight = false;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Stats
        // ------------------------------------------------------------------------------------------------

        private void RefreshStats()
        {
            var s = new SvvStats { struct_size = (uint)Marshal.SizeOf<SvvStats>() };
            if (_n.GetStats(_active.Value, ref s) != Svv.Ok) return;
            bool devices = _host.AbiMinor >= Svv.MinorPlatformDevices;
            lock (_statsLock)
            {
                _stats.State = _state;
                _stats.OutputMode = s.output_mode == Svv.OutputUnityMixer ? SvOutputMode.UnityMixer : SvOutputMode.Native;
                _stats.MouthToEarMs = s.mouth_to_ear_estimate_ms;
                _stats.MouthToEarMeasured = s.mouth_to_ear_measured != 0;
                _stats.RttMs = s.rtt_ms;
                _stats.LossPercent = s.loss_percent;
                _stats.LatePercent = s.late_percent;
                _stats.JitterDelayMs = s.jitter_delay_ms;
                _stats.JitterDelayP50Ms = s.jitter_delay_p50_ms;
                _stats.JitterDelayP95Ms = s.jitter_delay_p95_ms;
                _stats.CaptureLatencyMs = s.capture_latency_ms;
                _stats.CaptureToWireMs = s.capture_to_wire_ms;
                _stats.OutputLatencyMs = s.output_latency_ms;
                _stats.ActiveSpeakers = s.active_speakers;
                _stats.Transmitting = s.transmitting != 0;
                _stats.CaptureRunning = s.capture_running != 0;
                _stats.OutputRunning = s.output_running != 0;
                _stats.PacketsLost = s.packets_lost;
                _stats.PacketsLate = s.packets_late;
                _stats.ConcealedFrames = s.concealed_frames;
                _stats.FecRecoveredFrames = s.fec_recovered_frames;
                _stats.EncoderBitrateBps = s.encoder_bitrate_bps;
                _stats.EncoderFec = s.encoder_fec != 0;
                _stats.AecDelayMs = s.aec_delay_ms;
                _stats.ErleDb = s.erle_db;
                _stats.AecResets = s.aec_resets;
                _stats.ReferenceGapSamples = s.ref_gap_samples;
                _stats.ReferenceOverrunSamples = s.ref_overrun_samples;
                _stats.CaptureOverruns = s.capture_overruns;
                _stats.OutputUnderruns = s.output_underruns;
                _stats.Reconnects = s.reconnects;
                _stats.PullConflicts = s.pull_conflicts;
                _stats.WifiLockHeld = _platform.WifiLockHeld;
                _stats.GameReference = GameReference;
                // ABI 1.3 device fields, carved from reserved space: never read from an older binary (they stay 0)
                _stats.DeviceOutputXruns = devices ? s.device_output_xruns : 0;
                _stats.DeviceInputXruns = devices ? s.device_input_xruns : 0;
                _stats.DeviceReopens = devices ? s.device_reopens : 0;
                _stats.InputDigitalSilenceMs = devices ? s.input_digital_silence_ms : 0;
                _stats.OutputBurstFrames = devices ? s.output_burst_frames : 0;
                _stats.OutputBufferFrames = devices ? s.output_buffer_frames : 0;
                _stats.InputBurstFrames = devices ? s.input_burst_frames : 0;
                _stats.DeviceFlags = devices ? (SvAudioDeviceFlags)unchecked((int)s.device_flags) : SvAudioDeviceFlags.None;
            }
            if (devices && !_presetFallbackWarned && (s.device_flags & Svv.DeviceFlagInputPresetFallback) != 0)
            {
                _presetFallbackWarned = true;
                _log.Warn("the microphone refused Android's Unprocessed input preset and runs with VoiceRecognition: higher input " +
                          "latency on Quest (SvVoiceStats.DeviceFlags has InputPresetFallback)");
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------------------------------------

        private void SetState(SvVoiceState s)
        {
            if (_state == s) return;
            _state = s;
            lock (_statsLock) _stats.State = s;
            InvokeSafe(StateChanged, s);
        }

        private void Raise(SvVoiceError e)
        {
            if (e == null) return;
            if (e.IsFatal) _lastError = e;
            if (e.IsFatal) _log.Error(e.ToString()); else _log.Warn(e.ToString());
            InvokeSafe(Error, e);
        }

        private void RaiseModerated(SvModerationNotice n) => InvokeSafe(Moderated, n);

        private void Check(int r, string what)
        {
            if (r == Svv.Ok) return;
            if (r == Svv.ErrInvalidHandle) { _log.Warn(what + ": stale native handle"); return; }
            _log.Warn(what + ": " + _n.ResultName(r));
        }

        private void CheckThrow(int r, string what)
        {
            if (r != Svv.Ok) throw new SvVoiceException(NativeErrors.ToError(r, what, _n));
        }

        private void InvokeSafe<T>(Action<T> handler, T arg)
        {
            if (handler == null) return;
            foreach (Action<T> h in handler.GetInvocationList())
            {
                try { h(arg); }
                catch (Exception e) { _log.Error("event handler threw: " + e); }
            }
        }

        private void InvokeSafe<T1, T2>(Action<T1, T2> handler, T1 a, T2 b)
        {
            if (handler == null) return;
            foreach (Action<T1, T2> h in handler.GetInvocationList())
            {
                try { h(a, b); }
                catch (Exception e) { _log.Error("event handler threw: " + e); }
            }
        }

        internal static SvVoiceScope ParseScope(string s)
        {
            switch (s)
            {
                case "proximity": return SvVoiceScope.Proximity;
                case "session": return SvVoiceScope.Session;
                case "team": return SvVoiceScope.Team;
                case "party": return SvVoiceScope.Party;
                case "tryout": return SvVoiceScope.TryOut;
                case "lobby": return SvVoiceScope.Lobby; // relay token scope: party
                default: return SvVoiceScope.Session;
            }
        }

        internal static string ScopeName(SvVoiceScope s)
        {
            switch (s)
            {
                case SvVoiceScope.Proximity: return "proximity";
                case SvVoiceScope.Team: return "team";
                case SvVoiceScope.Party: return "party";
                case SvVoiceScope.TryOut: return "tryout";
                case SvVoiceScope.Lobby: return "lobby";
                default: return "session";
            }
        }

        internal static SvTransmitMode ParseTransmit(string s)
        {
            switch (s)
            {
                case "open_mic": return SvTransmitMode.OpenMic;
                case "off": return SvTransmitMode.Off;
                default: return SvTransmitMode.PushToTalk;
            }
        }

        internal static string ReasonName(SvReportReason r)
        {
            switch (r)
            {
                case SvReportReason.Harassment: return "harassment";
                case SvReportReason.HateSpeech: return "hate_speech";
                case SvReportReason.SexualContent: return "sexual_content";
                case SvReportReason.Threats: return "threats";
                case SvReportReason.SelfHarm: return "self_harm";
                case SvReportReason.Spam: return "spam";
                case SvReportReason.Cheating: return "cheating";
                case SvReportReason.Underage: return "underage";
                case SvReportReason.Impersonation: return "impersonation";
                default: return "other";
            }
        }
    }
}
