"""Independent check of HubRoomArt.fbx: reads the FBX nodes directly (no Blender import),
composes each Anchor_* node's world transform the way the FBX SDK does, converts it to Unity's
frame the way Unity's importer does, and compares it with hub_layout.json.

    source ~/tools/blender-env.sh
    $BLENDER $BLENDER_FLAGS --python Tools/hubart/verify_hub_fbx.py -- [path/to/HubRoomArt.fbx]

Only Blender's bundled FBX *parser* (io_scene_fbx.parse_fbx, a plain binary reader) is used,
so this does not share code with the exporter it checks. Conversions, stated so a reader can
check them:
  * FBX node world = parent world @ T(Lcl Translation) @ R(Lcl Rotation, XYZ order: Rz Ry Rx)
    @ S(Lcl Scaling); no Pre/Post rotation or pivots are written by the exporter (checked).
  * GlobalSettings must say Up=+Y, Front=+Z, Coord=+X and UnitScaleFactor=100 (1 unit = 1 m);
    Unity then imports a point (x, y, z) as (-x, y, z) metres (right- to left-handed).
Also reports the bounds of all mesh vertices in Unity space and checks them against the hall in
hub_layout.json (outer walls, wall height + ceiling slab); the room model carries no window
backdrop.

    ... verify_hub_fbx.py -- path/to/HubBackdrop.fbx --backdrop

checks the window backdrop model against hub_layout.json "backdrop" instead (verify_backdrop_model).
Prints "[hub-fbx] anchors N of M within 2 cm" and exits 1 on any mismatch.
"""

import json
import math
import os
import sys

sys.path.insert(0, os.path.join(os.environ.get("BLENDER_SYSTEM_SCRIPTS", ""), "addons"))
from io_scene_fbx import parse_fbx  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
DEFAULT_FBX = os.path.join(REPO, "VRChatKatamariDanacyUnity", "Assets", "VRC_Katamari", "Art",
                           "Hub", "HubRoomArt.fbx")
TOL = 0.02


def child(e, name):
    for c in e.elems:
        if c.id == name:
            return c
    return None


def props70(e):
    out = {}
    p = child(e, b"Properties70")
    if p is None:
        return out
    for q in p.elems:
        key = q.props[0].decode()
        out[key] = q.props[4:]
    return out


def matmul(a, b):
    return [[sum(a[i][k] * b[k][j] for k in range(4)) for j in range(4)] for i in range(4)]


def trs(t, r, s):
    rx, ry, rz = (math.radians(v) for v in r)
    cx, sx, cy, sy, cz, sz = math.cos(rx), math.sin(rx), math.cos(ry), math.sin(ry), math.cos(rz), math.sin(rz)
    Rx = [[1, 0, 0], [0, cx, -sx], [0, sx, cx]]
    Ry = [[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]]
    Rz = [[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]]
    m3 = lambda a, b: [[sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)] for i in range(3)]
    R = m3(Rz, m3(Ry, Rx))
    return [[R[0][0] * s[0], R[0][1] * s[1], R[0][2] * s[2], t[0]],
            [R[1][0] * s[0], R[1][1] * s[1], R[1][2] * s[2], t[1]],
            [R[2][0] * s[0], R[2][1] * s[1], R[2][2] * s[2], t[2]],
            [0, 0, 0, 1]]


def apply(m, p):
    return [m[i][0] * p[0] + m[i][1] * p[1] + m[i][2] * p[2] + m[i][3] for i in range(3)]


def board_point(board, x, y, depth):
    yaw = math.radians(board["yawDeg"])
    right = (math.cos(yaw), 0.0, -math.sin(yaw))
    toward = (-math.sin(yaw), 0.0, -math.cos(yaw))
    c = board["center"]
    return [c[i] + right[i] * x + (1.0 if i == 1 else 0.0) * y + toward[i] * depth for i in range(3)]


def expected_anchors(layout):
    """One Anchor_Board_<id> per board, at the board centre, canvasDepthM towards the reader."""
    return {"Anchor_Board_" + b["id"]: board_point(b, 0.0, 0.0, layout["canvasDepthM"])
            for b in layout["boards"]}


# The hub's centre in the world (HubAssembler.HubCenterPosition): the boards' island distances
# are measured in world space.
HUB_CENTRE = (1200.0, 0.0, 0.0)
# Every point of a backdrop stays this far from every island's play area and spawn: the islands'
# cameras clip at 1000 m (IslandMath), plus a margin.
ISLAND_CLEARANCE_M = 1050.0
# An island without a placement document (a hand-built lab) is taken as its spawn +- this.
UNKNOWN_ISLAND_HALF_M = 100.0


def island_boxes():
    """(id, (x0, x1, z0, z1), spawn) in world metres for every level of hub_levels.json: the play
    area from its placement document's level.bounds plus the island offset, else spawn +- 100 m."""
    repo = os.path.dirname(os.path.dirname(HERE))
    with open(os.path.join(repo, "Docs", "Design", "StoryMode", "hub_levels.json"), encoding="utf-8") as fh:
        levels = json.load(fh)["levels"]
    out = []
    for lv in levels:
        ox, _, oz = lv.get("island", {}).get("offset", [0, 0, 0])
        sp = lv.get("spawn", {}).get("center", [0, 0, 0])
        box = None
        folder = os.path.join(repo, "Docs", "Design", "Levels", lv["id"])
        for root, _, files in os.walk(folder):
            for name in ("placement.json", "placement.v2.json"):
                if name in files and box is None:
                    with open(os.path.join(root, name), encoding="utf-8") as fh:
                        b = json.load(fh).get("level", {}).get("bounds")
                    if b:
                        box = (b[0][0] + ox, b[1][0] + ox, b[0][1] + oz, b[1][1] + oz)
        spawn = (sp[0] + ox, sp[1], sp[2] + oz)
        if box is None:
            r = UNKNOWN_ISLAND_HALF_M
            box = (spawn[0] - r, spawn[0] + r, spawn[2] - r, spawn[2] + r)
        out.append((lv["id"], box, spawn))
    return out


def nearest_island(points):
    """(distance, island id) of the island play area or spawn nearest to any of the hub-local points."""
    worst = None
    for lid, (x0, x1, z0, z1), spawn in island_boxes():
        for v in points:
            p = (v[0] + HUB_CENTRE[0], v[1] + HUB_CENTRE[1], v[2] + HUB_CENTRE[2])
            dx = max(x0 - p[0], 0, p[0] - x1)
            dz = max(z0 - p[2], 0, p[2] - z1)
            d = min(math.hypot(dx, dz), math.dist(p, spawn))
            if worst is None or d < worst[0]:
                worst = (d, lid)
    return worst


def read_meshes(path):
    """{mesh object name: (world vertices in Unity metres, per-vertex UV or None, triangles)} of
    an FBX, read with the plain parser (no Blender import)."""
    root, _ = parse_fbx.parse(path)
    models, geoms, mesh_of = {}, {}, {}
    for e in child(root, b"Objects").elems:
        name = e.props[1].split(b"\x00")[0].decode()
        if e.id == b"Model":
            p = props70(e)
            models[e.props[0]] = {"name": name, "m": trs(p.get("Lcl Translation", (0, 0, 0))[:3],
                                                         p.get("Lcl Rotation", (0, 0, 0))[:3],
                                                         p.get("Lcl Scaling", (1, 1, 1))[:3]), "parent": 0}
        elif e.id == b"Geometry":
            v = child(e, b"Vertices")
            pv = child(e, b"PolygonVertexIndex")
            uv_layer = child(e, b"LayerElementUV")
            uv = uvi = None
            if uv_layer is not None:
                uv = list(child(uv_layer, b"UV").props[0])
                idx = child(uv_layer, b"UVIndex")
                uvi = list(idx.props[0]) if idx is not None else None
            geoms[e.props[0]] = (list(v.props[0]) if v is not None else [], list(pv.props[0]) if pv is not None else [], uv, uvi)
    for c in child(root, b"Connections").elems:
        if c.props[0] != b"OO":
            continue
        src, dst = c.props[1], c.props[2]
        if src in models and dst in models:
            models[src]["parent"] = dst
        elif src in geoms and dst in models:
            mesh_of[dst] = src

    def world(uid):
        m = models[uid]["m"]
        p = models[uid]["parent"]
        while p in models:
            m = matmul(models[p]["m"], m)
            p = models[p]["parent"]
        return m

    out = {}
    for uid, gid in mesh_of.items():
        w = world(uid)
        v, pv, uv, uvi = geoms[gid]
        verts = [(-q[0], q[1], q[2]) for q in (apply(w, v[k:k + 3]) for k in range(0, len(v), 3))]
        vuv = [None] * len(verts)
        tris, poly = [], []
        for n, raw in enumerate(pv):
            vi = raw if raw >= 0 else ~raw
            poly.append(vi)
            if uv is not None:
                j = uvi[n] if uvi is not None else n
                if vuv[vi] is None:
                    vuv[vi] = (uv[2 * j], uv[2 * j + 1])
            if raw < 0:
                tris += [(poly[0], poly[i], poly[i + 1]) for i in range(1, len(poly) - 1)]
                poly = []
        out[models[uid]["name"]] = (verts, vuv if uv is not None else None, tris)
    return out


def view_frame(view):
    """(centre, forward, right) in Unity axes; the same facing words as hub_layout.json."""
    f, r = {"north": ((0, 0, 1), (1, 0, 0)), "south": ((0, 0, -1), (-1, 0, 0)),
            "east": ((1, 0, 0), (0, 0, -1)), "west": ((-1, 0, 0), (0, 0, 1))}[view["facing"]]
    return view["centre"], f, r


def ray_of(view, p):
    """(angle right of forward in degrees, horizontal distance) of p from the view's centre."""
    c, f, r = view_frame(view)
    dx, dz = p[0] - c[0], p[2] - c[2]
    fwd = dx * f[0] + dz * f[2]
    side = dx * r[0] + dz * r[2]
    return math.degrees(math.atan2(side, fwd)), math.hypot(dx, dz)


def check_layer(view, layer, use, verts, uvs):
    """Problems of one exported backdrop layer against hub_layout.json (independent of
    hub_backdrop.py): an arc stands at its radius over +-halfDeg and carries the picture at its
    own aspect (u per metre along the arc = v per metre up = 1 / picture size); a depth mesh keeps
    every vertex on the ray of its texel and outside the hall."""
    bad = []
    eye = view["centre"][1]
    r0 = layer["radiusM"]
    pic_w = r0 * math.radians(2 * layer["pictureHalfDeg"])
    pic_h = pic_w / layer["pictureAspect"]
    half = min(use.get("halfDeg", layer["pictureHalfDeg"]), layer["pictureHalfDeg"])
    rays = [ray_of(view, p) for p in verts]
    angles = [a for a, _ in rays]
    # an arc covers its whole range; a depth mesh may end earlier where its faces would lie
    # inside the hall (dropped: nobody sees them)
    short = layer["kind"] == "arc" and max(angles) - min(angles) < 2 * half - 1.2
    if min(angles) < -half - 0.6 or max(angles) > half + 0.6 or short:
        bad.append("spans %.1f..%.1f deg, layout +-%.1f" % (min(angles), max(angles), half))
    if uvs is None or any(t is None for t in uvs):
        return bad + ["no UVs"]
    if layer["kind"] == "arc":
        if any(abs(d - r0) > 0.05 for _, d in rays):
            bad.append("not on its %.0f m arc (%.2f..%.2f m)" % (r0, min(d for _, d in rays), max(d for _, d in rays)))
        # the picture's left edge sits at -pictureHalfDeg and its top row anchorRow above anchorY
        top = layer["anchorY"] + layer["anchorRow"] * pic_h
        su = max(abs((math.radians(a + layer["pictureHalfDeg"]) * r0) / pic_w - t[0]) for a, t in zip(angles, uvs))
        sv = max(abs((p[1] - (top - pic_h)) / pic_h - t[1]) for p, t in zip(verts, uvs))
        if su > 2e-3 or sv > 2e-3:
            bad.append("picture placed or stretched off the layout (u off by %.4f, v by %.4f)" % (su, sv))
    else:
        foot = layer["footRow"]
        worst_a = worst_y = 0.0
        band = layer.get("columns")
        for (a, d), p, t in zip(rays, verts, uvs):
            raw = (a + layer["pictureHalfDeg"]) / (2 * layer["pictureHalfDeg"])
            if band:  # the band mirrored back and forth: fold the angle's column into it
                period = band[1] - band[0]
                k, f = divmod(raw - band[0], period)
                raw = band[0] + (f if int(k) % 2 == 0 else period - f)
            worst_a = max(worst_a, abs(raw - t[0]) * 2 * layer["pictureHalfDeg"])
            yc = eye + (p[1] - eye) * r0 / max(d, 1e-6)  # height where the ray meets the picture's cylinder
            worst_y = max(worst_y, abs(yc - (foot - (1 - t[1])) * pic_h))
        if worst_a > 0.6 or worst_y > 0.06:
            bad.append("a vertex left its texel's ray (angle off %.2f deg, height off %.3f m)" % (worst_a, worst_y))
        lo, hi = 2.0, layer["behindWallM"][1] + 0.1
        if any(not (lo <= d <= hi) for _, d in rays):
            bad.append("depth outside %.1f..%.1f m (%.2f..%.2f)" % (lo, hi, min(d for _, d in rays), max(d for _, d in rays)))
    return bad


def verify_backdrop_model(path, layout):
    """HubBackdrop.fbx against hub_layout.json "backdrop": every view's layers exported once
    (Backdrop_<view>_<layer>) and right (check_layer), nothing else in the model, no vertex
    inside the hall's outer walls, and every point of every face over ISLAND_CLEARANCE_M from
    every island."""
    spec = layout["backdrop"]
    hall = layout["hall"]
    meshes = read_meshes(path)
    ok = True
    want = set()
    points = []
    hx = hall["innerHalf"][0] + hall["wallThicknessM"]
    hz = hall["innerHalf"][1] + hall["wallThicknessM"]
    for view in spec["views"]:
        for use in view["layers"]:
            layer = spec["layers"][use["layer"]]
            name = "Backdrop_%s_%s" % (view["name"], use["layer"])
            want.add(name)
            if name not in meshes:
                print("[hub-fbx] %s missing" % name)
                ok = False
                continue
            verts, uvs, tris = meshes[name]
            bad = check_layer(view, layer, use, verts, uvs)
            if any(abs(p[0]) < hx and abs(p[2]) < hz for p in verts):
                bad.append("a vertex inside the hall's outer walls")
            print("[hub-fbx] %s: %s, %d vertices, %d triangles%s" % (
                name, layer["kind"], len(verts), len(tris), "" if not bad else " -- " + "; ".join(bad)))
            ok = ok and not bad
            # the faces' corners, edge midpoints and centres (distance to an island is not
            # linear across a face)
            for a, b, c in tris:
                pa, pb, pc = verts[a], verts[b], verts[c]
                points += [pa, tuple((pa[i] + pb[i]) / 2 for i in range(3)), tuple((pa[i] + pb[i] + pc[i]) / 3 for i in range(3))]
    extra = sorted(n for n in meshes if n not in want)
    if extra:
        print("[hub-fbx] meshes not in the layout: %s" % ", ".join(extra))
        ok = False
    tri_total = sum(len(meshes[n][2]) for n in want if n in meshes)
    print("[hub-fbx] backdrop meshes %d of %d, %d triangles" % (len(want & set(meshes)), len(want), tri_total))
    near = nearest_island(points)
    print("[hub-fbx] nearest island to the backdrop: %.1f m (%s), needs over %.0f m (%d points)" % (
        near[0], near[1], ISLAND_CLEARANCE_M, len(points)))
    if near[0] <= ISLAND_CLEARANCE_M:
        ok = False
    print("[hub-fbx] RESULT " + ("PASS" if ok else "FAIL"))


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    path = argv[0] if argv else DEFAULT_FBX
    with open(os.path.join(HERE, "hub_layout.json"), encoding="utf-8") as fh:
        layout = json.load(fh)
    if "--backdrop" in argv:
        verify_backdrop_model(path, layout)
        return
    root, _ = parse_fbx.parse(path)

    gs = props70(child(root, b"GlobalSettings"))
    axes = tuple(int(gs[k][0]) for k in ("UpAxis", "UpAxisSign", "FrontAxis", "FrontAxisSign",
                                         "CoordAxis", "CoordAxisSign"))
    unit = float(gs["UnitScaleFactor"][0])
    print("[hub-fbx] GlobalSettings up/front/coord=%s unitScale=%s" % (axes, unit))
    ok = axes == (1, 1, 2, 1, 0, 1) and abs(unit - 100.0) < 1e-6

    models = {}
    geoms = {}
    lightmap_bad = []
    for e in child(root, b"Objects").elems:
        name = e.props[1].split(b"\x00")[0].decode()
        if e.id == b"Model":
            p = props70(e)
            for bad in ("PreRotation", "PostRotation", "RotationPivot", "ScalingPivot",
                        "RotationOffset", "ScalingOffset", "GeometricTranslation",
                        "GeometricRotation", "GeometricScaling"):
                if bad in p and any(abs(v) > 1e-9 for v in p[bad][:3]):
                    if not (bad == "GeometricScaling" and all(abs(v - 1) < 1e-9 for v in p[bad][:3])):
                        print("[hub-fbx] unexpected %s on %s: %s" % (bad, name, p[bad]))
                        ok = False
            ro = p.get("RotationOrder", [0])[0]
            if ro not in (0,):
                print("[hub-fbx] rotation order %s on %s" % (ro, name))
                ok = False
            models[e.props[0]] = {
                "name": name,
                "m": trs(p.get("Lcl Translation", (0, 0, 0))[:3], p.get("Lcl Rotation", (0, 0, 0))[:3],
                         p.get("Lcl Scaling", (1, 1, 1))[:3]),
                "parent": 0}
        elif e.id == b"Geometry":
            v = child(e, b"Vertices")
            geoms[e.props[0]] = list(v.props[0]) if v is not None else []
            # The lightmap layer: the second UV set, named UVLightmap, inside 0-1 (Unity's uv2).
            uvs = [u for u in e.elems if u.id == b"LayerElementUV"]
            names = [child(u, b"Name").props[0].decode() if child(u, b"Name") is not None else "" for u in uvs]
            if len(uvs) < 2 or names[1] != "UVLightmap":
                lightmap_bad.append("%s (uv sets %s)" % (name, names))
            else:
                vals = list(child(uvs[1], b"UV").props[0])
                if vals and (min(vals) < -1e-4 or max(vals) > 1 + 1e-4):
                    lightmap_bad.append("%s (UVLightmap outside 0-1)" % name)

    mesh_of = {}
    for c in child(root, b"Connections").elems:
        if c.props[0] != b"OO":
            continue
        src, dst = c.props[1], c.props[2]
        if src in models and dst in models:
            models[src]["parent"] = dst
        elif src in geoms and dst in models:
            mesh_of[dst] = src

    def world(uid):
        m = models[uid]["m"]
        p = models[uid]["parent"]
        while p in models:
            m = matmul(models[p]["m"], m)
            p = models[p]["parent"]
        return m

    to_unity = lambda q: [-q[0], q[1], q[2]]

    lo = [1e9] * 3
    hi = [-1e9] * 3
    for uid, gid in mesh_of.items():
        w = world(uid)
        v = geoms[gid]
        if "Backdrop" in models[uid]["name"]:
            print("[hub-fbx] %s: the window backdrop belongs in HubBackdrop.fbx, not the room model" % models[uid]["name"])
            ok = False
        for k in range(0, len(v), 3):
            q = to_unity(apply(w, v[k:k + 3]))
            for i in range(3):
                lo[i] = min(lo[i], q[i])
                hi[i] = max(hi[i], q[i])
    print("[hub-fbx] meshes=%d room bounds min=(%.2f, %.2f, %.2f) max=(%.2f, %.2f, %.2f)" % (
        len(mesh_of), lo[0], lo[1], lo[2], hi[0], hi[1], hi[2]))
    hall = layout["hall"]
    hx, hz = hall["innerHalf"]
    t = hall["wallThicknessM"]
    got = (-lo[0], hi[0], -lo[2], hi[2], hi[1], lo[1])
    want = (hx + t, hx + t, hz + t, hz + t, hall["wallHeightM"] + 0.08, 0.0)
    print("[hub-fbx] room extent -x/+x/-z/+z/top/bottom got (%s) expected (%s)" % (
        ", ".join("%.2f" % v for v in got), ", ".join("%.2f" % v for v in want)))
    if any(abs(g - w) > 0.15 for g, w in zip(got, want)):
        print("[hub-fbx] room bounds are not the hall's (walls, ceiling)")
        ok = False

    want = expected_anchors(layout)
    by_name = {m["name"]: uid for uid, m in models.items()}
    good = 0
    first = None
    for name, p in sorted(want.items()):
        uid = by_name.get(name)
        if uid is None:
            first = first or (name + " missing")
            continue
        got = to_unity(apply(world(uid), [0, 0, 0]))
        d = math.dist(got, p)
        if d <= TOL:
            good += 1
        elif first is None:
            first = "%s at (%.3f, %.3f, %.3f), layout (%.3f, %.3f, %.3f)" % (name, *got, *p)
    extra = sorted(n for n in by_name if n.startswith("Anchor_") and n not in want)
    print("[hub-fbx] anchors %d of %d within %d cm%s" % (good, len(want), int(TOL * 100),
                                                         "" if first is None else "; first bad: " + first))
    if extra:
        print("[hub-fbx] anchors not in the layout: %s" % ", ".join(extra))
    ok = ok and good == len(want) and not extra
    sample = "Anchor_Board_Levels"
    if sample in by_name:
        print("[hub-fbx] %s unity=(%.3f, %.3f, %.3f) layout=(%.3f, %.3f, %.3f)" % (
            sample, *to_unity(apply(world(by_name[sample]), [0, 0, 0])), *want[sample]))
    print("[hub-fbx] RESULT " + ("PASS" if ok else "FAIL"))
    sys.exit(0 if ok else 1)


main()
