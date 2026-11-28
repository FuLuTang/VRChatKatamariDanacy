using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using VRCKatamari.Editor.LevelBuild;

namespace VRCKatamari.Editor.Hub
{
    /// <summary>
    /// The hub room's layout, <c>Tools/hubart/hub_layout.json</c>: the room's surfaces
    /// (materials), the textures and panel sprites with their import settings, lamps and the
    /// three wall boards' places and sizes, in hub-local metres. The Blender script
    /// <c>Tools/hubart/build_hub_hall.py</c> builds the room model (with each board's frame and
    /// one <c>Anchor_Board_&lt;id&gt;</c> empty) from the same file and names every mesh
    /// material after a surface; the hub assembler builds one material per surface, places each
    /// board's panel prefab (HUB_PANEL_PREFAB.md) at <see cref="CanvasCenter"/> and checks the
    /// board anchors.
    /// </summary>
    /// <remarks>
    /// Frames: hub-local Unity metres, origin <c>HubCenter</c>. A board's readable side faces
    /// its local -Z after a yaw of <c>yawDeg</c> about +Y (the same side a world-space Canvas
    /// shows); on a board x is the reader's right, y up. The canvas plane is
    /// <c>canvasDepthM</c> in front of the board plane (towards the reader). The model's UVs are
    /// in metres (one UV unit = 1 m), so a surface's material tiling is
    /// <c>1 / metresPerTile</c>.
    /// </remarks>
    internal sealed class HubRoomLayout
    {
        public const string RepoRelativePath = "Tools/hubart/hub_layout.json";
        public const string Schema = "katamari.hub-layout/3";
        /// <summary>Folder every texture and sprite of the layout must sit in (or below).</summary>
        public const string ArtFolder = "Assets/VRC_Katamari/Art/Hub/";

        public sealed class Board
        {
            public string Id;
            public Vector3 Center;
            public float YawDeg;
            public Vector2 Size;
            /// <summary>Surface name of the board frame in the model.</summary>
            public string Frame;

            public Quaternion Rotation { get { return YawRotation(YawDeg); } }

            /// <summary>Hub-local point of a board coordinate (x right, y up, depth to reader).</summary>
            public Vector3 Point(float x, float y, float depth)
            {
                return Center + Rotation * new Vector3(x, y, -depth);
            }
        }

        /// <summary>
        /// The one yaw convention of the layout (boards and props): degrees about hub-local +Y,
        /// Unity's left-handed sense (90 turns +Z towards +X). build_hub_hall.py's place_prop
        /// and board_matrix implement the same rule on the Blender side.
        /// </summary>
        public static Quaternion YawRotation(float yawDeg)
        {
            return Quaternion.Euler(0f, yawDeg, 0f);
        }

        /// <summary>What a prop placement came from in <c>hall</c>.</summary>
        public enum PropKind { Prop, Window, Beam }

        /// <summary>
        /// One prop model placed in the hall (<c>hall.props</c>, a window of <c>hall.windows</c>
        /// with a <c>prop</c>, or one beam of <c>hall.beams</c>): the FBX at
        /// <see cref="PropModelPath"/>, its pivot (bottom centre) at <see cref="Position"/>
        /// (hub-local metres), turned <see cref="YawDeg"/>, scaled by <see cref="Scale"/>. A
        /// window is then scaled uniformly so its width is <see cref="FitWidth"/>; a beam is
        /// stretched along z so its length is <see cref="FitLength"/> (both measured on the
        /// imported model, as build_hub_hall.py measures it).
        /// </summary>
        public sealed class PropPlacement
        {
            public PropKind Kind;
            public string Slug;
            public Vector3 Position;
            public float YawDeg;
            public Vector3 Scale = Vector3.one;
            public float FitWidth;
            public float FitLength;
            /// <summary>The wall a window sits in ("north", "south", "west", "east"); null otherwise.</summary>
            public string Wall;

            public Quaternion Rotation { get { return YawRotation(YawDeg); } }
        }

        /// <summary>One room material: colour over an optional tiling texture.</summary>
        public sealed class Surface
        {
            public string Name;
            /// <summary>sRGB colour, multiplied over the texture (white = the texture as drawn).</summary>
            public Color Color;
            public float Smoothness;
            /// <summary>Name of an entry of <see cref="Textures"/>, or empty for a plain colour.</summary>
            public string Texture;
            /// <summary>Metres one copy of the texture covers; 0 without a texture.</summary>
            public float MetresPerTile;
            /// <summary>Name of an entry of <see cref="Textures"/> holding the normal map (same tiling), or empty.</summary>
            public string Normal;
            /// <summary>Normal map strength (Standard's <c>_BumpScale</c>).</summary>
            public float NormalScale = 1f;
            /// <summary>The surface's shader, one of <see cref="SurfaceShaders"/>; empty = the layout's shader.</summary>
            public string Shader = "";
            /// <summary>
            /// True for a picture: the texture is laid once over the mesh's own authored UVs (the
            /// window backdrop, whose geometry keeps the picture's aspect) instead of tiling per
            /// metre; it has no metresPerTile.
            /// </summary>
            public bool Picture;
            /// <summary>A fixed render queue (the alpha-blended backdrop layers: 2501, 2502), or -1 for the shader's.</summary>
            public int RenderQueue = -1;

            /// <summary>Material tiling: one texture copy per <see cref="MetresPerTile"/> on metre UVs, 1 for a picture.</summary>
            public Vector2 Tiling
            {
                get { return !Picture && MetresPerTile > 0f ? Vector2.one / MetresPerTile : Vector2.one; }
            }
        }

        /// <summary>Import settings of one texture or panel sprite under <see cref="ArtFolder"/>.</summary>
        public sealed class TextureSpec
        {
            public string Name;
            /// <summary>Asset path (<c>Assets/...png</c>).</summary>
            public string File;
            public int MaxSize;
            public int AnisoLevel;
            /// <summary>True for a uGUI sprite (no mipmaps, clamped); false for a repeating room texture.</summary>
            public bool IsSprite;
            /// <summary>Sprite 9-slice border in pixels: left, bottom, right, top.</summary>
            public Vector4 Border;
            /// <summary>True when a surface uses this texture as its normal map (imported as a normal map, linear).</summary>
            public bool IsNormalMap;
            /// <summary>Clamped instead of repeating (a picture laid once, not a tiling material).</summary>
            public bool Clamp;
            /// <summary>Its alpha is transparency (a cut-out picture layer): imported with Alpha Is Transparency.</summary>
            public bool Alpha;
        }

        /// <summary>The shaders a surface may name (<c>surfaces[].shader</c>).</summary>
        public static readonly string[] SurfaceShaders = { "Standard", "Unlit/Texture", "Unlit/Transparent", "Unlit/Transparent Cutout" };

        public string ModelPath;
        /// <summary>Metres per canvas unit (0.001: one unit is a millimetre).</summary>
        public float CanvasMetresPerUnit = 0.001f;
        /// <summary>Canvas plane, metres in front of the board plane.</summary>
        public float CanvasDepthM = 0.06f;
        public string ModelRootName;
        /// <summary>Shader of every room material (a name for <c>Shader.Find</c>).</summary>
        public string ShaderName = "Standard";
        public readonly Dictionary<string, Board> Boards = new Dictionary<string, Board>();
        public readonly Dictionary<string, Surface> Surfaces = new Dictionary<string, Surface>();
        public readonly Dictionary<string, TextureSpec> Textures = new Dictionary<string, TextureSpec>();
        public readonly List<Vector3> Lamps = new List<Vector3>();
        /// <summary>Half the hall's inner size (x, z), metres; zero when the layout has no hall.</summary>
        public Vector2 InnerHalf;
        /// <summary>Outer wall thickness and height (hall), metres.</summary>
        public float WallThicknessM = 0.3f;
        public float WallHeightM = 4.2f;

        /// <summary>The two arched partitions (hall.partitions): x of each, thickness, arch and the low rail under it.</summary>
        public float[] PartitionX = new float[0];
        public float PartitionThicknessM = 0.3f;
        /// <summary>Arch opening along z: centre and width; spring = top of its straight sides (the arch adds width/2).</summary>
        public float ArchCentreZ, ArchWidthM, ArchSpringM;
        /// <summary>The rail under each arch: z from RailZ0 to RailZ1, RailHeightM tall.</summary>
        public float RailZ0, RailZ1, RailHeightM;

        /// <summary>hall.colliders: which prop slugs get a player box (slug -> height cap, 0 = the model's), and the rail's extra height.</summary>
        public readonly Dictionary<string, float> ColliderProps = new Dictionary<string, float>(StringComparer.Ordinal);
        public float RailExtraM = 0.2f;

        /// <summary>hall.wainscot: the wood band's height plus its cap rail (0 = no wainscot); nothing hangs below it.</summary>
        public float WainscotTopM;

        /// <summary>The lowest window sill (hall.windows[].sill, windows with a prop), or +infinity without windows.</summary>
        public float LowestSillM = float.PositiveInfinity;

        /// <summary>Where each ceiling lamp hangs (hall.pendants, hub-local; the lamp model sits on it).</summary>
        public readonly List<Vector3> Pendants = new List<Vector3>();

        /// <summary>hall.lighting (baked lighting), or null when the hall has none.</summary>
        public HubLighting Lighting;

        /// <summary>One mesh of the window backdrop model: Backdrop_&lt;view&gt;_&lt;layer&gt;, its view and its surface.</summary>
        public struct BackdropMesh
        {
            public string Name;
            public string View;
            public string Surface;
        }

        /// <summary>
        /// The window backdrop (hub_layout.json "backdrop", outside hall so it is not a bake input):
        /// the model, the scene root it goes under, and its meshes. The geometry itself (arcs and
        /// depth meshes about each view's projection centre) is Tools/hubart's business.
        /// </summary>
        public string BackdropModelPath = "";
        public string BackdropRootName = "";
        public readonly List<BackdropMesh> BackdropMeshes = new List<BackdropMesh>();

        /// <summary>
        /// unityLightScale.value: multiplies the baked lights' intensities in Unity only (the
        /// placeholder bake: lightmap layout, light probes, reflection probes); Blender bakes
        /// hall.lighting as it is. Outside hall, so it is not part of the bake's input hash.
        /// </summary>
        public float UnityLightScale = 1f;

        /// <summary>Board id -> its <c>frameGroup</c> (boards sharing one outer frame), when it has one.</summary>
        public readonly Dictionary<string, string> BoardFrameGroups = new Dictionary<string, string>();
        /// <summary>Every prop model the hall places (props, then windows, then beams).</summary>
        public readonly List<PropPlacement> Props = new List<PropPlacement>();

        /// <summary>Folder of the hall's prop models: <c>Props/&lt;slug&gt;/&lt;slug&gt;.fbx</c>.</summary>
        public const string PropsFolder = ArtFolder + "Props/";

        /// <summary>Asset path of a prop's model.</summary>
        public static string PropModelPath(string slug)
        {
            return PropsFolder + slug + "/" + slug + ".fbx";
        }
        /// <summary>Placeholder card thumbnail colour per level id (<c>cardPreviews.levels</c>).</summary>
        public readonly Dictionary<string, Color> CardPreviewByLevel = new Dictionary<string, Color>();
        public Color CardPreviewStory = new Color(0.616f, 0.686f, 0.486f, 1f);
        public Color CardPreviewVersus = new Color(0.639f, 0.565f, 0.533f, 1f);

        /// <summary>The level card's placeholder thumbnail colour: its own, else the mode's default.</summary>
        public Color CardPreviewColor(string levelId, bool versus)
        {
            Color c;
            if (!string.IsNullOrEmpty(levelId) && CardPreviewByLevel.TryGetValue(levelId, out c)) return c;
            return versus ? CardPreviewVersus : CardPreviewStory;
        }

        public static bool TryLoad(out HubRoomLayout layout, List<string> errors)
        {
            layout = null;
            string root = LevelPaths.RepoRoot();
            if (string.IsNullOrEmpty(root))
            {
                errors.Add("the repository root was not found, so " + RepoRelativePath
                    + " cannot be read");
                return false;
            }
            string path = Path.Combine(root, RepoRelativePath);
            if (!File.Exists(path))
            {
                errors.Add("no hub layout at " + path);
                return false;
            }
            return TryParse(File.ReadAllText(path), out layout, errors);
        }

        public static bool TryParse(string text, out HubRoomLayout layout, List<string> errors)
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
            if (root == null || !root.IsObject || root.GetString("schema") != Schema)
            {
                errors.Add("the hub layout's schema is not '" + Schema + "'");
                return false;
            }

            int before = errors.Count;
            var l = new HubRoomLayout();
            LevelJsonNode model = root.Get("model");
            l.ModelPath = model != null ? model.GetString("fbx", "") : "";
            l.ModelRootName = model != null ? model.GetString("rootName", "") : "";
            l.CanvasMetresPerUnit = root.GetFloat("canvasMetresPerUnit", 0.001f);
            l.CanvasDepthM = root.GetFloat("canvasDepthM", 0.06f);
            l.ShaderName = root.GetString("shader", "Standard");
            if (!(l.CanvasMetresPerUnit >= 0.001f && l.CanvasMetresPerUnit <= 0.01f))
            {
                errors.Add("hub layout canvasMetresPerUnit " + l.CanvasMetresPerUnit
                    + " is outside 0.001-0.01 (VRChat's world UI scale range)");
            }

            ParseTextures(root.Get("textures"), false, l, errors);
            ParseTextures(root.Get("sprites"), true, l, errors);
            ParseSurfaces(root.Get("surfaces"), l, errors);

            LevelJsonNode boards = root.Get("boards");
            for (int i = 0; boards != null && i < boards.Count; i++)
            {
                LevelJsonNode b = boards.At(i);
                float[] c;
                float[] size;
                if (!LevelJsonValues.TryNumbers(b.Get("center"), 3, out c)
                    || !LevelJsonValues.TryNumbers(b.Get("size"), 2, out size))
                {
                    errors.Add("hub layout board " + i + " needs center[3] and size[2]");
                    continue;
                }
                var board = new Board
                {
                    Id = b.GetString("id"),
                    Center = new Vector3(c[0], c[1], c[2]),
                    YawDeg = b.GetFloat("yawDeg", 0f),
                    Size = new Vector2(size[0], size[1]),
                    Frame = b.GetString("frame", ""),
                };
                if (!l.Surfaces.ContainsKey(board.Frame))
                {
                    errors.Add("hub layout board '" + board.Id + "' frame '" + board.Frame
                        + "' is not one of the surfaces");
                }
                string group = b.GetString("frameGroup", "");
                if (group.Length > 0) l.BoardFrameGroups[board.Id] = group;
                l.Boards[board.Id] = board;
            }

            ParseCardPreviews(root.Get("cardPreviews"), l, errors);

            LevelJsonNode lamps = root.Get("lampsLocal");
            for (int i = 0; lamps != null && i < lamps.Count; i++)
            {
                float[] p;
                if (LevelJsonValues.TryNumbers(lamps.At(i), 3, out p)) l.Lamps.Add(new Vector3(p[0], p[1], p[2]));
            }

            ParseHall(root.Get("hall"), l, errors);
            ParseBackdrop(root.Get("backdrop"), l, errors);
            LevelJsonNode unityScale = root.Get("unityLightScale");
            if (unityScale != null)
            {
                l.UnityLightScale = unityScale.GetFloat("value", 1f);
                if (!(l.UnityLightScale > 0f && l.UnityLightScale <= 4f))
                    errors.Add("hub layout unityLightScale.value " + l.UnityLightScale + " is outside (0, 4]");
            }

            if (!l.Boards.ContainsKey("Levels") || !l.Boards.ContainsKey("Panel"))
            {
                errors.Add("the hub layout needs the boards Levels and Panel (the south wall's how-to-play"
                    + " and settings panel)");
            }
            layout = l;
            return errors.Count == before;
        }

        private static void ParseTextures(LevelJsonNode list, bool sprites, HubRoomLayout l,
            List<string> errors)
        {
            string what = sprites ? "sprites" : "textures";
            for (int i = 0; list != null && i < list.Count; i++)
            {
                LevelJsonNode e = list.At(i);
                var spec = new TextureSpec
                {
                    Name = e.GetString("name", ""),
                    File = e.GetString("file", ""),
                    MaxSize = e.GetInt("maxSize", 0),
                    AnisoLevel = e.GetInt("anisoLevel", 1),
                    IsSprite = sprites,
                    Clamp = !sprites && e.GetBool("clamp", false),
                    Alpha = !sprites && e.GetBool("alpha", false),
                };
                string where = "hub layout " + what + "[" + i + "] ('" + spec.Name + "')";
                if (string.IsNullOrEmpty(spec.Name)) errors.Add(where + " has no name");
                if (!spec.File.StartsWith(ArtFolder, StringComparison.Ordinal)
                    || !spec.File.EndsWith(".png", StringComparison.Ordinal))
                {
                    errors.Add(where + " file '" + spec.File + "' is not a .png under " + ArtFolder);
                }
                if (!IsPowerOfTwo(spec.MaxSize) || spec.MaxSize < 32 || spec.MaxSize > 2048)
                {
                    errors.Add(where + " maxSize " + spec.MaxSize + " is not a power of two in 32-2048");
                }
                if (sprites)
                {
                    float[] border;
                    if (!LevelJsonValues.TryNumbers(e.Get("border"), 4, out border))
                    {
                        errors.Add(where + " needs border[4] (left, bottom, right, top pixels)");
                    }
                    else
                    {
                        spec.Border = new Vector4(border[0], border[1], border[2], border[3]);
                    }
                }
                if (l.Textures.ContainsKey(spec.Name))
                {
                    errors.Add(where + " repeats the name '" + spec.Name + "'");
                    continue;
                }
                l.Textures[spec.Name] = spec;
            }
        }

        private static void ParseSurfaces(LevelJsonNode list, HubRoomLayout l, List<string> errors)
        {
            if (list == null || list.Count == 0)
            {
                errors.Add("the hub layout has no surfaces");
                return;
            }
            for (int i = 0; i < list.Count; i++)
            {
                LevelJsonNode e = list.At(i);
                float[] rgb;
                var s = new Surface
                {
                    Name = e.GetString("name", ""),
                    Smoothness = e.GetFloat("smoothness", 0.2f),
                    Texture = e.GetString("texture", ""),
                    MetresPerTile = e.GetFloat("metresPerTile", 0f),
                    Normal = e.GetString("normal", ""),
                    NormalScale = e.GetFloat("normalScale", 1f),
                    Shader = e.GetString("shader", ""),
                    Picture = e.GetBool("picture", false),
                    RenderQueue = e.GetInt("renderQueue", -1),
                };
                if (s.RenderQueue != -1 && !(s.RenderQueue >= 1000 && s.RenderQueue <= 5000))
                    errors.Add("hub layout surfaces[" + i + "] ('" + s.Name + "') renderQueue " + s.RenderQueue + " is outside 1000-5000");
                string where = "hub layout surfaces[" + i + "] ('" + s.Name + "')";
                if (string.IsNullOrEmpty(s.Name)) errors.Add(where + " has no name");
                if (!LevelJsonValues.TryNumbers(e.Get("rgb"), 3, out rgb))
                {
                    errors.Add(where + " needs rgb[3]");
                    rgb = new[] { 1f, 1f, 1f };
                }
                s.Color = new Color(rgb[0], rgb[1], rgb[2], 1f);
                if (!(s.Smoothness >= 0f && s.Smoothness <= 1f))
                {
                    errors.Add(where + " smoothness " + s.Smoothness + " is outside 0-1");
                }
                if (!string.IsNullOrEmpty(s.Texture))
                {
                    TextureSpec spec;
                    if (!l.Textures.TryGetValue(s.Texture, out spec) || spec.IsSprite)
                    {
                        errors.Add(where + " texture '" + s.Texture + "' is not one of the textures");
                    }
                    if (!s.Picture && !(s.MetresPerTile > 0f))
                    {
                        errors.Add(where + " has a texture but metresPerTile " + s.MetresPerTile
                            + " is not positive");
                    }
                }
                if (s.Shader.Length > 0 && Array.IndexOf(SurfaceShaders, s.Shader) < 0)
                {
                    errors.Add(where + " shader '" + s.Shader + "' is not one of "
                        + string.Join(", ", SurfaceShaders));
                }
                if (s.Picture && string.IsNullOrEmpty(s.Texture))
                    errors.Add(where + " is a picture but has no texture");
                if (!string.IsNullOrEmpty(s.Normal))
                {
                    TextureSpec spec;
                    if (!l.Textures.TryGetValue(s.Normal, out spec) || spec.IsSprite)
                        errors.Add(where + " normal '" + s.Normal + "' is not one of the textures");
                    else if (string.IsNullOrEmpty(s.Texture))
                        errors.Add(where + " has a normal map but no texture (they share its tiling)");
                    else if (s.Normal == s.Texture)
                        errors.Add(where + " uses '" + s.Normal + "' as both its colour and its normal map");
                    else
                        spec.IsNormalMap = true;
                    if (!(s.NormalScale >= 0f && s.NormalScale <= 4f))
                        errors.Add(where + " normalScale " + s.NormalScale + " is outside 0-4");
                }
                if (l.Surfaces.ContainsKey(s.Name))
                {
                    errors.Add(where + " repeats the name '" + s.Name + "'");
                    continue;
                }
                l.Surfaces[s.Name] = s;
            }
        }

        private static void ParseCardPreviews(LevelJsonNode node, HubRoomLayout l, List<string> errors)
        {
            if (node == null) return;
            float[] rgb;
            if (LevelJsonValues.TryNumbers(node.Get("story"), 3, out rgb)) l.CardPreviewStory = new Color(rgb[0], rgb[1], rgb[2], 1f);
            if (LevelJsonValues.TryNumbers(node.Get("versus"), 3, out rgb)) l.CardPreviewVersus = new Color(rgb[0], rgb[1], rgb[2], 1f);
            LevelJsonNode levels = node.Get("levels");
            if (levels == null || !levels.IsObject) return;
            foreach (string id in levels.KeyArray())
            {
                if (LevelJsonValues.TryNumbers(levels.Get(id), 3, out rgb))
                    l.CardPreviewByLevel[id] = new Color(rgb[0], rgb[1], rgb[2], 1f);
                else
                    errors.Add("hub layout cardPreviews.levels['" + id + "'] needs rgb[3]");
            }
        }

        // hall.props, hall.windows (those with a prop) and hall.beams as placements, in the same
        // hub-local frame and yaw rule as the boards. A window stands in the middle of its outer
        // wall (inner half-size + half the wall thickness) facing into the room, as
        // build_hub_hall.py places it.
        private static void ParseHall(LevelJsonNode hall, HubRoomLayout l, List<string> errors)
        {
            if (hall == null) return;
            LevelJsonNode props = hall.Get("props");
            for (int i = 0; props != null && i < props.Count; i++)
            {
                LevelJsonNode e = props.At(i);
                string where = "hub layout hall.props[" + i + "]";
                float[] pos;
                var p = new PropPlacement { Kind = PropKind.Prop, Slug = e.GetString("slug", "") };
                if (string.IsNullOrEmpty(p.Slug)) errors.Add(where + " has no slug");
                if (!LevelJsonValues.TryNumbers(e.Get("pos"), 3, out pos))
                {
                    errors.Add(where + " ('" + p.Slug + "') needs pos[3]");
                    continue;
                }
                p.Position = new Vector3(pos[0], pos[1], pos[2]);
                p.YawDeg = e.GetFloat("yawDeg", 0f);
                LevelJsonNode scale = e.Get("scale");
                float[] s3;
                if (scale == null) p.Scale = Vector3.one;
                else if (scale.Kind == LevelJsonKind.Number) p.Scale = Vector3.one * (float)scale.NumberValue;
                else if (LevelJsonValues.TryNumbers(scale, 3, out s3)) p.Scale = new Vector3(s3[0], s3[1], s3[2]);
                else errors.Add(where + " ('" + p.Slug + "') scale must be a number or [x, y, z]");
                l.Props.Add(p);
            }

            float[] half;
            bool haveHalf = LevelJsonValues.TryNumbers(hall.Get("innerHalf"), 2, out half);
            if (haveHalf) l.InnerHalf = new Vector2(half[0], half[1]);
            float wall = hall.GetFloat("wallThicknessM", 0.3f);
            l.WallThicknessM = wall;
            l.WallHeightM = hall.GetFloat("wallHeightM", 4.2f);
            ParsePartitions(hall.Get("partitions"), l, errors);
            ParseColliders(hall.Get("colliders"), l, errors);
            LevelJsonNode wainscot = hall.Get("wainscot");
            if (wainscot != null)
                l.WainscotTopM = wainscot.GetFloat("heightM", 0f) + wainscot.GetFloat("capHeightM", 0f);
            LevelJsonNode pendants = hall.Get("pendants");
            for (int i = 0; pendants != null && i < pendants.Count; i++)
            {
                float[] q;
                if (LevelJsonValues.TryNumbers(pendants.At(i), 3, out q)) l.Pendants.Add(new Vector3(q[0], q[1], q[2]));
            }
            LevelJsonNode lighting = hall.Get("lighting");
            if (lighting != null) HubLighting.TryParse(lighting, out l.Lighting, errors);
            LevelJsonNode windows = hall.Get("windows");
            for (int i = 0; windows != null && i < windows.Count; i++)
            {
                LevelJsonNode w = windows.At(i);
                string slug = w.GetString("prop", "");
                if (string.IsNullOrEmpty(slug)) continue;
                if (!haveHalf)
                {
                    errors.Add("hub layout hall needs innerHalf[2] to place its windows");
                    break;
                }
                float u = w.GetFloat("centre", 0f);
                float sill = w.GetFloat("sill", 0f);
                l.LowestSillM = Math.Min(l.LowestSillM, sill);
                var p = new PropPlacement { Kind = PropKind.Window, Slug = slug, FitWidth = w.GetFloat("width", 0f),
                    Wall = w.GetString("wall", "") };
                switch (w.GetString("wall", ""))
                {
                    case "north": p.Position = new Vector3(u, sill, half[1] + wall / 2f); p.YawDeg = 180f; break;
                    case "south": p.Position = new Vector3(u, sill, -half[1] - wall / 2f); p.YawDeg = 0f; break;
                    case "west": p.Position = new Vector3(-half[0] - wall / 2f, sill, u); p.YawDeg = 90f; break;
                    case "east": p.Position = new Vector3(half[0] + wall / 2f, sill, u); p.YawDeg = -90f; break;
                    default:
                        errors.Add("hub layout hall.windows[" + i + "] wall '" + w.GetString("wall", "")
                            + "' is not north, south, west or east");
                        continue;
                }
                if (!(p.FitWidth > 0f)) errors.Add("hub layout hall.windows[" + i + "] needs a width > 0");
                l.Props.Add(p);
            }

            LevelJsonNode beams = hall.Get("beams");
            string beam = beams != null ? beams.GetString("prop", "") : "";
            if (!string.IsNullOrEmpty(beam))
            {
                float[] section;
                Vector2 cross = LevelJsonValues.TryNumbers(beams.Get("crossSectionScale"), 2, out section)
                    ? new Vector2(section[0], section[1]) : Vector2.one;
                float bottom = beams.GetFloat("bottomY", float.NaN);
                if (float.IsNaN(bottom) || !haveHalf)
                {
                    errors.Add("hub layout hall.beams needs bottomY (and hall.innerHalf)");
                    return;
                }
                LevelJsonNode xs = beams.Get("x");
                for (int i = 0; xs != null && i < xs.Count; i++)
                {
                    LevelJsonNode x = xs.At(i);
                    if (x == null || x.Kind != LevelJsonKind.Number) continue;
                    l.Props.Add(new PropPlacement
                    {
                        Kind = PropKind.Beam,
                        Slug = beam,
                        Position = new Vector3((float)x.NumberValue, bottom, 0f),
                        Scale = new Vector3(cross.x, cross.y, 1f),
                        FitLength = 2f * half[1],
                    });
                }
            }
        }

        /// <summary>
        /// The wall an item hangs on: within <paramref name="tolerance"/> metres of an inner wall
        /// face (hub-local x/z), or null. Inner faces are at ±innerHalf.
        /// </summary>
        public static string WallAt(Vector2 innerHalf, float x, float z, float tolerance)
        {
            if (Math.Abs(z - innerHalf.y) <= tolerance) return "north";
            if (Math.Abs(z + innerHalf.y) <= tolerance) return "south";
            if (Math.Abs(x + innerHalf.x) <= tolerance) return "west";
            if (Math.Abs(x - innerHalf.x) <= tolerance) return "east";
            return null;
        }

        /// <summary>A rectangle on a wall: along-wall span (u = x on north/south, z on west/east) and height.</summary>
        public struct WallRect
        {
            public string Label;
            public string Wall;
            public float U0, U1, Y0, Y1;

            public WallRect(string label, string wall, float u0, float u1, float y0, float y1)
            {
                Label = label; Wall = wall; U0 = u0; U1 = u1; Y0 = y0; Y1 = y1;
            }

            public bool Overlaps(WallRect o, float margin)
            {
                return Wall == o.Wall && U0 < o.U1 - margin && o.U0 < U1 - margin
                    && Y0 < o.Y1 - margin && o.Y0 < Y1 - margin;
            }
        }

        /// <summary>
        /// Pairs of wall rectangles that overlap by more than <paramref name="margin"/> metres:
        /// every hung item (a painting, a board's frame) against every window opening and every
        /// other hung item on the same wall. Pure, so the committed layout can be checked in tests.
        /// </summary>
        public static List<string> WallConflicts(List<WallRect> hung, List<WallRect> openings, float margin)
        {
            var found = new List<string>();
            for (int i = 0; i < hung.Count; i++)
            {
                for (int k = 0; k < openings.Count; k++)
                {
                    if (hung[i].Overlaps(openings[k], margin))
                        found.Add(hung[i].Label + " covers " + openings[k].Label + " on the " + hung[i].Wall + " wall");
                }
                for (int j = i + 1; j < hung.Count; j++)
                {
                    if (hung[i].Overlaps(hung[j], margin))
                        found.Add(hung[i].Label + " overlaps " + hung[j].Label + " on the " + hung[i].Wall + " wall");
                }
            }
            return found;
        }

        /// <summary>Material-name prefix of the window backdrop's surfaces (Unlit pictures, never in the bake).</summary>
        public const string BackdropSurfacePrefix = "Hub_Backdrop";

        private static void ParseBackdrop(LevelJsonNode node, HubRoomLayout l, List<string> errors)
        {
            if (node == null) return;
            const string where = "hub layout backdrop";
            l.BackdropModelPath = node.GetString("model", "");
            l.BackdropRootName = node.GetString("rootName", "");
            if (!l.BackdropModelPath.StartsWith(ArtFolder, StringComparison.Ordinal) || !l.BackdropModelPath.EndsWith(".fbx", StringComparison.Ordinal))
                errors.Add(where + ".model '" + l.BackdropModelPath + "' is not an .fbx under " + ArtFolder);
            if (l.BackdropRootName.Length == 0) errors.Add(where + " needs a rootName");
            LevelJsonNode layers = node.Get("layers");
            LevelJsonNode views = node.Get("views");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; views != null && i < views.Count; i++)
            {
                LevelJsonNode v = views.At(i);
                string view = v.GetString("name", "");
                LevelJsonNode uses = v.Get("layers");
                for (int k = 0; uses != null && k < uses.Count; k++)
                {
                    string layerName = uses.At(k).GetString("layer", "");
                    LevelJsonNode layer = layers != null ? layers.Get(layerName) : null;
                    string at = where + " view '" + view + "' layer '" + layerName + "'";
                    if (layer == null)
                    {
                        errors.Add(at + " is not one of backdrop.layers");
                        continue;
                    }
                    var mesh = new BackdropMesh { Name = "Backdrop_" + view + "_" + layerName, View = view, Surface = layer.GetString("surface", "") };
                    if (!seen.Add(mesh.Name)) errors.Add(at + " is listed twice");
                    if (!mesh.Surface.StartsWith(BackdropSurfacePrefix, StringComparison.Ordinal))
                        errors.Add(at + " surface '" + mesh.Surface + "' does not start with " + BackdropSurfacePrefix);
                    else if (!l.Surfaces.ContainsKey(mesh.Surface))
                        errors.Add(at + " surface '" + mesh.Surface + "' is not one of the surfaces");
                    l.BackdropMeshes.Add(mesh);
                }
            }
        }

        private static void ParsePartitions(LevelJsonNode node, HubRoomLayout l, List<string> errors)
        {
            if (node == null) return;
            LevelJsonNode xs = node.Get("x");
            var list = new List<float>();
            for (int i = 0; xs != null && i < xs.Count; i++)
            {
                if (xs.At(i).Kind == LevelJsonKind.Number) list.Add((float)xs.At(i).NumberValue);
            }
            l.PartitionX = list.ToArray();
            l.PartitionThicknessM = node.GetFloat("thicknessM", 0.3f);
            LevelJsonNode arch = node.Get("arch");
            if (arch != null)
            {
                l.ArchCentreZ = arch.GetFloat("centre", 0f);
                l.ArchWidthM = arch.GetFloat("width", 0f);
                l.ArchSpringM = arch.GetFloat("spring", 0f);
            }
            float[] rail;
            if (LevelJsonValues.TryNumbers(node.Get("railZ"), 2, out rail))
            {
                l.RailZ0 = Math.Min(rail[0], rail[1]);
                l.RailZ1 = Math.Max(rail[0], rail[1]);
            }
            l.RailHeightM = node.GetFloat("railHeightM", 1f);
            if (l.PartitionX.Length > 0 && !(l.ArchWidthM > 0f))
                errors.Add("hub layout hall.partitions needs an arch with a width > 0");
        }

        private static void ParseColliders(LevelJsonNode node, HubRoomLayout l, List<string> errors)
        {
            if (node == null) return;
            l.RailExtraM = node.GetFloat("railExtraM", 0.2f);
            LevelJsonNode props = node.Get("props");
            for (int i = 0; props != null && i < props.Count; i++)
            {
                string slug = props.At(i).GetString("slug", "");
                if (slug.Length == 0)
                {
                    errors.Add("hub layout hall.colliders.props[" + i + "] has no slug");
                    continue;
                }
                l.ColliderProps[slug] = props.At(i).GetFloat("height", 0f);
            }
        }

        /// <summary>One player box (hub-local, axis-aligned): what it is, its centre and size.</summary>
        public struct ColliderBox
        {
            public string Label;
            public Vector3 Center;
            public Vector3 Size;

            public ColliderBox(string label, Vector3 center, Vector3 size)
            {
                Label = label; Center = center; Size = size;
            }

            public Vector3 Min { get { return Center - Size * 0.5f; } }
            public Vector3 Max { get { return Center + Size * 0.5f; } }

            /// <summary>True when this box and the axis-aligned box [min, max] share a volume.</summary>
            public bool Intersects(Vector3 min, Vector3 max)
            {
                Vector3 a = Min, b = Max;
                return a.x < max.x && min.x < b.x && a.y < max.y && min.y < b.y && a.z < max.z && min.z < b.z;
            }
        }

        /// <summary>
        /// The player's collision boxes of this hall (hub-local), computed from the same data as
        /// the model: four outer walls (inner faces on ±innerHalf, solid over the windows), each
        /// partition's solid parts beside the arch and the band above the arch's top, the rail
        /// under each arch (railExtraM taller), and one box per placed prop listed in
        /// hall.colliders (its placement's position, yaw and scale times its size from
        /// hub_props.json; turned props get the axis-aligned box of their footprint). Pure.
        /// </summary>
        public List<ColliderBox> ColliderBoxes(Dictionary<string, Vector3> sizes, List<string> errors)
        {
            var boxes = new List<ColliderBox>();
            float hx = InnerHalf.x, hz = InnerHalf.y, t = WallThicknessM, h = WallHeightM;
            boxes.Add(new ColliderBox("wall north", new Vector3(0f, h / 2f, hz + t / 2f), new Vector3(2f * (hx + t), h, t)));
            boxes.Add(new ColliderBox("wall south", new Vector3(0f, h / 2f, -hz - t / 2f), new Vector3(2f * (hx + t), h, t)));
            boxes.Add(new ColliderBox("wall west", new Vector3(-hx - t / 2f, h / 2f, 0f), new Vector3(t, h, 2f * hz)));
            boxes.Add(new ColliderBox("wall east", new Vector3(hx + t / 2f, h / 2f, 0f), new Vector3(t, h, 2f * hz)));

            float archZ0 = ArchCentreZ - ArchWidthM / 2f, archZ1 = ArchCentreZ + ArchWidthM / 2f;
            float archTop = ArchSpringM + ArchWidthM / 2f;
            for (int i = 0; i < PartitionX.Length; i++)
            {
                float x = PartitionX[i], pt = PartitionThicknessM;
                string name = "partition x=" + x.ToString("0.##");
                if (archZ0 > -hz)
                    boxes.Add(new ColliderBox(name + " south", new Vector3(x, h / 2f, (-hz + archZ0) / 2f), new Vector3(pt, h, archZ0 + hz)));
                if (archZ1 < hz)
                    boxes.Add(new ColliderBox(name + " north", new Vector3(x, h / 2f, (archZ1 + hz) / 2f), new Vector3(pt, h, hz - archZ1)));
                if (archTop < h)
                    boxes.Add(new ColliderBox(name + " above the arch", new Vector3(x, (archTop + h) / 2f, ArchCentreZ),
                        new Vector3(pt, h - archTop, ArchWidthM)));
                if (RailZ1 > RailZ0)
                {
                    float rh = RailHeightM + RailExtraM;
                    boxes.Add(new ColliderBox(name + " rail", new Vector3(x, rh / 2f, (RailZ0 + RailZ1) / 2f),
                        new Vector3(pt, rh, RailZ1 - RailZ0)));
                }
            }

            for (int i = 0; i < Props.Count; i++)
            {
                PropPlacement p = Props[i];
                float cap;
                if (p.Kind != PropKind.Prop || !ColliderProps.TryGetValue(p.Slug, out cap)) continue;
                Vector3 size;
                if (!sizes.TryGetValue(p.Slug, out size))
                {
                    errors.Add("no size for collider prop '" + p.Slug + "' in hub_props.json");
                    continue;
                }
                Vector3 s3 = Vector3.Scale(size, p.Scale);
                double yaw = p.YawDeg * Math.PI / 180.0;
                float c = (float)Math.Abs(Math.Cos(yaw)), sn = (float)Math.Abs(Math.Sin(yaw));
                float ex = s3.x * c + s3.z * sn, ez = s3.x * sn + s3.z * c;
                float height = cap > 0f ? Math.Min(cap, s3.y) : s3.y;
                boxes.Add(new ColliderBox(p.Slug + " #" + i, new Vector3(p.Position.x, p.Position.y + height / 2f, p.Position.z),
                    new Vector3(ex, height, ez)));
            }
            return boxes;
        }

        /// <summary>A board's outer frame margin on each side (build_hub_hall.py's frame), metres.</summary>
        public const float BoardFrameMarginM = 0.12f;

        /// <summary>
        /// Prop slug -> converted model size (x, y up, z; metres) from <c>Tools/hubart/hub_props.json</c>.
        /// </summary>
        public static Dictionary<string, Vector3> ParsePropSizes(string text, List<string> errors)
        {
            var sizes = new Dictionary<string, Vector3>(StringComparer.Ordinal);
            LevelJsonNode root;
            try
            {
                root = LevelJsonParser.ParseText(text);
            }
            catch (FormatException exception)
            {
                errors.Add("hub_props.json is not valid JSON: " + exception.Message);
                return sizes;
            }
            LevelJsonNode props = root != null ? root.Get("props") : null;
            for (int i = 0; props != null && i < props.Count; i++)
            {
                float[] v;
                string slug = props.At(i).GetString("slug", "");
                if (LevelJsonValues.TryNumbers(props.At(i).Get("size"), 3, out v)) sizes[slug] = new Vector3(v[0], v[1], v[2]);
                else errors.Add("hub_props.json '" + slug + "' needs size[3]");
            }
            return sizes;
        }

        /// <summary>
        /// The wall rectangles of this layout: <paramref name="openings"/> = each window model's
        /// opening (its model scaled to the window width); <paramref name="hung"/> = each prop
        /// hung on a wall (within 0.15 m of an inner face, its pivot above 0.3 m) and each wall
        /// board's frame, boards sharing a frameGroup merged into one frame. Props without a size
        /// are named in <paramref name="errors"/>.
        /// </summary>
        public void WallRects(Dictionary<string, Vector3> sizes, List<WallRect> hung, List<WallRect> openings,
            List<string> errors)
        {
            for (int i = 0; i < Props.Count; i++)
            {
                PropPlacement p = Props[i];
                if (p.Kind == PropKind.Beam) continue;
                Vector3 size;
                if (!sizes.TryGetValue(p.Slug, out size))
                {
                    errors.Add("no size for prop '" + p.Slug + "' in hub_props.json");
                    continue;
                }
                if (p.Kind == PropKind.Window)
                {
                    float k = size.x > 1e-4f ? p.FitWidth / size.x : 1f;
                    float u = p.Wall == "north" || p.Wall == "south" ? p.Position.x : p.Position.z;
                    openings.Add(new WallRect("window " + p.Wall + " @" + u.ToString("0.##"), p.Wall,
                        u - size.x * k / 2f, u + size.x * k / 2f, p.Position.y, p.Position.y + size.y * k));
                    continue;
                }
                if (p.Position.y < 0.3f) continue; // standing on the floor, not hung
                string wall = WallAt(InnerHalf, p.Position.x, p.Position.z, 0.15f);
                if (wall == null) continue;
                float yaw = Mathf.Repeat(p.YawDeg, 180f);
                float width = Math.Abs(yaw - 90f) < 1f ? size.z * p.Scale.z : size.x * p.Scale.x;
                float along = wall == "north" || wall == "south" ? p.Position.x : p.Position.z;
                hung.Add(new WallRect(p.Slug + " @" + along.ToString("0.##"), wall, along - width / 2f,
                    along + width / 2f, p.Position.y, p.Position.y + size.y * p.Scale.y));
            }

            var frames = new Dictionary<string, WallRect>(StringComparer.Ordinal);
            foreach (Board b in Boards.Values)
            {
                string wall = WallAt(InnerHalf, b.Center.x, b.Center.z, 0.3f);
                if (wall == null) continue;
                float along = wall == "north" || wall == "south" ? b.Center.x : b.Center.z;
                var r = new WallRect("board " + b.Id, wall, along - b.Size.x / 2f - BoardFrameMarginM,
                    along + b.Size.x / 2f + BoardFrameMarginM, b.Center.y - b.Size.y / 2f - BoardFrameMarginM,
                    b.Center.y + b.Size.y / 2f + BoardFrameMarginM);
                string group;
                string key = BoardFrameGroups.TryGetValue(b.Id, out group) ? "frame " + group : r.Label;
                WallRect have;
                if (frames.TryGetValue(key, out have))
                {
                    r = new WallRect(key, wall, Math.Min(have.U0, r.U0), Math.Max(have.U1, r.U1),
                        Math.Min(have.Y0, r.Y0), Math.Max(have.Y1, r.Y1));
                }
                else
                {
                    r.Label = key;
                }
                frames[key] = r;
            }
            hung.AddRange(frames.Values);
        }

        private static bool IsPowerOfTwo(int n)
        {
            return n > 0 && (n & (n - 1)) == 0;
        }

        /// <summary>The texture or sprite spec whose file is <paramref name="assetPath"/>, or null.</summary>
        public TextureSpec FindTextureByFile(string assetPath)
        {
            foreach (TextureSpec spec in Textures.Values)
            {
                if (string.Equals(spec.File, assetPath, StringComparison.Ordinal)) return spec;
            }
            return null;
        }

        /// <summary>Hub-local position of a board's canvas centre (the canvas plane, facing the reader).</summary>
        public Vector3 CanvasCenter(Board board)
        {
            return board.Point(0f, 0f, CanvasDepthM);
        }

        /// <summary>
        /// The empty the Blender script puts at a board's canvas centre; the assembler compares
        /// the imported anchor with <see cref="CanvasCenter"/> to catch an axis or scale error in
        /// the FBX (the board's frame would then not sit behind its canvas).
        /// </summary>
        public static string BoardAnchorName(string boardId)
        {
            return "Anchor_Board_" + boardId;
        }
    }
}
