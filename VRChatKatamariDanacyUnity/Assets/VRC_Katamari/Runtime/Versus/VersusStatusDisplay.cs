using TMPro;
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The temporary status text above the join zone: phase, countdown, roster. It only reads
    /// <see cref="VersusMatch"/>; the formal panel replaces it and reads the same getters.
    /// </summary>
    /// <remarks>
    /// The board turns about the vertical axis to face the local player's head (the canvas reads
    /// from its -Z side). Pressing it asks the owner for the next map (lobby only).
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusStatusDisplay : UdonSharpBehaviour
    {
        [SerializeField] private VersusMatch match;
        [SerializeField] private TextMeshProUGUI text;
        [SerializeField] private float refreshSeconds = 0.2f;

        private float nextRefresh;

        private void Update()
        {
            FaceViewer();
            if (Time.time < nextRefresh) return;
            nextRefresh = Time.time + refreshSeconds;
            Refresh();
        }

        public override void Interact()
        {
            if (match != null) match.RequestCycleMap();
        }

        private void FaceViewer()
        {
            VRCPlayerApi me = Networking.LocalPlayer;
            if (!Utilities.IsValid(me)) return;
            Vector3 head = me.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
            Vector3 here = transform.position;
            float dx = here.x - head.x;
            float dz = here.z - head.z;
            if (dx * dx + dz * dz < 0.0001f) return;
            float yaw = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        private void Refresh()
        {
            if (match == null || text == null) return;
            int phase = match.GetPhase();
            double now = Networking.GetServerTimeInSeconds();
            double start = match.GetStartTime();
            int count = match.GetRosterCount();
            int cap = match.GetCap();

            string body = VersusStatusText.Title + "\n" + VersusStatusText.Headline(phase) + "\n"
                + VersusStatusText.Detail(phase, count, cap,
                    VersusMatchMath.Remaining(now, VersusMatchMath.LockAt(start)),
                    VersusMatchMath.Remaining(now, VersusMatchMath.GoAt(start)),
                    VersusMatchMath.Remaining(now, VersusMatchMath.PlayEnd(start)),
                    match.IsMapPlayable());
            if (!VersusMatchMath.IsLockedPhase(phase)) body = body + "\n" + VersusStatusText.Count(count, cap);

            // A player in the zone who is not on a full roster is told why.
            VRCPlayerApi me = Networking.LocalPlayer;
            if (Utilities.IsValid(me) && !VersusMatchMath.IsLockedPhase(phase)
                && match.RosterIndexOf(me.playerId) < 0 && count >= cap
                && match.IsInsideZone(me.GetPosition()))
            {
                body = body + "\n" + VersusStatusText.ZoneFull;
            }

            for (int i = 0; i < 8; i++)
            {
                int id = match.GetRosterId(i);
                if (id == 0) continue;
                string label = "×";
                if (id > 0)
                {
                    VRCPlayerApi player = VRCPlayerApi.GetPlayerById(id);
                    label = Utilities.IsValid(player) ? player.displayName : "-";
                }
                body = body + "\n" + (i + 1) + " " + label;
            }
            text.text = body;
        }
    }
}
