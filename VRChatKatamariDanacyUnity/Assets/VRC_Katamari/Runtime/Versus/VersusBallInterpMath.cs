using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// Where a remote ball is drawn: a short buffer of what its rider sent, read a little in the past
    /// (interpolated between two messages, never between a message and a guess), and when the newest
    /// message is older than the read time, extrapolated for a bounded time and then held. Pure functions
    /// over caller-owned float arrays (U# has no struct to hold a sample).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A sample is <see cref="Stride"/> floats: time, position (3), velocity (3), displayed diameter, the
    /// rotation (4), the flags. Times are seconds on one clock; the caller makes them from the senders'
    /// server stamps (<see cref="VersusBallSyncMath.ElapsedSeconds"/>) so the receive jitter does not enter.
    /// Samples are kept oldest first; a sample not newer than the newest one is dropped.
    /// </para>
    /// <para>
    /// Between two samples the position is a cubic Hermite curve through both positions with the sent
    /// velocities as tangents, so a ball that curves is drawn curving and the picture has no corner at a
    /// message; the tangents are limited to twice the segment length so a wrong velocity cannot swing the
    /// ball out of the segment. A jump of more than the snap distance (a respawn, a teleport) is not
    /// interpolated: the ball is drawn at the new place at once. The rotation is interpolated by
    /// normalised lerp. Past the newest sample the ball keeps its last velocity for at most
    /// <c>maxExtrapolateSeconds</c> and keeps rolling at that speed, then stands still: a ball whose
    /// rider stopped sending (a frozen client) does not drift away.
    /// </para>
    /// </remarks>
    public static class VersusBallInterpMath
    {
        public const int Capacity = 4;
        public const int Stride = 13;

        public const int T = 0;
        public const int PX = 1;
        public const int PY = 2;
        public const int PZ = 3;
        public const int VX = 4;
        public const int VY = 5;
        public const int VZ = 6;
        public const int Diameter = 7;
        public const int QX = 8;
        public const int QY = 9;
        public const int QZ = 10;
        public const int QW = 11;
        public const int Flags = 12;

        // What Sample writes: x, y, z, diameter, qx, qy, qz, qw, flags, seconds past the newest sample.
        public const int OutStride = 10;
        public const int OutX = 0;
        public const int OutY = 1;
        public const int OutZ = 2;
        public const int OutDiameter = 3;
        public const int OutQX = 4;
        public const int OutQY = 5;
        public const int OutQZ = 6;
        public const int OutQW = 7;
        public const int OutFlags = 8;
        public const int OutBeyond = 9;

        public const int ModeNone = 0;
        public const int ModeInterpolated = 1;
        public const int ModeOldest = 2;
        public const int ModeExtrapolated = 3;
        public const int ModeHeld = 4;

        /// <summary>
        /// Adds a sample as the newest one (dropping the oldest when full). False, and nothing changes,
        /// when it is not newer than the newest sample.
        /// </summary>
        public static bool Push(float[] buffer, ref int count, float time, float px, float py, float pz,
            float vx, float vy, float vz, float diameter, float qx, float qy, float qz, float qw, int flags)
        {
            if (buffer == null || buffer.Length < Capacity * Stride) return false;
            if (count < 0) count = 0;
            if (count > 0 && time <= buffer[(count - 1) * Stride + T]) return false;
            if (count == Capacity)
            {
                for (int i = 0; i < (Capacity - 1) * Stride; i++) buffer[i] = buffer[i + Stride];
                count = Capacity - 1;
            }
            int at = count * Stride;
            buffer[at + T] = time;
            buffer[at + PX] = px;
            buffer[at + PY] = py;
            buffer[at + PZ] = pz;
            buffer[at + VX] = vx;
            buffer[at + VY] = vy;
            buffer[at + VZ] = vz;
            buffer[at + Diameter] = diameter;
            buffer[at + QX] = qx;
            buffer[at + QY] = qy;
            buffer[at + QZ] = qz;
            buffer[at + QW] = qw;
            buffer[at + Flags] = flags;
            count = count + 1;
            return true;
        }

        /// <summary>The newest sample's time, or 0 when empty.</summary>
        public static float NewestTime(float[] buffer, int count)
        {
            if (buffer == null || count <= 0) return 0f;
            return buffer[(count - 1) * Stride + T];
        }

        /// <summary>
        /// The ball as drawn at <paramref name="renderTime"/>: writes the <c>Out*</c> values to
        /// <paramref name="result"/> and returns how it got them (<c>Mode*</c>; <see cref="ModeNone"/>
        /// for an empty buffer).
        /// </summary>
        public static int Sample(float[] buffer, int count, float renderTime, float maxExtrapolateSeconds,
            float snapDistanceM, float[] result)
        {
            if (buffer == null || result == null || result.Length < OutStride || count <= 0) return ModeNone;
            result[OutBeyond] = 0f;
            int last = (count - 1) * Stride;
            float newest = buffer[last + T];
            float oldest = buffer[T];

            if (renderTime <= oldest)
            {
                CopyOut(buffer, 0, result);
                return ModeOldest;
            }

            if (renderTime >= newest)
            {
                float beyond = renderTime - newest;
                float used = beyond < maxExtrapolateSeconds ? beyond : maxExtrapolateSeconds;
                if (used < 0f) used = 0f;
                CopyOut(buffer, last, result);
                result[OutX] = buffer[last + PX] + buffer[last + VX] * used;
                result[OutY] = buffer[last + PY] + buffer[last + VY] * used;
                result[OutZ] = buffer[last + PZ] + buffer[last + VZ] * used;
                float rx;
                float ry;
                float rz;
                float rw;
                RollRotation(buffer[last + QX], buffer[last + QY], buffer[last + QZ], buffer[last + QW],
                    buffer[last + VX], buffer[last + VZ], used, buffer[last + Diameter] * 0.5f,
                    out rx, out ry, out rz, out rw);
                result[OutQX] = rx;
                result[OutQY] = ry;
                result[OutQZ] = rz;
                result[OutQW] = rw;
                result[OutBeyond] = beyond;
                return beyond <= maxExtrapolateSeconds ? ModeExtrapolated : ModeHeld;
            }

            // Between two samples: the pair that holds renderTime.
            int b = 1;
            while (b < count - 1 && buffer[b * Stride + T] < renderTime) b = b + 1;
            int a = (b - 1) * Stride;
            b = b * Stride;
            float t0 = buffer[a + T];
            float t1 = buffer[b + T];
            float h = t1 - t0;
            if (h <= 1e-5f)
            {
                CopyOut(buffer, b, result);
                return ModeInterpolated;
            }
            float s = (renderTime - t0) / h;
            float dx = buffer[b + PX] - buffer[a + PX];
            float dy = buffer[b + PY] - buffer[a + PY];
            float dz = buffer[b + PZ] - buffer[a + PZ];
            float segment = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
            if (segment > snapDistanceM)
            {
                // A jump (respawn): the new place at once, no flight across the map.
                CopyOut(buffer, b, result);
                return ModeInterpolated;
            }

            // Tangents: velocity times the segment time, limited to twice the segment length.
            float limit = 2f * segment + 0.05f;
            float k0 = TangentScale(buffer[a + VX], buffer[a + VY], buffer[a + VZ], h, limit);
            float k1 = TangentScale(buffer[b + VX], buffer[b + VY], buffer[b + VZ], h, limit);
            float s2 = s * s;
            float s3 = s2 * s;
            float h00 = 2f * s3 - 3f * s2 + 1f;
            float h10 = s3 - 2f * s2 + s;
            float h01 = -2f * s3 + 3f * s2;
            float h11 = s3 - s2;
            result[OutX] = h00 * buffer[a + PX] + h10 * h * k0 * buffer[a + VX]
                + h01 * buffer[b + PX] + h11 * h * k1 * buffer[b + VX];
            result[OutY] = h00 * buffer[a + PY] + h10 * h * k0 * buffer[a + VY]
                + h01 * buffer[b + PY] + h11 * h * k1 * buffer[b + VY];
            result[OutZ] = h00 * buffer[a + PZ] + h10 * h * k0 * buffer[a + VZ]
                + h01 * buffer[b + PZ] + h11 * h * k1 * buffer[b + VZ];
            result[OutDiameter] = buffer[a + Diameter] + (buffer[b + Diameter] - buffer[a + Diameter]) * s;

            float ax = buffer[a + QX];
            float ay = buffer[a + QY];
            float az = buffer[a + QZ];
            float aw = buffer[a + QW];
            float bx = buffer[b + QX];
            float by = buffer[b + QY];
            float bz = buffer[b + QZ];
            float bw = buffer[b + QW];
            float dot = ax * bx + ay * by + az * bz + aw * bw;
            if (dot < 0f)
            {
                bx = -bx; by = -by; bz = -bz; bw = -bw;
            }
            float qx = ax + (bx - ax) * s;
            float qy = ay + (by - ay) * s;
            float qz = az + (bz - az) * s;
            float qw = aw + (bw - aw) * s;
            float length = Mathf.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
            if (length < 1e-6f)
            {
                qx = 0f; qy = 0f; qz = 0f; qw = 1f;
            }
            else
            {
                qx = qx / length; qy = qy / length; qz = qz / length; qw = qw / length;
            }
            result[OutQX] = qx;
            result[OutQY] = qy;
            result[OutQZ] = qz;
            result[OutQW] = qw;
            // The newer sample's flags once its time has been passed by the middle of the segment.
            result[OutFlags] = s < 0.5f ? buffer[a + Flags] : buffer[b + Flags];
            return ModeInterpolated;
        }

        /// <summary>
        /// The rotation of a ball that kept rolling for <paramref name="seconds"/> at the planar velocity
        /// (<paramref name="vx"/>, <paramref name="vz"/>): turned about the horizontal axis at right angles
        /// to the motion by speed times time over radius. A standing ball (or no radius) keeps its rotation.
        /// </summary>
        public static void RollRotation(float qx, float qy, float qz, float qw, float vx, float vz,
            float seconds, float radius, out float rx, out float ry, out float rz, out float rw)
        {
            rx = qx; ry = qy; rz = qz; rw = qw;
            float speed = Mathf.Sqrt(vx * vx + vz * vz);
            if (speed < 1e-4f || radius < 1e-4f || seconds <= 0f) return;
            // up x velocity = (vz, 0, -vx)
            float ax = vz / speed;
            float az = -vx / speed;
            float half = 0.5f * speed * seconds / radius;
            float sin = Mathf.Sin(half);
            float cos = Mathf.Cos(half);
            float dx = ax * sin;
            float dz = az * sin;
            // delta * q, the turn applied in world space.
            rx = cos * qx + dx * qw + 0f * qz - dz * qy;
            ry = cos * qy + 0f * qw + dz * qx - dx * qz;
            rz = cos * qz + dz * qw + dx * qy - 0f * qx;
            rw = cos * qw - dx * qx - dz * qz;
        }

        // 1 when the tangent velocity * h is short enough, else the factor that shortens it to the limit.
        private static float TangentScale(float vx, float vy, float vz, float h, float limit)
        {
            float length = Mathf.Sqrt(vx * vx + vy * vy + vz * vz) * h;
            if (length <= limit || length < 1e-6f) return 1f;
            return limit / length;
        }

        private static void CopyOut(float[] buffer, int at, float[] result)
        {
            result[OutX] = buffer[at + PX];
            result[OutY] = buffer[at + PY];
            result[OutZ] = buffer[at + PZ];
            result[OutDiameter] = buffer[at + Diameter];
            result[OutQX] = buffer[at + QX];
            result[OutQY] = buffer[at + QY];
            result[OutQZ] = buffer[at + QZ];
            result[OutQW] = buffer[at + QW];
            result[OutFlags] = buffer[at + Flags];
        }
    }
}
