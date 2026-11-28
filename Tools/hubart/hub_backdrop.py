"""The hub's window backdrop as geometry (Blender side of hub_layout.json "backdrop").

Every view is a projection centre C (eye height, 2 m inside a wall with windows) looking out
through that wall. Its layers are built so that, seen from C, each shows its picture exactly as
drawn; seen from anywhere else in the room the layers part by their real distances:

- arc: a vertical cylinder arc about C. The picture spans +-pictureHalfDeg along the arc and is
  as tall as that arc length / pictureAspect, so it is never stretched; its row anchorRow (from the
  top) stands at height anchorY. The board covers +-halfDeg of the view (at most the picture's)
  and from bottomDeg to topDeg of elevation seen from C (default: the picture's own edges).
- depthMesh: the near picture (low wall, lawn, trees) on a cylinder of radiusM about C, every
  vertex pushed along its ray from C to the texel's depth: the lawn below footRow lies on the
  ground (exact geometry), the wall stands at radiusM, the texels above it take the depth map
  fitted to the lawn (depth_backdrop.md R4). "columns" [c0, c1] keeps only that band of the
  picture (e.g. the plain wall between the tree groups), mirrored back and forth sideways.

Pure geometry: (verts in hub-local Unity metres, faces, uvs) per layer; build_hub_hall.py turns
them into Blender meshes and verify_hub_fbx.py recomputes the arcs to check the export.
"""

import math

UP_Y = 1  # Unity axis index of "up"


def frame(view):
    """(centre, forward, right) of a view, Unity axes: forward points out of the room."""
    c = view["centre"]
    f, r = {"north": ((0.0, 0.0, 1.0), (1.0, 0.0, 0.0)), "south": ((0.0, 0.0, -1.0), (-1.0, 0.0, 0.0)),
            "east": ((1.0, 0.0, 0.0), (0.0, 0.0, -1.0)), "west": ((-1.0, 0.0, 0.0), (0.0, 0.0, 1.0))}[view["facing"]]
    return c, f, r


def ray_point(view, angle_deg, rho, y):
    """The point at horizontal distance rho from the view's centre, angle_deg to the right of its
    forward direction, at height y."""
    c, f, r = frame(view)
    a = math.radians(angle_deg)
    s, k = math.sin(a), math.cos(a)
    return (c[0] + rho * (s * r[0] + k * f[0]), y, c[2] + rho * (s * r[2] + k * f[2]))


def picture_u(layer, angle_deg):
    """The picture column (0..1) shown at angle_deg: the whole picture spans +-pictureHalfDeg; a
    layer with "columns" [c0, c1] shows only that band of it, mirrored back and forth at the same
    pixels per degree (the plain wall and lawn between the tree groups, continued sideways)."""
    raw = (angle_deg + layer["pictureHalfDeg"]) / (2 * layer["pictureHalfDeg"])
    band = layer.get("columns")
    if not band:
        return raw
    c0, c1 = band
    t = raw - c0
    period = c1 - c0
    k = math.floor(t / period)
    f = t - k * period
    return c0 + (f if k % 2 == 0 else period - f)


def picture_height(layer):
    """Metres the picture spans vertically on its arc: arc length / aspect (no stretch)."""
    return layer["radiusM"] * math.radians(2 * layer["pictureHalfDeg"]) / layer["pictureAspect"]


def arc_extent(view, layer, use):
    """(half angle, bottom y, top y, picture top y, picture height) of an arc layer in a view."""
    eye = view["centre"][UP_Y]
    r = layer["radiusM"]
    pic_h = picture_height(layer)
    pic_top = layer["anchorY"] + layer["anchorRow"] * pic_h
    half = min(use.get("halfDeg", layer["pictureHalfDeg"]), layer["pictureHalfDeg"])
    bottom_deg = use.get("bottomDeg", layer.get("bottomDeg"))
    top_deg = use.get("topDeg", layer.get("topDeg"))
    y0 = eye + r * math.tan(math.radians(bottom_deg)) if bottom_deg is not None else pic_top - pic_h
    y1 = eye + r * math.tan(math.radians(top_deg)) if top_deg is not None else pic_top
    return half, y0, y1, pic_top, pic_h


def arc(view, layer, use, step_deg=5.0):
    """A vertical cylinder arc about the view's centre: (verts, faces, uvs). u runs left to right
    seen from the room, v up; v leaves 0..1 where the board reaches past the picture (the clamped
    texture repeats its edge rows there)."""
    half, y0, y1, pic_top, pic_h = arc_extent(view, layer, use)
    n = max(1, int(math.ceil(2 * half / step_deg)))
    verts, uvs, faces = [], [], []
    for i in range(n + 1):
        a = -half + 2 * half * i / n
        u = (a + layer["pictureHalfDeg"]) / (2 * layer["pictureHalfDeg"])
        for y in (y0, y1):
            verts.append(ray_point(view, a, layer["radiusM"], y))
            uvs.append((u, (y - (pic_top - pic_h)) / pic_h))
    for i in range(n):
        k = 2 * i
        faces.append((k, k + 2, k + 3, k + 1))
    return verts, faces, uvs


def depth_mesh(view, layer, use, picture_alpha, depth, outer_face, np):
    """The near layer as a camera-projection depth mesh about the view's centre.

    picture_alpha: the picture's alpha and depth: the depth map, both float arrays with rows top
    to bottom (values 0..1; the alpha is sampled onto the depth map's grid); outer_face(p) -> True
    when p lies inside the hall's outer wall face (those triangles are dropped). Returns
    (verts, faces, uvs, stats)."""
    H, W = depth.shape
    r0 = layer["radiusM"]
    eye = view["centre"][UP_Y]
    pic_h = picture_height(layer)
    px_m = H / pic_h
    foot = layer["footRow"] * H
    wall_top = layer["wallTopRow"] * H
    near, far = layer["behindWallM"]
    rows = np.arange(H, dtype=np.float64)[:, None] * np.ones((1, W))
    cols = np.ones((H, 1)) * np.arange(W, dtype=np.float64)[None, :]
    ah, aw = picture_alpha.shape
    alpha = picture_alpha[np.rint(rows / (H - 1) * (ah - 1)).astype(int), np.rint(cols / (W - 1) * (aw - 1)).astype(int)]
    opaque = alpha > 0.5
    y_cyl = (foot - rows) / px_m
    rho = np.full((H, W), np.nan)
    lawn = (rows > foot) & opaque
    rho[lawn] = r0 * eye / (eye - y_cyl[lawn])
    wall = (rows >= wall_top) & (rows <= foot) & opaque
    rho[wall] = r0
    fit = lawn & (rows > foot + 5)
    a, b = np.polyfit(depth[fit], rho[fit], 1)
    rms = float(np.sqrt(((rho[fit] - (a * depth[fit] + b)) ** 2).mean()))
    above = (rows < wall_top) & opaque
    rho[above] = np.clip(a * depth[above] + b, near, far)
    # transparent texels: the depth of the nearest opaque texel below in the same column (no
    # sheet pulled out to the sky); none below -> the wall's distance
    flipped = rho[::-1]
    valid = ~np.isnan(flipped)
    idx = np.where(valid, np.arange(H)[:, None], -1)
    np.maximum.accumulate(idx, axis=0, out=idx)
    filled = np.where(idx >= 0, flipped[np.clip(idx, 0, H - 1), np.arange(W)[None, :]], r0)
    rho = filled[::-1]

    step_above, step_wall, step_lawn = layer["gridRows"]
    row_list = sorted(set(list(range(0, int(wall_top), step_above)) + list(range(int(wall_top), int(foot) + 1, step_wall))
                          + [int(round(foot))] + list(range(int(foot) + step_lawn, H, step_lawn)) + [H - 1]))
    half = min(use.get("halfDeg", layer["pictureHalfDeg"]), layer["pictureHalfDeg"])
    n_cols = max(1, int(round(2 * half / layer["gridDeg"])))
    angles = [-half + 2 * half * i / n_cols for i in range(n_cols + 1)]
    verts, uvs, vrho, valpha, vray = [], [], [], [], []

    def point(ang, yc, d):
        return ray_point(view, ang, d, eye + (yc - eye) * d / r0)

    for r in row_list:
        yc = (foot - r) / px_m
        for ang in angles:
            u = picture_u(layer, ang)
            c = int(round(u * (W - 1)))
            d = float(rho[r, c])
            verts.append(point(ang, yc, d))
            vray.append((ang, yc))
            uvs.append((u, 1.0 - r / (H - 1)))
            vrho.append(d)
            valpha.append(float(alpha[r, c]))
    nc = len(angles)
    faces = []
    dropped = {"transparent": 0, "inside": 0, "flattened": 0}
    for i in range(len(row_list) - 1):
        for j in range(nc - 1):
            a0 = i * nc + j
            for tri in ((a0, a0 + nc, a0 + 1), (a0 + 1, a0 + nc, a0 + nc + 1)):
                if max(valpha[k] for k in tri) < 0.02:
                    dropped["transparent"] += 1
                    continue
                if any(outer_face(verts[k]) for k in tri):
                    dropped["inside"] += 1
                    continue
                rs = [vrho[k] for k in tri]
                if max(rs) / min(rs) > layer["jumpRatio"]:
                    # across the wall top against the trees behind: a small flat patch at the
                    # nearest depth (a cut would leave a gap that shows even from the centre)
                    d = min(rs)
                    new = []
                    for k in tri:
                        verts.append(point(vray[k][0], vray[k][1], d))
                        uvs.append(uvs[k])
                        vrho.append(d)
                        valpha.append(valpha[k])
                        vray.append(vray[k])
                        new.append(len(verts) - 1)
                    tri = tuple(new)
                    dropped["flattened"] += 1
                faces.append(tri)
    faces.sort(key=lambda t: -sum(vrho[k] for k in t))  # far to near
    # only the vertices the kept faces use
    remap = {}
    for t in faces:
        for k in t:
            remap.setdefault(k, len(remap))
    order = sorted(remap, key=remap.get)
    verts = [verts[k] for k in order]
    uvs = [uvs[k] for k in order]
    faces = [tuple(remap[k] for k in t) for t in faces]
    c = view["centre"]
    stats = {"grid": [len(row_list), nc], "verts": len(verts), "tris": len(faces), "dropped": dropped,
             "lawn_fit": [round(float(a), 3), round(float(b), 3), round(rms, 3)],
             "max_from_centre": round(max(math.dist(v, c) for v in verts), 2)}
    return verts, faces, uvs, stats
