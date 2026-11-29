using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Lockstep.View.Editor
{
    /// <summary>
    /// Ships the level files with a player build. Assets/Levels stays the only source (the tests
    /// and the dotnet CLI read it there); just before a build it is copied to
    /// Assets/StreamingAssets/Levels, which Unity copies into the player as-is, and removed after.
    /// The copy is git-ignored in case a build is interrupted before the cleanup runs.
    /// </summary>
    sealed class LevelsBuildStep : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        const string Source = "Assets/Levels";
        const string StreamingRoot = "Assets/StreamingAssets";
        const string Target = StreamingRoot + "/Levels";

        public int callbackOrder => 0;

        /// <summary>Same name as Lockstep.Playback.Campaign.FileName (this assembly doesn't reference Playback).</summary>
        const string CampaignFile = "campaign.cfg";

        public void OnPreprocessBuild(BuildReport report)
        {
            RemoveCopy();
            Directory.CreateDirectory(Target);
            int count = 0;
            foreach (string file in Directory.GetFiles(Source, "*.txt"))
            {
                File.Copy(file, Path.Combine(Target, Path.GetFileName(file)), true);
                count++;
            }
            // The campaign (chapter order and unlock rules) ships beside the levels.
            string campaign = Path.Combine(Source, CampaignFile);
            if (File.Exists(campaign)) File.Copy(campaign, Path.Combine(Target, CampaignFile), true);
            AssetDatabase.Refresh();
            Debug.Log("Lockstep: copied " + count + " level files to " + Target + " for the build.");

            // OnPostprocessBuild is skipped when a build fails, so also clean up on the editor's
            // next tick, which comes after the build call returns either way.
            EditorApplication.delayCall += RemoveCopy;
        }

        public void OnPostprocessBuild(BuildReport report) => RemoveCopy();

        static void RemoveCopy()
        {
            if (!Directory.Exists(Target)) return;
            AssetDatabase.DeleteAsset(Target);
            // Leave no empty StreamingAssets folder behind if the levels were all it held.
            if (Directory.Exists(StreamingRoot) && Directory.GetFileSystemEntries(StreamingRoot).Length == 0)
                AssetDatabase.DeleteAsset(StreamingRoot);
        }
    }
}
