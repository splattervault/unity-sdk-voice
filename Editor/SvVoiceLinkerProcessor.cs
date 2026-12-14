using System.IO;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.UnityLinker;

namespace SplatterVault.Voice.Editor
{
    /// <summary>
    /// Unity 2021.3 ignores link.xml files inside packages ("You can't include a link.xml file in a package"),
    /// so the package hands its link.xml to UnityLinker here. It keeps the Newtonsoft wire DTOs and
    /// anything reached only by reflection.
    /// </summary>
    internal sealed class SvVoiceLinkerProcessor : IUnityLinkerProcessor
    {
        public int callbackOrder => 0;

        public string GenerateAdditionalLinkXmlFile(BuildReport report, UnityLinkerBuildPipelineData data)
        {
            string packaged = SvVoicePackagePaths.Resolve("Editor/link.xml");
            if (packaged != null && File.Exists(packaged))
                return packaged;

            // Fallback (unexpected install layout): write the same rules into Library/.
            string dir = Path.GetFullPath(Path.Combine("Library", "SplatterVault.Voice"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "link.xml");
            File.WriteAllText(path, SvVoiceEditorRules.FallbackLinkXml);
            return path;
        }

#if !UNITY_2021_2_OR_NEWER
        public void OnBeforeRun(BuildReport report, UnityLinkerBuildPipelineData data) { }
        public void OnAfterRun(BuildReport report, UnityLinkerBuildPipelineData data) { }
#endif
    }

    internal static class SvVoicePackagePaths
    {
        internal const string PackageName = "com.splattervault.sdk.voice";

        /// <summary>Absolute path of a file inside this package, for any install mode (embedded, git, registry, tarball).</summary>
        internal static string Resolve(string relative)
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(SvVoicePackagePaths).Assembly);
            if (info != null && !string.IsNullOrEmpty(info.resolvedPath))
                return Path.Combine(info.resolvedPath, relative);
            string embedded = Path.GetFullPath(Path.Combine("Packages", PackageName, relative));
            return File.Exists(embedded) ? embedded : null;
        }
    }
}
