using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using SplatterVault.Voice.Core;
using SplatterVault.Voice.Wire;

namespace SplatterVault.Voice.Http
{
    /// <summary>
    /// The voice routes' wire contract in one place: paths, header names and the signed canonical form.
    /// Matches api/src/services/voice/voiceRequestSignature.ts byte for byte.
    /// </summary>
    internal static class VoiceWireContract
    {
        public const string PathToken = "/voice/token";
        public const string PathLeave = "/voice/leave";
        public const string PathBlocks = "/voice/blocks/"; // + participantId; PUT blocks, DELETE unblocks
        public const string PathReports = "/voice/reports";

        public const string HeaderAuthorization = "Authorization";
        public const string HeaderTimestamp = "X-SV-Voice-Timestamp";
        public const string HeaderDeviceKey = "X-SV-Voice-Device-Key";
        public const string HeaderSignature = "X-SV-Voice-Signature";
        public const string HeaderSdk = "X-SV-SDK";

        /// <summary>Signature domain separator (first line of the signed message).</summary>
        public const string CanonicalTag = "svvoice request v1";

        /// <summary>
        /// The bytes the device key signs (lines joined by a single \n, no trailing newline):
        /// <c>svvoice request v1 · METHOD · PATH · TIMESTAMP · hex sha256(body) · hex sha256(voice key)</c>.
        /// PATH is the path the API receives (with the /rest prefix, no query string); TIMESTAMP is exactly the
        /// X-SV-Voice-Timestamp header; an empty body hashes zero bytes.
        /// </summary>
        public static byte[] Canonical(string method, string path, long unixSeconds, byte[] body, string voiceKey)
        {
            string s = CanonicalTag + "\n" +
                       method.ToUpperInvariant() + "\n" +
                       path + "\n" +
                       unixSeconds.ToString(CultureInfo.InvariantCulture) + "\n" +
                       Sha256.HexOf(body ?? Array.Empty<byte>()) + "\n" +
                       Sha256.HexOf(Utf8.Bytes(voiceKey));
            return Utf8.Bytes(s);
        }
    }

    /// <summary>Small client for the voice-key routes. Engine-free; transport injected.</summary>
    internal sealed class VoiceApiClient
    {
        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Include,
            DateParseHandling = DateParseHandling.None,
            MaxDepth = 16,
        };

        private readonly IVoiceHttp _http;
        private readonly IVoiceClock _clock;
        private readonly string _baseUrl;
        private readonly string _basePath;
        private readonly string _sdkHeader;
        private readonly int _timeoutSeconds;
        private long _clockOffsetSeconds; // server minus local, from Date headers

        public VoiceApiClient(string baseUrl, IVoiceHttp http, IVoiceClock clock, string packageVersion,
            int timeoutSeconds, bool allowInsecureHttp)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _baseUrl = NormalizeBaseUrl(baseUrl, allowInsecureHttp, out _basePath);
            _sdkHeader = "unity-voice/" + packageVersion;
            _timeoutSeconds = timeoutSeconds <= 0 ? 15 : timeoutSeconds;
        }

        public string BaseUrl => _baseUrl;
        internal long ClockOffsetSeconds => _clockOffsetSeconds;

        internal static string NormalizeBaseUrl(string baseUrl, bool allowInsecureHttp, out string basePath)
        {
            if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
                throw new SvConfigurationException("ApiBaseUrl must be an absolute URL");
            bool https = uri.Scheme == Uri.UriSchemeHttps;
            bool loopback = uri.IsLoopback;
            if (!https && !(uri.Scheme == Uri.UriSchemeHttp && (allowInsecureHttp || loopback)))
                throw new SvConfigurationException("ApiBaseUrl must use https");
            if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
                throw new SvConfigurationException("ApiBaseUrl must not carry a query or fragment");
            string s = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
            basePath = uri.AbsolutePath.TrimEnd('/');
            return s;
        }

        /// <summary>Builds a signed request. Public for tests.</summary>
        internal VoiceHttpRequest BuildSigned(string method, string relativePath, object body, string voiceKey,
            IVoiceRequestSigner signer)
        {
            if (!SvVoiceGrant.IsWellFormedVoiceKey(voiceKey))
                throw new SvVoiceException(SvVoiceErrorCodes.InvalidGrant, "voice key is malformed");
            if (signer == null)
                throw new SvVoiceException(SvVoiceErrorCodes.Internal, "no device key");

            if (string.IsNullOrEmpty(signer.DevicePublicKey))
                throw new SvVoiceException(SvVoiceErrorCodes.Internal, "no device public key");

            byte[] bytes = body == null ? Array.Empty<byte>() : Utf8.Bytes(JsonConvert.SerializeObject(body, JsonSettings));
            string path = _basePath + relativePath;
            long ts = NextTimestamp(method, path, bytes);
            byte[] sig = signer.Sign(new VoiceRequestToSign
            {
                Method = method.ToUpperInvariant(),
                Path = path,
                Timestamp = ts.ToString(CultureInfo.InvariantCulture),
                Body = bytes,
                VoiceKey = voiceKey,
                Canonical = VoiceWireContract.Canonical(method, path, ts, bytes, voiceKey),
            });
            if (sig == null || sig.Length != 64)
                throw new SvVoiceException(SvVoiceErrorCodes.Internal, "device key signature failed");

            var req = new VoiceHttpRequest
            {
                Method = method,
                Url = _baseUrl + relativePath,
                Path = path,
                Body = bytes,
                TimeoutSeconds = _timeoutSeconds,
            };
            req.Headers.Add(new System.Collections.Generic.KeyValuePair<string, string>(VoiceWireContract.HeaderAuthorization, "Bearer " + voiceKey));
            req.Headers.Add(new System.Collections.Generic.KeyValuePair<string, string>(VoiceWireContract.HeaderTimestamp, ts.ToString(CultureInfo.InvariantCulture)));
            req.Headers.Add(new System.Collections.Generic.KeyValuePair<string, string>(VoiceWireContract.HeaderDeviceKey, signer.DevicePublicKey));
            req.Headers.Add(new System.Collections.Generic.KeyValuePair<string, string>(VoiceWireContract.HeaderSignature, Base64Url.Encode(sig)));
            req.Headers.Add(new System.Collections.Generic.KeyValuePair<string, string>(VoiceWireContract.HeaderSdk, _sdkHeader));
            req.Headers.Add(new System.Collections.Generic.KeyValuePair<string, string>("Accept", "application/json"));
            if (bytes.Length > 0)
                req.Headers.Add(new System.Collections.Generic.KeyValuePair<string, string>("Content-Type", "application/json"));
            return req;
        }

        public Task<TokenResponse> RequestTokenAsync(string voiceKey, IVoiceRequestSigner signer, TokenRequest body,
            CancellationToken ct)
        {
            return SendAsync<TokenResponse>("POST", VoiceWireContract.PathToken, body, voiceKey, signer, ct);
        }

        public Task LeaveAsync(string voiceKey, IVoiceRequestSigner signer, string reason, CancellationToken ct)
        {
            return SendAsync<object>("POST", VoiceWireContract.PathLeave, new LeaveRequest { Reason = reason }, voiceKey, signer, ct);
        }

        public Task SetBlockedAsync(string voiceKey, IVoiceRequestSigner signer, string participantId, bool blocked,
            CancellationToken ct)
        {
            if (!Hex.TryParseParticipantId(participantId, out _))
                throw new SvVoiceException(SvVoiceErrorCodes.BadRequest, "participant id must be 16 hex characters");
            return SendAsync<object>(blocked ? "PUT" : "DELETE", VoiceWireContract.PathBlocks + participantId.ToLowerInvariant(),
                null, voiceKey, signer, ct);
        }

        public Task<ReportResponse> ReportAsync(string voiceKey, IVoiceRequestSigner signer, ReportRequest body,
            CancellationToken ct)
        {
            return SendAsync<ReportResponse>("POST", VoiceWireContract.PathReports, body, voiceKey, signer, ct);
        }

        /// <summary>
        /// Unix seconds (server-corrected). Ed25519 is deterministic and the API accepts each signature once, so two
        /// identical requests in the same second would look like a replay: the second gets the next second.
        /// </summary>
        private long NextTimestamp(string method, string path, byte[] body)
        {
            long ts = new DateTimeOffset(_clock.UtcNow).ToUnixTimeSeconds() + Interlocked.Read(ref _clockOffsetSeconds);
            string fingerprint = method + " " + path + " " + Sha256.HexOf(body);
            lock (_tsLock)
            {
                if (fingerprint == _lastFingerprint && ts <= _lastTimestamp) ts = _lastTimestamp + 1;
                _lastFingerprint = fingerprint;
                _lastTimestamp = ts;
            }
            return ts;
        }

        private readonly object _tsLock = new object();
        private string _lastFingerprint;
        private long _lastTimestamp;

        private async Task<T> SendAsync<T>(string method, string path, object body, string voiceKey,
            IVoiceRequestSigner signer, CancellationToken ct) where T : class
        {
            for (int attempt = 0; ; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                var req = BuildSigned(method, path, body, voiceKey, signer);
                VoiceHttpResponse res;
                try
                {
                    res = await _http.SendAsync(req, ct);
                }
                catch (OperationCanceledException)
                {
                    throw new SvVoiceException(SvVoiceErrorCodes.Cancelled, req + " cancelled");
                }

                if (res == null)
                    throw new SvVoiceException(SvVoiceErrorCodes.NetworkError, req + ": no response");
                ObserveServerDate(res.DateHeader);
                if (ct.IsCancellationRequested)
                    throw new SvVoiceException(SvVoiceErrorCodes.Cancelled, req + " cancelled");
                if (res.IsSuccess)
                    return Parse<T>(res, req);

                var err = MapError(res, req.ToString());
                // A skewed device clock (now corrected from the Date header) or a same-second duplicate: re-sign once.
                if (attempt == 0 && (err.Code == "signature_expired" || err.Code == "replayed_request"))
                    continue;
                throw new SvVoiceException(err);
            }
        }

        private static T Parse<T>(VoiceHttpResponse res, VoiceHttpRequest req) where T : class
        {
            if (typeof(T) == typeof(object) || string.IsNullOrEmpty(res.Body))
                return null;
            try
            {
                return JsonConvert.DeserializeObject<T>(res.Body, JsonSettings);
            }
            catch (JsonException)
            {
                throw new SvVoiceException(new SvVoiceError(SvVoiceErrorCodes.ServerError, req + ": malformed response",
                    httpStatus: res.Status));
            }
        }

        /// <summary>Records the server clock from a Date header, so signature timestamps stay inside ±60 s.</summary>
        public void ObserveServerDate(string httpDate)
        {
            if (string.IsNullOrEmpty(httpDate)) return;
            if (DateTimeOffset.TryParseExact(httpDate, "r", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var server))
            {
                long offset = server.ToUnixTimeSeconds() - new DateTimeOffset(_clock.UtcNow).ToUnixTimeSeconds();
                // Only correct real skew; one-second jitter is normal.
                Interlocked.Exchange(ref _clockOffsetSeconds, Math.Abs(offset) >= 5 ? offset : 0);
            }
        }

        /// <summary>Maps an HTTP failure to a stable error. Machine codes from the body win.</summary>
        internal static SvVoiceError MapError(VoiceHttpResponse r, string what)
        {
            if (r.Status == 0)
                return new SvVoiceError(r.TimedOut ? SvVoiceErrorCodes.Timeout : SvVoiceErrorCodes.NetworkError,
                    what + ": " + (r.TransportError ?? "no response"));

            string code = null, message = null, reason = null;
            if (!string.IsNullOrEmpty(r.Body) && r.Body.TrimStart().StartsWith("{", StringComparison.Ordinal))
            {
                try
                {
                    var eb = JsonConvert.DeserializeObject<ErrorBody>(r.Body, JsonSettings);
                    if (eb != null)
                    {
                        message = eb.Message;
                        if (eb.Errors != null)
                            foreach (var e in eb.Errors)
                                if (!string.IsNullOrEmpty(e?.Code))
                                {
                                    code = e.Code;
                                    reason = e.Reason;
                                    break;
                                }
                        if (code == null && !string.IsNullOrEmpty(eb.Code)) code = eb.Code;
                    }
                }
                catch (JsonException) { /* not our error shape */ }
            }

            // The reason is a short machine word ("lobby_limit"); anything else is not shown.
            if (reason != null && (reason.Length > 64 || !IsMachineWord(reason))) reason = null;
            string mapped = code != null ? MapServerCode(code) : MapStatus(r.Status);
            string text = Truncate(VoiceLog.Redact(message ?? ("HTTP " + r.Status)), 200) + (reason != null ? " (reason: " + reason + ")" : "");
            return new SvVoiceError(mapped, what + ": " + text, isFatal: IsFatal(mapped), httpStatus: r.Status, reason: reason);
        }

        /// <summary>
        /// API machine codes (api/src/services/voice: voiceErrors.ts callers) → the package's public codes. Codes the
        /// package has no public name for pass through unchanged (they are stable strings too).
        /// </summary>
        internal static string MapServerCode(string code)
        {
            switch (code)
            {
                case "voice_capacity_reached": return SvVoiceErrorCodes.CapacityReached;
                case "voice_lobby_full": return SvVoiceErrorCodes.LobbyFull;
                case "invalid_voice_key": return SvVoiceErrorCodes.VoiceKeyRevoked;
                case "voice_disabled_for_game":
                case "voice_not_allowed_for_session": return SvVoiceErrorCodes.VoiceDisabled;
                case "no_voice_channels": return SvVoiceErrorCodes.ChannelNotGranted;
                case "participant_not_found": return SvVoiceErrorCodes.NotFound;
                default: return code; // package_too_old, voice_disabled, age_policy, session_ended, lobby_closed, grant_expired, rate_limited, …
            }
        }

        internal static string MapStatus(int status)
        {
            switch (status)
            {
                case 400: return SvVoiceErrorCodes.BadRequest;
                case 401: return SvVoiceErrorCodes.VoiceKeyRevoked;
                case 402: return SvVoiceErrorCodes.PaymentRequired;
                case 403: return SvVoiceErrorCodes.Forbidden;
                case 404: return SvVoiceErrorCodes.NotFound;
                case 410: return SvVoiceErrorCodes.SessionEnded;
                case 426: return SvVoiceErrorCodes.PackageTooOld;
                case 429: return SvVoiceErrorCodes.RateLimited;
                default: return status >= 500 ? SvVoiceErrorCodes.ServerError : SvVoiceErrorCodes.BadRequest;
            }
        }

        /// <summary>Errors that a retry cannot fix.</summary>
        internal static bool IsFatal(string code)
        {
            switch (code)
            {
                case SvVoiceErrorCodes.VoiceKeyRevoked:
                case SvVoiceErrorCodes.PackageTooOld:
                case SvVoiceErrorCodes.VoiceDisabled:
                case SvVoiceErrorCodes.AgePolicy:
                case SvVoiceErrorCodes.Forbidden:
                case SvVoiceErrorCodes.SessionEnded:
                case SvVoiceErrorCodes.LobbyClosed:
                case SvVoiceErrorCodes.PaymentRequired:
                case SvVoiceErrorCodes.InvalidGrant:
                case SvVoiceErrorCodes.GrantExpired:
                case SvVoiceErrorCodes.Kicked:
                case SvVoiceErrorCodes.ChannelNotGranted:
                // API refusals that mean this client or grant can't work as is
                case "static_key_mismatch":
                case "device_key_unbound":
                case "invalid_device_key":
                case "invalid_signature":
                case "voice_key_required":
                case "invalid_static_key":
                case "invalid_package_version":
                    return true;
                default:
                    return false;
            }
        }

        private static string Truncate(string s, int n) => s == null || s.Length <= n ? s : s.Substring(0, n);

        private static bool IsMachineWord(string s)
        {
            foreach (char c in s)
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == '-' || c == '.')) return false;
            return s.Length > 0;
        }
    }
}
