using UnityEngine;

namespace SplatterVault.Voice.Unity
{
    /// <summary>
    /// Hidden driver created on demand by SvVoice: drains native events once a frame (main thread), pushes
    /// poses from Application.onBeforeRender (latest XR head pose), mirrors AudioListener.volume/pause and the
    /// Editor's Game-view mute, forwards pause, focus and headset presence (XR userPresence), and adds the
    /// AudioListener tap when it is wanted.
    /// </summary>
    [AddComponentMenu("")]
    [DefaultExecutionOrder(-5000)]
    internal sealed class SvVoiceRunner : MonoBehaviour
    {
        private static SvVoiceRunner _instance;
        private AudioListener _audioListener;
        private float _nextListenerSearch;
        private Core.SvVoiceClient _audioInfoSentTo; // the runner can start before SvVoice creates its client
        private float _nextPresenceCheck;
        private bool _presenceSeen; // the head device reported userPresence = true: from then on false means "taken off"
        private bool _presenceWorn = true;

        internal static volatile int OutputSampleRate = 48000;
        internal static volatile int DspBufferLength = 1024;
        internal static volatile int DspBufferCount = 4;

        internal static SvVoiceRunner Ensure()
        {
            if (_instance != null) return _instance;
            if (!Application.isPlaying) return null; // voice runs in Play Mode and players only
            var go = new GameObject("SplatterVault Voice") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<SvVoiceRunner>();
            return _instance;
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRender;
            AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
            ReadAudioConfiguration();
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRender;
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            MainThread.Drain();
            UpdateHeadsetPresence();
            var c = SvVoice.ClientOrNull;
            if (c == null) return;
            if (!ReferenceEquals(c, _audioInfoSentTo))
            {
                _audioInfoSentTo = c;
                c.SetUnityAudioInfo(OutputSampleRate, DspBufferLength, DspBufferCount);
            }
            c.SetHostOutput(AudioListener.volume, AudioListener.pause, SvVoiceEditorBridge.IsEditorMuted);
            c.Tick();
            SvVoice.UpdateSpeakers();
            UpdateListenerTap(c);
        }

        private void OnBeforeRender()
        {
            SvVoice.PushPoses(FindListener() != null ? _audioListener.transform : null);
        }

        private void OnApplicationPause(bool paused)
        {
            SvVoice.ClientOrNull?.SetAppPaused(paused);
        }

        /// <summary>
        /// Quest proximity sensor through XR CommonUsages.userPresence, four times a second; it reaches native as
        /// HEADSET_REMOVED, separately from app pause. Fails open: a runtime that doesn't report presence, or reports
        /// false before it ever reported true (some do while starting), never takes voice away, and losing the head
        /// device counts as worn. Not in the Editor (a developer with the headset on the desk keeps voice, as with
        /// focus); SvVoice.SetHeadsetWorn still applies there.
        /// </summary>
        private void UpdateHeadsetPresence()
        {
            if (Application.isEditor) return;
            float now = Time.unscaledTime;
            if (now < _nextPresenceCheck) return;
            _nextPresenceCheck = now + 0.25f;
            var head = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.Head);
            bool present;
            if (!head.isValid || !head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.userPresence, out present))
            {
                _presenceSeen = false;
                present = true;
            }
            else if (present) _presenceSeen = true;
            else if (!_presenceSeen) return;
            if (present == _presenceWorn) return;
            _presenceWorn = present;
            SvVoice.XrHeadsetPresenceChanged(present);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            // In the Editor, clicking another window (or a second Editor for two-player tests) must not mute voice.
            if (Application.isEditor) return;
            SvVoice.AppFocusChanged(hasFocus);
        }

        private void OnApplicationQuit()
        {
            SvVoice.ShutdownForHost("application quit");
        }

        private void OnAudioConfigurationChanged(bool deviceWasChanged)
        {
            ReadAudioConfiguration();
        }

        private void ReadAudioConfiguration()
        {
            int rate = AudioSettings.outputSampleRate;
            AudioSettings.GetDSPBufferSize(out int length, out int count);
            OutputSampleRate = rate;
            DspBufferLength = length;
            DspBufferCount = count;
            SvVoice.ClientOrNull?.SetUnityAudioInfo(rate, length, count);
            if (rate % 100 != 0)
                Debug.LogWarning("[SvVoice] Unity's output rate is " + rate + " Hz; the echo reference and Unity-mixer mode need a multiple of 100 Hz (48000 recommended).");
        }

        private AudioListener FindListener()
        {
            if (_audioListener != null && _audioListener.isActiveAndEnabled) return _audioListener;
            if (Time.unscaledTime < _nextListenerSearch) return null;
            _nextListenerSearch = Time.unscaledTime + 1f;
#if UNITY_2023_1_OR_NEWER
            _audioListener = FindFirstObjectByType<AudioListener>();
#else
            _audioListener = FindObjectOfType<AudioListener>();
#endif
            return _audioListener;
        }

        private void UpdateListenerTap(Core.SvVoiceClient c)
        {
            bool want = c.ListenerTapWanted && c.State == SvVoiceState.Connected;
            SvVoiceListenerTap.Live = want;
            if (!want) return;
            var l = FindListener();
            // Added once and kept enabled; it idles on a volatile flag (toggling OnAudioFilterRead components on
            // the listener at run time is unreliable on some Unity versions).
            if (l != null && l.GetComponent<SvVoiceListenerTap>() == null)
                l.gameObject.AddComponent<SvVoiceListenerTap>();
        }
    }
}
