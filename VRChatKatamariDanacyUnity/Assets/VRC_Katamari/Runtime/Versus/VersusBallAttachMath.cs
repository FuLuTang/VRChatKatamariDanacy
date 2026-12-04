using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The attached props of a remote ball: what travels and how many are drawn. The owner sends a few
    /// of the props its own display shows (owner 2026-11-23: other players' balls show the 5 biggest and the 5
    /// most recent, <see cref="BiggestCap"/> + <see cref="RecentCap"/>), each as the row of the prop in the
    /// field (the same on every client: the scene is the same), its pose in the ball's rolling frame, and
    /// the receiver draws a stand-in box of the prop's own size there. Pure functions.
    /// </summary>
    /// <remarks>
    /// A pose is three shorts of centimetres and a packed rotation (<see cref="VersusBallSyncMath.PackRotation"/>):
    /// 10 bytes, plus 2 for the row. Rows are shorts, so a field of more than 32767 props cannot be shown
    /// remotely (<see cref="RowFits"/>). The poses of attached props never change, so only a change of which
    /// rows are shown is sent.
    /// </remarks>
    public static class VersusBallAttachMath
    {
        public const int BiggestCap = 5;
        public const int RecentCap = 5;
        public const int MaxEntries = BiggestCap + RecentCap;

        public const int MaxRow = 32767;
        public const float PositionStepM = 0.01f;

        public static bool RowFits(int row)
        {
            return row >= 0 && row <= MaxRow;
        }

        public static short QuantizePosition(float metres)
        {
            if (float.IsNaN(metres)) return 0;
            float steps = metres / PositionStepM;
            if (steps > 32767f) steps = 32767f;
            if (steps < -32767f) steps = -32767f;
            return (short)Mathf.RoundToInt(steps);
        }

        public static float DequantizePosition(short steps)
        {
            return steps * PositionStepM;
        }

        /// <summary>
        /// One edge of a stand-in box: the prop's own edge, no thinner than <paramref name="minM"/> and no longer
        /// than <paramref name="maxM"/> (a prop longer than that cannot have been absorbed, so a bigger value
        /// is a wrong row or a garbled message, not something to draw); a non-finite value is the minimum.
        /// </summary>
        public static float ProxyEdge(float edgeM, float minM, float maxM)
        {
            if (float.IsNaN(edgeM) || float.IsInfinity(edgeM) || edgeM < minM) return minM;
            return edgeM > maxM ? maxM : edgeM;
        }

        /// <summary>How many of <paramref name="sent"/> entries a receiver draws: never more than the cap and the table.</summary>
        public static int ShownCount(int sent, int tableLength)
        {
            int n = sent < MaxEntries ? sent : MaxEntries;
            if (n > tableLength) n = tableLength;
            return n < 0 ? 0 : n;
        }

        /// <summary>True when the rows a sender would send now differ from those it sent last (count or any row).</summary>
        public static bool RowsChanged(short[] sentRows, int sentCount, int[] rows, int count)
        {
            if (sentCount != count) return true;
            for (int i = 0; i < count; i++)
            {
                if (sentRows[i] != rows[i]) return true;
            }
            return false;
        }
    }
}
