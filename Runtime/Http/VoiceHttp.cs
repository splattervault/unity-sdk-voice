#pragma warning disable 0649 // DateHeader is filled by the UnityWebRequest transport
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SplatterVault.Voice.Http
{
    /// <summary>One HTTP request. Body bytes are exactly what is signed and sent.</summary>
    internal sealed class VoiceHttpRequest
    {
        public string Method;
        /// <summary>Absolute URL.</summary>
        public string Url;
        /// <summary>URL path as signed, e.g. /rest/voice/token.</summary>
        public string Path;
        public byte[] Body;
        public readonly List<KeyValuePair<string, string>> Headers = new List<KeyValuePair<string, string>>();
        public int TimeoutSeconds = 15;

        public string Header(string name)
        {
            foreach (var h in Headers)
                if (string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase))
                    return h.Value;
            return null;
        }

        /// <summary>For logs: method and path only, never headers or body.</summary>
        public override string ToString() => Method + " " + Path;
    }

    internal sealed class VoiceHttpResponse
    {
        /// <summary>HTTP status, or 0 when the request never got a response.</summary>
        public int Status;
        public string Body;
        /// <summary>Transport error (DNS, TLS, connect, timeout) when Status is 0.</summary>
        public string TransportError;
        public bool TimedOut;
        /// <summary>The response's Date header (RFC 1123), used to correct signature timestamps for clock skew.</summary>
        public string DateHeader;

        public bool IsSuccess => Status >= 200 && Status < 300;
    }

    /// <summary>
    /// Transport seam. The package ships a UnityWebRequest implementation; tests use a fake.
    /// Swaps to the core SDK's IHttpTransport once core v4 exposes one.
    /// </summary>
    internal interface IVoiceHttp
    {
        Task<VoiceHttpResponse> SendAsync(VoiceHttpRequest request, CancellationToken ct);
    }

    /// <summary>Signs API requests with the device key, whose secret half never leaves native memory.</summary>
    internal interface IVoiceRequestSigner
    {
        /// <summary>Base64url of the 32-byte Ed25519 device public key.</summary>
        string DevicePublicKey { get; }
        /// <summary>Ed25519 signature (64 bytes) over request.Canonical. The parts come along so a native builder
        /// (sv_sign_api_request) can build, and be checked against, the same bytes.</summary>
        byte[] Sign(VoiceRequestToSign request);
    }

    /// <summary>One request to sign: its canonical message (VoiceWireContract.Canonical) and the parts it was built from.</summary>
    internal sealed class VoiceRequestToSign
    {
        public string Method;
        public string Path;
        public string Timestamp;
        public byte[] Body;
        public string VoiceKey;
        public byte[] Canonical;
    }
}
