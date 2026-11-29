using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using VRCKatamari.Editor.LevelBuild;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The versus part of <c>Tools/hubart/hub_layout.json</c>: the block <c>versus</c> (trigger
    /// height, status text board, selectable maps) read together with <c>hall.joinZone</c> (the
    /// zone's footprint, drawn into the room model by <c>build_hub_hall.py</c>). The footprint
    /// is read from the hall, not copied, so the floor inlay and the trigger cannot disagree.
    /// </summary>
    /// <remarks>
    /// Hub-local Unity metres, origin <c>HubCenter</c>, like <see cref="HubRoomLayout"/>. This
    /// class does not touch the hall block, whose contents hash into the baked lighting.
    /// </remarks>
    internal sealed class VersusLayout
    {
        public sealed class MapSpec
        {
            public string LevelId;
            public int RecommendedMax;
        }

        /// <summary>Footprint centre (x, z) and size (x, z) of the zone, hub-local.</summary>
        public Vector2 JoinCentre;
        public Vector2 JoinSize;
        /// <summary>The trigger box's bottom and height above the hub floor.</summary>
        public float TriggerBottomM;
        public float TriggerHeightM;

        public Vector3 StatusCentre;
        public Vector2 CanvasPx;
        public float FontSize;
        public float CanvasMetresPerUnit = 0.001f;

        public readonly List<MapSpec> Maps = new List<MapSpec>();

        /// <summary>Half extents of the trigger box (world metres: the zone object is unrotated, unscaled).</summary>
        public Vector3 TriggerHalfExtents
        {
            get { return new Vector3(JoinSize.x * 0.5f, TriggerHeightM * 0.5f, JoinSize.y * 0.5f); }
        }

        /// <summary>Hub-local centre of the trigger box.</summary>
        public Vector3 TriggerCentre
        {
            get { return new Vector3(JoinCentre.x, TriggerBottomM + TriggerHeightM * 0.5f, JoinCentre.y); }
        }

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
            LevelJsonNode root;
            try
            {
                root = LevelJsonParser.ParseText(text);
            }
            catch (FormatException exception)
            {
                errors.Add("the hub layout is not valid JSON: " + exception.Message);
                return false;
            }
            if (root == null || !root.IsObject || root.GetString("schema") != HubRoomLayout.Schema)
            {
                errors.Add("the hub layout's schema is not '" + HubRoomLayout.Schema + "'");
                return false;
            }

            int before = errors.Count;
            var l = new VersusLayout();
            l.CanvasMetresPerUnit = root.GetFloat("canvasMetresPerUnit", 0.001f);

            // The zone footprint: hall.joinZone.
            LevelJsonNode hall = root.Get("hall");
            LevelJsonNode zone = hall == null ? null : hall.Get("joinZone");
            float[] centre;
            float[] size;
            if (zone == null || !LevelJsonValues.TryNumbers(zone.Get("centre"), 2, out centre)
                || !LevelJsonValues.TryNumbers(zone.Get("size"), 2, out size))
            {
                errors.Add("hub layout hall.joinZone needs centre[2] and size[2] (the versus zone's footprint)");
                return false;
            }
            l.JoinCentre = new Vector2(centre[0], centre[1]);
            l.JoinSize = new Vector2(size[0], size[1]);
            if (!(l.JoinSize.x > 0.5f && l.JoinSize.y > 0.5f))
                errors.Add("hub layout hall.joinZone size " + l.JoinSize + " is too small for a zone");

            LevelJsonNode versus = root.Get("versus");
            if (versus == null || !versus.IsObject)
            {
                errors.Add("the hub layout has no 'versus' block");
                return false;
            }

            LevelJsonNode trigger = versus.Get("joinZone");
            l.TriggerBottomM = trigger == null ? float.NaN : trigger.GetFloat("triggerBottomM", float.NaN);
            l.TriggerHeightM = trigger == null ? float.NaN : trigger.GetFloat("triggerHeightM", float.NaN);
            if (float.IsNaN(l.TriggerBottomM) || float.IsNaN(l.TriggerHeightM))
                errors.Add("hub layout versus.joinZone needs triggerBottomM and triggerHeightM");
            else
            {
                // A player standing on the floor must be inside: the box has to start at or below
                // the floor and reach a standing player's head.
                if (l.TriggerBottomM > 0.05f)
                    errors.Add("versus.joinZone.triggerBottomM " + l.TriggerBottomM
                        + " is above the floor: a player standing in the zone would not touch the trigger");
                if (l.TriggerBottomM + l.TriggerHeightM < 1.9f)
                    errors.Add("versus.joinZone trigger top " + (l.TriggerBottomM + l.TriggerHeightM)
                        + " m is lower than a standing player (1.9 m)");
            }

            LevelJsonNode status = versus.Get("status");
            float[] statusCentre;
            float[] canvas;
            if (status == null || !LevelJsonValues.TryNumbers(status.Get("centre"), 3, out statusCentre)
                || !LevelJsonValues.TryNumbers(status.Get("canvasPx"), 2, out canvas))
            {
                errors.Add("hub layout versus.status needs centre[3] and canvasPx[2]");
            }
            else
            {
                l.StatusCentre = new Vector3(statusCentre[0], statusCentre[1], statusCentre[2]);
                l.CanvasPx = new Vector2(canvas[0], canvas[1]);
                l.FontSize = status.GetFloat("fontSize", 0f);
                if (!(l.CanvasPx.x >= 100f && l.CanvasPx.y >= 100f))
                    errors.Add("versus.status.canvasPx " + l.CanvasPx + " is too small");
                if (!(l.FontSize >= 8f))
                    errors.Add("versus.status.fontSize " + l.FontSize + " is not usable");
            }

            LevelJsonNode maps = versus.Get("maps");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; maps != null && i < maps.Count; i++)
            {
                LevelJsonNode m = maps.At(i);
                var spec = new MapSpec
                {
                    LevelId = m.GetString("levelId", ""),
                    RecommendedMax = m.GetInt("recommendedMax", 0),
                };
                string where = "hub layout versus.maps[" + i + "] ('" + spec.LevelId + "')";
                if (string.IsNullOrEmpty(spec.LevelId)) errors.Add(where + " has no levelId");
                else if (!seen.Add(spec.LevelId)) errors.Add(where + " repeats a levelId");
                if (spec.RecommendedMax < 1 || spec.RecommendedMax > VRCKatamari.Versus.VersusMatchMath.MaxPlayers)
                    errors.Add(where + " recommendedMax " + spec.RecommendedMax + " is not in 1-"
                        + VRCKatamari.Versus.VersusMatchMath.MaxPlayers);
                l.Maps.Add(spec);
            }
            if (l.Maps.Count == 0) errors.Add("hub layout versus.maps lists no map");

            layout = l;
            return errors.Count == before;
        }
    }
}
