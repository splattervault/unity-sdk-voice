namespace SplatterVault.Voice
{
    /// <summary>Connection state of the voice client.</summary>
    public enum SvVoiceState
    {
        /// <summary>Not connected. Join a channel (or call ConnectAsync) to connect.</summary>
        Disconnected = 0,
        /// <summary>Fetching a join token from the API and handshaking with the relay.</summary>
        Connecting = 1,
        /// <summary>Admitted by the relay. Audio flows on joined channels.</summary>
        Connected = 2,
        /// <summary>Lost the relay or the token; reconnecting automatically.</summary>
        Reconnecting = 3,
        /// <summary>Stopped after an error that needs action (see SvVoice.LastError).</summary>
        Failed = 4,
    }

    /// <summary>How the local microphone is sent. Push-to-talk is the default everywhere.</summary>
    public enum SvTransmitMode
    {
        PushToTalk = 0,
        OpenMic = 1,
        /// <summary>Never send. Also what TransmitMode reads when listen-only (no permission, speak=false, under 13).</summary>
        Off = 2,
    }

    /// <summary>Where received voice is played.</summary>
    public enum SvOutputMode
    {
        /// <summary>Default: our own low-latency output stream and spatializer, outside Unity's mixer.</summary>
        Native = 0,
        /// <summary>Opt-in: one AudioSource per speaker (SvVoiceSpeaker), so the project's spatializer and mixer apply.</summary>
        UnityMixer = 1,
    }

    /// <summary>A channel kind. Room names are chosen by the API, never by the game.</summary>
    public enum SvVoiceScope
    {
        Proximity = 0,
        Session = 1,
        Team = 2,
        Party = 3,
        TryOut = 4,
        /// <summary>The one flat channel of a lobby grant (voice in your own home lobby, not tied to a SplatterVault
        /// game session). Package-side only: on the wire the relay token carries it as a party-scope channel, and the
        /// package takes the scope from the API's token response ("lobby").</summary>
        Lobby = 5,
    }

    /// <summary>Microphone permission outcome.</summary>
    public enum SvMicPermission
    {
        NotDetermined = 0,
        Granted = 1,
        /// <summary>Denied this time; asking again may show the system dialog.</summary>
        Denied = 2,
        /// <summary>Denied and the system will not show the dialog again. Send the player to system settings.</summary>
        DeniedPermanently = 3,
        /// <summary>This platform has no runtime microphone permission (Windows; privacy blocks surface as mic_permission_denied).</summary>
        NotRequired = 4,
    }

    /// <summary>Report reasons. Sent to the API as snake_case strings.</summary>
    public enum SvReportReason
    {
        Harassment = 0,
        HateSpeech = 1,
        SexualContent = 2,
        Threats = 3,
        SelfHarm = 4,
        Spam = 5,
        Cheating = 6,
        Underage = 7,
        Other = 8,
        /// <summary>Pretending to be someone else (another player, staff).</summary>
        Impersonation = 9,
    }

    /// <summary>What a moderation notice did.</summary>
    public enum SvModerationKind
    {
        Muted = 0,
        Unmuted = 1,
        Kicked = 2,
        TeamChanged = 3,
        SpeakDenied = 4,
        Revoked = 5,
    }

    /// <summary>Where the echo canceller gets the game's own audio from.</summary>
    public enum SvEchoReference
    {
        /// <summary>Use the native mixer effect (audioplugin_svvoice) when it is feeding the canceller; otherwise the
        /// AudioListener tap. On Windows with a 1.3 plug-in, the output device's loopback is used instead whenever it carries
        /// what Unity and voice play (SvVoiceOptions.UseLoopbackEchoReference); the effect or the tap keeps feeding so the
        /// canceller falls back to it at once when the loopback can't be used.</summary>
        Auto = 0,
        /// <summary>The native mixer effect: add "SvVoice Echo Reference" at the end of your root (Master) mixer group's
        /// effects. If it isn't feeding the canceller (not on the mixer, plug-in not loaded, game audio bypassing the
        /// mixer), voice warns once and falls back to the AudioListener tap rather than cancelling nothing.</summary>
        MixerEffect = 1,
        /// <summary>Only the AudioListener tap (managed code on the audio thread; can stall on garbage collection).</summary>
        ListenerTap = 2,
        /// <summary>No game-audio reference (headphones-only games). Voice we play ourselves is still cancelled.</summary>
        Off = 3,
    }

    /// <summary>Where the echo canceller's game-audio reference comes from right now (SvVoiceStats.GameReference).</summary>
    public enum SvGameReferenceState
    {
        /// <summary>No game-audio reference: EchoReference is Off, voice isn't connected, or the source isn't chosen yet.</summary>
        None = 0,
        /// <summary>The native mixer effect ("SvVoice Echo Reference") feeds the canceller.</summary>
        MixerEffect = 1,
        /// <summary>The AudioListener tap (SvVoiceListenerTap) feeds the canceller.</summary>
        ListenerTap = 2,
        /// <summary>Unity's output sample rate isn't supported by the reference path (a 1.0/1.1 plug-in needs 48000 Hz;
        /// from 1.2, 16000-192000 Hz), so game audio played from speakers is not cancelled. Raised once as
        /// echo_reference_unavailable.</summary>
        UnsupportedSampleRate = 3,
        /// <summary>Windows, 1.3 plug-in: the loopback of the output device (everything it plays: game, voice, other
        /// apps) is the canceller's reference right now. Native picks it per 10 ms block while it taps the default output
        /// device Unity plays to, voice plays there too and sound is playing; otherwise the mixer effect or the listener tap,
        /// which keep feeding all along, are used.</summary>
        Loopback = 4,
    }

    /// <summary>State of the microphone or voice-output stream in an SvAudioDeviceEvent.</summary>
    public enum SvAudioDeviceState
    {
        Stopped = 0,
        Started = 1,
        /// <summary>The stream could not be opened (a start failed, or reopening gave up), or the system refused the
        /// microphone. Exactly one SvVoice.Error says why. Regaining focus tries again (and, while voice still wants the
        /// stream, so do resuming the app and an audio route change).</summary>
        Failed = 2,
        /// <summary>Lost (unplugged, the default device changed, the platform stopped calling back); reopening by itself.
        /// With Reason RouteChanged it only reports an audio route change: nothing was closed.</summary>
        Reopening = 3,
    }

    /// <summary>Why a stream changed state (1.3 plug-ins; older ones always report None). Values 0-5 are the native
    /// SV_DEVICE_REASON_* values.</summary>
    public enum SvAudioDeviceReason
    {
        /// <summary>Started or stopped by voice itself (connect, join, leave, device choice), or no reason given. A Started
        /// with None is the outcome of a start.</summary>
        None = 0,
        /// <summary>The platform stopped calling back for 500 ms: treated as a disconnect.</summary>
        Watchdog = 1,
        /// <summary>Closed because the app paused or the headset came off (the microphone is released), or reopened
        /// when both cleared. A Started with Paused is also the outcome of a start made while paused.</summary>
        Paused = 2,
        /// <summary>Reopened after a disconnect or a route change.</summary>
        Reopened = 3,
        /// <summary>Windows: the system default device changed (SteamVR, Link or the player switched it) and voice
        /// followed it. A device chosen by id never follows.</summary>
        DefaultDeviceChanged = 4,
        /// <summary>The audio route changed (speaker, wired headset, Bluetooth, USB, Link): SvAudioDeviceEvent.Route.</summary>
        RouteChanged = 5,
        /// <summary>The platform reported an error; SvAudioDeviceEvent.PlatformCode has its result code (package value:
        /// native carries the platform's code in place of a reason).</summary>
        PlatformError = 100,
    }

    /// <summary>An audio route (SvAudioDeviceEvent.Route); the native SV_ROUTE_* values.</summary>
    public enum SvAudioRoute
    {
        Speaker = 0,
        WiredHeadset = 1,
        Bluetooth = 2,
        Usb = 3,
        /// <summary>Quest Link / Air Link / SteamVR.</summary>
        Link = 4,
    }

    /// <summary>Platform audio-device state (SvVoiceStats.DeviceFlags; 1.3 plug-ins, None with older ones).</summary>
    [System.Flags]
    public enum SvAudioDeviceFlags
    {
        None = 0,
        /// <summary>Our voice output stream is open and running (native output mode).</summary>
        OutputOpen = 1 << 0,
        /// <summary>The microphone stream is open and running.</summary>
        InputOpen = 1 << 1,
        /// <summary>MMAP / no-mixer path (telemetry only).</summary>
        OutputMmap = 1 << 2,
        InputMmap = 1 << 3,
        /// <summary>The platform granted the low-latency path.</summary>
        OutputLowLatency = 1 << 4,
        InputLowLatency = 1 << 5,
        /// <summary>Presentation times come from the hardware clock.</summary>
        OutputHardwareTimestamps = 1 << 6,
        /// <summary>Capture times come from the hardware clock (CaptureLatencyMs is then information only).</summary>
        InputHardwareTimestamps = 1 << 7,
        /// <summary>Streams closed: the app is paused.</summary>
        AppPaused = 1 << 8,
        /// <summary>Streams closed: the headset is off (SvVoice.SetHeadsetWorn).</summary>
        HeadsetRemoved = 1 << 9,
        /// <summary>A stream was lost and is being reopened.</summary>
        Reopening = 1 << 10,
        /// <summary>A wanted stream failed (SvAudioDeviceState.Failed) and waits for a retry.</summary>
        Failed = 1 << 11,
        /// <summary>Windows: the loopback echo reference of the output device is open (SvVoiceStats.GameReference says
        /// whether it is in use).</summary>
        LoopbackReferenceOpen = 1 << 12,
        /// <summary>The voice output start was accepted and its outcome (Started or Failed) hasn't arrived yet: opening, or
        /// waiting for the app to resume.</summary>
        OutputStarting = 1 << 13,
        /// <summary>The same for the microphone.</summary>
        InputStarting = 1 << 14,
        /// <summary>Android: the microphone refused the Unprocessed input preset and runs with VoiceRecognition (higher
        /// input latency on Quest). Logged once as a warning.</summary>
        InputPresetFallback = 1 << 15,
    }

    public enum SvVoiceLogLevel
    {
        Debug = 0,
        Info = 1,
        Warning = 2,
        Error = 3,
    }
}
