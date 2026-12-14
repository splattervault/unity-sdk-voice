using SplatterVault.Voice.Native;

namespace SplatterVault.Voice.Core
{
    /// <summary>Maps sv_result codes, CLOSE reasons and error details to the package's stable error codes.</summary>
    internal static class NativeErrors
    {
        public static string CodeFor(int result)
        {
            switch (result)
            {
                case Svv.Ok: return null;
                case Svv.ErrUnsupported:
                case Svv.ErrCryptoUnavailable:
                case Svv.ErrCodecUnavailable:
                case Svv.ErrAbiMismatch: return SvVoiceErrorCodes.NativeLoadFailed;
                case Svv.ErrDevice: return SvVoiceErrorCodes.AudioDeviceError;
                case Svv.ErrNetwork: return SvVoiceErrorCodes.NetworkError;
                case Svv.ErrTokenInvalid: return SvVoiceErrorCodes.TokenRejected;
                case Svv.ErrNotConnected: return SvVoiceErrorCodes.NotConnected;
                case Svv.ErrNotPermitted: return SvVoiceErrorCodes.ChannelNotGranted;
                case Svv.ErrMicPermissionDenied: return SvVoiceErrorCodes.MicPermissionDenied;
                case Svv.ErrNotFound: return SvVoiceErrorCodes.NotFound;
                case Svv.ErrQueueFull: return SvVoiceErrorCodes.RateLimited;
                default: return SvVoiceErrorCodes.Internal;
            }
        }

        public static SvVoiceError ToError(int result, string what, ISvvNative native)
        {
            string name;
            try { name = native?.ResultName(result) ?? result.ToString(); }
            catch { name = result.ToString(); }
            string code = CodeFor(result) ?? SvVoiceErrorCodes.Internal;
            string hint = result == Svv.ErrCryptoUnavailable ? " (test build without libsodium)" : "";
            return new SvVoiceError(code, what + ": " + name + hint,
                isFatal: code == SvVoiceErrorCodes.NativeLoadFailed, nativeCode: result);
        }

        /// <summary>What to do after the relay closed the connection.</summary>
        internal enum CloseAction
        {
            /// <summary>We left; nothing to do.</summary>
            None,
            /// <summary>Fetch a fresh token from the API and connect again.</summary>
            Reconnect,
            /// <summary>Stop: State becomes Failed with this error.</summary>
            Fail,
            /// <summary>Wait retry_after_s, then reconnect.</summary>
            RetryLater,
        }

        public static CloseAction ActionFor(int closeReason, int retryAfterSeconds)
        {
            switch (closeReason)
            {
                case Svv.CloseLeft: return CloseAction.None;
                case Svv.CloseKicked:
                case Svv.CloseRevoked:
                case Svv.CloseReplaced:
                case Svv.CloseSessionEnded:
                case Svv.CloseAbuse:
                    return CloseAction.Fail;
                case Svv.CloseCapacity:
                    return retryAfterSeconds > 0 ? CloseAction.RetryLater : CloseAction.Fail;
                default:
                    // token problems, stale versions, relay shutdown, protocol errors: a new token fixes them
                    return CloseAction.Reconnect;
            }
        }

        public static string CodeForClose(int closeReason)
        {
            switch (closeReason)
            {
                case Svv.CloseLeft: return null;
                case Svv.CloseKicked: return SvVoiceErrorCodes.Kicked;
                case Svv.CloseRevoked: return SvVoiceErrorCodes.VoiceKeyRevoked;
                case Svv.CloseReplaced: return SvVoiceErrorCodes.ConnectionReplaced;
                case Svv.CloseSessionEnded: return SvVoiceErrorCodes.SessionEnded;
                case Svv.CloseAbuse: return SvVoiceErrorCodes.RateLimited;
                case Svv.CloseCapacity: return SvVoiceErrorCodes.CapacityReached;
                case Svv.CloseTokenInvalid:
                case Svv.CloseTokenScope:
                case Svv.CloseKeyMismatch: return SvVoiceErrorCodes.TokenRejected;
                case Svv.CloseRelayShutdown: return SvVoiceErrorCodes.RelayUnreachable;
                default: return SvVoiceErrorCodes.RelayUnreachable;
            }
        }

        public static string CloseName(int reason)
        {
            switch (reason)
            {
                case Svv.CloseLeft: return "LEFT";
                case Svv.CloseTokenInvalid: return "TOKEN_INVALID";
                case Svv.CloseTokenExpired: return "TOKEN_EXPIRED";
                case Svv.CloseTokenScope: return "TOKEN_SCOPE";
                case Svv.CloseKeyMismatch: return "KEY_MISMATCH";
                case Svv.CloseStaleVersion: return "STALE_VERSION";
                case Svv.CloseKicked: return "KICKED";
                case Svv.CloseRevoked: return "REVOKED";
                case Svv.CloseReplaced: return "REPLACED";
                case Svv.CloseTokenTooOld: return "TOKEN_TOO_OLD";
                case Svv.CloseSessionEnded: return "SESSION_ENDED";
                case Svv.CloseAbuse: return "ABUSE";
                case Svv.CloseRelayShutdown: return "RELAY_SHUTDOWN";
                case Svv.CloseCapacity: return "CAPACITY";
                default: return "PROTOCOL_ERROR";
            }
        }

        /// <summary>SV_EVENT_ERROR detail → stable code, or null for counters that only get logged.</summary>
        public static string CodeForDetail(int result, int detail)
        {
            switch (detail)
            {
                case Svv.DetailTokenParse:
                case Svv.DetailTokenKey:
                case Svv.DetailTokenRelay:
                case Svv.DetailTokenExpired: return SvVoiceErrorCodes.TokenRejected;
                case Svv.DetailMicPermissionDenied: return SvVoiceErrorCodes.MicPermissionDenied;
                case Svv.DetailCaptureNotPermitted: return SvVoiceErrorCodes.ChannelNotGranted;
                case Svv.DetailReferenceRate: return SvVoiceErrorCodes.EchoReferenceUnavailable;
                case Svv.DetailDeviceOpen: return SvVoiceErrorCodes.AudioDeviceError;
                case Svv.DetailSocket: return SvVoiceErrorCodes.NetworkError;
                case Svv.DetailCaptureOverrun:
                case Svv.DetailSendQueueFull:
                case Svv.DetailProtocol: return null;
                default: return CodeFor(result);
            }
        }
    }
}
