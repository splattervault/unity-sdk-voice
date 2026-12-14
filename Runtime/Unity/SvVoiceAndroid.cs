using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SplatterVault.Voice.Core;
using UnityEngine;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace SplatterVault.Voice.Unity
{
    /// <summary>
    /// Android/Quest platform glue that stays in C#: the RECORD_AUDIO runtime permission,
    /// the low-latency Wi-Fi lock, silenced-capture detection and the audio device list. Native code needs no JNI.
    /// Never references UnityEngine.Microphone (that would make Unity add RECORD_AUDIO plus BLUETOOTH).
    /// </summary>
    internal static class SvVoiceAndroid
    {
        internal const string RecordAudio = "android.permission.RECORD_AUDIO";

#if UNITY_ANDROID && !UNITY_EDITOR
        private static int _denials;
        private static bool _deniedPermanently;
        private static TaskCompletionSource<SvMicPermission> _pending;
#endif

        internal static void ResetStatics()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            _denials = 0;
            _deniedPermanently = false;
            _pending = null;
#endif
            ReleaseWifiLock();
        }

        /// <summary>Current state without prompting.</summary>
        public static SvMicPermission Current
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                if (Permission.HasUserAuthorizedPermission(Permission.Microphone)) return SvMicPermission.Granted;
                if (_deniedPermanently) return SvMicPermission.DeniedPermanently;
                return _denials > 0 ? SvMicPermission.Denied : SvMicPermission.NotDetermined;
#else
                return SvMicPermission.NotRequired;
#endif
            }
        }

        /// <summary>
        /// Asks once. Never loops: after "don't ask again" or a second denial it returns DeniedPermanently
        /// without prompting (Android stops showing the dialog; Unity's DontAskAgain callback is unreliable).
        /// Completes on the main thread.
        /// </summary>
        public static Task<SvMicPermission> RequestAsync()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            var now = Current;
            if (now == SvMicPermission.Granted || now == SvMicPermission.DeniedPermanently)
                return Task.FromResult(now);
            if (_pending != null) return _pending.Task;

            var tcs = new TaskCompletionSource<SvMicPermission>();
            _pending = tcs;
            void Complete(SvMicPermission r) => MainThread.Post(() =>
            {
                if (tcs.Task.IsCompleted) return; // one answer per request, even if two callbacks fire
                if (r == SvMicPermission.Denied)
                {
                    _denials++;
                    if (_denials >= 2) { _deniedPermanently = true; r = SvMicPermission.DeniedPermanently; }
                }
                else if (r == SvMicPermission.DeniedPermanently)
                {
                    _deniedPermanently = true;
                }
                _pending = null;
                tcs.TrySetResult(r);
            });

            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += _ => Complete(SvMicPermission.Granted);
#if UNITY_6000_0_OR_NEWER
            // Unity 6 obsoletes the DontAskAgain callback: after a denial, no rationale means "don't ask again".
            callbacks.PermissionDenied += _ => Complete(Permission.ShouldShowRequestPermissionRationale(Permission.Microphone)
                ? SvMicPermission.Denied : SvMicPermission.DeniedPermanently);
#else
            callbacks.PermissionDenied += _ => Complete(SvMicPermission.Denied);
            callbacks.PermissionDeniedAndDontAskAgain += _ => Complete(SvMicPermission.DeniedPermanently);
#endif
            try
            {
                Permission.RequestUserPermission(Permission.Microphone, callbacks);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SvVoice] microphone permission request failed: " + e.Message);
                _pending = null;
                tcs.TrySetResult(SvMicPermission.Denied);
            }
            return tcs.Task;
#else
            return Task.FromResult(SvMicPermission.NotRequired);
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static AndroidJavaObject _wifiLock;
        private static AndroidJavaObject _audioManager;

        private static AndroidJavaObject Activity()
        {
#if UNITY_6000_0_OR_NEWER
            return UnityEngine.Android.AndroidApplication.currentActivity;
#else
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                return player.GetStatic<AndroidJavaObject>("currentActivity");
#endif
        }

        private static int SdkInt()
        {
            using (var v = new AndroidJavaClass("android.os.Build$VERSION"))
                return v.GetStatic<int>("SDK_INT");
        }

        /// <summary>The cached AudioManager; null when the system has none. Not disposed by callers.</summary>
        private static AndroidJavaObject GetAudioManager()
        {
            if (_audioManager == null)
            {
                using (var activity = Activity())
                using (var ctx = activity.Call<AndroidJavaObject>("getApplicationContext"))
                    _audioManager = ctx.Call<AndroidJavaObject>("getSystemService", "audio");
            }
            return _audioManager;
        }
#endif

        /// <summary>Holds WIFI_MODE_FULL_LOW_LATENCY (API 29+, foreground only) while connected.</summary>
        public static bool AcquireWifiLock()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_wifiLock != null) return true;
            try
            {
                if (SdkInt() < 29) return false;
                using (var activity = Activity())
                using (var ctx = activity.Call<AndroidJavaObject>("getApplicationContext"))
                using (var wifi = ctx.Call<AndroidJavaObject>("getSystemService", "wifi"))
                {
                    if (wifi == null) return false;
                    const int WIFI_MODE_FULL_LOW_LATENCY = 4;
                    var l = wifi.Call<AndroidJavaObject>("createWifiLock", WIFI_MODE_FULL_LOW_LATENCY, "SplatterVaultVoice");
                    l.Call("setReferenceCounted", false);
                    l.Call("acquire");
                    _wifiLock = l;
                    return true;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SvVoice] Wi-Fi low-latency lock unavailable: " + e.Message);
                return false;
            }
#else
            return false;
#endif
        }

        public static void ReleaseWifiLock()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            var l = _wifiLock;
            _wifiLock = null;
            if (l == null) return;
            try { l.Call("release"); } catch (Exception) { /* already released */ }
            l.Dispose();
#endif
        }

        public static bool WifiLockHeld
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return _wifiLock != null;
#else
                return false;
#endif
            }
        }

        /// <summary>
        /// True when Android is silencing this app's capture (Meta AI listening, party chat holding the mic):
        /// AudioRecordingConfiguration.isClientSilenced(), API 29+. Poll at about 1 Hz while capturing.
        /// </summary>
        public static bool IsCaptureSilencedBySystem()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (SdkInt() < 29) return false;
                var audio = GetAudioManager();
                if (audio == null) return false;
                using (var list = audio.Call<AndroidJavaObject>("getActiveRecordingConfigurations"))
                {
                    int n = list.Call<int>("size");
                    for (int i = 0; i < n; i++)
                    {
                        using (var cfg = list.Call<AndroidJavaObject>("get", i))
                            if (cfg.Call<bool>("isClientSilenced")) return true;
                    }
                }
            }
            catch (Exception) { /* not available on this OS build */ }
#endif
            return false;
        }

        /// <summary>
        /// Appends AudioManager.getDevices(GET_DEVICES_ALL), inputs and outputs, to <paramref name="devices"/>; false off
        /// Android or when reading it failed. The client calls this about every 2 s, only while a stream it wants has failed.
        /// </summary>
        public static bool TryGetAudioDevices(List<PlatformAudioDevice> devices)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            const int GET_DEVICES_ALL = 3; // GET_DEVICES_INPUTS (1) | GET_DEVICES_OUTPUTS (2)
            AndroidJavaObject[] infos = null;
            try
            {
                var audio = GetAudioManager();
                if (audio == null) return false;
                infos = audio.Call<AndroidJavaObject[]>("getDevices", GET_DEVICES_ALL);
                if (infos == null) return false;
                for (int i = 0; i < infos.Length; i++)
                    devices.Add(new PlatformAudioDevice(infos[i].Call<int>("getId"), infos[i].Call<int>("getType")));
                return true;
            }
            catch (Exception)
            {
                return false; // not available on this OS build
            }
            finally
            {
                if (infos != null)
                    for (int i = 0; i < infos.Length; i++)
                        infos[i]?.Dispose();
            }
#else
            return false;
#endif
        }

        /// <summary>Device model and OS for telemetry (no identifiers).</summary>
        public static string DeviceDescription => SystemInfo.deviceModel + " / " + SystemInfo.operatingSystem;
    }
}
