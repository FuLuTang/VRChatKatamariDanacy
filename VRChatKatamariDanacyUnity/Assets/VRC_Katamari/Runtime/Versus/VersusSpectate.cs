using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRCKatamari.Diagnostics;
using VRCKatamari.Hub;

namespace VRCKatamari.Versus
{
    /// <summary>
    /// The local spectator (VERSUS_MODE B6, section 4; panel-design 1204-3 / 1204-4). Opening it loads the versus
    /// island on this client only and points one low-rate camera at the arena; the camera's picture is shown on
    /// the north blackboard. Nothing here is synced: the state is this client's own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Open: <see cref="LevelSwitchHost.SetForcedLevel"/> holds the decided map's island on while the player stays
    /// in the hub, the local copy of its field is put back to the start of a round and the props others took are
    /// hidden again (<see cref="VersusLedgerClient.PrepareSpectatorField"/>), and the remote balls start to be
    /// drawn (<see cref="VersusBallSync"/> asks <see cref="IsOpen"/>). Close, or watching becoming impossible (the
    /// match ends, the player joins the roster or starts a single-player level): <c>ClearForcedLevel</c>, camera
    /// off, picture off.
    /// </para>
    /// <para>
    /// One camera with two views. Bird's-eye: orthographic, straight down, framed around the balls
    /// (<see cref="VersusSpectateMath.BirdFrame"/>) and smoothed; the player markers are UI images on the north
    /// board placed from the same frame, so no marker is a 3D object. Follow: perspective, behind and above the
    /// followed ball with <see cref="DebugCameraMath"/>'s radius-scaled framing, heading from the ball's velocity.
    /// The camera is kept disabled and rendered by hand at <c>renderFps</c> (<c>Camera.Render</c> into the board's
    /// RenderTexture); at 60 or more it is left enabled and renders every frame.
    /// </para>
    /// <para>
    /// The camera, its RenderTexture and the picture are authored in the scene by the assembler: at run time this
    /// only moves the camera, sets its projection and calls Render (all exposed to Udon: the SDK's own MiniMap
    /// example calls <c>Camera.Render</c> and sets <c>targetTexture</c>).
    /// </para>
    /// </remarks>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class VersusSpectate : UdonSharpBehaviour
    {
        [Header("Wiring (written by the assembler)")]
        [SerializeField] private VersusMatch match;
        [SerializeField] private VersusLocalFlow flow;
        [SerializeField] private LevelSwitchHost levelSwitch;
        [SerializeField] private VersusLedgerClient ledgerClient;
        [Tooltip("The eight ball objects by roster cell.")]
        [SerializeField] private VersusBallSync[] balls;
        [Tooltip("The one spectator camera: disabled, its Target Texture is the board's RenderTexture.")]
        [SerializeField] private Camera viewCamera;
        [Tooltip("Playable area of each map row's island (centre, half extents), world metres.")]
        [SerializeField] private Vector3[] mapArenaCentres;
        [SerializeField] private Vector3[] mapArenaHalves;

        [Header("Picture and markers (north board)")]
        [SerializeField] private GameObject markerGroup;
        [SerializeField] private RectTransform[] markerRects;
        [SerializeField] private GameObject[] markerObjects;
        [Tooltip("The picture's size in canvas millimetres; its ratio is the RenderTexture's.")]
        [SerializeField] private float viewWidthMm = 2600f;
        [SerializeField] private float viewHeightMm = 1857f;
        [SerializeField] private float markerMinMm = 110f;
        [SerializeField] private float markerMaxMm = 420f;

        [Header("Rendering")]
        [Tooltip("Camera renders per second (1..60). 60 or more leaves the camera enabled and renders every frame.")]
        [SerializeField] private float renderFps = 20f;

        [Header("Bird's-eye")]
        [Tooltip("True: always frame the whole arena. False: frame around the balls.")]
        [SerializeField] private bool birdFitArena = false;
        [SerializeField] private float birdMarginM = 6f;
        [SerializeField] private float birdMinHalfM = 14f;
        [SerializeField] private float birdClearanceM = 15f;
        [SerializeField] private float birdHalfLifeSeconds = 0.35f;

        [Header("Follow")]
        [SerializeField] private float followBackRadii = 2.6f;
        [SerializeField] private float followUpRadii = 1.4f;
        [SerializeField] private float followAimLiftRadii = 0.4f;
        [SerializeField] private float followFieldOfView = 60f;
        [SerializeField] private float followMinSpeedMps = 0.5f;
        [SerializeField] private float followHeadingHalfLifeSeconds = 0.5f;
        [SerializeField] private float followPoseHalfLifeSeconds = 0.15f;

        [Header("Log")]
        [SerializeField] private float logIntervalSeconds = 5f;

        // ---- the local state ----
        private bool open;
        private int view = VersusSpectateMath.ViewBird;
        private int followCell = -1;
        private int forcedLevel = -1;
        private bool fieldPending;
        private float fieldDeadline;

        // ---- camera schedule and smoothing ----
        private float lastRender = -1f;
        private bool birdInit;
        private float frameCx;
        private float frameCz;
        private float frameHalf = 20f;
        private bool followInit;
        private float followX;
        private float followY;
        private float followZ;
        private float followRadius = 0.5f;
        private float followHeading;
        private float[] xs = new float[8];
        private float[] zs = new float[8];
        private int[] rosterCopy = new int[8];
        private Vector3 arenaCentre;
        private Vector3 arenaHalf;

        // ---- statistics for the [versus-spectate] line ----
        private float windowStart;
        private int windowRenders;
        private float windowRenderSeconds;
        private float windowFrameSeconds;
        private int windowFrames;
        private float idleWindowStart;
        private float idleFrameSeconds;
        private int idleFrames;
        private float idleFrameMs = -1f;
        private int totalRenders;
        private int shownBalls;

        private void Update()
        {
            float dtFrame = Time.unscaledDeltaTime;
            if (!open)
            {
                TrackIdleFrame(dtFrame);
                return;
            }
            if (match == null || flow == null || levelSwitch == null) return;
            windowFrameSeconds = windowFrameSeconds + dtFrame;
            windowFrames = windowFrames + 1;

            int reason = ComputeReason();
            if (VersusSpectateMath.ShouldClose(open, reason))
            {
                Debug.Log("[versus-spectate] closing: " + ReasonName(reason));
                CloseView();
                return;
            }

            if (fieldPending) RetryFieldPrepare();

            bool automatic = renderFps >= VersusSpectateMath.MaxRenderFps;
            float now = Time.time;
            float interval = VersusSpectateMath.RenderInterval(renderFps);
            if (!automatic && !VersusSpectateMath.RenderDue(now, lastRender, interval)) return;
            float dt = lastRender < 0f ? interval : now - lastRender;
            if (dt > 0.5f) dt = 0.5f;
            lastRender = now;

            bool placed;
            if (view == VersusSpectateMath.ViewFollow) placed = PlaceFollow(dt);
            else placed = PlaceBird(dt);
            if (!placed) return;

            if (!automatic && viewCamera != null)
            {
                double begin = Time.realtimeSinceStartupAsDouble;
                viewCamera.Render();
                windowRenderSeconds = windowRenderSeconds + (float)(Time.realtimeSinceStartupAsDouble - begin);
            }
            windowRenders = windowRenders + 1;
            totalRenders = totalRenders + 1;
            if (now - windowStart >= logIntervalSeconds) LogWindow(now);
        }

        // ------------------------------------------------------------------ the controls (board buttons)

        /// <summary>The open / stop button.</summary>
        public void ToggleOpen()
        {
            if (open) CloseView();
            else OpenView();
        }

        /// <summary>The bird's-eye button: chooses the view, and opens watching when it is closed.</summary>
        public void ChooseBird()
        {
            if (!open && !OpenView()) return;
            view = VersusSpectateMath.ViewBird;
            birdInit = false;
            Debug.Log("[versus-spectate] view=bird");
        }

        /// <summary>The follow button: follows the chosen player, or the first one in the roster.</summary>
        public void ChooseFollow()
        {
            ChooseFollowCell(followCell);
        }

        /// <summary>A follow-who button: follows the player of roster cell <paramref name="cell"/>.</summary>
        public void ChooseFollowCell(int cell)
        {
            if (match == null) return;
            FillRoster();
            int resolved = VersusSpectateMath.ResolveFollow(cell, rosterCopy);
            if (resolved < 0)
            {
                Debug.Log("[versus-spectate] cannot follow: nobody is on the roster");
                return;
            }
            if (!open && !OpenView()) return;
            followCell = resolved;
            view = VersusSpectateMath.ViewFollow;
            followInit = false;
            Debug.Log("[versus-spectate] view=follow cell=" + followCell);
        }

        // ------------------------------------------------------------------ open and close

        /// <summary>Starts watching (false and a log line when it is not possible).</summary>
        public bool OpenView()
        {
            if (open) return true;
            if (match == null || flow == null || levelSwitch == null) return false;
            int reason = ComputeReason();
            if (reason != VersusSpectateMath.ReasonOk)
            {
                Debug.Log("[versus-spectate] cannot open: " + ReasonName(reason));
                return false;
            }
            forcedLevel = match.GetHubLevelIndex();
            levelSwitch.SetForcedLevel(forcedLevel);
            open = true;
            birdInit = false;
            followInit = false;
            lastRender = -1f;
            windowStart = Time.time;
            windowRenders = 0;
            windowRenderSeconds = 0f;
            windowFrameSeconds = 0f;
            windowFrames = 0;
            fieldPending = true;
            fieldDeadline = Time.time + 3f;
            RetryFieldPrepare();
            if (viewCamera != null) viewCamera.enabled = renderFps >= VersusSpectateMath.MaxRenderFps;
            SetMarkerGroup(false);
            Debug.Log("[versus-spectate] opened: level=" + forcedLevel + " islandsOn=" + levelSwitch.GetActiveIslandCount()
                + " fps=" + renderFps + " idleFrameMs=" + idleFrameMs.ToString("F2"));
            return true;
        }

        /// <summary>Stops watching: the island goes back to the position rule, the camera and the picture go off.</summary>
        public void CloseView()
        {
            if (!open) return;
            open = false;
            fieldPending = false;
            if (viewCamera != null) viewCamera.enabled = false;
            SetMarkerGroup(false);
            if (levelSwitch != null && levelSwitch.GetForcedLevel() == forcedLevel) levelSwitch.ClearForcedLevel();
            Debug.Log("[versus-spectate] closed: renders=" + totalRenders + " islandsOn="
                + (levelSwitch != null ? levelSwitch.GetActiveIslandCount() : -1));
            forcedLevel = -1;
            totalRenders = 0;
            idleWindowStart = Time.time;
            idleFrameSeconds = 0f;
            idleFrames = 0;
        }

        // The field of the map is put back and the taken props are hidden again; waits for the island to be on.
        private void RetryFieldPrepare()
        {
            if (ledgerClient != null && ledgerClient.PrepareSpectatorField())
            {
                fieldPending = false;
                return;
            }
            if (Time.time > fieldDeadline)
            {
                fieldPending = false;
                Debug.LogWarning("[versus-spectate] the map's field could not be prepared; props the last round took may show");
            }
        }

        // ------------------------------------------------------------------ availability (read by the boards)

        /// <summary>Why the local player cannot watch now (<see cref="VersusSpectateMath.ReasonOk"/> when they can).</summary>
        public int ComputeReason()
        {
            if (match == null || levelSwitch == null || flow == null) return VersusSpectateMath.ReasonNoMatch;
            VRCPlayerApi me = Networking.LocalPlayer;
            bool onRoster = Utilities.IsValid(me) && match.IsInRoster(me.playerId);
            bool inSolo = !flow.IsInRound() && (levelSwitch.GetActiveLevel() >= 0 || levelSwitch.GetPresenceLevel() >= 0);
            return VersusSpectateMath.Availability(match.GetPhase(), onRoster, inSolo, match.GetHubLevelIndex());
        }

        /// <summary>True while the local view is open.</summary>
        public bool IsOpen() { return open; }

        /// <summary>The view while open: <see cref="VersusSpectateMath.ViewBird"/> or <see cref="VersusSpectateMath.ViewFollow"/>.</summary>
        public int GetView() { return view; }

        /// <summary>The followed roster cell (-1 until one is chosen).</summary>
        public int GetFollowCell() { return followCell; }

        /// <summary>Camera renders this window per second (the number the log reports), 0 before the first one.</summary>
        public float GetRenderRate()
        {
            return VersusSpectateMath.Rate(windowRenders, Time.time - windowStart);
        }

        // ------------------------------------------------------------------ the bird's-eye view

        private bool PlaceBird(float dt)
        {
            if (viewCamera == null) return false;
            int n = 0;
            float maxRadius = 0f;
            for (int i = 0; i < balls.Length && i < 8; i++)
            {
                VersusBallSync ball = balls[i];
                if (ball == null || !ball.IsShowing()) continue;
                Vector3 at = ball.GetDrawnPosition();
                xs[n] = at.x;
                zs[n] = at.z;
                n = n + 1;
                float radius = ball.GetDrawnRadius();
                if (radius > maxRadius) maxRadius = radius;
            }
            shownBalls = n;

            ReadArena();
            Vector3 centre = arenaCentre;
            Vector3 half3 = arenaHalf;
            float aspect = viewWidthMm / viewHeightMm;
            float targetX;
            float targetZ;
            float targetHalf;
            VersusSpectateMath.BirdFrame(xs, zs, n, birdFitArena, centre.x, centre.z, half3.x, half3.z, aspect,
                birdMarginM + maxRadius, birdMinHalfM, out targetX, out targetZ, out targetHalf);
            if (!birdInit)
            {
                birdInit = true;
                frameCx = targetX;
                frameCz = targetZ;
                frameHalf = targetHalf;
            }
            else
            {
                frameCx = VersusSpectateMath.Damp(frameCx, targetX, dt, birdHalfLifeSeconds);
                frameCz = VersusSpectateMath.Damp(frameCz, targetZ, dt, birdHalfLifeSeconds);
                frameHalf = VersusSpectateMath.Damp(frameHalf, targetHalf, dt, birdHalfLifeSeconds);
            }

            float cameraY = VersusSpectateMath.BirdCameraY(centre.y, half3.y, birdClearanceM);
            viewCamera.orthographic = true;
            viewCamera.orthographicSize = frameHalf;
            viewCamera.nearClipPlane = 0.5f;
            viewCamera.farClipPlane = VersusSpectateMath.BirdFar(cameraY, centre.y, half3.y);
            viewCamera.transform.SetPositionAndRotation(new Vector3(frameCx, cameraY, frameCz), Quaternion.Euler(90f, 0f, 0f));

            SetMarkerGroup(true);
            PlaceMarkers(aspect);
            return true;
        }

        private void PlaceMarkers(float aspect)
        {
            for (int i = 0; i < 8 && i < balls.Length && i < markerRects.Length; i++)
            {
                VersusBallSync ball = balls[i];
                bool shown = ball != null && ball.IsShowing();
                if (markerObjects[i].activeSelf != shown) markerObjects[i].SetActive(shown);
                if (!shown) continue;
                Vector3 at = ball.GetDrawnPosition();
                float mmX;
                float mmY;
                bool inside;
                VersusSpectateMath.BirdMarker(at.x, at.z, frameCx, frameCz, frameHalf, aspect, viewWidthMm, viewHeightMm,
                    out mmX, out mmY, out inside);
                float size = VersusSpectateMath.MarkerSizeMm(ball.GetDrawnRadius(), frameHalf, viewHeightMm, markerMinMm, markerMaxMm);
                markerRects[i].anchoredPosition = new Vector2(mmX, -mmY);
                markerRects[i].sizeDelta = new Vector2(size, size);
            }
        }

        // The map's playable area; a map without one is framed as a 200 m square at the origin.
        private void ReadArena()
        {
            arenaCentre = Vector3.zero;
            arenaHalf = new Vector3(100f, 20f, 100f);
            int map = match.GetMapIndex();
            if (mapArenaCentres == null || mapArenaHalves == null) return;
            if (map < 0 || map >= mapArenaCentres.Length || map >= mapArenaHalves.Length) return;
            arenaCentre = mapArenaCentres[map];
            arenaHalf = mapArenaHalves[map];
        }

        // ------------------------------------------------------------------ the follow view

        private bool PlaceFollow(float dt)
        {
            if (viewCamera == null) return false;
            FillRoster();
            int cell = VersusSpectateMath.ResolveFollow(followCell, rosterCopy);
            if (cell < 0 || cell >= balls.Length || balls[cell] == null) return false;
            followCell = cell;
            VersusBallSync ball = balls[cell];
            Vector3 at;
            float radius;
            Vector3 velocity = Vector3.zero;
            if (ball.IsShowing())
            {
                at = ball.GetDrawnPosition();
                radius = ball.GetDrawnRadius();
                velocity = ball.GetNewestVelocity();
            }
            else
            {
                // Hidden for now (waiting to respawn, or silent): the picture keeps its last frame.
                shownBalls = 0;
                return false;
            }
            shownBalls = 1;

            float heading = VersusSpectateMath.HeadingDegrees(velocity.x, velocity.z, followHeading, followMinSpeedMps);
            if (!followInit)
            {
                followInit = true;
                followX = at.x;
                followY = at.y;
                followZ = at.z;
                followRadius = radius;
                followHeading = heading;
            }
            else
            {
                followX = VersusSpectateMath.Damp(followX, at.x, dt, followPoseHalfLifeSeconds);
                followY = VersusSpectateMath.Damp(followY, at.y, dt, followPoseHalfLifeSeconds);
                followZ = VersusSpectateMath.Damp(followZ, at.z, dt, followPoseHalfLifeSeconds);
                followRadius = VersusSpectateMath.Damp(followRadius, radius, dt, followPoseHalfLifeSeconds);
                followHeading = VersusSpectateMath.DampAngle(followHeading, heading, dt, followHeadingHalfLifeSeconds);
            }

            float yaw = followHeading * Mathf.Deg2Rad;
            Vector3 forward = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
            Vector3 position;
            Quaternion rotation;
            float distance;
            if (!DebugCameraMath.TryComputePose(new Vector3(followX, followY, followZ), forward, followRadius,
                followBackRadii, followUpRadii, followAimLiftRadii, out position, out rotation, out distance))
            {
                return false;
            }
            float nearM;
            float farM;
            viewCamera.orthographic = false;
            viewCamera.fieldOfView = followFieldOfView;
            if (DebugCameraMath.TryClipPlanes(distance, followRadius, out nearM, out farM))
            {
                viewCamera.nearClipPlane = nearM;
                viewCamera.farClipPlane = farM;
            }
            viewCamera.transform.SetPositionAndRotation(position, rotation);
            SetMarkerGroup(false);
            return true;
        }

        // ------------------------------------------------------------------ helpers

        private void FillRoster()
        {
            for (int i = 0; i < rosterCopy.Length; i++) rosterCopy[i] = match.GetRosterId(i);
        }

        private void SetMarkerGroup(bool on)
        {
            if (markerGroup != null && markerGroup.activeSelf != on) markerGroup.SetActive(on);
        }

        private string ReasonName(int reason)
        {
            if (reason == VersusSpectateMath.ReasonNoMatch) return "no match is being played";
            if (reason == VersusSpectateMath.ReasonOnRoster) return "the local player is on the roster";
            if (reason == VersusSpectateMath.ReasonSoloLevel) return "a single-player level is running";
            if (reason == VersusSpectateMath.ReasonNoMap) return "the decided map has no island";
            return "ok";
        }

        // Frame time while not watching: the baseline the log compares against, refreshed every window.
        private void TrackIdleFrame(float dtFrame)
        {
            idleFrameSeconds = idleFrameSeconds + dtFrame;
            idleFrames = idleFrames + 1;
            if (Time.time - idleWindowStart < logIntervalSeconds) return;
            if (idleFrames > 0) idleFrameMs = 1000f * idleFrameSeconds / idleFrames;
            idleWindowStart = Time.time;
            idleFrameSeconds = 0f;
            idleFrames = 0;
        }

        // One line per window: the camera's real frame rate, what a Render call costs the CPU, and the client's frame
        // time against the one before opening (GPU time of the extra render shows in the frame time, not in the call).
        private void LogWindow(float now)
        {
            float seconds = now - windowStart;
            float cameraFps = VersusSpectateMath.Rate(windowRenders, seconds);
            float callMs = windowRenders > 0 ? 1000f * windowRenderSeconds / windowRenders : 0f;
            float frameMs = windowFrames > 0 ? 1000f * windowFrameSeconds / windowFrames : 0f;
            Debug.Log("[versus-spectate] view=" + (view == VersusSpectateMath.ViewFollow ? "follow" : "bird")
                + " follow=" + followCell + " balls=" + shownBalls + " renders=" + windowRenders + " in "
                + seconds.ToString("F1") + " s cameraFps=" + cameraFps.ToString("F1") + " target=" + renderFps
                + " renderCallMs=" + callMs.ToString("F2") + " frameMs=" + frameMs.ToString("F2")
                + " idleFrameMs=" + idleFrameMs.ToString("F2") + " islandsOn=" + levelSwitch.GetActiveIslandCount()
                + " cameraEnabled=" + (viewCamera != null && viewCamera.enabled));
            windowStart = now;
            windowRenders = 0;
            windowRenderSeconds = 0f;
            windowFrameSeconds = 0f;
            windowFrames = 0;
        }
    }
}
