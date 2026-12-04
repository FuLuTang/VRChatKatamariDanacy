using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The full snapshot of the prop ownership table (VERSUS_MODE B4): one Manual-sync object next to
    /// <see cref="VersusLedger"/> on the round object (so both always have the same owner). The owner publishes it
    /// every few commits, and a late joiner or a client that missed more than the increment ring installs it and then
    /// applies the commits after it (<see cref="VersusLedgerMath.Reconcile"/>). It carries the table only: 4 bits a row.
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class VersusLedgerSnapshot : UdonSharpBehaviour
    {
        [SerializeField] private VersusLedger ledger;

        // The synced arrays are allocated at their full size here so the behaviour syncs.
        [UdonSynced] private byte[] packed = new byte[512];
        // The commit sequence the table is the state after, and the round it belongs to.
        [UdonSynced] private int snapSeq;
        [UdonSynced] private int snapRound;

        private int outMessages;
        private int outBytes;
        private int outMaxBytes;
        private int outFailures;

        /// <summary>Owner only: packs <paramref name="table"/> and sends it.</summary>
        public void Publish(byte[] table, int rowCount, int commitSequence, int round)
        {
            if (!Networking.IsOwner(gameObject)) return;
            VersusLedgerMath.PackOwners(table, rowCount, packed);
            snapSeq = commitSequence;
            snapRound = round;
            RequestSerialization();
        }

        public override void OnDeserialization()
        {
            if (ledger != null) ledger.OnSnapshotArrived();
        }

        public override bool OnOwnershipRequest(VRCPlayerApi requester, VRCPlayerApi newOwner)
        {
            return false;
        }

        public override void OnPostSerialization(SerializationResult result)
        {
            if (!result.success)
            {
                outFailures = outFailures + 1;
                return;
            }
            outMessages = outMessages + 1;
            outBytes = outBytes + result.byteCount;
            if (result.byteCount > outMaxBytes) outMaxBytes = result.byteCount;
        }

        public byte[] GetPacked() { return packed; }
        public int GetSeq() { return snapSeq; }
        public int GetRound() { return snapRound; }

        public int GetOutMessages() { return outMessages; }
        public int GetOutBytes() { return outBytes; }
        public int GetOutMaxBytes() { return outMaxBytes; }
        public int GetOutFailures() { return outFailures; }

        public void ResetOutWindow()
        {
            outMessages = 0;
            outBytes = 0;
            outMaxBytes = 0;
            outFailures = 0;
        }
    }
}
