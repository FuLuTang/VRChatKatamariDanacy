using NUnit.Framework;
using VRCKatamari.Versus;

namespace VRCKatamari.Tests.EditMode.Versus
{
    public class VersusSwallowMathTests
    {
        private const double Go = 1000.0;

        private static int Decide(bool open = true, int attacker = 0, int victim = 1, int victimId = 7, int seen = 0,
            int koCount = 0, int attackerLife = VersusSwallowMath.LifeActive, int victimLife = VersusSwallowMath.LifeActive,
            float attackerD = 2f, float victimD = 1f, bool known = true, bool contact = true)
        {
            return VersusSwallowMath.DecideSwallow(open, attacker, victim, victimId, seen, koCount, attackerLife,
                victimLife, attackerD, victimD, known, contact);
        }

        // ------------------------------------------------------------------ the verdict

        [Test]
        public void ALargeEnoughBallThatTouchesSwallows()
        {
            Assert.That(Decide(), Is.EqualTo(VersusSwallowMath.SwallowAccepted));
        }

        [Test]
        public void TheRatioIsInclusiveAtTheThreshold()
        {
            Assert.That(VersusSwallowMath.RatioAllows(1.35f, 1f), Is.True);
            Assert.That(VersusSwallowMath.RatioAllows(1.34f, 1f), Is.False);
            Assert.That(VersusSwallowMath.RatioAllows(1f, 1f), Is.False, "the same size bounces (original)");
            Assert.That(VersusSwallowMath.RatioAllows(1f, 0f), Is.False);
        }

        [Test]
        public void ARatioTooSmallIsRefusedAndTheReverseRequestToo()
        {
            Assert.That(Decide(attackerD: 1.2f, victimD: 1f), Is.EqualTo(VersusSwallowMath.SwallowTooSmall));
            // The smaller ball asking to swallow the bigger one.
            Assert.That(Decide(attackerD: 1f, victimD: 2f), Is.EqualTo(VersusSwallowMath.SwallowTooSmall));
        }

        [Test]
        public void TheOrderOfTheChecks()
        {
            Assert.That(Decide(open: false, attackerD: 0f), Is.EqualTo(VersusSwallowMath.SwallowClosed));
            Assert.That(Decide(attacker: -1), Is.EqualTo(VersusSwallowMath.SwallowBadCell));
            Assert.That(Decide(attacker: 2, victim: 2), Is.EqualTo(VersusSwallowMath.SwallowBadCell));
            Assert.That(Decide(victim: 8), Is.EqualTo(VersusSwallowMath.SwallowBadCell));
            Assert.That(Decide(victimId: -7), Is.EqualTo(VersusSwallowMath.SwallowBadCell), "the victim left");
            Assert.That(Decide(seen: 0, koCount: 1), Is.EqualTo(VersusSwallowMath.SwallowStaleLife));
            Assert.That(Decide(victimLife: VersusSwallowMath.LifeProtected),
                Is.EqualTo(VersusSwallowMath.SwallowVictimShielded));
            Assert.That(Decide(attackerLife: VersusSwallowMath.LifeProtected),
                Is.EqualTo(VersusSwallowMath.SwallowAttackerShielded), "a protected ball cannot attack");
            Assert.That(Decide(attackerLife: VersusSwallowMath.LifeRespawnPending),
                Is.EqualTo(VersusSwallowMath.SwallowAttackerShielded));
            Assert.That(Decide(known: false), Is.EqualTo(VersusSwallowMath.SwallowNoPosition));
            Assert.That(Decide(contact: false), Is.EqualTo(VersusSwallowMath.SwallowNoContact));
        }

        [Test]
        public void TheLifeNumberWrapsLikeTheSyncedByte()
        {
            Assert.That(Decide(seen: 256, koCount: 0), Is.EqualTo(VersusSwallowMath.SwallowAccepted));
            Assert.That(Decide(seen: 3, koCount: 3), Is.EqualTo(VersusSwallowMath.SwallowAccepted));
        }

        [Test]
        public void OnlyOneVerdictPerVictimLife()
        {
            // The owner swallowed the victim at t: from then on the victim waits, so a resend of the same request, a
            // request of another attacker and a request about the old life are all refused.
            double t = Go + 30.0;
            int stamp = VersusSwallowMath.KoStamp(t, Go);
            int life = VersusSwallowMath.LifeState(stamp, false, t + 0.2, Go);
            Assert.That(life, Is.EqualTo(VersusSwallowMath.LifeRespawnPending));
            Assert.That(Decide(seen: 0, koCount: 1, victimLife: life), Is.EqualTo(VersusSwallowMath.SwallowStaleLife));
            Assert.That(Decide(attacker: 3, seen: 1, koCount: 1, victimLife: life),
                Is.EqualTo(VersusSwallowMath.SwallowVictimShielded));
            // Still protected right after the respawn.
            int later = VersusSwallowMath.LifeState(stamp, true, t + VersusSwallowMath.RespawnDelaySeconds + 1.0, Go);
            Assert.That(Decide(seen: 1, koCount: 1, victimLife: later), Is.EqualTo(VersusSwallowMath.SwallowVictimShielded));
        }

        // ------------------------------------------------------------------ contact

        [Test]
        public void ContactCountsTheRadiiAndTheTolerance()
        {
            float reach = VersusSwallowMath.ContactReachM(1f, 0.5f);
            Assert.That(reach, Is.EqualTo(1.5f + VersusSwallowMath.ContactToleranceM
                + VersusSwallowMath.ContactToleranceFraction * 1.5f).Within(1e-5f));
            Assert.That(VersusSwallowMath.InContact(0f, 0f, 0f, 1f, reach - 0.01f, 0f, 0f, 0.5f), Is.True);
            Assert.That(VersusSwallowMath.InContact(0f, 0f, 0f, 1f, reach + 0.01f, 0f, 0f, 0.5f), Is.False);
            Assert.That(VersusSwallowMath.InContact(0f, 0f, 0f, 1f, 0f, reach - 0.01f, 0f, 0.5f), Is.True, "vertical too");
            Assert.That(VersusSwallowMath.InContact(0f, 0f, 0f, 0f, 0.1f, 0f, 0f, 0.5f), Is.False, "no radius, no contact");
        }

        // ------------------------------------------------------------------ the life state

        [Test]
        public void TheStampIsMillisecondsAfterGoPlusOne()
        {
            Assert.That(VersusSwallowMath.KoStamp(Go, Go), Is.EqualTo(1));
            Assert.That(VersusSwallowMath.KoStamp(Go + 12.5, Go), Is.EqualTo(12501));
            Assert.That(VersusSwallowMath.KoStamp(Go - 5.0, Go), Is.EqualTo(1), "never 0 (0 = never swallowed)");
            Assert.That(VersusSwallowMath.KoTime(12501, Go), Is.EqualTo(Go + 12.5).Within(1e-6));
        }

        [Test]
        public void TheLifeStateFollowsTheClock()
        {
            int stamp = VersusSwallowMath.KoStamp(Go + 10.0, Go);
            double ko = Go + 10.0;
            float delay = VersusSwallowMath.RespawnDelaySeconds;
            float protect = VersusSwallowMath.ProtectSeconds;
            Assert.That(VersusSwallowMath.LifeState(0, false, ko, Go), Is.EqualTo(VersusSwallowMath.LifeActive));
            Assert.That(VersusSwallowMath.LifeState(stamp, false, ko + 0.01, Go), Is.EqualTo(VersusSwallowMath.LifeRespawnPending));
            Assert.That(VersusSwallowMath.LifeState(stamp, true, ko + delay - 0.1, Go),
                Is.EqualTo(VersusSwallowMath.LifeRespawnPending), "the point may be picked a moment early; the delay still counts");
            Assert.That(VersusSwallowMath.LifeState(stamp, false, ko + delay + 1.0, Go),
                Is.EqualTo(VersusSwallowMath.LifeRespawnPending), "no point picked yet: still waiting");
            Assert.That(VersusSwallowMath.LifeState(stamp, true, ko + delay + 0.1, Go), Is.EqualTo(VersusSwallowMath.LifeProtected));
            Assert.That(VersusSwallowMath.LifeState(stamp, true, ko + delay + protect + 0.1, Go), Is.EqualTo(VersusSwallowMath.LifeActive));
        }

        [Test]
        public void TheRespawnIsDueOnceAfterTheDelay()
        {
            double ko = Go + 20.0;
            int stamp = VersusSwallowMath.KoStamp(ko, Go);
            Assert.That(VersusSwallowMath.RespawnDue(stamp, false, ko + 5.9, Go), Is.False);
            Assert.That(VersusSwallowMath.RespawnDue(stamp, false, ko + 6.01, Go), Is.True);
            Assert.That(VersusSwallowMath.RespawnDue(stamp, true, ko + 6.01, Go), Is.False, "already picked");
            Assert.That(VersusSwallowMath.RespawnDue(0, false, ko + 6.01, Go), Is.False);
            Assert.That(VersusSwallowMath.RespawnSecondsLeft(stamp, ko + 2.0, Go), Is.EqualTo(4f).Within(1e-3f));
            Assert.That(VersusSwallowMath.RespawnSecondsLeft(stamp, ko + 9.0, Go), Is.EqualTo(0f));
        }

        [Test]
        public void WhatEachStateMayDo()
        {
            Assert.That(VersusSwallowMath.MayBank(VersusSwallowMath.LifeActive), Is.True);
            Assert.That(VersusSwallowMath.MayBank(VersusSwallowMath.LifeProtected), Is.False);
            Assert.That(VersusSwallowMath.MayBank(VersusSwallowMath.LifeRespawnPending), Is.False);
            Assert.That(VersusSwallowMath.MayAbsorb(VersusSwallowMath.LifeRespawnPending), Is.False);
            Assert.That(VersusSwallowMath.MayAbsorb(VersusSwallowMath.LifeProtected), Is.True);
        }

        [Test]
        public void TheAttackerGetsNothing()
        {
            Assert.That(VersusSwallowMath.AttackerGainMm3(1000000L), Is.EqualTo(0L));
        }

        [Test]
        public void RequestsRepeatAtTheIntervalOrForANewVictim()
        {
            Assert.That(VersusSwallowMath.ShouldSendRequest(10f, 9.9f, 2, 2), Is.False);
            Assert.That(VersusSwallowMath.ShouldSendRequest(10.3f, 10f, 2, 2), Is.True);
            Assert.That(VersusSwallowMath.ShouldSendRequest(10f, 9.99f, 2, 3), Is.True);
        }

        // ------------------------------------------------------------------ the respawn point

        private static readonly float[] SpotX = { 0f, 10f, 20f, 30f };
        private static readonly float[] SpotY = { 0f, 0f, 0f, 0f };
        private static readonly float[] SpotZ = { 0f, 0f, 0f, 0f };

        [Test]
        public void TheRespawnPointIsTheFarthestFromTheNearestBall()
        {
            bool[] valid = { true, true, true, true };
            // One ball at x=0: the farthest point is x=30.
            int pick = VersusSwallowMath.ChooseRespawnSlot(SpotX, SpotY, SpotZ, valid, 4, new[] { 0f }, new[] { 0f },
                new[] { 0f }, new[] { 1f }, 1, 1f, VersusSwallowMath.SpawnClearanceM);
            Assert.That(pick, Is.EqualTo(3));
            // Balls at x=0 and x=31: the nearest surface is 9 m from x=10 and 10 m from x=20 (x=0 and x=30 overlap a
            // ball): x=20 wins.
            pick = VersusSwallowMath.ChooseRespawnSlot(SpotX, SpotY, SpotZ, valid, 4, new[] { 0f, 31f }, new[] { 0f, 0f },
                new[] { 0f, 0f }, new[] { 1f, 1f }, 2, 1f, VersusSwallowMath.SpawnClearanceM);
            Assert.That(pick, Is.EqualTo(2));
        }

        [Test]
        public void ABigBallCountsAsNearerAndOverlapsAreAvoided()
        {
            bool[] valid = { true, true, false, false };
            // A big ball (radius 9) at x=18 overlaps x=10 (distance 8 < 9 + 1 + 1); x=0 is free.
            int pick = VersusSwallowMath.ChooseRespawnSlot(SpotX, SpotY, SpotZ, valid, 4, new[] { 18f }, new[] { 0f },
                new[] { 0f }, new[] { 9f }, 1, 1f, VersusSwallowMath.SpawnClearanceM);
            Assert.That(pick, Is.EqualTo(0));
        }

        [Test]
        public void WhenEveryPointIsOverlappedTheFarthestIsTaken()
        {
            bool[] valid = { true, true, false, false };
            int pick = VersusSwallowMath.ChooseRespawnSlot(SpotX, SpotY, SpotZ, valid, 4, new[] { 4f }, new[] { 0f },
                new[] { 0f }, new[] { 20f }, 1, 1f, VersusSwallowMath.SpawnClearanceM);
            Assert.That(pick, Is.EqualTo(1), "x=10 is 6 m from the centre, x=0 only 4 m");
        }

        [Test]
        public void TiesGoToTheLowerIndexAndNoBallsMeansTheFirstValid()
        {
            bool[] valid = { false, true, true, true };
            Assert.That(VersusSwallowMath.ChooseRespawnSlot(SpotX, SpotY, SpotZ, valid, 4, new float[0], new float[0],
                new float[0], new float[0], 0, 1f, 1f), Is.EqualTo(1));
            // A ball at x=15: x=10 and x=20 are equally far.
            bool[] two = { false, true, true, false };
            Assert.That(VersusSwallowMath.ChooseRespawnSlot(SpotX, SpotY, SpotZ, two, 4, new[] { 15f }, new[] { 0f },
                new[] { 0f }, new[] { 1f }, 1, 1f, 1f), Is.EqualTo(1));
            bool[] none = { false, false, false, false };
            Assert.That(VersusSwallowMath.ChooseRespawnSlot(SpotX, SpotY, SpotZ, none, 4, new float[0], new float[0],
                new float[0], new float[0], 0, 1f, 1f), Is.EqualTo(-1));
        }

        [Test]
        public void AGrownBallIsLiftedByTheRadiusDifference()
        {
            Assert.That(VersusSwallowMath.RespawnLiftM(2.5f, 1.5f), Is.EqualTo(1f).Within(1e-6f));
            Assert.That(VersusSwallowMath.RespawnLiftM(1f, 1.5f), Is.EqualTo(0f));
        }

        // ------------------------------------------------------------------ the words

        [Test]
        public void TheLinesUseOnlyCharactersOfThePanelFont()
        {
            Assert.That(VersusSwallowMath.SwallowerLine("Ann"), Is.EqualTo("吸走了 Ann！"));
            Assert.That(VersusSwallowMath.VictimLine("Bob"), Is.EqualTo("Bob 吸走了你！"));
            Assert.That(VersusSwallowMath.VictimLine(null), Is.EqualTo("- 吸走了你！"));
            Assert.That(VersusSwallowMath.RespawnCountdownLine(4.2f), Is.EqualTo("5 秒后回到场上"));
            Assert.That(VersusSwallowMath.RespawnCountdownLine(0f), Is.EqualTo("1 秒后回到场上"));
        }

        // ------------------------------------------------------------------ forfeit (VersusMatchMath.HasForfeited)

        [Test]
        public void ACellFlaggedWithTheLocalPlayersIdIsAForfeit()
        {
            Assert.That(VersusMatchMath.HasForfeited(-12, 12), Is.True);
            Assert.That(VersusMatchMath.HasForfeited(12, 12), Is.False);
            Assert.That(VersusMatchMath.HasForfeited(-13, 12), Is.False, "somebody else's cell");
            Assert.That(VersusMatchMath.HasForfeited(0, 12), Is.False);
            Assert.That(VersusMatchMath.HasForfeited(0, 0), Is.False);
        }
    }
}
