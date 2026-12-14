using System;

namespace SplatterVault.Voice
{
    /// <summary>
    /// Stable error codes. Games switch on these strings; they never change meaning once released.
    /// </summary>
    public static class SvVoiceErrorCodes
    {
        // From voice-design §7.2
        public const string VoiceDisabled = "voice_disabled";
        public const string MicPermissionDenied = "mic_permission_denied";
        public const string MicSilencedBySystem = "mic_silenced_by_system";
        public const string VoiceKeyRevoked = "voice_key_revoked";
        /// <summary>No voice relay can take this player right now (HTTP 503, or the relay closed with CAPACITY). Not fatal:
        /// try again in a few seconds. SvVoiceError.Reason may say why ("lobby_limit", "no_room_set_relay").</summary>
        public const string CapacityReached = "capacity_reached";
        public const string AgePolicy = "age_policy";
        public const string TeamNotAssigned = "team_not_assigned";
        public const string RateLimited = "rate_limited";
        public const string PackageTooOld = "package_too_old";
        public const string NativeLoadFailed = "native_load_failed";

        // Package additions
        public const string InvalidGrant = "invalid_grant";
        public const string GrantExpired = "grant_expired";
        public const string NotConnected = "not_connected";
        public const string ChannelNotGranted = "channel_not_granted";
        public const string Kicked = "kicked";
        public const string PaymentRequired = "voice_payment_required";
        public const string NetworkError = "network_error";
        public const string Timeout = "timeout";
        public const string RelayUnreachable = "relay_unreachable";
        public const string TokenRejected = "token_rejected";
        public const string SessionEnded = "session_ended";
        /// <summary>The lobby a lobby grant was for was closed (by the studio, or for idleness). The grant is dead: ask
        /// your backend for a new lobby grant (with a new SvVoice.NewDeviceKey()). The lobby counterpart of session_ended.</summary>
        public const string LobbyClosed = "lobby_closed";
        /// <summary>Lobby grant: this player's seat in the lobby's voice was given away while they were gone, and the lobby
        /// is at its participant limit (the API's 503 voice_lobby_full). Not fatal and the grant stays valid: try again in a
        /// few seconds or when someone leaves (ConnectAsync / JoinAsync throw it; a reconnect retries it at most every 5 s
        /// and, after 8 tries, gives up with State Failed and this code).</summary>
        public const string LobbyFull = "lobby_full";
        public const string ConnectionReplaced = "connection_replaced";
        public const string OpenMicNotAllowed = "open_mic_not_allowed";
        public const string AudioDeviceError = "audio_device_error";
        /// <summary>The echo canceller can't use the game's audio at Unity's output rate (a 1.0/1.1 plug-in needs 48000 Hz).
        /// Voice keeps working; game sound from speakers may reach other players.</summary>
        public const string EchoReferenceUnavailable = "echo_reference_unavailable";
        public const string NotFound = "not_found";
        public const string Forbidden = "forbidden";
        public const string BadRequest = "bad_request";
        public const string ServerError = "server_error";
        public const string Cancelled = "cancelled";
        public const string Internal = "internal";
    }

    /// <summary>An error raised through SvVoice.Error or thrown as SvVoiceException.</summary>
    public sealed class SvVoiceError
    {
        public SvVoiceError(string code, string message, bool isFatal = false, int httpStatus = 0, int nativeCode = 0,
            string reason = null)
        {
            Code = code ?? SvVoiceErrorCodes.Internal;
            Message = message ?? Code;
            IsFatal = isFatal;
            HttpStatus = httpStatus;
            NativeCode = nativeCode;
            Reason = string.IsNullOrEmpty(reason) ? null : reason;
            TimeUtc = DateTime.UtcNow;
        }

        /// <summary>Stable machine-readable code (see SvVoiceErrorCodes).</summary>
        public string Code { get; }
        /// <summary>Human-readable detail for logs. Never contains voice keys or tokens.</summary>
        public string Message { get; }
        /// <summary>True when voice stopped (State is Failed) rather than recovering by itself.</summary>
        public bool IsFatal { get; }
        /// <summary>HTTP status when the error came from the API, else 0.</summary>
        public int HttpStatus { get; }
        /// <summary>Native result code when the error came from the plugin, else 0.</summary>
        public int NativeCode { get; }
        /// <summary>The API's machine-readable detail when it gave one, else null. capacity_reached for a lobby:
        /// "lobby_limit" (every relay that can host lobbies is at its lobby limit) or "no_room_set_relay" (no relay that
        /// can host lobbies is available).</summary>
        public string Reason { get; }
        public DateTime TimeUtc { get; }

        public override string ToString()
        {
            return HttpStatus != 0 ? $"{Code} (HTTP {HttpStatus}): {Message}"
                : NativeCode != 0 ? $"{Code} (native {NativeCode}): {Message}"
                : $"{Code}: {Message}";
        }
    }

    /// <summary>Thrown by SvVoice's async calls. Error carries the stable code.</summary>
    public sealed class SvVoiceException : Exception
    {
        public SvVoiceException(SvVoiceError error) : base(error?.ToString())
        {
            Error = error ?? new SvVoiceError(SvVoiceErrorCodes.Internal, "unknown");
        }

        public SvVoiceException(string code, string message) : this(new SvVoiceError(code, message)) { }

        public SvVoiceError Error { get; }
        public string Code => Error.Code;
    }

    /// <summary>Thrown when the package is used in a way the platform or build does not allow.</summary>
    public sealed class SvConfigurationException : Exception
    {
        public SvConfigurationException(string message) : base(message) { }
    }
}
