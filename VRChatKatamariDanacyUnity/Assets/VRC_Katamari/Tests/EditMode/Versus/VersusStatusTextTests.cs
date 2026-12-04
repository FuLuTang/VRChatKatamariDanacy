using System;
using System.IO;
using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusStatusTextTests
    {
        private const string CharsetPath = "Tools/hubart/hub_panel_charset.txt";

        private static string[] AllStrings()
        {
            var all = new System.Collections.Generic.List<string>();
            all.Add(VersusStatusText.Title);
            all.Add(VersusStatusText.JoinLabel);
            all.Add(VersusStatusText.LeaveLabel);
            all.Add(VersusStatusText.StartLabel);
            int[] phases =
            {
                VersusMatchMath.PhaseLobby, VersusMatchMath.PhaseReady, VersusMatchMath.PhasePreparing,
                VersusMatchMath.PhasePlaying, VersusMatchMath.PhaseResults,
            };
            foreach (int phase in phases)
            {
                all.Add(VersusStatusText.Headline(phase));
                all.Add(VersusStatusText.DecidedMap(phase, "WLK vs_2"));
                foreach (bool canStart in new[] { true, false })
                {
                    foreach (int count in new[] { 0, 1, 2, 8 })
                    {
                        all.Add(VersusStatusText.Detail(phase, count, 8, 4.2f, 7.9f, 123.4f, canStart));
                    }
                }
            }
            all.Add(VersusStatusText.Count(3, 4));
            all.Add(VersusStatusText.Membership(true));
            all.Add(VersusStatusText.Membership(false));
            foreach (bool mine in new[] { true, false })
            {
                foreach (bool playable in new[] { true, false })
                {
                    foreach (bool eligible in new[] { true, false })
                        all.Add(VersusStatusText.MapLine("WLK vs_2", 3, mine, playable, eligible));
                }
            }
            return all.ToArray();
        }

        [Test]
        public void EveryStatusStringIsInThePanelFont()
        {
            string path = FindRepoFile(CharsetPath);
            Assert.IsNotNull(path, CharsetPath + " not found from the test directory");
            string charset = File.ReadAllText(path).TrimEnd('\n', '\r');
            string missing = "";
            foreach (string text in AllStrings())
            {
                foreach (char ch in text)
                {
                    if (ch < 0x20) continue;
                    if (charset.IndexOf(ch) < 0 && missing.IndexOf(ch) < 0) missing += ch;
                }
            }
            Assert.AreEqual("", missing, "characters missing from " + CharsetPath
                + ": use other words (the font is rebuilt only by the hub art owner)");
        }

        [Test]
        public void TheLobbyAsksForTheMissingPlayers()
        {
            Assert.That(VersusStatusText.Detail(VersusMatchMath.PhaseLobby, 0, 8, 0f, 0f, 0f, true), Is.EqualTo("再来2人开局"));
            Assert.That(VersusStatusText.Detail(VersusMatchMath.PhaseLobby, 1, 8, 0f, 0f, 0f, true), Is.EqualTo("再来1人开局"));
            Assert.That(VersusStatusText.Detail(VersusMatchMath.PhaseLobby, 2, 8, 0f, 0f, 0f, true), Is.EqualTo("点开始"));
            Assert.That(VersusStatusText.Detail(VersusMatchMath.PhaseLobby, 5, 8, 0f, 0f, 0f, true), Is.EqualTo("点开始"));
        }

        [Test]
        public void NoPlayableMapIsSaidSoInTheLobby()
        {
            Assert.That(VersusStatusText.Detail(VersusMatchMath.PhaseLobby, 4, 4, 0f, 0f, 0f, false), Is.EqualTo("地图未准备好"));
        }

        [Test]
        public void AMapLineShowsTheVoteCountTheOwnVoteAndWhyAMapCannotBePicked()
        {
            Assert.That(VersusStatusText.MapLine("WLK vs_2", 3, false, true, true), Is.EqualTo("WLK vs_2 ×3"));
            Assert.That(VersusStatusText.MapLine("WLK vs_2", 3, true, true, true), Is.EqualTo("▶ WLK vs_2 ×3"));
            Assert.That(VersusStatusText.MapLine("KD V_00", 0, false, false, true), Is.EqualTo("KD V_00 未开放"));
            Assert.That(VersusStatusText.MapLine("KD V_00", 2, false, true, false), Is.EqualTo("KD V_00 不可选"));
        }

        [Test]
        public void TheDecidedMapLineSaysWhetherItIsThisRoundOrTheLastOne()
        {
            Assert.That(VersusStatusText.DecidedMap(VersusMatchMath.PhaseLobby, "WLK vs_2"), Is.EqualTo("上局 WLK vs_2"));
            Assert.That(VersusStatusText.DecidedMap(VersusMatchMath.PhasePlaying, "WLK vs_2"), Is.EqualTo("本局 WLK vs_2"));
        }

        [Test]
        public void CountdownsRoundUp()
        {
            Assert.That(VersusStatusText.Detail(VersusMatchMath.PhaseReady, 3, 8, 4.01f, 7f, 0f, true), Is.EqualTo("5秒后锁定名单"));
            Assert.That(VersusStatusText.Detail(VersusMatchMath.PhasePreparing, 3, 8, 0f, 2.2f, 0f, true), Is.EqualTo("3秒后传送"));
            Assert.That(VersusStatusText.CeilSeconds(0f), Is.EqualTo(0));
            Assert.That(VersusStatusText.CeilSeconds(-1f), Is.EqualTo(0));
        }

        [TestCase(180f, "3:00")]
        [TestCase(179.2f, "3:00")]
        [TestCase(61f, "1:01")]
        [TestCase(59.5f, "1:00")]
        [TestCase(9f, "0:09")]
        [TestCase(0f, "0:00")]
        public void TheRoundClockShowsMinutesAndSeconds(float seconds, string text)
        {
            Assert.That(VersusStatusText.Clock(seconds), Is.EqualTo(text));
            Assert.That(VersusStatusText.Detail(VersusMatchMath.PhasePlaying, 4, 8, 0f, 0f, seconds, true), Is.EqualTo("剩余 " + text));
        }

        private static string FindRepoFile(string relative)
        {
            string current = Directory.GetCurrentDirectory();
            for (int i = 0; i < 12 && !string.IsNullOrEmpty(current); i++)
            {
                string candidate = Path.Combine(current, relative);
                if (File.Exists(candidate)) return candidate;
                current = Path.GetDirectoryName(current);
            }
            string directory = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 12 && !string.IsNullOrEmpty(directory); i++)
            {
                string candidate = Path.Combine(directory, relative);
                if (File.Exists(candidate)) return candidate;
                directory = Path.GetDirectoryName(directory);
            }
            return null;
        }
    }
}
