using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SplatterVault.Voice.Native;

namespace SplatterVault.Voice.Core
{
    /// <summary>
    /// A native client handle as C# holds it: the header's opaque uint32 (table index + native generation)
    /// plus the C# epoch it was created in. Every sv_shutdown_all bumps the epoch, so a handle kept across a
    /// shutdown (Editor play-mode exit, assembly reload, Enter Play Mode without domain reload) is refused in
    /// C# before it reaches native code; native code checks its own generation as well.
    /// </summary>
    internal readonly struct SvvClientHandle : IEquatable<SvvClientHandle>
    {
        public SvvClientHandle(uint value, int epoch)
        {
            Value = value;
            Epoch = epoch;
        }

        public readonly uint Value;
        public readonly int Epoch;
        public bool IsNull => Value == 0;

        /// <summary>The header packs a table index and a generation into 32 bits; the split is native-private.
        /// Exposed for diagnostics only.</summary>
        public override string ToString() => IsNull ? "client(null)" : $"client(0x{Value:x8}, epoch {Epoch})";

        public bool Equals(SvvClientHandle o) => Value == o.Value && Epoch == o.Epoch;
        public override bool Equals(object obj) => obj is SvvClientHandle h && Equals(h);
        public override int GetHashCode() => (int)Value ^ (Epoch * 397);
        public static readonly SvvClientHandle Null = default;
    }

    /// <summary>What sv_get_build_info reported.</summary>
    internal sealed class NativeBuild
    {
        public int AbiVersion;
        /// <summary>SV_VOICE_ABI_MINOR of the binary: 0 when it predates sv_get_abi_minor.</summary>
        public int AbiMinor;
        public int ProtocolVersion;
        public uint Features;
        public string Version;
        public string GitSha;
        public string Target;
        public string Compiler;

        public bool Has(uint feature) => (Features & feature) == feature;
        public override string ToString() => $"svvoice {Version} ({Target}, {GitSha}, abi {AbiVersion}.{AbiMinor}, features 0x{Features:x})";
    }

    /// <summary>
    /// Loads and checks the native library once per process, owns client creation and the epoch.
    /// The library is touched only on first use (never from InitializeOnLoad), so the Editor doesn't lock
    /// svvoice.dll in projects that never run voice.
    /// </summary>
    internal sealed class NativeHost
    {
        private readonly ISvvNative _native;
        private readonly bool _platformSupported;
        private readonly bool _isEditor;
        private readonly bool _allowTestModes;
        private readonly string _expectedVersion;
        private readonly string _expectedGitSha;
        private readonly VoiceLog _log;
        private int _epoch = 1;
        private bool _attempted;
        private NativeBuild _build;
        private SvVoiceError _loadError;
        private readonly List<string> _warnings = new List<string>();

        /// <param name="allowTestModes">Accept a binary built with SV_FEATURE_TEST_MODES (loopback transport, in-process
        /// test relay). True only in the Editor and development builds; default: isEditor.</param>
        public NativeHost(ISvvNative native, bool platformSupported, bool isEditor, string expectedVersion,
            string expectedGitSha, VoiceLog log, bool? allowTestModes = null)
        {
            _native = native;
            _platformSupported = platformSupported;
            _isEditor = isEditor;
            _allowTestModes = allowTestModes ?? isEditor;
            _expectedVersion = expectedVersion;
            _expectedGitSha = expectedGitSha;
            _log = log ?? VoiceLog.Silent;
        }

        public ISvvNative Native => _native;
        public int Epoch => _epoch;
        public bool Loaded => _build != null;
        /// <summary>True once the library was successfully loaded in this process (so shutdown must call it).</summary>
        public bool EverLoaded => _build != null;
        public NativeBuild Build => _build;
        /// <summary>The loaded binary's ABI minor (0 before load or for a minor-0 binary).</summary>
        public int AbiMinor => _build?.AbiMinor ?? 0;
        public SvVoiceError LoadError => _loadError;
        public IReadOnlyList<string> Warnings => _warnings;

        public bool IsLive(SvvClientHandle h) => !h.IsNull && h.Epoch == _epoch && _build != null;

        /// <summary>Loads and validates once. Returns null on success, else the (cached) native_load_failed error.</summary>
        public SvVoiceError EnsureLoaded()
        {
            if (_build != null) return null;
            if (_attempted) return _loadError;
            _attempted = true;
            _loadError = TryLoad();
            if (_loadError != null) _log.Error(_loadError.ToString());
            else
            {
                _log.Info("loaded " + _build);
                // In the Editor the library outlives managed domains: stop anything a previous domain left running.
                if (_isEditor)
                {
                    try { _native.ShutdownAll(); }
                    catch (Exception e) { _log.Warn("sv_shutdown_all at load threw " + e.GetType().Name); }
                }
            }
            foreach (var w in _warnings) _log.Warn(w);
            return _loadError;
        }

        private SvVoiceError TryLoad()
        {
            string restart = _isEditor ? " If you just added or updated the plug-in, restart the Unity Editor (a loaded native plug-in can't be replaced)." : "";
            if (!_platformSupported)
                return Fail("SplatterVault Voice has no native library for this platform (supported: Android arm64, Windows x64).");

            int abi;
            try
            {
                abi = _native.GetAbiVersion();
            }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException ||
                                      e is BadImageFormatException || e is TypeLoadException ||
                                      e is MarshalDirectiveException)
            {
                return Fail("Native voice library not found or not loadable (" + e.GetType().Name + "). Expected " +
                            "Plugins/Android/arm64-v8a/libsvvoice.so or Plugins/x86_64/svvoice.dll." + restart);
            }

            if (abi != Svv.AbiVersion)
                return Fail($"Native voice library ABI {abi} doesn't match this package (expects {Svv.AbiVersion}). " +
                            "Update the package and the plug-in together." + restart);

            // Additive features within ABI 1. A minor-0 binary has no sv_get_abi_minor export: that is not an error,
            // the minor-1 features (mixer-effect routing, host telemetry, permission forwarding) just stay off.
            int minor;
            try
            {
                minor = Math.Max(0, _native.GetAbiMinor());
            }
            catch (EntryPointNotFoundException)
            {
                minor = 0;
            }

            var info = new SvvBuildInfo { struct_size = (uint)Marshal.SizeOf<SvvBuildInfo>() };
            int r = _native.GetBuildInfo(ref info);
            if (r != Svv.Ok) return Fail("sv_get_build_info failed: " + r);
            var build = ReadBuild(ref info);
            build.AbiMinor = minor;
            if (minor >= 1)
            {
                try
                {
                    string sha = _native.GetGitSha();
                    if (!string.IsNullOrEmpty(sha)) build.GitSha = sha;
                }
                catch (EntryPointNotFoundException) { /* keep sv_build_info.git_sha */ }
            }

            // A minor-0 binary knows only the first 64 bytes of sv_struct_sizes: never ask it for more.
            var sizes = new SvvStructSizes
            {
                struct_size = (uint)(minor >= 1 ? Marshal.SizeOf<SvvStructSizes>() : Svv.SizeStructSizesMinor0),
            };
            r = _native.GetStructSizes(ref sizes);
            if (r != Svv.Ok) return Fail("sv_get_struct_sizes failed: " + r);
            string mismatch = CompareStructSizes(ref sizes, minor);
            if (mismatch != null)
                return Fail("Native struct layout differs from the package (" + mismatch + ")." + restart);

            // Test modes (loopback transport, in-process test relay, sv_test_relay_*) never ship in a player.
            // SV_FEATURE_TEST_MODES is set exactly when the binary was compiled with SV_ENABLE_TEST_MODES.
            if (build.Has(Svv.FeatureTestModes))
            {
                if (!_allowTestModes)
                    return Fail("This svvoice build has test modes compiled in (loopback transport and in-process test relay) " +
                                "and must not ship in a player. Use a release build of the plug-in (built with TEST_MODES=0).");
                _warnings.Add("This svvoice build has test modes compiled in; it is accepted only in the Editor and development builds.");
            }
            if (minor < Svv.AbiMinor)
                _warnings.Add($"Native voice library is ABI 1.{minor}; this package is built for 1.{Svv.AbiMinor}, so these stay off: " +
                              FeaturesMissingBelow(minor) + ". Update the plug-in." + restart);

            if (!string.IsNullOrEmpty(_expectedGitSha) && !string.Equals(build.GitSha, _expectedGitSha, StringComparison.OrdinalIgnoreCase))
                _warnings.Add($"Native voice library build {build.GitSha} differs from the build this package was released with ({_expectedGitSha})." + restart);
            else if (!string.IsNullOrEmpty(_expectedVersion) && build.Version != _expectedVersion)
                _warnings.Add($"Native voice library version {build.Version} differs from the package's expected {_expectedVersion}." + restart);
            if (!build.Has(Svv.FeatureSodium))
                _warnings.Add("This svvoice build has no libsodium (test build): it can't reach real relays.");
            if (build.Has(Svv.FeatureTestCodec))
                _warnings.Add("This svvoice build uses the test codec, not Opus.");

            _build = build;
            return null;
        }

        private static SvVoiceError Fail(string message) =>
            new SvVoiceError(SvVoiceErrorCodes.NativeLoadFailed, message, isFatal: true);

        /// <summary>What an older ABI-1 binary can't do (major 1 is required; every minor of it loads and degrades).</summary>
        internal static string FeaturesMissingBelow(int minor)
        {
            var off = new List<string>();
            if (minor < 1) off.Add("mixer-effect echo reference, host telemetry, microphone-permission forwarding");
            if (minor < Svv.MinorNativeRequestSigning) off.Add("native request signing and server-time token expiry");
            if (minor < Svv.MinorPlatformDevices)
                off.Add("audio-device statistics and event reasons, the Windows loopback echo reference, headset-off handling " +
                        "separate from app pause, and the device list before connecting");
            return string.Join(", ", off);
        }

        private static unsafe NativeBuild ReadBuild(ref SvvBuildInfo info)
        {
            var b = new NativeBuild
            {
                AbiVersion = (int)info.abi_version,
                ProtocolVersion = (int)info.protocol_version,
                Features = info.features,
            };
            fixed (byte* v = info.version) b.Version = Utf8.FromFixed(v, 32);
            fixed (byte* g = info.git_sha) b.GitSha = Utf8.FromFixed(g, 48);
            fixed (byte* t = info.target) b.Target = Utf8.FromFixed(t, 32);
            fixed (byte* c = info.compiler) b.Compiler = Utf8.FromFixed(c, 48);
            return b;
        }

        /// <summary>Null when every size the binary reports equals Marshal.SizeOf of our mirror. The minor-1 sizes are
        /// required from a minor-1 binary and checked from any binary that reports them (a minor-0 one leaves them 0).</summary>
        internal static string CompareStructSizes(ref SvvStructSizes s, int abiMinor = Svv.AbiMinor)
        {
            var bad = new List<string>();
            void Check(string name, uint native, int managed)
            {
                if (native != (uint)managed) bad.Add($"{name}: native {native}, managed {managed}");
            }
            Check("sv_build_info", s.build_info, Marshal.SizeOf<SvvBuildInfo>());
            Check("sv_client_config", s.client_config, Marshal.SizeOf<SvvClientConfig>());
            Check("sv_audio_config", s.audio_config, Marshal.SizeOf<SvvAudioConfig>());
            Check("sv_connect_params", s.connect_params, Marshal.SizeOf<SvvConnectParams>());
            Check("sv_channel_info", s.channel_info, Marshal.SizeOf<SvvChannelInfo>());
            Check("sv_pose", s.pose, Marshal.SizeOf<SvvPose>());
            Check("sv_speaker_pose", s.speaker_pose, Marshal.SizeOf<SvvSpeakerPose>());
            Check("sv_event", s.@event, Marshal.SizeOf<SvvEvent>());
            Check("sv_stats", s.stats, Marshal.SizeOf<SvvStats>());
            Check("sv_participant", s.participant, Marshal.SizeOf<SvvParticipant>());
            Check("sv_pull_info", s.pull_info, Marshal.SizeOf<SvvPullInfo>());
            Check("sv_device_info", s.device_info, Marshal.SizeOf<SvvDeviceInfo>());
            Check("sv_test_relay_config", s.test_relay_config, Marshal.SizeOf<SvvTestRelayConfig>());
            Check("sv_test_relay_info", s.test_relay_info, Marshal.SizeOf<SvvTestRelayInfo>());
            Check("sv_test_token_params", s.test_token_params, Marshal.SizeOf<SvvTestTokenParams>());
            if (abiMinor >= 1 || s.host_telemetry != 0)
                Check("sv_host_telemetry", s.host_telemetry, Marshal.SizeOf<SvvHostTelemetry>());
            if (abiMinor >= 1 || s.reference_status != 0)
                Check("sv_reference_status", s.reference_status, Marshal.SizeOf<SvvReferenceStatus>());
            return bad.Count == 0 ? null : string.Join("; ", bad);
        }

        /// <summary>Creates a native client in the current epoch. Throws SvVoiceException on failure.</summary>
        public SvvClientHandle CreateClient(bool editorWatchdog)
        {
            var err = EnsureLoaded();
            if (err != null) throw new SvVoiceException(err);
            var cfg = new SvvClientConfig
            {
                struct_size = (uint)Marshal.SizeOf<SvvClientConfig>(),
                abi_version = Svv.AbiVersion,
                flags = editorWatchdog ? Svv.ClientFlagEditorWatchdog : 0u,
            };
            int r = _native.Create(ref cfg, out uint value);
            if (r != Svv.Ok || value == 0)
                throw new SvVoiceException(NativeErrors.ToError(r, "sv_create", _native));
            return new SvvClientHandle(value, _epoch);
        }

        /// <summary>Destroys a client if it is still live; stale handles are ignored.</summary>
        public void Destroy(SvvClientHandle h)
        {
            if (!IsLive(h)) return;
            int r = _native.Destroy(h.Value);
            if (r != Svv.Ok && r != Svv.ErrInvalidHandle)
                _log.Warn("sv_destroy: " + _native.ResultName(r));
        }

        /// <summary>Stops every native thread (sv_shutdown_all) if the library was ever loaded, and starts a new
        /// epoch so every handle created before is refused. Safe to call any number of times.</summary>
        public void ShutdownAll()
        {
            if (_build == null) return; // never loaded: nothing native to stop, and don't load it now
            try
            {
                int r = _native.ShutdownAll();
                if (r != Svv.Ok) _log.Warn("sv_shutdown_all: " + r);
            }
            catch (Exception e)
            {
                _log.Warn("sv_shutdown_all threw " + e.GetType().Name);
            }
            _epoch++;
        }
    }
}
