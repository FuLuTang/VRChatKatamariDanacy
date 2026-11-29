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

        private void Update()
        {
            if (match == null || launcher == null || levelSwitch == null) return;
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return;

            double now = Networking.GetServerTimeInSeconds();
            int phase = match.GetPhase();
            double start = match.GetStartTime();

            // Inside a round: go home when it is over.
            if (enteredStart >= 0.0 && returnedStart != enteredStart)
            {
                if (VersusMatchMath.ShouldReturn(phase, now, enteredStart, start))
                {
                    returnCause = "phase=" + phase + " clockEnd=" + (now >= VersusMatchMath.PlayEnd(enteredStart))
                        + " newRound=" + (start != enteredStart);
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
                attempts = 0;
                Debug.Log("[versus] entering slot=" + match.GetSpawnSlot(match.RosterIndexOf(me.playerId))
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
            if (launcher.TryReturnToRoomFor("versus", out reason))
            {
                returnedStart = enteredStart;
                attempts = 0;
                Debug.Log("[versus] returned to the hub round=" + enteredStart + " cause: " + returnCause);
                return;
            }
            attempts = attempts + 1;
            nextAttempt = Time.time + retryIntervalSeconds;
            if (attempts >= returnAttemptLimit)
            {
                Debug.LogWarning("[versus] return refused " + attempts + " times, last reason=" + reason);
                returnedStart = enteredStart;
            }
        }

        // Marks the round as handled so the loop stops asking.
        private void GiveUp(double start)
        {
            enteredStart = start;
            returnedStart = start;
            attempts = 0;
        }

        /// <summary>True from the moment this client entered a round until it went home.</summary>
        public bool IsInRound()
        {
            return enteredStart >= 0.0 && returnedStart != enteredStart;
        }
    }
}
