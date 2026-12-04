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

            layout = l;
            return errors.Count == before;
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
