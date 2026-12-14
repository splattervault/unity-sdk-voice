using System.Diagnostics;
using UnityEngine;

namespace SplatterVault.Voice
{
    /// <summary>
    /// Echo-reference fallback: copies the final listener mix to the native echo canceller from
    /// OnAudioFilterRead. Added automatically to the AudioListener when the native mixer effect isn't feeding the
    /// canceller (or EchoReference is ListenerTap). Exactly one native call per block; no allocation, locks or Unity
    /// API on the audio thread. Managed code on the audio thread can stall on garbage collection, which is why the
    /// native mixer effect ("SvVoice Echo Reference" at the end of the root mixer group) is preferred.
    /// </summary>
    [AddComponentMenu("SplatterVault/Voice Listener Tap")]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AudioListener))]
    public sealed class SvVoiceListenerTap : MonoBehaviour
    {
        /// <summary>Set on the main thread by the runner; read on the audio thread.</summary>
        internal static volatile bool Live;

        private const int NoResult = 1; // sv_result values are 0 or negative

        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
        private ulong _samplePos;
        private long _lastCallTicks;
        private float _maxGapMs;
        // Last sv_push_game_reference result, written on the audio thread and read in Update. At an output rate the
        // reference path doesn't support (44.1 kHz until the resampler ships) every block returns SV_ERR_UNSUPPORTED.
        private volatile int _lastResult = NoResult;
        private int _reportedResult = NoResult;

        private void Update()
        {
            var c = SvVoice.ClientOrNull;
            if (_maxGapMs > 0f)
            {
                c?.ReportAudioThreadGap(_maxGapMs);
                _maxGapMs = 0f;
            }
            int r = _lastResult;
            if (r != _reportedResult && c != null)
            {
                _reportedResult = r;
                c.ReportListenerTapResult(r, Unity.SvVoiceRunner.OutputSampleRate);
            }
        }

        private unsafe void OnAudioFilterRead(float[] data, int channels)
        {
            long now = Stopwatch.GetTimestamp();
            long last = _lastCallTicks;
            _lastCallTicks = now;
            if (last != 0)
            {
                float gap = (float)((now - last) * TicksToMs);
                if (gap > _maxGapMs) _maxGapMs = gap;
            }

            if (!Live || channels <= 0) return;
            uint h = SvVoice.AudioHandle;
            var native = SvVoice.NativeForAudio;
            if (h == 0 || native == null) return;

            int frames = data.Length / channels;
            int rate = Unity.SvVoiceRunner.OutputSampleRate;
            // When this block reaches the speaker: now + Unity's mixer buffering (OS output latency excluded).
            long present = native.NowNs() +
                           (long)Unity.SvVoiceRunner.DspBufferLength * Unity.SvVoiceRunner.DspBufferCount * 1000000000L / (rate > 0 ? rate : 48000);
            int r;
            fixed (float* p = data)
                r = native.PushGameReference(h, p, frames, channels, rate, _samplePos, present);
            _lastResult = r;
            _samplePos += (ulong)frames; // Unity's DSP sample counter for this listener, continuous by construction
        }
    }
}
