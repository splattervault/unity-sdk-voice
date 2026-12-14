using System;
using SplatterVault.Voice.Native;

namespace SplatterVault.Voice.Core
{
    /// <summary>A pose in Unity world space (left-handed, +Y up, +Z forward, metres). Engine-free mirror of
    /// Transform.position/rotation so packing is testable without UnityEngine.</summary>
    internal struct PoseInput
    {
        public float Px, Py, Pz;
        public float Rx, Ry, Rz, Rw;

        public static PoseInput Identity => new PoseInput { Rw = 1f };

        public PoseInput(float px, float py, float pz, float rx, float ry, float rz, float rw)
        {
            Px = px; Py = py; Pz = pz;
            Rx = rx; Ry = ry; Rz = rz; Rw = rw;
        }
    }

    internal struct SpeakerInput
    {
        public ushort Member;
        public float Px, Py, Pz;
        /// <summary>No spatialization or distance attenuation (radio: speaker shares no proximity channel).</summary>
        public bool Flat;
    }

    /// <summary>
    /// Packs the listener and speaker poses into preallocated sv_pose / sv_speaker_pose buffers once a frame.
    /// No allocation in steady state. Invalid numbers are dropped (the speaker is then rendered centred),
    /// rotations are normalized, and above SV_MAX_SPEAKER_POSES the nearest speakers win.
    /// </summary>
    internal sealed class PosePacker
    {
        private readonly SvvSpeakerPose[] _out = new SvvSpeakerPose[Svv.MaxSpeakerPoses];
        private SpeakerInput[] _candidates = new SpeakerInput[Svv.MaxSpeakerPoses];
        private float[] _dist = new float[Svv.MaxSpeakerPoses];
        private int _candidateCount;
        private SvvPose _listener;
        private bool _listenerValid;

        public float MinDistance = 1f;
        public float MaxDistance = 25f;

        public SvvSpeakerPose[] Speakers => _out;
        public int SpeakerCount { get; private set; }
        public bool ListenerValid => _listenerValid;
        public ref SvvPose Listener => ref _listener;

        public void Begin()
        {
            _candidateCount = 0;
            SpeakerCount = 0;
            _listenerValid = false;
        }

        public unsafe bool SetListener(PoseInput p, long timeNs)
        {
            _listenerValid = false;
            if (!Finite(p.Px) || !Finite(p.Py) || !Finite(p.Pz)) return false;
            float rx = p.Rx, ry = p.Ry, rz = p.Rz, rw = p.Rw;
            if (!Finite(rx) || !Finite(ry) || !Finite(rz) || !Finite(rw)) { rx = ry = rz = 0f; rw = 1f; }
            float n = (float)Math.Sqrt(rx * rx + ry * ry + rz * rz + rw * rw);
            if (n < 1e-6f) { rx = ry = rz = 0f; rw = 1f; }
            else if (Math.Abs(n - 1f) > 1e-4f) { rx /= n; ry /= n; rz /= n; rw /= n; }

            _listener.time_ns = timeNs;
            _listener.flags = 0;
            fixed (float* pos = _listener.position)
            {
                pos[0] = p.Px; pos[1] = p.Py; pos[2] = p.Pz;
            }
            fixed (float* rot = _listener.rotation)
            {
                rot[0] = rx; rot[1] = ry; rot[2] = rz; rot[3] = rw;
            }
            _listenerValid = true;
            return true;
        }

        public void AddSpeaker(SpeakerInput s)
        {
            if (s.Member == Svv.MemberNone || s.Member == Svv.MemberSelf) return;
            if (!Finite(s.Px) || !Finite(s.Py) || !Finite(s.Pz)) return;
            for (int i = 0; i < _candidateCount; i++)
                if (_candidates[i].Member == s.Member) { _candidates[i] = s; return; } // last binding wins
            if (_candidateCount == _candidates.Length)
            {
                Array.Resize(ref _candidates, _candidates.Length * 2);
                Array.Resize(ref _dist, _dist.Length * 2);
            }
            _candidates[_candidateCount++] = s;
        }

        /// <summary>Selects and writes the speaker records. Returns the count to pass to sv_set_speaker_poses.</summary>
        public unsafe int Finish()
        {
            int n = _candidateCount;
            if (n > Svv.MaxSpeakerPoses)
            {
                float lx = 0, ly = 0, lz = 0;
                if (_listenerValid)
                    fixed (float* pos = _listener.position) { lx = pos[0]; ly = pos[1]; lz = pos[2]; }
                for (int i = 0; i < n; i++)
                {
                    var c = _candidates[i];
                    float dx = c.Px - lx, dy = c.Py - ly, dz = c.Pz - lz;
                    _dist[i] = c.Flat ? float.MaxValue : dx * dx + dy * dy + dz * dz; // flat speakers need no pose
                }
                // partial selection: the nearest MaxSpeakerPoses move to the front
                for (int i = 0; i < Svv.MaxSpeakerPoses; i++)
                {
                    int best = i;
                    for (int j = i + 1; j < n; j++)
                        if (_dist[j] < _dist[best]) best = j;
                    if (best != i)
                    {
                        var tc = _candidates[i]; _candidates[i] = _candidates[best]; _candidates[best] = tc;
                        float td = _dist[i]; _dist[i] = _dist[best]; _dist[best] = td;
                    }
                }
                n = Svv.MaxSpeakerPoses;
            }

            for (int i = 0; i < n; i++)
            {
                var c = _candidates[i];
                ref var o = ref _out[i];
                o.member = c.Member;
                o.flags = (ushort)(c.Flat ? Svv.SpeakerFlat : Svv.SpeakerPoseValid);
                fixed (float* pos = o.position) { pos[0] = c.Px; pos[1] = c.Py; pos[2] = c.Pz; }
                o.min_distance = MinDistance > 0 ? MinDistance : 0f;
                o.max_distance = MaxDistance > 0 ? MaxDistance : 0f;
                o.occlusion = 0f;
                o.reserved = 0;
            }
            SpeakerCount = n;
            return n;
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
