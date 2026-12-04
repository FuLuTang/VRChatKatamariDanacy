using UdonSharp;
using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// Shows the lit bank zone (VERSUS_MODE section 2.4): a translucent beam of light over the zone's ground ring. Every
    /// client works the lit zone out from the synced round and the server clock (<see cref="VersusLedger.GetActiveAnchor"/>),
    /// so players and spectators see the same one, and at most one beam is on. The beams are built by the assembler
    /// under the zone markers of every map; this behaviour only switches them.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusAnchorBeams : UdonSharpBehaviour
    {
        [SerializeField] private VersusLedger ledger;
        [SerializeField] private VersusMatch match;
        [Tooltip("The beam of every zone of every map: map row * 4 + zone (null = the map has no such zone).")]
        [SerializeField] private GameObject[] beams;
        [SerializeField] private float checkSeconds = 0.2f;

        private float nextCheck;
        private int lit = -2;

        private void Update()
        {
            if (Time.time < nextCheck) return;
            nextCheck = Time.time + checkSeconds;
            if (ledger == null || match == null || beams == null) return;

            int want = -1;
            if (match.GetPhase() == VersusMatchMath.PhasePlaying && ledger.IsCurrent())
            {
                int zone = ledger.GetActiveAnchor();
                if (zone >= 0) want = ledger.GetMapIndex() * VersusAnchorMath.AnchorCount + zone;
            }
            if (want == lit) return;
            lit = want;
            for (int i = 0; i < beams.Length; i++)
            {
                if (beams[i] != null) beams[i].SetActive(i == want);
            }
        }
    }
}
