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
Prints "[hub-fbx] anchors N of M within 2 cm" and exits 1 on any mismatch. The room mode also scans
every pair of triangles for coplanar overlaps (Z-fighting: same plane within 0.5 mm, normals within
1 degree the same way, over 1 cm2 shared; check_coplanar) and fails on any; --coplanar-all lists
every patch instead of the largest 40.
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


def triangulate(poly, verts):
    """Triangles (vertex index triples, winding kept) of one polygon: a fan for a triangle or quad,
    ear clipping for a bigger one (a fan across a concave outline, such as a star, would overlap
    itself)."""
    if len(poly) <= 4:
        return [(poly[0], poly[i], poly[i + 1]) for i in range(1, len(poly) - 1)]
    pts = [verts[i] for i in poly]
    nrm = [0.0, 0.0, 0.0]  # Newell normal: the plane the outline lies in
    for k in range(len(pts)):
        p, q = pts[k], pts[(k + 1) % len(pts)]
        nrm[0] += (p[1] - q[1]) * (p[2] + q[2])
        nrm[1] += (p[2] - q[2]) * (p[0] + q[0])
        nrm[2] += (p[0] - q[0]) * (p[1] + q[1])
    drop = max(range(3), key=lambda a: abs(nrm[a]))  # project along the dominant axis
    keep = [a for a in range(3) if a != drop]
    flat = [(p[keep[0]], p[keep[1]]) for p in pts]

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

    area2 = sum(cross(flat[0], flat[k], flat[k + 1]) for k in range(1, len(flat) - 1))
    sgn = 1.0 if area2 > 0 else -1.0
    order = list(range(len(poly)))
    out = []
    while len(order) > 3:
        for k in range(len(order)):
            i0, i1, i2 = order[k - 1], order[k], order[(k + 1) % len(order)]
            a, b, c = flat[i0], flat[i1], flat[i2]
            if sgn * cross(a, b, c) <= 1e-12:
                continue  # a reflex or flat corner is no ear
            if any(sgn * cross(a, b, flat[m]) > 0 and sgn * cross(b, c, flat[m]) > 0 and sgn * cross(c, a, flat[m]) > 0
                   for m in order if m not in (i0, i1, i2)):
                continue  # another corner lies inside
            out.append((poly[i0], poly[i1], poly[i2]))
            order.pop(k)
            break
        else:
            return out  # a degenerate outline: keep what was cut
    out.append((poly[order[0]], poly[order[1]], poly[order[2]]))
    return out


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
                tris += triangulate(poly, verts)
                poly = []
        out[models[uid]["name"]] = (verts, vuv if uv is not None else None, tris)
    return out


# Coplanar overlaps (Z-fighting): two faces on one plane, normals the same way, that cover the
# same patch of it are drawn on top of each other and flicker. Back-to-back faces (normals
# opposite) are not Z-fighting (only one of them faces the viewer) and are listed apart.
COPLANAR_ANGLE_DEG = 1.0
COPLANAR_DIST_M = 0.0005       # 0.5 mm between the two planes
COPLANAR_MIN_AREA_M2 = 1e-4    # 1 cm2 of overlap in the plane makes a cluster a failure
COPLANAR_MERGE_M = 0.02        # overlap patches closer than this belong to one cluster
COPLANAR_LIST_MAX = 40         # same-direction clusters printed in full


def _clip_triangles(p, q):
    """Area and polygon of the intersection of two 2D triangles (Sutherland-Hodgman, both CCW)."""
    out = p
    for k in range(3):
        a, b = q[k], q[(k + 1) % 3]
        ex, ey = b[0] - a[0], b[1] - a[1]
        inp, out = out, []
        if not inp:
            break
        for m in range(len(inp)):
            c, d = inp[m], inp[(m + 1) % len(inp)]
            sc = ex * (c[1] - a[1]) - ey * (c[0] - a[0])
            sd = ex * (d[1] - a[1]) - ey * (d[0] - a[0])
            if sc >= 0:
                out.append(c)
            if (sc >= 0) != (sd >= 0):
                t = sc / (sc - sd)
                out.append((c[0] + t * (d[0] - c[0]), c[1] + t * (d[1] - c[1])))
    if len(out) < 3:
        return 0.0, []
    area = 0.0
    for m in range(len(out)):
        c, d = out[m], out[(m + 1) % len(out)]
        area += c[0] * d[1] - d[0] * c[1]
    return abs(area) / 2.0, out


def coplanar_overlaps(meshes):
    """Every pair of triangles (of all meshes) whose planes coincide within COPLANAR_DIST_M and whose
    normals agree within COPLANAR_ANGLE_DEG, with the polygon they share in the plane. Returns
    (records, triangle count); a record is dict(kind 'same' | 'back', mats (a, b), area, n,
    lo, hi) with lo/hi the corners of the shared patch in hub-local Unity metres. Triangles are
    paired in numpy chunks, then the few candidates are clipped exactly."""
    import numpy as np
    names = sorted(meshes)
    tris, mat = [], []
    for mi, name in enumerate(names):
        verts, _, ts = meshes[name]
        if not ts:
            continue
        arr = np.array(verts, dtype=float)[np.array(ts)]
        tris.append(arr)
        mat += [mi] * len(arr)
    if not tris:
        return [], 0
    T = np.concatenate(tris)
    mat = np.array(mat)
    cr = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
    ln = np.linalg.norm(cr, axis=1)
    keep = ln > 2e-9  # triangle area over 1e-9 m2
    T, mat, cr, ln = T[keep], mat[keep], cr[keep], ln[keep]
    # The vertices are read in Unity's frame (x mirrored), which turns every winding round: the
    # outward normal of a face is minus the cross product of its corners.
    n = -cr / ln[:, None]
    lo, hi = T.min(axis=1), T.max(axis=1)
    count = len(T)
    cos_t = math.cos(math.radians(COPLANAR_ANGLE_DEG))
    found = []
    chunk = 120
    for s in range(0, count, chunk):
        e = min(count, s + chunk)
        ii, jj = np.nonzero(np.abs(n[s:e] @ n.T) >= cos_t)
        ii = ii + s
        sel = jj > ii
        ii, jj = ii[sel], jj[sel]
        if not len(ii):
            continue
        near = np.abs(np.einsum("pk,pk->p", n[ii], T[jj, 0] - T[ii, 0])) < COPLANAR_DIST_M
        ii, jj = ii[near], jj[near]
        if not len(ii):
            continue
        d_ij = np.abs(np.einsum("pk,pvk->pv", n[ii], T[jj] - T[ii, 0:1, :])).max(axis=1)
        d_ji = np.abs(np.einsum("pk,pvk->pv", n[jj], T[ii] - T[jj, 0:1, :])).max(axis=1)
        ok = (d_ij < COPLANAR_DIST_M) & (d_ji < COPLANAR_DIST_M)
        ii, jj = ii[ok], jj[ok]
        # shared extent: over 1 mm on at least two axes (an edge or corner touch is no overlap)
        span = np.minimum(hi[ii], hi[jj]) - np.maximum(lo[ii], lo[jj])
        ok = (span > 1e-3).sum(axis=1) >= 2
        for i, j in zip(ii[ok], jj[ok]):
            found.append((int(i), int(j)))
    records = []
    for i, j in found:
        ni = n[i]
        ref = np.array([1.0, 0.0, 0.0]) if abs(ni[0]) < 0.9 else np.array([0.0, 1.0, 0.0])
        u = np.cross(ni, ref)
        u /= np.linalg.norm(u)
        v = np.cross(ni, u)
        p0 = T[i, 0]

        def flat(tri):
            pts = [(float(np.dot(q - p0, u)), float(np.dot(q - p0, v))) for q in tri]
            if (pts[1][0] - pts[0][0]) * (pts[2][1] - pts[0][1]) - (pts[1][1] - pts[0][1]) * (pts[2][0] - pts[0][0]) < 0:
                pts = [pts[0], pts[2], pts[1]]
            return pts

        area, poly = _clip_triangles(flat(T[i]), flat(T[j]))
        if area < 1e-8:
            continue
        pts3 = np.array([p0 + u * x + v * y for x, y in poly])
        a, b = sorted((names[mat[i]], names[mat[j]]))
        records.append({"kind": "same" if float(ni @ n[j]) > 0 else "back", "mats": (a, b), "area": area,
                        "n": ni,
                        "lo": pts3.min(axis=0), "hi": pts3.max(axis=0)})
    return records, count


def coplanar_clusters(records):
    """The records merged into patches: same kind, same material pair, planes within 2 mm and
    parallel, shared areas within COPLANAR_MERGE_M of each other. Largest first."""
    import numpy as np
    groups = {}
    for r in records:
        groups.setdefault((r["kind"], r["mats"]), []).append(r)
    out = []
    for (kind, mats), rs in groups.items():
        k = len(rs)
        parent = list(range(k))

        def find(x):
            while parent[x] != x:
                parent[x] = parent[parent[x]]
                x = parent[x]
            return x

        lo = np.array([r["lo"] for r in rs])
        hi = np.array([r["hi"] for r in rs])
        nn = np.array([r["n"] for r in rs])
        for a in range(k):
            gap = np.maximum(lo[a + 1:] - hi[a], lo[a] - hi[a + 1:]).max(axis=1)
            par = np.abs(nn[a + 1:] @ nn[a]) > 0.999
            same_plane = np.abs(((lo[a + 1:] + hi[a + 1:]) / 2 - (lo[a] + hi[a]) / 2) @ nn[a]) < 0.002
            for b in np.nonzero((gap < COPLANAR_MERGE_M) & par & same_plane)[0]:
                parent[find(a)] = find(a + 1 + int(b))
        merged = {}
        for a in range(k):
            merged.setdefault(find(a), []).append(rs[a])
        for members in merged.values():
            out.append({"kind": kind, "mats": mats, "area": sum(m["area"] for m in members),
                        "pairs": len(members), "n": members[0]["n"],
                        "lo": np.min([m["lo"] for m in members], axis=0),
                        "hi": np.max([m["hi"] for m in members], axis=0)})
    out.sort(key=lambda c: -c["area"])
    return out


def check_coplanar(path, list_all=False):
    """Prints the coplanar-overlap report of a room model; returns False when a same-direction
    overlap of over COPLANAR_MIN_AREA_M2 remains."""
    records, count = coplanar_overlaps(read_meshes(path))
    clusters = coplanar_clusters(records)
    same = [c for c in clusters if c["kind"] == "same" and c["area"] >= COPLANAR_MIN_AREA_M2]
    back = [c for c in clusters if c["kind"] == "back"]

    def where(c):
        return "x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f" % (c["lo"][0], c["hi"][0], c["lo"][1], c["hi"][1], c["lo"][2], c["hi"][2])

    for c in same[:len(same) if list_all else COPLANAR_LIST_MAX]:
        print("[hub-fbx] coplanar OVERLAP %s x %s: %.1f cm2 in %d triangle pairs, normal (%.2f, %.2f, %.2f), %s" % (
            c["mats"][0], c["mats"][1], c["area"] * 1e4, c["pairs"], *c["n"], where(c)))
    if len(same) > COPLANAR_LIST_MAX and not list_all:
        print("[hub-fbx] coplanar ... and %d more" % (len(same) - COPLANAR_LIST_MAX))
    pairs = {}
    for c in back:
        a = pairs.setdefault(c["mats"], [0, 0.0])
        a[0] += 1
        a[1] += c["area"]
    for m, (k, area) in sorted(pairs.items(), key=lambda kv: -kv[1][1]):
        print("[hub-fbx] coplanar back-to-back (not Z-fighting) %s x %s: %d patches, %.1f cm2" % (m[0], m[1], k, area * 1e4))
    print("[hub-fbx] coplanar overlaps: %d same-direction patches over %.0f cm2 (%d triangles scanned, plane gap %.1f mm, normals %.0f deg, back-to-back %d patches not counted)" % (
        len(same), COPLANAR_MIN_AREA_M2 * 1e4, count, COPLANAR_DIST_M * 1e3, COPLANAR_ANGLE_DEG, len(back)))
    return not same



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

    ok = check_coplanar(path, "--coplanar-all" in argv) and ok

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
