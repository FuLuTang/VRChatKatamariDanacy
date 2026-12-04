using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRCKatamari.BallMotor;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The eight ball objects of a round and what is done between the local ball and the others': the bounce
    /// off a remote ball, and the throttled <c>[versus-sync]</c> measurement line. It owns no synced state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The pool is built in the scene by the assembler (no <c>Instantiate</c> at run time); the object of index k
    /// belongs to roster cell k from the lock of the round, which is how "assigned on entry" works: the cell
    /// is the index, the cell's player claims it when they enter (<see cref="VersusBallSync"/>).
    /// </para>
    /// <para>
    /// Bounce (B3). While the local ball is in the round, each frame the drawn remote ball nearest in time
    /// is tested against it (<see cref="VersusBounceMath.TryBounce"/>) and the local ball's own velocity gets
    /// the push (<c>KatamariBallMotor.AddPlanarVelocity</c>). Only the local ball is touched; the other
    /// player's client does the same for theirs. A ratio large enough to swallow is the ledger's business
    /// (<see cref="VersusSwallowClient"/> asks it); the bounce stays as it is. A local ball that waits to respawn after
    /// being swallowed is not pushed.
    /// </para>
    /// <para>
    /// The <c>[versus-sync]</c> line, every <c>logIntervalSeconds</c> while the local player is in the round:
    /// this client's outgoing messages, bytes (from <c>OnPostSerialization</c>), average and largest message,
    /// messages per second, why they were sent, clogged skips (<c>Networking.IsClogged</c>), the same for the
    /// attached-props message, and for each remote ball the messages per second received, how many frames were
    /// extrapolated or held, and the time since the last message. Read these to replace the estimates of
    /// VERSUS_MODE section 3.3.
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusBallPool : UdonSharpBehaviour
    {
        [SerializeField] private VersusMatch match;
        [SerializeField] private VersusLocalFlow flow;
        [SerializeField] private KatamariBallMotor motor;
        [Tooltip("The eight ball objects, by roster cell.")]
        [SerializeField] private VersusBallSync[] balls;
        [SerializeField] private VersusBallProps[] props;
        [Tooltip("The shared ledger: the local ball is not pushed while it waits to respawn.")]
        [SerializeField] private VersusLedger ledger;

        [Header("Bounce")]
        [SerializeField] private bool bounceEnabled = true;
        [SerializeField] private float restitution = VersusBounceMath.DefaultRestitution;
        [SerializeField] private float separationGain = VersusBounceMath.DefaultSeparationGain;
        [SerializeField] private float maxDeltaMps = VersusBounceMath.DefaultMaxDeltaMps;

        [Header("Log")]
        [Tooltip("Seconds between [versus-sync] lines.")]
        [SerializeField] private float logIntervalSeconds = 5f;

        private float windowStart;
        private bool wasInRound;
        private float nextBounceLog;
        private int bounceCount;
        private int bounceFrames;

        private void Update()
        {
            if (match == null || flow == null || balls == null) return;
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return;
            bool inRound = flow.IsInRound() && match.GetPhase() == VersusMatchMath.PhasePlaying;
            if (inRound && !wasInRound) StartWindow();
            wasInRound = inRound;
            if (!inRound) return;

            if (bounceEnabled && motor != null && !OwnBallWaits(me)) Bounce(me);
            if (Time.time - windowStart >= logIntervalSeconds) LogWindow(me);
        }

        private bool OwnBallWaits(VRCPlayerApi me)
        {
            if (ledger == null) return false;
            int cell = match.RosterIndexOf(me.playerId);
            return cell >= 0 && ledger.GetLifeState(cell) == VersusSwallowMath.LifeRespawnPending;
        }

        private void Bounce(VRCPlayerApi me)
        {
            Vector3 own = motor.GetCenterWorld();
            Vector3 ownVelocity = motor.GetPlanarVelocity();
            float ownRadius = motor.GetCollisionRadiusWorldM();
            float pushX = 0f;
            float pushZ = 0f;
            bool touched = false;
            for (int i = 0; i < balls.Length; i++)
            {
                VersusBallSync other = balls[i];
                if (other == null || !other.IsShowing()) continue;
                Vector3 there = other.GetDrawnPosition();
                Vector3 thereVelocity = other.GetNewestVelocity();
                float deltaX;
                float deltaZ;
                if (!VersusBounceMath.TryBounce(own.x, own.y, own.z, ownVelocity.x, ownVelocity.z, ownRadius,
                    there.x, there.y, there.z, thereVelocity.x, thereVelocity.z, other.GetDrawnRadius(),
                    restitution, separationGain, maxDeltaMps,
                    VersusBallPoolMath.TieBreak(me.playerId, match.GetRosterId(other.GetCell())),
                    out deltaX, out deltaZ)) continue;
                pushX = pushX + deltaX;
                pushZ = pushZ + deltaZ;
                touched = true;
            }
            if (!touched) return;
            motor.AddPlanarVelocity(new Vector3(pushX, 0f, pushZ));
            bounceFrames = bounceFrames + 1;
            if (Time.time >= nextBounceLog)
            {
                nextBounceLog = Time.time + 2f;
                bounceCount = bounceCount + 1;
                Debug.Log("[versus-sync] bounce push=(" + pushX.ToString("F2") + ", " + pushZ.ToString("F2")
                    + ") m/s, frames so far " + bounceFrames);
            }
        }

        // ------------------------------------------------------------------ the measurement line

        private void StartWindow()
        {
            windowStart = Time.time;
            match.ResetOutWindow();
            for (int i = 0; i < balls.Length; i++)
            {
                if (balls[i] != null) balls[i].ResetWindow();
            }
            if (props == null) return;
            for (int i = 0; i < props.Length; i++)
            {
                if (props[i] != null) props[i].ResetWindow();
            }
        }

        private void LogWindow(VRCPlayerApi me)
        {
            float seconds = Time.time - windowStart;
            if (seconds < 0.5f) return;
            string line = "[versus-sync] " + seconds.ToString("F1") + " s window, player " + me.playerId
                + ", remote balls " + VersusBallPoolMath.RemoteCount(RosterCopy(), me.playerId) + ": ";

            for (int i = 0; i < balls.Length; i++)
            {
                VersusBallSync ball = balls[i];
                if (ball == null) continue;
                if (ball.IsWriting() || ball.GetOutMessages() > 0)
                {
                    int messages = ball.GetOutMessages();
                    int bytes = ball.GetOutBytes();
                    line = line + "OUT cell " + ball.GetCell() + " msgs=" + messages + " (" + (messages / seconds).ToString("F1")
                        + "/s) bytes=" + bytes + " (" + (bytes / seconds).ToString("F0") + " B/s) avg="
                        + (messages > 0 ? (bytes / messages) : 0) + " max=" + ball.GetOutMaxBytes()
                        + " payload=" + VersusBallSyncMath.PayloadBytes
                        + " why[first/flags/diam/pos/vel/beat]=" + ball.GetReasonCount(VersusBallSyncMath.ReasonFirst)
                        + "/" + ball.GetReasonCount(VersusBallSyncMath.ReasonFlags)
                        + "/" + ball.GetReasonCount(VersusBallSyncMath.ReasonDiameter)
                        + "/" + ball.GetReasonCount(VersusBallSyncMath.ReasonPosition)
                        + "/" + ball.GetReasonCount(VersusBallSyncMath.ReasonVelocity)
                        + "/" + ball.GetReasonCount(VersusBallSyncMath.ReasonHeartbeat)
                        + " clogged=" + ball.GetClogSkips() + " failed=" + ball.GetOutFailures()
                        + " total=" + ball.GetTotalOutMessages() + " msgs/" + ball.GetTotalOutBytes() + " B; ";
                }
                else if (ball.GetInMessages() > 0 || ball.IsShowing())
                {
                    int frames = ball.GetFrames();
                    line = line + "IN cell " + ball.GetCell() + " msgs=" + ball.GetInMessages() + " ("
                        + (ball.GetInMessages() / seconds).ToString("F1") + "/s) extrapolated="
                        + ball.GetExtrapolatedFrames() + "/" + frames + " held=" + ball.GetHeldFrames()
                        + " lastHeard=" + ball.GetSecondsSinceReceived().ToString("F2") + " s shown="
                        + ball.IsShowing() + "; ";
                }
            }
            if (props != null)
            {
                int outMessages = 0;
                int outBytes = 0;
                int outMax = 0;
                int inMessages = 0;
                for (int i = 0; i < props.Length; i++)
                {
                    if (props[i] == null) continue;
                    outMessages = outMessages + props[i].GetOutMessages();
                    outBytes = outBytes + props[i].GetOutBytes();
                    if (props[i].GetOutMaxBytes() > outMax) outMax = props[i].GetOutMaxBytes();
                    inMessages = inMessages + props[i].GetInMessages();
                }
                line = line + "PROPS out msgs=" + outMessages + " bytes=" + outBytes + " max=" + outMax + " in msgs="
                    + inMessages + "; bounce frames=" + bounceFrames;
            }
            int arbiterMessages = match.GetOutMessages();
            if (arbiterMessages > 0 || match.GetOutFailures() > 0)
            {
                line = line + "; ARBITER out msgs=" + arbiterMessages + " (" + (arbiterMessages / seconds).ToString("F1")
                    + "/s) bytes=" + match.GetOutBytes() + " avg=" + (arbiterMessages > 0 ? match.GetOutBytes() / arbiterMessages : 0)
                    + " max=" + match.GetOutMaxBytes() + " failed=" + match.GetOutFailures();
            }
            Debug.Log(line);
            StartWindow();
        }

        // The arbiter has no bulk getter for the roster; the eight cells are read one by one.
        private int[] rosterCopy = new int[8];

        private int[] RosterCopy()
        {
            for (int i = 0; i < rosterCopy.Length; i++) rosterCopy[i] = match.GetRosterId(i);
            return rosterCopy;
        }
    }
}
