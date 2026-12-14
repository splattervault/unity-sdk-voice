using System;
using System.Diagnostics;
using SplatterVault.Voice.Native;
using UnityEngine;

namespace SplatterVault.Voice
{
    /// <summary>
    /// Put one on each avatar. It tells voice where that player's mouth is (both output modes), and in
    /// Unity-mixer mode it plays that player's voice through an AudioSource here, so your spatializer, reverb
    /// zones and mixer effects apply. One native pull per audio block; nothing else runs on the audio thread.
    /// </summary>
    [AddComponentMenu("SplatterVault/Voice Speaker")]
    [DisallowMultipleComponent]
    public sealed class SvVoiceSpeaker : MonoBehaviour
    {
        [Tooltip("The player's participant id (16 hex characters) or your game reference (for example the netcode player id) that your backend put in the grant.")]
        [SerializeField] private string participantIdOrGameRef = "";

        [Tooltip("Where the voice comes from. Defaults to this transform.")]
        [SerializeField] private Transform mouth;

        [Tooltip("Unity-mixer mode: the AudioSource that plays this player's voice. Added automatically when empty.")]
        [SerializeField] private AudioSource audioSource;

        private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;
        private static AudioClip _onesClip;

        private volatile bool _live;
        private volatile int _member = Svv.MemberNone;
        private bool _multiply;
        private float[] _scratch = Array.Empty<float>();
        private long _lastCallTicks;
        private float _maxGapMs;

        /// <summary>Participant id or game reference. Change it when the avatar is reassigned.</summary>
        public string ParticipantIdOrGameRef
        {
            get => participantIdOrGameRef;
            set => participantIdOrGameRef = value ?? "";
        }

        public Transform Mouth
        {
            get => mouth != null ? mouth : transform;
            set => mouth = value;
        }

        internal Vector3 MouthPosition => Mouth.position;

        /// <summary>The roster entry this component is bound to, if that player is in voice.</summary>
        public SvVoiceParticipant Participant => SvVoice.FindParticipant(participantIdOrGameRef);

        public bool IsSpeaking => Participant?.IsSpeaking ?? false;

        private void OnEnable()
        {
            SvVoice.RegisterSpeaker(this);
        }

        private void OnDisable()
        {
            SvVoice.UnregisterSpeaker(this);
            _live = false;
        }

        /// <summary>Main thread, once a frame (from the runner).</summary>
        internal void FrameUpdate(Core.SvVoiceClient c)
        {
            if (_maxGapMs > 0f)
            {
                c?.ReportAudioThreadGap(_maxGapMs);
                _maxGapMs = 0f;
            }
            bool mixer = c != null && c.OutputMode == SvOutputMode.UnityMixer && c.State == SvVoiceState.Connected;
            if (!mixer)
            {
                _live = false;
                return;
            }
            EnsureAudioSource();
            _member = c.ResolveMember(participantIdOrGameRef);
            _live = _member != Svv.MemberNone;
        }

        private void EnsureAudioSource()
        {
            int need = Unity.SvVoiceRunner.DspBufferLength * 8 * 2; // frames × up to 8 channels × headroom
            if (_scratch.Length < need) _scratch = new float[need];   // swapped atomically; the audio thread reads a local copy
            if (audioSource != null && audioSource.isPlaying) return;
            if (audioSource == null) audioSource = GetComponent<AudioSource>();
            if (audioSource == null) audioSource = gameObject.AddComponent<AudioSource>();

            bool hasSpatializer = !string.IsNullOrEmpty(AudioSettings.GetSpatializerPluginName());
            audioSource.playOnAwake = false;
            audioSource.loop = true;
            audioSource.spatialBlend = 1f;
            audioSource.spatialize = hasSpatializer;
            audioSource.spatializePostEffects = hasSpatializer;
            // Without a spatializer plug-in, Unity's built-in panner ignores audio made in OnAudioFilterRead, so
            // play an all-ones clip and multiply voice into the panned, attenuated ones.
            _multiply = !hasSpatializer;
            audioSource.clip = _multiply ? OnesClip() : null;
            audioSource.Play();
        }

        private static AudioClip OnesClip()
        {
            if (_onesClip != null) return _onesClip;
            int rate = AudioSettings.outputSampleRate;
            var ones = new float[rate / 10];
            for (int i = 0; i < ones.Length; i++) ones[i] = 1f;
            _onesClip = AudioClip.Create("SvVoiceOnes", ones.Length, 1, rate, false);
            _onesClip.SetData(ones, 0);
            return _onesClip;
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

            bool multiply = _multiply;
            if (!_live || channels <= 0)
            {
                if (multiply) Array.Clear(data, 0, data.Length); // never let the ones clip through
                return;
            }
            uint h = SvVoice.AudioHandle;
            var native = SvVoice.NativeForAudio;
            if (h == 0 || native == null)
            {
                if (multiply) Array.Clear(data, 0, data.Length);
                return;
            }

            int frames = data.Length / channels;
            int rate = Unity.SvVoiceRunner.OutputSampleRate;
            ushort member = (ushort)_member;
            if (!multiply)
            {
                fixed (float* p = data)
                    native.PullSpeaker(h, member, p, frames, channels, rate, 0, null);
                return;
            }

            var scratch = _scratch;
            if (scratch.Length < data.Length)
            {
                Array.Clear(data, 0, data.Length); // DSP buffer grew; the main thread resizes next time
                return;
            }
            int r;
            fixed (float* s = scratch)
                r = native.PullSpeaker(h, member, s, frames, channels, rate, 0, null);
            if (r != 0)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }
            for (int i = 0; i < data.Length; i++) data[i] *= scratch[i];
        }
    }
}
