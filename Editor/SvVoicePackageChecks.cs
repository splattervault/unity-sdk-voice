using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SplatterVault.Voice.Editor
{
    /// <summary>
    /// Once-per-Editor-session checks that need no native code: Dissonance and Vivox probes
    /// (another voice stack in the project means two microphone users and two echo cancellers, which fight).
    /// </summary>
    [InitializeOnLoad]
    internal static class SvVoicePackageChecks
    {
        private const string SessionKey = "SplatterVault.Voice.PackageChecksDone";

        static SvVoicePackageChecks()
        {
            if (Application.isBatchMode || SessionState.GetBool(SessionKey, false)) return;
            SessionState.SetBool(SessionKey, true);
            EditorApplication.delayCall += Run;
        }

        [MenuItem("Tools/SplatterVault/Voice/Run Package Checks")]
        internal static void Run()
        {
            var problems = Collect();
            foreach (var message in problems)
                Debug.LogWarning("[SvVoice] " + message);
            if (problems.Count == 0)
                Debug.Log("[SvVoice] package checks passed");
        }

        internal static List<string> Collect()
        {
            var problems = new List<string>();
            if (DissonancePresent())
                problems.Add("Dissonance is also installed. Run only one voice stack at a time: two microphone users " +
                             "and two echo cancellers fight. Disable Dissonance in scenes that use SplatterVault Voice.");
            if (VivoxPresent())
                problems.Add(SvVoiceEditorRules.VivoxWarning);
            return problems;
        }

        /// <summary>True when Unity's Vivox package is installed or a Vivox assembly or type is loaded.</summary>
        internal static bool VivoxPresent()
        {
            if (UnityEditor.PackageManager.PackageInfo.FindForAssetPath(
                    "Packages/" + SvVoiceEditorRules.VivoxPackage + "/package.json") != null)
                return true;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (SvVoiceEditorRules.IsVivoxAssembly(asm.GetName().Name)) return true;
                    foreach (var type in SvVoiceEditorRules.VivoxTypes)
                        if (asm.GetType(type, false) != null) return true;
                }
                catch (Exception) { /* dynamic or reflection-only assemblies */ }
            }
            return false;
        }

        internal static bool DissonancePresent()
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (asm.GetType("Dissonance.DissonanceComms", false) != null) return true;
                }
                catch (Exception) { /* dynamic or reflection-only assemblies */ }
            }
            return false;
        }
    }
}
