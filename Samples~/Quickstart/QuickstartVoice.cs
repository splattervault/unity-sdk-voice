using System;
using System.Threading.Tasks;
using SplatterVault.Voice;
using UnityEngine;
using UnityEngine.XR;

namespace SplatterVault.Voice.Samples
{
    /// <summary>
    /// Quickstart: lobby → match → lobby. Device key → your backend → grant → connect → join → push-to-talk, with a
    /// tiny on-screen panel to mute, block and report. Replace the three Request…FromYourBackend methods with your own
    /// calls (for Triangle World: the MST master server).
    ///
    /// Your backend (never the game client) asks SplatterVault for each player's grant with a voice-only org API key
    /// (org:issue_voice_grants), passing the player's devicePublicKey, and returns only that player's grant JSON:
    ///   home lobby:  POST /rest/organizations/{orgId}/voice/lobbies/{lobbyId}/grants
    ///                → { "v": 1, "voiceKey": "svv1.…", "lobbyId": "home-1", "expiresAt": "…" }
    ///   match:       POST /rest/organizations/{orgId}/voice/sessions/{sessionId}/grants
    ///                → { "v": 1, "voiceKey": "svv1.…", "sessionId": 98121, "expiresAt": "…" }
    /// Every grant needs its own NewDeviceKey(): a grant you leave is finished, so going back to the lobby after a
    /// match means a new device key and a new lobby grant.
    /// </summary>
    public sealed class QuickstartVoice : MonoBehaviour
    {
        [Tooltip("For a first test only: paste a lobby (or session) grant your backend minted for this device. Leave empty to call RequestLobbyGrantFromYourBackend.")]
        [TextArea(2, 4)] public string pastedGrantJson = "";

        [Tooltip("The player's head (defaults to the main camera).")]
        public Transform head;

        [Tooltip("Keyboard push-to-talk (Editor and desktop; legacy Input Manager).")]
        public KeyCode pushToTalkKey = KeyCode.V;

        [Tooltip("XR controller push-to-talk: primary button (A/X) on this hand.")]
        public XRNode pushToTalkHand = XRNode.RightHand;

        private string _status = "idle";
        private string _where = "-";
        private bool _ptt;
        private bool _busy;

        private async void Start()
        {
            SvVoice.StateChanged += s => _status = s.ToString();
            SvVoice.Error += e =>
            {
                Debug.LogWarning("[Quickstart] voice error " + e.Code + ": " + e.Message);
                // lobby_closed: the studio (or idleness) closed the lobby and its grant is dead. If the player is still
                // in your lobby, call ReturnToLobbyAsync() for a new device key and a new lobby grant.
            };
            SvVoice.Moderated += m => Debug.Log("[Quickstart] moderation: " + m);
            SvVoice.SpeakingChanged += (p, speaking) => { /* drive your speaking indicators / music ducking here */ };

            try
            {
                // 1. A fresh device key for the lobby grant. Its public half goes to your backend with the request.
                string devicePublicKey = SvVoice.NewDeviceKey();

                // 2. Your backend mints the grant (only the voice key travels through your systems).
                string grantJson = string.IsNullOrWhiteSpace(pastedGrantJson)
                    ? await RequestLobbyGrantFromYourBackend(devicePublicKey)
                    : pastedGrantJson;
                var grant = SvVoiceGrant.FromJson(grantJson);

                // 3. Connect (relay, channels and policy come from SplatterVault's API, never from the grant).
                SvVoice.OutputMode = SvOutputMode.Native; // or UnityMixer to use your own spatializer and mixer
                await SvVoice.ConnectAsync(grant);

                // 4. Join channels: the lobby's one channel (or a match's proximity and team channels). Joining one you
                //    may speak on starts the microphone (asks on Quest).
                await JoinChannelsAsync(grant);

                SvVoice.SetListener(head != null ? head : Camera.main != null ? Camera.main.transform : transform);
            }
            catch (SvVoiceException e)
            {
                _status = "failed: " + e.Code;
                Debug.LogWarning("[Quickstart] " + e.Message);
            }
        }

        /// <summary>Call when matchmaking puts the player into a match.</summary>
        public async Task EnterMatchAsync()
        {
            // Still talking in the lobby: make the match's device key and send it with your match request.
            string devicePublicKey = SvVoice.NewDeviceKey();
            var matchGrant = SvVoiceGrant.FromJson(await RequestMatchGrantFromYourBackend(devicePublicKey));

            // Leaves the lobby (relay and API told), connects to the match with that key. Channels don't carry over.
            await SvVoice.SwitchGrantAsync(matchGrant);
            await JoinChannelsAsync(matchGrant); // proximity, plus team radio if granted
        }

        /// <summary>Call when the player is back in your home lobby after a match.</summary>
        public async Task ReturnToLobbyAsync()
        {
            // The first lobby grant was finished when the match started: a new key and a new lobby grant.
            string devicePublicKey = SvVoice.NewDeviceKey();
            var lobbyGrant = SvVoiceGrant.FromJson(await RequestLobbyGrantFromYourBackend(devicePublicKey));

            await SvVoice.SwitchGrantAsync(lobbyGrant);
            await JoinChannelsAsync(lobbyGrant);
        }

        private async Task JoinChannelsAsync(SvVoiceGrant grant)
        {
            if (grant.IsLobby)
            {
                await SvVoice.JoinAsync(SvVoiceScope.Lobby); // TransmitTo follows: you talk to the lobby
                _where = "lobby " + grant.LobbyId;
                return;
            }
            await SvVoice.JoinAsync(SvVoiceScope.Proximity);
            try { await SvVoice.JoinAsync(SvVoiceScope.Team); }
            catch (SvVoiceException e) when (e.Code == SvVoiceErrorCodes.TeamNotAssigned) { /* no team radio */ }
            _where = "match " + grant.SessionId;
        }

        /// <summary>Replace with your own authenticated call: your backend asks SplatterVault for a lobby grant
        /// (POST /rest/organizations/{orgId}/voice/lobbies/{lobbyId}/grants) bound to devicePublicKey.</summary>
        private static Task<string> RequestLobbyGrantFromYourBackend(string devicePublicKey)
        {
            throw new SvVoiceException(SvVoiceErrorCodes.InvalidGrant,
                "Quickstart: implement RequestLobbyGrantFromYourBackend or paste a grant into the component");
        }

        /// <summary>Replace with your own call: send devicePublicKey with the match request; your backend (or game
        /// server) asks SplatterVault for the session grant and hands this player only theirs.</summary>
        private static Task<string> RequestMatchGrantFromYourBackend(string devicePublicKey)
        {
            throw new SvVoiceException(SvVoiceErrorCodes.InvalidGrant,
                "Quickstart: implement RequestMatchGrantFromYourBackend");
        }

        private void Update()
        {
            bool pressed = false;
#if ENABLE_LEGACY_INPUT_MANAGER
            pressed |= Input.GetKey(pushToTalkKey);
#endif
            var hand = InputDevices.GetDeviceAtXRNode(pushToTalkHand);
            if (hand.isValid && hand.TryGetFeatureValue(CommonUsages.primaryButton, out bool button)) pressed |= button;

            if (pressed != _ptt)
            {
                _ptt = pressed;
                SvVoice.SetPushToTalk(pressed); // cheap and thread-safe; call it from any input callback
            }
        }

        private void OnDestroy()
        {
            _ = SvVoice.DisconnectAsync();
        }

        private void OnGUI()
        {
            GUILayout.BeginArea(new Rect(10, 10, 420, 560), GUI.skin.box);
            GUILayout.Label("Voice: " + _status + " (" + _where + ")   transmit: " + SvVoice.TransmitMode + " to " +
                            SvVoice.TransmitTo + (_ptt ? " (talking)" : ""));
            var stats = SvVoice.Stats;
            GUILayout.Label($"rtt {stats.RttMs:0} ms   loss {stats.LossPercent:0.0}%   mouth-to-ear {stats.MouthToEarMs:0} ms");
            SvVoice.Deafened = GUILayout.Toggle(SvVoice.Deafened, "Deafen");

            GUI.enabled = !_busy;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Enter match")) _ = Busy(EnterMatchAsync());
            if (GUILayout.Button("Back to lobby")) _ = Busy(ReturnToLobbyAsync());
            GUILayout.EndHorizontal();
            GUI.enabled = true;

            foreach (var p in SvVoice.Participants)
            {
                if (p.IsSelf) continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label((p.IsSpeaking ? ">> " : "   ") + p.DisplayName + (p.IsObserver ? " (observer)" : "") +
                                (p.NotInGame ? " (not in game)" : ""), GUILayout.Width(180));
                if (GUILayout.Button(p.LocallyMuted ? "Unmute" : "Mute")) SvVoice.SetLocalMute(p.Id, !p.LocallyMuted);
                if (GUILayout.Button(p.Blocked ? "Unblock" : "Block")) _ = Safe(SvVoice.SetBlockedAsync(p.Id, !p.Blocked));
                if (GUILayout.Button("Report")) _ = Safe(SvVoice.ReportAsync(p.Id, SvReportReason.Harassment, "from the Quickstart panel"));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndArea();
        }

        private async Task Busy(Task t)
        {
            _busy = true;
            try { await Safe(t); }
            finally { _busy = false; }
        }

        private static async Task Safe(Task t)
        {
            try { await t; }
            catch (Exception e) { Debug.LogWarning("[Quickstart] " + e.Message); }
        }
    }
}
