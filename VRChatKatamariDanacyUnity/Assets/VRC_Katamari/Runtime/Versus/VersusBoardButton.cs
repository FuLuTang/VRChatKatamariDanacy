using UdonSharp;
using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// A button of the west-wall versus board: join, give up, start, or vote for one map. A uGUI
    /// <c>Button</c> on a world-space Canvas with <c>VRC_UiShape</c> whose persistent onClick is
    /// <c>SendCustomEvent("Press")</c> on this behaviour (set by <c>VersusAssembler</c>, which
    /// reads it back), the same way the hub panel's buttons work (<c>HubPanelPageButton</c>).
    /// </summary>
    /// <remarks>
    /// It owns no state and no rule: whether the press does anything (phase, roster, vote
    /// rules) is <see cref="VersusMatch"/>'s, and the answer travels to the arbiter's owner as a
    /// network event. The formal panel uses its own buttons with the same three calls.
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusBoardButton : UdonSharpBehaviour
    {
        public const int KindJoin = 0;
        public const int KindLeave = 1;
        public const int KindVote = 2;
        public const int KindStart = 3;

        [SerializeField] private VersusMatch match;

        [Tooltip("0 = join, 1 = give up, 2 = vote for the map with index 'value', 3 = start.")]
        [SerializeField] private int kind;

        [SerializeField] private int value;

        /// <summary>Button.onClick target: <c>SendCustomEvent("Press")</c>.</summary>
        public void Press()
        {
            if (match == null)
            {
                Debug.LogWarning("[versus] board button has no arbiter wired");
                return;
            }
            if (kind == KindJoin) match.RequestJoin();
            else if (kind == KindLeave) match.RequestLeave();
            else if (kind == KindStart) match.RequestStart();
            else match.RequestVote(value);
        }
    }
}
