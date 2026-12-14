namespace SplatterVault.Voice
{
    /// <summary>
    /// A snapshot of voice quality and pipeline health (refreshed about twice a second while connected).
    /// A struct copy: safe to read from any thread.
    /// </summary>
    public struct SvVoiceStats
    {
        public SvVoiceState State;
        public SvOutputMode OutputMode;

        /// <summary>Mouth-to-ear in ms. Measured end to end on the native path when MouthToEarMeasured, else an estimate.</summary>
        public float MouthToEarMs;
        public bool MouthToEarMeasured;
        /// <summary>Smoothed round trip to the relay, ms.</summary>
        public float RttMs;
        /// <summary>Packet loss over the last 5 s, percent.</summary>
        public float LossPercent;
        public float LatePercent;
        /// <summary>Mean jitter-buffer delay across speakers, ms.</summary>
        public float JitterDelayMs;
        public float JitterDelayP50Ms;
        public float JitterDelayP95Ms;
        /// <summary>Age of the newest captured frame at the microphone callback, ms (live with a 1.3 plug-in). Already part
        /// of CaptureToWireMs when the capture times are hardware times (DeviceFlags.InputHardwareTimestamps).</summary>
        public float CaptureLatencyMs;
        public float CaptureToWireMs;
        public float OutputLatencyMs;

        public int ActiveSpeakers;
        public bool Transmitting;
        /// <summary>The microphone stream is wanted: started, starting, paused, or failed and waiting for a retry (1.3
        /// plug-ins; DeviceFlags says what the device is doing).</summary>
        public bool CaptureRunning;
        /// <summary>The same for voice output.</summary>
        public bool OutputRunning;

        public uint PacketsLost;
        public uint PacketsLate;
        public uint ConcealedFrames;
        public uint FecRecoveredFrames;
        public int EncoderBitrateBps;
        public bool EncoderFec;

        /// <summary>Echo canceller delay estimate, ms (-1 if unavailable).</summary>
        public float AecDelayMs;
        /// <summary>Echo return loss enhancement, dB (-1 if unavailable).</summary>
        public float ErleDb;
        public uint AecResets;
        public uint ReferenceGapSamples;
        public uint ReferenceOverrunSamples;
        public uint CaptureOverruns;
        public uint OutputUnderruns;
        public uint Reconnects;
        /// <summary>Unity-mixer mode: pulls refused because two AudioSources pulled one speaker (or the mix) at once.
        /// Bind one SvVoiceSpeaker per participant.</summary>
        public uint PullConflicts;
        /// <summary>Where the echo canceller's game-audio reference comes from (loopback, mixer effect, listener tap,
        /// none, or an unsupported output rate).</summary>
        public SvGameReferenceState GameReference;

        // Platform audio devices (1.3 plug-ins; 0 with older ones and in the Editor's virtual device)
        /// <summary>Underruns of our voice output stream reported by the platform (AAudio / WASAPI).</summary>
        public uint DeviceOutputXruns;
        /// <summary>Overruns of the microphone stream reported by the platform.</summary>
        public uint DeviceInputXruns;
        /// <summary>Streams reopened after a disconnect, the watchdog, a resume or a route change.</summary>
        public uint DeviceReopens;
        /// <summary>Current run of exact-zero microphone samples, ms. A real microphone always has a noise floor: a long
        /// run means the system is feeding silence (muted, or taken by another app).</summary>
        public uint InputDigitalSilenceMs;
        /// <summary>Output callback size in frames (AAudio framesPerBurst), 0 when not open.</summary>
        public int OutputBurstFrames;
        /// <summary>Output buffer size in frames (grows after underruns), 0 when not open.</summary>
        public int OutputBufferFrames;
        /// <summary>Microphone callback size in frames, 0 when not open.</summary>
        public int InputBurstFrames;
        public SvAudioDeviceFlags DeviceFlags;

        // Unity side (design §6.3 platform telemetry)
        public int UnityOutputSampleRate;
        public int UnityDspBufferSize;
        public int UnityDspBufferCount;
        /// <summary>Largest gap between two audio-thread callbacks of the listener tap or a speaker, ms (GC stalls show here).</summary>
        public float AudioThreadMaxGapMs;
        public bool WifiLockHeld;
    }
}
