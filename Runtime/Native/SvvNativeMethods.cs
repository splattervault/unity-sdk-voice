#if (UNITY_ANDROID || UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || SV_VOICE_FORCE_NATIVE) && !UNITY_SERVER
#define SVV_NATIVE_AVAILABLE
#endif
#if SVV_NATIVE_AVAILABLE
using System;
using System.Runtime.InteropServices;

namespace SplatterVault.Voice.Native
{
    /// <summary>
    /// P/Invoke declarations for every export of svvoice.h (ABI 1, minor 3) except sv_push_reference_to_target,
    /// which only the audioplugin_svvoice mixer effect calls. Library name "svvoice" on every platform:
    /// svvoice.dll on Windows, libsvvoice.so on Android (IL2CPP prepends "lib"). Cdecl, blittable types only,
    /// no callbacks. Nothing else in the package calls these directly: SvvNativeLibrary wraps them.
    /// The minor-1/2 imports are resolved lazily: on an older binary calling one throws EntryPointNotFoundException,
    /// so callers check NativeBuild.AbiMinor first (NativeHost probes sv_get_abi_minor inside a catch). Minor 3 adds
    /// no exports, only struct fields carved from reserved space, flags and event parameters.
    /// </summary>
    internal static unsafe class SvvNativeMethods
    {
        internal const string Lib = "svvoice";
        private const CallingConvention Cc = CallingConvention.Cdecl;

        // --- Library level --------------------------------------------------------------------------
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_get_abi_version();

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_get_build_info(ref SvvBuildInfo info);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_get_struct_sizes(ref SvvStructSizes sizes);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern IntPtr sv_result_name(int result);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern long sv_now_ns();

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_shutdown_all();

        // --- Client lifecycle and keys ----------------------------------------------------------------
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_create(ref SvvClientConfig cfg, out uint client);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_destroy(uint client);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_generate_voice_key(uint client, [Out] byte[] outPublicKey32);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_generate_device_key(uint client, [Out] byte[] outPublicKey32);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_sign_with_device_key(uint client, [In] byte[] msg, int msgLen, [Out] byte[] outSignature64);

        // --- Audio configuration and devices ----------------------------------------------------------
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_configure_audio(uint client, ref SvvAudioConfig cfg);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_enumerate_devices(uint client, int direction, [Out] SvvDeviceInfo[] outDevices, int max, out int outCount);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_start_capture(uint client);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_stop_capture(uint client);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_start_output(uint client);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_stop_output(uint client);

        // --- Transmit control -------------------------------------------------------------------------
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_transmit_mode(uint client, int mode, byte channelIndex);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_push_to_talk(uint client, int pressed);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_self_mute(uint client, int muted);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_deafened(uint client, int deafened);

        // --- Output control and poses -----------------------------------------------------------------
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_output_volume(uint client, float gain);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_participant_volume(uint client, ushort member, float gain);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_participant_local_mute(uint client, ushort member, int muted);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_listener_pose(uint client, ref SvvPose pose);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_speaker_poses(uint client, [In] SvvSpeakerPose[] poses, int count);

        // --- Connection and channels ------------------------------------------------------------------
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_connect(uint client, ref SvvConnectParams p, [In] byte[] token, int tokenLen);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_refresh_token(uint client, [In] byte[] token, int tokenLen, [In] byte[] admit28OrNull);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_disconnect(uint client, int reason);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_join_channel(uint client, byte channelIndex);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_leave_channel(uint client, byte channelIndex);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_get_channels(uint client, [Out] SvvChannelInfo[] outChannels, int max, out int outCount);

        // --- [audio] Unity audio thread ---------------------------------------------------------------
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_pull_speaker(uint client, ushort member, float* outSamples, int frames, int channels,
            int sampleRate, long estPresentTimeNs, SvvPullInfo* info);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_pull_mix(uint client, float* outSamples, int frames, int channels, int sampleRate,
            long estPresentTimeNs, SvvPullInfo* info);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_push_game_reference(uint client, float* input, int frames, int channels, int sampleRate,
            ulong dspSamplePos, long estPresentTimeNs);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_reference_delays(uint client, int voiceRefDelayUs, int gameRefDelayUs);

        // --- Virtual device ---------------------------------------------------------------------------
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_virtual_capture_push(uint client, float* mono, int frames, long captureTimeNs);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_virtual_output_pull(uint client, float* outSamples, int frames, long presentTimeNs);

        // --- Platform notifications, events and statistics --------------------------------------------
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_notify_platform(uint client, int kind, int value);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_poll_events(uint client, [Out] SvvEvent[] outEvents, int max);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_get_stats(uint client, ref SvvStats stats);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_get_participant(uint client, ushort member, ref SvvParticipant participant);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_get_participants(uint client, [Out] ushort[] outMembers, int max, out int outCount);

        // --- Minor 1: build stamp, request signing, host telemetry, echo-reference routing ----------------
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_get_abi_minor();

        /// <summary>Static ASCII string, never freed: read with Marshal.PtrToStringAnsi.</summary>
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern IntPtr sv_get_git_sha();

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_export_device_key(uint client, [Out] byte[] outSeed32);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_import_device_key(uint client, [In] byte[] seed32, [Out] byte[] outPublicKey32);

        /// <summary>method, path, timestamp and voiceKey (the bearer "svv1." string) are NUL-terminated ASCII; outMessage
        /// may be null (cap 0). Minor 2 hashes the voice key as the API does; minor 1 hashed the X25519 static key.</summary>
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_sign_api_request(uint client, byte* method, byte* path, byte* timestamp, byte* voiceKey,
            byte* body, int bodyLen, byte* outSignature64, byte* outMessage, int outMessageCap, int* outMessageLen);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_sha256(byte* data, int len, byte* outDigest32);

        /// <summary>(minor 2) server Unix time minus device Unix time, ms: token expiry is judged on server time.</summary>
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_server_clock_offset(uint client, long serverMinusLocalMs);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_report_host_telemetry(uint client, ref SvvHostTelemetry telemetry);

        /// <summary>0 clears the process-wide reference target.</summary>
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_set_reference_target(uint client);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_get_reference_status(uint client, ref SvvReferenceStatus status);

        // --- Test mode (SV_FEATURE_TEST_MODES builds only; SV_ERR_UNSUPPORTED in release) -----------------
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_test_relay_create(ref SvvTestRelayConfig cfg, out uint outRelay, ref SvvTestRelayInfo outInfo);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_test_relay_destroy(uint relay);

        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_test_relay_mint_token(uint relay, ref SvvTestTokenParams p, [Out] byte[] outToken, int cap, out int outLen);

        /// <summary>toConn: the target client's admission order at this relay (0 = first admitted).</summary>
        [DllImport(Lib, CallingConvention = Cc, ExactSpelling = true)]
        internal static extern int sv_test_relay_inject(uint relay, ushort toConn, int kind, int a, int b);
    }
}
#endif
