using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using VRCKatamari.Editor.LevelBuild;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The versus part of <c>Tools/hubart/hub_layout.json</c>: the block <c>versus</c> (the board
    /// the display sits on, its text size, the selectable maps with their labels and recommended
    /// maximums) read together with <c>boards[]</c> (the board's pose and size). The board's pose
    /// is read from the board list, not copied, so the display and the wood board of the room
    /// model cannot disagree. The hall block is not read or touched here.
    /// </summary>
    /// <remarks>
    /// Hub-local Unity metres, origin <c>HubCenter</c>, like <see cref="HubRoomLayout"/>.
    /// </remarks>
    internal sealed class VersusLayout
    {
        public sealed class MapSpec
        {
            public string LevelId;
            public string Label;
            public int RecommendedMax;
        }

        public string BoardId;
        public HubRoomLayout Room;
        public HubRoomLayout.Board Board;

        /// <summary>Hub-local centre of the board's canvas plane (in front of the board).</summary>
        public Vector3 CanvasCentre { get { return Room.CanvasCenter(Board); } }

        /// <summary>The board's facing (the canvas reads from its local -Z side).</summary>
        public Quaternion BoardRotation { get { return Board.Rotation; } }

        /// <summary>The canvas size in canvas pixels (the board's face).</summary>
        public Vector2 CanvasPx;
        public float CanvasMetresPerUnit = 0.001f;
        public float FontSize;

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
            // The whole layout must be sound: the board comes from its board list.
            HubRoomLayout room;
            if (!HubRoomLayout.TryParse(text, out room, errors)) return false;

            LevelJsonNode root = LevelJsonParser.ParseText(text);
            int before = errors.Count;
            var l = new VersusLayout();
            l.CanvasMetresPerUnit = room.CanvasMetresPerUnit;

            LevelJsonNode versus = root.Get("versus");
            if (versus == null || !versus.IsObject)
            {
                errors.Add("the hub layout has no 'versus' block");
                return false;
            }

            LevelJsonNode board = versus.Get("board");
            l.BoardId = board == null ? "" : board.GetString("id", "");
            l.FontSize = board == null ? 0f : board.GetFloat("fontSize", 0f);
            HubRoomLayout.Board wall;
            if (string.IsNullOrEmpty(l.BoardId) || !room.Boards.TryGetValue(l.BoardId, out wall))
            {
                errors.Add("hub layout versus.board.id '" + l.BoardId + "' is not one of the boards");
            }
            else
            {
                l.Room = room;
                l.Board = wall;
                l.CanvasPx = new Vector2(wall.Size.x / l.CanvasMetresPerUnit, wall.Size.y / l.CanvasMetresPerUnit);
                if (!(l.CanvasPx.x >= 1000f && l.CanvasPx.y >= 600f))
                    errors.Add("versus board '" + l.BoardId + "' is too small for the display: " + l.CanvasPx + " px");
            }
            if (!(l.FontSize >= 20f && l.FontSize <= 400f))
                errors.Add("hub layout versus.board.fontSize " + l.FontSize + " is not in 20-400");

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
                    Label = m.GetString("label", ""),
                    RecommendedMax = m.GetInt("recommendedMax", 0),
                };
                string where = "hub layout versus.maps[" + i + "] ('" + spec.LevelId + "')";
                if (string.IsNullOrEmpty(spec.LevelId)) errors.Add(where + " has no levelId");
                else if (!seen.Add(spec.LevelId)) errors.Add(where + " repeats a levelId");
                if (string.IsNullOrEmpty(spec.Label)) errors.Add(where + " has no label");
                if (spec.RecommendedMax < 1 || spec.RecommendedMax > VRCKatamari.Versus.VersusMatchMath.MaxPlayers)
                    errors.Add(where + " recommendedMax " + spec.RecommendedMax + " is not in 1-"
                        + VRCKatamari.Versus.VersusMatchMath.MaxPlayers);
                l.Maps.Add(spec);
            }
            if (l.Maps.Count == 0) errors.Add("hub layout versus.maps lists no map");
            if (l.Maps.Count > 6)
                errors.Add("hub layout versus.maps lists " + l.Maps.Count + " maps; the display has room for 6");

            layout = l;
            return errors.Count == before;
        }
    }
}
