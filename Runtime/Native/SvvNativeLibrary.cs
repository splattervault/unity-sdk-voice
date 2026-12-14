#if (UNITY_ANDROID || UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || SV_VOICE_FORCE_NATIVE) && !UNITY_SERVER
#define SVV_NATIVE_AVAILABLE
#endif
using System;
using System.Runtime.InteropServices;

namespace SplatterVault.Voice.Native
{
    /// <summary>
    /// ISvvNative over the real library. On platforms without a build (macOS/Linux players, iOS, dedicated
    /// servers) it is never constructed: SvvNativeLibrary.IsPlatformSupported is false and SvVoice reports
    /// native_load_failed without touching P/Invoke.
    /// </summary>
    internal sealed unsafe class SvvNativeLibrary : ISvvNative
    {
#if SVV_NATIVE_AVAILABLE
        public const bool IsPlatformSupported = true;
#else
        public const bool IsPlatformSupported = false;
#endif

        public static readonly SvvNativeLibrary Instance = new SvvNativeLibrary();

        private SvvNativeLibrary() { }

#if SVV_NATIVE_AVAILABLE
        public int GetAbiVersion() => SvvNativeMethods.sv_get_abi_version();
        public int GetBuildInfo(ref SvvBuildInfo info) => SvvNativeMethods.sv_get_build_info(ref info);
        public int GetStructSizes(ref SvvStructSizes sizes) => SvvNativeMethods.sv_get_struct_sizes(ref sizes);

        public string ResultName(int result)
        {
            IntPtr p = SvvNativeMethods.sv_result_name(result);
            return p == IntPtr.Zero ? "SV_UNKNOWN" : Marshal.PtrToStringAnsi(p);
        }

        public long NowNs() => SvvNativeMethods.sv_now_ns();
        public int ShutdownAll() => SvvNativeMethods.sv_shutdown_all();
        public int Create(ref SvvClientConfig cfg, out uint client) => SvvNativeMethods.sv_create(ref cfg, out client);
        public int Destroy(uint client) => SvvNativeMethods.sv_destroy(client);
        public int GenerateVoiceKey(uint client, byte[] pub) => Len(pub, 32) ?? SvvNativeMethods.sv_generate_voice_key(client, pub);
        public int GenerateDeviceKey(uint client, byte[] pub) => Len(pub, 32) ?? SvvNativeMethods.sv_generate_device_key(client, pub);

        public int SignWithDeviceKey(uint client, byte[] msg, int msgLen, byte[] sig)
        {
            if (msg == null || msgLen < 0 || msgLen > msg.Length) return Svv.ErrInvalidArg;
            return Len(sig, 64) ?? SvvNativeMethods.sv_sign_with_device_key(client, msg, msgLen, sig);
        }

        public int ConfigureAudio(uint client, ref SvvAudioConfig cfg) => SvvNativeMethods.sv_configure_audio(client, ref cfg);

        public int EnumerateDevices(uint client, int direction, SvvDeviceInfo[] outDevices, int max, out int count)
        {
            count = 0;
            if (outDevices == null || max < 0 || max > outDevices.Length) return Svv.ErrInvalidArg;
            return SvvNativeMethods.sv_enumerate_devices(client, direction, outDevices, max, out count);
        }

        public int StartCapture(uint client) => SvvNativeMethods.sv_start_capture(client);
        public int StopCapture(uint client) => SvvNativeMethods.sv_stop_capture(client);
        public int StartOutput(uint client) => SvvNativeMethods.sv_start_output(client);
        public int StopOutput(uint client) => SvvNativeMethods.sv_stop_output(client);
        public int SetTransmitMode(uint client, int mode, byte ch) => SvvNativeMethods.sv_set_transmit_mode(client, mode, ch);
        public int SetPushToTalk(uint client, int pressed) => SvvNativeMethods.sv_set_push_to_talk(client, pressed);
        public int SetSelfMute(uint client, int muted) => SvvNativeMethods.sv_set_self_mute(client, muted);
        public int SetDeafened(uint client, int deafened) => SvvNativeMethods.sv_set_deafened(client, deafened);
        public int SetOutputVolume(uint client, float gain) => SvvNativeMethods.sv_set_output_volume(client, gain);
        public int SetParticipantVolume(uint client, ushort member, float gain) => SvvNativeMethods.sv_set_participant_volume(client, member, gain);
        public int SetParticipantLocalMute(uint client, ushort member, int muted) => SvvNativeMethods.sv_set_participant_local_mute(client, member, muted);
        public int SetListenerPose(uint client, ref SvvPose pose) => SvvNativeMethods.sv_set_listener_pose(client, ref pose);

        public int SetSpeakerPoses(uint client, SvvSpeakerPose[] poses, int count)
        {
            if (poses == null || count < 0 || count > poses.Length || count > Svv.MaxSpeakerPoses) return Svv.ErrInvalidArg;
            return SvvNativeMethods.sv_set_speaker_poses(client, poses, count);
        }

        public int Connect(uint client, ref SvvConnectParams p, byte[] token, int tokenLen)
        {
            if (token == null || tokenLen <= 0 || tokenLen > token.Length || tokenLen > Svv.MaxTokenBytes) return Svv.ErrInvalidArg;
            return SvvNativeMethods.sv_connect(client, ref p, token, tokenLen);
        }

        public int RefreshToken(uint client, byte[] token, int tokenLen, byte[] admit)
        {
            if (token == null || tokenLen <= 0 || tokenLen > token.Length || tokenLen > Svv.MaxTokenBytes) return Svv.ErrInvalidArg;
            if (admit != null && admit.Length != 28) return Svv.ErrInvalidArg;
            return SvvNativeMethods.sv_refresh_token(client, token, tokenLen, admit);
        }

        public int Disconnect(uint client, int reason) => SvvNativeMethods.sv_disconnect(client, reason);
        public int JoinChannel(uint client, byte index) => SvvNativeMethods.sv_join_channel(client, index);
        public int LeaveChannel(uint client, byte index) => SvvNativeMethods.sv_leave_channel(client, index);

        public int GetChannels(uint client, SvvChannelInfo[] outChannels, int max, out int count)
        {
            count = 0;
            if (outChannels == null || max < 0 || max > outChannels.Length) return Svv.ErrInvalidArg;
            return SvvNativeMethods.sv_get_channels(client, outChannels, max, out count);
        }

        public int PullSpeaker(uint client, ushort member, float* output, int frames, int channels, int sampleRate,
            long estPresentTimeNs, SvvPullInfo* info) =>
            SvvNativeMethods.sv_pull_speaker(client, member, output, frames, channels, sampleRate, estPresentTimeNs, info);

        public int PullMix(uint client, float* output, int frames, int channels, int sampleRate, long estPresentTimeNs,
            SvvPullInfo* info) =>
            SvvNativeMethods.sv_pull_mix(client, output, frames, channels, sampleRate, estPresentTimeNs, info);

        public int PushGameReference(uint client, float* input, int frames, int channels, int sampleRate, ulong dspSamplePos,
            long estPresentTimeNs) =>
            SvvNativeMethods.sv_push_game_reference(client, input, frames, channels, sampleRate, dspSamplePos, estPresentTimeNs);

        public int SetReferenceDelays(uint client, int voiceUs, int gameUs) => SvvNativeMethods.sv_set_reference_delays(client, voiceUs, gameUs);
        public int NotifyPlatform(uint client, int kind, int value) => SvvNativeMethods.sv_notify_platform(client, kind, value);

        public int PollEvents(uint client, SvvEvent[] outEvents, int max)
        {
            if (outEvents == null || max < 0 || max > outEvents.Length) return Svv.ErrInvalidArg;
            return SvvNativeMethods.sv_poll_events(client, outEvents, max);
        }

        public int GetStats(uint client, ref SvvStats stats) => SvvNativeMethods.sv_get_stats(client, ref stats);
        public int GetParticipant(uint client, ushort member, ref SvvParticipant p) => SvvNativeMethods.sv_get_participant(client, member, ref p);

        public int GetParticipants(uint client, ushort[] outMembers, int max, out int count)
        {
            count = 0;
            if (outMembers == null || max < 0 || max > outMembers.Length) return Svv.ErrInvalidArg;
            return SvvNativeMethods.sv_get_participants(client, outMembers, max, out count);
        }

        // --- Minor 1 (EntryPointNotFoundException on a minor-0 binary; callers check AbiMinor first) ---
        public int GetAbiMinor() => SvvNativeMethods.sv_get_abi_minor();

        public string GetGitSha()
        {
            IntPtr p = SvvNativeMethods.sv_get_git_sha();
            return p == IntPtr.Zero ? "unknown" : Marshal.PtrToStringAnsi(p);
        }

        public int ExportDeviceKey(uint client, byte[] seed) => Len(seed, 32) ?? SvvNativeMethods.sv_export_device_key(client, seed);

        public int ImportDeviceKey(uint client, byte[] seed, byte[] pub)
        {
            if (seed == null || seed.Length != 32) return Svv.ErrInvalidArg;
            return Len(pub, 32) ?? SvvNativeMethods.sv_import_device_key(client, seed, pub);
        }

        public int SignApiRequest(uint client, string method, string path, string timestamp, string voiceKey, byte[] body,
            int bodyLen, byte[] sig, byte[] outMessage, out int messageLength)
        {
            messageLength = 0;
            if (bodyLen < 0 || (bodyLen > 0 && (body == null || bodyLen > body.Length))) return Svv.ErrInvalidArg;
            if (Len(sig, 64) is int bad) return bad;
            byte[] m = AsciiZ(method), pa = AsciiZ(path), ts = AsciiZ(timestamp), vk = AsciiZ(voiceKey);
            if (m == null || pa == null || ts == null || vk == null) return Svv.ErrInvalidArg;
            int len = 0;
            fixed (byte* pm = m)
            fixed (byte* pp = pa)
            fixed (byte* pt = ts)
            fixed (byte* pv = vk)
            fixed (byte* pb = body)
            fixed (byte* ps = sig)
            fixed (byte* po = outMessage)
            {
                int r = SvvNativeMethods.sv_sign_api_request(client, pm, pp, pt, pv, bodyLen > 0 ? pb : null, bodyLen, ps,
                    po, outMessage?.Length ?? 0, &len);
                messageLength = len;
                return r;
            }
        }

        public int Sha256(byte[] data, int len, byte[] digest)
        {
            if (len < 0 || (len > 0 && (data == null || len > data.Length))) return Svv.ErrInvalidArg;
            if (Len(digest, 32) is int bad) return bad;
            fixed (byte* pd = data)
            fixed (byte* po = digest)
                return SvvNativeMethods.sv_sha256(len > 0 ? pd : null, len, po);
        }

        public int ReportHostTelemetry(uint client, ref SvvHostTelemetry t) => SvvNativeMethods.sv_report_host_telemetry(client, ref t);
        public int SetReferenceTarget(uint client) => SvvNativeMethods.sv_set_reference_target(client);
        public int GetReferenceStatus(uint client, ref SvvReferenceStatus s) => SvvNativeMethods.sv_get_reference_status(client, ref s);
        public int SetServerClockOffset(uint client, long ms) => SvvNativeMethods.sv_set_server_clock_offset(client, ms);

        private static int? Len(byte[] b, int n) => b == null || b.Length < n ? Svv.ErrInvalidArg : (int?)null;

        /// <summary>NUL-terminated printable ASCII, or null when s is null or has anything else.</summary>
        private static byte[] AsciiZ(string s)
        {
            if (s == null) return null;
            var b = new byte[s.Length + 1];
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c < 0x20 || c > 0x7e) return null;
                b[i] = (byte)c;
            }
            return b;
        }
#else
        private static int No() => throw new DllNotFoundException("svvoice is not built for this platform");
        public int GetAbiVersion() => No();
        public int GetBuildInfo(ref SvvBuildInfo info) => No();
        public int GetStructSizes(ref SvvStructSizes sizes) => No();
        public string ResultName(int result) => "SV_UNKNOWN";
        public long NowNs() => 0;
        public int ShutdownAll() => Svv.Ok;
        public int Create(ref SvvClientConfig cfg, out uint client) { client = 0; return No(); }
        public int Destroy(uint client) => Svv.ErrInvalidHandle;
        public int GenerateVoiceKey(uint client, byte[] pub) => Svv.ErrInvalidHandle;
        public int GenerateDeviceKey(uint client, byte[] pub) => Svv.ErrInvalidHandle;
        public int SignWithDeviceKey(uint client, byte[] msg, int msgLen, byte[] sig) => Svv.ErrInvalidHandle;
        public int ConfigureAudio(uint client, ref SvvAudioConfig cfg) => Svv.ErrInvalidHandle;
        public int EnumerateDevices(uint client, int direction, SvvDeviceInfo[] d, int max, out int count) { count = 0; return Svv.ErrInvalidHandle; }
        public int StartCapture(uint client) => Svv.ErrInvalidHandle;
        public int StopCapture(uint client) => Svv.ErrInvalidHandle;
        public int StartOutput(uint client) => Svv.ErrInvalidHandle;
        public int StopOutput(uint client) => Svv.ErrInvalidHandle;
        public int SetTransmitMode(uint client, int mode, byte ch) => Svv.ErrInvalidHandle;
        public int SetPushToTalk(uint client, int pressed) => Svv.ErrInvalidHandle;
        public int SetSelfMute(uint client, int muted) => Svv.ErrInvalidHandle;
        public int SetDeafened(uint client, int deafened) => Svv.ErrInvalidHandle;
        public int SetOutputVolume(uint client, float gain) => Svv.ErrInvalidHandle;
        public int SetParticipantVolume(uint client, ushort member, float gain) => Svv.ErrInvalidHandle;
        public int SetParticipantLocalMute(uint client, ushort member, int muted) => Svv.ErrInvalidHandle;
        public int SetListenerPose(uint client, ref SvvPose pose) => Svv.ErrInvalidHandle;
        public int SetSpeakerPoses(uint client, SvvSpeakerPose[] poses, int count) => Svv.ErrInvalidHandle;
        public int Connect(uint client, ref SvvConnectParams p, byte[] token, int tokenLen) => Svv.ErrInvalidHandle;
        public int RefreshToken(uint client, byte[] token, int tokenLen, byte[] admit) => Svv.ErrInvalidHandle;
        public int Disconnect(uint client, int reason) => Svv.ErrInvalidHandle;
        public int JoinChannel(uint client, byte index) => Svv.ErrInvalidHandle;
        public int LeaveChannel(uint client, byte index) => Svv.ErrInvalidHandle;
        public int GetChannels(uint client, SvvChannelInfo[] c, int max, out int count) { count = 0; return Svv.ErrInvalidHandle; }
        public int PullSpeaker(uint client, ushort member, float* o, int f, int ch, int sr, long t, SvvPullInfo* i) => Svv.ErrInvalidHandle;
        public int PullMix(uint client, float* o, int f, int ch, int sr, long t, SvvPullInfo* i) => Svv.ErrInvalidHandle;
        public int PushGameReference(uint client, float* x, int f, int ch, int sr, ulong pos, long t) => Svv.ErrInvalidHandle;
        public int SetReferenceDelays(uint client, int v, int g) => Svv.ErrInvalidHandle;
        public int NotifyPlatform(uint client, int kind, int value) => Svv.ErrInvalidHandle;
        public int PollEvents(uint client, SvvEvent[] e, int max) => Svv.ErrInvalidHandle;
        public int GetStats(uint client, ref SvvStats stats) => Svv.ErrInvalidHandle;
        public int GetParticipant(uint client, ushort member, ref SvvParticipant p) => Svv.ErrInvalidHandle;
        public int GetParticipants(uint client, ushort[] m, int max, out int count) { count = 0; return Svv.ErrInvalidHandle; }
        public int GetAbiMinor() => No();
        public string GetGitSha() => "unknown";
        public int ExportDeviceKey(uint client, byte[] seed) => Svv.ErrInvalidHandle;
        public int ImportDeviceKey(uint client, byte[] seed, byte[] pub) => Svv.ErrInvalidHandle;
        public int SignApiRequest(uint client, string method, string path, string timestamp, string voiceKey, byte[] body,
            int bodyLen, byte[] sig, byte[] outMessage, out int messageLength) { messageLength = 0; return Svv.ErrInvalidHandle; }
        public int Sha256(byte[] data, int len, byte[] digest) => Svv.ErrUnsupported;
        public int ReportHostTelemetry(uint client, ref SvvHostTelemetry t) => Svv.ErrInvalidHandle;
        public int SetReferenceTarget(uint client) => Svv.ErrInvalidHandle;
        public int GetReferenceStatus(uint client, ref SvvReferenceStatus s) => Svv.ErrInvalidHandle;
        public int SetServerClockOffset(uint client, long ms) => Svv.ErrInvalidHandle;
#endif
    }
}
