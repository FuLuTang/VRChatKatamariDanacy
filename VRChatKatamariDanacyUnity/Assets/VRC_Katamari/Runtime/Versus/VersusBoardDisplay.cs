using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The minimal display of the west-wall versus board: one status block (phase, countdown),
    /// the count and membership, the decided map, the roster names, one vote line per map, and
    /// the enabled state of the join / give-up / start / vote buttons. It only reads
    /// <see cref="VersusMatch"/>; the formal panel replaces it by reading the same getters.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusBoardDisplay : UdonSharpBehaviour
    {
        [SerializeField] private VersusMatch match;
        [SerializeField] private TextMeshProUGUI statusText;
        [SerializeField] private TextMeshProUGUI infoText;
        [SerializeField] private TextMeshProUGUI rosterText;

        // One per map, in the arbiter's map order.
        [SerializeField] private TextMeshProUGUI[] mapTexts;
        [SerializeField] private Button[] mapButtons;
        [SerializeField] private Button joinButton;
        [SerializeField] private Button leaveButton;
        [SerializeField] private Button startButton;

        [SerializeField] private float refreshSeconds = 0.2f;

        private float nextRefresh;

        private void Update()
        {
            if (Time.time < nextRefresh) return;
            nextRefresh = Time.time + refreshSeconds;
            Refresh();
        }

        private void Refresh()
        {
            if (match == null) return;
            int phase = match.GetPhase();
            int count = match.GetRosterCount();
            int cap = match.GetJoinCap();
            VRCPlayerApi me = Networking.LocalPlayer;
            int myId = Utilities.IsValid(me) ? me.playerId : 0;
            bool member = myId > 0 && match.IsInRoster(myId);

            if (statusText != null)
            {
                statusText.text = VersusStatusText.Title + " " + VersusStatusText.Headline(phase) + "\n"
                    + VersusStatusText.Detail(phase, count, cap, match.GetSecondsToLock(),
                        match.GetSecondsToGo(), match.GetSecondsLeft(), match.HasPlayableMap());
            }

            if (infoText != null)
            {
                infoText.text = VersusStatusText.Count(count, cap) + "  " + VersusStatusText.Membership(member)
                    + "\n" + VersusStatusText.DecidedMap(phase, match.GetMapLabel(match.GetMapIndex()));
            }

            if (rosterText != null)
            {
                string names = "";
                for (int i = 0; i < VersusMatchMath.MaxPlayers; i++)
                {
                    int id = match.GetRosterId(i);
                    if (id == 0) continue;
                    string label = "×";
                    if (id > 0)
                    {
                        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(id);
                        label = Utilities.IsValid(player) ? player.displayName : "-";
                    }
                    names = names + (i + 1) + " " + label + "\n";
                }
                rosterText.text = names;
            }

            int myVote = myId > 0 ? match.GetVoteOf(myId) : -1;
            int maps = match.MapCount();
            for (int m = 0; m < maps; m++)
            {
                if (mapTexts != null && m < mapTexts.Length && mapTexts[m] != null)
                {
                    mapTexts[m].text = VersusStatusText.MapLine(match.GetMapLabel(m), match.GetVoteCount(m),
                        m == myVote, match.IsMapPlayable(m), match.IsMapEligible(m));
                }
                if (mapButtons != null && m < mapButtons.Length && mapButtons[m] != null)
                {
                    mapButtons[m].interactable = match.CanVote(myId, m);
                }
            }

            if (joinButton != null) joinButton.interactable = match.CanJoin(myId);
            if (leaveButton != null) leaveButton.interactable = match.CanLeave(myId);
            if (startButton != null) startButton.interactable = match.CanStart(myId);
        }
    }
}
