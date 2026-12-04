using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRCKatamari.Hub;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// What the local player does about the round: walk the roster entry into the level at the
    /// go time, and walk back to the hub when the round is over. It reads <see cref="VersusMatch"/>
    /// and drives the same launcher the solo cards use; it owns no synced state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why it works without a second launcher. Every client has its own copy of the scene, its own
    /// island switch and its own motor; <c>TeleportTo</c> only moves the local player anyway. So
    /// "all players enter the same island" is eight local entries into eight copies of the same
    /// island at the same server time, each from its own spawn point. The one thing the solo
    /// launcher could not do was start from a given point: <see cref="LevelSwitchHost.SetStartOverride"/>
    /// gives the next switch that point, and the launcher switches whenever an override is pending
    /// (even into the level that is already active, so a second round starts from the new slot).
    /// </para>
    /// <para>
    /// Both moves are decided from the synced phase, the start time and the server clock
    /// (<see cref="VersusMatchMath.ShouldBeInRound"/>, <see cref="VersusMatchMath.ShouldReturn"/>),
    /// not from a network event, so every client acts at the same server instant and a client
    /// that missed an intermediate phase still does the right thing. A refused launcher call
    /// (cool-down, a state it does not start from) is retried every 0.25 s for a few seconds.
    /// </para>
    /// <para>
    /// Where the player goes back to. A round that ended or was cancelled sends every player who
    /// entered to the versus area, to the standing point of the roster cell they had (the points of
    /// <see cref="VersusMatch.GetReturnTransform"/>, facing the north-wall board), not to the hub
    /// atrium. The launcher's return still does the leaving (seat, level, island, the one tail every
    /// return runs); this flow only gives it the destination first
    /// (<see cref="HubLevelLauncher.SetReturnOverride"/>), so the player lands on the point at once
    /// with no stop at the hub spawn. <see cref="UpdateHome"/> then checks where the player ended
    /// up and moves them only if the override was not used. A player who never entered (a spectator,
    /// a latecomer) is not moved.
    /// </para>
    /// <para>
    /// Not here yet: waiting for everybody to be seated before the clock starts (VERSUS_MODE 2.3).
    /// Nobody sees anybody else's ball before B3, so the round clock starts at the go time and a
    /// slow arrival only loses its own seconds.
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusLocalFlow : UdonSharpBehaviour
    {
        [SerializeField] private VersusMatch match;
        [SerializeField] private HubLevelLauncher launcher;
        [SerializeField] private LevelSwitchHost levelSwitch;

        [SerializeField] private float retryIntervalSeconds = 0.25f;
        [SerializeField] private int enterAttemptLimit = 12;
        [SerializeField] private int returnAttemptLimit = 40;

        // The round (its start time) this client entered / went home from; -1 = none.
        private double enteredStart = -1.0;
        private double returnedStart = -1.0;
        private float nextAttempt;
        private int attempts;
        private string returnCause = "";

        // The roster cell this client entered with (its standing point on the way back); -1 = none.
        private int enteredCell = -1;
        private int enteredSlot = -1;
        // After a successful return request: wait for the launcher to finish, then check the landing.
        private bool homePending;
        private bool homeSawPending;
        private float homeDeadline;

        private void Update()
        {
            if (match == null || launcher == null || levelSwitch == null) return;
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return;

            if (homePending)
            {
                UpdateHome(me);
                return;
            }

            double now = Networking.GetServerTimeInSeconds();
            int phase = match.GetPhase();
            double start = match.GetStartTime();

            // Inside a round: go home when it is over.
            if (enteredStart >= 0.0 && returnedStart != enteredStart)
            {
                // A forfeit (the in-field button) flags this client's cell; the round goes on for the others.
                bool forfeited = VersusMatchMath.HasForfeited(match.GetRosterId(enteredCell), me.playerId);
                if (forfeited || VersusMatchMath.ShouldReturn(phase, now, enteredStart, start))
                {
                    returnCause = "phase=" + phase + " clockEnd=" + (now >= VersusMatchMath.PlayEnd(enteredStart))
                        + " newRound=" + (start != enteredStart) + " forfeit=" + forfeited;
                    TryReturn();
                }
                return;
            }

            if (enteredStart == start) return;
            if (!VersusMatchMath.ShouldBeInRound(phase, now, start)) return;
            if (match.RosterIndexOf(me.playerId) < 0) return;
            if (Time.time < nextAttempt) return;
            TryEnter(me, start);
        }

        private void TryEnter(VRCPlayerApi me, double start)
        {
            Transform spawn = match.GetSpawnTransformForPlayer(me.playerId);
            int levelIndex = match.GetHubLevelIndex();
            if (spawn == null || levelIndex < 0)
            {
                // Nothing to enter with: do not keep asking.
                Debug.LogWarning("[versus] cannot enter: no spawn point for player " + me.playerId
                    + " slot=" + match.GetSpawnSlot(match.RosterIndexOf(me.playerId)) + " map=" + match.GetMapIndex());
                GiveUp(start);
                return;
            }

            levelSwitch.SetStartOverride(spawn.position, VersusSpawnMath.WrapDegrees(spawn.eulerAngles.y));
            int reason;
            if (launcher.TryStartLevel(levelIndex, out reason))
            {
                enteredStart = start;
                enteredCell = match.RosterIndexOf(me.playerId);
                enteredSlot = match.GetSpawnSlot(enteredCell);
                attempts = 0;
                Debug.Log("[versus] entering cell=" + enteredCell + " slot=" + enteredSlot
                    + " level=" + levelIndex + " at " + spawn.position);
                return;
            }

            // The launcher refused before it used the override: do not leave it pending for a solo start.
            levelSwitch.ClearStartOverride();
            attempts = attempts + 1;
            nextAttempt = Time.time + retryIntervalSeconds;
            if (attempts >= enterAttemptLimit)
            {
                Debug.LogWarning("[versus] entering refused " + attempts + " times, last reason=" + reason
                    + "; giving up this round");
                GiveUp(start);
            }
        }

        private void TryReturn()
        {
            if (Time.time < nextAttempt) return;
            int reason;
            Transform point = match.GetReturnTransform(enteredCell);
            if (point != null) launcher.SetReturnOverride(point.position, point.rotation);
            if (launcher.TryReturnToRoomFor("versus", out reason))
            {
                returnedStart = enteredStart;
                attempts = 0;
                homePending = true;
                homeSawPending = false;
                homeDeadline = Time.time + 3f;
                Debug.Log("[versus] returning round=" + enteredStart + " cell=" + enteredCell + " cause: " + returnCause);
                return;
            }
            // Refused before the launcher took the destination: do not leave it for the next return.
            launcher.ClearReturnOverride();
            attempts = attempts + 1;
            nextAttempt = Time.time + retryIntervalSeconds;
            if (attempts >= returnAttemptLimit)
            {
                Debug.LogWarning("[versus] return refused " + attempts + " times, last reason=" + reason);
                returnedStart = enteredStart;
            }
        }

        // Waits until the launcher's return is done, then checks that the player stands at the point of
        // the cell. The launcher took it as its destination, so this normally finds the player there and
        // does nothing; it moves them only when they ended up elsewhere (a return that was already in
        // flight toward the room point took no override, or the launcher recovered by another route).
        // Gives up waiting after 3 s without the launcher ever reporting a return in flight.
        private void UpdateHome(VRCPlayerApi me)
        {
            if (launcher.IsReturnPending())
            {
                homeSawPending = true;
                return;
            }
            if (!homeSawPending && Time.time < homeDeadline) return;

            homePending = false;
            Transform point = match.GetReturnTransform(enteredCell);
            if (point == null)
            {
                Debug.LogWarning("[versus] no standing point for cell " + enteredCell + "; staying where the hub put the player");
                return;
            }
            Vector3 here = me.GetPosition();
            float dx = here.x - point.position.x;
            float dz = here.z - point.position.z;
            if (dx * dx + dz * dz <= 4f)
            {
                Debug.Log("[versus] back in the versus area cell=" + enteredCell + " at " + here);
                return;
            }
            me.TeleportTo(point.position, point.rotation);
            Debug.LogWarning("[versus] the return did not land on the standing point; moved the player to cell "
                + enteredCell + " at " + point.position);
        }

        // Marks the round as handled so the loop stops asking.
        private void GiveUp(double start)
        {
            enteredStart = start;
            returnedStart = start;
            enteredCell = -1;
            enteredSlot = -1;
            attempts = 0;
        }

        /// <summary>True from the moment this client entered a round until it went home.</summary>
        public bool IsInRound()
        {
            return enteredStart >= 0.0 && returnedStart != enteredStart;
        }
    }
}
