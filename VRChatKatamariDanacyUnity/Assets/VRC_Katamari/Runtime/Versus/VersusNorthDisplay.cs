using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The north-wall blackboard (panel-design 1204-4), read only: with no match running it shows the last
    /// round's ranking and its three bonuses (or the empty hint before the first round); while a match runs
    /// it shows the clock and the ranking, with the scores hidden as "?????" in the last minute. For the first
    /// 18 s after a round ended it switches to the show group, whose words and rows <see cref="VersusResultShow"/>
    /// writes on the show's own timeline (states 5-8). While the match runs the left side is the spectator picture
    /// when this client watches (state 3: the RenderTexture <see cref="VersusSpectate"/> renders into, a label with
    /// the view, the player markers) and a hint when it does not (state 4).
    /// </summary>
    /// <remarks>
    /// Rows are laid out for the design's pitch (220) and shrunk uniformly when more players than fit are
    /// listed: a row's root is moved and scaled from its top-left corner, so a long list gets a smaller,
    /// narrower block and nothing overlaps.
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusNorthDisplay : UdonSharpBehaviour
    {
        [SerializeField] private VersusMatch match;
        [SerializeField] private float refreshSeconds = 0.25f;

        [SerializeField] private Color[] slotColors;
        [SerializeField] private Color colorChalk = new Color(0.914f, 0.894f, 0.839f, 1f);
        [SerializeField] private Color colorDim = new Color(0.663f, 0.643f, 0.588f, 1f);
        [SerializeField] private Color colorGold = new Color(0.91f, 0.757f, 0.298f, 1f);
        [SerializeField] private Color colorRed = new Color(0.878f, 0.439f, 0.361f, 1f);

        [SerializeField] private GameObject idleGroup;
        [SerializeField] private GameObject lastGroup;
        [SerializeField] private GameObject playGroup;
        // The result show's group: switched here, filled by VersusResultShow.
        [SerializeField] private GameObject showGroup;

        // ---- the last round: eight ranking rows, three bonus lines ----
        [SerializeField] private TextMeshProUGUI lastTitle;
        [SerializeField] private TextMeshProUGUI lastAgo;
        [SerializeField] private RectTransform[] lastRows;
        [SerializeField] private Image[] lastDot;
        [SerializeField] private TextMeshProUGUI[] lastDotNumber;
        [SerializeField] private TextMeshProUGUI[] lastRank;
        [SerializeField] private TextMeshProUGUI[] lastName;
        [SerializeField] private TextMeshProUGUI[] lastScore;
        [SerializeField] private TextMeshProUGUI[] awardTier;
        [SerializeField] private TextMeshProUGUI[] awardItem;
        [SerializeField] private TextMeshProUGUI[] awardWinners;
        // Where the ranking block may sit (canvas mm from the top) and its first row's left edge.
        [SerializeField] private float lastTop = 340f;
        [SerializeField] private float lastBottom = 1450f;
        [SerializeField] private float lastLeft = 160f;

        // ---- the running match: clock and ranking on the right ----
        // The left side: the hint (no spectating) or the picture (this client watches).
        [SerializeField] private VersusSpectate spectate;
        [SerializeField] private GameObject hintGroup;
        [SerializeField] private GameObject viewGroup;
        [SerializeField] private TextMeshProUGUI viewLabel;
        [SerializeField] private TextMeshProUGUI playClock;
        [SerializeField] private TextMeshProUGUI playFooter;
        [SerializeField] private RectTransform[] playRows;
        [SerializeField] private Image[] playDot;
        [SerializeField] private TextMeshProUGUI[] playDotNumber;
        [SerializeField] private TextMeshProUGUI[] playName;
        [SerializeField] private TextMeshProUGUI[] playScore;
        [SerializeField] private float playTop = 330f;
        [SerializeField] private float playBottom = 1950f;
        [SerializeField] private float playLeft = 2840f;

        private const float DesignPitch = 220f;

        private float nextRefresh;
        private int[] order = new int[8];
        private int[] rankedIds = new int[8];
        private string lastRankLog = "";
        private int[] scores = new int[8];
        private int[] ids = new int[8];
        private float[] tierValues = new float[8];
        private bool[] eligible = new bool[8];
        private bool[] winners = new bool[8];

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
            int mode = VersusBoardMath.NorthMode(phase, match.HasLastRound(), match.GetSecondsSinceLastEnd());
            SetActive(idleGroup, mode == VersusBoardMath.NorthIdle);
            SetActive(lastGroup, mode == VersusBoardMath.NorthLast);
            SetActive(playGroup, mode == VersusBoardMath.NorthPlay);
            SetActive(showGroup, mode == VersusBoardMath.NorthShow);
            if (mode == VersusBoardMath.NorthLast) DrawLast();
            else if (mode == VersusBoardMath.NorthPlay) DrawPlay(phase);
        }

        // ------------------------------------------------------------------ the last round

        private void DrawLast()
        {
            for (int i = 0; i < 8; i++)
            {
                ids[i] = match.GetLastRosterId(i);
                scores[i] = match.GetLastScore(i);
            }
            SetText(lastTitle, VersusStatusText.NorthLastTitle(match.GetMapLabel(match.GetLastMapIndex())));
            SetText(lastAgo, VersusStatusText.NorthAgo(match.GetSecondsSinceLastEnd()));

            int count = VersusBoardMath.RankOrder(ids, scores, order);
            VersusBoardMath.RankIds(ids, scores, rankedIds);
            PlaceRows(lastRows, count, lastTop, lastBottom, lastLeft);
            for (int r = 0; r < lastRows.Length; r++)
            {
                bool present = r < count;
                SetActive(lastRows[r].gameObject, present);
                if (!present) continue;
                int cell = order[r];
                int place = VersusBoardMath.RankOf(scores, order, r);
                SetText(lastRank[r], "" + place);
                lastRank[r].color = place == 1 ? colorGold : colorChalk;
                lastDot[r].color = slotColors[cell];
                SetText(lastDotNumber[r], "" + (cell + 1));
                SetText(lastName[r], PlayerName(rankedIds[r]));
                SetText(lastScore[r], VersusStatusText.ScoreLine(scores[cell]));
                lastScore[r].color = place == 1 ? colorGold : colorDim;
            }

            // The three bonuses: title, judged item, winners (or that nobody did it).
            for (int i = 0; i < 8; i++) eligible[i] = ids[i] > 0;
            for (int t = 0; t < 3; t++)
            {
                for (int i = 0; i < 8; i++) tierValues[i] = match.GetAwardValue(t, i);
                int won = VersusAwardMath.Winners(tierValues, eligible, 8, winners);
                SetText(awardTier[t], VersusStatusText.TierName(t));
                SetText(awardItem[t], VersusStatusText.ItemName(match.GetAwardMetric(t)));
                if (won == 0)
                {
                    SetText(awardWinners[t], VersusStatusText.NorthNobody);
                    awardWinners[t].color = colorDim;
                    continue;
                }
                string names = "";
                for (int i = 0; i < 8; i++)
                {
                    if (!winners[i]) continue;
                    names = names + (names.Length > 0 ? "、" : "") + PlayerName(ids[i]);
                }
                SetText(awardWinners[t], VersusStatusText.AwardLine(names));
                awardWinners[t].color = colorChalk;
            }
        }

        // ------------------------------------------------------------------ the running match

        private void DrawPlay(int phase)
        {
            float left = match.GetSecondsLeft();
            bool hidden = VersusBoardMath.ScoresHidden(phase, left);
            SetText(playClock, VersusStatusText.Clock(left));
            playClock.color = hidden ? colorRed : colorChalk;
            SetText(playFooter, hidden ? VersusStatusText.NorthLastMinute : VersusStatusText.NorthRankByScore);

            for (int i = 0; i < 8; i++)
            {
                ids[i] = match.GetRosterId(i);
                scores[i] = match.GetScore(i);
            }
            int count = VersusBoardMath.RankOrder(ids, scores, order);
            VersusBoardMath.RankIds(ids, scores, rankedIds);
            LogRanking(count);
            DrawView();
            PlaceRows(playRows, count, playTop, playBottom, playLeft);
            for (int r = 0; r < playRows.Length; r++)
            {
                bool present = r < count;
                SetActive(playRows[r].gameObject, present);
                if (!present) continue;
                int cell = order[r];
                playDot[r].color = slotColors[cell];
                SetText(playDotNumber[r], "" + (cell + 1));
                SetText(playName[r], PlayerName(rankedIds[r]));
                SetText(playScore[r], VersusBoardMath.ScoreText(scores[cell], hidden));
            }
        }

        // The left side of the running match: the spectator picture with its label when this client watches, else the hint.
        private void DrawView()
        {
            bool watching = spectate != null && spectate.IsOpen();
            SetActive(hintGroup, !watching);
            SetActive(viewGroup, watching);
            if (!watching) return;
            string label = VersusStatusText.ViewBird;
            if (spectate.GetView() == VersusSpectateMath.ViewFollow)
            {
                int cell = spectate.GetFollowCell();
                label = VersusStatusText.ViewFollow(cell >= 0 ? PlayerName(match.GetRosterId(cell)) : "-");
            }
            SetText(viewLabel, label);
        }

        // ------------------------------------------------------------------ helpers

        // Stacks the rows from the top; when the block would pass the bottom, every row is shrunk by the
        // same factor from its top-left corner.
        private void PlaceRows(RectTransform[] rows, int count, float top, float bottom, float left)
        {
            if (count < 1) return;
            float pitch = VersusBoardMath.RowPitch(count, top, bottom, DesignPitch);
            float scale = pitch / DesignPitch;
            for (int r = 0; r < rows.Length; r++)
            {
                rows[r].anchoredPosition = new Vector2(left, -(top + r * pitch));
                rows[r].localScale = new Vector3(scale, scale, 1f);
            }
        }

        // Plain statements, no conditional expression: the west board's roster list is written the same
        // way and shows every name correctly.
        private string PlayerName(int id)
        {
            string label = "-";
            if (id < 0)
            {
                label = VersusStatusText.RosterLeft;
            }
            else if (id > 0)
            {
                VRCPlayerApi player = VRCPlayerApi.GetPlayerById(id);
                if (Utilities.IsValid(player)) label = player.displayName;
            }
            return label;
        }

        // One log line whenever the ranked players change, so a wrong name on the board can be told from a
        // wrong id: "cell:id" in rank order.
        private void LogRanking(int count)
        {
            string key = "";
            for (int r = 0; r < count; r++) key = key + order[r] + ":" + rankedIds[r] + " ";
            if (key == lastRankLog) return;
            lastRankLog = key;
            Debug.Log("[versus] north ranking (cell:id) " + key);
        }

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
