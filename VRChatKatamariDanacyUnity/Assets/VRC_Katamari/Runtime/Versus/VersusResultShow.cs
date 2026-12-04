using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRCKatamari.Hub;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The result show of a versus round, direction A "替身柱阵" (VERSUS_MODE 2.5, panel-design 1204-5): eight
    /// slot-coloured pillars in front of the north-wall blackboard, a stand-in ball on each, a name plate at each
    /// foot, a value bubble over each ball, light beams over the winners, confetti for the first place, and the
    /// words and rows of the blackboard's show group (1204-4 states 5-8). Local, never synced.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Everything on screen is a function of <c>t = server time − the round's end</c>
    /// (<see cref="VersusMatch.GetLastEndTime"/>, which is the show start of the round that just ended and stays
    /// until the next one ends; the Ready phase clears <c>resultStamp</c>, so the local tail after the 18 s
    /// cannot use it) and of the result the arbiter synced (<see cref="VersusMatch.GetLastRosterId"/>,
    /// <c>GetLastScore</c>, <c>GetAwardMetric</c>, <c>GetAwardValue</c>). <see cref="VersusShowMath"/> turns them into
    /// heights, numbers and beats; this behaviour only moves objects and writes text. A client that arrives late or
    /// stalls lands on the right moment; a one-off (the confetti) fires only in a frame that crosses its time.
    /// </para>
    /// <para>
    /// Cost: idle, one clock check every <see cref="PollSeconds"/>; running (at most 29 s), eight transforms a
    /// frame and the texts at most ten times a second; nothing allocated per frame except those texts. The stage
    /// is switched off outside the show, and put away at once on a client that is sent into the next round.
    /// </para>
    /// <para>
    /// Low effects (the hub setting, <see cref="HubSettingsHost.IsLowEffects"/>): no beams, no confetti, no
    /// first-place bump, every height a jump at its beat (1204-5).
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusResultShow : UdonSharpBehaviour
    {
        [SerializeField] private VersusMatch match;
        [SerializeField] private VersusLocalFlow flow;
        [SerializeField] private HubSettingsHost settings;

        [SerializeField] private GameObject stage;
        [SerializeField] private Color[] slotColors;
        [SerializeField] private Color colorChalk = new Color(0.914f, 0.894f, 0.839f, 1f);
        [SerializeField] private Color colorGold = new Color(0.91f, 0.757f, 0.298f, 1f);
        [SerializeField] private Color colorBubble = new Color(0.98f, 0.97f, 0.94f, 1f);

        // ---- sizes (hub layout versus.show) ----
        [SerializeField] private float pillarWidthM = 0.4f;
        [SerializeField] private float pitchManyM = VersusShowMath.DefaultPitchManyM;
        [SerializeField] private float pitchFewM = VersusShowMath.DefaultPitchFewM;
        [SerializeField] private int fewMax = VersusShowMath.DefaultFewMax;
        [SerializeField] private float openingHeightM = VersusShowMath.DefaultOpeningHeightM;
        [SerializeField] private float finalSpanM = VersusShowMath.DefaultFinalSpanM;
        [SerializeField] private float maxHeightM = VersusShowMath.DefaultMaxHeightM;
        [SerializeField] private float winnerBumpM = VersusShowMath.DefaultWinnerBumpM;
        [SerializeField] private float ballDiameterM = 0.32f;
        [SerializeField] private float bubbleHeightM = 0.16f;

        // ---- the stage, one per roster cell ----
        [SerializeField] private Transform[] pillars;
        [SerializeField] private Transform[] balls;
        [SerializeField] private Transform[] plates;
        [SerializeField] private TextMeshProUGUI[] plateNames;
        [SerializeField] private TextMeshProUGUI[] plateScores;
        [SerializeField] private Transform[] bubbles;
        [SerializeField] private Image[] bubbleBacks;
        [SerializeField] private TextMeshProUGUI[] bubbleTexts;
        [SerializeField] private Transform[] beams;
        [SerializeField] private ParticleSystem confetti;

        // ---- the blackboard's show group ----
        [SerializeField] private TextMeshProUGUI boardTop;
        [SerializeField] private TextMeshProUGUI boardBanner;
        [SerializeField] private TextMeshProUGUI boardSub;
        [SerializeField] private RectTransform[] boardRows;
        [SerializeField] private GameObject[] boardGold;
        [SerializeField] private TextMeshProUGUI[] boardRank;
        [SerializeField] private Image[] boardDot;
        [SerializeField] private TextMeshProUGUI[] boardDotNumber;
        [SerializeField] private TextMeshProUGUI[] boardName;
        [SerializeField] private TextMeshProUGUI[] boardValue;
        [SerializeField] private TextMeshProUGUI[] boardBonus;
        // Rows stay in the upper half of the board (y <= 1500 mm): the pillars hide the lower half (1204-4).
        [SerializeField] private float rowsTop = 460f;
        [SerializeField] private float rowsBottom = 1500f;
        [SerializeField] private float rowsLeft = 200f;

        private const float PollSeconds = 0.2f;
        private const float TextSeconds = 0.1f;
        private const float DesignRowPitch = 210f;
        private const int Cells = 8;

        private bool running;
        private double shownEnd = -1.0;
        private float previousT;
        private float nextPoll;
        private float nextText;

        // The round's result, read once when the show starts.
        private int[] ids = new int[8];
        private int[] scores = new int[8];
        private int[] banked = new int[8];
        private int[] slotIndex = new int[8];
        private int[] riseRank = new int[8];
        private float[] finalHeight = new float[8];
        private float[] bump = new float[8];
        private float[] offsetX = new float[8];
        private bool[] firsts = new bool[8];
        private bool[] winners = new bool[24];
        private int[] winCounts = new int[3];
        private float[] values = new float[24];
        private int[] metrics = new int[3];
        private float[] tops = new float[3];
        private string[] names = new string[8];
        private bool[] chosen = new bool[8];
        private int[] rankOrder = new int[8];
        private int rankCount;
        private int count;
        private int mine = -1;
        private float startMm;
        private string[] tierLines = new string[3];
        private string[] announces = new string[3];
        private string[] reveals = new string[3];
        private string firstLine = "";
        private string openingSub = "";

        private void Update()
        {
            if (match == null) return;
            if (!running && Time.time < nextPoll) return;
            nextPoll = Time.time + PollSeconds;

            bool on = false;
            float t = 0f;
            double end = match.GetLastEndTime();
            if (match.HasLastRound())
            {
                t = (float)(Networking.GetServerTimeInSeconds() - end);
                on = VersusShowMath.IsOn(t) && !PutAway();
            }
            if (!on)
            {
                if (running) Stop();
                return;
            }
            if (!running || end != shownEnd) Begin(end, t);
            Frame(t);
            previousT = t;
        }

        // The local player is in the next round already (sent in, or locked on its roster).
        private bool PutAway()
        {
            VRCPlayerApi me = Networking.LocalPlayer;
            bool onRoster = false;
            if (Utilities.IsValid(me)) onRoster = match.IsInRoster(me.playerId);
            bool inRound = false;
            if (flow != null) inRound = flow.IsInRound();
            return VersusShowMath.HiddenForNewRound(match.GetPhase(), inRound, onRoster);
        }

        // ------------------------------------------------------------------ start and stop

        private void Begin(double end, float t)
        {
            for (int i = 0; i < Cells; i++)
            {
                ids[i] = match.GetLastRosterId(i);
                scores[i] = match.GetLastScore(i);
            }
            for (int tier = 0; tier < VersusAwardMath.TierCount; tier++)
            {
                metrics[tier] = match.GetAwardMetric(tier);
                for (int i = 0; i < Cells; i++) values[tier * Cells + i] = match.GetAwardValue(tier, i);
            }
            VersusShowMath.TierWinners(ids, values, winners, winCounts);
            VersusShowMath.BankedScores(scores, winners, banked);
            int best = VersusShowMath.RiseOrder(ids, scores, riseRank);
            VersusShowMath.FirstPlaces(ids, scores, firsts);
            rankCount = VersusBoardMath.RankOrder(ids, scores, rankOrder);
            count = VersusShowMath.PlayerCount(ids);
            float pitch = VersusShowMath.Pitch(count, pitchManyM, pitchFewM, fewMax);
            int lastMap = match.GetLastMapIndex();
            startMm = match.GetMapDiameterM(lastMap) * 1000f;

            VRCPlayerApi me = Networking.LocalPlayer;
            int myId = 0;
            if (Utilities.IsValid(me)) myId = me.playerId;
            mine = -1;
            for (int i = 0; i < Cells; i++)
            {
                names[i] = PlayerName(ids[i]);
                if (myId > 0 && ids[i] == myId) mine = i;
                slotIndex[i] = VersusShowMath.SlotIndex(ids, i);
                offsetX[i] = VersusShowMath.PillarOffset(slotIndex[i], count, pitch);
                finalHeight[i] = openingHeightM;
                if (ids[i] > 0)
                    finalHeight[i] = VersusShowMath.FinalHeight(scores[i], best, openingHeightM, finalSpanM, maxHeightM);
                bump[i] = 0f;
                if (firsts[i]) bump[i] = winnerBumpM;

                bool present = ids[i] != 0;
                SetCellActive(pillars, i, present);
                SetCellActive(balls, i, present);
                SetCellActive(plates, i, present);
                SetCellActive(bubbles, i, false);
                SetCellActive(beams, i, false);
                if (!present) continue;
                SetText(TextAt(plateNames, i), names[i]);
                // The plate stands still at the foot; only its x follows the row's spacing for this many players.
                Transform plate = TransformAt(plates, i);
                if (plate != null) plate.localPosition = new Vector3(offsetX[i], plate.localPosition.y, plate.localPosition.z);
            }

            for (int tier = 0; tier < VersusAwardMath.TierCount; tier++)
            {
                float top = 0f;
                for (int i = 0; i < Cells; i++)
                {
                    if (ids[i] != 0 && values[tier * Cells + i] > top) top = values[tier * Cells + i];
                }
                tops[tier] = top;
                tierLines[tier] = VersusStatusText.ShowTierLine(tier, metrics[tier]);
                announces[tier] = VersusStatusText.ShowAnnounce(tier, metrics[tier]);
                if (winCounts[tier] == 0)
                {
                    reveals[tier] = VersusStatusText.ShowNobody;
                }
                else
                {
                    for (int i = 0; i < Cells; i++) chosen[i] = VersusShowMath.IsTierWinner(winners, tier, i);
                    reveals[tier] = VersusStatusText.ShowReveal(metrics[tier], VersusStatusText.JoinNames(names, chosen));
                }
            }
            firstLine = VersusStatusText.ShowFirst(VersusStatusText.JoinNames(names, firsts));
            openingSub = VersusStatusText.ShowOpeningSub(match.GetMapLabel(lastMap), count);

            if (stage != null) stage.SetActive(true);
            if (confetti != null) { confetti.Stop(); confetti.Clear(); }
            running = true;
            shownEnd = end;
            previousT = t;
            nextText = 0f;
            Debug.Log("[versus-show] begin t=" + t + " players=" + count + " items=" + metrics[0] + "," + metrics[1] + ","
                + metrics[2] + " winners=" + winCounts[0] + "," + winCounts[1] + "," + winCounts[2] + " best=" + best
                + " mine=" + mine);
        }

        private void Stop()
        {
            running = false;
            if (stage != null) stage.SetActive(false);
            if (confetti != null) { confetti.Stop(); confetti.Clear(); }
            // The board's show group starts blank next time, never with this show's last words.
            SetText(boardTop, "");
            SetText(boardBanner, "");
            SetText(boardSub, "");
            for (int r = 0; boardRows != null && r < boardRows.Length; r++) SetActive(boardRows[r].gameObject, false);
            Debug.Log("[versus-show] end");
        }

        // ------------------------------------------------------------------ every frame

        private void Frame(float t)
        {
            bool low = settings != null && settings.IsLowEffects();
            int litTier = VersusShowMath.LitTier(t);
            bool firstLit = VersusShowMath.FirstLit(t);
            bool bubblesShown = VersusShowMath.BubblesShown(t);
            bool platesShown = t < VersusShowMath.SinkAt;
            for (int i = 0; i < Cells; i++)
            {
                if (ids[i] == 0) continue;
                float h = VersusShowMath.PillarHeight(t, slotIndex[i], riseRank[i], openingHeightM, finalHeight[i],
                    bump[i], low);
                float x = offsetX[i];
                Transform pillar = TransformAt(pillars, i);
                if (pillar != null)
                {
                    float shown = h;
                    if (shown < 0.001f) shown = 0.001f;
                    pillar.localScale = new Vector3(pillarWidthM, shown, pillarWidthM);
                    pillar.localPosition = new Vector3(x, shown * 0.5f, 0f);
                }
                Transform ball = TransformAt(balls, i);
                if (ball != null)
                {
                    ball.localPosition = new Vector3(x, h + ballDiameterM * 0.5f, 0f);
                    SetCellActive(balls, i, h > 0.01f);
                }
                SetCellActive(plates, i, platesShown);
                Transform bubble = TransformAt(bubbles, i);
                if (bubble != null)
                {
                    bubble.localPosition = new Vector3(x, h + ballDiameterM + 0.04f + bubbleHeightM * 0.5f, 0f);
                    SetCellActive(bubbles, i, bubblesShown);
                }
                bool lit = false;
                if (!low)
                {
                    if (litTier >= 0 && VersusShowMath.IsTierWinner(winners, litTier, i)) lit = true;
                    if (firstLit && firsts[i]) lit = true;
                }
                Transform beam = TransformAt(beams, i);
                if (beam != null)
                {
                    // A cone on the floor: its top stays under the board's writing whatever the pillar's height.
                    beam.localPosition = new Vector3(x, 0f, 0f);
                    SetCellActive(beams, i, lit);
                }
            }

            if (!low && confetti != null && VersusShowMath.Crossed(previousT, t, VersusShowMath.WinnerAt))
            {
                int at = FirstFirst();
                if (at >= 0)
                {
                    confetti.transform.localPosition = new Vector3(offsetX[at], finalHeight[at] + winnerBumpM + ballDiameterM + 0.05f, 0f);
                    confetti.Play();
                }
            }

            if (Time.time < nextText) return;
            nextText = Time.time + TextSeconds;
            DrawPlatesAndBubbles(t);
            DrawBoard(t);
        }

        private int FirstFirst()
        {
            for (int i = 0; i < Cells; i++)
            {
                if (firsts[i]) return i;
            }
            return -1;
        }

        // ------------------------------------------------------------------ texts (at most ten times a second)

        private void DrawPlatesAndBubbles(float t)
        {
            bool open = VersusShowMath.ScoresPublic(t);
            int tier = VersusShowMath.ItemIndex(t);
            for (int i = 0; i < Cells; i++)
            {
                if (ids[i] == 0) continue;
                string score = VersusStatusText.ScoreHidden;
                if (ids[i] < 0) score = "";
                else if (open) score = VersusStatusText.ScoreLine(scores[i]);
                else if (i == mine)
                    score = VersusStatusText.ScoreLine(Mathf.RoundToInt(VersusShowMath.ShownScore(t, banked[i], winners, i)));
                SetText(TextAt(plateScores, i), score);

                if (tier < 0) continue;
                SetText(TextAt(bubbleTexts, i), ValueText(t, tier, i));
                Image back = ImageAt(bubbleBacks, i);
                if (back != null)
                {
                    Color c = colorBubble;
                    if (VersusShowMath.Revealed(t, tier) && VersusShowMath.IsTierWinner(winners, tier, i)) c = colorGold;
                    if (back.color != c) back.color = c;
                }
            }
        }

        private string ValueText(float t, int tier, int cell)
        {
            float from = 0f;
            if (metrics[tier] == VersusAwardMath.ItemDiameter) from = startMm;
            float v = VersusShowMath.RollValue(t, tier, from, values[tier * Cells + cell], tops[tier]);
            return VersusStatusText.ShowValue(metrics[tier], Mathf.RoundToInt(v));
        }

        private void DrawBoard(float t)
        {
            if (t >= VersusShowMath.ShowEndAt) return;
            float at = t;
            if (at < 0f) at = 0f;
            int beat = VersusShowMath.Beat(at);
            int tier = VersusShowMath.ItemIndex(at);

            if (beat == VersusShowMath.BeatOpening)
            {
                SetText(boardTop, "");
                SetText(boardBanner, VersusStatusText.ShowOpening);
                SetText(boardSub, openingSub);
                for (int r = 0; boardRows != null && r < boardRows.Length; r++) SetActive(boardRows[r].gameObject, false);
                return;
            }
            SetText(boardSub, "");

            if (beat == VersusShowMath.BeatAnnounce || beat == VersusShowMath.BeatReveal)
            {
                SetText(boardTop, tierLines[tier]);
                if (beat == VersusShowMath.BeatReveal) SetText(boardBanner, reveals[tier]);
                else SetText(boardBanner, announces[tier]);
                bool revealed = beat == VersusShowMath.BeatReveal;
                // One row per player in slot order: rows do not jump while the numbers roll.
                PlaceRows(count);
                int r = 0;
                for (int i = 0; i < Cells; i++)
                {
                    if (ids[i] == 0) continue;
                    bool won = revealed && VersusShowMath.IsTierWinner(winners, tier, i);
                    DrawRow(r, i, "", ValueText(at, tier, i), won);
                    r = r + 1;
                }
                HideRowsFrom(r);
                return;
            }

            // The final result and the first place: the ranking, best first (players who left are not ranked).
            SetText(boardTop, "");
            if (beat == VersusShowMath.BeatFirst) SetText(boardBanner, firstLine);
            else SetText(boardBanner, VersusStatusText.ShowFinal);
            PlaceRows(rankCount);
            for (int r = 0; r < rankCount; r++)
            {
                int cell = rankOrder[r];
                DrawRow(r, cell, "" + VersusBoardMath.RankOf(scores, rankOrder, r), VersusStatusText.ScoreLine(scores[cell]), false);
            }
            HideRowsFrom(rankCount);
        }

        private void DrawRow(int r, int cell, string rank, string value, bool won)
        {
            if (boardRows == null || r >= boardRows.Length) return;
            SetActive(boardRows[r].gameObject, true);
            SetGroupActive(boardGold, r, won);
            TextMeshProUGUI rankText = TextAt(boardRank, r);
            SetText(rankText, rank);
            if (rankText != null)
            {
                Color rc = colorChalk;
                if (rank == "1") rc = colorGold;
                if (rankText.color != rc) rankText.color = rc;
            }
            Image dot = ImageAt(boardDot, r);
            if (dot != null && slotColors != null && cell < slotColors.Length && dot.color != slotColors[cell]) dot.color = slotColors[cell];
            SetText(TextAt(boardDotNumber, r), "" + (cell + 1));
            SetText(TextAt(boardName, r), names[cell]);
            SetText(TextAt(boardValue, r), value);
            string bonus = "";
            if (won) bonus = VersusStatusText.ShowBonus;
            SetText(TextAt(boardBonus, r), bonus);
        }

        private void HideRowsFrom(int first)
        {
            for (int r = first; boardRows != null && r < boardRows.Length; r++) SetActive(boardRows[r].gameObject, false);
        }

        private void PlaceRows(int rows)
        {
            if (boardRows == null) return;
            float pitch = VersusBoardMath.RowPitch(rows, rowsTop, rowsBottom, DesignRowPitch);
            float scale = pitch / DesignRowPitch;
            for (int r = 0; r < boardRows.Length; r++)
            {
                boardRows[r].anchoredPosition = new Vector2(rowsLeft, -(rowsTop + r * pitch));
                boardRows[r].localScale = new Vector3(scale, scale, 1f);
            }
        }

        // ------------------------------------------------------------------ helpers

        // Plain statements, no conditional expression (see VersusNorthDisplay.PlayerName).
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

        private Transform TransformAt(Transform[] items, int i)
        {
            if (items == null || i < 0 || i >= items.Length) return null;
            return items[i];
        }

        private TextMeshProUGUI TextAt(TextMeshProUGUI[] items, int i)
        {
            if (items == null || i < 0 || i >= items.Length) return null;
            return items[i];
        }

        private Image ImageAt(Image[] items, int i)
        {
            if (items == null || i < 0 || i >= items.Length) return null;
            return items[i];
        }

        private void SetCellActive(Transform[] items, int i, bool active)
        {
            Transform item = TransformAt(items, i);
            if (item == null) return;
            if (item.gameObject.activeSelf != active) item.gameObject.SetActive(active);
        }

        private void SetGroupActive(GameObject[] items, int i, bool active)
        {
            if (items == null || i < 0 || i >= items.Length || items[i] == null) return;
            if (items[i].activeSelf != active) items[i].SetActive(active);
        }

        private void SetActive(GameObject target, bool active)
        {
            if (target == null) return;
            if (target.activeSelf != active) target.SetActive(active);
        }

        private void SetText(TextMeshProUGUI text, string value)
        {
            if (text == null) return;
            if (text.text != value) text.text = value;
        }
    }
}
