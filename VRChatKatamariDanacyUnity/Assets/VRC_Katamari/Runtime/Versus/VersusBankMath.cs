using VRCKatamari.BallLayers;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The bank zones of a versus round (VERSUS_MODE section 2.4, OPEN_DECISIONS (a)-(d)) as pure functions:
    /// which zone is lit, whether a hop request is on time and in the lit zone, and what one hop does to the ball.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One zone is lit at a time and it changes every <see cref="AnchorSeconds"/> from the round's start of play, so
    /// a 180 s round lights three. The owner only publishes the first zone; every client works out the lit one from
    /// the server clock.
    /// </para>
    /// <para>
    /// A hop: every <see cref="HopIntervalSeconds"/> a ball standing in the lit zone loses
    /// <see cref="HopPercent"/> per cent of the map's starting diameter D0 and the player gets
    /// <see cref="HopPoints"/> points. The hop is allowed only while the diameter after it is still at least D0, so a
    /// ball of diameter D has <c>floor((D - D0) / (0.1 D0))</c> hops. The diameter is the one the confirmed volume
    /// gives (<see cref="SizeModelMath"/>); the owner turns the smaller diameter back into a volume and that volume
    /// is what is synced.
    /// </para>
    /// </remarks>
    public static class VersusBankMath
    {
        public const double AnchorSeconds = 60.0;
        public const float HopIntervalSeconds = 0.5f;
        public const int HopPercent = 10;
        public const int HopPoints = 10;

        // HopPlan results.
        public const int HopOk = 0;
        public const int HopTooSmall = 1;
        public const int HopBadInput = 2;

        // DecideHop results.
        public const int DecisionAccepted = 0;
        public const int DecisionClosed = 1;
        public const int DecisionBadCell = 2;
        public const int DecisionDuplicate = 3;
        public const int DecisionWrongZone = 4;
        public const int DecisionTooSoon = 5;
        public const int DecisionTooSmall = 6;
        public const int DecisionBadInput = 7;

        /// <summary>The post-hop diameter may fall this far (half a millimetre) short of D0 before the hop is refused.</summary>
        public const float DiameterToleranceM = 0.0005f;

        /// <summary>How far below a zone's marker a ball centre may be and still count as inside.</summary>
        public const float ZoneBelowM = 1f;

        // ------------------------------------------------------------------ the lit zone

        /// <summary>The lit zone at <paramref name="now"/> (server seconds), or -1 when the map has none.</summary>
        public static int ActiveAnchor(double now, double goTime, int firstAnchor, int anchorCount)
        {
            if (anchorCount <= 0) return -1;
            int step = 0;
            if (now > goTime) step = (int)((now - goTime) / AnchorSeconds);
            int first = firstAnchor < 0 ? 0 : firstAnchor;
            return (first + step) % anchorCount;
        }

        /// <summary>Seconds the lit zone stays lit (60 to 0); 0 before the round's go time.</summary>
        public static float AnchorSecondsLeft(double now, double goTime)
        {
            if (now < goTime) return 0f;
            double into = now - goTime;
            double wraps = (double)((int)(into / AnchorSeconds));
            double inStep = into - wraps * AnchorSeconds;
            return (float)(AnchorSeconds - inStep);
        }

        /// <summary>
        /// A hop names a zone; it counts when that is the lit one, or the one that was lit
        /// <paramref name="graceSeconds"/> ago (the request was on its way when the zone changed).
        /// </summary>
        public static bool AcceptsAnchor(int requested, double now, double goTime, int firstAnchor, int anchorCount,
            double graceSeconds)
        {
            if (requested < 0 || requested >= anchorCount) return false;
            if (requested == ActiveAnchor(now, goTime, firstAnchor, anchorCount)) return true;
            return requested == ActiveAnchor(now - graceSeconds, goTime, firstAnchor, anchorCount);
        }

        // ------------------------------------------------------------------ timing and duplicates

        /// <summary>
        /// Not sooner than one hop interval after the previous hop (less a tolerance for the network's jitter).
        /// A negative previous time means no hop yet.
        /// </summary>
        public static bool HopIsOnTime(double now, double lastHopTime, double toleranceSeconds)
        {
            if (lastHopTime < 0.0) return true;
            return now - lastHopTime >= HopIntervalSeconds - toleranceSeconds;
        }

        /// <summary>A hop sequence number counts once: only numbers above the highest decided one are new.</summary>
        public static bool IsNewSequence(int decided, int sequence)
        {
            return sequence > decided;
        }

        // ------------------------------------------------------------------ the zone itself

        /// <summary>A ball centre is inside a zone's cylinder: horizontally within the radius, vertically within reach.</summary>
        public static bool InsideZone(float px, float py, float pz, float ax, float ay, float az, float radiusM,
            float heightM)
        {
            float dx = px - ax;
            float dz = pz - az;
            if (dx * dx + dz * dz > radiusM * radiusM) return false;
            float dy = py - ay;
            return dy >= -ZoneBelowM && dy <= heightM;
        }

        // ------------------------------------------------------------------ one hop

        /// <summary>The volume (mm^3) of the map's starting ball, from its starting diameter.</summary>
        public static bool TryStartVolumeMm3(float startDiameterM, float semanticDiameterPerCoreDiameter,
            out long startVolumeMm3)
        {
            return SizeModelMath.TrySphereVolumeMm3(startDiameterM, semanticDiameterPerCoreDiameter,
                out startVolumeMm3);
        }

        /// <summary>The semantic diameter a confirmed growth gives (0 on bad input).</summary>
        public static float DiameterOf(long startVolumeMm3, long growthMm3, float maxBallDiameterM,
            float collisionToCoreRadiusRatio, float semanticDiameterPerCoreDiameter)
        {
            float core;
            float collision;
            float semantic;
            long effective;
            if (!SizeModelMath.TryDerive(startVolumeMm3, growthMm3, maxBallDiameterM, collisionToCoreRadiusRatio,
                semanticDiameterPerCoreDiameter, out core, out collision, out semantic, out effective)) return 0f;
            return semantic;
        }

        /// <summary>The diameter one hop takes off: <see cref="HopPercent"/> per cent of D0.</summary>
        public static float HopStepM(float startDiameterM)
        {
            return startDiameterM * HopPercent / 100f;
        }

        /// <summary>Hops a ball of this diameter has left: <c>floor((D - D0) / (0.1 D0))</c>, never negative.</summary>
        public static int RemainingHops(float diameterM, float startDiameterM)
        {
            float step = HopStepM(startDiameterM);
            if (!(step > 0f) || !(diameterM > startDiameterM)) return 0;
            return (int)((diameterM - startDiameterM + DiameterToleranceM) / step);
        }

        /// <summary>
        /// Plans one hop from the confirmed growth: <see cref="HopOk"/> with the growth that gives the smaller
        /// diameter, <see cref="HopTooSmall"/> when the diameter after it would be below D0.
        /// </summary>
        public static int PlanHop(long startVolumeMm3, long growthMm3, float startDiameterM, float maxBallDiameterM,
            float collisionToCoreRadiusRatio, float semanticDiameterPerCoreDiameter, out long newGrowthMm3,
            out float diameterBeforeM, out float diameterAfterM)
        {
            newGrowthMm3 = growthMm3;
            diameterBeforeM = 0f;
            diameterAfterM = 0f;
            if (startVolumeMm3 <= 0L || growthMm3 < 0L || !(startDiameterM > 0f)) return HopBadInput;
            float before = DiameterOf(startVolumeMm3, growthMm3, maxBallDiameterM, collisionToCoreRadiusRatio,
                semanticDiameterPerCoreDiameter);
            if (!(before > 0f)) return HopBadInput;
            diameterBeforeM = before;
            float after = before - HopStepM(startDiameterM);
            if (after < startDiameterM - DiameterToleranceM)
            {
                diameterAfterM = before;
                return HopTooSmall;
            }
            if (after < startDiameterM) after = startDiameterM;
            long grown;
            if (!SizeModelMath.TryConfirmedVolumeMm3ForSemanticDiameter(after, startVolumeMm3,
                semanticDiameterPerCoreDiameter, out grown)) return HopBadInput;
            newGrowthMm3 = grown;
            diameterAfterM = after;
            return HopOk;
        }

        /// <summary>
        /// The owner's verdict on one hop request, in the order the owner checks it: the round is open, the
        /// requester is in the round, the sequence is new, the zone is lit (or just went out), the interval since the
        /// previous hop has passed, a hop is left. <see cref="DecisionDuplicate"/> and the first two leave
        /// the ledger exactly as it was (a repeat is not decided again); every other verdict, accepted or not, counts as
        /// decided: the caller stores the sequence so the client stops sending it. Only
        /// <see cref="DecisionAccepted"/> carries a new growth.
        /// </summary>
        public static int DecideHop(bool open, bool cellActive, int decidedSequence, int sequence, int requestedAnchor,
            double now, double goTime, int firstAnchor, int anchorCount, double graceSeconds, double lastHopTime,
            double toleranceSeconds, long startVolumeMm3, long growthMm3, float startDiameterM, float maxBallDiameterM,
            float collisionToCoreRadiusRatio, float semanticDiameterPerCoreDiameter, out long newGrowthMm3,
            out float diameterBeforeM, out float diameterAfterM)
        {
            newGrowthMm3 = growthMm3;
            diameterBeforeM = 0f;
            diameterAfterM = 0f;
            if (!open) return DecisionClosed;
            if (!cellActive) return DecisionBadCell;
            if (!IsNewSequence(decidedSequence, sequence)) return DecisionDuplicate;
            if (!AcceptsAnchor(requestedAnchor, now, goTime, firstAnchor, anchorCount, graceSeconds)) return DecisionWrongZone;
            if (!HopIsOnTime(now, lastHopTime, toleranceSeconds)) return DecisionTooSoon;
            int plan = PlanHop(startVolumeMm3, growthMm3, startDiameterM, maxBallDiameterM, collisionToCoreRadiusRatio,
                semanticDiameterPerCoreDiameter, out newGrowthMm3, out diameterBeforeM, out diameterAfterM);
            if (plan == HopTooSmall) return DecisionTooSmall;
            if (plan != HopOk) return DecisionBadInput;
            return DecisionAccepted;
        }
    }
}
