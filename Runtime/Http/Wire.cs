#pragma warning disable 0649 // fields are filled by Newtonsoft through reflection
using System.Collections.Generic;
using Newtonsoft.Json;

// Wire DTOs for the API's /voice routes. Kept through stripping by [Preserve] and Editor/link.xml.
// Field names follow the API exactly; change them only together with the API controller.
namespace SplatterVault.Voice.Wire
{
    /// <summary>
    /// POST /voice/token body. The API reads packageVersion and voiceStaticKey; the device key travels in the
    /// X-SV-Voice-Device-Key header. platform/outputMode/unityVersion/nativeBuild are telemetry hints the API may log.
    /// </summary>
    [Preserve]
    internal sealed class TokenRequest
    {
        [JsonProperty("packageVersion")] public string PackageVersion;
        /// <summary>X25519 voice static public key, base64url (32 bytes). Becomes the token's cnf; bound for the
        /// life of the voice key (a different key later is refused with static_key_mismatch).</summary>
        [JsonProperty("voiceStaticKey")] public string VoiceStaticKey;
        /// <summary>"android" | "windows" | "editor-windows" | other.</summary>
        [JsonProperty("platform", NullValueHandling = NullValueHandling.Ignore)] public string Platform;
        /// <summary>"native" | "unity_mixer".</summary>
        [JsonProperty("outputMode", NullValueHandling = NullValueHandling.Ignore)] public string OutputMode;
        [JsonProperty("unityVersion", NullValueHandling = NullValueHandling.Ignore)] public string UnityVersion;
        [JsonProperty("nativeBuild", NullValueHandling = NullValueHandling.Ignore)] public string NativeBuild;
        [Preserve] public TokenRequest() { }
    }

    [Preserve]
    internal sealed class TokenResponse
    {
        /// <summary>Binary SVT1 join token, base64url without padding.</summary>
        [JsonProperty("token")] public string Token;
        /// <summary>Token id, hex (logs and revocation).</summary>
        [JsonProperty("tokenId")] public string TokenId;
        /// <summary>Unix seconds.</summary>
        [JsonProperty("issuedAt")] public long IssuedAt;
        /// <summary>Unix seconds (iat + 300).</summary>
        [JsonProperty("expiresAt")] public long ExpiresAt;
        [JsonProperty("refreshAfterSeconds")] public int RefreshAfterSeconds;
        [JsonProperty("relay")] public RelayInfo Relay;
        [JsonProperty("participant")] public ParticipantInfo Participant;
        [JsonProperty("channels")] public List<ChannelInfo> Channels;
        [JsonProperty("policy")] public PolicyInfo Policy;
        [JsonProperty("myBlocks")] public List<string> MyBlocks;
        /// <summary>The lobby a lobby grant is for (echo of the grant's lobbyId); absent or null for session grants.</summary>
        [JsonProperty("lobbyId")] public string LobbyId;
        [Preserve] public TokenResponse() { }
    }

    [Preserve]
    internal sealed class RelayInfo
    {
        [JsonProperty("id")] public string Id;
        /// <summary>"p" | "s" | "d". Optional: falls back to the first room name's prefix.</summary>
        [JsonProperty("env")] public string Env;
        [JsonProperty("host")] public string Host;
        [JsonProperty("udpPort")] public int UdpPort;
        /// <summary>Relay X25519 static public key, base64url.</summary>
        [JsonProperty("publicKey")] public string PublicKey;
        [JsonProperty("protocol")] public int Protocol;
        /// <summary>28-byte admission blob, base64url.</summary>
        [JsonProperty("admit")] public string Admit;
        [Preserve] public RelayInfo() { }
    }

    [Preserve]
    internal sealed class ParticipantInfo
    {
        [JsonProperty("id")] public string Id;
        [JsonProperty("displayName")] public string DisplayName;
        [JsonProperty("gameRef")] public string GameRef;
        [JsonProperty("identity")] public string Identity;
        [JsonProperty("observer")] public bool Observer;
        [Preserve] public ParticipantInfo() { }
    }

    [Preserve]
    internal sealed class ChannelInfo
    {
        [JsonProperty("index")] public int Index;
        /// <summary>proximity | session | team | party | tryout | lobby. "lobby" is the one channel of a lobby grant; its
        /// relay token carries it as a party-scope channel (native reports SV_SCOPE_PARTY), so this JSON is what names it.</summary>
        [JsonProperty("scope")] public string Scope;
        [JsonProperty("room")] public string Room;
        [JsonProperty("speak")] public bool Speak;
        [JsonProperty("listen")] public bool? Listen;
        [Preserve] public ChannelInfo() { }
    }

    [Preserve]
    internal sealed class PolicyInfo
    {
        /// <summary>push_to_talk | open_mic | off</summary>
        [JsonProperty("transmitDefault")] public string TransmitDefault;
        [JsonProperty("openMicAllowed")] public bool OpenMicAllowed;
        /// <summary>CH | TN | AD</summary>
        [JsonProperty("age")] public string Age;
        [JsonProperty("positional")] public PositionalInfo Positional;
        [JsonProperty("idleDisconnectSeconds")] public int? IdleDisconnectSeconds;
        [Preserve] public PolicyInfo() { }
    }

    [Preserve]
    internal sealed class PositionalInfo
    {
        [JsonProperty("audibleDistance")] public float? AudibleDistance;
        [JsonProperty("rolloff")] public float? Rolloff;
        [Preserve] public PositionalInfo() { }
    }

    [Preserve]
    internal sealed class ReportRequest
    {
        [JsonProperty("participantId")] public string ParticipantId;
        [JsonProperty("reason")] public string Reason;
        [JsonProperty("note", NullValueHandling = NullValueHandling.Ignore)] public string Note;
        /// <summary>proximity | session | team, or absent (always absent for a lobby room).</summary>
        [JsonProperty("scope", NullValueHandling = NullValueHandling.Ignore)] public string Scope;
        /// <summary>ISO 8601 UTC.</summary>
        [JsonProperty("occurredAt")] public string OccurredAt;
        [JsonProperty("metaReportId", NullValueHandling = NullValueHandling.Ignore)] public string MetaReportId;
        [Preserve] public ReportRequest() { }
    }

    /// <summary>POST /voice/reports answers { received: true } (no id is revealed to the reporter today);
    /// id and status are read if a later API version returns them.</summary>
    [Preserve]
    internal sealed class ReportResponse
    {
        [JsonProperty("received")] public bool Received;
        [JsonProperty("id")] public string Id;
        [JsonProperty("status")] public string Status;
        [Preserve] public ReportResponse() { }
    }

    [Preserve]
    internal sealed class LeaveRequest
    {
        [JsonProperty("reason", NullValueHandling = NullValueHandling.Ignore)] public string Reason;
        [Preserve] public LeaveRequest() { }
    }

    /// <summary>Ts.ED error body: { name, message, status, errors: [ { code } ] }.</summary>
    [Preserve]
    internal sealed class ErrorBody
    {
        [JsonProperty("name")] public string Name;
        [JsonProperty("message")] public string Message;
        [JsonProperty("status")] public int Status;
        [JsonProperty("code")] public string Code;
        [JsonProperty("errors")] public List<ErrorItem> Errors;
        [Preserve] public ErrorBody() { }
    }

    [Preserve]
    internal sealed class ErrorItem
    {
        [JsonProperty("code")] public string Code;
        [JsonProperty("message")] public string Message;
        /// <summary>Optional detail next to the code (voice_capacity_reached: "lobby_limit" | "no_room_set_relay").</summary>
        [JsonProperty("reason")] public string Reason;
        [Preserve] public ErrorItem() { }
    }
}
