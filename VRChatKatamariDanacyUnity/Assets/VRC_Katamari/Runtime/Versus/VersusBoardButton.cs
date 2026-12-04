using UdonSharp;
using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// A button of the west-wall versus board: a map row (vote), one of the two signup slots (main,
    /// second), or a spectator control. A uGUI <c>Button</c> on a world-space Canvas with
    /// <c>VRC_UiShape</c> whose persistent onClick is <c>SendCustomEvent("Press")</c> on this behaviour
    /// (set by <c>VersusAssembler</c>, which reads it back), the same way the hub panel's buttons work.
    /// </summary>
    /// <remarks>
    /// It owns no state and no rule. A vote goes to <see cref="VersusMatch"/>, a slot press to
    /// <see cref="VersusBoardDisplay"/> (which knows what the slot means right now), and the spectator
    /// controls to the local <see cref="VersusSpectate"/>.
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusBoardButton : UdonSharpBehaviour
    {
        /// <summary>Vote for the map with index <c>value</c>.</summary>
        public const int KindVote = 0;
        /// <summary>Press of the signup slot <c>value</c> (0 = main, 1 = second).</summary>
        public const int KindSlot = 1;
        /// <summary>Spectator controls: open or stop, bird's-eye, follow, follow the player of cell <c>value</c>.</summary>
        public const int KindSpectateOpen = 2;
        public const int KindSpectateBird = 3;
        public const int KindSpectateFollow = 4;
        public const int KindFollowWho = 5;

        [SerializeField] private VersusMatch match;
        [SerializeField] private VersusBoardDisplay display;
        [SerializeField] private VersusSpectate spectate;
        [SerializeField] private int kind;
        [SerializeField] private int value;

        /// <summary>Button.onClick target: <c>SendCustomEvent("Press")</c>.</summary>
        public void Press()
        {
            if (kind == KindVote)
            {
                if (match != null) match.RequestVote(value);
                return;
            }
            if (kind == KindSlot)
            {
                if (display != null) display.PressSlot(value);
                return;
            }
            if (spectate == null) return;
            if (kind == KindSpectateOpen) spectate.ToggleOpen();
            else if (kind == KindSpectateBird) spectate.ChooseBird();
            else if (kind == KindSpectateFollow) spectate.ChooseFollow();
            else if (kind == KindFollowWho) spectate.ChooseFollowCell(value);
        }
    }
}
