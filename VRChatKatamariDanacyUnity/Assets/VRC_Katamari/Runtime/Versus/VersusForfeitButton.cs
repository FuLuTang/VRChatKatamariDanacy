using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRCKatamari.Riding;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The in-field forfeit (VERSUS_MODE B5): a small button on the rider's panels, shown only while the local player is
    /// in a running round. Press twice within a few seconds and the player gives up the round
    /// (<see cref="VersusMatch.RequestLeave"/>: after the lock the owner flags the cell, and the round ends when fewer
    /// than two players remain); the local flow then takes the player back to the versus area
    /// (<see cref="VersusMatchMath.HasForfeited"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Why here and why twice. During a round the player rides the ball inside the level island and cannot reach the
    /// west-wall board, whose give-up button is the only other way out. The rider already has a panel that hangs in view
    /// with the "get off" button (<see cref="BallRideExitButton"/>, press twice); this button copies that pattern and sits
    /// on the same panel root, so it costs no new input binding and no menu. The second press is the guard against a
    /// stray click: the trigger that charges a dash also raises Interact, so a charge aimed at the panel is ignored
    /// (<see cref="BallRideStation.ShouldIgnoreDashInteract"/>), as on the exit button.
    /// </para>
    /// <para>
    /// Object layout: its own GameObject under the panel with a trigger collider and this behaviour; <c>face</c> is the
    /// visible part, switched with the collider. Local state only.
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusForfeitButton : UdonSharpBehaviour
    {
        [SerializeField] private VersusMatch match;
        [SerializeField] private VersusLocalFlow flow;
        [Tooltip("Optional: a dash charge aimed at the panel must not press the button.")]
        [SerializeField] private BallRideStation ride;
        [Tooltip("What is seen: shown only while the button can be pressed.")]
        [SerializeField] private GameObject face;
        [SerializeField] private Collider pressCollider;
        [SerializeField] private TextMeshProUGUI label;
        [Tooltip("Seconds the second press may follow the first.")]
        [SerializeField] private float confirmSeconds = 3f;

        private bool armed;
        private float armedAt;
        private bool shown;
        private bool initialised;
        private bool requested;

        public override void Interact()
        {
            if (match == null || flow == null) return;
            if (ride != null && ride.ShouldIgnoreDashInteract()) return;
            if (!CanForfeit()) return;
            if (armed && Time.time - armedAt <= confirmSeconds)
            {
                armed = false;
                requested = true;
                WriteLabel(VersusSwallowMath.ForfeitDoneLabel);
                Debug.Log("[versus] forfeit requested from the field");
                match.RequestLeave();
                return;
            }
            armed = true;
            armedAt = Time.time;
            WriteLabel(VersusSwallowMath.ForfeitArmedLabel);
        }

        private void Update()
        {
            bool can = match != null && flow != null && CanForfeit();
            if (!can) requested = false;
            if (can != shown || !initialised)
            {
                initialised = true;
                shown = can;
                if (face != null) face.SetActive(can);
                if (pressCollider != null) pressCollider.enabled = can;
                armed = false;
                WriteLabel(VersusSwallowMath.ForfeitIdleLabel);
            }
            if (armed && Time.time - armedAt > confirmSeconds)
            {
                armed = false;
                WriteLabel(requested ? VersusSwallowMath.ForfeitDoneLabel : VersusSwallowMath.ForfeitIdleLabel);
            }
        }

        // In a running round that this client entered and still holds a cell in.
        private bool CanForfeit()
        {
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return false;
            if (!flow.IsInRound() || match.GetPhase() != VersusMatchMath.PhasePlaying) return false;
            return match.RosterIndexOf(me.playerId) >= 0;
        }

        private void WriteLabel(string text)
        {
            if (label != null) label.text = text;
        }
    }
}
