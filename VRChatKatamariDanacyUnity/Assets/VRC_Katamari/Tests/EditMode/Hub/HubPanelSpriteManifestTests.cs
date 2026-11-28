using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using System.Text.RegularExpressions;

namespace VRCKatamari.Tests
{
    public class HubPanelSpriteManifestTests
    {
        private const string ManifestRepoPath = "Tools/hubart/hub_panel_sprites.json";
        private const string FolderRepoPath = "VRChatKatamariDanacyUnity/Assets/VRC_Katamari/Art/Hub/Panel";

        [Test]
        public void EveryPngInThePanelFolderIsInTheManifestAndTheOtherWayRound()
        {
            string manifestPath = FindRepoFile(ManifestRepoPath);
            Assert.IsNotNull(manifestPath, ManifestRepoPath + " not found");
            string text = File.ReadAllText(manifestPath);
            var names = new HashSet<string>();
            foreach (Match m in Regex.Matches(text, "\"name\":\\s*\"([^\"]+)\"")) names.Add(m.Groups[1].Value);
            Assert.Greater(names.Count, 0);
            // Every row carries a four-number border.
            Assert.AreEqual(names.Count, Regex.Matches(text, "\"border\":\\s*\\[\\s*\\d+,\\s*\\d+,\\s*\\d+,\\s*\\d+\\s*\\]").Count);

            string folder = FindRepoFile(FolderRepoPath);
            if (folder == null) Assert.Inconclusive("the panel sprite folder is not next to the test run");
            var files = new HashSet<string>();
            foreach (string path in Directory.GetFiles(folder, "*.png")) files.Add(Path.GetFileNameWithoutExtension(path));
            foreach (string name in files) Assert.IsTrue(names.Contains(name), name + " is not in the manifest");
            foreach (string name in names) Assert.IsTrue(files.Contains(name), name + " has no png");
        }

        private static string FindRepoFile(string relative)
        {
            string current = Directory.GetCurrentDirectory();
            for (int i = 0; i < 12 && !string.IsNullOrEmpty(current); i++)
            {
                string candidate = Path.Combine(current, relative);
                if (File.Exists(candidate) || Directory.Exists(candidate)) return candidate;
                current = Path.GetDirectoryName(current);
            }
            string directory = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 12 && !string.IsNullOrEmpty(directory); i++)
            {
                string candidate = Path.Combine(directory, relative);
                if (File.Exists(candidate) || Directory.Exists(candidate)) return candidate;
                directory = Path.GetDirectoryName(directory);
            }
            return null;
        }
    }
}
