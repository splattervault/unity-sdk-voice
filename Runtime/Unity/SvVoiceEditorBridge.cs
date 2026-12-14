using System;

namespace SplatterVault.Voice.Unity
{
    /// <summary>
    /// Editor-only hooks, set by the SplatterVault.Voice.Editor assembly through InternalsVisibleTo.
    /// Player builds leave them null. Nothing here touches native code.
    /// </summary>
    internal static class SvVoiceEditorBridge
    {
        /// <summary>Returns UnityEditor.EditorUtility.audioMasterMute (the Game view's mute button).</summary>
        internal static Func<bool> AudioMasterMute;

        /// <summary>True while the Editor is paused (Update stops, so the Editor pushes this directly).</summary>
        internal static volatile bool EditorPaused;

        internal static bool IsEditorMuted
        {
            get
            {
                var f = AudioMasterMute;
                if (f == null) return false;
                try { return f(); } catch (Exception) { return false; }
            }
        }
    }
}
