using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// What a player's ball sends to the other players, and when (VERSUS_MODE section 3.3): the send
    /// decision and the quantisation of the payload. Pure functions; <see cref="VersusBallSync"/> calls them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One ball, one synced object, written only by the player who rides it (the object's owner). The
    /// payload is the ball's presentation, never a judgement: position (3 floats), planar and vertical
    /// velocity (3 shorts, 0.02 m/s steps), the displayed diameter (a ushort, 1 cm steps), the rolling
    /// rotation (one int, smallest-three), a server-clock stamp in milliseconds and a flags byte. That is
    /// <see cref="PayloadBytes"/> bytes of data per serialization; the protocol overhead is not known and is
    /// what the <c>[versus-sync]</c> log measures.
    /// </para>
    /// <para>
    /// When to send. Never faster than <see cref="DefaultMinIntervalSeconds"/>. Sooner than the heartbeat only
    /// when the receivers' guess would be wrong: the position the last message predicts (position plus
    /// velocity times the time since) is more than the tolerance off, or the velocity changed by more than its
    /// tolerance, or the diameter or the flags changed. Otherwise one heartbeat every
    /// <see cref="DefaultHeartbeatSeconds"/> keeps late joiners and the extrapolation bound honest. A ball
    /// rolling straight at a steady speed therefore costs two messages a second, a ball being steered up to
    /// ten.
    /// </para>
    /// </remarks>
    public static class VersusBallSyncMath
    {
        /// <summary>One ball object per roster cell.</summary>
        public const int PoolSize = 8;

        // The flags byte.
        /// <summary>The ball is in the round and live; without it the receivers show nothing.</summary>
        public const int FlagLive = 1;
        public const int FlagDashing = 2;
        public const int FlagFalling = 4;

        // Why a message went out (the log prints it).
        public const int ReasonNone = 0;
        public const int ReasonFirst = 1;
        public const int ReasonFlags = 2;
        public const int ReasonDiameter = 3;
        public const int ReasonPosition = 4;
        public const int ReasonVelocity = 5;
        public const int ReasonHeartbeat = 6;

        public const float DefaultMinIntervalSeconds = 0.1f;
        public const float DefaultHeartbeatSeconds = 0.5f;
        public const float DefaultPositionToleranceM = 0.15f;
        public const float DefaultVelocityToleranceMps = 1.0f;

        public const float VelocityStepMps = 0.02f;
        public const float DiameterStepM = 0.01f;

        /// <summary>Position 12 + velocity 6 + diameter 2 + rotation 4 + stamp 4 + flags 1.</summary>
        public const int PayloadBytes = 29;

        // The largest of the four quaternion components is at least this fraction of the others'
        // reach: every other component is within +-1/sqrt(2).
        private const float RotationRange = 0.70710678f;
        private const int RotationLevels = 1023;

        /// <summary>
        /// The reason to send now, or <see cref="ReasonNone"/>. <paramref name="sentBefore"/> false sends
        /// at once; everything else waits for <paramref name="minInterval"/>.
        /// </summary>
        public static int SendReason(bool sentBefore, float sinceLastSend, float minInterval, float heartbeat,
            float positionErrorM, float positionToleranceM, float velocityChangeMps, float velocityToleranceMps,
            bool diameterChanged, bool flagsChanged)
        {
            if (!sentBefore) return ReasonFirst;
            if (sinceLastSend < minInterval) return ReasonNone;
            if (flagsChanged) return ReasonFlags;
            if (diameterChanged) return ReasonDiameter;
            if (positionErrorM > positionToleranceM) return ReasonPosition;
            if (velocityChangeMps > velocityToleranceMps) return ReasonVelocity;
            if (sinceLastSend >= heartbeat) return ReasonHeartbeat;
            return ReasonNone;
        }

        /// <summary>
        /// How far the current position is from where the last message said it would be by now: the
        /// last position plus the last velocity times <paramref name="secondsSince"/>.
        /// </summary>
        public static float PredictionErrorM(float lastX, float lastY, float lastZ, float lastVx, float lastVy,
            float lastVz, float secondsSince, float x, float y, float z)
        {
            float dx = x - (lastX + lastVx * secondsSince);
            float dy = y - (lastY + lastVy * secondsSince);
            float dz = z - (lastZ + lastVz * secondsSince);
            return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        public static float VelocityChangeMps(float vx0, float vy0, float vz0, float vx1, float vy1, float vz1)
        {
            float dx = vx1 - vx0;
            float dy = vy1 - vy0;
            float dz = vz1 - vz0;
            return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // ---------------------------------------------------------------- quantisation

        /// <summary>A velocity component in 0.02 m/s steps, clamped to the short range.</summary>
        public static short QuantizeVelocity(float metresPerSecond)
        {
            if (float.IsNaN(metresPerSecond)) return 0;
            float steps = metresPerSecond / VelocityStepMps;
            if (steps > 32767f) steps = 32767f;
            if (steps < -32767f) steps = -32767f;
            return (short)Mathf.RoundToInt(steps);
        }

        public static float DequantizeVelocity(short steps)
        {
            return steps * VelocityStepMps;
        }

        /// <summary>A diameter in 1 cm steps, clamped to 0..655.35 m.</summary>
        public static ushort QuantizeDiameter(float metres)
        {
            if (float.IsNaN(metres) || metres <= 0f) return 0;
            float steps = metres / DiameterStepM;
            if (steps > 65535f) steps = 65535f;
            return (ushort)Mathf.RoundToInt(steps);
        }

        public static float DequantizeDiameter(ushort steps)
        {
            return steps * DiameterStepM;
        }

        /// <summary>
        /// A unit rotation in one int: the index of the largest component in the top two bits, the other
        /// three as 10-bit levels over +-1/sqrt(2) in the remaining thirty (the largest is rebuilt and
        /// is kept non-negative by negating the whole rotation). The angle error is about 0.2 degrees.
        /// </summary>
        public static int PackRotation(float x, float y, float z, float w)
        {
            float length = Mathf.Sqrt(x * x + y * y + z * z + w * w);
            if (float.IsNaN(length) || length < 1e-6f)
            {
                x = 0f; y = 0f; z = 0f; w = 1f;
            }
            else
            {
                x = x / length; y = y / length; z = z / length; w = w / length;
            }
            int index = 0;
            float best = Mathf.Abs(x);
            if (Mathf.Abs(y) > best) { index = 1; best = Mathf.Abs(y); }
            if (Mathf.Abs(z) > best) { index = 2; best = Mathf.Abs(z); }
            if (Mathf.Abs(w) > best) { index = 3; best = Mathf.Abs(w); }
            float largest = index == 0 ? x : (index == 1 ? y : (index == 2 ? z : w));
            float sign = largest < 0f ? -1f : 1f;
            float a;
            float b;
            float c;
            if (index == 0) { a = y; b = z; c = w; }
            else if (index == 1) { a = x; b = z; c = w; }
            else if (index == 2) { a = x; b = y; c = w; }
            else { a = x; b = y; c = z; }
            int qa = Level(a * sign);
            int qb = Level(b * sign);
            int qc = Level(c * sign);
            return (index << 30) | (qa << 20) | (qb << 10) | qc;
        }

        /// <summary>The rotation <see cref="PackRotation"/> packed, as unit-quaternion components (always unit, whatever the int).</summary>
        public static void UnpackRotation(int packed, out float x, out float y, out float z, out float w)
        {
            int index = (packed >> 30) & 3;
            float a = FromLevel((packed >> 20) & RotationLevels);
            float b = FromLevel((packed >> 10) & RotationLevels);
            float c = FromLevel(packed & RotationLevels);
            float rest = 1f - a * a - b * b - c * c;
            float largest = rest > 0f ? Mathf.Sqrt(rest) : 0f;
            if (index == 0) { x = largest; y = a; z = b; w = c; }
            else if (index == 1) { x = a; y = largest; z = b; w = c; }
            else if (index == 2) { x = a; y = b; z = largest; w = c; }
            else { x = a; y = b; z = c; w = largest; }
            // A packed value that is not one of ours (all zero, a garbled message) can give three small
            // components whose squares add up to more than 1: the result would not be a rotation, and a
            // transform given a non-unit quaternion is scaled and sheared. Always return a unit one.
            float length = Mathf.Sqrt(x * x + y * y + z * z + w * w);
            if (length < 1e-6f)
            {
                x = 0f; y = 0f; z = 0f; w = 1f;
            }
            else if (length < 0.999f || length > 1.001f)
            {
                x = x / length; y = y / length; z = z / length; w = w / length;
            }
        }

        private static int Level(float component)
        {
            float unit = component / RotationRange * 0.5f + 0.5f;
            if (unit < 0f) unit = 0f;
            if (unit > 1f) unit = 1f;
            return Mathf.RoundToInt(unit * RotationLevels);
        }

        private static float FromLevel(int level)
        {
            return ((float)level / RotationLevels * 2f - 1f) * RotationRange;
        }

        // ---------------------------------------------------------------- clock

        /// <summary>Milliseconds from one server stamp to a later one; right across the int wrap.</summary>
        public static int ElapsedMs(int fromStampMs, int toStampMs)
        {
            return toStampMs - fromStampMs;
        }

        /// <summary>The same in seconds.</summary>
        public static float ElapsedSeconds(int fromStampMs, int toStampMs)
        {
            return ElapsedMs(fromStampMs, toStampMs) * 0.001f;
        }
    }
}
