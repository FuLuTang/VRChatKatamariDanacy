using UnityEngine;
using VRCKatamari.Core;

namespace VRCKatamari.Pickup
{
    /// <summary>
    /// The pure half of <see cref="MotionHost"/>: class codes, per-class dispatch into
    /// <see cref="MotionMath"/>, pose composition, update scheduling, distance culling with
    /// hysteresis, and the "somebody else is moving this prop" test. No component, no
    /// transform, no allocation, no static field.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why it exists. <see cref="MotionMath"/> answers "what pose does this program give at
    /// this clock"; the host has to answer "which program, in which space, composed onto what,
    /// how often, and is it allowed to write this frame". Those are decisions, and decisions
    /// belong in a function that NUnit can call without a scene. The host only owns the arrays
    /// and the transform writes (Docs/Design/PickupAbsorb/MOTION_HOST.md).
    /// </para>
    /// <para>
    /// Quaternions here use only the managed operators (<c>*</c> between quaternions and
    /// with a vector) and plain component maths, never <c>Quaternion.Euler</c> or
    /// <c>Quaternion.Inverse</c>, because those are engine natives: the tests that pin the
    /// composition run on a plain .NET runtime, and the inverse of a unit quaternion is its
    /// conjugate anyway.
    /// </para>
    /// <para>
    /// Spaces follow MotionMath's class comment: SPAWN-LOCAL classes give an offset and euler in
    /// the spawn frame (world = spawn * T(offset) * R(euler)); WORLD-AXIS classes (walkers,
    /// clouds) give a world-axis offset and a world yaw; ABSOLUTE classes (the three path
    /// classes) give a world position and angles. This is the same composition
    /// <c>Tools/motion_sim</c> uses for the editor preview, which is the point: the editor and
    /// the game must place a prop identically.
    /// </para>
    /// </remarks>
    public static class MotionHostMath
    {
        // --- Class codes (the serialized motionClass column) --------------------

        /// <summary>No own motion: a static prop, or a rider that only follows its parent.</summary>
        public const int ClassNone = 0;
        public const int ClassSpin = 1;
        public const int ClassFlip = 2;
        public const int ClassBob = 3;
        public const int ClassSway = 4;
        public const int ClassWhackAMole = 5;
        public const int ClassHop = 6;
        public const int ClassSporadicWalk = 7;
        public const int ClassClouds = 8;
        public const int ClassWaitForPlayer = 9;
        public const int ClassPathCollision = 10;
        public const int ClassSlopingPath = 11;
        public const int ClassBackAndForth = 12;
        public const int ClassDraggedAlong = 13;
        /// <summary>One past the last code; arrays indexed by class are this long.</summary>
        public const int ClassCount = 14;

        public const int SpaceSpawnLocal = 0;
        public const int SpaceWorldAxis = 1;
        public const int SpaceAbsolute = 2;

        /// <summary>props[].inherit: the child ignores its parent's motion.</summary>
        public const int InheritNone = 0;
        /// <summary>props[].inherit = "position": the child rides the translation only.</summary>
        public const int InheritPosition = 1;
        /// <summary>props[].inherit = "full": the child rides the parent's whole delta pose.</summary>
        public const int InheritFull = 2;

        /// <summary>Distance culling radius (PROP_BEHAVIOURS 7.2 wake_radius_m default).</summary>
        public const float DefaultWakeRadiusM = 12f;
        /// <summary>Hysteresis added to the radius before a row freezes (7.3).</summary>
        public const float DefaultCullHysteresisM = 3f;
        /// <summary>
        /// A prop that is more than this far from the pose the host last wrote has been moved
        /// by somebody else (a fall, a reset, a carry); the host stops driving it.
        /// </summary>
        public const float DefaultDriftToleranceM = 0.02f;
        /// <summary>
        /// Rows further than <c>ball radius + this</c> from the ball only write their pose on the
        /// frames they step (see <see cref="ShouldWritePose"/>). It has to cover everything that
        /// reads a mover's transform: the absorb reach (1.6 m), the blocking/support margin
        /// (0.8 m + 0.25 m stickiness + the prop's half diagonal), and the ball's travel between two
        /// re-classifications of a row (<see cref="DefaultClassifyStrideFrames"/> frames at up to
        /// ~10 m/s is 2 m at 30 fps).
        /// </summary>
        public const float DefaultNearMarginM = 6f;
        /// <summary>Every row is re-tested against the ball (cull + near/far) once per this many frames.</summary>
        public const int DefaultClassifyStrideFrames = 6;
        /// <summary>
        /// A gap between two <c>Update</c> calls longer than this (the level was parked, the
        /// Editor was paused) re-anchors every row's schedule at now instead of replaying it.
        /// </summary>
        public const float DefaultResumeGapSeconds = 0.5f;
        /// <summary>
        /// Below this update rate the pose is interpolated between steps; at or above it the
        /// step is written as it is (hop and whack are 30 Hz by the tier table, and a 7-frame
        /// hop does not survive being smeared).
        /// </summary>
        public const float SmoothBelowUpdatesPerSecond = 29f;

        /// <summary>
        /// The motion class code of a <c>motions[].class</c> name; <see cref="ClassNone"/> for an
        /// unknown name (the caller reports it).
        /// </summary>
        public static int ClassFromName(string name)
        {
            if (name == "spin") return ClassSpin;
            if (name == "flip") return ClassFlip;
            if (name == "bob") return ClassBob;
            if (name == "sway") return ClassSway;
            if (name == "whack_a_mole") return ClassWhackAMole;
            if (name == "hop") return ClassHop;
            if (name == "sporadic_walk") return ClassSporadicWalk;
            if (name == "clouds") return ClassClouds;
            if (name == "wait_for_player") return ClassWaitForPlayer;
            if (name == "path_collision") return ClassPathCollision;
            if (name == "sloping_path") return ClassSlopingPath;
            if (name == "back_and_forth") return ClassBackAndForth;
            if (name == "dragged_along") return ClassDraggedAlong;
            return ClassNone;
        }

        /// <summary>The floats of per-row state the class needs (MotionMath's *StateFloats).</summary>
        public static int StateFloats(int motionClass)
        {
            if (motionClass == ClassSpin) return MotionMath.SpinStateFloats;
            if (motionClass == ClassFlip) return MotionMath.FlipStateFloats;
            if (motionClass == ClassBob) return MotionMath.BobStateFloats;
            if (motionClass == ClassSway) return MotionMath.SwayStateFloats;
            if (motionClass == ClassWhackAMole) return MotionMath.WhackAMoleStateFloats;
            if (motionClass == ClassHop) return MotionMath.HopStateFloats;
            if (motionClass == ClassSporadicWalk || motionClass == ClassClouds)
                return MotionMath.WanderStateFloats;
            if (motionClass == ClassWaitForPlayer) return MotionMath.WaitForPlayerStateFloats;
            // The path classes carry one more float than MotionMath's own steps need: the
            // prepared step's segment hint (MotionMath.TryStepPathPrepared).
            if (IsPathClass(motionClass)) return MotionMath.PreparedPathStateFloats;
            return 0;
        }

        /// <summary>
        /// The update tier of a class (LEVEL_FORMAT_V2 6.7.3), used when the document gives no
        /// <c>updatesPerSecond</c>: hop and whack 30, sway and the walkers and the paths 15,
        /// bob and clouds 10, spin/flip/trigger check 5, dragged-along 0.
        /// </summary>
        public static float DefaultUpdatesPerSecond(int motionClass)
        {
            if (motionClass == ClassHop || motionClass == ClassWhackAMole) return 30f;
            if (motionClass == ClassSway || motionClass == ClassSporadicWalk ||
                motionClass == ClassPathCollision || motionClass == ClassSlopingPath ||
                motionClass == ClassBackAndForth) return 15f;
            if (motionClass == ClassBob || motionClass == ClassClouds) return 10f;
            if (motionClass == ClassSpin || motionClass == ClassFlip ||
                motionClass == ClassWaitForPlayer) return 5f;
            return 0f;
        }

        /// <summary>Which of the three output spaces the class answers in.</summary>
        public static int SpaceOf(int motionClass)
        {
            if (motionClass == ClassSporadicWalk || motionClass == ClassClouds ||
                motionClass == ClassBob || motionClass == ClassWhackAMole || motionClass == ClassHop)
                return SpaceWorldAxis;
            if (motionClass == ClassPathCollision || motionClass == ClassSlopingPath ||
                motionClass == ClassBackAndForth) return SpaceAbsolute;
            return SpaceSpawnLocal;
        }

        /// <summary>True for the path classes (they need a path row).</summary>
        public static bool IsPathClass(int motionClass)
        {
            return SpaceOf(motionClass) == SpaceAbsolute;
        }

        /// <summary>
        /// True for the classes whose Animator plays the walk clip for as long as the row runs:
        /// the three path classes. The original starts every path crab in MOVING
        /// (<c>playAnimNo = 1</c> on all eight Cancer path crabs) and a path program never
        /// switches to IDLE (the only exception, BackAndForthNoYaw's endpoint turn, is a single
        /// step). SporadicWalk is not in this set: it alternates walk and pause, and its state
        /// machine decides.
        /// </summary>
        public static bool HoldsMovingAnimation(int motionClass)
        {
            return IsPathClass(motionClass);
        }

        /// <summary>只改位置的世界轴与绝对路径运动保留出生朝向。</summary>
        public static bool KeepsSpawnRotation(int motionClass)
        {
            return motionClass == ClassClouds || motionClass == ClassBob ||
                motionClass == ClassWhackAMole || motionClass == ClassHop ||
                motionClass == ClassBackAndForth;
        }

        // --- Reset and step -----------------------------------------------------

        /// <summary>
        /// Initialises one row's state from its phase seed (D-12). Classes without state or
        /// without a seed (the paths, WaitForPlayer) get their own reset.
        /// </summary>
        public static void ResetState(int motionClass, float[] state, int phaseSeed)
        {
            if (motionClass == ClassSpin) MotionMath.ResetSpin(state, phaseSeed);
            else if (motionClass == ClassFlip) MotionMath.ResetFlip(state, phaseSeed);
            else if (motionClass == ClassBob) MotionMath.ResetBob(state, phaseSeed);
            else if (motionClass == ClassSway) MotionMath.ResetSway(state, phaseSeed);
            else if (motionClass == ClassWhackAMole) MotionMath.ResetWhackAMole(state, phaseSeed);
            else if (motionClass == ClassHop) MotionMath.ResetHop(state, phaseSeed);
            else if (motionClass == ClassSporadicWalk) MotionMath.ResetSporadicWalk(state, phaseSeed);
            else if (motionClass == ClassClouds) MotionMath.ResetClouds(state, phaseSeed);
            else if (motionClass == ClassWaitForPlayer) MotionMath.ResetWaitForPlayer(state);
            else if (motionClass == ClassPathCollision) MotionMath.ResetPathCollision(state);
            else if (motionClass == ClassSlopingPath) MotionMath.ResetSlopingPath(state);
            else if (motionClass == ClassBackAndForth) MotionMath.ResetBackAndForthNoYaw(state);
            if (IsPathClass(motionClass) && state != null && state.Length >= MotionMath.PreparedPathStateFloats)
                state[2] = 0f;
        }

        /// <summary>
        /// One step of one row's program. <paramref name="offsetOrPositionM"/> is an offset in
        /// the class's space, or the absolute world position for a path class (see
        /// <see cref="SpaceOf"/>); <paramref name="eulerRad"/> is the matching euler.
        /// </summary>
        /// <remarks>
        /// Everything the class needs and the document may not carry arrives as an argument
        /// (half height, speed, hop speed, path, spawn position, observer distance), so this is
        /// a switch and nothing else: no constant of a motion lives here. A refused step (bad
        /// state, non-finite input) returns false and leaves the outputs at zero; the host
        /// keeps the previous pose.
        /// </remarks>
        public static bool TryStep(int motionClass, float[] state, float dtFrames, int phaseSeed,
            float halfHeightM, bool swayAppliesTranslation, bool loop, float speedMps,
            float hopSpeedCmPerFrame, float[] pathPointsM, int pointCount, bool pathClosed,
            Vector3 spawnPositionM, out Vector3 offsetOrPositionM, out Vector3 eulerRad)
        {
            offsetOrPositionM = Vector3.zero;
            eulerRad = Vector3.zero;
            if (motionClass == ClassSpin)
                return MotionMath.TryStepSpin(state, dtFrames, out offsetOrPositionM, out eulerRad);
            if (motionClass == ClassFlip)
                return MotionMath.TryStepFlip(state, dtFrames, out offsetOrPositionM, out eulerRad);
            if (motionClass == ClassBob)
                return MotionMath.TryStepBob(state, dtFrames, halfHeightM, out offsetOrPositionM,
                    out eulerRad);
            if (motionClass == ClassSway)
                return MotionMath.TryStepSway(state, dtFrames, halfHeightM, swayAppliesTranslation,
                    out offsetOrPositionM, out eulerRad);
            if (motionClass == ClassWhackAMole)
                return MotionMath.TryStepWhackAMole(state, dtFrames, phaseSeed, halfHeightM, loop,
                    out offsetOrPositionM, out eulerRad);
            if (motionClass == ClassHop)
                return MotionMath.TryStepHop(state, dtFrames, phaseSeed, hopSpeedCmPerFrame,
                    out offsetOrPositionM, out eulerRad);
            // The host's zone and obstacle queries are not modelled (MOTION_HOST.md 6): every
            // step is allowed and every turn candidate is open, which is exactly what the
            // editor preview assumes too.
            if (motionClass == ClassSporadicWalk)
                return MotionMath.TryStepSporadicWalk(state, dtFrames, phaseSeed, speedMps, 0x7F,
                    false, out offsetOrPositionM, out eulerRad);
            if (motionClass == ClassClouds)
                return MotionMath.TryStepClouds(state, dtFrames, phaseSeed, speedMps, 0x7F,
                    out offsetOrPositionM, out eulerRad);
            if (motionClass == ClassPathCollision)
                return MotionMath.TryStepPathCollision(state, dtFrames, spawnPositionM,
                    pathPointsM, pointCount, speedMps, halfHeightM, pathClosed,
                    out offsetOrPositionM, out eulerRad);
            if (motionClass == ClassSlopingPath)
                return MotionMath.TryStepSlopingPath(state, dtFrames, spawnPositionM,
                    pathPointsM, pointCount, speedMps, halfHeightM, pathClosed,
                    out offsetOrPositionM, out eulerRad);
            if (motionClass == ClassBackAndForth)
                return MotionMath.TryStepBackAndForthNoYaw(state, dtFrames, spawnPositionM,
                    pathPointsM, pointCount, speedMps, halfHeightM, out offsetOrPositionM,
                    out eulerRad);
            // WaitForPlayer, DraggedAlong and ClassNone have no pose of their own.
            return false;
        }

        /// <summary>
        /// <see cref="TryStep"/> for a path class from a prepared table
        /// (<see cref="MotionMath.BuildPathTable"/>): 与普通步进使用相同的世界位姿，不重复测量折线。
        /// BackAndForth needs the table of the
        /// path built open. The caller has checked <see cref="MotionMath.PathRowInputsOk"/>.
        /// </summary>
        public static bool TryStepPreparedPath(int motionClass, float[] state, float dtFrames,
            Vector3 spawnPositionM, float[] pathPointsM, float[] table, float speedMps,
            float halfHeightM, out Vector3 offsetOrPositionM, out Vector3 eulerRad)
        {
            int kind = motionClass == ClassSlopingPath ? MotionMath.PathKindSloping
                : motionClass == ClassBackAndForth ? MotionMath.PathKindBackAndForth
                : MotionMath.PathKindCollision;
            return MotionMath.TryStepPathPrepared(kind, state, dtFrames, spawnPositionM,
                pathPointsM, table, speedMps, halfHeightM, out offsetOrPositionM, out eulerRad);
        }

        /// <summary>
        /// WaitForPlayer's gate with the row's own trigger radius (LEVEL_FORMAT_V2 6.7.3
        /// <c>triggerRadiusM</c>), which is NOT the host's wake radius: 2.0 m for the size
        /// groups Cancer has, against 12 m of culling. motionId 0x00 triggers on distance and
        /// size group; 0x04 needs the original's <c>inZone &amp;&amp; parentRolled</c>, unknown
        /// (M2), so it never triggers until that is measured.
        /// </summary>
        public static bool IsTriggered(int motionIdCode, float distanceToObserverM,
            float triggerRadiusM, int sizeGroup)
        {
            if (!KatamariMath.IsFiniteFloat(distanceToObserverM) || distanceToObserverM < 0f)
                return false;
            if (!KatamariMath.IsFiniteFloat(triggerRadiusM) || !(triggerRadiusM > 0f)) return false;
            if (motionIdCode != 0x00) return false;
            if (sizeGroup > 2) return false;
            return distanceToObserverM < triggerRadiusM;
        }

        // --- Time ---------------------------------------------------------------

        /// <summary>
        /// The step in game frames for elapsed seconds: <c>clamp(seconds * 30, 0, 2)</c>
        /// (MotionMath section 12.0). A long gap (a culled row coming back, a hitch) therefore
        /// advances at most two frames and never jumps.
        /// </summary>
        public static float StepDtFrames(float elapsedSeconds)
        {
            if (!KatamariMath.IsFiniteFloat(elapsedSeconds) || elapsedSeconds <= 0f) return 0f;
            float frames = elapsedSeconds * MotionMath.GameFramesPerSecond;
            if (frames > 2f) frames = 2f;
            return frames;
        }

        /// <summary>
        /// Seconds between steps for an update rate; 0 for "every frame" (rate 0 or invalid).
        /// </summary>
        public static float IntervalSeconds(float updatesPerSecond)
        {
            if (!KatamariMath.IsFiniteFloat(updatesPerSecond) || !(updatesPerSecond > 0f)) return 0f;
            return 1f / updatesPerSecond;
        }

        /// <summary>True when a row at this rate is interpolated between its steps.</summary>
        public static bool ShouldSmooth(float updatesPerSecond)
        {
            return updatesPerSecond > 0f && updatesPerSecond < SmoothBelowUpdatesPerSecond;
        }

        /// <summary>
        /// Progress 0..1 from the previous step's pose toward the latest one. An interval of 0
        /// (every frame) is always at the latest pose.
        /// </summary>
        public static float SmoothFraction(float nowSeconds, float lastStepSeconds,
            float intervalSeconds)
        {
            if (!(intervalSeconds > 0f)) return 1f;
            float fraction = (nowSeconds - lastStepSeconds) / intervalSeconds;
            if (!KatamariMath.IsFiniteFloat(fraction)) return 1f;
            if (fraction < 0f) return 0f;
            if (fraction > 1f) return 1f;
            return fraction;
        }

        /// <summary>
        /// Rows classified (culled / near / far) this frame so that every one of
        /// <paramref name="rowCount"/> rows is visited once per <paramref name="strideFrames"/>
        /// frames: <c>ceil(rowCount / stride)</c>. A stride below 1 means every row every frame.
        /// </summary>
        public static int ClassifyBatchSize(int rowCount, int strideFrames)
        {
            if (rowCount <= 0) return 0;
            if (strideFrames <= 1) return rowCount;
            return (rowCount + strideFrames - 1) / strideFrames;
        }

        /// <summary>
        /// True when the host was not updated for longer than the gap (a parked level coming
        /// back): its schedule is re-anchored at now, so the program continues from the state it
        /// froze with instead of replaying the gap (the original catch-up was up to three steps
        /// on a stale interpolation clock).
        /// </summary>
        public static bool IsResumeGap(float lastUpdateSeconds, float nowSeconds, float gapSeconds)
        {
            float elapsed = nowSeconds - lastUpdateSeconds;
            return KatamariMath.IsFiniteFloat(elapsed) && elapsed > gapSeconds;
        }

        /// <summary>
        /// When a row is next due, anchored on the schedule rather than on "now" so a 15 Hz row
        /// stays at 15 Hz instead of at 15 Hz minus its frame jitter. If the schedule has
        /// fallen more than one interval behind (the row was culled, the frame hitched) it
        /// restarts from now.
        /// </summary>
        public static float NextDue(float previousDueSeconds, float nowSeconds, float intervalSeconds)
        {
            if (!(intervalSeconds > 0f)) return nowSeconds;
            float next = previousDueSeconds + intervalSeconds;
            if (next < nowSeconds) next = nowSeconds + intervalSeconds;
            return next;
        }

        // --- Culling and ownership ---------------------------------------------

        /// <summary>
        /// The hysteresis state machine of PROP_BEHAVIOURS 7.3: a row wakes at
        /// <c>distance &lt;= radius</c> and freezes at <c>distance &gt; radius + hysteresis</c>;
        /// in between it keeps whatever it was. Distances are squared so the caller never takes
        /// a square root. A non-finite distance keeps the current state.
        /// </summary>
        public static bool UpdateCulled(bool wasCulled, float distanceSquaredM, float wakeRadiusM,
            float hysteresisM)
        {
            if (!KatamariMath.IsFiniteFloat(distanceSquaredM) || distanceSquaredM < 0f)
                return wasCulled;
            float wake = wakeRadiusM;
            if (!KatamariMath.IsFiniteFloat(wake) || wake < 0f) wake = DefaultWakeRadiusM;
            float hysteresis = hysteresisM;
            if (!KatamariMath.IsFiniteFloat(hysteresis) || hysteresis < 0f) hysteresis = 0f;
            float freeze = wake + hysteresis;
            if (distanceSquaredM <= wake * wake) return false;
            if (distanceSquaredM > freeze * freeze) return true;
            return wasCulled;
        }

        // --- Animator budget (the one wake rule's second half) ------------------

        /// <summary>
        /// How many Animators run at once: the first game's <c>animPlayMap</c> (16, We Love
        /// Katamari REROLL+ MissionSetting). A row beyond the cap keeps its current pose.
        /// </summary>
        public const int DefaultAnimatorBudget = 16;

        /// <summary>
        /// A sleeping row takes an awake row's slot only when it is more than this many ranks
        /// nearer to the ball, so two rows around the cap do not trade places every pass.
        /// </summary>
        public const int DefaultAnimatorRankSlack = 4;

        /// <summary>
        /// Chooses which Animators run: at most <paramref name="budget"/> of the eligible rows,
        /// the ones nearest the ball, with rank hysteresis. Eligible means the row is awake by
        /// <see cref="UpdateCulled"/> (inside the wake radius, not absorbed): the cull rule decides
        /// whether a row may run at all, this decides which of the allowed ones do, so there is
        /// ONE wake rule with a distance half and a count half. Rows are compact slots; the
        /// caller applies the difference between <paramref name="awake"/> and what it applied
        /// last time.
        /// </summary>
        /// <remarks>
        /// Order of work: an awake row that is no longer eligible, or has no finite distance,
        /// sleeps; an awake set over the budget loses its farthest rows; free slots go to the
        /// nearest sleeping eligible rows; then the farthest awake row and the nearest sleeping
        /// one swap while the sleeper is nearer AND ranks more than <paramref name="slackRanks"/>
        /// places better (rank = how many eligible rows are nearer). A budget of 0 or less is
        /// "no cap": every eligible row is awake. Returns the number of slots whose flag changed.
        /// </remarks>
        public static int ReselectAwake(float[] distanceSquared, bool[] eligible, bool[] awake,
            int slotCount, int budget, int slackRanks)
        {
            if (distanceSquared == null || eligible == null || awake == null) return 0;
            int n = slotCount;
            if (n > distanceSquared.Length) n = distanceSquared.Length;
            if (n > eligible.Length) n = eligible.Length;
            if (n > awake.Length) n = awake.Length;
            if (n <= 0) return 0;
            int slack = slackRanks < 0 ? 0 : slackRanks;

            int changed = 0;
            int awakeCount = 0;
            for (int i = 0; i < n; i++)
            {
                bool usable = eligible[i] && IsUsableDistance(distanceSquared[i]);
                if (awake[i] && !usable)
                {
                    awake[i] = false;
                    changed = changed + 1;
                }
                else if (awake[i])
                {
                    awakeCount = awakeCount + 1;
                }
            }

            if (budget <= 0)
            {
                for (int i = 0; i < n; i++)
                {
                    if (awake[i] || !eligible[i] || !IsUsableDistance(distanceSquared[i])) continue;
                    awake[i] = true;
                    changed = changed + 1;
                }
                return changed;
            }

            while (awakeCount > budget)
            {
                int farthest = FarthestAwake(distanceSquared, awake, n);
                if (farthest < 0) break;
                awake[farthest] = false;
                awakeCount = awakeCount - 1;
                changed = changed + 1;
            }
            while (awakeCount < budget)
            {
                int nearest = NearestSleeping(distanceSquared, eligible, awake, n);
                if (nearest < 0) break;
                awake[nearest] = true;
                awakeCount = awakeCount + 1;
                changed = changed + 1;
            }

            for (int guard = 0; guard < budget; guard++)
            {
                int far = FarthestAwake(distanceSquared, awake, n);
                int near = NearestSleeping(distanceSquared, eligible, awake, n);
                if (far < 0 || near < 0) break;
                if (!(distanceSquared[near] < distanceSquared[far])) break;
                int rankFar = EligibleRank(distanceSquared, eligible, n, distanceSquared[far]);
                int rankNear = EligibleRank(distanceSquared, eligible, n, distanceSquared[near]);
                if (rankFar - rankNear <= slack) break;
                awake[far] = false;
                awake[near] = true;
                changed = changed + 2;
            }
            return changed;
        }

        private static bool IsUsableDistance(float distanceSquared)
        {
            return KatamariMath.IsFiniteFloat(distanceSquared) && distanceSquared >= 0f;
        }

        private static int FarthestAwake(float[] distanceSquared, bool[] awake, int n)
        {
            int best = -1;
            float bestDistance = -1f;
            for (int i = 0; i < n; i++)
            {
                if (!awake[i] || !(distanceSquared[i] > bestDistance)) continue;
                best = i;
                bestDistance = distanceSquared[i];
            }
            return best;
        }

        private static int NearestSleeping(float[] distanceSquared, bool[] eligible, bool[] awake, int n)
        {
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                if (awake[i] || !eligible[i] || !IsUsableDistance(distanceSquared[i])) continue;
                if (best >= 0 && !(distanceSquared[i] < bestDistance)) continue;
                best = i;
                bestDistance = distanceSquared[i];
            }
            return best;
        }

        private static int EligibleRank(float[] distanceSquared, bool[] eligible, int n, float distance)
        {
            int rank = 0;
            for (int i = 0; i < n; i++)
            {
                if (eligible[i] && IsUsableDistance(distanceSquared[i]) && distanceSquared[i] < distance)
                    rank = rank + 1;
            }
            return rank;
        }

        /// <summary>
        /// The radius inside which a mover writes its pose every frame: the ball's collision
        /// radius plus the margin. A non-finite or negative margin falls back to the default; a
        /// non-finite radius counts as 0.
        /// </summary>
        public static float NearRadiusM(float ballRadiusM, float marginM)
        {
            float radius = KatamariMath.IsFiniteFloat(ballRadiusM) && ballRadiusM > 0f ? ballRadiusM : 0f;
            float margin = KatamariMath.IsFiniteFloat(marginM) && marginM >= 0f ? marginM : DefaultNearMarginM;
            return radius + margin;
        }

        /// <summary>
        /// Near/far classification from a squared distance. A non-finite distance keeps the
        /// current state; a non-finite radius makes everything near.
        /// </summary>
        public static bool UpdateFar(bool wasFar, float distanceSquaredM, float nearRadiusSquaredM)
        {
            if (!KatamariMath.IsFiniteFloat(distanceSquaredM) || distanceSquaredM < 0f) return wasFar;
            if (!KatamariMath.IsFiniteFloat(nearRadiusSquaredM)) return false;
            return distanceSquaredM > nearRadiusSquaredM;
        }

        /// <summary>
        /// Whether a row writes its transform this frame. Near rows behave exactly as before the
        /// far-write change (smooth rows every frame, stepped rows on the frames their pose
        /// changed, riders when their parent moved); a FAR row (beyond
        /// <see cref="NearRadiusM"/>) writes only when its own program produced a new pose or its
        /// parent wrote this frame, because nothing that reads transforms (absorb, blocking) can
        /// see it. The pose written is always the one for the current time, so a skipped frame only
        /// delays it, it never makes it wrong.
        /// </summary>
        /// <param name="wroteBefore">False until the row has written once (the first write is
        /// unconditional).</param>
        /// <param name="stepRanOrChanged">A smooth row: its program stepped this frame; a stepped
        /// (30 Hz) row: its step produced a pose different from the previous one.</param>
        /// <param name="riding">The row follows a parent row.</param>
        /// <param name="parentWroteThisFrame">The parent row wrote its pose this frame.</param>
        public static bool ShouldWritePose(bool wroteBefore, bool near, bool smooth,
            bool stepRanOrChanged, bool riding, bool parentWroteThisFrame)
        {
            if (!wroteBefore || stepRanOrChanged) return true;
            if (riding && parentWroteThisFrame) return true;
            return smooth && near;
        }

        /// <summary>
        /// True when two step outputs are bit-for-bit the same pose request (a resting hop, a
        /// whack-a-mole holding at the top): the previous pose is still right, so the standalone
        /// pose is not recomputed and the transform is not written.
        /// </summary>
        public static bool SamePoseRequest(Vector3 offsetA, Vector3 eulerA, Vector3 offsetB,
            Vector3 eulerB)
        {
            return offsetA.x == offsetB.x && offsetA.y == offsetB.y && offsetA.z == offsetB.z
                && eulerA.x == eulerB.x && eulerA.y == eulerB.y && eulerA.z == eulerB.z;
        }

        /// <summary>
        /// True when the prop is not where the host last put it: somebody else (the absorb
        /// attach, a stack fall, a round reset) has taken it, and the host must stop writing.
        /// </summary>
        public static bool HasDrifted(Vector3 lastWrittenM, Vector3 currentM, float toleranceM)
        {
            if (!KatamariMath.IsFiniteVector(lastWrittenM) || !KatamariMath.IsFiniteVector(currentM))
                return true;
            float tolerance = toleranceM;
            if (!KatamariMath.IsFiniteFloat(tolerance) || tolerance < 0f)
                tolerance = DefaultDriftToleranceM;
            float dx = currentM.x - lastWrittenM.x;
            float dy = currentM.y - lastWrittenM.y;
            float dz = currentM.z - lastWrittenM.z;
            return dx * dx + dy * dy + dz * dz > tolerance * tolerance;
        }

        /// <summary>
        /// <see cref="HasDrifted"/> with the tolerance already squared and no per-call
        /// sanitising (the host does that once): <c>!(d2 &lt;= tolerance^2)</c>, so a non-finite
        /// pose is drift too.
        /// </summary>
        public static bool HasDriftedSquared(Vector3 lastWrittenM, Vector3 currentM,
            float toleranceSquaredM)
        {
            float dx = currentM.x - lastWrittenM.x;
            float dy = currentM.y - lastWrittenM.y;
            float dz = currentM.z - lastWrittenM.z;
            return !(dx * dx + dy * dy + dz * dz <= toleranceSquaredM);
        }

        /// <summary>The squared drift tolerance, with the same fallback <see cref="HasDrifted"/> applies.</summary>
        public static float DriftToleranceSquared(float toleranceM)
        {
            float tolerance = toleranceM;
            if (!KatamariMath.IsFiniteFloat(tolerance) || tolerance < 0f)
                tolerance = DefaultDriftToleranceM;
            return tolerance * tolerance;
        }

        // --- Pose composition ---------------------------------------------------

        /// <summary>
        /// A unit quaternion's inverse (its conjugate), without the engine native.
        /// </summary>
        public static Quaternion Conjugate(Quaternion rotation)
        {
            return new Quaternion(-rotation.x, -rotation.y, -rotation.z, rotation.w);
        }

        /// <summary>
        /// Euler radians to a quaternion in Unity's <c>Quaternion.Euler(x, y, z)</c> order
        /// (Z first, then X, then Y). The one-axis cases, which are all but one class, are a
        /// single sine and cosine.
        /// </summary>
        public static Quaternion EulerToQuaternion(Vector3 eulerRad)
        {
            float x = eulerRad.x;
            float y = eulerRad.y;
            float z = eulerRad.z;
            if (x == 0f && z == 0f)
            {
                float half = 0.5f * y;
                return new Quaternion(0f, Mathf.Sin(half), 0f, Mathf.Cos(half));
            }
            if (y == 0f && z == 0f)
            {
                float half = 0.5f * x;
                return new Quaternion(Mathf.Sin(half), 0f, 0f, Mathf.Cos(half));
            }
            if (x == 0f && y == 0f)
            {
                float half = 0.5f * z;
                return new Quaternion(0f, 0f, Mathf.Sin(half), Mathf.Cos(half));
            }
            float sx = Mathf.Sin(0.5f * x);
            float cx = Mathf.Cos(0.5f * x);
            float sy = Mathf.Sin(0.5f * y);
            float cy = Mathf.Cos(0.5f * y);
            float sz = Mathf.Sin(0.5f * z);
            float cz = Mathf.Cos(0.5f * z);
            // q = (qy * qx) * qz, with qy = (0, sy, 0, cy), qx = (sx, 0, 0, cx),
            // qz = (0, 0, sz, cz); a is the product qy * qx.
            float ax = cy * sx;
            float ay = sy * cx;
            float az = -sy * sx;
            float aw = cy * cx;
            return new Quaternion(
                ax * cz + ay * sz,
                -ax * sz + ay * cz,
                aw * sz + az * cz,
                aw * cz - az * sz);
        }

        /// <summary>
        /// The pose a class's step puts the prop at on its own, with no parent: spawn-local
        /// classes compose onto the spawn pose, world-axis classes add their offset in world
        /// axes, absolute classes are the pose.
        /// </summary>
        public static void StandalonePose(int motionClass, Vector3 spawnPositionM,
            Quaternion spawnRotation, Vector3 offsetOrPositionM, Vector3 eulerRad,
            out Vector3 positionM, out Quaternion rotation)
        {
            StandalonePoseIn(SpaceOf(motionClass), KeepsSpawnRotation(motionClass), spawnPositionM,
                spawnRotation, offsetOrPositionM, eulerRad, out positionM, out rotation);
        }

        /// <summary>
        /// <see cref="StandalonePose"/> with the class lookups (<see cref="SpaceOf"/>,
        /// <see cref="KeepsSpawnRotation"/>) already done: the host resolves them once per row.
        /// </summary>
        public static void StandalonePoseIn(int space, bool keepsSpawnRotation,
            Vector3 spawnPositionM, Quaternion spawnRotation, Vector3 offsetOrPositionM,
            Vector3 eulerRad, out Vector3 positionM, out Quaternion rotation)
        {
            if (space == SpaceAbsolute)
            {
                positionM = offsetOrPositionM;
                rotation = keepsSpawnRotation ? spawnRotation : EulerToQuaternion(eulerRad);
                return;
            }
            if (space == SpaceWorldAxis)
            {
                positionM = spawnPositionM + offsetOrPositionM;
                rotation = keepsSpawnRotation ? spawnRotation : EulerToQuaternion(eulerRad);
                return;
            }
            positionM = spawnPositionM + spawnRotation * offsetOrPositionM;
            rotation = spawnRotation * EulerToQuaternion(eulerRad);
        }

        /// <summary>
        /// Carries a child's standalone pose with its parent's motion:
        /// <c>world(child) = world(parent) * inverse(spawn(parent)) * own(child)</c> for
        /// <see cref="InheritFull"/>; for <see cref="InheritPosition"/> only the parent's
        /// translation is added. <see cref="InheritNone"/> returns the pose unchanged.
        /// </summary>
        /// <param name="parentSpawnRotationInverse">Conjugate of the parent's spawn rotation,
        /// computed once by the host.</param>
        public static void CarryByParent(int inherit, Vector3 parentWorldPositionM,
            Quaternion parentWorldRotation, Vector3 parentSpawnPositionM,
            Quaternion parentSpawnRotationInverse, Vector3 ownPositionM, Quaternion ownRotation,
            out Vector3 positionM, out Quaternion rotation)
        {
            positionM = ownPositionM;
            rotation = ownRotation;
            if (inherit == InheritPosition)
            {
                positionM = ownPositionM + (parentWorldPositionM - parentSpawnPositionM);
                return;
            }
            if (inherit != InheritFull) return;
            Quaternion carry = parentWorldRotation * parentSpawnRotationInverse;
            positionM = carry * ownPositionM + (parentWorldPositionM - carry * parentSpawnPositionM);
            rotation = carry * ownRotation;
        }

        /// <summary>
        /// The speed in metres per second a row runs at, resolved once at import time:
        /// a path record's own speed first (6.7.4 "优先于逐类型档"), then the explicit
        /// override, then the type table (<c>defs[].speedIndex</c>, cm per 30 Hz frame).
        /// Returns 0 when nothing resolves; the importer reports that.
        /// </summary>
        public static float ResolveSpeedMps(int speedSourceCode, float pathSpeedCmPerSec,
            bool hasPathSpeed, float explicitCmPerSec, int speedIndex)
        {
            if (speedSourceCode == SpeedSourcePath && hasPathSpeed)
                return pathSpeedCmPerSec * MotionMath.MetresPerCentimetre;
            if (speedSourceCode == SpeedSourceExplicit)
                return explicitCmPerSec * MotionMath.MetresPerCentimetre;
            if (speedSourceCode == SpeedSourceNone) return 0f;
            if (speedIndex < 0) return 0f;
            return MotionMath.SpeedCmPerFrame(speedIndex) * MotionMath.MetresPerCentimetre *
                MotionMath.GameFramesPerSecond;
        }

        public const int SpeedSourceNone = 0;
        public const int SpeedSourceType = 1;
        public const int SpeedSourcePath = 2;
        public const int SpeedSourceExplicit = 3;

        /// <summary>The speed source code of <c>motions[].speed.source</c>.</summary>
        public static int SpeedSourceFromName(string name)
        {
            if (name == "type") return SpeedSourceType;
            if (name == "path") return SpeedSourcePath;
            if (name == "explicit") return SpeedSourceExplicit;
            return SpeedSourceNone;
        }

        /// <summary>props[].inherit as the serialized code ("none"/null is none).</summary>
        public static int InheritFromName(string name)
        {
            if (name == "full") return InheritFull;
            if (name == "position") return InheritPosition;
            return InheritNone;
        }
    }
}
