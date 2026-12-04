using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusStatusTextTests
    {
        private const string CharsetPath = "Tools/hubart/hub_panel_charset.txt";

        private static readonly int[] Phases =
        {
            VersusMatchMath.PhaseLobby, VersusMatchMath.PhaseReady, VersusMatchMath.PhasePreparing,
            VersusMatchMath.PhasePlaying, VersusMatchMath.PhaseResults,
        };

        // Every string either board can print, from the same functions the displays call.
        private static List<string> AllStrings()
        {
            var all = new List<string>();
            all.Add(VersusStatusText.TitleVote);
            all.Add(VersusStatusText.TitleDecided);
            all.Add(VersusStatusText.TagMine);
            all.Add(VersusStatusText.TagDecided);
            all.Add(VersusStatusText.TagSoon);
            foreach (bool locked in new[] { true, false })
                foreach (bool member in new[] { true, false })
                    foreach (bool tie in new[] { true, false })
                        all.Add(VersusStatusText.LeftHint(locked, member, tie, "海边小镇"));
            all.Add(VersusStatusText.MapDetail(8, 1.5f));
            all.Add(VersusStatusText.MapDetail(4, 0.05f));
            all.Add(VersusStatusText.MapDetail(2, 30f));
            all.Add(VersusStatusText.TagOverCap(5, 4));
            all.Add(VersusStatusText.VoteCount(12));
            all.Add(VersusStatusText.VoteMore(3));
            all.Add(VersusStatusText.TitleSignup);
            all.Add(VersusStatusText.TitleSpectate);
            all.Add(VersusStatusText.LabelJoin);
            all.Add(VersusStatusText.LabelStart);
            all.Add(VersusStatusText.LabelLeave);
            all.Add(VersusStatusText.LabelLeaveForfeit);
            all.Add(VersusStatusText.LabelLeaveNext);
            all.Add(VersusStatusText.LabelJoinNext);
            all.Add(VersusStatusText.LabelLockedJoin);
            all.Add(VersusStatusText.LabelStartMissing(1));
            all.Add(VersusStatusText.LabelFull(8));
            all.Add(VersusStatusText.NoteJustFinished);
            all.Add(VersusStatusText.NoteCancelled);
            all.Add(VersusStatusText.HeadMissing(2));
            all.Add(VersusStatusText.HeadCanStart);
            all.Add(VersusStatusText.SubNeedTwo);
            all.Add(VersusStatusText.SubAnyoneStarts);
            all.Add(VersusStatusText.CountSeconds);
            all.Add(VersusStatusText.CountLockSoon);
            all.Add(VersusStatusText.LockedHead);
            all.Add(VersusStatusText.LockedSub);
            all.Add(VersusStatusText.LockedWarning);
            all.Add(VersusStatusText.StarterLine("x"));
            all.Add(VersusStatusText.ResultsHead);
            all.Add(VersusStatusText.ResultsLook);
            all.Add(VersusStatusText.ResultsSoon);
            all.Add(VersusStatusText.ResultsKept);
            all.Add(VersusStatusText.ResultsJoinNext);
            all.Add(VersusStatusText.SpectateClock(134f));
            all.Add(VersusStatusText.SpectateOpen);
            all.Add(VersusStatusText.SpectateBird);
            all.Add(VersusStatusText.SpectateFollow);
            all.Add(VersusStatusText.SpectateFollowWho);
            all.Add(VersusStatusText.SpectateOnBoard);
            all.Add(VersusStatusText.SpectateClose);
            for (int reason = VersusSpectateMath.ReasonOk; reason <= VersusSpectateMath.ReasonNoMap; reason++)
                all.Add(VersusStatusText.SpectateReason(reason));
            all.Add(VersusStatusText.ViewBird);
            all.Add(VersusStatusText.ViewFollow("x"));
            all.Add(VersusStatusText.RosterHeader(4, 8));
            all.Add(VersusStatusText.RosterEmpty);
            all.Add(VersusStatusText.RosterYou);
            all.Add(VersusStatusText.RosterLeft);
            all.Add(VersusStatusText.NorthIdleTitle);
            all.Add(VersusStatusText.NorthIdleHint);
            all.Add(VersusStatusText.NorthLastTitle("海边小镇"));
            all.Add(VersusStatusText.NorthAgo(10.0));
            all.Add(VersusStatusText.NorthAgo(1080.0));
            all.Add(VersusStatusText.ScoreLine(390));
            all.Add(VersusStatusText.ScoreHidden);
            all.Add(VersusStatusText.NorthNobody);
            all.Add(VersusStatusText.AwardLine("x、y"));
            for (int t = 0; t < 3; t++) all.Add(VersusStatusText.TierName(t));
            for (int item = 0; item < VersusAwardMath.PoolSize; item++) all.Add(VersusStatusText.ItemName(item));
            all.AddRange(ShowStrings());
            all.Add(VersusStatusText.NorthPlayTitle);
            all.Add(VersusStatusText.NorthPlayHint1);
            all.Add(VersusStatusText.NorthPlayHint2);
            all.Add(VersusStatusText.NorthPlayFooter);
            all.Add(VersusStatusText.NorthRankByScore);
            all.Add(VersusStatusText.NorthLastMinute);

            // What the board logic builds from them, for every phase and slot.
            foreach (int phase in Phases)
            {
                foreach (int active in new[] { 0, 1, 2, 8 })
                {
                    all.Add(VersusBoardMath.Headline(phase, active));
                    all.Add(VersusBoardMath.SubLine(phase, active, true));
                    all.Add(VersusBoardMath.SubLine(phase, active, false));
                }
                all.Add(VersusBoardMath.RightTitle(phase));
                all.Add(VersusBoardMath.CountdownNote(phase));
                foreach (bool member in new[] { true, false }) all.Add(VersusBoardMath.HintLine(phase, member));
                foreach (int note in new[] { 0, 4 })
                    all.Add(VersusBoardMath.Note(phase, note, 5.0, true));
            }
            for (int kind = VersusBoardMath.SlotNone; kind <= VersusBoardMath.SlotLockedJoin; kind++)
                all.Add(VersusBoardMath.SlotLabel(kind, 1, 8));
            return all;
        }

        // Every string of the result show, for every tier and item ("x" stands for player names: those use the
        // fallback font).
        private static List<string> ShowStrings()
        {
            var all = new List<string>();
            all.Add(VersusStatusText.ShowOpening);
            all.Add(VersusStatusText.ShowOpeningSub("海边小镇", 5));
            all.Add(VersusStatusText.ShowFinal);
            all.Add(VersusStatusText.ShowNobody);
            all.Add(VersusStatusText.ShowBonus);
            all.Add(VersusStatusText.ShowFirst("x"));
            all.Add(VersusStatusText.JoinNames(new[] { "x", "y", "z" }, new[] { true, true, true }));
            all.Add(VersusStatusText.JoinNames(new[] { "x", "y", "z", "w" }, new[] { true, true, true, true }));
            for (int tier = 0; tier < VersusAwardMath.TierCount; tier++)
            {
                all.Add(VersusStatusText.TierLead(tier));
                for (int item = 0; item < VersusAwardMath.PoolSize; item++)
                {
                    all.Add(VersusStatusText.ShowTierLine(tier, item));
                    all.Add(VersusStatusText.ShowAnnounce(tier, item));
                }
            }
            for (int item = 0; item < VersusAwardMath.PoolSize; item++)
            {
                all.Add(VersusStatusText.ItemAsked(item));
                all.Add(VersusStatusText.RevealHead(item));
                all.Add(VersusStatusText.ShowReveal(item, "x"));
                all.Add(VersusStatusText.ShowValue(item, 2580));
                all.Add(VersusStatusText.ShowValue(item, 583));
            }
            return all;
        }

        [Test]
        public void EveryShowStringIsNotEmpty()
        {
            foreach (string text in ShowStrings()) Assert.That(text, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void TheShowSpeaksLikeTheKing()
        {
            Assert.That(VersusStatusText.ShowAnnounce(0, VersusAwardMath.ItemObjects), Is.EqualTo("第一项扑通扑通奖是……滚进的东西数！"));
            Assert.That(VersusStatusText.ShowAnnounce(1, VersusAwardMath.ItemDashes), Is.EqualTo("下一项美滋滋奖是……冲刺的次数！"));
            Assert.That(VersusStatusText.ShowAnnounce(2, VersusAwardMath.ItemDiameter), Is.EqualTo("最后一项捏把汗奖是……球滚得最大的那一刻！"));
            Assert.That(VersusStatusText.ShowReveal(VersusAwardMath.ItemObjects, "FuLuTang"), Is.EqualTo("滚进东西最多的是……FuLuTang！"));
            Assert.That(VersusStatusText.ShowReveal(VersusAwardMath.ItemClumps, "A"), Is.EqualTo("吸走对手最多的是……A！"));
            Assert.That(VersusStatusText.ShowNobody, Is.EqualTo("这一项……谁都没做到！"));
            Assert.That(VersusStatusText.ShowFirst("FuLuTang"), Is.EqualTo("第一名是……FuLuTang！"));
            Assert.That(VersusStatusText.ShowTierLine(0, VersusAwardMath.ItemObjects), Is.EqualTo("扑通扑通奖 · 滚进的东西数"));
            Assert.That(VersusStatusText.ShowOpeningSub("海边小镇", 5), Is.EqualTo("海边小镇 · 5 人"));
        }

        [Test]
        public void TiedNamesAreJoinedAndTooManyAreCounted()
        {
            string[] names = { "もちもち", "Kaze_07", "FuLu", "Owl", "Bear" };
            Assert.That(VersusStatusText.JoinNames(names, new[] { false, true, false, false, false }), Is.EqualTo("Kaze_07"));
            Assert.That(VersusStatusText.JoinNames(names, new[] { true, true, false, false, false }), Is.EqualTo("もちもち 和 Kaze_07"));
            Assert.That(VersusStatusText.JoinNames(names, new[] { true, false, true, true, false }), Is.EqualTo("もちもち、FuLu 和 Owl"));
            Assert.That(VersusStatusText.JoinNames(names, new[] { true, true, true, true, false }), Is.EqualTo("もちもち 等 4 人"));
            Assert.That(VersusStatusText.JoinNames(names, new[] { false, false, false, false, false }), Is.EqualTo(""));
            string[] longNames = { "AVeryLongDisplayName01", "AnotherLongName02", "ThirdLongName03" };
            Assert.That(VersusStatusText.JoinNames(longNames, new[] { true, true, true }), Is.EqualTo("AVeryLongDisplayName01 等 3 人"),
                "three long names do not fit the banner");
        }

        [TestCase(2580, "2.58 m")]
        [TestCase(1000, "1.00 m")]
        [TestCase(1004, "1.00 m")]
        [TestCase(1995, "2.00 m")]
        [TestCase(2405, "2.41 m")]
        [TestCase(583, "58.3 cm")]
        [TestCase(50, "5.0 cm")]
        [TestCase(0, "-")]
        public void TheShowsDiameterTellsCloseValuesApart(int millimetres, string text)
        {
            Assert.That(VersusStatusText.ShowDiameter(millimetres), Is.EqualTo(text));
            Assert.That(VersusStatusText.ShowValue(VersusAwardMath.ItemDiameter, millimetres), Is.EqualTo(text));
        }

        [Test]
        public void CountItemsShowTheirNumber()
        {
            Assert.That(VersusStatusText.ShowValue(VersusAwardMath.ItemObjects, 359), Is.EqualTo("359"));
            Assert.That(VersusStatusText.ShowValue(VersusAwardMath.ItemClumps, 0), Is.EqualTo("0"));
        }

        [Test]
        public void EveryBoardStringIsInThePanelFont()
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
                + ": run python3 Tools/hubart/build_hub_font.py (it reads VersusStatusText.cs) and regenerate the TMP asset");
        }

        [TestCase(1.5f, "1.5 m")]
        [TestCase(1f, "1 m")]
        [TestCase(30f, "30 m")]
        [TestCase(0.99f, "99 cm")]
        [TestCase(0.06f, "6 cm")]
        [TestCase(0.05f, "5 cm")]
        [TestCase(0.001f, "1 cm")]
        [TestCase(0f, "-")]
        [TestCase(-3f, "-")]
        public void TheDiameterReadsInMetresOrCentimetres(float meters, string text)
        {
            Assert.That(VersusStatusText.FormatDiameter(meters), Is.EqualTo(text));
        }

        [Test]
        public void AMapDetailSaysMaxEightOrTheRecommendedMaximum()
        {
            Assert.That(VersusStatusText.MapDetail(8, 1.5f), Is.EqualTo("最多 8 人 · 球径 1.5 m"));
            Assert.That(VersusStatusText.MapDetail(12, 30f), Is.EqualTo("最多 8 人 · 球径 30 m"));
            Assert.That(VersusStatusText.MapDetail(4, 0.05f), Is.EqualTo("推荐 4 人以内 · 球径 5 cm"));
        }

        [Test]
        public void TheOverCapTagNamesTheRosterAndTheRecommendation()
        {
            Assert.That(VersusStatusText.TagOverCap(5, 4), Is.EqualTo("现在 5 人，本图推荐 4 人以内"));
        }

        [Test]
        public void TheLeftHintFollowsTheLockAndTheMembership()
        {
            Assert.That(VersusStatusText.LeftHint(false, true, false, ""), Is.EqualTo("点一行投票，锁定前可以改；平局抽签"));
            Assert.That(VersusStatusText.LeftHint(false, false, false, ""), Is.EqualTo("加入后才能投票"));
            Assert.That(VersusStatusText.LeftHint(true, true, false, ""), Is.EqualTo("票最多的图获胜，比赛结束后再投"));
            Assert.That(VersusStatusText.LeftHint(true, false, true, "海边小镇"), Is.EqualTo("平局，抽签选中「海边小镇」"));
        }

        [TestCase(180f, "3:00")]
        [TestCase(179.2f, "3:00")]
        [TestCase(61f, "1:01")]
        [TestCase(59.5f, "1:00")]
        [TestCase(9f, "0:09")]
        [TestCase(0f, "0:00")]
        [TestCase(-4f, "0:00")]
        public void TheRoundClockShowsMinutesAndSeconds(float seconds, string text)
        {
            Assert.That(VersusStatusText.Clock(seconds), Is.EqualTo(text));
            Assert.That(VersusStatusText.SpectateClock(seconds), Is.EqualTo("比赛中 · 剩 " + text));
        }

        [TestCase(0.0, "刚刚")]
        [TestCase(59.9, "刚刚")]
        [TestCase(60.0, "1 分钟前")]
        [TestCase(1080.0, "18 分钟前")]
        public void TheAgeOfTheLastRoundIsInWholeMinutes(double seconds, string text)
        {
            Assert.That(VersusStatusText.NorthAgo(seconds), Is.EqualTo(text));
        }

        [Test]
        public void TheBonusTitlesAndItemsAreTheDesignedWords()
        {
            Assert.That(VersusStatusText.TierName(0), Is.EqualTo("扑通扑通奖"));
            Assert.That(VersusStatusText.TierName(1), Is.EqualTo("美滋滋奖"));
            Assert.That(VersusStatusText.TierName(2), Is.EqualTo("捏把汗奖"));
            Assert.That(VersusStatusText.ItemName(VersusAwardMath.ItemObjects), Is.EqualTo("滚进的东西数"));
            Assert.That(VersusStatusText.ItemName(VersusAwardMath.ItemDiameter), Is.EqualTo("最大球径"));
            Assert.That(VersusStatusText.ItemName(VersusAwardMath.ItemDashes), Is.EqualTo("冲刺次数"));
            Assert.That(VersusStatusText.ItemName(VersusAwardMath.ItemClumps), Is.EqualTo("吸走对手的次数"));
        }

        [Test]
        public void TheLeaveButtonAndTheVotesUseTheirDesignedWordsAgain()
        {
            // The first version had to say "放弃" and "×n" because the font lacked 退 and 票.
            Assert.That(VersusStatusText.LabelLeave, Is.EqualTo("退出"));
            Assert.That(VersusStatusText.LabelLeaveForfeit, Is.EqualTo("退出（弃权）"));
            Assert.That(VersusStatusText.LabelLeaveNext, Is.EqualTo("退出（不参加下一局）"));
            Assert.That(VersusStatusText.VoteCount(3), Is.EqualTo("3 票"));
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
