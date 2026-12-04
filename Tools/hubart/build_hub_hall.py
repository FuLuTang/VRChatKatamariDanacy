"""Builds the hub hall (direction 1 "warm wood and paper", concept .work/hub_design_v2/dir1_panorama.png)
from hub_layout.json "hall" (layout B v2, owner 2026-11-23: left = versus, right = solo): three zones split by arched partitions, low wooden rails, timber
ceiling beams, arched windows, the versus area (8-player ready
ring, big screen), the solo area's bookshelf/sofa, the atrium's rug
and spawn star, and each board's frame + Anchor_Board_<id> (the assembler's contract, unchanged).

    blender -b --factory-startup --python Tools/hubart/build_hub_hall.py -- \
        [--layout <json>] [--fbx <path> | --no-fbx] [--preview-dir <dir>] [--samples 16] \
        [--blockout] [--tag A]
    blender -b --factory-startup --python Tools/hubart/build_hub_hall.py -- --backdrop-fbx <path>

--backdrop-fbx exports only the window backdrop (hub_layout.json "backdrop", geometry in
hub_backdrop.py) as its own model, HubBackdrop.fbx; the previews show it too.

--blockout renders every surface as clay grey (tinted per zone) for the layout review; without
it the surfaces' colours (and, in the previews, textures) are used. --layout lets a review
build read a proposal file (e.g. .work/hub_blender/hub_layout_proposalB.json); the default is
Tools/hubart/hub_layout.json. Same input, same output: no randomness.

Geometry helpers, axis mapping (u2b), materials, metre UVs, joining and the FBX export are in
hub_blender_parts.py (one implementation). Every mesh is named after a surface material so the
assembler's material mapping is unchanged. After exporting, check the file with verify_hub_fbx.py.
"""

import json
import math
import os
import sys

import bpy
import bmesh
from mathutils import Euler, Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hub_backdrop as B  # noqa: E402
import hub_blender_parts as R  # noqa: E402

ARGS = None


def args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = {"layout": R.LAYOUT_PATH, "fbx": R.DEFAULT_FBX, "fbx_on": True, "preview_dir": "",
           "samples": 16, "blockout": False, "tag": "A", "backdrop_fbx": ""}
    i = 0
    while i < len(argv):
        a = argv[i]
        if a in ("--layout", "--fbx", "--preview-dir", "--tag", "--backdrop-fbx"):
            out[{"--layout": "layout", "--fbx": "fbx", "--preview-dir": "preview_dir", "--tag": "tag",
                 "--backdrop-fbx": "backdrop_fbx"}[a]] = argv[i + 1]
            i += 1
        elif a == "--no-fbx":
            out["fbx_on"] = False
        elif a == "--samples":
            out["samples"] = int(argv[i + 1]); i += 1
        elif a == "--blockout":
            out["blockout"] = True
        i += 1
    return out


# ------------------------------------------------------------------ mesh helpers ---

def poly_prism(name, outline_xz, y0, y1, mat, bottom=True):
    """Vertical prism: a closed outline in Unity (x, z) from height y0 to y1 (Unity metres);
    bottom=False leaves out the underside (a prism standing on a floor)."""
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bot = [bm.verts.new(R.u2b((x, y0, z))) for x, z in outline_xz]
    top = [bm.verts.new(R.u2b((x, y1, z))) for x, z in outline_xz]
    if bottom:
        bm.faces.new(bot)
    bm.faces.new(top[::-1])
    n = len(outline_xz)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((bot[i], bot[j], top[j], top[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    return R.link(bpy.data.objects.new(name, me))


def disc(name, centre_xz, radius, y0, y1, mat, segments=40, bottom=True):
    pts = [(centre_xz[0] + radius * math.cos(2 * math.pi * k / segments),
            centre_xz[1] + radius * math.sin(2 * math.pi * k / segments)) for k in range(segments)]
    return poly_prism(name, pts, y0, y1, mat, bottom)


def arch_outline(width, spring, segments=12):
    """Opening outline in the wall plane (u across, v up), bottom at v=0: straight sides up to
    'spring', a semicircle of radius width/2 on top. Counter-clockwise."""
    r = width / 2
    pts = [(-r, 0.0), (r, 0.0), (r, spring)]
    for k in range(1, segments):
        a = math.pi * k / segments
        pts.append((r * math.cos(a), spring + r * math.sin(a)))
    pts.append((-r, spring))
    return pts


_DIRS = {"+x": (1, 0, 0), "-x": (-1, 0, 0), "+y": (0, 1, 0), "-y": (0, -1, 0), "+z": (0, 0, 1), "-z": (0, 0, -1)}


def drop_faces(ob, dirs):
    """Deletes the faces of an axis-aligned box whose outward normal (Unity axes, e.g. "+z") is in
    dirs: the faces that lie against a wall, a floor or the ceiling, or against a neighbouring box,
    where nobody sees them and they would share a plane with another face (Z-fighting, wasted
    lightmap texels)."""
    if not dirs:
        return ob
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    kill = []
    for f in bm.faces:
        n = f.normal  # Blender (bx, by, bz) is Unity (-bx, bz, -by)
        un = (-n.x, n.z, -n.y)
        for d in dirs:
            if sum(a * b for a, b in zip(un, _DIRS[d])) > 0.99:
                kill.append(f)
                break
    bmesh.ops.delete(bm, geom=kill, context="FACES")
    bm.to_mesh(ob.data)
    bm.free()
    return ob


def solid(name, size_u, center_u, mat, drop=()):
    """R.box without the faces listed in drop (see drop_faces)."""
    return drop_faces(R.box(name, size_u, center_u, mat), drop)


def wall_with_openings(name, axis, at, u_range, height, thickness, openings, mat, skip=()):
    """A straight wall slab with arched holes cut through it. axis 'x' = the wall runs along x at
    z = at (north/south); 'z' = it runs along z at x = at (west/east). openings: list of dicts
    (centre, width, sill, spring) in the wall's u (x or z) and height. skip names the closing faces
    to leave out ("u0", "u1", "top"): where the slab ends against another wall or the ceiling they
    are hidden and would share a plane with that wall's or the ceiling's face."""
    u0, u1 = u_range
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()

    def P(u, v, d):
        return R.u2b((u, v, at + d) if axis == "x" else (at + d, v, u))

    half = thickness / 2
    doors = sorted([o for o in openings if o["sill"] <= 1e-3], key=lambda o: o["centre"])
    holes_spec = [o for o in openings if o["sill"] > 1e-3]
    # Outer outline (u, v), counter-clockwise; a door is a notch in its bottom edge.
    outline = [(u0, 0.0)]
    for o in doors:
        pts = arch_outline(o["width"], o["spring"])
        notch = [pts[0]] + list(reversed(pts[2:])) + [pts[1]]
        outline += [(o["centre"] + du, dv) for du, dv in notch]
    outline += [(u1, 0.0), (u1, height), (u0, height)]
    for side in (-half, half):
        outer = [bm.verts.new(P(u, v, side)) for u, v in outline]
        holes = []
        for o in holes_spec:
            pts = [(o["centre"] + du, o["sill"] + dv) for du, dv in arch_outline(o["width"], o["spring"] - o["sill"])]
            holes.append([bm.verts.new(P(u, v, side)) for u, v in pts])
        edges = []
        for loop in [outer] + holes:
            for i in range(len(loop)):
                edges.append(bm.edges.new((loop[i], loop[(i + 1) % len(loop)])))
        bmesh.ops.triangle_fill(bm, use_beauty=True, use_dissolve=False, edges=edges)
    # Remove any faces the fill put inside a window hole.
    for f in list(bm.faces):
        c = f.calc_center_median()
        u, v = (-c.x, c.z) if axis == "x" else (-c.y, c.z)
        for o in holes_spec:
            du, dv = u - o["centre"], v - o["sill"]
            r, s_ = o["width"] / 2, o["spring"] - o["sill"]
            if (abs(du) < r - 1e-4 and 1e-4 < dv < s_ + 1e-4) or (dv >= s_ and du * du + (dv - s_) ** 2 < (r - 1e-4) ** 2):
                bm.faces.remove(f)
                break
    # Reveals (inner sides of every opening; a door has no bottom).
    for o in openings:
        door = o["sill"] <= 1e-3
        pts = [(o["centre"] + du, o["sill"] + dv) for du, dv in arch_outline(o["width"], o["spring"] - o["sill"])]
        a = [bm.verts.new(P(u, v, -half)) for u, v in pts]
        b = [bm.verts.new(P(u, v, half)) for u, v in pts]
        for i in range(len(pts)):
            if door and i == 0:
                continue
            j = (i + 1) % len(pts)
            bm.faces.new((a[i], a[j], b[j], b[i]))
    closing = []
    for key, ((ua, va), (ub, vb)) in (("u0", ((u0, 0), (u0, height))), ("u1", ((u1, 0), (u1, height))),
                                      ("top", ((u0, height), (u1, height)))):
        closing.append((key, bm.faces.new((bm.verts.new(P(ua, va, -half)), bm.verts.new(P(ub, vb, -half)),
                                           bm.verts.new(P(ub, vb, half)), bm.verts.new(P(ua, va, half))))))
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)  # while the slab is still closed
    bmesh.ops.delete(bm, geom=[f for key, f in closing if key in skip and f.is_valid], context="FACES")
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    return R.link(bpy.data.objects.new(name, me))


def window_frame(name, axis, at, o, inward, mat, bar=0.07):
    """Wooden frame + one mullion + two transoms inside an arched opening; inward = +1/-1 sets
    which side of the wall the frame sits (flush with the inner face)."""
    w, h = o["width"], o["spring"] - o["sill"]
    parts = []
    t = 0.06
    d = inward * 0.1

    def B(nm, uc, vc, su, sv):
        size = [su, sv, t] if axis == "x" else [t, sv, su]
        centre = [uc, vc, at + d] if axis == "x" else [at + d, vc, uc]
        parts.append(R.box(nm, size, centre, mat))

    B(name + "_Mullion", o["centre"], o["sill"] + (h + w / 2) / 2, bar, h + w / 2)
    for k, f in enumerate((0.35, 0.7)):
        B(name + "_Transom%d" % k, o["centre"], o["sill"] + h * f, w, bar)
    B(name + "_Sill", o["centre"], o["sill"] - 0.04, w + 0.2, 0.08)
    return parts


# ------------------------------------------------------------------------- build ---

def build_hall(layout, M):
    h = layout["hall"]
    W2, D2 = h["innerHalf"]
    H = h["wallHeightM"]
    T = h["wallThicknessM"]
    px = h["partitions"]["x"]

    # ---- floors (inset 1 cm above the placement floor slab at y=0) ----
    zones = h["zones"]  # floor surface per side: left (x < partition 0), atrium, right
    # The faces against the walls, and against the next slab (under the threshold), are hidden:
    # they are left out.
    solid("Floor_Left", [px[0] + W2, 0.02, 2 * D2], [(-W2 + px[0]) / 2, 0.021, 0], M[zones["left"]],
          drop=("-x", "+x", "-z", "+z"))
    solid("Floor_Atrium", [px[1] - px[0], 0.02, 2 * D2], [(px[0] + px[1]) / 2, 0.021, 0], M[zones["atrium"]],
          drop=("-x", "+x", "-z", "+z"))
    solid("Floor_Right", [W2 - px[1], 0.02, 2 * D2], [(px[1] + W2) / 2, 0.021, 0], M[zones["right"]],
          drop=("-x", "+x", "-z", "+z"))
    # Threshold strips under the partitions (their ends stand against the north and south walls).
    for k, x in enumerate(px):
        solid("Threshold%d" % k, [h["partitions"]["thicknessM"] + 0.1, 0.03, 2 * D2], [x, 0.025, 0], M["Hub_Walnut"],
              drop=("-z", "+z"))

    # ---- outer walls with windows ----
    by_wall = {"north": [], "south": [], "west": [], "east": []}
    for o in h["windows"]:
        o = dict(o)
        if o.get("prop"):
            # The opening is the window prop's outline: its width, and an arch whose straight
            # sides end where the prop's round head starts (head radius = width / 2).
            pw, ph = prop_size(o["prop"])[:2]
            k = o["width"] / pw
            o["spring"] = o["sill"] + ph * k - o["width"] / 2
            o["scale"] = k
        by_wall[o["wall"]].append(o)
    walls = wall_frames(h)
    for wname, (axis, at, urange, inward) in walls.items():
        # The top stands under the ceiling slab; the west and east walls end against the north and
        # south walls.
        wall_with_openings("Wall_" + wname, axis, at, urange, H, T, by_wall[wname], M["Hub_WallPlaster"],
                           skip=("top",) if axis == "x" else ("top", "u0", "u1"))
        # skirting + chair rail on the inner face (broken where a window sill is low); it runs
        # between the inner wall faces, the west and east ones stop at the north and south skirts
        inner = at + inward * (T / 2 + 0.02)
        s0, s1 = (-W2, W2) if axis == "x" else (-D2 + 0.04, D2 - 0.04)
        length = s1 - s0
        mid = (s0 + s1) / 2
        size = [length, 0.16, 0.04] if axis == "x" else [0.04, 0.16, length]
        centre = [mid, 0.08, inner] if axis == "x" else [inner, 0.08, mid]
        back = {"north": "+z", "south": "-z", "west": "-x", "east": "+x"}[wname]  # against the wall
        ends = ("-x", "+x") if axis == "x" else ()  # the north and south pieces end at the side walls
        solid("Skirt_" + wname, size, centre, M["Hub_Walnut"], drop=(back, "-y") + ends)
        for k, o in enumerate(by_wall[wname]):
            if o.get("prop"):
                # The window model stands in the wall's middle, facing into the room.
                pos = [o["centre"], o["sill"], at] if axis == "x" else [at, o["sill"], o["centre"]]
                yaw = {"north": 180.0, "south": 0.0, "west": 90.0, "east": -90.0}[wname]
                place_prop(o["prop"], pos, yaw, o["scale"], "Win_%s%d" % (wname, k))
            else:
                window_frame("Win_%s%d" % (wname, k), axis, at, o, inward, M["Hub_Walnut"])
    wainscot(h, M)

    # Cornice
    # (the west and east pieces stop at the north and south ones; top and back are hidden)
    for k, (sz, c, back) in enumerate((([2 * W2, 0.14, 0.12], [0, H - 0.07, D2 - 0.06], "+z"),
                                       ([2 * W2, 0.14, 0.12], [0, H - 0.07, -D2 + 0.06], "-z"),
                                       ([0.12, 0.14, 2 * D2 - 0.24], [-W2 + 0.06, H - 0.07, 0], "-x"),
                                       ([0.12, 0.14, 2 * D2 - 0.24], [W2 - 0.06, H - 0.07, 0], "+x"))):
        solid("Cornice%d" % k, sz, c, M["Hub_Oat"], drop=("+y", back) + (("-x", "+x") if k < 2 else ()))

    # ---- partitions with one big arch each + low rail in front ----
    part = h["partitions"]
    arch = dict(part["arch"])
    arch["sill"] = 0.0
    arch["spring"] = arch["spring"]
    for k, x in enumerate(px):
        wall_with_openings("Partition%d" % k, "z", x, (-D2, D2), H, part["thicknessM"],
                           [{"centre": arch["centre"], "width": arch["width"], "sill": 0.0,
                             "spring": arch["spring"]}], M["Hub_WallPlaster"], skip=("u0", "u1", "top"))
        # arch trim (walnut band around the opening, both faces)
        r = arch["width"] / 2
        trim = []
        for side in (-1, 1):
            xs = x + side * (part["thicknessM"] / 2 + 0.02)
            for s in (-1, 1):
                solid("ArchPost%d_%d_%d" % (k, side, s), [0.04, arch["spring"], 0.16],
                      [xs, arch["spring"] / 2, arch["centre"] + s * (r + 0.08)], M["Hub_Walnut"],
                      drop=("+x" if side < 0 else "-x",))  # the face against the partition
        # low rail: posts + top rail + boards
        z0, z1 = part["railZ"]
        rh = part["railHeightM"]
        # (between the posts: it would share their side faces if it ran into them)
        R.box("Rail%d_Top" % k, [0.14, 0.08, z1 - z0 - 0.14], [x, rh, (z0 + z1) / 2], M["Hub_FrameWood"])
        R.box("Rail%d_Board" % k, [0.06, rh - 0.15, z1 - z0 - 0.1], [x, (rh - 0.15) / 2 + 0.05, (z0 + z1) / 2], M["Hub_FrameWood"])
        for s, z in enumerate((z0, z1)):
            R.box("Rail%d_Post%d" % (k, s), [0.14, rh + 0.06, 0.14], [x, (rh + 0.06) / 2, z], M["Hub_Walnut"])

    # ---- white ceiling + single beams (owner 2026-11-26) ----
    R.box("Ceiling", [2 * W2 + 2 * T, 0.08, 2 * D2 + 2 * T], [0, H + 0.04, 0],
          M.get("Hub_CeilingPlaster", M["Hub_WallPlaster"]))
    bm_ = h["beams"]
    sx, sy = bm_.get("crossSectionScale", [1.0, 1.0])
    bw, _, bl = prop_size(bm_["prop"])
    for k, x in enumerate(bm_["x"]):
        # the 3 m beam stretched to the inner depth, bottom at bottomY (the Unity assembler
        # places the same beams from the same fields: HubRoomLayout.ParseHall)
        place_prop(bm_["prop"], [x, bm_["bottomY"], 0.0], 0.0, [sx, sy, (2 * D2) / bl], "Beam%d" % k)
    # ---- spawn inlay (ours) ----
    sp = layout["spawnLocal"]
    disc("Spawn_Inlay", [sp[0], sp[2]], 0.7, 0.031, 0.04, M["Hub_Walnut"], 40, bottom=False)
    star = drop_faces(R.star_mesh("Spawn_Star", 0.5, 0.22, M["Hub_Gold"]), ("-y",))  # it stands on the inlay
    star.location = R.u2b([sp[0], 0.04, sp[2]])

    # ---- props (own models with their own materials, kept outside HubRoomArt.fbx) ----
    for k, e in enumerate(h.get("props", [])):
        place_prop(e["slug"], e["pos"], e.get("yawDeg", 0.0), e.get("scale", 1.0), "Prop%02d_%s" % (k, e["slug"]))


PROPS_DIR = os.path.join(R.REPO, "VRChatKatamariDanacyUnity", "Assets", "VRC_Katamari", "Art", "Hub", "Props")
with open(os.path.join(R.HERE, "hub_props.json"), encoding="utf-8") as _fh:
    PROP_RECORDS = json.load(_fh)["props"]
PROP_COLL = None
_PROP_CACHE = {}


def prop_source(slug):
    """The prop's imported objects (hidden library copy), imported once from its FBX."""
    if slug in _PROP_CACHE:
        return _PROP_CACHE[slug]
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=os.path.join(PROPS_DIR, slug, slug + ".fbx"),
                             colors_type="LINEAR")  # vertex colours hold data (the lamp's bulb), as exported
    obs = [o for o in bpy.data.objects if o not in before and o.type == "MESH"]
    for o in bpy.data.objects:
        if o not in before:
            for c in list(o.users_collection):
                c.objects.unlink(o)
    src = obs[0]
    records = {r["name"]: r for p in PROP_RECORDS if p["slug"] == slug for r in p.get("materials", [])}
    for m in src.data.materials:
        rec = records.get(m.name.split(".")[0]) if m is not None else None
        if rec is not None and rec.get("shader"):
            R.preview_hub_shader(m, rec)  # the hub shader's look (lamp shade, window glass)
        R.cull_back_faces(m)  # drawn as in Unity: front faces only
    # Bake the importer's object transform (axis conversion, unit scale) into the mesh with
    # Blender's own Mesh.transform, so the source sits in Blender world axes with an identity
    # matrix and a copy only needs location / yaw / scale.
    src.data = src.data.copy()
    src.data.transform(src.matrix_world)
    src.matrix_world = Matrix.Identity(4)
    mesh = src.data
    # Unity-space size (Blender (bx, by, bz) is Unity (-bx, bz, -by)).
    xs = [v.co.x for v in mesh.vertices]
    ys = [v.co.y for v in mesh.vertices]
    zs = [v.co.z for v in mesh.vertices]
    _PROP_CACHE[slug] = (src, max(xs) - min(xs), max(zs) - min(zs), max(ys) - min(ys))
    return _PROP_CACHE[slug]


def prop_size(slug):
    """Unity-axis size (x, y, z) of a prop in metres."""
    _, x, y, z = prop_source(slug)
    return x, y, z


def place_prop(slug, pos_u, yaw_deg, scale, name):
    """A linked copy of the prop at Unity pos (bottom centre), turned yaw degrees about Unity +Y,
    scaled (a number, or Unity [x, y, z]). Unity yaw about +Y is Blender -yaw about +Z."""
    src = prop_source(slug)[0]
    ob = src.copy()
    ob.name = name
    PROP_COLL.objects.link(ob)
    sx, sy, sz = (scale, scale, scale) if not isinstance(scale, (list, tuple)) else scale
    ob.rotation_mode = "XYZ"
    ob.rotation_euler = (0.0, 0.0, -math.radians(yaw_deg))
    ob.scale = (sx, sz, sy)  # Unity x, z, y -> Blender x, y, z
    ob.location = R.u2b(pos_u)
    return ob


def wainscot(h, M):
    """The wood wainscot (hall.wainscot, owner 2026-11-27): a band heightM tall on each outer
    wall's inner face and on both faces of each partition, with a walnut cap rail on top. It runs
    unbroken along the outer walls (window sills sit above the cap) and stops at each arch and its
    trim posts. The skirting (0.04 deep) stays in front of it."""
    ws = h.get("wainscot")
    if not ws:
        return
    W2, D2 = h["innerHalf"]
    hh, dd, ch, cd = ws["heightM"], ws["depthM"], ws["capHeightM"], ws["capDepthM"]
    wood, cap = M["Hub_Wainscot"], M["Hub_Walnut"]

    def band(name, axis, face, inward, u0, u1, trim0=False, trim1=False):
        # axis "x": runs along x on the plane z = face; inward = +1/-1 towards the room. A trimmed
        # end stops one band depth short, where it meets the band of the wall across (that band's
        # face is the end's plane). The back (on the wall) and the bottom (in the floor) are
        # left out.
        for part, (height, depth, y) in (("", (hh, dd, hh / 2)), ("_Cap", (ch, cd, hh + ch / 2))):
            a0, a1 = u0 + (depth if trim0 else 0.0), u1 - (depth if trim1 else 0.0)
            length = a1 - a0
            mid = (a0 + a1) / 2
            off = face + inward * depth / 2
            size = [length, height, depth] if axis == "x" else [depth, height, length]
            centre = [mid, y, off] if axis == "x" else [off, y, mid]
            back = ("+z" if inward < 0 else "-z") if axis == "x" else ("+x" if inward < 0 else "-x")
            ends = ("-x", "+x") if name in ("north", "south") else ()  # against the side walls
            solid("Wainscot_" + name + part, size, centre, wood if not part else cap, drop=(back, "-y") + ends)

    band("north", "x", D2, -1, -W2, W2)
    band("south", "x", -D2, 1, -W2, W2)
    band("west", "z", -W2, 1, -D2, D2, True, True)
    band("east", "z", W2, -1, -D2, D2, True, True)
    part = h["partitions"]
    arch = part["arch"]
    r = arch["width"] / 2
    gap0, gap1 = arch["centre"] - r - 0.16, arch["centre"] + r + 0.16  # the opening and its trim posts
    for k, x in enumerate(part["x"]):
        for side in (-1, 1):
            face = x + side * part["thicknessM"] / 2
            for seg, (u0, u1) in enumerate(((-D2, gap0), (gap1, D2))):
                if u1 - u0 > 0.05:
                    band("P%d_%d_%d" % (k, side + 1, seg), "z", face, side, u0, u1, seg == 0, seg == 1)


def wall_frames(h):
    """Each outer wall: (axis it runs along, its centre line's coordinate, its span, the sign
    pointing into the room), in hub-local Unity axes."""
    W2, D2 = h["innerHalf"]
    T = h["wallThicknessM"]
    return {
        "north": ("x", D2 + T / 2, (-W2 - T, W2 + T), -1),
        "south": ("x", -D2 - T / 2, (-W2 - T, W2 + T), 1),
        "west": ("z", -W2 - T / 2, (-D2, D2), 1),
        "east": ("z", W2 + T / 2, (-D2, D2), -1),
    }


def build_backdrop(layout, M):
    """The window backdrop (layout["backdrop"], hub_backdrop.py) in its own collection and root
    (HubBackdrop.fbx, not the room model: the room model is an input of the baked lighting, the
    backdrop is not): one mesh per view and layer, named Backdrop_<view>_<layer>."""
    import numpy as np
    spec = layout["backdrop"]
    h = layout["hall"]
    coll = bpy.data.collections.new("HubBackdrop")
    bpy.context.scene.collection.children.link(coll)
    root = bpy.data.objects.new(spec["rootName"], None)
    coll.objects.link(root)
    outer = h["innerHalf"][1] + h["wallThicknessM"] + 0.05
    outer_x = h["innerHalf"][0] + h["wallThicknessM"] + 0.05

    def inside(p):  # within the hall's outer wall faces (plus 5 cm)
        return abs(p[2]) < outer and abs(p[0]) < outer_x

    pictures = {}

    def image_array(path, channel):
        img = bpy.data.images.load(path, check_existing=True)
        img.colorspace_settings.name = "Non-Color"
        w, hh = img.size
        a = np.array(img.pixels[:], dtype=np.float32).reshape(hh, w, img.channels)[::-1]  # rows top to bottom
        return a[..., channel]

    tex = {t["name"]: t["file"] for t in layout["textures"]}
    surf = {e["name"]: e for e in layout["surfaces"]}
    total = 0
    for view in spec["views"]:
        for use in view["layers"]:
            layer = spec["layers"][use["layer"]]
            name = "Backdrop_%s_%s" % (view["name"], use["layer"])
            if layer["kind"] == "arc":
                verts, faces, uvs = B.arc(view, layer, use)
                info = "arc r %.0f m, %d faces" % (layer["radiusM"], len(faces))
            else:
                key = layer["surface"]
                if key not in pictures:
                    pic = os.path.join(R.REPO, "VRChatKatamariDanacyUnity", tex[surf[key]["texture"]])
                    pictures[key] = (image_array(pic, 3), image_array(os.path.join(R.REPO, layer["depthMap"]), 0))
                verts, faces, uvs, stats = B.depth_mesh(view, layer, use, pictures[key][0], pictures[key][1], inside, np)
                info = "depth mesh %s" % json.dumps(stats)
            me = bpy.data.meshes.new(name)
            me.from_pydata([tuple(R.u2b(v)) for v in verts], [], [tuple(f) for f in faces])
            me.update()
            uvl = me.uv_layers.new(name="UVMap")
            for poly in me.polygons:
                for li in poly.loop_indices:
                    uvl.data[li].uv = uvs[me.loops[li].vertex_index]
            me.materials.append(M[layer["surface"]])
            ob = bpy.data.objects.new(name, me)
            coll.objects.link(ob)
            ob.parent = root
            total += sum(len(p.vertices) - 2 for p in me.polygons)
            print("[hubhall] backdrop %s: %s" % (name, info), flush=True)
    print("[hubhall] backdrop: %d meshes, %d triangles" % (len(coll.objects) - 1, total), flush=True)
    return coll


def build_boards(layout, M):
    """Board frames + stands + Anchor_Board_<id> (the assembler's contract: one anchor per board at its canvas centre).
    A board's "mount" is "legs" (default: two posts to the floor), "wall" (hung, no posts) or
    "easel" (a free-standing A-frame, the atrium chalkboard)."""
    for b in layout["boards"]:
        w, h = b["size"]
        screen = b["frame"] == "Hub_Slate"
        margin = 0.08 if screen else 0.24
        frame = R.rounded_panel("Board%s_Frame" % b["id"], w + margin, h + margin, 0.10,
                                0.06 if screen else 0.22, M[b["frame"]], R.ROOT)
        R.place_on_board(frame, b, 0, 0, 0.0)
        R.empty("Anchor_Board_%s" % b["id"], b, 0, 0, layout["canvasDepthM"], w, h, R.ROOT)
        mount = b.get("mount", "legs")
        if mount == "wall":
            continue
        if mount == "easel":
            bottom = b["center"][1] - h / 2
            top = b["center"][1] + h / 2
            for side in (-1, 1):
                for lean in (0.0, 0.55):  # front pair under the frame, back pair leaning away
                    p0 = R.board_point(b, side * (w / 2 - 0.08), top - b["center"][1], -0.06)
                    p1 = R.board_point(b, side * (w / 2 - 0.02), -b["center"][1], -0.06 - lean)
                    mid = (p0 + p1) / 2
                    length = (p1 - p0).length
                    leg = R.box("Board%s_Easel%d%d" % (b["id"], side + 1, int(lean > 0)), [0.06, length, 0.06],
                                [0, 0, 0], M["Hub_Walnut"])
                    leg.location = R.u2b([mid.x, mid.y, mid.z])
                    d = R.u2b([p1.x - p0.x, p1.y - p0.y, p1.z - p0.z]).normalized()
                    leg.rotation_euler = d.to_track_quat("Z", "Y").to_euler()
            R.box("Board%s_Tray" % b["id"], [w * 0.9, 0.04, 0.08], [0, 0, 0], M["Hub_Walnut"]).location = \
                R.u2b(list(R.board_point(b, 0, -h / 2 - 0.08, 0.08)))
            continue
        for side in (-1, 1):
            leg = R.box("Board%s_Leg%s" % (b["id"], "L" if side < 0 else "R"),
                        [0.12, b["center"][1] - h / 2, 0.12], [0, 0, 0], M["Hub_Walnut"], bevel=0.02)
            p = R.board_point(b, side * (w / 2 - 0.4), 0, -0.02)
            leg.location = R.u2b([p.x, (b["center"][1] - h / 2) / 2, p.z])


ZONE_CLAY = {"Hub_RugFelt": (0.62, 0.70, 0.58), "Hub_FloorWood": (0.78, 0.68, 0.55), "Hub_Terrazzo": (0.80, 0.80, 0.78),
             "Hub_Gold": (0.85, 0.72, 0.30), "Hub_Slate": (0.25, 0.26, 0.24),
             "Hub_Walnut": (0.52, 0.44, 0.38), "Hub_FrameWood": (0.62, 0.55, 0.47),
             "Hub_Sage": (0.50, 0.62, 0.46), "Hub_Oat": (0.80, 0.76, 0.66), "Hub_Paper": (0.90, 0.87, 0.80)}


def make_materials(layout, blockout):
    M = {}
    for e in layout["surfaces"]:
        if blockout:
            rgb = ZONE_CLAY.get(e["name"], (0.86, 0.85, 0.82))
            M[e["name"]] = R.material(e["name"], R.srgb_to_linear(rgb), rough=0.9)
        else:
            M[e["name"]] = R.material(e["name"], R.srgb_to_linear(e["rgb"]), rough=1.0 - e.get("smoothness", 0.2))
    return M


def preview_boards(layout):
    for b in layout["boards"]:
        w, h = b["size"]
        dark = b.get("face") == "Hub_Slate" or b["frame"] == "Hub_Slate"
        mat = R.material("Preview_Board_" + ("dark" if dark else "light"),
                         R.srgb_to_linear((0.25, 0.26, 0.24) if dark else (0.93, 0.9, 0.84)), rough=0.9)
        face = R.rounded_panel("PreviewPanel_%s" % b["id"], w, h, 0.002, 0.16, mat, None)
        R.COLL.objects.unlink(face)
        bpy.context.scene.collection.objects.link(face)
        face.parent = None
        R.place_on_board(face, b, 0, 0, layout["canvasDepthM"])


def setup_lights(layout):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.eevee.taa_render_samples = ARGS["samples"]
    for k in ("use_gtao", "use_soft_shadows"):
        if hasattr(scene.eevee, k):
            setattr(scene.eevee, k, True)
    scene.view_settings.view_transform = "Standard"
    world = scene.world or bpy.data.worlds.new("World")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.95, 0.91, 0.85, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.9
    sun = bpy.data.objects.new("PreviewSun", bpy.data.lights.new("PreviewSun", "SUN"))
    sun.data.energy = 2.5
    sun.data.color = (1.0, 0.91, 0.80)  # ~4500 K warm daylight
    sun.rotation_euler = Euler((math.radians(55), 0, math.radians(160)))
    scene.collection.objects.link(sun)
    for k, (x, y, z) in enumerate(layout["hall"]["pendants"]):
        pt = bpy.data.objects.new("PreviewPendant%d" % k, bpy.data.lights.new("PP%d" % k, "POINT"))
        pt.data.energy = 250
        pt.data.color = (1.0, 0.84, 0.66)  # ~3300 K paper lamp
        pt.data.shadow_soft_size = 0.4
        pt.location = R.u2b([x, y - 0.1, z])
        scene.collection.objects.link(pt)


def hide_for_cutaway(names):
    for ob in R.COLL.objects:
        if any(ob.name.startswith(n) for n in names):
            ob.hide_render = True


def stage(name):
    print("[hubhall] stage " + name, flush=True)


def preview_reflection_probes(layout):
    """Previews only: one EEVEE reflection cubemap per zone where Unity has its baked reflection
    probe (HubLightmapBakeMenu.CreateReflectionProbes: the zone's middle at 1.6 m, a box the size of
    the zone), baked into the light cache, so the window glass reflects the room as in Unity
    (owner 2026-12-04: judge the glass aslant). Without it EEVEE reflects only the world colour."""
    h = layout["hall"]
    hx, hz = h["innerHalf"]
    height = h["wallHeightM"]
    edges = sorted([-hx, hx] + list(h["partitions"]["x"]))
    scene = bpy.context.scene
    for i in range(len(edges) - 1):
        x0, x1 = edges[i], edges[i + 1]
        bpy.ops.object.lightprobe_add(type="CUBEMAP", location=R.u2b([(x0 + x1) / 2, 1.6, 0.0]))
        probe = bpy.context.active_object
        probe.name = "PreviewReflection%d" % i
        probe.data.influence_type = "BOX"
        probe.data.influence_distance = 1.0
        # a box probe's influence is influence_distance x its object scale (half extents), Blender axes
        probe.scale = ((x1 - x0) / 2, hz, height / 2)
        probe.location = R.u2b([(x0 + x1) / 2, height / 2, 0.0])
        probe.data.falloff = 0.05
        probe.data.use_custom_parallax = False
    scene.eevee.gi_cubemap_resolution = "128"
    bpy.ops.scene.light_cache_bake()
    print("[hubhall] preview reflection cubemaps: %d baked" % (len(edges) - 1), flush=True)


def main():
    global ARGS
    ARGS = args()
    with open(ARGS["layout"], encoding="utf-8") as fh:
        layout = json.load(fh)
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    R.check_handedness()
    R.COLL = bpy.data.collections.new("HubRoomArt")
    bpy.context.scene.collection.children.link(R.COLL)
    global PROP_COLL
    PROP_COLL = bpy.data.collections.new("HubProps")
    bpy.context.scene.collection.children.link(PROP_COLL)
    R.ROOT = bpy.data.objects.new(layout["model"]["rootName"], None)
    R.COLL.objects.link(R.ROOT)
    M = make_materials(layout, ARGS["blockout"])
    stage("materials")
    if ARGS["backdrop_fbx"]:
        # Only the window backdrop (HubBackdrop.fbx); the room model is left as it is.
        R.export_fbx(ARGS["backdrop_fbx"], build_backdrop(layout, M))
        return
    build_hall(layout, M)
    stage("hall")
    build_boards(layout, M)
    stage("boards")
    R.metre_uvs()
    stage("uvs")
    objs = [o for o in R.COLL.objects if o.type == "MESH"]
    stage("count %d objects" % len(objs))
    tris = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in objs)
    meshes = len(objs)
    prop_tris = sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in PROP_COLL.objects if o.type == "MESH")
    prop_mats = sorted({m.name for o in PROP_COLL.objects if o.type == "MESH" for m in o.data.materials if m})
    print("[hubhall] props: instances=%d tris=%d materials=%d" % (len(PROP_COLL.objects), prop_tris, len(prop_mats)))
    print("[hubhall] layout=%s meshes=%d tris=%d materials=%d" % (os.path.basename(ARGS["layout"]), meshes, tris, len(R.MATERIALS)))
    if ARGS["fbx_on"]:
        R.join_by_material()
        print("[hubhall] joined into %d mesh objects" % sum(1 for o in R.COLL.objects if o.type == "MESH"))
        R.lightmap_uvs()
        worst = max((R.lightmap_uv_overlap(o) or 0.0, o.name) for o in R.COLL.objects if o.type == "MESH")
        print("[hubhall] lightmap UVs: worst overlap %.4f (%s)" % worst)
        if worst[0] > 0.005:
            raise SystemExit("[hubhall] lightmap UVs overlap on %s: %.3f of its texels" % (worst[1], worst[0]))
        R.export_fbx(ARGS["fbx"])
    if ARGS["preview_dir"]:
        d = ARGS["preview_dir"]
        os.makedirs(d, exist_ok=True)
        backdrop = build_backdrop(layout, M)  # previews only: not part of the room model
        setup_lights(layout)
        if not ARGS["blockout"]:
            R.preview_textures(layout)
        preview_boards(layout)
        tag = ARGS["tag"]
        # Concept-like cutaway: south wall, its backdrops and the ceiling hidden, camera high in the south.
        south_boards = [b["id"] for b in layout["boards"] if b["center"][2] < -3.5]
        for ob in backdrop.objects:
            ob.hide_render = "_South" in ob.name
        hide_for_cutaway(["Wall_south", "Win_south", "Skirt_south", "Wainscot_south", "Ceiling", "Cornice1"]
                         + ["Board%s_" % i for i in south_boards])
        for ob in PROP_COLL.objects:
            if ob.name.startswith("Win_south") or (ob.location.y > 3.2 and "pendant" not in ob.name):
                ob.hide_render = True
        for i in south_boards:
            ob = bpy.data.objects.get("PreviewPanel_%s" % i)
            if ob is not None:
                ob.hide_render = True
        R.render(os.path.join(d, "hall_%s_panorama.png" % tag), [0, 5.2, -11.5], [0, 1.2, 0.6], 16, 0,
                 res=(2172, 724))
        for ob in list(R.COLL.objects) + list(PROP_COLL.objects) + [o for o in bpy.data.objects if o.name.startswith("PreviewPanel_")]:
            ob.hide_render = False
        sp = layout["spawnLocal"]
        # The north view pitches ~13 degrees down (a standing player glancing at the room), so the
        # rug in front of the spawn is in frame; the side views stay level.
        for view, look in (("spawn", [sp[0], 0.45, sp[2] + 5]), ("spawn_west", [sp[0] - 5, 1.4, sp[2]]),
                           ("spawn_east", [sp[0] + 5, 1.4, sp[2]]), ("spawn_south", [sp[0], 1.5, sp[2] - 5])):
            R.render(os.path.join(d, "hall_%s_%s.png" % (tag, view)), [sp[0], 1.6, sp[2]], look, 14, 0,
                     res=(1600, 900))
        # Inside each side area (the partitions hide them from the panorama): the versus area
        # looking north from its south benches, the solo area looking north-east from its middle.
        R.render(os.path.join(d, "hall_%s_versus_north.png" % tag), [-5.6, 1.6, -3.2], [-5.6, 1.4, 3.5], 14, 0,
                 res=(1600, 900))
        R.render(os.path.join(d, "hall_%s_solo_east.png" % tag), [3.9, 1.6, -2.6], [7.8, 1.3, 1.2], 14, 0,
                 res=(1600, 900))
        # Close looks at what the owner flagged (2026-11-29, 2026-11-30): the oak bench under the
        # north windows, a potted aspidistra, the bookcase and its top, the versus area (no benches,
        # no podium) and its partition rail. (The pendant shade is judged on its own, under
        # room-level light: this preview's lights blow it out.)
        for view, cam, look, lens in (("oak_bench", [0.9, 1.3, 2.0], [0.0, 0.35, 3.6], 24),
                                      ("aspidistra", [1.0, 1.4, 2.6], [1.35, 0.5, 3.5], 24),
                                      ("bookcase", [4.4, 1.6, 1.4], [4.1, 1.2, 3.7], 24),
                                      ("bookcase_top", [4.0, 2.9, 2.3], [4.0, 2.5, 3.66], 28),
                                      ("versus_overview", [-3.6, 1.7, -3.4], [-6.8, 0.8, 2.0], 20),
                                      ("versus_partition", [-4.2, 1.3, -1.6], [-3.2, 0.8, -2.3], 28)):
            R.render(os.path.join(d, "hall_%s_%s.png" % (tag, view)), cam, look, lens, 0, res=(1200, 900))
        for ob in backdrop.objects:
            ob.hide_render = False
        preview_reflection_probes(layout)
        # The window backdrop at eye height: 1 m and 3 m (0.5 m aside) inside the middle north
        # window, the atrium's middle, the solo area's south window from 1 m and from the far
        # corner of the solo area, and the versus area's high windows looking up.
        hz = layout["hall"]["innerHalf"][1]
        for view, cam, look in (("window_1m", [0.0, 1.6, hz - 1], [0.0, 1.6, hz + 2.0]),
                                ("window_oblique", [1.0, 1.6, hz - 1], [0.0, 1.6, hz]),
                                ("window_3m", [0.5, 1.6, hz - 3], [0.0, 1.6, hz + 2.0]),
                                ("atrium_centre", [0.0, 1.6, 0.0], [0.0, 1.6, hz + 2.0]),
                                ("solo_window_1m", [5.6, 1.6, -hz + 1], [5.6, 1.6, -hz - 2.0]),
                                ("solo_window_oblique", [7.5, 1.6, 1.5], [4.6, 1.6, -hz - 2.0]),
                                ("versus_high_windows", [-5.6, 1.6, -2.0], [-5.6, 3.6, -hz - 2.0])):
            R.render(os.path.join(d, "hall_%s_%s.png" % (tag, view)), cam, look, 22, 0, res=(1200, 900))


if __name__ == "__main__":
    main()
