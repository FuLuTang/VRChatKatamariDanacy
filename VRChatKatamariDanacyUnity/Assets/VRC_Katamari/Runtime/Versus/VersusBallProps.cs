using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRCKatamari.BallMotor;
using VRCKatamari.Pickup;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The props stuck to somebody's ball, as the other players see them: the minimum visible version of the
    /// remote proxy of VERSUS_MODE section 3.3. It sits on the ball object next to <see cref="VersusBallSync"/>
    /// (a second Manual behaviour, so a change of props does not resend the position and the other way
    /// round). The owner sends which props its own display shows (the 5 biggest plus the 5 most recent, owner
    /// 2026-11-23) as rows of the field with their poses in the ball's rolling frame; everybody else draws a
    /// plain box of the prop's own size at each pose.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What this is not yet. The rows come from the sender's own display, not from the arbiter's confirmed
    /// ledger (that arrives with B4, when "confirmed" exists across clients), so a prop that the ledger later
    /// gives to somebody else can be drawn for a moment. The stand-in is a grey box, not the prop's mesh and
    /// material; <c>RemoteProxyMath</c> (the per-event digest, revision and priority table of T56) is not used:
    /// at 5 + 5 props the whole set is resent when it changes, which is the simpler thing to keep right.
    /// </para>
    /// <para>
    /// Rate. The poses of attached props never change, so a message goes out only when the set of rows
    /// changed, at most once per <c>sendIntervalSeconds</c>, and not while the network is clogged.
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class VersusBallProps : UdonSharpBehaviour
    {
        [SerializeField] private VersusBallSync ball;
        [SerializeField] private VersusMatch match;
        [Tooltip("The local ball's motor: its centre and rolling rotation are the frame the poses are sent in.")]
        [SerializeField] private KatamariBallMotor motor;
        [Tooltip("The pickup host of each map row of the arbiter (same order); the senders read their display from it, the readers its prop sizes.")]
        [SerializeField] private PickupFieldHost[] mapPickupHosts;
        [Tooltip("The stand-in boxes, 10, children of the drawn ball (they roll with it).")]
        [SerializeField] private Transform[] proxies;
        [SerializeField] private float checkIntervalSeconds = 0.5f;
        [SerializeField] private float sendIntervalSeconds = 1f;
        [Tooltip("A stand-in is never drawn thinner than this (metres).")]
        [SerializeField] private float minProxySizeM = 0.02f;
        [Tooltip("...and never longer than this (metres): a longer prop cannot have been absorbed, so it is a wrong row or a garbled message.")]
        [SerializeField] private float maxProxySizeM = 3f;

        // ---- Synced (the owner writes): row (short), pose in centimetres (3 shorts), rotation (int) per entry ----
        [UdonSynced] private short[] attachRows = new short[10];
        [UdonSynced] private short[] attachPosition = new short[30];
        [UdonSynced] private int[] attachRotation = new int[10];
        [UdonSynced] private byte attachCount;

        private int[] scratch = new int[10];
        private float nextCheck;
        private float lastSend = -100f;
        private bool applyPending;
        private int appliedMap = -1;

        // statistics
        private int outMessages;
        private int outBytes;
        private int outMaxBytes;
        private int inMessages;

        private void Update()
        {
            if (ball == null || match == null) return;
            if (ball.IsWriting())
            {
                if (Time.time >= nextCheck)
                {
                    nextCheck = Time.time + checkIntervalSeconds;
                    SendIfChanged();
                }
                return;
            }
            if (applyPending && ball.IsShowing()) Apply();
            else if (!ball.IsShowing() && appliedMap >= 0) HideAll();
        }

        // ------------------------------------------------------------------ send

        private PickupFieldHost HostOfMap()
        {
            int map = match.GetMapIndex();
            if (mapPickupHosts == null || map < 0 || map >= mapPickupHosts.Length) return null;
            return mapPickupHosts[map];
        }

        private void SendIfChanged()
        {
            PickupFieldHost host = HostOfMap();
            if (host == null || motor == null) return;
            int count = host.CopyDisplayRows(VersusBallAttachMath.BiggestCap, VersusBallAttachMath.RecentCap, scratch);
            // Rows the message cannot carry are left out.
            int kept = 0;
            for (int i = 0; i < count; i++)
            {
                if (!VersusBallAttachMath.RowFits(scratch[i])) continue;
                scratch[kept] = scratch[i];
                kept = kept + 1;
            }
            if (!VersusBallAttachMath.RowsChanged(attachRows, attachCount, scratch, kept)) return;
            if (Time.time - lastSend < sendIntervalSeconds) return;
            if (Networking.IsClogged) return;

            // The pose in the frame the receivers draw: the ball's centre and rolling rotation (the same
            // ones VersusBallSync sends), whatever the hierarchy of the attachment root is.
            Vector3 centre = motor.GetCenterWorld();
            Quaternion inverseRoll = Quaternion.Inverse(motor.GetVisualRollRotation());
            for (int i = 0; i < attachRows.Length; i++)
            {
                if (i < kept)
                {
                    Transform prop = host.GetPropTransform(scratch[i]);
                    Vector3 local = prop == null ? Vector3.zero : inverseRoll * (prop.position - centre);
                    Quaternion turn = prop == null ? Quaternion.identity : inverseRoll * prop.rotation;
                    attachRows[i] = (short)scratch[i];
                    attachPosition[i * 3] = VersusBallAttachMath.QuantizePosition(local.x);
                    attachPosition[i * 3 + 1] = VersusBallAttachMath.QuantizePosition(local.y);
                    attachPosition[i * 3 + 2] = VersusBallAttachMath.QuantizePosition(local.z);
                    attachRotation[i] = VersusBallSyncMath.PackRotation(turn.x, turn.y, turn.z, turn.w);
                }
                else
                {
                    attachRows[i] = (short)0;
                    attachPosition[i * 3] = (short)0;
                    attachPosition[i * 3 + 1] = (short)0;
                    attachPosition[i * 3 + 2] = (short)0;
                    attachRotation[i] = 0;
                }
            }
            attachCount = (byte)kept;
            lastSend = Time.time;
            RequestSerialization();
        }

        public override void OnPostSerialization(SerializationResult result)
        {
            if (!result.success) return;
            outMessages = outMessages + 1;
            outBytes = outBytes + result.byteCount;
            if (result.byteCount > outMaxBytes) outMaxBytes = result.byteCount;
        }

        // ------------------------------------------------------------------ read

        public override void OnDeserialization()
        {
            if (Networking.IsOwner(gameObject)) return;
            inMessages = inMessages + 1;
            applyPending = true;
        }

        // Puts the boxes where the sender said. Needs the host (the same scene on every client: the same rows
        // are the same props, so their own sizes are known here without sending them).
        private void Apply()
        {
            PickupFieldHost host = HostOfMap();
            if (host == null || proxies == null) return;
            applyPending = false;
            appliedMap = match.GetMapIndex();
            int shown = VersusBallAttachMath.ShownCount(attachCount, proxies.Length);
            for (int i = 0; i < proxies.Length; i++)
            {
                Transform proxy = proxies[i];
                if (proxy == null) continue;
                if (i >= shown)
                {
                    proxy.gameObject.SetActive(false);
                    continue;
                }
                Vector3 size = host.GetPropOwnSize(attachRows[i]);
                float sx = VersusBallAttachMath.ProxyEdge(size.x, minProxySizeM, maxProxySizeM);
                float sy = VersusBallAttachMath.ProxyEdge(size.y, minProxySizeM, maxProxySizeM);
                float sz = VersusBallAttachMath.ProxyEdge(size.z, minProxySizeM, maxProxySizeM);
                float qx;
                float qy;
                float qz;
                float qw;
                VersusBallSyncMath.UnpackRotation(attachRotation[i], out qx, out qy, out qz, out qw);
                proxy.localPosition = new Vector3(VersusBallAttachMath.DequantizePosition(attachPosition[i * 3]),
                    VersusBallAttachMath.DequantizePosition(attachPosition[i * 3 + 1]),
                    VersusBallAttachMath.DequantizePosition(attachPosition[i * 3 + 2]));
                proxy.localRotation = new Quaternion(qx, qy, qz, qw);
                proxy.localScale = new Vector3(sx, sy, sz);
                proxy.gameObject.SetActive(true);
            }
        }

        private void HideAll()
        {
            appliedMap = -1;
            applyPending = true;
            if (proxies == null) return;
            for (int i = 0; i < proxies.Length; i++)
            {
                if (proxies[i] != null) proxies[i].gameObject.SetActive(false);
            }
        }

        // ------------------------------------------------------------------ read-only state

        public int GetShownCount()
        {
            return ball != null && ball.IsShowing() ? VersusBallAttachMath.ShownCount(attachCount, proxies == null ? 0 : proxies.Length) : 0;
        }

        public int GetOutMessages() { return outMessages; }
        public int GetOutBytes() { return outBytes; }
        public int GetOutMaxBytes() { return outMaxBytes; }
        public int GetInMessages() { return inMessages; }

        public void ResetWindow()
        {
            outMessages = 0;
            outBytes = 0;
            outMaxBytes = 0;
            inMessages = 0;
        }
    }
}
