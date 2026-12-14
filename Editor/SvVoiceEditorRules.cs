using System;
using System.Collections.Generic;
using System.Xml;

namespace SplatterVault.Voice.Editor
{
    /// <summary>Unity-free checks used by the Editor hooks (unit-tested without the Editor).</summary>
    internal static class SvVoiceEditorRules
    {
        internal const string VivoxPackage = "com.unity.services.vivox";

        /// <summary>Assemblies of Unity's Vivox package and of the legacy Vivox Unity SDK.</summary>
        internal static readonly string[] VivoxAssemblies = { "Unity.Services.Vivox", "VivoxUnity" };

        /// <summary>Types that mean Vivox is compiled in even when its code lives in Assembly-CSharp (legacy source copies).</summary>
        internal static readonly string[] VivoxTypes = { "Unity.Services.Vivox.VivoxService", "VivoxUnity.Client", "VivoxUnity.ILoginSession" };

        internal const string VivoxWarning =
            "Vivox is also in this project (" + VivoxPackage + " or the legacy VivoxUnity SDK). Run only one voice stack " +
            "at a time: two microphone users and two echo cancellers fight. Disable Vivox wherever SplatterVault Voice runs, " +
            "and remove it once you've migrated.";

        internal static bool IsVivoxAssembly(string assemblyName) =>
            assemblyName != null && Array.IndexOf(VivoxAssemblies, assemblyName) >= 0;

        /// <summary>Same rules as Editor/link.xml, written to Library/ if the package path can't be resolved.</summary>
        internal const string FallbackLinkXml =
            "<linker>\n" +
            "  <assembly fullname=\"SplatterVault.Voice\">\n" +
            "    <namespace fullname=\"SplatterVault.Voice.Wire\" preserve=\"all\"/>\n" +
            "    <namespace fullname=\"SplatterVault.Voice.Native\" preserve=\"all\"/>\n" +
            "  </assembly>\n" +
            "</linker>\n";

        private const string AndroidNs = "http://schemas.android.com/apk/res/android";
        private const string ToolsNs = "http://schemas.android.com/tools";

        /// <summary>Problems in a generated unityLibrary AndroidManifest.xml.</summary>
        internal static List<string> CheckManifest(string manifestXml)
        {
            var problems = new List<string>();
            var doc = new XmlDocument { XmlResolver = null };
            doc.LoadXml(manifestXml);
            var ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("android", AndroidNs);
            ns.AddNamespace("tools", ToolsNs);

            var perms = doc.SelectNodes("/manifest/uses-permission", ns);
            if (perms == null) return problems;
            foreach (XmlElement p in perms)
            {
                string name = p.GetAttribute("name", AndroidNs);
                string node = p.GetAttribute("node", ToolsNs);
                bool removed = string.Equals(node, "remove", StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(node, "removeAll", StringComparison.OrdinalIgnoreCase);
                if (name == "android.permission.RECORD_AUDIO" && removed)
                    problems.Add("Your Android manifest removes RECORD_AUDIO (tools:node=\"remove\"). " +
                                 "Voice will be listen-only: players can hear but never talk.");
                if (name == "android.permission.WAKE_LOCK" && removed)
                    problems.Add("Your Android manifest removes WAKE_LOCK, which the low-latency Wi-Fi lock needs.");
                if ((name == "android.permission.BLUETOOTH" || name == "android.permission.BLUETOOTH_CONNECT") && !removed)
                    problems.Add("The manifest declares " + name + ". SplatterVault Voice never needs it and it can fail " +
                                 "Meta's store review. It is usually added by Unity when code references " +
                                 "UnityEngine.Microphone (for example another voice package).");
            }
            return problems;
        }
    }
}
