using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusBallPoolMathTests
    {
        private const int Playing = VersusMatchMath.PhasePlaying;

        [Test]
        public void ThePoolIndexIsTheRosterCellOnceTheRosterIsLocked()
        {
            int[] roster = { 11, 22, 33, 0, 0, 0, 0, 0 };
            Assert.That(VersusBallPoolMath.PoolIndexOf(VersusMatchMath.PhasePreparing, roster, 22), Is.EqualTo(1));
            Assert.That(VersusBallPoolMath.PoolIndexOf(Playing, roster, 33), Is.EqualTo(2));
            Assert.That(VersusBallPoolMath.PoolIndexOf(VersusMatchMath.PhaseResults, roster, 11), Is.EqualTo(0));
        }

        [Test]
        public void NoObjectIsHandedOutBeforeTheLockOrToAStranger()
        {
            int[] roster = { 11, 22, 0, 0, 0, 0, 0, 0 };
            Assert.That(VersusBallPoolMath.PoolIndexOf(VersusMatchMath.PhaseLobby, roster, 11), Is.EqualTo(-1));
            Assert.That(VersusBallPoolMath.PoolIndexOf(VersusMatchMath.PhaseReady, roster, 11), Is.EqualTo(-1));
            Assert.That(VersusBallPoolMath.PoolIndexOf(Playing, roster, 99), Is.EqualTo(-1));
        }

        [Test]
        public void AllEightPlayersGetEightDistinctObjects()
        {
            int[] roster = { 101, 102, 103, 104, 105, 106, 107, 108 };
            var seen = new bool[8];
            for (int i = 0; i < 8; i++)
            {
                int index = VersusBallPoolMath.PoolIndexOf(Playing, roster, roster[i]);
                Assert.That(index, Is.InRange(0, 7));
                Assert.That(seen[index], Is.False, "two players on one object");
                seen[index] = true;
            }
        }

        [Test]
        public void ACellIsMineOnlyWhileItHoldsMyIdAndIDidNotLeave()
        {
            Assert.That(VersusBallPoolMath.IsMine(5, 5), Is.True);
            Assert.That(VersusBallPoolMath.IsMine(-5, 5), Is.False, "a negative id is a player who left");
            Assert.That(VersusBallPoolMath.IsMine(0, 0), Is.False);
            Assert.That(VersusBallPoolMath.IsMine(6, 5), Is.False);
        }

        [Test]
        public void OwnershipIsClaimedOnlyForMyCellWhileInTheRound()
        {
            Assert.That(VersusBallPoolMath.NeedsOwnership(5, 5, false, true), Is.True);
            Assert.That(VersusBallPoolMath.NeedsOwnership(5, 5, true, true), Is.False);
            Assert.That(VersusBallPoolMath.NeedsOwnership(5, 5, false, false), Is.False);
            Assert.That(VersusBallPoolMath.NeedsOwnership(6, 5, false, true), Is.False, "never somebody else's object");
        }

        [Test]
        public void WritingNeedsMyCellMyOwnershipTheRoundPlayingAndMeInIt()
        {
            Assert.That(VersusBallPoolMath.MayWrite(5, 5, true, Playing, true), Is.True);
            Assert.That(VersusBallPoolMath.MayWrite(5, 5, false, Playing, true), Is.False);
            Assert.That(VersusBallPoolMath.MayWrite(5, 5, true, VersusMatchMath.PhaseResults, true), Is.False);
            Assert.That(VersusBallPoolMath.MayWrite(5, 5, true, VersusMatchMath.PhasePreparing, true), Is.False);
            Assert.That(VersusBallPoolMath.MayWrite(5, 5, true, Playing, false), Is.False);
            Assert.That(VersusBallPoolMath.MayWrite(6, 5, true, Playing, true), Is.False);
        }

        [Test]
        public void ARemoteBallIsShownOnlyWhenEverythingHolds()
        {
            Assert.That(VersusBallPoolMath.ShowsRemote(6, 5, Playing, true, true, true, false), Is.True);
            Assert.That(VersusBallPoolMath.ShowsRemote(5, 5, Playing, true, true, true, false), Is.False, "my own ball is the real one");
            Assert.That(VersusBallPoolMath.ShowsRemote(-6, 5, Playing, true, true, true, false), Is.False, "left");
            Assert.That(VersusBallPoolMath.ShowsRemote(0, 5, Playing, true, true, true, false), Is.False, "empty cell");
            Assert.That(VersusBallPoolMath.ShowsRemote(6, 5, VersusMatchMath.PhaseResults, true, true, true, false), Is.False);
            Assert.That(VersusBallPoolMath.ShowsRemote(6, 5, Playing, false, true, true, false), Is.False, "I am neither in the round nor watching");
            Assert.That(VersusBallPoolMath.ShowsRemote(6, 5, Playing, true, false, true, false), Is.False, "nothing received");
            Assert.That(VersusBallPoolMath.ShowsRemote(6, 5, Playing, true, true, false, false), Is.False, "sender says not live");
            Assert.That(VersusBallPoolMath.ShowsRemote(6, 5, Playing, true, true, true, true), Is.False, "frozen client");
        }

        [Test]
        public void ASpectatorOutsideTheRoundSeesTheRemoteBalls()
        {
            bool watches = VersusBallPoolMath.WatchesRound(false, true);
            Assert.That(watches, Is.True);
            Assert.That(VersusBallPoolMath.ShowsRemote(6, 5, Playing, watches, true, true, false), Is.True);
            Assert.That(VersusBallPoolMath.WatchesRound(true, false), Is.True);
            Assert.That(VersusBallPoolMath.WatchesRound(false, false), Is.False);
            Assert.That(VersusBallPoolMath.ShowsRemote(6, 5, VersusMatchMath.PhaseResults, watches, true, true, false), Is.False,
                "only while the round plays");
        }

        [Test]
        public void StaleMeansSilentLongerThanTheLimit()
        {
            Assert.That(VersusBallPoolMath.IsStale(10f, 8f, 3f), Is.False);
            Assert.That(VersusBallPoolMath.IsStale(10f, 6.9f, 3f), Is.True);
        }

        [Test]
        public void RemoteCountIsThePresentPlayersOtherThanMe()
        {
            int[] roster = { 11, 22, -33, 0, 44, 0, 0, 0 };
            Assert.That(VersusBallPoolMath.RemoteCount(roster, 22), Is.EqualTo(2));
            Assert.That(VersusBallPoolMath.RemoteCount(roster, 99), Is.EqualTo(3));
            Assert.That(VersusBallPoolMath.RemoteCount(null, 1), Is.EqualTo(0));
        }

        [Test]
        public void TheTieBreakIsOppositeForTheTwoBallsOfAPair()
        {
            Assert.That(VersusBallPoolMath.TieBreak(7, 3), Is.EqualTo(1));
            Assert.That(VersusBallPoolMath.TieBreak(3, 7), Is.EqualTo(-1));
        }
    }
}
