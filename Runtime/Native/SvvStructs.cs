using System;
using System.Runtime.InteropServices;

// Blittable mirrors of voice-client/native/include/svvoice.h (SV_VOICE_ABI_VERSION 1, SV_VOICE_ABI_MINOR 3).
// Every struct is LayoutKind.Sequential with the header's explicit padding fields, so Marshal.SizeOf
// equals the header's documented size; EditMode tests assert each size, and SvVoice compares them with
// sv_get_struct_sizes() at load. Never reorder fields; append only, together with the native header.
namespace SplatterVault.Voice.Native
{
    internal static class Svv
    {
        public const int AbiVersion = 1;
        /// <summary>SV_VOICE_ABI_MINOR this package was written against. Any minor of ABI 1 loads; the features of
        /// newer minors are then skipped (NativeBuild.AbiMinor) and their struct fields are not read (they stay 0).</summary>
        public const int AbiMinor = 3;
        /// <summary>First minor whose sv_sign_api_request hashes the bearer voice key as the API does (minor 1 hashed
        /// the X25519 static key) and that has sv_set_server_clock_offset.</summary>
        public const int MinorNativeRequestSigning = 2;
        /// <summary>First minor with the platform device layer: sv_stats device fields, SV_EVENT_DEVICE reasons, the
        /// Windows loopback echo reference, HEADSET_REMOVED independent of APP_PAUSED, device-detected microphone
        /// refusal, and sv_enumerate_devices listing the platform devices before sv_configure_audio.</summary>
        public const int MinorPlatformDevices = 3;
        public const int ProtocolVersion = 1;

        public const int MaxClients = 8;
        public const int MaxChannels = 8;
        public const int MaxTokenBytes = 1000;
        public const int MaxSpeakerPoses = 64;
        public const int MaxAudioFrames = 4096;
        public const int SampleRate = 48000;
        public const ushort MemberNone = 0xFFFF;
        public const ushort MemberSelf = 0xFFFE;

        // sv_result
        public const int Ok = 0;
        public const int ErrInvalidArg = -1;
        public const int ErrInvalidHandle = -2;
        public const int ErrInvalidState = -3;
        public const int ErrUnsupported = -4;
        public const int ErrCryptoUnavailable = -5;
        public const int ErrCodecUnavailable = -6;
        public const int ErrDevice = -7;
        public const int ErrNetwork = -8;
        public const int ErrBufferTooSmall = -9;
        public const int ErrAbiMismatch = -10;
        public const int ErrTooMany = -11;
        public const int ErrNotFound = -12;
        public const int ErrInternal = -13;
        public const int ErrTokenInvalid = -14;
        public const int ErrNotConnected = -15;
        public const int ErrNotPermitted = -16;
        public const int ErrQueueFull = -17;
        /// <summary>(minor 2) the OS denied the microphone; listening keeps working.</summary>
        public const int ErrMicPermissionDenied = -18;

        // SV_FEATURE_*
        public const uint FeatureOpus = 1u << 0;
        public const uint FeatureApm = 1u << 1;
        public const uint FeatureSodium = 1u << 2;
        public const uint FeatureFvad = 1u << 3;
        public const uint FeatureOboe = 1u << 4;
        public const uint FeatureWasapi = 1u << 5;
        public const uint FeatureSteamAudio = 1u << 6;
        public const uint FeatureSpeexDsp = 1u << 7;
        public const uint FeatureTestModes = 1u << 8;
        public const uint FeatureTestCodec = 1u << 9;

        // SV_CONN_*
        public const int ConnDisconnected = 0;
        public const int ConnConnecting = 1;
        public const int ConnJoining = 2;
        public const int ConnConnected = 3;
        public const int ConnReconnecting = 4;
        public const int ConnFailed = 5;
        public const int ConnClosed = 6;

        // SV_TRANSMIT_*
        public const int TransmitOff = 0;
        public const int TransmitPushToTalk = 1;
        public const int TransmitOpenMic = 2;

        // SV_OUTPUT_*
        public const int OutputNative = 0;
        public const int OutputUnityMixer = 1;

        // SV_AUDIO_BACKEND_*
        public const int BackendPlatform = 0;
        public const int BackendVirtual = 1;
        public const int BackendNone = 2;

        // SV_AEC_*
        public const int AecOff = 0;
        public const int AecOn = 1;
        public const int AecWideDelay = 2;

        // SV_SCOPE_*
        public const int ScopeProximity = 0;
        public const int ScopeSession = 1;
        public const int ScopeTeam = 2;
        public const int ScopeParty = 3;
        public const int ScopeTryout = 4;

        // SV_PERM_*
        public const int PermSpeak = 1;
        public const int PermListen = 2;

        // SV_MEMBER_* flags
        public const int MemberCanSpeak = 1 << 0;
        public const int MemberObserver = 1 << 1;
        public const int MemberSelfMuted = 1 << 2;
        public const int MemberServerMuted = 1 << 3;
        public const int MemberDeafened = 1 << 4;

        // SV_PAUSE_*
        public const int PauseNotSelected = 1;
        public const int PauseServerMuted = 2;
        public const int PauseMembership = 3;
        public const int PauseCongestion = 4;
        public const int PauseLocalMute = 5;
        public const int PauseRateLimit = 6;

        // SV_NOTICE_*
        public const int NoticeServerMuted = 1;
        public const int NoticeServerUnmuted = 2;
        public const int NoticeKicked = 3;
        public const int NoticeTokenExpiring = 4;
        public const int NoticeTokenRequired = 5;
        public const int NoticeSpeakDenied = 6;
        public const int NoticeCongestion = 7;
        public const int NoticeRelayDraining = 8;
        public const int NoticeRelayMoving = 9;
        public const int NoticeSessionEnding = 10;
        public const int NoticeRateLimited = 11;

        // SV_CLOSE_*
        public const int CloseLeft = 1;
        public const int CloseTokenInvalid = 2;
        public const int CloseTokenExpired = 3;
        public const int CloseTokenScope = 4;
        public const int CloseKeyMismatch = 5;
        public const int CloseStaleVersion = 6;
        public const int CloseKicked = 7;
        public const int CloseRevoked = 8;
        public const int CloseReplaced = 9;
        public const int CloseTokenTooOld = 10;
        public const int CloseSessionEnded = 11;
        public const int CloseAbuse = 12;
        public const int CloseRelayShutdown = 13;
        public const int CloseCapacity = 14;
        public const int CloseProtocolError = 15;

        // SV_REFRESH_*
        public const int RefreshPeriodic = 1;
        public const int RefreshExpiring = 2;
        public const int RefreshRequired = 3;
        public const int RefreshForJoin = 4;

        // SV_RECONNECT_*
        public const int ReconnectHandshakeTimeout = 1;
        public const int ReconnectControlTimeout = 2;
        public const int ReconnectRelayMoving = 3;
        public const int ReconnectClosed = 4;

        // SV_EVENT_*
        public const uint EventNone = 0;
        public const uint EventConnectionState = 1;
        public const uint EventWelcome = 2;
        public const uint EventParticipantJoined = 3;
        public const uint EventParticipantUpdated = 4;
        public const uint EventParticipantLeft = 5;
        public const uint EventSpeaking = 6;
        public const uint EventSpeakerPaused = 7;
        public const uint EventNotice = 8;
        public const uint EventClosed = 9;
        public const uint EventTokenRefreshNeeded = 10;
        public const uint EventReconnectNeeded = 11;
        public const uint EventError = 12;
        public const uint EventStats = 13;
        public const uint EventDevice = 14;
        public const uint EventEventsDropped = 15;
        public const uint EventChannelsChanged = 16;

        // SV_DETAIL_*
        public const int DetailNone = 0;
        public const int DetailTokenParse = 1;
        public const int DetailTokenKey = 2;
        public const int DetailTokenRelay = 3;
        public const int DetailTokenExpired = 4;
        public const int DetailCaptureOverrun = 5;
        public const int DetailSendQueueFull = 6;
        public const int DetailDeviceOpen = 7;
        public const int DetailSocket = 8;
        public const int DetailProtocol = 9;
        /// <summary>(minor 1) capture refused: RECORD_AUDIO / Windows microphone privacy denied.</summary>
        public const int DetailMicPermissionDenied = 10;
        /// <summary>(minor 2) capture refused or stopped: no token yet, an under-13 token, or no speak channel.</summary>
        public const int DetailCaptureNotPermitted = 11;
        /// <summary>(minor 2) a game-reference push used an unsupported sample rate (param = the rate); once per client.</summary>
        public const int DetailReferenceRate = 12;

        // Device events
        public const int DeviceCapture = 1;
        public const int DeviceOutput = 2;
        public const int DeviceStateStopped = 0;
        public const int DeviceStateStarted = 1;
        /// <summary>Minor 3: a start failed, or reopening gave up (or the OS refused the microphone). param = the backend's
        /// code; ALWAYS followed (not necessarily adjacent) by an SV_EVENT_ERROR (SV_ERR_DEVICE + DetailDeviceOpen, or
        /// SV_ERR_MIC_PERMISSION_DENIED + DetailMicPermissionDenied). Unless the start call returned the failure itself, the
        /// stream stays wanted (a resume, a route change or the next sv_start_* retries it).</summary>
        public const int DeviceStateError = 2;
        public const int DeviceStateDisconnected = 3;

        // SV_DEVICE_REASON_* (minor 3, SV_EVENT_DEVICE.param). A platform result code (negative Oboe/AAudio result,
        // HRESULT with bit 31 set) comes in the same field instead: negative as int32.
        public const int DeviceReasonNone = 0;
        public const int DeviceReasonWatchdog = 1;
        public const int DeviceReasonPaused = 2;
        public const int DeviceReasonReopened = 3;
        public const int DeviceReasonDefaultChanged = 4;
        /// <summary>OUTPUT DISCONNECTED echoing sv_notify_platform(SV_PLATFORM_ROUTE_CHANGED): nothing was closed; the
        /// SV_ROUTE_* value is in sv_event.flags (it is never in param).</summary>
        public const int DeviceReasonRouteChanged = 5;

        // SV_DEVICE_FLAG_* (minor 3, sv_stats.device_flags)
        public const uint DeviceFlagOutputOpen = 1u << 0;
        public const uint DeviceFlagInputOpen = 1u << 1;
        public const uint DeviceFlagOutputMmap = 1u << 2;
        public const uint DeviceFlagInputMmap = 1u << 3;
        public const uint DeviceFlagOutputLowLatency = 1u << 4;
        public const uint DeviceFlagInputLowLatency = 1u << 5;
        public const uint DeviceFlagOutputHwTimestamps = 1u << 6;
        public const uint DeviceFlagInputHwTimestamps = 1u << 7;
        public const uint DeviceFlagAppPaused = 1u << 8;
        public const uint DeviceFlagHeadsetRemoved = 1u << 9;
        public const uint DeviceFlagReopening = 1u << 10;
        public const uint DeviceFlagFailed = 1u << 11;
        public const uint DeviceFlagReferenceOpen = 1u << 12;
        /// <summary>sv_start_output returned SV_OK and neither STARTED nor ERROR was raised yet (opening, or paused).</summary>
        public const uint DeviceFlagOutputStarting = 1u << 13;
        /// <summary>The same for the microphone.</summary>
        public const uint DeviceFlagInputStarting = 1u << 14;
        /// <summary>Android: the microphone refused the Unprocessed preset and runs with VoiceRecognition (higher input
        /// latency on Quest).</summary>
        public const uint DeviceFlagInputPresetFallback = 1u << 15;

        // SV_STREAM_*
        public const int StreamIdle = 0;
        public const int StreamBuffering = 1;
        public const int StreamPlaying = 2;
        public const int StreamConcealing = 3;
        public const int StreamPaused = 4;

        // SV_PLATFORM_*
        public const int PlatformAppPaused = 1;
        public const int PlatformInputFocus = 2;
        public const int PlatformRouteChanged = 3;
        public const int PlatformMicSilenced = 4;
        /// <summary>Minor 3: its own flag, independent of PlatformAppPaused (older binaries stored it into the app-paused
        /// flag, so putting the headset back on resumed a paused app).</summary>
        public const int PlatformHeadsetRemoved = 5;
        public const int PlatformListenerPause = 6;
        /// <summary>(minor 1) value 1 = granted, 0 = denied.</summary>
        public const int PlatformMicPermission = 7;

        // SV_ROUTE_*
        public const int RouteSpeaker = 0;
        public const int RouteWiredHeadset = 1;
        public const int RouteBluetooth = 2;
        public const int RouteUsb = 3;
        public const int RouteLink = 4;

        // SV_CLIENT_FLAG_*
        public const uint ClientFlagEditorWatchdog = 1u << 0;
        public const uint ClientFlagAllocTripwire = 1u << 1;

        // SV_AUDIO_FLAG_*
        public const uint AudioFlagAutoCapture = 1u << 0;
        public const uint AudioFlagSpatialize = 1u << 1;
        public const uint AudioFlagHighPass = 1u << 2;
        public const uint AudioFlagNoiseSuppression = 1u << 3;
        public const uint AudioFlagAgc = 1u << 4;
        public const uint AudioFlagLoudnessNormalize = 1u << 5;
        /// <summary>(minor 3) Windows: don't use the WASAPI loopback of the output device as the echo reference.</summary>
        public const uint AudioFlagNoLoopbackReference = 1u << 6;
        public const uint AudioFlagsExplicit = 1u << 31;

        // SV_CONNECT_FLAG_*
        public const uint ConnectFlagTestLoopback = 1u << 0;

        // SV_SPEAKER_POSE_* / SV_SPEAKER_FLAT
        public const ushort SpeakerPoseValid = 1 << 0;
        public const ushort SpeakerFlat = 1 << 1;

        // SV_DIRECTION_*
        public const int DirectionInput = 0;
        public const int DirectionOutput = 1;

        // SV_WIFI_* (minor 1, sv_host_telemetry.wifi_state)
        public const int WifiUnknown = 0;
        public const int WifiOff = 1;
        public const int WifiConnected = 2;
        public const int WifiDisconnected = 3;

        // SV_REF_SOURCE_* (minor 1, sv_reference_status.game_ref_source)
        public const int RefSourceNone = 0;
        public const int RefSourceMixerEffect = 1;
        public const int RefSourceListenerTap = 2;
        /// <summary>(minor 3) Windows: the WASAPI loopback of the output device. While it is IN USE (LoopbackFlagInUse) it IS
        /// the whole reference and mixer-effect / listener-tap blocks are dropped (counted in source_conflicts); native
        /// decides per 10 ms block, so the Unity sources keep feeding at all times.</summary>
        public const int RefSourceLoopback = 3;

        // SV_LOOPBACK_FLAG_* (minor 3, sv_reference_status.loopback_flags)
        public const uint LoopbackFlagOpen = 1u << 0;
        public const uint LoopbackFlagPostVolume = 1u << 1;
        public const uint LoopbackFlagReceiving = 1u << 2;
        /// <summary>The loopback IS the echo reference right now: open, on the system default render endpoint (the one Unity
        /// plays to), our native output (if running) on that endpoint, and receiving.</summary>
        public const uint LoopbackFlagInUse = 1u << 3;
        /// <summary>The open loopback taps the system default render endpoint (as of its open).</summary>
        public const uint LoopbackFlagDefaultEndpoint = 1u << 4;

        // SV_TEST_RELAY_FLAG_*
        public const uint TestRelayFlagUdp = 1u << 0;
        public const uint TestRelayFlagUnderLoad = 1u << 1;
        public const uint TestRelayFlagEcho = 1u << 2;

        // Documented struct sizes (header comments). Checked by tests and against sv_get_struct_sizes().
        public const int SizeBuildInfo = 176;
        public const int SizeStructSizes = 72;
        /// <summary>sv_struct_sizes as a minor-0 binary knows it (the first 16 fields).</summary>
        public const int SizeStructSizesMinor0 = 64;
        public const int SizeClientConfig = 32;
        public const int SizeAudioConfig = 320;
        public const int SizeConnectParams = 192;
        public const int SizeChannelInfo = 76;
        public const int SizePose = 40;
        public const int SizeSpeakerPose = 32;
        public const int SizeEvent = 64;
        public const int SizeStats = 280;
        public const int SizeParticipant = 216;
        public const int SizePullInfo = 32;
        public const int SizeDeviceInfo = 264;
        public const int SizeTestRelayConfig = 64;
        public const int SizeTestRelayInfo = 176;
        public const int SizeTestChannel = 72;
        public const int SizeTestTokenParams = 816;
        public const int SizeHostTelemetry = 224;
        public const int SizeReferenceStatus = 64;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvBuildInfo
    {
        public uint struct_size;
        public uint abi_version;
        public uint protocol_version;
        public uint features;
        public fixed byte version[32];
        public fixed byte git_sha[48];
        public fixed byte target[32];
        public fixed byte compiler[48];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SvvStructSizes
    {
        public uint struct_size;
        public uint build_info;
        public uint client_config;
        public uint audio_config;
        public uint connect_params;
        public uint channel_info;
        public uint pose;
        public uint speaker_pose;
        public uint @event;
        public uint stats;
        public uint participant;
        public uint pull_info;
        public uint device_info;
        public uint test_relay_config;
        public uint test_relay_info;
        public uint test_token_params;
        // minor 1: written only when struct_size >= 72 (a minor-0 binary leaves them 0)
        public uint host_telemetry;
        public uint reference_status;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvClientConfig
    {
        public uint struct_size;
        public uint abi_version;
        public uint flags;
        public uint reserved0;
        public fixed uint reserved[4];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvAudioConfig
    {
        public uint struct_size;
        public int backend;
        public int output_mode;
        public int sample_rate;
        public int frame_ms;
        public int output_channels;
        public int output_burst_frames;
        public int aec_mode;
        public int vad_mode;
        public int preroll_ms;
        public int hangover_ms;
        public int ptt_tail_ms;
        public int jitter_min_ms;
        public int jitter_max_ms;
        public int high_pass_hz;
        public uint flags;
        public fixed byte input_device_id[128];
        public fixed byte output_device_id[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvConnectParams
    {
        public uint struct_size;
        public uint flags;
        public fixed byte relay_host[64];
        public ushort relay_port;
        public byte protocol_version;
        public byte env;
        public fixed byte relay_id[36];
        public fixed byte relay_static_public_key[32];
        public fixed byte admit[28];
        public byte listen_mask;
        public byte self_flags;
        public ushort refresh_after_s;
        public fixed uint reserved[4];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvChannelInfo
    {
        public byte index;
        public byte scope;
        public byte perms;
        public byte listening;
        public byte transmitting;
        public byte server_muted;
        public fixed byte reserved[2];
        public fixed byte room[68];
    }

    /// <summary>Unity world space: left-handed, +X right, +Y up, +Z forward, metres; rotation x, y, z, w.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvPose
    {
        public long time_ns;
        public fixed float position[3];
        public fixed float rotation[4];
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvSpeakerPose
    {
        public ushort member;
        public ushort flags;
        public fixed float position[3];
        public float min_distance;
        public float max_distance;
        public float occlusion;
        public uint reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvEvent
    {
        public uint type;
        public ushort member;
        public ushort flags;
        public int code;
        public int value;
        public long time_ns;
        public fixed byte pid[8];
        public uint param;
        public byte channels;
        public fixed byte reserved8[3];
        public fixed float fvalue[4];
        public fixed uint reserved[2];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvStats
    {
        public uint struct_size;
        public int connection_state;
        public ulong packets_sent;
        public ulong packets_received;
        public ulong bytes_sent;
        public ulong bytes_received;
        public long relay_clock_offset_us;
        public ushort own_member;
        public byte listen_mask;
        public byte transmit_channel;
        public int last_close_reason;
        public float rtt_ms;
        public float rtt_var_ms;
        public uint audio_packets_sent;
        public uint audio_packets_received;
        public uint packets_lost;
        public uint packets_late;
        public uint packets_dropped_replay;
        public uint packets_dropped_invalid;
        public uint concealed_frames;
        public uint fec_recovered_frames;
        public float loss_percent;
        public float late_percent;
        public float jitter_delay_ms;
        public float jitter_delay_p50_ms;
        public float jitter_delay_p95_ms;
        public float jitter_target_ms;
        public float capture_latency_ms;
        public float capture_to_wire_ms;
        public float network_one_way_ms;
        public float output_latency_ms;
        public float mouth_to_ear_estimate_ms;
        public int mouth_to_ear_measured;
        public uint ref_gap_samples;
        public uint ref_overrun_samples;
        public uint ref_resets;
        public uint aec_resets;
        public float aec_delay_ms;
        public float erle_db;
        public uint capture_overruns;
        public uint output_underruns;
        public uint events_dropped;
        public uint control_retransmits;
        public uint rekeys;
        public uint reconnects;
        public int encoder_bitrate_bps;
        public int encoder_fec;
        public int encoder_expected_loss;
        public int output_mode;
        /// <summary>1 while capture is WANTED (minor 3: started, starting, paused or failed-and-retrying; device_flags says
        /// what the device is doing).</summary>
        public int capture_running;
        /// <summary>The same for output.</summary>
        public int output_running;
        public int transmitting;
        public int active_speakers;
        public uint rt_alloc_violations;
        public uint frames_dropped_latency;
        /// <summary>(minor 2) concurrent second pull of one member / of the mix, refused with silence.</summary>
        public uint pull_conflicts;
        // minor 3: platform device (0 with the virtual backend), carved from reserved; size unchanged
        /// <summary>236: output stream underruns reported by the platform.</summary>
        public uint device_output_xruns;
        /// <summary>240: microphone stream overruns reported by the platform.</summary>
        public uint device_input_xruns;
        /// <summary>244: streams reopened (disconnect, watchdog, resume, route).</summary>
        public uint device_reopens;
        /// <summary>248: current run of exact-zero microphone samples, ms (the OS is feeding silence).</summary>
        public uint input_digital_silence_ms;
        /// <summary>252: output callback size (AAudio framesPerBurst), 0 = none.</summary>
        public int output_burst_frames;
        /// <summary>256: output buffer size in frames (grows on xruns).</summary>
        public int output_buffer_frames;
        /// <summary>260: microphone callback size, 0 = none.</summary>
        public int input_burst_frames;
        /// <summary>264: SV_DEVICE_FLAG_*.</summary>
        public uint device_flags;
        public fixed uint reserved[3];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvParticipant
    {
        public uint struct_size;
        public ushort member;
        public byte flags;
        public byte channels;
        public fixed byte pid[8];
        public fixed byte name[100];
        public fixed byte gref[68];
        public float volume;
        public byte local_muted;
        public byte speaking;
        public byte stream_state;
        public byte level;
        public int jitter_delay_ms;
        public uint packets_received;
        public uint packets_lost;
        public uint packets_late;
        public uint concealed_frames;
        public uint fec_recovered;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SvvPullInfo
    {
        public uint struct_size;
        public int frames_written;
        public int state;
        public int jitter_delay_ms;
        public uint stream_ts;
        public int speaking;
        public float peak;
        public uint reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvDeviceInfo
    {
        public fixed byte id[128];
        public fixed byte name[128];
        public int direction;
        public int is_default;
    }

    /// <summary>(minor 1) sv_host_telemetry: what only the C# side knows (design 6.3). size = 224.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvHostTelemetry
    {
        public uint struct_size;
        public int unity_dsp_buffer_size;
        public int unity_dsp_num_buffers;
        public int unity_output_sample_rate;
        public int wifi_state;
        public int wifi_band_mhz;
        public int wifi_rssi_dbm;
        public int wifi_low_latency_lock;
        public uint audio_thread_stalls;
        public float audio_thread_max_gap_ms;
        public float frame_rate;
        public int reserved0;
        public fixed byte device_model[64];
        public fixed byte os_version[64];
        public fixed byte unity_version[32];
        public fixed uint reserved[4];
    }

    /// <summary>(minor 1) sv_reference_status: echo-reference health of one client. size = 64. Minor 3: while the
    /// loopback is IN USE (loopback_flags has LoopbackFlagInUse) the fields at 4, 8, 12, 16 and 52 describe the loopback
    /// (game_ref_source = RefSourceLoopback, game_ref_active = 1, voice_ref_active = 0); game_blocks still counts the Unity
    /// pushes, each of them dropped and counted in source_conflicts.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct SvvReferenceStatus
    {
        public uint struct_size;
        public int game_ref_active;
        public int game_ref_source;
        public int voice_ref_active;
        public int last_game_block_age_ms;
        public uint game_blocks;
        public uint game_blocks_dropped;
        public uint game_reanchors;
        public uint gap_samples;
        public uint overrun_samples;
        public uint resets;
        public int is_reference_target;
        /// <summary>(minor 2) blocks dropped because the other source owns the reference (one producer at a time).</summary>
        public uint source_conflicts;
        /// <summary>(minor 2) rate of the most recent game block (resampled to 48 kHz when different); 0 if none.</summary>
        public int game_ref_sample_rate;
        /// <summary>(minor 3) 56: SV_LOOPBACK_FLAG_*.</summary>
        public uint loopback_flags;
        /// <summary>(minor 3) 60: loopback timeline re-anchors, cumulative for the client.</summary>
        public uint loopback_reanchors;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvTestRelayConfig
    {
        public uint struct_size;
        public uint flags;
        public ushort port;
        public byte env;
        public byte reserved0;
        public fixed byte relay_id[36];
        public float loss_percent;
        public uint seed;
        public fixed uint reserved[2];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvTestRelayInfo
    {
        public uint struct_size;
        public uint flags;
        public fixed byte relay_host[64];
        public ushort relay_port;
        public byte protocol_version;
        public byte env;
        public fixed byte relay_id[36];
        public fixed byte relay_static_public_key[32];
        public fixed byte admit[28];
        public uint connect_flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvTestChannel
    {
        public byte scope;
        public byte perms;
        public fixed byte reserved[2];
        public fixed byte room[68];
    }

    /// <summary>channels is sv_test_channel[8] (8 × 72 bytes); write it through SetChannel.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct SvvTestTokenParams
    {
        public uint struct_size;
        public byte nch;
        public byte age;
        public byte flags;
        public byte max_streams;
        public byte min_frame_ms;
        public fixed byte reserved0[3];
        public int lifetime_s;
        public fixed byte pid[8];
        public fixed byte client_static_public_key[32];
        public fixed byte name[100];
        public fixed byte gref[68];
        public fixed byte channels[576];
        public fixed uint reserved[4];

        public void SetChannel(int i, SvvTestChannel ch)
        {
            if ((uint)i >= Svv.MaxChannels) throw new ArgumentOutOfRangeException(nameof(i));
            fixed (byte* p = channels)
                *(SvvTestChannel*)(p + i * Svv.SizeTestChannel) = ch;
        }
    }

    /// <summary>Helpers for the fixed-size UTF-8 char arrays.</summary>
    internal static unsafe class SvvStrings
    {
        /// <summary>Writes s as NUL-terminated UTF-8, cut at a character boundary to fit (telemetry strings).</summary>
        public static void WriteTruncated(byte* dst, int capacity, string s)
        {
            for (int i = 0; i < capacity; i++) dst[i] = 0;
            if (string.IsNullOrEmpty(s) || capacity <= 1) return;
            byte[] b = System.Text.Encoding.UTF8.GetBytes(s);
            int n = Math.Min(b.Length, capacity - 1);
            while (n > 0 && n < b.Length && (b[n] & 0xC0) == 0x80) n--; // don't split a UTF-8 sequence
            for (int i = 0; i < n; i++) dst[i] = b[i];
        }

        /// <summary>Writes s as NUL-terminated UTF-8; false if it doesn't fit (the library would reject it).</summary>
        public static bool Write(byte* dst, int capacity, string s)
        {
            for (int i = 0; i < capacity; i++) dst[i] = 0;
            if (string.IsNullOrEmpty(s)) return true;
            byte[] b = System.Text.Encoding.UTF8.GetBytes(s);
            if (b.Length >= capacity) return false;
            for (int i = 0; i < b.Length; i++) dst[i] = b[i];
            return true;
        }

        public static string Read(byte* src, int capacity) => Core.Utf8.FromFixed(src, capacity);

        public static void Copy(byte* dst, byte[] src, int count)
        {
            for (int i = 0; i < count; i++) dst[i] = src[i];
        }

        public static ulong ReadPid(byte* pid)
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v = (v << 8) | pid[i]; // 16 hex digits as 8 bytes, big-endian
            return v;
        }
    }
}
