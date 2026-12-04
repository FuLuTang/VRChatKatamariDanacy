using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRCKatamari.BallMotor;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The local player's side of swallowing (VERSUS_MODE section 2.4, B5): it asks the ledger's owner when the local
    /// ball touches a ball it may swallow, and plays what the owner decided on the local ball: frozen while it waits to
    /// respawn, carried to the respawn point with its diameter unchanged, a translucent shell while it is protected, and
    /// a short line of text for the swallow. It owns no synced state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asking. While the local ball is in the field (<see cref="VersusSwallowMath.LifeActive"/>) every drawn remote ball
    /// is tested with the same rule the owner uses (<see cref="VersusSwallowMath.DecideSwallow"/> on the confirmed
    /// diameters and the drawn positions); the nearest one that passes is named in
    /// <see cref="VersusLedger.SubmitSwallow"/>, again every <see cref="VersusSwallowMath.RequestIntervalSeconds"/> while
    /// the contact lasts. The owner checks it again with its own positions; this client only asks.
    /// </para>
    /// <para>
    /// Being swallowed. The ledger's life state of the local cell drives the rest. Waiting: the motor's input is held
    /// (<c>SetMenuOpen(true)</c>, the motor's own menu seam: no move, no turn) and a running dash is stopped; the camera
    /// stays on the local ball (01_GAME_DESIGN section 3: it never follows the enemy's ball) and the text says who did
    /// it and when the ball comes back. When the owner has picked the respawn point and the delay is over, the ball is
    /// moved there (<c>TeleportTo</c>, lifted by its growth so a grown ball does not start in the ground) and the input
    /// is released. Other clients hide the ball while it waits (<see cref="VersusBallSync"/> reads the same state).
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusSwallowClient : UdonSharpBehaviour
    {
        [Header("Wiring (written by the assembler)")]
        [SerializeField] private VersusMatch match;
        [SerializeField] private VersusLedger ledger;
        [SerializeField] private VersusLocalFlow flow;
        [SerializeField] private KatamariBallMotor motor;
        [Tooltip("The eight ball objects by roster cell (the drawn remote balls).")]
        [SerializeField] private VersusBallSync[] balls;
        [Tooltip("The text panel in front of the rider (under RidePanels); shown only with a line in it.")]
        [SerializeField] private GameObject textPanel;
        [SerializeField] private TextMeshProUGUI titleText;
        [SerializeField] private TextMeshProUGUI detailText;
        [Tooltip("The translucent shell round the local ball while it is protected after a respawn.")]
        [SerializeField] private Transform ownHalo;

        [Header("Tuning")]
        [Tooltip("Seconds the attacker's line stays up.")]
        [SerializeField] private float swallowerLineSeconds = 2.5f;
        [Tooltip("The shell's diameter as a multiple of the ball's.")]
        [SerializeField] private float haloScale = 1.15f;

        // Swallows already shown, per cell (the ledger's ko count).
        private int[] seenKo = new int[8];
        private int seenGeneration = -1;

        // The local ball.
        private bool frozen;
        private int frozenCell = -1;
        private bool haloOn;

        // Requests.
        private float lastRequestAt = -999f;
        private int lastVictim = -1;
        private int requests;

        // The text.
        private float textUntil;
        private bool textOn;
        private bool showingCountdown;

        private void Start()
        {
            SetText(false);
            if (ownHalo != null) ownHalo.gameObject.SetActive(false);
        }

        private void Update()
        {
            if (match == null || ledger == null || flow == null || motor == null) return;
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return;

            int cell = match.RosterIndexOf(me.playerId);
            bool current = ledger.IsCurrent();
            bool inRound = current && flow.IsInRound() && cell >= 0 && match.GetPhase() == VersusMatchMath.PhasePlaying;

            NoticeSwallows(cell, current, inRound);

            int life = inRound ? ledger.GetLifeState(cell) : VersusSwallowMath.LifeActive;
            UpdateOwnBall(cell, life, inRound);
            if (inRound && life == VersusSwallowMath.LifeActive) Ask(me, cell);
            else lastVictim = -1;
            UpdateText();
        }

        // ------------------------------------------------------------------ what the owner decided

        // A swallow the ledger has that this client has not shown yet: the attacker and the victim each get their line.
        private void NoticeSwallows(int cell, bool current, bool inRound)
        {
            int generation = ledger.GetGeneration();
            bool fresh = generation != seenGeneration;
            seenGeneration = generation;
            for (int c = 0; c < 8; c++)
            {
                int count = current ? ledger.GetKoCount(c) : 0;
                if (count == seenKo[c]) continue;
                seenKo[c] = count;
                if (fresh || !inRound || count == 0) continue;
                int by = ledger.GetKoBy(c);
                if (c == cell)
                {
                    ShowLine(VersusSwallowMath.VictimLine(NameOfCell(by)), "", -1f);
                    showingCountdown = true;
                    Debug.Log("[versus-swallow] CLIENT swallowed by cell " + by + " life=" + count);
                }
                else if (by == cell && cell >= 0)
                {
                    ShowLine(VersusSwallowMath.SwallowerLine(NameOfCell(c)), "", swallowerLineSeconds);
                    Debug.Log("[versus-swallow] CLIENT swallowed cell " + c + " clumps=" + ledger.GetClumpCount(cell));
                }
            }
        }

        private void UpdateOwnBall(int cell, int life, bool inRound)
        {
            if (life == VersusSwallowMath.LifeRespawnPending)
            {
                if (!frozen)
                {
                    frozen = true;
                    frozenCell = cell;
                    motor.CancelDash();
                    motor.SetMenuOpen(true);
                    Debug.Log("[versus-swallow] CLIENT input held, waiting to respawn");
                }
                SetHalo(false);
                return;
            }
            if (frozen)
            {
                frozen = false;
                // The wait is over (or the round is): to the respawn point, then the input back.
                if (inRound && cell == frozenCell) Respawn(cell);
                motor.SetMenuOpen(false);
                frozenCell = -1;
                if (showingCountdown)
                {
                    showingCountdown = false;
                    SetText(false);
                }
            }
            SetHalo(inRound && life == VersusSwallowMath.LifeProtected);
        }

        private void Respawn(int cell)
        {
            int slot = ledger.GetRespawnSlot(cell);
            Transform marker = match.GetSpawnMarker(slot);
            if (marker == null)
            {
                Debug.LogWarning("[versus-swallow] CLIENT no respawn marker for slot " + slot + "; the ball stays where it was");
                return;
            }
            float lift = VersusSwallowMath.RespawnLiftM(motor.GetCollisionRadiusWorldM(), 0.5f * motor.GetStartDiameterWorldM());
            Vector3 at = marker.position + Vector3.up * lift;
            motor.TeleportTo(at);
            Debug.Log("[versus-swallow] CLIENT respawned at slot " + slot + " " + at + " diameter "
                + (2f * motor.GetCollisionRadiusWorldM()) + " m");
        }

        private void SetHalo(bool on)
        {
            if (ownHalo == null) return;
            if (on)
            {
                ownHalo.position = motor.GetCenterWorld();
                ownHalo.localScale = Vector3.one * (2f * motor.GetCollisionRadiusWorldM() * haloScale);
            }
            if (haloOn == on) return;
            haloOn = on;
            ownHalo.gameObject.SetActive(on);
        }

        // ------------------------------------------------------------------ asking

        private void Ask(VRCPlayerApi me, int cell)
        {
            if (balls == null) return;
            Vector3 own = motor.GetCenterWorld();
            float ownRadius = motor.GetCollisionRadiusWorldM();
            float ownDiameter = ledger.GetConfirmedDiameterM(cell);
            int best = -1;
            float bestDistance = 0f;
            for (int c = 0; c < balls.Length && c < 8; c++)
            {
                VersusBallSync ball = balls[c];
                if (c == cell || ball == null || !ball.IsShowing()) continue;
                int id = match.GetRosterId(c);
                Vector3 there = ball.GetDrawnPosition();
                float radius = ball.GetDrawnRadius();
                bool contact = VersusSwallowMath.InContact(own.x, own.y, own.z, ownRadius, there.x, there.y, there.z, radius);
                int count = ledger.GetKoCount(c);
                int verdict = VersusSwallowMath.DecideSwallow(true, cell, c, id, count, count, VersusSwallowMath.LifeActive,
                    ledger.GetLifeState(c), ownDiameter, ledger.GetConfirmedDiameterM(c), true, contact);
                if (verdict != VersusSwallowMath.SwallowAccepted) continue;
                float dx = own.x - there.x;
                float dy = own.y - there.y;
                float dz = own.z - there.z;
                float distance = dx * dx + dy * dy + dz * dz;
                if (best < 0 || distance < bestDistance)
                {
                    best = c;
                    bestDistance = distance;
                }
            }
            if (best < 0)
            {
                lastVictim = -1;
                return;
            }
            if (!VersusSwallowMath.ShouldSendRequest(Time.time, lastRequestAt, lastVictim, best) || Networking.IsClogged) return;
            if (best != lastVictim)
                Debug.Log("[versus-swallow] CLIENT asks to swallow cell " + best + " (" + ownDiameter + " m vs "
                    + ledger.GetConfirmedDiameterM(best) + " m)");
            lastVictim = best;
            lastRequestAt = Time.time;
            requests = requests + 1;
            ledger.SubmitSwallow(best, ledger.GetKoCount(best));
        }

        // ------------------------------------------------------------------ the text

        private void ShowLine(string title, string detail, float seconds)
        {
            if (titleText != null) titleText.text = title;
            if (detailText != null) detailText.text = detail;
            textUntil = seconds > 0f ? Time.time + seconds : -1f;
            showingCountdown = false;
            SetText(true);
        }

        private void UpdateText()
        {
            if (!textOn) return;
            if (showingCountdown)
            {
                VRCPlayerApi me = Networking.LocalPlayer;
                int cell = Utilities.IsValid(me) ? match.RosterIndexOf(me.playerId) : -1;
                if (cell < 0)
                {
                    showingCountdown = false;
                    SetText(false);
                    return;
                }
                if (detailText != null)
                    detailText.text = VersusSwallowMath.RespawnCountdownLine(ledger.GetRespawnSecondsLeft(cell));
                return;
            }
            if (textUntil > 0f && Time.time >= textUntil) SetText(false);
        }

        private void SetText(bool on)
        {
            textOn = on;
            if (textPanel != null) textPanel.SetActive(on);
        }

        private string NameOfCell(int c)
        {
            int id = match.GetRosterId(c);
            if (id < 0) id = -id;
            VRCPlayerApi player = VRCPlayerApi.GetPlayerById(id);
            return Utilities.IsValid(player) ? player.displayName : "-";
        }

        // ------------------------------------------------------------------ read-only (acceptance checks)

        public bool IsFrozen() { return frozen; }
        public int GetRequestCount() { return requests; }
    }
}
