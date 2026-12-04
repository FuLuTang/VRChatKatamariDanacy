using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The west-wall versus board (panel-design 1204-3, 1204-9): the map vote on the left, the signup
    /// column on the right (join / start / leave, the countdown, the roster; the spectator remote while the
    /// match runs). It only reads <see cref="VersusMatch"/>, asks <see cref="VersusBoardMath"/> what to
    /// show, and draws it into the objects <c>VersusAssembler</c> built; every rule is the arbiter's.
    /// </summary>
    /// <remarks>
    /// Every client draws its own view: "your vote", the highlighted roster row and whether a button reads
    /// "join" or "leave" depend on the local player and need no extra sync. The two right-column buttons
    /// are generic slots whose action is looked up when they are pressed (<see cref="PressSlot"/>), from
    /// the same state the picture was drawn from. The spectator controls draw the local
    /// <see cref="VersusSpectate"/>'s state (open, view, followed cell, why they are grey).
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusBoardDisplay : UdonSharpBehaviour
    {
        [SerializeField] private VersusMatch match;
        [SerializeField] private float refreshSeconds = 0.2f;

        // Colours: the eight roster slots, and the three row tags.
        [SerializeField] private Color[] slotColors;
        [SerializeField] private Color colorEmptyDot = new Color(0.78f, 0.75f, 0.68f, 1f);
        [SerializeField] private Color colorTagMine = new Color(0.416f, 0.306f, 0.212f, 1f);
        [SerializeField] private Color colorTagSoon = new Color(0.788f, 0.757f, 0.682f, 1f);
        [SerializeField] private Color colorInk = new Color(0.239f, 0.247f, 0.231f, 1f);
        [SerializeField] private Color colorDim = new Color(0.557f, 0.533f, 0.482f, 1f);
        [SerializeField] private Color colorTomato = new Color(0.851f, 0.314f, 0.235f, 1f);
        [SerializeField] private Color colorAmber = new Color(0.69f, 0.478f, 0.071f, 1f);
        [SerializeField] private Color colorGold = new Color(0.91f, 0.757f, 0.298f, 1f);
        [SerializeField] private Color colorBarTrack = new Color(0.863f, 0.824f, 0.737f, 1f);

        // ---- left column: the map rows (8) ----
        [SerializeField] private TextMeshProUGUI leftTitle;
        [SerializeField] private TextMeshProUGUI leftHint;
        [SerializeField] private GameObject[] rowObjects;
        [SerializeField] private GameObject[] rowSkinNormal;
        [SerializeField] private GameObject[] rowSkinDim;
        [SerializeField] private GameObject[] rowFrame;
        [SerializeField] private TextMeshProUGUI[] rowName;
        [SerializeField] private TextMeshProUGUI[] rowDetail;
        [SerializeField] private TextMeshProUGUI[] rowVotes;
        [SerializeField] private TextMeshProUGUI[] rowMore;
        [SerializeField] private GameObject[] rowTagBox;
        [SerializeField] private Image[] rowTagBg;
        [SerializeField] private TextMeshProUGUI[] rowTagText;
        // The long tag (the over-cap reason) has its own, wider box.
        [SerializeField] private GameObject[] rowTagLongBox;
        [SerializeField] private TextMeshProUGUI[] rowTagLongText;
        // Vote chips: row * 5 + k.
        [SerializeField] private GameObject[] chipObjects;
        [SerializeField] private Image[] chipImages;
        [SerializeField] private TextMeshProUGUI[] chipNumbers;
        [SerializeField] private Button[] rowButtons;

        // ---- right column: signup ----
        [SerializeField] private TextMeshProUGUI rightTitle;
        [SerializeField] private GameObject signupGroup;
        [SerializeField] private TextMeshProUGUI noteText;
        [SerializeField] private GameObject plainStatus;
        [SerializeField] private TextMeshProUGUI headText;
        [SerializeField] private TextMeshProUGUI subText;
        [SerializeField] private GameObject countdownGroup;
        [SerializeField] private TextMeshProUGUI bigNumber;
        [SerializeField] private TextMeshProUGUI countLine1;
        [SerializeField] private TextMeshProUGUI countLine2;
        [SerializeField] private TextMeshProUGUI countLine3;
        [SerializeField] private GameObject barGroup;
        [SerializeField] private RectTransform barFill;
        [SerializeField] private Image barFillImage;
        [SerializeField] private float barWidth = 1500f;
        [SerializeField] private TextMeshProUGUI hintText;
        // Two button slots (0 = main, 1 = second), four looks each: tomato, oat, warn, grey (slot * 4 + style).
        [SerializeField] private GameObject[] slotObjects;
        [SerializeField] private Button[] slotButtons;
        [SerializeField] private TextMeshProUGUI[] slotLabels;
        [SerializeField] private GameObject[] slotSkins;

        // ---- the roster list (8); its group is hidden while the spectator remote fills the column ----
        [SerializeField] private GameObject rosterGroup;
        [SerializeField] private TextMeshProUGUI rosterHeader;
        [SerializeField] private Image[] rosterRowBg;
        [SerializeField] private Image[] rosterDot;
        [SerializeField] private TextMeshProUGUI[] rosterNumber;
        [SerializeField] private TextMeshProUGUI[] rosterName;
        [SerializeField] private TextMeshProUGUI[] rosterTag;

        // ---- right column: the spectator remote ----
        [SerializeField] private VersusSpectate spectate;
        [SerializeField] private GameObject spectateGroup;
        [SerializeField] private TextMeshProUGUI spectateClock;
        [SerializeField] private TextMeshProUGUI spectateOpenLabel;
        [SerializeField] private TextMeshProUGUI spectateNote;
        // The three controls: open or stop, bird's-eye, follow. A gold frame behind the one that is on, a grey skin when not pressable.
        [SerializeField] private GameObject[] controlFrame;
        [SerializeField] private GameObject[] controlDim;
        [SerializeField] private GameObject[] followFrame;
        [SerializeField] private GameObject[] followDim;
        [SerializeField] private GameObject[] followObjects;
        [SerializeField] private Image[] followDot;
        [SerializeField] private TextMeshProUGUI[] followNumber;
        [SerializeField] private TextMeshProUGUI[] followName;

        private float nextRefresh;
        private int[] cellVote = new int[8];

        private void Update()
        {
            if (Time.time < nextRefresh) return;
            nextRefresh = Time.time + refreshSeconds;
            Refresh();
        }

        // ------------------------------------------------------------------ pressing

        /// <summary>
        /// A press on the main (0) or second (1) slot: sends what that slot means now. The kind is worked
        /// out again here, from the same state and the same functions the picture used.
        /// </summary>
        public void PressSlot(int slot)
        {
            if (match == null) return;
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return;
            int kind = SlotKind(slot, me.playerId);
            int request = VersusBoardMath.SlotRequest(kind);
            if (!VersusBoardMath.SlotEnabled(kind) || request < 0) return;
            if (request == VersusMatchMath.RequestJoin) match.RequestJoin();
            else if (request == VersusMatchMath.RequestLeave) match.RequestLeave();
            else if (request == VersusMatchMath.RequestStart) match.RequestStart();
        }

        private int SlotKind(int slot, int myId)
        {
            int phase = match.GetPhase();
            bool member = myId > 0 && match.IsInRoster(myId);
            bool full = match.IsRosterFull();
            if (slot == 0) return VersusBoardMath.MainSlot(phase, member, match.GetActiveCount(), full);
            return VersusBoardMath.SecondSlot(phase, member, full);
        }

        // ------------------------------------------------------------------ drawing

        private void Refresh()
        {
            if (match == null) return;
            VRCPlayerApi me = Networking.LocalPlayer;
            int myId = Utilities.IsValid(me) ? me.playerId : 0;
            int phase = match.GetPhase();
            bool member = myId > 0 && match.IsInRoster(myId);
            bool locked = VersusMatchMath.IsLockedPhase(phase);
            int active = match.GetActiveCount();

            for (int i = 0; i < 8; i++)
            {
                int id = match.GetRosterId(i);
                cellVote[i] = id > 0 ? match.GetVoteOf(id) : -1;
            }

            DrawLeft(phase, member, locked, active, myId);
            if (VersusBoardMath.IsSpectateView(phase))
            {
                SetActive(signupGroup, false);
                SetActive(spectateGroup, true);
                SetText(rightTitle, VersusBoardMath.RightTitle(phase));
                SetText(spectateClock, VersusStatusText.SpectateClock(match.GetSecondsLeft()));
                DrawSpectate();
            }
            else
            {
                SetActive(signupGroup, true);
                SetActive(spectateGroup, false);
                SetText(rightTitle, VersusBoardMath.RightTitle(phase));
                DrawSignup(phase, member, active, myId);
            }
            bool rosterShown = VersusBoardMath.RosterVisible(phase);
            SetActive(rosterGroup, rosterShown);
            if (rosterShown) DrawRoster(myId);
        }

        private void DrawLeft(int phase, bool member, bool locked, int active, int myId)
        {
            int maps = match.MapCount();
            int decided = match.GetMapIndex();
            int myVote = myId > 0 ? match.GetVoteOf(myId) : -1;
            bool tie = locked && match.GetLockNote() == VersusMatchMath.LockNoteTie;

            SetText(leftTitle, locked ? VersusStatusText.TitleDecided : VersusStatusText.TitleVote);
            SetText(leftHint, VersusStatusText.LeftHint(locked, member, tie, match.GetMapLabel(decided)));
            leftHint.color = tie ? colorAmber : colorDim;

            for (int m = 0; m < rowObjects.Length; m++)
            {
                bool exists = m < maps;
                SetActive(rowObjects[m], exists);
                if (!exists) continue;

                int recommended = match.GetMapRecommended(m);
                int state = VersusBoardMath.RowState(phase, active, m, decided, myVote, recommended, match.IsMapPlayable(m));
                bool dim = VersusBoardMath.RowDimmed(state);
                SetActive(rowSkinNormal[m], !dim);
                SetActive(rowSkinDim[m], dim);
                SetActive(rowFrame[m], VersusBoardMath.RowFramed(state));
                SetText(rowName[m], match.GetMapLabel(m));
                SetText(rowDetail[m], VersusStatusText.MapDetail(recommended, match.GetMapDiameterM(m)));
                rowName[m].color = dim ? colorDim : colorInk;
                rowButtons[m].interactable = VersusBoardMath.RowClickable(phase, member, state);

                // Votes: the chips of the voters in roster order, then the count.
                int votes = 0;
                int shown = 0;
                bool showVotes = VersusBoardMath.RowShowsVotes(state);
                for (int i = 0; i < 8; i++)
                {
                    if (cellVote[i] != m) continue;
                    votes = votes + 1;
                    if (!showVotes || shown >= VersusBoardMath.MaxChips) continue;
                    int at = m * VersusBoardMath.MaxChips + shown;
                    chipImages[at].color = slotColors[i];
                    SetText(chipNumbers[at], "" + (i + 1));
                    shown = shown + 1;
                }
                if (!showVotes) votes = 0;
                for (int k = 0; k < VersusBoardMath.MaxChips; k++)
                {
                    SetActive(chipObjects[m * VersusBoardMath.MaxChips + k], k < shown);
                }
                int extra = VersusBoardMath.ChipsExtra(votes);
                SetText(rowMore[m], extra > 0 ? VersusStatusText.VoteMore(extra) : "");
                SetText(rowVotes[m], votes > 0 ? VersusStatusText.VoteCount(votes) : "");

                // The tag at the right end: a short one, or the long over-cap reason.
                int tag = VersusBoardMath.RowTag(state);
                SetActive(rowTagBox[m], tag >= 1 && tag <= 3);
                SetActive(rowTagLongBox[m], tag == 4);
                if (tag == 1 || tag == 2)
                {
                    SetText(rowTagText[m], tag == 1 ? VersusStatusText.TagMine : VersusStatusText.TagDecided);
                    rowTagBg[m].color = colorTagMine;
                }
                else if (tag == 3)
                {
                    SetText(rowTagText[m], VersusStatusText.TagSoon);
                    rowTagBg[m].color = colorTagSoon;
                }
                else if (tag == 4)
                {
                    SetText(rowTagLongText[m], VersusStatusText.TagOverCap(active, recommended));
                }
            }
        }

        private void DrawSignup(int phase, bool member, int active, int myId)
        {
            bool countdown = VersusBoardMath.ShowsCountdown(phase);
            string note = VersusBoardMath.Note(phase, match.GetLockNote(), match.GetSecondsSinceLastEnd(),
                match.HasLastRound());
            SetText(noteText, note);
            SetActive(plainStatus, !countdown);
            SetActive(countdownGroup, countdown);
            SetActive(barGroup, countdown);

            if (countdown)
            {
                bool locked = phase == VersusMatchMath.PhasePreparing;
                float toGo = match.GetSecondsToGo();
                SetText(bigNumber, "" + VersusBoardMath.CountdownNumber(toGo));
                bigNumber.color = locked ? colorTomato : colorInk;
                SetText(countLine1, VersusBoardMath.Headline(phase, active));
                countLine1.color = locked ? colorTomato : colorInk;
                string line2 = VersusBoardMath.SubLine(phase, active, false);
                if (!locked)
                {
                    int starter = match.GetStarterId();
                    VRCPlayerApi who = starter > 0 ? VRCPlayerApi.GetPlayerById(starter) : null;
                    line2 = Utilities.IsValid(who) ? VersusStatusText.StarterLine(who.displayName) : "";
                }
                SetText(countLine2, line2);
                countLine2.color = locked ? colorTomato : colorDim;
                SetText(countLine3, VersusBoardMath.CountdownNote(phase));
                barFill.sizeDelta = new Vector2(barWidth * VersusBoardMath.BarFill(toGo), barFill.sizeDelta.y);
                barFillImage.color = locked ? colorTomato : colorGold;
            }
            else
            {
                SetText(headText, VersusBoardMath.Headline(phase, active));
                SetText(subText, VersusBoardMath.SubLine(phase, active, note.Length > 0));
            }

            int main = SlotKind(0, myId);
            int second = SlotKind(1, myId);
            DrawSlot(0, main, active);
            DrawSlot(1, second, active);

            // The line at y 640 exists only where the main slot is empty.
            string hint = main == VersusBoardMath.SlotNone ? VersusBoardMath.HintLine(phase, member) : "";
            SetText(hintText, hint);
            hintText.color = phase == VersusMatchMath.PhasePreparing ? colorTomato
                : (phase == VersusMatchMath.PhaseResults && member ? colorAmber : colorDim);
        }

        private void DrawSlot(int slot, int kind, int active)
        {
            bool present = kind != VersusBoardMath.SlotNone;
            SetActive(slotObjects[slot], present);
            if (!present) return;
            int style = VersusBoardMath.SlotStyle(kind);
            for (int s = 0; s < 4; s++) SetActive(slotSkins[slot * 4 + s], s == style);
            slotButtons[slot].interactable = VersusBoardMath.SlotEnabled(kind);
            SetText(slotLabels[slot], VersusBoardMath.SlotLabel(kind, VersusBoardMath.Missing(active), match.GetJoinCap()));
            slotLabels[slot].color = style == VersusBoardMath.StyleTomato ? Color.white
                : (style == VersusBoardMath.StyleGrey ? colorDim : colorInk);
        }

        private void DrawRoster(int myId)
        {
            int cap = match.GetJoinCap();
            SetText(rosterHeader, VersusStatusText.RosterHeader(match.GetActiveCount(), cap));
            for (int i = 0; i < 8; i++)
            {
                int id = match.GetRosterId(i);
                int kind = VersusBoardMath.RosterRowKind(id);
                bool mine = id > 0 && id == myId;
                rosterRowBg[i].enabled = mine;
                if (kind == 0)
                {
                    rosterDot[i].color = colorEmptyDot;
                    SetText(rosterNumber[i], "");
                    SetText(rosterName[i], VersusStatusText.RosterEmpty);
                    rosterName[i].color = colorDim;
                    SetText(rosterTag[i], "");
                    continue;
                }
                rosterDot[i].color = kind == 1 ? slotColors[i] : colorEmptyDot;
                SetText(rosterNumber[i], "" + (i + 1));
                string label = "-";
                if (kind == 1)
                {
                    VRCPlayerApi player = VRCPlayerApi.GetPlayerById(id);
                    if (Utilities.IsValid(player)) label = player.displayName;
                }
                else
                {
                    label = VersusStatusText.RosterLeft;
                }
                SetText(rosterName[i], label);
                rosterName[i].color = kind == 1 ? colorInk : colorDim;
                SetText(rosterTag[i], mine ? VersusStatusText.RosterYou : "");
            }
        }

        // The spectator remote: the three controls, the follow-who buttons (one per roster cell with a player) and the note
        // under them (why they are grey, or where the picture is).
        private void DrawSpectate()
        {
            bool open = spectate != null && spectate.IsOpen();
            int view = spectate != null ? spectate.GetView() : VersusSpectateMath.ViewBird;
            int followCell = spectate != null ? spectate.GetFollowCell() : -1;
            int reason = spectate != null ? spectate.ComputeReason() : VersusSpectateMath.ReasonNoMatch;
            bool usable = VersusSpectateMath.ControlEnabled(open, reason);

            SetText(spectateOpenLabel, open ? VersusStatusText.SpectateClose : VersusStatusText.SpectateOpen);
            SetActive(controlFrame[0], open);
            SetActive(controlFrame[1], open && view == VersusSpectateMath.ViewBird);
            SetActive(controlFrame[2], open && view == VersusSpectateMath.ViewFollow);
            for (int c = 0; c < controlDim.Length; c++) SetActive(controlDim[c], !usable);
            SetText(spectateNote, open ? VersusStatusText.SpectateOnBoard : VersusStatusText.SpectateReason(reason));

            for (int i = 0; i < followObjects.Length; i++)
            {
                int id = match.GetRosterId(i);
                int state = VersusSpectateMath.FollowState(id);
                SetActive(followObjects[i], state != VersusSpectateMath.FollowHidden);
                if (state == VersusSpectateMath.FollowHidden) continue;
                SetActive(followFrame[i], open && view == VersusSpectateMath.ViewFollow && followCell == i);
                SetActive(followDim[i], !usable || state != VersusSpectateMath.FollowEnabled);
                followDot[i].color = state == VersusSpectateMath.FollowEnabled ? slotColors[i] : colorEmptyDot;
                SetText(followNumber[i], "" + (i + 1));
                string label = VersusStatusText.RosterLeft;
                if (id > 0)
                {
                    VRCPlayerApi player = VRCPlayerApi.GetPlayerById(id);
                    label = Utilities.IsValid(player) ? player.displayName : "-";
                }
                SetText(followName[i], label);
            }
        }

        // ------------------------------------------------------------------ helpers

        private void SetText(TextMeshProUGUI text, string value)
        {
            if (text == null) return;
            if (text.text != value) text.text = value;
        }

        private void SetActive(GameObject target, bool active)
        {
            if (target == null) return;
            if (target.activeSelf != active) target.SetActive(active);
        }
    }
}
