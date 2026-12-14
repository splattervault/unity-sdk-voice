using System;
using System.Collections.Generic;

namespace SplatterVault.Voice.Core
{
    /// <summary>The relay roster keyed by member index, with a snapshot list rebuilt only on change.</summary>
    internal sealed class Roster
    {
        private readonly Dictionary<ushort, SvVoiceParticipant> _byMember = new Dictionary<ushort, SvVoiceParticipant>();
        private readonly List<SvVoiceParticipant> _snapshot = new List<SvVoiceParticipant>();
        private IReadOnlyList<SvVoiceParticipant> _readOnly;
        private bool _dirty = true;

        public int Count => _byMember.Count;

        public IReadOnlyList<SvVoiceParticipant> Snapshot
        {
            get
            {
                if (_dirty)
                {
                    _snapshot.Clear();
                    _snapshot.AddRange(_byMember.Values);
                    _snapshot.Sort((a, b) => a.Member.CompareTo(b.Member));
                    _readOnly = _snapshot.ToArray();
                    _dirty = false;
                }
                return _readOnly;
            }
        }

        public void Upsert(SvVoiceParticipant p)
        {
            _byMember[p.Member] = p;
            _dirty = true;
        }

        public bool Remove(ushort member, out SvVoiceParticipant removed)
        {
            if (_byMember.TryGetValue(member, out removed))
            {
                _byMember.Remove(member);
                _dirty = true;
                return true;
            }
            return false;
        }

        public SvVoiceParticipant ByMember(ushort member) =>
            _byMember.TryGetValue(member, out var p) ? p : null;

        /// <summary>Finds by participant id (16 hex, case-insensitive) or, failing that, by game reference.</summary>
        public SvVoiceParticipant Find(string idOrGameRef)
        {
            if (string.IsNullOrEmpty(idOrGameRef)) return null;
            foreach (var p in _byMember.Values)
                if (string.Equals(p.Id, idOrGameRef, StringComparison.OrdinalIgnoreCase)) return p;
            foreach (var p in _byMember.Values)
                if (!string.IsNullOrEmpty(p.GameRef) && string.Equals(p.GameRef, idOrGameRef, StringComparison.Ordinal)) return p;
            return null;
        }

        public void MarkDirty() => _dirty = true;

        public void Clear()
        {
            _byMember.Clear();
            _dirty = true;
        }

        public IEnumerable<SvVoiceParticipant> All => _byMember.Values;
    }

    /// <summary>Who spoke in the last 10 minutes, newest first, for report pickers.</summary>
    internal sealed class RecentSpeakers
    {
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
        private readonly List<SvRecentSpeaker> _items = new List<SvRecentSpeaker>();

        public void Touch(SvVoiceParticipant p, DateTime utcNow)
        {
            if (p == null || p.IsSelf) return;
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].ParticipantId == p.Id)
                {
                    var item = _items[i];
                    item.LastSpokeUtc = utcNow;
                    _items.RemoveAt(i);
                    _items.Insert(0, item);
                    return;
                }
            }
            _items.Insert(0, new SvRecentSpeaker(p.Id, p.DisplayName, p.GameRef, utcNow));
            if (_items.Count > 64) _items.RemoveAt(_items.Count - 1);
        }

        public IReadOnlyList<SvRecentSpeaker> Get(DateTime utcNow)
        {
            _items.RemoveAll(s => utcNow - s.LastSpokeUtc > Window);
            return _items.ToArray();
        }

        public void Clear() => _items.Clear();
    }
}
