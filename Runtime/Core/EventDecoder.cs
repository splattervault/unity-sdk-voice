using SplatterVault.Voice.Native;

namespace SplatterVault.Voice.Core
{
    internal enum VoiceEventKind
    {
        Unknown = 0,
        ConnectionState,
        Welcome,
        ParticipantJoined,
        ParticipantUpdated,
        ParticipantLeft,
        Speaking,
        SpeakerPaused,
        Notice,
        Closed,
        TokenRefreshNeeded,
        ReconnectNeeded,
        Error,
        Stats,
        Device,
        EventsDropped,
        ChannelsChanged,
    }

    /// <summary>A decoded sv_event. A value type: decoding allocates nothing.</summary>
    internal struct VoiceEvent
    {
        public VoiceEventKind Kind;
        public uint RawType;
        public ushort Member;
        public ushort Flags;
        public int Code;
        public int Value;
        public long TimeNs;
        /// <summary>Participant id as the 64-bit number the 16 hex characters spell (big-endian bytes).</summary>
        public ulong Pid;
        public uint Param;
        public byte Channels;
        public float F0, F1, F2, F3;

        public bool IsSelf => Member == Svv.MemberSelf;
        public bool HasMember => Member != Svv.MemberNone;
        public string PidHex => Hex.ParticipantId(Pid);
    }

    internal static class EventDecoder
    {
        public static unsafe VoiceEvent Decode(ref SvvEvent e)
        {
            var d = new VoiceEvent
            {
                RawType = e.type,
                Kind = KindOf(e.type),
                Member = e.member,
                Flags = e.flags,
                Code = e.code,
                Value = e.value,
                TimeNs = e.time_ns,
                Param = e.param,
                Channels = e.channels,
            };
            fixed (byte* p = e.pid) d.Pid = SvvStrings.ReadPid(p);
            fixed (float* f = e.fvalue)
            {
                d.F0 = f[0];
                d.F1 = f[1];
                d.F2 = f[2];
                d.F3 = f[3];
            }
            return d;
        }

        public static VoiceEventKind KindOf(uint type)
        {
            switch (type)
            {
                case Svv.EventConnectionState: return VoiceEventKind.ConnectionState;
                case Svv.EventWelcome: return VoiceEventKind.Welcome;
                case Svv.EventParticipantJoined: return VoiceEventKind.ParticipantJoined;
                case Svv.EventParticipantUpdated: return VoiceEventKind.ParticipantUpdated;
                case Svv.EventParticipantLeft: return VoiceEventKind.ParticipantLeft;
                case Svv.EventSpeaking: return VoiceEventKind.Speaking;
                case Svv.EventSpeakerPaused: return VoiceEventKind.SpeakerPaused;
                case Svv.EventNotice: return VoiceEventKind.Notice;
                case Svv.EventClosed: return VoiceEventKind.Closed;
                case Svv.EventTokenRefreshNeeded: return VoiceEventKind.TokenRefreshNeeded;
                case Svv.EventReconnectNeeded: return VoiceEventKind.ReconnectNeeded;
                case Svv.EventError: return VoiceEventKind.Error;
                case Svv.EventStats: return VoiceEventKind.Stats;
                case Svv.EventDevice: return VoiceEventKind.Device;
                case Svv.EventEventsDropped: return VoiceEventKind.EventsDropped;
                case Svv.EventChannelsChanged: return VoiceEventKind.ChannelsChanged;
                default: return VoiceEventKind.Unknown; // additive: newer libraries may add types
            }
        }

        /// <summary>sv_event's connection-state code → public state. wasConnected picks Reconnecting over Connecting.</summary>
        public static SvVoiceState MapConnectionState(int conn, bool wasConnected)
        {
            switch (conn)
            {
                case Svv.ConnConnecting:
                case Svv.ConnJoining: return wasConnected ? SvVoiceState.Reconnecting : SvVoiceState.Connecting;
                case Svv.ConnConnected: return SvVoiceState.Connected;
                case Svv.ConnReconnecting:
                case Svv.ConnFailed: return SvVoiceState.Reconnecting;
                default: return SvVoiceState.Disconnected; // DISCONNECTED, CLOSED (the close reason decides what next)
            }
        }
    }
}
