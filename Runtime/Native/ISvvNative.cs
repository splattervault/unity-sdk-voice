namespace SplatterVault.Voice.Native
{
    /// <summary>
    /// One-to-one seam over svvoice.h so the managed logic can run against a fake in EditMode tests.
    /// Signatures mirror the C functions; client handles are the header's opaque uint32 (index + generation).
    /// Implementations must never throw for a bad handle: they return Svv.ErrInvalidHandle.
    /// </summary>
    internal unsafe interface ISvvNative
    {
        // Library level ([any] unless noted)
        int GetAbiVersion();
        int GetBuildInfo(ref SvvBuildInfo info);
        int GetStructSizes(ref SvvStructSizes sizes);
        string ResultName(int result);
        long NowNs();
        /// <summary>[main] Destroys every client and joins all native threads. Idempotent.</summary>
        int ShutdownAll();

        // Client lifecycle and keys [main]
        int Create(ref SvvClientConfig cfg, out uint client);
        int Destroy(uint client);
        int GenerateVoiceKey(uint client, byte[] outPublicKey32);
        int GenerateDeviceKey(uint client, byte[] outPublicKey32);
        int SignWithDeviceKey(uint client, byte[] msg, int msgLen, byte[] outSignature64);

        // Audio [main]
        int ConfigureAudio(uint client, ref SvvAudioConfig cfg);
        int EnumerateDevices(uint client, int direction, SvvDeviceInfo[] outDevices, int max, out int count);
        int StartCapture(uint client);
        int StopCapture(uint client);
        int StartOutput(uint client);
        int StopOutput(uint client);

        // Transmit
        int SetTransmitMode(uint client, int mode, byte channelIndex);
        /// <summary>[any]</summary>
        int SetPushToTalk(uint client, int pressed);
        int SetSelfMute(uint client, int muted);
        int SetDeafened(uint client, int deafened);

        // Output and poses
        /// <summary>[any]</summary>
        int SetOutputVolume(uint client, float gain);
        int SetParticipantVolume(uint client, ushort member, float gain);
        int SetParticipantLocalMute(uint client, ushort member, int muted);
        int SetListenerPose(uint client, ref SvvPose pose);
        int SetSpeakerPoses(uint client, SvvSpeakerPose[] poses, int count);

        // Connection and channels [main]
        int Connect(uint client, ref SvvConnectParams p, byte[] token, int tokenLen);
        int RefreshToken(uint client, byte[] token, int tokenLen, byte[] admit28OrNull);
        int Disconnect(uint client, int reason);
        int JoinChannel(uint client, byte channelIndex);
        int LeaveChannel(uint client, byte channelIndex);
        int GetChannels(uint client, SvvChannelInfo[] outChannels, int max, out int count);

        // [audio] Unity audio thread
        int PullSpeaker(uint client, ushort member, float* output, int frames, int channels, int sampleRate,
            long estPresentTimeNs, SvvPullInfo* info);
        int PullMix(uint client, float* output, int frames, int channels, int sampleRate, long estPresentTimeNs,
            SvvPullInfo* info);
        int PushGameReference(uint client, float* input, int frames, int channels, int sampleRate, ulong dspSamplePos,
            long estPresentTimeNs);
        /// <summary>[any]</summary>
        int SetReferenceDelays(uint client, int voiceRefDelayUs, int gameRefDelayUs);

        // Platform, events, stats [main]
        int NotifyPlatform(uint client, int kind, int value);
        /// <summary>Returns the number of events written, or a negative sv_result.</summary>
        int PollEvents(uint client, SvvEvent[] outEvents, int max);
        int GetStats(uint client, ref SvvStats stats);
        int GetParticipant(uint client, ushort member, ref SvvParticipant participant);
        int GetParticipants(uint client, ushort[] outMembers, int max, out int count);

        // Minor 1 (svvoice.h "Minor 1 additions"). Only call when NativeBuild.AbiMinor >= 1: on a minor-0 binary
        // the real library throws EntryPointNotFoundException (NativeHost probes GetAbiMinor inside a catch).
        /// <summary>[any] SV_VOICE_ABI_MINOR of the loaded binary.</summary>
        int GetAbiMinor();
        /// <summary>[any] The git sha CI stamped into the binary ("unknown" if not stamped).</summary>
        string GetGitSha();
        int ExportDeviceKey(uint client, byte[] outSeed32);
        int ImportDeviceKey(uint client, byte[] seed32, byte[] outPublicKey32);
        /// <summary>Builds the API's canonical request message and signs it with the device key. outMessage (may be
        /// null) receives the exact signed bytes; messageLength their length.</summary>
        int SignApiRequest(uint client, string method, string path, string timestamp, string voiceKey, byte[] body,
            int bodyLen, byte[] outSignature64, byte[] outMessage, out int messageLength);
        /// <summary>[any]</summary>
        int Sha256(byte[] data, int len, byte[] outDigest32);
        int ReportHostTelemetry(uint client, ref SvvHostTelemetry telemetry);
        /// <summary>Makes client the process-wide target of the audioplugin_svvoice mixer effect (0 clears).</summary>
        int SetReferenceTarget(uint client);
        int GetReferenceStatus(uint client, ref SvvReferenceStatus status);

        // Minor 2. Only call when NativeBuild.AbiMinor >= 2.
        /// <summary>Server Unix time minus device Unix time (ms): native judges token expiry on server time.</summary>
        int SetServerClockOffset(uint client, long serverMinusLocalMs);
    }
}
