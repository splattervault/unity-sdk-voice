using System;
using System.IO;
using UnityEditor.Android;
using UnityEngine;

namespace SplatterVault.Voice.Editor
{
    /// <summary>
    /// Checks the generated Gradle project after Unity writes it. The package's SplatterVaultVoice.aar declares
    /// RECORD_AUDIO, WAKE_LOCK and ACCESS_WIFI_STATE (merged by Gradle later), and never BLUETOOTH.
    /// This catches the project-side ways that goes wrong. It only warns; it never edits the studio's manifest.
    /// </summary>
    internal sealed class SvVoiceAndroidManifestCheck : IPostGenerateGradleAndroidProject
    {
        internal const string AarName = "SplatterVaultVoice.aar";

        public int callbackOrder => 1000;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            try
            {
                string manifest = Path.Combine(path, "src", "main", "AndroidManifest.xml");
                if (File.Exists(manifest))
                    foreach (var w in SvVoiceEditorRules.CheckManifest(File.ReadAllText(manifest)))
                        Debug.LogWarning("[SvVoice] " + w);

                string libs = Path.Combine(path, "libs");
                if (!Directory.Exists(libs) || !File.Exists(Path.Combine(libs, AarName)))
                    Debug.LogWarning("[SvVoice] " + AarName + " was not copied into the Gradle project, so RECORD_AUDIO " +
                                     "may be missing from the app. Check the AAR's import settings (Android enabled).");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SvVoice] Android manifest check skipped: " + e.Message);
            }
        }
    }
}
