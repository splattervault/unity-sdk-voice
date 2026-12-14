using System;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SplatterVault.Voice.Core;

namespace SplatterVault.Voice
{
    /// <summary>
    /// A voice grant as your backend (or game server) hands it to the player. A grant is for exactly one place:
    /// a SplatterVault game session, <c>{ "v": 1, "voiceKey": "svv1.…", "sessionId": 98121, "expiresAt": "2026-11-07T22:00:00Z" }</c>,
    /// or a lobby on your own backend, <c>{ "v": 1, "voiceKey": "svv1.…", "lobbyId": "home-1", "expiresAt": "2026-11-08T22:00:00.000Z" }</c>.
    /// It carries only a voice key. The relay, channels and policy come from the API, never from the grant.
    /// The voice key is useless without the device key it was bound to (SvVoice.NewDeviceKey).
    /// </summary>
    public sealed class SvVoiceGrant
    {
        internal const string VoiceKeyPrefix = "svv1.";
        /// <summary>Longest lobby id the API accepts.</summary>
        public const int MaxLobbyIdLength = 64;

        private SvVoiceGrant(int v, string voiceKey, long sessionId, string lobbyId, DateTime expiresAtUtc)
        {
            V = v;
            VoiceKey = voiceKey;
            SessionId = sessionId;
            LobbyId = lobbyId;
            ExpiresAt = expiresAtUtc;
        }

        /// <summary>Grant format version (1).</summary>
        public int V { get; }
        /// <summary>The SplatterVault game session this grant is for; 0 for a lobby grant.</summary>
        public long SessionId { get; }
        /// <summary>The studio-defined lobby this grant is for (case-sensitive); null for a session grant.</summary>
        public string LobbyId { get; }
        /// <summary>True for a lobby grant (one SvVoiceScope.Lobby channel), false for a session grant.</summary>
        public bool IsLobby => LobbyId != null;
        /// <summary>UTC expiry of the voice key.</summary>
        public DateTime ExpiresAt { get; }

        /// <summary>The secret voice key. Internal: never logged, never shown.</summary>
        internal string VoiceKey { get; }

        public bool IsExpired(DateTime utcNow) => utcNow >= ExpiresAt;

        /// <summary>Parses a grant. Throws SvVoiceException(invalid_grant) on anything malformed, including a grant
        /// that names both a sessionId and a lobbyId, or neither. A sessionId of 0 or null counts as absent.</summary>
        public static SvVoiceGrant FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw Invalid("empty grant");
            JObject o;
            try
            {
                using (var reader = new JsonTextReader(new System.IO.StringReader(json)))
                {
                    reader.DateParseHandling = DateParseHandling.None;
                    reader.MaxDepth = 8;
                    o = JObject.Load(reader);
                }
            }
            catch (JsonException)
            {
                throw Invalid("grant is not a JSON object");
            }

            int v;
            string key, expires;
            long? sessionId;
            try
            {
                v = o.Value<int?>("v") ?? 0;
                key = o.Value<string>("voiceKey");
                sessionId = o.Value<long?>("sessionId");
                expires = o.Value<string>("expiresAt");
            }
            catch (Exception e) when (e is FormatException || e is InvalidCastException || e is OverflowException || e is ArgumentException)
            {
                throw Invalid("grant fields have the wrong types");
            }
            var lobby = o["lobbyId"];
            if (lobby != null && lobby.Type != JTokenType.Null && lobby.Type != JTokenType.String)
                throw Invalid("lobbyId must be a string");
            string lobbyId = lobby != null && lobby.Type == JTokenType.String ? (string)lobby : null;

            if (v != 1)
                throw Invalid("unsupported grant version " + v.ToString(CultureInfo.InvariantCulture));
            return Create(v, key, sessionId ?? 0, lobbyId, expires);
        }

        /// <summary>Builds a session grant from its parts (for backends that hand the fields over separately).</summary>
        public static SvVoiceGrant FromParts(string voiceKey, long sessionId, DateTime expiresAtUtc)
        {
            if (sessionId <= 0) throw Invalid("sessionId is missing");
            return Create(1, voiceKey, sessionId, null, Iso(expiresAtUtc));
        }

        /// <summary>Builds a lobby grant from its parts (for backends that hand the fields over separately).</summary>
        public static SvVoiceGrant FromLobbyParts(string voiceKey, string lobbyId, DateTime expiresAtUtc)
        {
            if (lobbyId == null) throw Invalid("lobbyId is missing");
            return Create(1, voiceKey, 0, lobbyId, Iso(expiresAtUtc));
        }

        private static string Iso(DateTime t) => t.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

        /// <summary>Exactly one of a positive sessionId or a lobbyId (sessionId 0 and lobbyId null mean absent).</summary>
        private static SvVoiceGrant Create(int v, string key, long sessionId, string lobbyId, string expiresAt)
        {
            if (!IsWellFormedVoiceKey(key))
                throw Invalid("voiceKey is missing or malformed");
            if (sessionId < 0)
                throw Invalid("sessionId must be positive");
            if (sessionId > 0 && lobbyId != null)
                throw Invalid("a grant is for a sessionId or a lobbyId, not both");
            if (sessionId == 0 && lobbyId == null)
                throw Invalid("sessionId (or lobbyId) is missing");
            if (lobbyId != null && !IsWellFormedLobbyId(lobbyId))
                throw Invalid("lobbyId must be 1-64 characters of A-Z a-z 0-9 _ . : - starting with a letter or digit");
            if (string.IsNullOrEmpty(expiresAt) ||
                !DateTime.TryParse(expiresAt, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var exp))
                throw Invalid("expiresAt is missing or malformed");
            return new SvVoiceGrant(v, key, sessionId, lobbyId, DateTime.SpecifyKind(exp, DateTimeKind.Utc));
        }

        /// <summary>svv1. followed by base64url of 32 bytes (43 characters, no padding).</summary>
        internal static bool IsWellFormedVoiceKey(string key)
        {
            if (key == null || !key.StartsWith(VoiceKeyPrefix, StringComparison.Ordinal))
                return false;
            string body = key.Substring(VoiceKeyPrefix.Length);
            if (body.Length != 43)
                return false;
            return Base64Url.TryDecode(body, out var bytes) && bytes.Length == 32;
        }

        /// <summary>The API's lobby id rule, <c>^[A-Za-z0-9][A-Za-z0-9_.:-]{0,63}$</c> (ASCII only, case-sensitive).</summary>
        internal static bool IsWellFormedLobbyId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > MaxLobbyIdLength) return false;
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                bool alnum = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
                if (alnum) continue;
                if (i == 0 || (c != '_' && c != '.' && c != ':' && c != '-')) return false;
            }
            return true;
        }

        private static SvVoiceException Invalid(string why) =>
            new SvVoiceException(SvVoiceErrorCodes.InvalidGrant, why);

        /// <summary>Redacted: never prints the voice key.</summary>
        public override string ToString() => IsLobby
            ? $"SvVoiceGrant(v={V}, lobbyId={LobbyId}, expiresAt={ExpiresAt:o}, voiceKey=svv1.***)"
            : $"SvVoiceGrant(v={V}, sessionId={SessionId}, expiresAt={ExpiresAt:o}, voiceKey=svv1.***)";
    }
}
