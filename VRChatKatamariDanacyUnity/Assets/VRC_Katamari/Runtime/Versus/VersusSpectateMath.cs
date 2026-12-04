using UnityEngine;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The spectator's pure rules (VERSUS_MODE B6, section 4): when watching is possible and why not, which
    /// follow target is valid, how the bird's-eye frame is fitted around the balls, how the camera pose is
    /// smoothed, where a player marker lands on the picture, and the render schedule of the low-rate camera.
    /// No scene object, no state; <see cref="VersusSpectate"/> feeds it and applies the results.
    /// </summary>
    /// <remarks>
    /// Spectating is local to one client and nothing here is synced: the state is "open / closed", the view
    /// (bird or follow) and the followed roster cell. The bird view is an orthographic camera looking straight
    /// down with screen-up = world +Z, so a ground position maps to the picture without any projection call
    /// (<see cref="BirdMarker"/>), which is what lets the markers be plain UI images on the board.
    /// </remarks>
    public static class VersusSpectateMath
    {
        // ---- the two views ----
        public const int ViewBird = 0;
        public const int ViewFollow = 1;

        // ---- why watching is not possible (0 = possible) ----
        public const int ReasonOk = 0;
        /// <summary>No match is being played (any phase but Playing).</summary>
        public const int ReasonNoMatch = 1;
        /// <summary>The local player is on the roster: they play, they do not watch.</summary>
        public const int ReasonOnRoster = 2;
        /// <summary>A single-player level is running or the player stands in a level island.</summary>
        public const int ReasonSoloLevel = 3;
        /// <summary>The decided map has no island (nothing to load).</summary>
        public const int ReasonNoMap = 4;

        // ---- how a follow button is drawn ----
        public const int FollowHidden = 0;
        public const int FollowEnabled = 1;
        /// <summary>The player left the locked roster: the cell is listed but cannot be followed.</summary>
        public const int FollowLeft = 2;

        /// <summary>The slowest the render clock may be set, frames per second.</summary>
        public const float MinRenderFps = 1f;
        /// <summary>The fastest, frames per second.</summary>
        public const float MaxRenderFps = 60f;

        /// <summary>Why the local player cannot watch now; <see cref="ReasonOk"/> when they can.</summary>
        public static int Availability(int phase, bool onRoster, bool inSoloLevel, int levelIndex)
        {
            if (phase != VersusMatchMath.PhasePlaying) return ReasonNoMatch;
            if (onRoster) return ReasonOnRoster;
            if (inSoloLevel) return ReasonSoloLevel;
            if (levelIndex < 0) return ReasonNoMap;
            return ReasonOk;
        }

        /// <summary>An open view has to close as soon as watching stops being possible.</summary>
        public static bool ShouldClose(bool isOpen, int reason)
        {
            return isOpen && reason != ReasonOk;
        }

        /// <summary>
        /// The three controls (open or close, bird, follow) and the follow buttons can be pressed: while the
        /// view is open (closing is always possible) or while watching could be opened.
        /// </summary>
        public static bool ControlEnabled(bool isOpen, int reason)
        {
            return isOpen || reason == ReasonOk;
        }

        /// <summary>A view index that is not one of the two falls back to the bird's-eye view.</summary>
        public static int NormalizeView(int view)
        {
            return view == ViewFollow ? ViewFollow : ViewBird;
        }

        /// <summary>How the follow button of a roster cell is drawn, from the roster id of that cell.</summary>
        public static int FollowState(int rosterId)
        {
            if (rosterId > 0) return FollowEnabled;
            if (rosterId < 0) return FollowLeft;
            return FollowHidden;
        }

        /// <summary>
        /// The cell to follow: the requested one when a player is in it, else the first cell with a player,
        /// else -1 (nobody to follow).
        /// </summary>
        public static int ResolveFollow(int requested, int[] rosterIds)
        {
            if (rosterIds == null) return -1;
            if (requested >= 0 && requested < rosterIds.Length && rosterIds[requested] > 0) return requested;
            for (int i = 0; i < rosterIds.Length; i++)
            {
                if (rosterIds[i] > 0) return i;
            }
            return -1;
        }

        // ------------------------------------------------------------------ the render schedule

        /// <summary>Seconds between two renders of the low-rate camera (the rate is clamped to 1..60 per second).</summary>
        public static float RenderInterval(float fps)
        {
            if (!(fps >= MinRenderFps)) fps = MinRenderFps; // also catches NaN
            if (fps > MaxRenderFps) fps = MaxRenderFps;
            return 1f / fps;
        }

        /// <summary>The camera is due for a render: first render, or the interval has passed since the last one.</summary>
        public static bool RenderDue(float now, float lastRender, float intervalSeconds)
        {
            if (lastRender < 0f) return true;
            return now - lastRender >= intervalSeconds - 0.0005f;
        }

        /// <summary>A rate (events per second) over a window; 0 for an empty window.</summary>
        public static float Rate(int count, float seconds)
        {
            if (seconds <= 0.0001f || count <= 0) return 0f;
            return count / seconds;
        }

        // ------------------------------------------------------------------ the bird's-eye frame

        /// <summary>
        /// Fits the view window (centre on the ground plane and half height, the orthographic size) around a set of
        /// ball positions: their bounding box grown by <paramref name="marginM"/>, at least <paramref name="minHalfM"/>
        /// tall and no bigger than the whole arena, shifted so it stays inside the arena when it can. With no ball
        /// (or <paramref name="fitArena"/>) the frame is the whole arena. <paramref name="aspect"/> is width / height
        /// of the picture.
        /// </summary>
        public static void BirdFrame(float[] xs, float[] zs, int count, bool fitArena,
            float arenaCx, float arenaCz, float arenaHx, float arenaHz, float aspect, float marginM, float minHalfM,
            out float centreX, out float centreZ, out float half)
        {
            if (aspect < 0.1f) aspect = 0.1f;
            if (arenaHx < 0.5f) arenaHx = 0.5f;
            if (arenaHz < 0.5f) arenaHz = 0.5f;
            float fitHalf = Mathf.Max(arenaHz, arenaHx / aspect);
            if (fitArena || count <= 0 || xs == null || zs == null)
            {
                centreX = arenaCx;
                centreZ = arenaCz;
                half = fitHalf;
                return;
            }

            float minX = xs[0];
            float maxX = xs[0];
            float minZ = zs[0];
            float maxZ = zs[0];
            for (int i = 1; i < count; i++)
            {
                if (xs[i] < minX) minX = xs[i];
                if (xs[i] > maxX) maxX = xs[i];
                if (zs[i] < minZ) minZ = zs[i];
                if (zs[i] > maxZ) maxZ = zs[i];
            }
            if (marginM < 0f) marginM = 0f;
            float needZ = 0.5f * (maxZ - minZ) + marginM;
            float needX = (0.5f * (maxX - minX) + marginM) / aspect;
            float wanted = Mathf.Max(needZ, needX);
            if (minHalfM < 0.1f) minHalfM = 0.1f;
            if (wanted < minHalfM) wanted = minHalfM;
            if (wanted > fitHalf) wanted = fitHalf;
            half = wanted;
            centreX = ClampCentre(0.5f * (minX + maxX), arenaCx, arenaHx, half * aspect);
            centreZ = ClampCentre(0.5f * (minZ + maxZ), arenaCz, arenaHz, half);
        }

        // Keeps a window of half size `window` inside [c - h, c + h]; centred on the arena when the window is wider.
        private static float ClampCentre(float wanted, float arenaCentre, float arenaHalf, float window)
        {
            float room = arenaHalf - window;
            if (room <= 0f) return arenaCentre;
            return Mathf.Clamp(wanted, arenaCentre - room, arenaCentre + room);
        }

        /// <summary>Height of the bird camera: above the arena's top by the clearance.</summary>
        public static float BirdCameraY(float arenaCentreY, float arenaHalfY, float clearanceM)
        {
            return arenaCentreY + arenaHalfY + Mathf.Max(clearanceM, 1f);
        }

        /// <summary>Far plane of the bird camera: down past the arena's floor.</summary>
        public static float BirdFar(float cameraY, float arenaCentreY, float arenaHalfY)
        {
            float floor = arenaCentreY - arenaHalfY;
            return Mathf.Max(cameraY - floor + 20f, 30f);
        }

        /// <summary>
        /// Where a ground position lands on the picture, in picture millimetres from its top-left corner
        /// (y down). The position is clamped to the picture's edge, and <paramref name="inside"/> says whether it
        /// really was inside.
        /// </summary>
        public static void BirdMarker(float x, float z, float centreX, float centreZ, float half, float aspect,
            float widthMm, float heightMm, out float mmX, out float mmY, out bool inside)
        {
            if (half < 0.01f) half = 0.01f;
            if (aspect < 0.1f) aspect = 0.1f;
            float nx = (x - centreX) / (half * aspect);
            float ny = (z - centreZ) / half;
            inside = nx >= -1f && nx <= 1f && ny >= -1f && ny <= 1f;
            nx = Mathf.Clamp(nx, -1f, 1f);
            ny = Mathf.Clamp(ny, -1f, 1f);
            mmX = (nx + 1f) * 0.5f * widthMm;
            mmY = (1f - ny) * 0.5f * heightMm;
        }

        /// <summary>
        /// The marker's diameter on the picture: the ball's real size at the picture's scale, but never smaller
        /// than <paramref name="minMm"/> (a small ball seen from above would vanish) nor bigger than
        /// <paramref name="maxMm"/>.
        /// </summary>
        public static float MarkerSizeMm(float ballRadiusM, float half, float heightMm, float minMm, float maxMm)
        {
            if (half < 0.01f) half = 0.01f;
            float real = (ballRadiusM * 2f) / (half * 2f) * heightMm;
            if (real < minMm) real = minMm;
            if (real > maxMm) real = maxMm;
            return real;
        }

        // ------------------------------------------------------------------ smoothing

        /// <summary>
        /// Moves <paramref name="current"/> toward <paramref name="target"/> so that half of the remaining distance
        /// is covered every <paramref name="halfLifeSeconds"/>, whatever the step length. A half life of 0 or less
        /// snaps.
        /// </summary>
        public static float Damp(float current, float target, float dt, float halfLifeSeconds)
        {
            if (halfLifeSeconds <= 0f || dt <= 0f) return halfLifeSeconds <= 0f ? target : current;
            float keep = Mathf.Pow(0.5f, dt / halfLifeSeconds);
            return target + (current - target) * keep;
        }

        /// <summary>The same for an angle in degrees, along the short way round.</summary>
        public static float DampAngle(float currentDegrees, float targetDegrees, float dt, float halfLifeSeconds)
        {
            float delta = Mathf.DeltaAngle(currentDegrees, targetDegrees);
            return currentDegrees + (Damp(0f, delta, dt, halfLifeSeconds));
        }

        /// <summary>
        /// The heading to look along: the direction of the horizontal velocity, or the previous heading when the
        /// ball is (nearly) standing still.
        /// </summary>
        public static float HeadingDegrees(float velocityX, float velocityZ, float previousDegrees, float minSpeedMps)
        {
            float speedSquared = velocityX * velocityX + velocityZ * velocityZ;
            if (speedSquared < minSpeedMps * minSpeedMps) return previousDegrees;
            return Mathf.Atan2(velocityX, velocityZ) * Mathf.Rad2Deg;
        }
    }
}
