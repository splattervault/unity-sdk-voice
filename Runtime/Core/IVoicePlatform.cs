using System.Collections.Generic;
using System.Threading.Tasks;
using SplatterVault.Voice.Native;

namespace SplatterVault.Voice.Core
{
    /// <summary>What the engine-free client needs from Unity and the OS. The Unity implementation is
    /// UnityVoicePlatform; tests use a fake.</summary>
    internal interface IVoicePlatform
    {
        /// <summary>"android", "windows", "editor-windows", … (sent to the API for minimum-version policy).</summary>
        string PlatformName { get; }
        string UnityVersion { get; }
        /// <summary>SystemInfo.deviceModel (telemetry; no identifiers).</summary>
        string DeviceModel { get; }
        /// <summary>SystemInfo.operatingSystem (telemetry).</summary>
        string OperatingSystem { get; }
        bool IsEditor { get; }
        /// <summary>Allow http:// API URLs (Editor only).</summary>
        bool AllowInsecureHttp { get; }
        int OutputSampleRate { get; }

        SvMicPermission MicPermission { get; }
        Task<SvMicPermission> RequestMicPermissionAsync();

        bool AcquireWifiLock();
        void ReleaseWifiLock();
        bool WifiLockHeld { get; }

        /// <summary>Polled about once a second while capturing.</summary>
        bool IsCaptureSilencedBySystem();

        /// <summary>Appends the OS's current audio devices, inputs and outputs, to <paramref name="devices"/>. False where
        /// there is no such list (anything but an Android player) or reading it failed. Read about every 2 s, and only while
        /// a stream voice wants has failed (see AudioRouteWatch).</summary>
        bool TryGetAudioDevices(List<PlatformAudioDevice> devices);
    }

    /// <summary>One entry of the OS's audio device list (Android AudioDeviceInfo).</summary>
    internal readonly struct PlatformAudioDevice
    {
        /// <summary>getId(): identifies the device while it stays connected.</summary>
        public readonly int Id;
        /// <summary>getType(): an AudioDeviceInfo.TYPE_* value.</summary>
        public readonly int Type;

        public PlatformAudioDevice(int id, int type)
        {
            Id = id;
            Type = type;
        }
    }

    /// <summary>
    /// Notices that the OS's audio devices changed while a stream has failed, and names the route to report. Native reopens
    /// a lost stream by itself, but one it has given up on (SV_DEVICE_FLAG_FAILED) waits for SV_PLATFORM_ROUTE_CHANGED, a
    /// resume or the next start, and Android's device callbacks are classes that AndroidJavaProxy can't implement, so the
    /// client polls the device list instead, every <see cref="PollSeconds"/> and only while a stream is failed. The first
    /// read is the baseline: what was plugged in before the failure doesn't count as a change.
    /// </summary>
    internal sealed class AudioRouteWatch
    {
        internal const double PollSeconds = 2.0;

        // android.media.AudioDeviceInfo.TYPE_*
        private const int TypeWiredHeadset = 3;
        private const int TypeWiredHeadphones = 4;
        private const int TypeBluetoothSco = 7;
        private const int TypeBluetoothA2dp = 8;
        private const int TypeUsbDevice = 11;
        private const int TypeUsbAccessory = 12;
        private const int TypeUsbHeadset = 22;
        private const int TypeHearingAid = 23;
        private const int TypeBleHeadset = 26;
        private const int TypeBleSpeaker = 27;
        private const int TypeBleBroadcast = 30;

        private readonly IVoicePlatform _platform;
        private List<PlatformAudioDevice> _baseline = new List<PlatformAudioDevice>(16);
        private List<PlatformAudioDevice> _current = new List<PlatformAudioDevice>(16);
        private bool _watching;
        private bool _hasBaseline;
        private double _nextPoll;

        public AudioRouteWatch(IVoicePlatform platform)
        {
            _platform = platform;
        }

        /// <summary>Nothing is failed any more: the next failure reads at once and takes a new baseline.</summary>
        public void Stop()
        {
            _watching = false;
            _hasBaseline = false;
        }

        /// <summary>Call every frame while a stream is failed. True once per change of the device list, with the SV_ROUTE_*
        /// value to report in <paramref name="route"/>; a list that can't be read counts as no change.</summary>
        public bool Poll(double now, out int route)
        {
            route = Svv.RouteSpeaker;
            if (!_watching)
            {
                _watching = true;
                _nextPoll = now;
            }
            if (now < _nextPoll) return false;
            _nextPoll = now + PollSeconds;
            _current.Clear();
            if (!_platform.TryGetAudioDevices(_current)) return false;
            bool changed = _hasBaseline && !SameDevices(_current, _baseline);
            if (changed) route = RouteFor(_current, _baseline);
            var previous = _baseline;
            _baseline = _current;
            _current = previous;
            _hasBaseline = true;
            return changed;
        }

        /// <summary>The route to report for a changed list: the best of what appeared (wired, then Bluetooth, then USB).
        /// When nothing routable appeared (only a removal, or a device with no SV_ROUTE_* of its own), the best of what is
        /// connected now, and the built-in speaker when that is nothing either.</summary>
        internal static int RouteFor(List<PlatformAudioDevice> current, List<PlatformAudioDevice> baseline)
        {
            int route = BestRoute(current, baseline);
            if (route < 0) route = BestRoute(current, null);
            return route < 0 ? Svv.RouteSpeaker : route;
        }

        private static int BestRoute(List<PlatformAudioDevice> devices, List<PlatformAudioDevice> except)
        {
            bool wired = false, bluetooth = false, usb = false;
            for (int i = 0; i < devices.Count; i++)
            {
                if (except != null && Contains(except, devices[i])) continue;
                switch (devices[i].Type)
                {
                    case TypeWiredHeadset:
                    case TypeWiredHeadphones:
                        wired = true;
                        break;
                    case TypeBluetoothSco:
                    case TypeBluetoothA2dp:
                    case TypeHearingAid:
                    case TypeBleHeadset:
                    case TypeBleSpeaker:
                    case TypeBleBroadcast:
                        bluetooth = true;
                        break;
                    case TypeUsbDevice:
                    case TypeUsbAccessory:
                    case TypeUsbHeadset:
                        usb = true;
                        break;
                }
            }
            if (wired) return Svv.RouteWiredHeadset;
            if (bluetooth) return Svv.RouteBluetooth;
            if (usb) return Svv.RouteUsb;
            return -1;
        }

        private static bool SameDevices(List<PlatformAudioDevice> a, List<PlatformAudioDevice> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!Contains(b, a[i])) return false;
            return true;
        }

        private static bool Contains(List<PlatformAudioDevice> list, PlatformAudioDevice device)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Id == device.Id && list[i].Type == device.Type) return true;
            return false;
        }
    }
}
