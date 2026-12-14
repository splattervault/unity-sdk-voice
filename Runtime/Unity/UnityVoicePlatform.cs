using System.Collections.Generic;
using System.Threading.Tasks;
using SplatterVault.Voice.Core;
using UnityEngine;

namespace SplatterVault.Voice.Unity
{
    /// <summary>IVoicePlatform backed by Unity and the Android helpers.</summary>
    internal sealed class UnityVoicePlatform : IVoicePlatform
    {
        public string PlatformName
        {
            get
            {
                switch (Application.platform)
                {
                    case RuntimePlatform.Android: return "android";
                    case RuntimePlatform.WindowsPlayer: return "windows";
                    case RuntimePlatform.WindowsEditor: return "editor-windows";
                    case RuntimePlatform.OSXEditor: return "editor-macos";
                    case RuntimePlatform.LinuxEditor: return "editor-linux";
                    default: return Application.platform.ToString().ToLowerInvariant();
                }
            }
        }

        public string UnityVersion => Application.unityVersion;
        public string DeviceModel => SystemInfo.deviceModel;
        public string OperatingSystem => SystemInfo.operatingSystem;
        public bool IsEditor => Application.isEditor;
        public bool AllowInsecureHttp => Application.isEditor;
        public int OutputSampleRate => AudioSettings.outputSampleRate;
        public SvMicPermission MicPermission => SvVoiceAndroid.Current;
        public Task<SvMicPermission> RequestMicPermissionAsync() => SvVoiceAndroid.RequestAsync();
        public bool AcquireWifiLock() => SvVoiceAndroid.AcquireWifiLock();
        public void ReleaseWifiLock() => SvVoiceAndroid.ReleaseWifiLock();
        public bool WifiLockHeld => SvVoiceAndroid.WifiLockHeld;
        public bool IsCaptureSilencedBySystem() => SvVoiceAndroid.IsCaptureSilencedBySystem();
        public bool TryGetAudioDevices(List<PlatformAudioDevice> devices) => SvVoiceAndroid.TryGetAudioDevices(devices);
    }
}
