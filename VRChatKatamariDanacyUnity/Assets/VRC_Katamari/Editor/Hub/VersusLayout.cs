using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using VRCKatamari.Editor.LevelBuild;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The versus part of <c>Tools/hubart/hub_layout.json</c>: the block <c>versus</c> (which wall boards
    /// carry the signup/vote board and the blackboard, the eight slot colours, the selectable maps with
    /// their names and recommended maximums, the standing points of the way back) read together with
    /// <c>boards[]</c> (each board's pose and size). A board's pose is read from the board list, not
    /// copied, so a display and the wood or slate board of the room model cannot disagree. The hall block
    /// is not read or touched here.
    /// </summary>
    /// <remarks>
    /// Hub-local Unity metres, origin <c>HubCenter</c>, like <see cref="HubRoomLayout"/>.
    /// </remarks>
    internal sealed class VersusLayout
    {
        public sealed class MapSpec
        {
            public string LevelId;
            public string Name;
            public int RecommendedMax;
        }

        /// <summary>
        /// The ball sync parameters of <c>versus.ballSync</c> (VERSUS_MODE B3). Defaults are the
        /// <see cref="VRCKatamari.Versus.VersusBallSyncMath"/> constants; the block is optional.
        /// </summary>
        public sealed class BallSyncSpec
        {
            public float MinIntervalSeconds = VRCKatamari.Versus.VersusBallSyncMath.DefaultMinIntervalSeconds;
            public float HeartbeatSeconds = VRCKatamari.Versus.VersusBallSyncMath.DefaultHeartbeatSeconds;
            public float PositionToleranceM = VRCKatamari.Versus.VersusBallSyncMath.DefaultPositionToleranceM;
            public float VelocityToleranceMps = VRCKatamari.Versus.VersusBallSyncMath.DefaultVelocityToleranceMps;
            public float InterpolationDelaySeconds = 0.15f;
            public float MaxExtrapolateSeconds = 0.3f;
            public float SnapDistanceM = 8f;
            public float StaleSeconds = VRCKatamari.Versus.VersusBallPoolMath.DefaultStaleSeconds;
            public float PropsSendSeconds = 1f;
            public float LogIntervalSeconds = 5f;
            public bool BounceEnabled = true;
            public float BounceRestitution = VRCKatamari.Versus.VersusBounceMath.DefaultRestitution;
            public float BounceSeparationGain = VRCKatamari.Versus.VersusBounceMath.DefaultSeparationGain;
            public float BounceMaxDeltaMps = VRCKatamari.Versus.VersusBounceMath.DefaultMaxDeltaMps;
            public Color ProxyColor = new Color(0.79f, 0.71f, 0.55f, 1f);
        }

        /// <summary>
        /// The shared ledger and bank zone parameters of <c>versus.ledger</c> (VERSUS_MODE B4). The block is optional;
        /// the rules themselves (zone period, hop interval, per-hop shrink, points) are
        /// <see cref="VRCKatamari.Versus.VersusBankMath"/> constants and are not tuning.
        /// </summary>
        public sealed class LedgerSpec
        {
            public float AnchorRadiusM = VRCKatamari.Versus.VersusAnchorMath.FlatRadiusM;
            public float AnchorHeightM = 4f;
            public float ClaimBatchSeconds = 0.25f;
            public float ResendSeconds = 1f;
            public float SerializeMinSeconds = 0.2f;
            public float SnapshotSeconds = 5f;
            public int SnapshotEveryCommits = 24;
            public float HopGraceSeconds = 0.5f;
            public float HopToleranceSeconds = 0.1f;
            public float LogIntervalSeconds = 5f;
            public float BeamHeightM = 40f;
            public Color BeamColor = new Color(1f, 0.878f, 0.541f, 1f);
            public float BeamAlpha = 0.28f;
            public float RingWidthM = 0.5f;
        }

        /// <summary>A wall board a display sits on: where its canvas is, how it faces, how large it is in canvas units.</summary>
        public sealed class BoardSpec
        {
            public string Id;
            public HubRoomLayout.Board Board;
            public HubRoomLayout Room;
            public Vector2 CanvasPx;

            // Computed on use: the rotation needs engine natives, which the plain NUnit run cannot call.
            public Vector3 CanvasCentre { get { return Room.CanvasCenter(Board); } }
            public Quaternion Rotation { get { return Board.Rotation; } }
        }

        public HubRoomLayout Room;
        public BoardSpec West;
        public BoardSpec North;
        public float CanvasMetresPerUnit = 0.001f;
        public BallSyncSpec BallSync = new BallSyncSpec();
        public LedgerSpec Ledger = new LedgerSpec();

        /// <summary>The roster slot colours, slot 0-7.</summary>
        public readonly List<Color> SlotColors = new List<Color>();

        public readonly List<MapSpec> Maps = new List<MapSpec>();

        /// <summary>Hub-local standing point per roster cell (index = cell), and their facing.</summary>
        public readonly List<Vector3> ReturnPoints = new List<Vector3>();
        public float ReturnYawDeg;

        public static bool TryLoad(out VersusLayout layout, List<string> errors)
        {
            layout = null;
            string root = LevelPaths.RepoRoot();
            if (string.IsNullOrEmpty(root))
            {
                errors.Add("the repository root was not found, so " + HubRoomLayout.RepoRelativePath
                    + " cannot be read");
                return false;
            }
            string path = Path.Combine(root, HubRoomLayout.RepoRelativePath);
            if (!File.Exists(path))
            {
                errors.Add("no hub layout at " + path);
                return false;
            }
            return TryParse(File.ReadAllText(path), out layout, errors);
        }

        public static bool TryParse(string text, out VersusLayout layout, List<string> errors)
        {
            layout = null;
            // The whole layout must be sound: the boards come from its board list.
            HubRoomLayout room;
            if (!HubRoomLayout.TryParse(text, out room, errors)) return false;

            LevelJsonNode root = LevelJsonParser.ParseText(text);
            int before = errors.Count;
            var l = new VersusLayout();
            l.Room = room;
            l.CanvasMetresPerUnit = room.CanvasMetresPerUnit;

            LevelJsonNode versus = root.Get("versus");
            if (versus == null || !versus.IsObject)
            {
                errors.Add("the hub layout has no 'versus' block");
                return false;
            }

            LevelJsonNode boards = versus.Get("boards");
            l.West = ReadBoard(room, boards, "west", 4000f, 2200f, errors);
            l.North = ReadBoard(room, boards, "north", 3000f, 1600f, errors);
            if (l.West != null && l.North != null && l.West.Id == l.North.Id)
                errors.Add("hub layout versus.boards.west and .north name the same board '" + l.West.Id + "'");

            LevelJsonNode colors = versus.Get("slotColors");
            for (int i = 0; colors != null && i < colors.Count; i++)
            {
                Color c;
                string hex = colors.At(i).StringValue;
                if (!TryParseHex(hex, out c))
                    errors.Add("hub layout versus.slotColors[" + i + "] '" + hex + "' is not a #RRGGBB colour");
                else l.SlotColors.Add(c);
            }
            if (l.SlotColors.Count != VRCKatamari.Versus.VersusMatchMath.MaxPlayers)
                errors.Add("hub layout versus.slotColors lists " + l.SlotColors.Count + " colours; a roster has "
                    + VRCKatamari.Versus.VersusMatchMath.MaxPlayers + " slots");

            LevelJsonNode back = versus.Get("returnPoints");
            float[] xs;
            float[] zs;
            if (back == null || !LevelJsonValues.TryNumbersFlat(back.Get("xs"), out xs)
                || !LevelJsonValues.TryNumbersFlat(back.Get("zs"), out zs) || xs.Length == 0 || zs.Length == 0)
            {
                errors.Add("hub layout versus.returnPoints needs non-empty xs[] and zs[]");
            }
            else if (xs.Length * zs.Length != VRCKatamari.Versus.VersusSpawnMath.SlotCount)
            {
                errors.Add("hub layout versus.returnPoints has " + xs.Length + " x " + zs.Length
                    + " points; a roster has " + VRCKatamari.Versus.VersusSpawnMath.SlotCount + " cells");
            }
            else
            {
                float y = back.GetFloat("yM", 0.1f);
                l.ReturnYawDeg = back.GetFloat("yawDeg", 0f);
                if (!(y >= 0f && y <= 1f)) errors.Add("hub layout versus.returnPoints.yM " + y + " is not in 0-1");
                for (int slot = 0; slot < xs.Length * zs.Length; slot++)
                    l.ReturnPoints.Add(new Vector3(xs[slot % xs.Length], y, zs[slot / xs.Length]));
            }

            LevelJsonNode maps = versus.Get("maps");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; maps != null && i < maps.Count; i++)
            {
                LevelJsonNode m = maps.At(i);
                var spec = new MapSpec
                {
                    LevelId = m.GetString("levelId", ""),
                    Name = m.GetString("name", ""),
                    RecommendedMax = m.GetInt("recommendedMax", 0),
                };
                string where = "hub layout versus.maps[" + i + "] ('" + spec.LevelId + "')";
                if (string.IsNullOrEmpty(spec.LevelId)) errors.Add(where + " has no levelId");
                else if (!seen.Add(spec.LevelId)) errors.Add(where + " repeats a levelId");
                if (string.IsNullOrEmpty(spec.Name)) errors.Add(where + " has no name");
                if (spec.RecommendedMax < 1 || spec.RecommendedMax > VRCKatamari.Versus.VersusMatchMath.MaxPlayers)
                    errors.Add(where + " recommendedMax " + spec.RecommendedMax + " is not in 1-"
                        + VRCKatamari.Versus.VersusMatchMath.MaxPlayers);
                l.Maps.Add(spec);
            }
            if (l.Maps.Count == 0) errors.Add("hub layout versus.maps lists no map");
            if (l.Maps.Count > VRCKatamari.Versus.VersusMatchMath.MaxPlayers)
                errors.Add("hub layout versus.maps lists " + l.Maps.Count + " maps; the board has room for "
                    + VRCKatamari.Versus.VersusMatchMath.MaxPlayers);

            ReadBallSync(versus.Get("ballSync"), l.BallSync, errors);
            ReadLedger(versus.Get("ledger"), l.Ledger, errors);

            layout = l;
            return errors.Count == before;
        }

        // Absent block: the defaults. Present: every number must be sound together.
        private static void ReadBallSync(LevelJsonNode node, BallSyncSpec b, List<string> errors)
        {
            if (node == null || !node.IsObject) return;
            b.MinIntervalSeconds = node.GetFloat("minIntervalSeconds", b.MinIntervalSeconds);
            b.HeartbeatSeconds = node.GetFloat("heartbeatSeconds", b.HeartbeatSeconds);
            b.PositionToleranceM = node.GetFloat("positionToleranceM", b.PositionToleranceM);
            b.VelocityToleranceMps = node.GetFloat("velocityToleranceMps", b.VelocityToleranceMps);
            b.InterpolationDelaySeconds = node.GetFloat("interpolationDelaySeconds", b.InterpolationDelaySeconds);
            b.MaxExtrapolateSeconds = node.GetFloat("maxExtrapolateSeconds", b.MaxExtrapolateSeconds);
            b.SnapDistanceM = node.GetFloat("snapDistanceM", b.SnapDistanceM);
            b.StaleSeconds = node.GetFloat("staleSeconds", b.StaleSeconds);
            b.PropsSendSeconds = node.GetFloat("propsSendSeconds", b.PropsSendSeconds);
            b.LogIntervalSeconds = node.GetFloat("logIntervalSeconds", b.LogIntervalSeconds);
            LevelJsonNode bounce = node.Get("bounce");
            if (bounce != null && bounce.IsObject)
            {
                b.BounceEnabled = bounce.GetBool("enabled", b.BounceEnabled);
                b.BounceRestitution = bounce.GetFloat("restitution", b.BounceRestitution);
                b.BounceSeparationGain = bounce.GetFloat("separationGain", b.BounceSeparationGain);
                b.BounceMaxDeltaMps = bounce.GetFloat("maxDeltaMps", b.BounceMaxDeltaMps);
            }
            string color = node.GetString("proxyColor", "");
            if (color.Length > 0 && !TryParseHex(color, out b.ProxyColor))
                errors.Add("hub layout versus.ballSync.proxyColor '" + color + "' is not a #RRGGBB colour");

            const string at = "hub layout versus.ballSync.";
            if (!(b.MinIntervalSeconds >= 0.02f && b.MinIntervalSeconds <= 1f))
                errors.Add(at + "minIntervalSeconds " + b.MinIntervalSeconds + " is not in 0.02-1");
            if (!(b.HeartbeatSeconds >= b.MinIntervalSeconds && b.HeartbeatSeconds <= 5f))
                errors.Add(at + "heartbeatSeconds " + b.HeartbeatSeconds + " must be between minIntervalSeconds and 5");
            if (!(b.PositionToleranceM > 0f && b.PositionToleranceM <= 5f))
                errors.Add(at + "positionToleranceM " + b.PositionToleranceM + " is not in (0, 5]");
            if (!(b.VelocityToleranceMps > 0f && b.VelocityToleranceMps <= 20f))
                errors.Add(at + "velocityToleranceMps " + b.VelocityToleranceMps + " is not in (0, 20]");
            if (!(b.InterpolationDelaySeconds >= b.MinIntervalSeconds && b.InterpolationDelaySeconds <= 1f))
                errors.Add(at + "interpolationDelaySeconds " + b.InterpolationDelaySeconds
                    + " must be at least minIntervalSeconds (and at most 1)");
            if (!(b.MaxExtrapolateSeconds >= 0f && b.MaxExtrapolateSeconds <= 1f))
                errors.Add(at + "maxExtrapolateSeconds " + b.MaxExtrapolateSeconds + " is not in 0-1");
            if (!(b.SnapDistanceM > 0f)) errors.Add(at + "snapDistanceM must be positive");
            if (!(b.StaleSeconds > b.HeartbeatSeconds)) errors.Add(at + "staleSeconds must exceed heartbeatSeconds");
            if (!(b.PropsSendSeconds >= 0.1f && b.PropsSendSeconds <= 30f))
                errors.Add(at + "propsSendSeconds " + b.PropsSendSeconds + " is not in 0.1-30");
            if (!(b.LogIntervalSeconds >= 1f && b.LogIntervalSeconds <= 600f))
                errors.Add(at + "logIntervalSeconds " + b.LogIntervalSeconds + " is not in 1-600");
            if (!(b.BounceRestitution >= 0f && b.BounceRestitution <= 1f))
                errors.Add(at + "bounce.restitution " + b.BounceRestitution + " is not in 0-1");
            if (!(b.BounceSeparationGain >= 0f && b.BounceSeparationGain <= 50f))
                errors.Add(at + "bounce.separationGain " + b.BounceSeparationGain + " is not in 0-50");
            if (!(b.BounceMaxDeltaMps > 0f && b.BounceMaxDeltaMps <= 100f))
                errors.Add(at + "bounce.maxDeltaMps " + b.BounceMaxDeltaMps + " is not in (0, 100]");
        }

        // Absent block: the defaults. Present: every number must be sound together.
        private static void ReadLedger(LevelJsonNode node, LedgerSpec b, List<string> errors)
        {
            if (node == null || !node.IsObject) return;
            b.AnchorRadiusM = node.GetFloat("anchorRadiusM", b.AnchorRadiusM);
            b.AnchorHeightM = node.GetFloat("anchorHeightM", b.AnchorHeightM);
            b.ClaimBatchSeconds = node.GetFloat("claimBatchSeconds", b.ClaimBatchSeconds);
            b.ResendSeconds = node.GetFloat("resendSeconds", b.ResendSeconds);
            b.SerializeMinSeconds = node.GetFloat("serializeMinSeconds", b.SerializeMinSeconds);
            b.SnapshotSeconds = node.GetFloat("snapshotSeconds", b.SnapshotSeconds);
            b.SnapshotEveryCommits = node.GetInt("snapshotEveryCommits", b.SnapshotEveryCommits);
            b.HopGraceSeconds = node.GetFloat("hopGraceSeconds", b.HopGraceSeconds);
            b.HopToleranceSeconds = node.GetFloat("hopToleranceSeconds", b.HopToleranceSeconds);
            b.LogIntervalSeconds = node.GetFloat("logIntervalSeconds", b.LogIntervalSeconds);
            LevelJsonNode beam = node.Get("beam");
            if (beam != null && beam.IsObject)
            {
                b.BeamHeightM = beam.GetFloat("heightM", b.BeamHeightM);
                b.BeamAlpha = beam.GetFloat("alpha", b.BeamAlpha);
                b.RingWidthM = beam.GetFloat("ringWidthM", b.RingWidthM);
                string color = beam.GetString("color", "");
                if (color.Length > 0 && !TryParseHex(color, out b.BeamColor))
                    errors.Add("hub layout versus.ledger.beam.color '" + color + "' is not a #RRGGBB colour");
            }

            const string at = "hub layout versus.ledger.";
            if (!(b.AnchorRadiusM >= 0.5f && b.AnchorRadiusM <= 30f))
                errors.Add(at + "anchorRadiusM " + b.AnchorRadiusM + " is not in 0.5-30");
            if (!(b.AnchorHeightM >= 1f && b.AnchorHeightM <= 50f))
                errors.Add(at + "anchorHeightM " + b.AnchorHeightM + " is not in 1-50");
            if (!(b.ClaimBatchSeconds >= 0.05f && b.ClaimBatchSeconds <= 1f))
                errors.Add(at + "claimBatchSeconds " + b.ClaimBatchSeconds + " is not in 0.05-1");
            if (!(b.ResendSeconds > b.ClaimBatchSeconds && b.ResendSeconds <= 10f))
                errors.Add(at + "resendSeconds " + b.ResendSeconds + " must exceed claimBatchSeconds (and be at most 10)");
            if (!(b.SerializeMinSeconds >= 0.05f && b.SerializeMinSeconds <= 1f))
                errors.Add(at + "serializeMinSeconds " + b.SerializeMinSeconds + " is not in 0.05-1");
            if (!(b.SnapshotSeconds >= 1f && b.SnapshotSeconds <= 60f))
                errors.Add(at + "snapshotSeconds " + b.SnapshotSeconds + " is not in 1-60");
            if (b.SnapshotEveryCommits < 1 || b.SnapshotEveryCommits > VRCKatamari.Versus.VersusLedgerMath.DeltaCapacity - 4)
                errors.Add(at + "snapshotEveryCommits " + b.SnapshotEveryCommits + " is not in 1-"
                    + (VRCKatamari.Versus.VersusLedgerMath.DeltaCapacity - 4)
                    + " (the increment ring holds " + VRCKatamari.Versus.VersusLedgerMath.DeltaCapacity + ")");
            if (!(b.HopGraceSeconds >= 0f && b.HopGraceSeconds <= 2f))
                errors.Add(at + "hopGraceSeconds " + b.HopGraceSeconds + " is not in 0-2");
            if (!(b.HopToleranceSeconds >= 0f && b.HopToleranceSeconds < VRCKatamari.Versus.VersusBankMath.HopIntervalSeconds))
                errors.Add(at + "hopToleranceSeconds " + b.HopToleranceSeconds + " must be in 0 and below the hop interval");
            if (!(b.LogIntervalSeconds >= 1f && b.LogIntervalSeconds <= 600f))
                errors.Add(at + "logIntervalSeconds " + b.LogIntervalSeconds + " is not in 1-600");
            if (!(b.BeamHeightM >= 1f && b.BeamHeightM <= 200f))
                errors.Add(at + "beam.heightM " + b.BeamHeightM + " is not in 1-200");
            if (!(b.BeamAlpha > 0f && b.BeamAlpha <= 1f)) errors.Add(at + "beam.alpha " + b.BeamAlpha + " is not in (0, 1]");
            if (!(b.RingWidthM > 0f && b.RingWidthM < b.AnchorRadiusM))
                errors.Add(at + "beam.ringWidthM " + b.RingWidthM + " must be positive and less than anchorRadiusM");
        }

        /// <summary>#RRGGBB to a colour (by hand: <c>ColorUtility</c> is an engine native the plain test run cannot call).</summary>
        internal static bool TryParseHex(string hex, out Color color)
        {
            color = Color.white;
            if (hex == null || hex.Length != 7 || hex[0] != '#') return false;
            int r, g, b;
            if (!int.TryParse(hex.Substring(1, 2), System.Globalization.NumberStyles.HexNumber, null, out r)) return false;
            if (!int.TryParse(hex.Substring(3, 2), System.Globalization.NumberStyles.HexNumber, null, out g)) return false;
            if (!int.TryParse(hex.Substring(5, 2), System.Globalization.NumberStyles.HexNumber, null, out b)) return false;
            color = new Color(r / 255f, g / 255f, b / 255f, 1f);
            return true;
        }

        private static BoardSpec ReadBoard(HubRoomLayout room, LevelJsonNode boards, string key, float minW,
            float minH, List<string> errors)
        {
            string id = boards == null ? "" : boards.GetString(key, "");
            HubRoomLayout.Board wall;
            if (string.IsNullOrEmpty(id) || !room.Boards.TryGetValue(id, out wall))
            {
                errors.Add("hub layout versus.boards." + key + " '" + id + "' is not one of the boards");
                return null;
            }
            var spec = new BoardSpec { Id = id, Board = wall, Room = room };
            spec.CanvasPx = new Vector2(wall.Size.x / room.CanvasMetresPerUnit, wall.Size.y / room.CanvasMetresPerUnit);
            if (!(spec.CanvasPx.x >= minW && spec.CanvasPx.y >= minH))
                errors.Add("versus board '" + id + "' is too small for its display: " + spec.CanvasPx + " px");
            return spec;
        }
    }
}
