using System;
using System.Diagnostics;

namespace SplatterVault.Voice
{
    /// <summary>
    /// Keeps a type or member through IL2CPP stripping. UnityLinker honours any attribute named
    /// PreserveAttribute, so the engine-free core does not need UnityEngine.Scripting.
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Struct |
                    AttributeTargets.Method | AttributeTargets.Constructor | AttributeTargets.Field |
                    AttributeTargets.Property | AttributeTargets.Enum | AttributeTargets.Interface,
        Inherited = false)]
    internal sealed class PreserveAttribute : Attribute { }
}

namespace SplatterVault.Voice.Core
{
    /// <summary>Time source; tests drive a manual clock.</summary>
    internal interface IVoiceClock
    {
        DateTime UtcNow { get; }
        /// <summary>Monotonic seconds since an arbitrary origin.</summary>
        double MonotonicSeconds { get; }
    }

    internal sealed class SystemVoiceClock : IVoiceClock
    {
        private static readonly double TickSeconds = 1.0 / Stopwatch.Frequency;
        public DateTime UtcNow => DateTime.UtcNow;
        public double MonotonicSeconds => Stopwatch.GetTimestamp() * TickSeconds;
    }

    internal sealed class VoiceLog
    {
        private readonly Action<SvVoiceLogLevel, string> _sink;
        private readonly SvVoiceLogLevel _min;

        public VoiceLog(Action<SvVoiceLogLevel, string> sink, SvVoiceLogLevel min)
        {
            _sink = sink;
            _min = min;
        }

        public static readonly VoiceLog Silent = new VoiceLog(null, SvVoiceLogLevel.Error);

        public bool Enabled(SvVoiceLogLevel level) => _sink != null && level >= _min;

        public void Write(SvVoiceLogLevel level, string message)
        {
            if (!Enabled(level)) return;
            try { _sink(level, "[SvVoice] " + Redact(message)); }
            catch { /* a throwing log sink must never break voice */ }
        }

        public void Debug(string m) => Write(SvVoiceLogLevel.Debug, m);
        public void Info(string m) => Write(SvVoiceLogLevel.Info, m);
        public void Warn(string m) => Write(SvVoiceLogLevel.Warning, m);
        public void Error(string m) => Write(SvVoiceLogLevel.Error, m);

        /// <summary>Masks svv1./svt1. secrets if one ever reaches a log line.</summary>
        internal static string Redact(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            int i = IndexOfSecret(s, 0);
            if (i < 0) return s;
            var sb = new System.Text.StringBuilder(s.Length);
            int from = 0;
            while (i >= 0)
            {
                sb.Append(s, from, i - from).Append(s, i, 5).Append("***");
                int j = i + 5;
                while (j < s.Length && IsB64Url(s[j])) j++;
                from = j;
                i = IndexOfSecret(s, from);
            }
            sb.Append(s, from, s.Length - from);
            return sb.ToString();
        }

        private static int IndexOfSecret(string s, int from)
        {
            int a = s.IndexOf("svv1.", from, StringComparison.Ordinal);
            int b = s.IndexOf("svt1.", from, StringComparison.Ordinal);
            if (a < 0) return b;
            if (b < 0) return a;
            return Math.Min(a, b);
        }

        private static bool IsB64Url(char c) =>
            (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
    }
}
