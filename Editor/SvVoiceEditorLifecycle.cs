using SplatterVault.Voice.Unity;
using UnityEditor;

namespace SplatterVault.Voice.Editor
{
    /// <summary>
    /// Keeps native voice threads from outliving the managed side in the Editor.
    /// A loaded native plug-in can't be unloaded until the Editor restarts, and native threads that survive a
    /// domain reload can crash it, so every thread and stream is stopped (svvoice shutdown, synchronous and
    /// idempotent) before an assembly reload, on leaving Play Mode and on quit.
    /// Nothing here loads the native library: it is touched only if voice already ran in this Editor session.
    /// </summary>
    [InitializeOnLoad]
    internal static class SvVoiceEditorLifecycle
    {
        static SvVoiceEditorLifecycle()
        {
            MainThread.CaptureFromEditor();
            SvVoiceEditorBridge.AudioMasterMute = () => EditorUtility.audioMasterMute;
            SvVoiceEditorBridge.EditorPaused = EditorApplication.isPaused;

            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.pauseStateChanged += OnPauseStateChanged;
            EditorApplication.quitting += OnQuitting;
        }

        private static void OnBeforeAssemblyReload()
        {
            SvVoice.ShutdownForHost("assembly reload");
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingPlayMode)
                SvVoice.ShutdownForHost("leaving play mode");
        }

        private static void OnPauseStateChanged(PauseState state)
        {
            bool paused = state == PauseState.Paused;
            SvVoiceEditorBridge.EditorPaused = paused;
            // Update() stops while paused, so the pause reaches native output directly.
            SvVoice.HostPausedChanged(paused);
        }

        private static void OnQuitting()
        {
            SvVoice.ShutdownForHost("editor quitting");
        }
    }
}
