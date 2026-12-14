using System;

namespace SplatterVault.Voice
{
    /// <summary>Options for SvVoice.ConnectAsync. Defaults are the safe ones (push-to-talk, native output).</summary>
    public sealed class SvVoiceOptions
    {
        /// <summary>Production API. Never taken from a grant (voice-design §3.2).</summary>
        public const string DefaultApiBaseUrl = "https://splattervault.com/rest";

        /// <summary>SplatterVault API base URL, including the /rest prefix. Must be https outside the Editor.</summary>
        public string ApiBaseUrl = DefaultApiBaseUrl;

        /// <summary>Mirror AudioListener.volume and AudioListener.pause into voice output each frame (native path).</summary>
        public bool FollowAudioListener = true;

        /// <summary>Where the echo canceller gets the game's audio from.</summary>
        public SvEchoReference EchoReference = SvEchoReference.Auto;

        /// <summary>Windows, 1.3 plug-in, EchoReference Auto or MixerEffect: while the microphone runs, the echo canceller
        /// hears the output device's loopback (everything it plays: game, voice, other apps) whenever it taps the default
        /// output device Unity plays to and voice plays there too. The mixer effect or the AudioListener tap keeps feeding
        /// all along and is used whenever the loopback isn't. Set false to use only those. ListenerTap and Off never use
        /// the loopback.</summary>
        public bool UseLoopbackEchoReference = true;

        /// <summary>Ask for the Android microphone permission when the first speak-enabled channel is joined.
        /// Turn off to call SvVoice.RequestMicPermissionAsync yourself after your own explanation screen.</summary>
        public bool RequestMicPermissionOnJoin = true;

        /// <summary>Hold Android's low-latency Wi-Fi lock while connected (needs WAKE_LOCK, declared by the package).</summary>
        public bool UseLowLatencyWifiLock = true;

        /// <summary>HTTP timeout for API calls, in seconds.</summary>
        public int RequestTimeoutSeconds = 15;

        /// <summary>Optional log sink. Default: UnityEngine.Debug, warnings and errors only.</summary>
        public Action<SvVoiceLogLevel, string> Log;

        /// <summary>Lowest level passed to the log sink.</summary>
        public SvVoiceLogLevel LogLevel = SvVoiceLogLevel.Warning;

        internal SvVoiceOptions Clone() => (SvVoiceOptions)MemberwiseClone();
    }

    /// <summary>One person on the relay's roster: everyone who can hear you is listed.</summary>
    public sealed class SvVoiceParticipant
    {
        internal SvVoiceParticipant(ushort member, string id, string displayName, string gameRef, bool isSelf)
        {
            Member = member;
            Id = id;
            DisplayName = displayName;
            GameRef = gameRef;
            IsSelf = isSelf;
            Volume = 1f;
        }

        /// <summary>Per-studio participant id (16 hex characters). Stable within one studio, unlinkable across studios.</summary>
        public string Id { get; }
        /// <summary>Display name signed into the participant's join token (≤ 32 characters).</summary>
        public string DisplayName { get; internal set; }
        /// <summary>Optional game reference (for example your netcode player id), signed into the token.</summary>
        public string GameRef { get; internal set; }
        public bool IsSelf { get; }
        public bool IsSpeaking { get; internal set; }
        public bool IsObserver { get; internal set; }
        public bool CanSpeak { get; internal set; }
        public bool IsSelfMuted { get; internal set; }
        public bool IsServerMuted { get; internal set; }
        public bool IsDeafened { get; internal set; }
        /// <summary>True when the game has told SvVoice which players are in the game and this GameRef is not one of them.</summary>
        public bool NotInGame { get; internal set; }
        /// <summary>Muted locally by this player (SvVoice.SetLocalMute).</summary>
        public bool LocallyMuted { get; internal set; }
        /// <summary>Blocked by this player (SvVoice.SetBlockedAsync).</summary>
        public bool Blocked { get; internal set; }
        /// <summary>Per-player volume, 0..1 (SvVoice.SetVolume).</summary>
        public float Volume { get; internal set; }
        /// <summary>Bit i set: shares this player's token channel index i.</summary>
        public int ChannelMask { get; internal set; }

        /// <summary>Session-wide relay member index; internal routing only.</summary>
        internal ushort Member { get; }

        public override string ToString() => $"{DisplayName} ({Id})";
    }

    /// <summary>A channel this player was granted.</summary>
    public sealed class SvVoiceChannel
    {
        internal SvVoiceChannel(int index, SvVoiceScope scope, string room, bool canSpeak, bool canListen)
        {
            Index = index;
            Scope = scope;
            Room = room;
            CanSpeak = canSpeak;
            CanListen = canListen;
        }

        public int Index { get; }
        public SvVoiceScope Scope { get; }
        /// <summary>API-chosen room name, for diagnostics only.</summary>
        public string Room { get; }
        /// <summary>False when listen-only (under 13, observer, or speak not granted).</summary>
        public bool CanSpeak { get; internal set; }
        public bool CanListen { get; internal set; }
        public bool IsJoined { get; internal set; }
        /// <summary>True while a server, backend or staff mute applies to you on this channel.</summary>
        public bool IsServerMuted { get; internal set; }

        public override string ToString() => $"{Scope}#{Index}{(CanSpeak ? "" : " (listen-only)")}{(IsJoined ? " joined" : "")}";
    }

    /// <summary>The policy the API returned with the join token.</summary>
    public sealed class SvVoicePolicy
    {
        internal SvVoicePolicy() { }
        public SvTransmitMode TransmitDefault { get; internal set; } = SvTransmitMode.PushToTalk;
        public bool OpenMicAllowed { get; internal set; }
        /// <summary>"CH" (under 13), "TN" (13–17) or "AD" (18+). A missing or unknown value is treated as "CH"
        /// (listen-only): the age check fails closed.</summary>
        public string AgeCategory { get; internal set; } = "CH";
        public float AudibleDistance { get; internal set; } = 25f;
        public float Rolloff { get; internal set; } = 1f;
        public int IdleDisconnectSeconds { get; internal set; } = 60;
        public bool IsChild => AgeCategory == "CH";
    }

    /// <summary>Server, backend or staff action that affected this player.</summary>
    public sealed class SvModerationNotice
    {
        internal SvModerationNotice(SvModerationKind kind, int channelMask, int seconds, string detail)
        {
            Kind = kind;
            ChannelMask = channelMask;
            Seconds = seconds;
            Detail = detail;
            TimeUtc = DateTime.UtcNow;
        }

        public SvModerationKind Kind { get; }
        /// <summary>Channels affected (bit i = token channel index i), when relevant.</summary>
        public int ChannelMask { get; }
        /// <summary>Duration or countdown in seconds, when relevant; else 0.</summary>
        public int Seconds { get; }
        public string Detail { get; }
        public DateTime TimeUtc { get; }
        public override string ToString() => $"{Kind} mask={ChannelMask} s={Seconds} {Detail}";
    }

    /// <summary>Someone who spoke recently, for report pickers (kept 10 minutes).</summary>
    public sealed class SvRecentSpeaker
    {
        internal SvRecentSpeaker(string participantId, string displayName, string gameRef, DateTime lastSpokeUtc)
        {
            ParticipantId = participantId;
            DisplayName = displayName;
            GameRef = gameRef;
            LastSpokeUtc = lastSpokeUtc;
        }

        public string ParticipantId { get; }
        public string DisplayName { get; }
        public string GameRef { get; }
        public DateTime LastSpokeUtc { get; internal set; }
    }

    /// <summary>An audio input device (SvVoice.InputDevices).</summary>
    public sealed class SvAudioDevice
    {
        internal SvAudioDevice(string id, string name, bool isDefault)
        {
            Id = id;
            Name = name;
            IsDefault = isDefault;
        }

        /// <summary>Platform id; empty string means "follow the system default".</summary>
        public string Id { get; }
        public string Name { get; }
        public bool IsDefault { get; }
        public override string ToString() => IsDefault ? Name + " (default)" : Name;

        public static readonly SvAudioDevice SystemDefault = new SvAudioDevice("", "System default", true);
    }

    /// <summary>The microphone or the voice output stream changed state (SvVoice.AudioDeviceChanged).</summary>
    public sealed class SvAudioDeviceEvent
    {
        internal SvAudioDeviceEvent(bool isInput, SvAudioDeviceState state, SvAudioDeviceReason reason, int platformCode,
            SvAudioRoute? route = null)
        {
            IsInput = isInput;
            State = state;
            Reason = reason;
            PlatformCode = platformCode;
            Route = route;
            TimeUtc = DateTime.UtcNow;
        }

        /// <summary>True for the microphone, false for voice output.</summary>
        public bool IsInput { get; }
        public SvAudioDeviceState State { get; }
        public SvAudioDeviceReason Reason { get; }
        /// <summary>When Reason is PlatformError: the platform's result (negative Oboe/AAudio result, or a Windows
        /// HRESULT such as 0x88890004 as a negative int), else 0.</summary>
        public int PlatformCode { get; }
        /// <summary>When Reason is RouteChanged: the new audio route, else null.</summary>
        public SvAudioRoute? Route { get; }
        public DateTime TimeUtc { get; }

        public override string ToString() =>
            (IsInput ? "microphone " : "output ") + State + (Reason != SvAudioDeviceReason.None ? " (" + Reason + ")" : "") +
            (Route.HasValue ? " " + Route.Value : "") + (PlatformCode != 0 ? " 0x" + PlatformCode.ToString("x8") : "");
    }

    /// <summary>Returned by SvVoice.ReportAsync.</summary>
    public sealed class SvReportReceipt
    {
        internal SvReportReceipt(string reportId, string status)
        {
            ReportId = reportId;
            Status = status;
        }

        /// <summary>Empty today: the API doesn't reveal report ids to the reporter.</summary>
        public string ReportId { get; }
        /// <summary>"received" when the API stored the report.</summary>
        public string Status { get; }
    }
}
