using System;
using System.Collections.Concurrent;
using System.Threading;
using UnityEngine;

namespace SplatterVault.Voice.Unity
{
    /// <summary>
    /// Main-thread identity and a work queue drained by SvVoiceRunner.Update.
    /// Used for callbacks whose thread Unity does not document (Android permission callbacks,
    /// cancellation registrations).
    /// </summary>
    internal static class MainThread
    {
        private static int _id;
        private static readonly ConcurrentQueue<Action> Queue = new ConcurrentQueue<Action>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Capture()
        {
            _id = Thread.CurrentThread.ManagedThreadId;
            while (Queue.TryDequeue(out _)) { } // Enter Play Mode without domain reload: drop stale work
        }

        /// <summary>Called from the Editor's InitializeOnLoad so Edit-mode callers are recognised too.</summary>
        internal static void CaptureFromEditor()
        {
            if (_id == 0) _id = Thread.CurrentThread.ManagedThreadId;
        }

        public static bool IsCurrent
        {
            get
            {
                if (_id == 0) _id = Thread.CurrentThread.ManagedThreadId; // first caller before any hook ran
                return Thread.CurrentThread.ManagedThreadId == _id;
            }
        }

        public static void Assert(string api)
        {
            if (!IsCurrent)
                throw new InvalidOperationException("SvVoice." + api + " must be called on Unity's main thread");
        }

        public static void Post(Action a)
        {
            if (a == null) return;
            Queue.Enqueue(a);
        }

        /// <summary>Runs queued work. Main thread only.</summary>
        public static void Drain(int max = 64)
        {
            for (int i = 0; i < max && Queue.TryDequeue(out var a); i++)
            {
                try { a(); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }
    }
}
