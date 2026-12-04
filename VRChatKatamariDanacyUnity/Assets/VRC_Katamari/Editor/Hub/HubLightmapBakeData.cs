using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using VRCKatamari.Editor.LevelBuild;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// <c>hall.lighting</c> of <c>Tools/hubart/hub_layout.json</c>: the baked hall lighting's
    /// parameters (window sun and sky, pendant lamps, AO, lightmap density, probes). The one place
    /// they are set: Unity's placeholder lights and Blender's bake (through the exported layout,
    /// <see cref="HubLightmapBake.LayoutJson"/>) both come from here.
    /// </summary>
    internal sealed class HubLighting
    {
        public Color SunColor = new Color(1f, 0.86f, 0.68f);
        public float SunIntensity = 2.5f, SunOtherWallsScale = 0.5f, SunDistanceOutM = 3f, SunRiseM = 1.5f,
            SunReachInM = 2f, SunSpotAngleDeg = 55f, SunRangeM = 9f, SunShadowRadiusM = 0.05f;
        public Color SkyColor = new Color(0.85f, 0.9f, 1f);
        public float SkyIntensity = 0.6f;
        public Color PendantColor = new Color(1f, 0.8f, 0.6f);
        public float PendantIntensity = 1.2f, PendantRangeM = 5f, PendantShadowRadiusM = 0.3f;
        /// <summary>A pendant's cone (a spot pointing down, the shade's opening); 0 = a point light.</summary>
        public float PendantSpotAngleDeg;
        /// <summary>The even fill: one downward area light under the ceiling of each zone (0 intensity = none).</summary>
        public Color FillColor = new Color(1f, 0.97f, 0.92f);
        public float FillIntensity, FillMarginM = 0.4f, FillRangeM = 6f;
        /// <summary>Scale In Lightmap per surface (material) name; 1 when not listed.</summary>
        public readonly Dictionary<string, float> SurfaceScale = new Dictionary<string, float>(StringComparer.Ordinal);
        /// <summary>Prop slugs kept out of the bake entirely (no shadow, no bounce).</summary>
        public readonly HashSet<string> NotOccluders = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Baked AO strength (0 = none, 1 = full) and reach: the one definition (owner 2026-11-27).</summary>
        public float AoStrength = 0.6f, AoDistanceM = 0.5f;
        public int TexelsPerMetre = 16, MaxLightmapSize = 1024, Bounces = 4;
        public float Exposure = 1f;
        /// <summary>Unity intensity -> Blender watts, per light kind (spot, area, point).</summary>
        public float BlenderSpot = 100f, BlenderArea = 20f, BlenderPoint = 60f;
        public float ProbeSpacingM = 1f, ProbeWallMarginM = 0.3f;
        /// <summary>No probe closer than this to a pendant light: a probe right under a lamp's own
        /// light sees it at a few centimetres and lights the lamp (sampled there) dead white.</summary>
        public float ProbeLightClearanceM;
        public float[] ProbeHeightsM = { 0.3f, 1.2f, 2.2f };
        public int ReflectionResolution = 128;

        public static bool TryParse(LevelJsonNode node, out HubLighting r, List<string> errors)
        {
            int before = errors.Count;
            r = new HubLighting();
            LevelJsonNode fill = node.Get("fill");
            if (fill != null)
            {
                r.FillColor = Rgb(fill, r.FillColor, "fill", errors);
                r.FillIntensity = fill.GetFloat("intensity", 0f);
                r.FillMarginM = fill.GetFloat("marginM", r.FillMarginM);
                r.FillRangeM = fill.GetFloat("rangeM", r.FillRangeM);
                if (!(r.FillIntensity >= 0f)) errors.Add("hub layout hall.lighting.fill.intensity must not be negative");
            }
            LevelJsonNode skip = node.Get("notOccluders");
            for (int i = 0; skip != null && i < skip.Count; i++)
            {
                string slug = skip.At(i).Kind == LevelJsonKind.String ? skip.At(i).StringValue : "";
                if (slug.Length > 0) r.NotOccluders.Add(slug);
            }
            LevelJsonNode sun = node.Get("sun"), sky = node.Get("sky"), lamp = node.Get("pendant"),
                ao = node.Get("ao"), map = node.Get("lightmap"), probes = node.Get("probes");
            if (sun != null)
            {
                r.SunColor = Rgb(sun, r.SunColor, "sun", errors);
                r.SunIntensity = sun.GetFloat("intensity", r.SunIntensity);
                r.SunOtherWallsScale = sun.GetFloat("otherWallsScale", r.SunOtherWallsScale);
                r.SunDistanceOutM = sun.GetFloat("distanceOutM", r.SunDistanceOutM);
                r.SunRiseM = sun.GetFloat("riseM", r.SunRiseM);
                r.SunReachInM = sun.GetFloat("reachInM", r.SunReachInM);
                r.SunSpotAngleDeg = sun.GetFloat("spotAngleDeg", r.SunSpotAngleDeg);
                r.SunRangeM = sun.GetFloat("rangeM", r.SunRangeM);
                r.SunShadowRadiusM = sun.GetFloat("shadowRadiusM", r.SunShadowRadiusM);
            }
            if (sky != null)
            {
                r.SkyColor = Rgb(sky, r.SkyColor, "sky", errors);
                r.SkyIntensity = sky.GetFloat("intensity", r.SkyIntensity);
            }
            if (lamp != null)
            {
                r.PendantColor = Rgb(lamp, r.PendantColor, "pendant", errors);
                r.PendantIntensity = lamp.GetFloat("intensity", r.PendantIntensity);
                r.PendantRangeM = lamp.GetFloat("rangeM", r.PendantRangeM);
                r.PendantShadowRadiusM = lamp.GetFloat("shadowRadiusM", r.PendantShadowRadiusM);
                r.PendantSpotAngleDeg = lamp.GetFloat("spotAngleDeg", 0f);
                if (r.PendantSpotAngleDeg != 0f && !(r.PendantSpotAngleDeg > 1f && r.PendantSpotAngleDeg < 179f))
                    errors.Add("hub layout hall.lighting.pendant.spotAngleDeg is outside 1-179");
            }
            if (ao != null)
            {
                r.AoStrength = ao.GetFloat("strength", r.AoStrength);
                r.AoDistanceM = ao.GetFloat("distanceM", r.AoDistanceM);
            }
            if (map != null)
            {
                r.TexelsPerMetre = map.GetInt("texelsPerMetre", r.TexelsPerMetre);
                r.MaxLightmapSize = map.GetInt("maxSize", r.MaxLightmapSize);
                r.Bounces = map.GetInt("bounces", r.Bounces);
                r.Exposure = map.GetFloat("exposure", r.Exposure);
                LevelJsonNode surfaces = map.Get("surfaceScale");
                foreach (string key in surfaces != null && surfaces.Fields != null ? surfaces.Fields.Keys : (ICollection<string>)new string[0])
                {
                    float k = surfaces.GetFloat(key, 1f);
                    if (!(k > 0f && k <= 8f)) errors.Add("hub layout hall.lighting.lightmap.surfaceScale." + key + " is outside (0, 8]");
                    else r.SurfaceScale[key] = k;
                }
                LevelJsonNode scale = map.Get("blenderScale");
                if (scale != null)
                {
                    r.BlenderSpot = scale.GetFloat("spot", r.BlenderSpot);
                    r.BlenderArea = scale.GetFloat("area", r.BlenderArea);
                    r.BlenderPoint = scale.GetFloat("point", r.BlenderPoint);
                }
            }
            if (probes != null)
            {
                r.ProbeSpacingM = probes.GetFloat("spacingM", r.ProbeSpacingM);
                r.ProbeWallMarginM = probes.GetFloat("wallMarginM", r.ProbeWallMarginM);
                r.ProbeLightClearanceM = probes.GetFloat("lightClearanceM", 0f);
                r.ReflectionResolution = probes.GetInt("reflectionResolution", r.ReflectionResolution);
                LevelJsonNode heights = probes.Get("heightsM");
                if (heights != null)
                {
                    var list = new List<float>();
                    for (int i = 0; i < heights.Count; i++)
                    {
                        if (heights.At(i).Kind == LevelJsonKind.Number) list.Add((float)heights.At(i).NumberValue);
                    }
                    r.ProbeHeightsM = list.ToArray();
                }
            }
            const string where = "hub layout hall.lighting";
            if (!(r.AoStrength >= 0f && r.AoStrength <= 1f)) errors.Add(where + ".ao.strength " + r.AoStrength + " is outside 0-1");
            if (!(r.AoDistanceM > 0f)) errors.Add(where + ".ao.distanceM must be positive");
            if (!(r.TexelsPerMetre >= 2 && r.TexelsPerMetre <= 64)) errors.Add(where + ".lightmap.texelsPerMetre is outside 2-64");
            if (!IsPowerOfTwo(r.MaxLightmapSize) || r.MaxLightmapSize < 256 || r.MaxLightmapSize > 4096)
                errors.Add(where + ".lightmap.maxSize is not a power of two in 256-4096");
            if (!(r.ProbeSpacingM >= 0.25f)) errors.Add(where + ".probes.spacingM must be at least 0.25");
            if (r.ProbeHeightsM.Length == 0) errors.Add(where + ".probes.heightsM is empty");
            if (!(r.SunSpotAngleDeg > 1f && r.SunSpotAngleDeg < 179f)) errors.Add(where + ".sun.spotAngleDeg is outside 1-179");
            return errors.Count == before;
        }

        private static Color Rgb(LevelJsonNode node, Color fallback, string what, List<string> errors)
        {
            if (node.Get("rgb") == null) return fallback;
            float[] c;
            if (!LevelJsonValues.TryNumbers(node.Get("rgb"), 3, out c))
            {
                errors.Add("hub layout hall.lighting." + what + ".rgb needs 3 numbers");
                return fallback;
            }
            return new Color(c[0], c[1], c[2], 1f);
        }

        private static bool IsPowerOfTwo(int v)
        {
            return v > 0 && (v & (v - 1)) == 0;
        }
    }

    /// <summary>
    /// The baked hall lighting's pure parts: the light list and probe positions derived from the
    /// layout, the lightmap layout exchanged with Blender, the input hash, the bake manifest and
    /// its staleness rule. No AssetDatabase or scene access (see <see cref="HubLightmapBakeMenu"/>),
    /// so all of it runs in EditMode tests.
    /// </summary>
    internal static class HubLightmapBake
    {
        public enum LightKind { Spot, Area, Point }

        /// <summary>One baked light, hub-local: position, the direction it shines (+Z of the Light).</summary>
        public struct BakeLight
        {
            public string Name;
            public LightKind Kind;
            public Vector3 Position;
            public Vector3 Direction;
            public Color Color;
            public float Intensity;
            public float RangeM;
            public float SpotAngleDeg;
            public Vector2 AreaSize;
            public float ShadowRadiusM;
        }

        private static Vector3 Inward(string wall)
        {
            switch (wall)
            {
                case "north": return new Vector3(0f, 0f, -1f);
                case "south": return new Vector3(0f, 0f, 1f);
                case "west": return new Vector3(1f, 0f, 0f);
                default: return new Vector3(-1f, 0f, 0f);
            }
        }

        /// <summary>
        /// The hall's baked lights (hub-local), from the windows and hall.pendants: for each window,
        /// a sun spot <c>distanceOutM</c> outside the wall and <c>riseM</c> above the opening's
        /// middle, aimed at the floor <c>reachInM</c> inside, wide enough to cover the opening
        /// (north windows at full strength, the others times <c>otherWallsScale</c>) and a sky area
        /// light filling the opening at the wall's inner face, facing in; one point light at each
        /// pendant. Empty when the hall has no lighting block. Pure.
        /// </summary>
        public static List<BakeLight> Lights(HubRoomLayout layout, Dictionary<string, Vector3> sizes, List<string> errors)
        {
            var lights = new List<BakeLight>();
            HubLighting g = layout.Lighting;
            if (g == null) return lights;
            int n = 0;
            for (int i = 0; i < layout.Props.Count; i++)
            {
                HubRoomLayout.PropPlacement p = layout.Props[i];
                if (p.Kind != HubRoomLayout.PropKind.Window) continue;
                Vector3 size;
                if (!sizes.TryGetValue(p.Slug, out size) || !(size.x > 1e-4f))
                {
                    errors.Add("no size for window prop '" + p.Slug + "' in hub_props.json");
                    continue;
                }
                float k = p.FitWidth / size.x;
                float height = size.y * k;
                Vector3 inward = Inward(p.Wall);
                float half = p.Wall == "north" || p.Wall == "south" ? layout.InnerHalf.y : layout.InnerHalf.x;
                // the opening's middle on the wall's inner face
                Vector3 inner = new Vector3(p.Position.x, p.Position.y + height / 2f, p.Position.z);
                if (p.Wall == "north" || p.Wall == "south") inner.z = -inward.z * half;
                else inner.x = -inward.x * half;
                Vector3 sunAt = inner - inward * g.SunDistanceOutM + Vector3.up * g.SunRiseM;
                Vector3 target = new Vector3(inner.x, 0f, inner.z) + inward * g.SunReachInM;
                float dist = (inner - sunAt).magnitude;
                float cover = (float)(2.0 * Math.Atan(0.5 * Math.Sqrt(p.FitWidth * p.FitWidth + height * height) / dist) * 180.0 / Math.PI);
                string id = p.Wall + n.ToString(CultureInfo.InvariantCulture);
                lights.Add(new BakeLight
                {
                    Name = "Sun_" + id,
                    Kind = LightKind.Spot,
                    Position = sunAt,
                    Direction = (target - sunAt).normalized,
                    Color = g.SunColor,
                    Intensity = g.SunIntensity * (p.Wall == "north" ? 1f : g.SunOtherWallsScale),
                    RangeM = g.SunRangeM,
                    SpotAngleDeg = Math.Max(g.SunSpotAngleDeg, cover),
                    ShadowRadiusM = g.SunShadowRadiusM,
                });
                lights.Add(new BakeLight
                {
                    Name = "Sky_" + id,
                    Kind = LightKind.Area,
                    Position = inner + inward * 0.05f,
                    Direction = inward,
                    Color = g.SkyColor,
                    Intensity = g.SkyIntensity,
                    RangeM = g.SunRangeM,
                    AreaSize = new Vector2(p.FitWidth, height),
                });
                n++;
            }
            if (g.FillIntensity > 0f)
            {
                var edges = new List<float> { -layout.InnerHalf.x };
                edges.AddRange(layout.PartitionX);
                edges.Add(layout.InnerHalf.x);
                edges.Sort();
                for (int i = 0; i + 1 < edges.Count; i++)
                {
                    float x0 = edges[i] + g.FillMarginM, x1 = edges[i + 1] - g.FillMarginM;
                    if (!(x1 > x0)) continue;
                    lights.Add(new BakeLight
                    {
                        Name = "Fill" + i.ToString(CultureInfo.InvariantCulture),
                        Kind = LightKind.Area,
                        Position = new Vector3((x0 + x1) / 2f, layout.WallHeightM - 0.05f, 0f),
                        Direction = Vector3.down,
                        Color = g.FillColor,
                        Intensity = g.FillIntensity,
                        RangeM = g.FillRangeM,
                        // across the zone (x) by its depth (z): the light's local x and y (LookRotation(down, forward))
                        AreaSize = new Vector2(x1 - x0, 2f * (layout.InnerHalf.y - g.FillMarginM)),
                    });
                }
            }
            for (int i = 0; i < layout.Pendants.Count; i++)
            {
                lights.Add(new BakeLight
                {
                    Name = "Pendant" + i.ToString(CultureInfo.InvariantCulture),
                    // a dome shade sends its light down: a spot of the shade's opening, else a point
                    Kind = g.PendantSpotAngleDeg > 0f ? LightKind.Spot : LightKind.Point,
                    SpotAngleDeg = g.PendantSpotAngleDeg,
                    Position = layout.Pendants[i],
                    Direction = Vector3.down,
                    Color = g.PendantColor,
                    Intensity = g.PendantIntensity,
                    RangeM = g.PendantRangeM,
                    ShadowRadiusM = g.PendantShadowRadiusM,
                });
            }
            return lights;
        }

        /// <summary>
        /// Light probe positions (hub-local): a grid <c>spacingM</c> apart at each of
        /// <c>heightsM</c> over the inner floor, <c>wallMarginM</c> clear of the outer walls, and
        /// none inside a player box (walls, partitions, rails, furniture; 0.1 m grown). Pure.
        /// </summary>
        public static List<Vector3> ProbePositions(HubRoomLayout layout, List<HubRoomLayout.ColliderBox> boxes)
        {
            var points = new List<Vector3>();
            HubLighting g = layout.Lighting;
            if (g == null) return points;
            float hx = layout.InnerHalf.x - g.ProbeWallMarginM, hz = layout.InnerHalf.y - g.ProbeWallMarginM;
            int nx = Math.Max(1, (int)Math.Floor(2f * hx / g.ProbeSpacingM + 1e-4f));
            int nz = Math.Max(1, (int)Math.Floor(2f * hz / g.ProbeSpacingM + 1e-4f));
            float x0 = -nx * g.ProbeSpacingM / 2f, z0 = -nz * g.ProbeSpacingM / 2f;
            var grow = new Vector3(0.1f, 0.1f, 0.1f);
            for (int ix = 0; ix <= nx; ix++)
            {
                for (int iz = 0; iz <= nz; iz++)
                {
                    foreach (float y in g.ProbeHeightsM)
                    {
                        var at = new Vector3(x0 + ix * g.ProbeSpacingM, y, z0 + iz * g.ProbeSpacingM);
                        bool blocked = false;
                        for (int b = 0; b < boxes.Count && !blocked; b++)
                            blocked = boxes[b].Intersects(at - grow, at + grow);
                        for (int l = 0; l < layout.Pendants.Count && !blocked; l++)
                            blocked = Vector3.Distance(at, layout.Pendants[l]) < g.ProbeLightClearanceM;
                        if (!blocked) points.Add(at);
                    }
                }
            }
            return points;
        }

        /// <summary>
        /// Guard probes for content far from the hub (the level islands): the 8 corners and the
        /// centre of each box. They close the probe mesh on each island, so an island's moving
        /// objects interpolate only its own (sky-only) probes, never the hub's lamp-lit ones. Pure.
        /// </summary>
        public static List<Vector3> GuardProbePositions(List<KeyValuePair<Vector3, Vector3>> boxes)
        {
            var points = new List<Vector3>();
            foreach (KeyValuePair<Vector3, Vector3> b in boxes)
            {
                Vector3 lo = b.Key, hi = b.Value;
                for (int i = 0; i < 8; i++)
                {
                    points.Add(new Vector3((i & 1) == 0 ? lo.x : hi.x, (i & 2) == 0 ? lo.y : hi.y, (i & 4) == 0 ? lo.z : hi.z));
                }
                points.Add((lo + hi) * 0.5f);
            }
            return points;
        }

        // ------------------------------------------------------------ hashes ---

        public static string Sha256(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(data ?? new byte[0]);
                var sb = new StringBuilder(h.Length * 2);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        /// <summary>
        /// The text of the value of <c>"key":</c> in a JSON document (an object or array, braces
        /// balanced, strings skipped), or null. Used to hash only the hall block of the layout,
        /// so editing a board's text does not mark the lighting stale.
        /// </summary>
        public static string JsonValueText(string json, string key)
        {
            if (json == null) return null;
            int at = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
            if (at < 0) return null;
            int colon = json.IndexOf(':', at);
            if (colon < 0) return null;
            int start = colon + 1;
            while (start < json.Length && char.IsWhiteSpace(json[start])) start++;
            if (start >= json.Length || (json[start] != '{' && json[start] != '[')) return null;
            int depth = 0;
            bool inString = false;
            for (int i = start; i < json.Length; i++)
            {
                char ch = json[i];
                if (inString)
                {
                    if (ch == '\\') i++;
                    else if (ch == '"') inString = false;
                    continue;
                }
                if (ch == '"') inString = true;
                else if (ch == '{' || ch == '[') depth++;
                else if (ch == '}' || ch == ']')
                {
                    depth--;
                    if (depth == 0) return json.Substring(start, i - start + 1);
                }
            }
            return null;
        }

        /// <summary>
        /// What the baked hall lighting depends on: the layout's hall block (geometry, windows,
        /// lights, AO, props' placement), the props' sizes and materials, and the room model's
        /// bytes. Line endings are normalised so a Windows checkout hashes like a Linux one.
        /// </summary>
        public static string InputHash(string layoutJson, string propsJson, byte[] roomModel)
        {
            string hall = JsonValueText(layoutJson ?? "", "hall") ?? "";
            string text = Normalise(hall) + "\n--props--\n" + Normalise(propsJson ?? "")
                + "\n--model--\n" + Sha256(roomModel);
            return Sha256(Encoding.UTF8.GetBytes(text));
        }

        private static string Normalise(string s)
        {
            return s.Replace("\r\n", "\n");
        }

        // ------------------------------------------------------------ lightmap layout ---

        /// <summary>One lightmapped renderer as Unity placed it: which lightmap and where in it.</summary>
        public struct Placement
        {
            public string Object;
            public int LightmapIndex;
            public Vector4 ScaleOffset;
        }

        /// <summary>One lightmap texture: its index, the asset's absolute path, size.</summary>
        public struct Lightmap
        {
            public int Index;
            public string File;
            public int Width, Height;
        }

        /// <summary>Hash of the placements (sorted by object): Blender's result must match it to be written back.</summary>
        public static string LayoutHash(List<Placement> placements)
        {
            var sorted = new List<Placement>(placements);
            sorted.Sort((a, b) => string.CompareOrdinal(a.Object, b.Object));
            var sb = new StringBuilder();
            foreach (Placement p in sorted)
            {
                sb.Append(p.Object).Append('|').Append(p.LightmapIndex.ToString(CultureInfo.InvariantCulture));
                for (int i = 0; i < 4; i++) sb.Append('|').Append(p.ScaleOffset[i].ToString("R", CultureInfo.InvariantCulture));
                sb.Append('\n');
            }
            return Sha256(Encoding.UTF8.GetBytes(sb.ToString()));
        }

        private static string F(float v)
        {
            return v.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string Q(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char ch in s ?? "")
            {
                if (ch == '"' || ch == '\\') sb.Append('\\').Append(ch);
                else if (ch < ' ') sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(ch);
            }
            return sb.Append('"').ToString();
        }

        private static string V(Vector3 v)
        {
            return "[" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + "]";
        }

        private static string C(Color c)
        {
            return "[" + F(c.r) + ", " + F(c.g) + ", " + F(c.b) + "]";
        }

        /// <summary>
        /// The lightmap layout Blender bakes into (<c>.work/hub_bake/lightmap_layout.json</c>):
        /// the scene, the hub centre, the lightmaps, each placement, the lights (hub-local, Unity
        /// axes) with their Blender conversion, the AO and bake settings, the input hash and the
        /// layout hash. Blender copies <c>layoutHash</c> and <c>inputHash</c> into its result.
        /// </summary>
        /// <summary>One of the scene's hub light probes: its index in the scene's probe set and its hub-local position.</summary>
        public struct ProbePoint
        {
            public int Index;
            public Vector3 Position;
        }

        /// <summary>A probe as Blender baked it: how bright a white diffuse surface facing each of the result's directions is there.</summary>
        public sealed class BakedProbe
        {
            public int Index;
            public Vector3 Position;
            public Color[] Light;
        }

        public static string LayoutJson(string scene, Vector3 hubCentre, List<Lightmap> maps, List<Placement> placements,
            List<BakeLight> lights, HubLighting g, string inputHash, List<ProbePoint> probes)
        {
            var sb = new StringBuilder();
            sb.Append("{\n  \"schema\": \"katamari.hub-lightmap-layout/1\",\n");
            sb.Append("  \"scene\": ").Append(Q(scene)).Append(",\n");
            sb.Append("  \"hubCentre\": ").Append(V(hubCentre)).Append(",\n");
            sb.Append("  \"inputHash\": ").Append(Q(inputHash)).Append(",\n");
            sb.Append("  \"layoutHash\": ").Append(Q(LayoutHash(placements))).Append(",\n");
            sb.Append("  \"ao\": {\"strength\": ").Append(F(g.AoStrength)).Append(", \"distanceM\": ").Append(F(g.AoDistanceM)).Append("},\n");
            sb.Append("  \"bake\": {\"bounces\": ").Append(g.Bounces.ToString(CultureInfo.InvariantCulture))
                .Append(", \"exposure\": ").Append(F(g.Exposure))
                .Append(", \"blenderScale\": {\"spot\": ").Append(F(g.BlenderSpot)).Append(", \"area\": ").Append(F(g.BlenderArea))
                .Append(", \"point\": ").Append(F(g.BlenderPoint)).Append("}},\n");
            sb.Append("  \"lightmaps\": [");
            for (int i = 0; i < maps.Count; i++)
            {
                sb.Append(i == 0 ? "\n" : ",\n").Append("    {\"index\": ").Append(maps[i].Index.ToString(CultureInfo.InvariantCulture))
                    .Append(", \"file\": ").Append(Q(maps[i].File)).Append(", \"width\": ").Append(maps[i].Width.ToString(CultureInfo.InvariantCulture))
                    .Append(", \"height\": ").Append(maps[i].Height.ToString(CultureInfo.InvariantCulture)).Append("}");
            }
            sb.Append("\n  ],\n  \"placements\": [");
            for (int i = 0; i < placements.Count; i++)
            {
                Placement p = placements[i];
                sb.Append(i == 0 ? "\n" : ",\n").Append("    {\"object\": ").Append(Q(p.Object))
                    .Append(", \"lightmapIndex\": ").Append(p.LightmapIndex.ToString(CultureInfo.InvariantCulture))
                    .Append(", \"scaleOffset\": [").Append(F(p.ScaleOffset.x)).Append(", ").Append(F(p.ScaleOffset.y)).Append(", ")
                    .Append(F(p.ScaleOffset.z)).Append(", ").Append(F(p.ScaleOffset.w)).Append("]}");
            }
            sb.Append("\n  ],\n  \"lights\": [");
            for (int i = 0; i < lights.Count; i++)
            {
                BakeLight l = lights[i];
                sb.Append(i == 0 ? "\n" : ",\n").Append("    {\"name\": ").Append(Q(l.Name))
                    .Append(", \"kind\": ").Append(Q(l.Kind.ToString().ToLowerInvariant()))
                    .Append(", \"position\": ").Append(V(l.Position)).Append(", \"direction\": ").Append(V(l.Direction))
                    .Append(", \"rgb\": ").Append(C(l.Color)).Append(", \"intensity\": ").Append(F(l.Intensity))
                    .Append(", \"rangeM\": ").Append(F(l.RangeM)).Append(", \"spotAngleDeg\": ").Append(F(l.SpotAngleDeg))
                    .Append(", \"areaSize\": [").Append(F(l.AreaSize.x)).Append(", ").Append(F(l.AreaSize.y)).Append("]")
                    .Append(", \"shadowRadiusM\": ").Append(F(l.ShadowRadiusM)).Append("}");
            }
            // the hub's light probes, baked by Blender too (owner/Lead 2026-12-03)
            sb.Append("\n  ],\n  \"probes\": [");
            for (int i = 0; probes != null && i < probes.Count; i++)
            {
                sb.Append(i == 0 ? "\n" : ",\n").Append("    {\"index\": ").Append(probes[i].Index.ToString(CultureInfo.InvariantCulture))
                    .Append(", \"position\": ").Append(V(probes[i].Position)).Append("}");
            }
            sb.Append("\n  ]\n}\n");
            return sb.ToString();
        }

        // ------------------------------------------------------------ result + manifest ---

        /// <summary>Blender's bake result (<c>hub_lightmap_result.json</c> beside its EXRs).</summary>
        public sealed class BakeResult
        {
            public string LayoutHash = "";
            public string InputHash = "";
            public float AoStrength = -1f;
            /// <summary>lightmap index -> EXR file name (beside the result file).</summary>
            public readonly Dictionary<int, string> Files = new Dictionary<int, string>();
            /// <summary>The placements Blender baked into (the exported layout's), for writing back into another packing.</summary>
            public readonly List<Placement> Placements = new List<Placement>();
            /// <summary>The directions (hub-local, unit) each baked probe's Light is given for.</summary>
            public readonly List<Vector3> ProbeDirections = new List<Vector3>();
            public readonly List<BakedProbe> Probes = new List<BakedProbe>();
        }

        public static bool TryParseResult(string json, out BakeResult result, List<string> errors)
        {
            result = null;
            LevelJsonNode root;
            try
            {
                root = LevelJsonParser.ParseText(json);
            }
            catch (FormatException e)
            {
                errors.Add("the Blender bake result is not valid JSON: " + e.Message);
                return false;
            }
            var r = new BakeResult
            {
                LayoutHash = root.GetString("layoutHash", ""),
                InputHash = root.GetString("inputHash", ""),
                AoStrength = root.GetFloat("aoStrength", -1f),
            };
            LevelJsonNode files = root.Get("lightmaps");
            for (int i = 0; files != null && i < files.Count; i++)
            {
                LevelJsonNode f = files.At(i);
                string name = f.GetString("file", "");
                if (name.Length == 0 || name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || !name.EndsWith(".exr", StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add("the Blender bake result's lightmaps[" + i + "] file '" + name + "' is not a plain .exr name");
                    continue;
                }
                r.Files[f.GetInt("index", -1)] = name;
            }
            LevelJsonNode placed = root.Get("placements");
            for (int i = 0; placed != null && i < placed.Count; i++)
            {
                LevelJsonNode e = placed.At(i);
                float[] so;
                if (!LevelJsonValues.TryNumbers(e.Get("scaleOffset"), 4, out so))
                {
                    errors.Add("the Blender bake result's placements[" + i + "] needs scaleOffset[4]");
                    continue;
                }
                r.Placements.Add(new Placement
                {
                    Object = e.GetString("object", ""),
                    LightmapIndex = e.GetInt("lightmapIndex", -1),
                    ScaleOffset = new Vector4(so[0], so[1], so[2], so[3]),
                });
            }
            LevelJsonNode dirs = root.Get("probeDirections");
            for (int i = 0; dirs != null && i < dirs.Count; i++)
            {
                float[] d;
                if (LevelJsonValues.TryNumbers(dirs.At(i), 3, out d)) r.ProbeDirections.Add(new Vector3(d[0], d[1], d[2]));
                else errors.Add("the Blender bake result's probeDirections[" + i + "] is not [x, y, z]");
            }
            LevelJsonNode probes = root.Get("probes");
            for (int i = 0; probes != null && i < probes.Count; i++)
            {
                LevelJsonNode e = probes.At(i);
                float[] pos;
                LevelJsonNode light = e.Get("light");
                if (!LevelJsonValues.TryNumbers(e.Get("position"), 3, out pos) || light == null || light.Count != r.ProbeDirections.Count)
                {
                    errors.Add("the Blender bake result's probes[" + i + "] needs position[3] and one light [r, g, b] per probe direction");
                    continue;
                }
                var bp = new BakedProbe { Index = e.GetInt("index", -1), Position = new Vector3(pos[0], pos[1], pos[2]), Light = new Color[light.Count] };
                for (int k = 0; k < light.Count; k++)
                {
                    float[] c;
                    if (!LevelJsonValues.TryNumbers(light.At(k), 3, out c))
                    {
                        errors.Add("the Blender bake result's probes[" + i + "].light[" + k + "] is not [r, g, b]");
                        break;
                    }
                    bp.Light[k] = new Color(c[0], c[1], c[2], 1f);
                }
                r.Probes.Add(bp);
            }
            if (r.LayoutHash.Length == 0) errors.Add("the Blender bake result has no layoutHash");
            if (r.Files.Count == 0) errors.Add("the Blender bake result names no lightmap");
            result = r;
            return errors.Count == 0;
        }

        /// <summary>
        /// Why a result may not be written back at all, or null: every lightmap it names must
        /// exist. Whether it goes back as it is or remapped is <see cref="PlanRemap"/>'s call.
        /// </summary>
        public static string ApplyRefusal(BakeResult result, ICollection<int> lightmapIndices)
        {
            foreach (int index in result.Files.Keys)
            {
                if (!lightmapIndices.Contains(index))
                    return "the Blender result names lightmap " + index + ", which the scene does not have";
            }
            return null;
        }

        // ------------------------------------------------------------ remap into another packing ---

        /// <summary>
        /// One object's rectangle to carry from where Blender baked it to where Unity packed it
        /// now. Unity's atlas packing is not stable across scenes and bakes (instances are ordered
        /// by a hash of their position and other properties: the same rectangles land elsewhere),
        /// so a bake stays valid while the objects and their rectangle sizes are the same.
        /// </summary>
        public struct Move
        {
            public string Object;
            public int SourceIndex, DestIndex;
            public Vector4 Source, Dest;
            /// <summary>
            /// The object's lightmap UVs (its own 0-1 space) and triangles, or null: then the whole
            /// rectangle is the object's. Packed rectangles overlap (Unity fits one object's charts
            /// into the empty corners of another's rectangle), so with the charts only the object's
            /// own texels are written (owner 2026-12-04: a remapped floor's edge was overwritten by
            /// the felt floor's rectangle, a blue-grey strip along the versus area's north wall).
            /// </summary>
            public Vector2[] Uv;
            public int[] Triangles;
        }

        /// <summary>Two scaleOffset sizes count as the same rectangle within this (UV units).</summary>
        public const float SameScaleTolerance = 1e-5f;

        /// <summary>
        /// How to write a result back into the scene's current packing. Null with no moves: the
        /// packing is the one Blender baked (copy the files). Null with moves: same objects, each
        /// in the same lightmap at the same size, only moved (remap them). Otherwise the reason it
        /// cannot go back (rebake). maxShiftTexels: the largest move, in texels of a width x
        /// height lightmap.
        /// </summary>
        public static string PlanRemap(BakeResult result, List<Placement> current, int width, int height,
            out List<Move> moves, out float maxShiftTexels)
        {
            moves = new List<Move>();
            maxShiftTexels = 0f;
            if (result.LayoutHash == LayoutHash(current)) return null;
            const string rebake = ": export the layout again and rebake";
            if (result.Placements.Count == 0)
                return "the Blender lightmap was baked for another lightmap layout (" + Short(result.LayoutHash)
                    + ") and its result does not list its placements (baked before remapping existed)" + rebake;
            var baked = new Dictionary<string, Placement>(StringComparer.Ordinal);
            foreach (Placement p in result.Placements) baked[p.Object] = p;
            if (baked.Count != current.Count)
                return "the lightmapped objects changed (" + baked.Count + " baked, " + current.Count + " now)" + rebake;
            foreach (Placement now in current)
            {
                Placement then;
                if (!baked.TryGetValue(now.Object, out then))
                    return now.Object + " is lightmapped now but was not baked" + rebake;
                if (then.LightmapIndex != now.LightmapIndex)
                    return now.Object + " moved from lightmap " + then.LightmapIndex + " to " + now.LightmapIndex + rebake;
                if (Mathf.Abs(then.ScaleOffset.x - now.ScaleOffset.x) > SameScaleTolerance
                    || Mathf.Abs(then.ScaleOffset.y - now.ScaleOffset.y) > SameScaleTolerance)
                    return now.Object + "'s lightmap rectangle changed size (" + then.ScaleOffset.x.ToString("R", CultureInfo.InvariantCulture)
                        + " -> " + now.ScaleOffset.x.ToString("R", CultureInfo.InvariantCulture) + ")" + rebake;
                moves.Add(new Move { Object = now.Object, SourceIndex = then.LightmapIndex, DestIndex = now.LightmapIndex,
                    Source = then.ScaleOffset, Dest = now.ScaleOffset });
                float dx = (now.ScaleOffset.z - then.ScaleOffset.z) * width;
                float dy = (now.ScaleOffset.w - then.ScaleOffset.w) * height;
                maxShiftTexels = Mathf.Max(maxShiftTexels, Mathf.Sqrt(dx * dx + dy * dy));
            }
            return null;
        }

        /// <summary>Unity's padding between packed rectangles (Lighting Settings, Lightmap Padding), in texels.</summary>
        public const int RemapPaddingTexels = 2;

        /// <summary>
        /// The texels of a width x height lightmap that a scaleOffset rectangle covers, grown by
        /// padding on every side (the dilated border the bake wrote around the charts) and
        /// clipped to the lightmap: (x0, y0, x1, y1), x1/y1 exclusive.
        /// </summary>
        public static int[] DestTexels(Vector4 scaleOffset, int width, int height, int padding)
        {
            int x0 = Mathf.FloorToInt(scaleOffset.z * width) - padding;
            int y0 = Mathf.FloorToInt(scaleOffset.w * height) - padding;
            int x1 = Mathf.CeilToInt((scaleOffset.z + scaleOffset.x) * width) + padding;
            int y1 = Mathf.CeilToInt((scaleOffset.w + scaleOffset.y) * height) + padding;
            return new[] { Mathf.Max(0, x0), Mathf.Max(0, y0), Mathf.Min(width, x1), Mathf.Min(height, y1) };
        }

        /// <summary>
        /// Where texel (x, y) of the current packing reads from in the baked one, as a continuous
        /// texel coordinate (texel centres at +0.5): the same point of the object's own lightmap
        /// UV, mapped through the old scaleOffset instead of the new one.
        /// </summary>
        public static Vector2 SourceTexel(Move m, int x, int y, int width, int height, int sourceWidth, int sourceHeight)
        {
            float u = (x + 0.5f) / width, v = (y + 0.5f) / height;
            float lu = (u - m.Dest.z) / m.Dest.x, lv = (v - m.Dest.w) / m.Dest.y;
            return new Vector2((lu * m.Source.x + m.Source.z) * sourceWidth, (lv * m.Source.y + m.Source.w) * sourceHeight);
        }

        /// <summary>
        /// The texels of a width x height lightmap whose centre lies on one of the move's charts
        /// (its triangles through the Dest scaleOffset), each triangle grown by growTexels (0: the
        /// centre must be inside; 0.5: a thin sliver still owns the texels it crosses); null when
        /// the move carries no charts.
        /// </summary>
        public static bool[] ChartTexels(Move m, int width, int height, float growTexels)
        {
            if (m.Uv == null || m.Triangles == null) return null;
            var covered = new bool[width * height];
            for (int t = 0; t + 2 < m.Triangles.Length; t += 3)
            {
                Vector2 a = ToTexels(m.Uv[m.Triangles[t]], m.Dest, width, height);
                Vector2 b = ToTexels(m.Uv[m.Triangles[t + 1]], m.Dest, width, height);
                Vector2 c = ToTexels(m.Uv[m.Triangles[t + 2]], m.Dest, width, height);
                float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                if (Mathf.Abs(area) < 1e-12f) continue;
                if (area < 0f) { Vector2 tmp = b; b = c; c = tmp; }
                int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - 1f));
                int x1 = Mathf.Min(width - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + 1f));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - 1f));
                int y1 = Mathf.Min(height - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) + 1f));
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        if (EdgeDistance(a, b, p) >= -growTexels && EdgeDistance(b, c, p) >= -growTexels
                            && EdgeDistance(c, a, p) >= -growTexels)
                            covered[y * width + x] = true;
                    }
                }
            }
            return covered;
        }

        private static Vector2 ToTexels(Vector2 uv, Vector4 so, int width, int height)
        {
            return new Vector2((uv.x * so.x + so.z) * width, (uv.y * so.y + so.w) * height);
        }

        // signed distance of p from the edge a -> b, positive inside a counter-clockwise triangle
        private static float EdgeDistance(Vector2 a, Vector2 b, Vector2 p)
        {
            Vector2 e = b - a;
            float len = e.magnitude;
            if (len < 1e-12f) return 0f;
            return (e.x * (p.y - a.y) - e.y * (p.x - a.x)) / len;
        }

        /// <summary>
        /// Writes every move into dest (RGBA floats, width x height, rows bottom to top as
        /// Texture2D.GetPixels) from source (sourceWidth x sourceHeight), bilinear: the packing
        /// offsets are not whole texels apart. Moves with their charts write in three passes, each
        /// only where no earlier pass wrote: the texels whose centre is on a chart, then those a
        /// chart grown by half a texel reaches, then the padding ring around the charts. An object
        /// never overwrites another one's texels, whatever their rectangles share. A move without
        /// charts writes its whole rectangle plus padding. Texels no move covers are left as they are.
        /// </summary>
        public static void Remap(float[] source, int sourceWidth, int sourceHeight, float[] dest, int width, int height,
            List<Move> moves, int padding)
        {
            var owned = new bool[width * height];
            var strict = new bool[moves.Count][];
            var grown = new bool[moves.Count][];
            for (int k = 0; k < moves.Count; k++)
            {
                strict[k] = ChartTexels(moves[k], width, height, 0f);
                grown[k] = ChartTexels(moves[k], width, height, 0.5f);
            }
            for (int pass = 0; pass < 3; pass++)
            {
                for (int k = 0; k < moves.Count; k++)
                {
                    Move m = moves[k];
                    if (strict[k] == null && pass > 0) continue;
                    int[] r = DestTexels(m.Dest, width, height, padding);
                    for (int y = r[1]; y < r[3]; y++)
                    {
                        for (int x = r[0]; x < r[2]; x++)
                        {
                            int i = y * width + x;
                            if (owned[i]) continue;
                            bool mine = strict[k] == null
                                || (pass == 0 ? strict[k][i] : pass == 1 ? grown[k][i] : Near(grown[k], width, height, x, y, padding));
                            if (!mine) continue;
                            WriteTexel(source, sourceWidth, sourceHeight, dest, width, height, m, x, y);
                            owned[i] = true; // the first move to reach a texel keeps it
                        }
                    }
                }
            }
        }

        private static bool Near(bool[] covered, int width, int height, int x, int y, int radius)
        {
            for (int dy = -radius; dy <= radius; dy++)
            {
                int yy = y + dy;
                if (yy < 0 || yy >= height) continue;
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int xx = x + dx;
                    if (xx >= 0 && xx < width && covered[yy * width + xx]) return true;
                }
            }
            return false;
        }

        private static void WriteTexel(float[] source, int sourceWidth, int sourceHeight, float[] dest, int width, int height,
            Move m, int x, int y)
        {
            Vector2 s = SourceTexel(m, x, y, width, height, sourceWidth, sourceHeight);
            float fx = s.x - 0.5f, fy = s.y - 0.5f;
            int ix = Mathf.FloorToInt(fx), iy = Mathf.FloorToInt(fy);
            float tx = fx - ix, ty = fy - iy;
            int o = (y * width + x) * 4;
            for (int ch = 0; ch < 4; ch++)
            {
                float a = Texel(source, sourceWidth, sourceHeight, ix, iy, ch);
                float b = Texel(source, sourceWidth, sourceHeight, ix + 1, iy, ch);
                float c = Texel(source, sourceWidth, sourceHeight, ix, iy + 1, ch);
                float d = Texel(source, sourceWidth, sourceHeight, ix + 1, iy + 1, ch);
                dest[o + ch] = (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty;
            }
        }

        private static float Texel(float[] px, int w, int h, int x, int y, int ch)
        {
            x = Mathf.Clamp(x, 0, w - 1);
            y = Mathf.Clamp(y, 0, h - 1);
            return px[(y * w + x) * 4 + ch];
        }

        public static string Short(string hash)
        {
            return string.IsNullOrEmpty(hash) ? "(none)" : hash.Substring(0, Math.Min(10, hash.Length));
        }

        /// <summary>One scene's entry in <c>Tools/hubart/hub_bake_manifest.json</c>.</summary>
        public struct ManifestEntry
        {
            public string Scene;
            public string InputHash;
            public float AoStrength;
            public string AppliedUtc;
            /// <summary>Hash of the hub light probes Apply wrote (<see cref="ProbesHash"/>), or empty.</summary>
            public string ProbesHash;
        }

        public static Dictionary<string, ManifestEntry> ParseManifest(string json, List<string> errors)
        {
            var map = new Dictionary<string, ManifestEntry>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(json)) return map;
            LevelJsonNode root;
            try
            {
                root = LevelJsonParser.ParseText(json);
            }
            catch (FormatException e)
            {
                errors.Add("Tools/hubart/hub_bake_manifest.json is not valid JSON: " + e.Message);
                return map;
            }
            LevelJsonNode scenes = root.Get("scenes");
            for (int i = 0; scenes != null && i < scenes.Count; i++)
            {
                LevelJsonNode s = scenes.At(i);
                var e = new ManifestEntry
                {
                    Scene = s.GetString("scene", ""),
                    InputHash = s.GetString("inputHash", ""),
                    AoStrength = s.GetFloat("aoStrength", -1f),
                    AppliedUtc = s.GetString("appliedUtc", ""),
                    ProbesHash = s.GetString("probesHash", ""),
                };
                if (e.Scene.Length > 0) map[e.Scene] = e;
            }
            return map;
        }

        public static string ManifestJson(Dictionary<string, ManifestEntry> entries)
        {
            var keys = new List<string>(entries.Keys);
            keys.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder("{\n  \"schema\": \"katamari.hub-bake-manifest/1\",\n  \"notes\": ")
                .Append(Q("Written by VRC Katamari/Hub/Lighting/Apply Blender Lightmap: what each scene's hall lightmap was baked from. The assembler reports the lighting as stale when the inputs no longer match."))
                .Append(",\n  \"scenes\": [");
            for (int i = 0; i < keys.Count; i++)
            {
                ManifestEntry e = entries[keys[i]];
                sb.Append(i == 0 ? "\n" : ",\n").Append("    {\"scene\": ").Append(Q(e.Scene))
                    .Append(", \"inputHash\": ").Append(Q(e.InputHash))
                    .Append(", \"aoStrength\": ").Append(F(e.AoStrength))
                    .Append(", \"appliedUtc\": ").Append(Q(e.AppliedUtc))
                    .Append(", \"probesHash\": ").Append(Q(e.ProbesHash ?? "")).Append("}");
            }
            return sb.Append("\n  ]\n}\n").ToString();
        }

        /// <summary>
        /// Hash of light-probe coefficients (27 per probe, in the given order, rounded to 1e-4):
        /// what Apply wrote, compared by the Check against the scene's probes (a Generate Lighting
        /// after Apply puts Unity's own back).
        /// </summary>
        public static string ProbesHash(IList<float[]> coefficients)
        {
            var sb = new StringBuilder();
            foreach (float[] c in coefficients)
            {
                for (int k = 0; k < c.Length; k++)
                    sb.Append(Math.Round(c[k], 4).ToString("0.0000", CultureInfo.InvariantCulture)).Append(',');
                sb.Append('\n');
            }
            return Sha256(Encoding.UTF8.GetBytes(sb.ToString()));
        }

        /// <summary>
        /// The staleness problem for a scene, or null when its Blender lighting is current (or was
        /// never applied: that is a note, not a problem, see the caller).
        /// </summary>
        public static string Staleness(ManifestEntry entry, string currentInputHash, float dataAoStrength)
        {
            if (entry.InputHash != currentInputHash)
                return "the hall's baked lighting is stale: it was baked from inputs " + Short(entry.InputHash)
                    + ", the hall is now " + Short(currentInputHash)
                    + " (geometry, windows, lights, props or the room model changed): rebake it (Tools/hubart/bake_hub_lightmap.py) and apply";
            if (Math.Abs(entry.AoStrength - dataAoStrength) > 1e-4f)
                return "the hall's baked AO strength " + F(entry.AoStrength) + " is not hall.lighting.ao.strength "
                    + F(dataAoStrength) + ": rebake with the data's strength and apply";
            return null;
        }
    }
}
