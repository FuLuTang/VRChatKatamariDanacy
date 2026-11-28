"""Shared Blender parts for the hub hall model (build_hub_hall.py is the builder): the Unity <-> Blender
axis mapping, board frames, primitive meshes, surface materials, metre UVs, joining by material, the
FBX export and preview rendering. No room is built here.

Coordinates. hub_layout.json is in hub-local Unity metres (origin HubCenter, +Y up, +Z north,
left-handed). Blender is right-handed Z-up; u2b maps a Unity point and the FBX is exported with the
project's prop settings (forward -Z, up Y, baked space transform, FBX_SCALE_UNITS), the same as
Docs/Art/OriginalModels/props/scripts/prop_lib.py. That mapping is a mirror, so check_handedness pins
it with an asymmetric probe instead of trusting it; the import-side check is verify_hub_fbx.py and the
assembler's anchor read-back.

Materials are named after the layout's surfaces (hub_layout.json "surfaces", e.g. Hub_FloorWood); the
FBX carries the names and metre UVs only (UV0 = world metres, see metre_uvs) and the Unity assembler
builds the matching materials with the surfaces' colours, tiling textures and smoothness.
"""

import math
import os

import bpy
import bmesh
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
LAYOUT_PATH = os.path.join(HERE, "hub_layout.json")
DEFAULT_FBX = os.path.join(REPO, "VRChatKatamariDanacyUnity", "Assets", "VRC_Katamari", "Art",
                           "Hub", "HubRoomArt.fbx")


# ---------------------------------------------------------------------------- frames ---

def u2b(p):
    """Unity hub-local point (or direction) -> Blender.

    The export (forward -Z, up Y, baked) writes Blender (x, y, z) as FBX (x, z, -y), and
    Unity's importer negates FBX x, so Blender (bx, by, bz) lands at Unity (-bx, bz, -by).
    Inverting that: Unity (x, y, z) is built at Blender (-x, -z, y). Both frames describe
    the same physical space (the sign flip is the handedness change), so previews rendered
    here show what Unity shows. A model facing Blender -Y faces Unity +Z, which matches the
    prop pipeline's recorded intent (Docs/Art/OriginalModels/README.md)."""
    return Vector((-p[0], -p[2], p[1]))


def board_matrix(board):
    """Unity-space frame of a board: origin centre, columns = reader-right, up, towards reader."""
    yaw = math.radians(board["yawDeg"])
    # Unity yaw about +Y (left-handed): local +X -> (cos, 0, -sin), local +Z -> (sin, 0, cos).
    right = Vector((math.cos(yaw), 0.0, -math.sin(yaw)))
    up = Vector((0.0, 1.0, 0.0))
    towards_reader = -Vector((math.sin(yaw), 0.0, math.cos(yaw)))  # readable side = local -Z
    # The reader stands on the -Z side looking along +Z; in Unity's left-handed frame their
    # right is then local +X (the same rule a world-space Canvas follows).
    return Vector(board["center"]), right, up, towards_reader


def board_point(board, x, y, depth):
    c, r, u, t = board_matrix(board)
    return c + r * x + u * y + t * depth


def board_rotation_b(board):
    """Blender rotation of a flat board part: local X = reader's right, local Z = up and
    local -Y = towards the reader (rounded_panel is built in that frame).
    right x away = up in a right-handed frame, so this is a proper rotation."""
    c, r, u, t = board_matrix(board)
    rb, ub, tb = u2b(r), u2b(u), u2b(t)
    m = Matrix((rb, -tb, ub)).transposed()  # columns: local X, local Y, local Z
    assert abs(m.determinant() - 1.0) < 1e-4, m.determinant()
    return m.to_euler()


# ------------------------------------------------------------------------- materials ---

MATERIALS = {}


def material(name, rgb, rough=0.55, emit=0.0):
    if name in MATERIALS:
        return MATERIALS[name]
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    col = (rgb[0], rgb[1], rgb[2], 1.0)
    bsdf.inputs["Base Color"].default_value = col
    bsdf.inputs["Roughness"].default_value = rough
    if emit > 0.0:
        for key in ("Emission Color", "Emission"):
            if key in bsdf.inputs:
                bsdf.inputs[key].default_value = col
                break
        if "Emission Strength" in bsdf.inputs:
            bsdf.inputs["Emission Strength"].default_value = emit
    m.diffuse_color = col
    MATERIALS[name] = m
    return m


def srgb_to_linear(c):
    return [((v + 0.055) / 1.055) ** 2.4 if v > 0.04045 else v / 12.92 for v in c]


# ---------------------------------------------------------------------------- meshes ---

ROOT = None
COLL = None


def link(obj, parent=None):
    COLL.objects.link(obj)
    obj.parent = parent if parent is not None else ROOT
    return obj


def box(name, size_u, center_u, mat, rot_b=None, bevel=0.0, parent=None):
    """Axis box with size given in Unity axes (x, y=height, z)."""
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts:
        v.co = Vector((v.co.x * size_u[0], v.co.y * size_u[2], v.co.z * size_u[1]))
    if bevel > 0.0:
        bmesh.ops.bevel(bm, geom=list(bm.edges), offset=bevel, segments=3, affect="EDGES",
                        profile=0.5)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    for p in me.polygons:
        p.use_smooth = bevel > 0.0
    ob = bpy.data.objects.new(name, me)
    ob.location = u2b(center_u)
    if rot_b is not None:
        ob.rotation_euler = rot_b
    return link(ob, parent)


def rounded_panel(name, w, h, d, radius, mat, parent):
    """Flat rounded rectangle in the panel frame (local X right, local Z up, thickness on Y)."""
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    r = min(radius, w * 0.5 - 1e-3, h * 0.5 - 1e-3)
    pts = []
    seg = 6
    corners = [(w / 2 - r, h / 2 - r, 0), (-w / 2 + r, h / 2 - r, 90),
               (-w / 2 + r, -h / 2 + r, 180), (w / 2 - r, -h / 2 + r, 270)]
    for cx, cz, a0 in corners:
        for k in range(seg + 1):
            a = math.radians(a0 + 90.0 * k / seg)
            pts.append((cx + r * math.cos(a), cz + r * math.sin(a)))
    front = [bm.verts.new((x, -d / 2, z)) for x, z in pts]
    back = [bm.verts.new((x, d / 2, z)) for x, z in pts]
    bm.faces.new(front[::-1])
    bm.faces.new(back)
    n = len(pts)
    for i in range(n):
        j = (i + 1) % n
        bm.faces.new((front[i], front[j], back[j], back[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    ob = bpy.data.objects.new(name, me)
    return link(ob, parent)


def place_on_board(ob, board, x, y, depth):
    ob.location = u2b(board_point(board, x, y, depth))
    ob.rotation_euler = board_rotation_b(board)


def empty(name, board, x, y, depth, w, h, parent):
    ob = bpy.data.objects.new(name, None)
    ob.empty_display_type = "PLAIN_AXES"
    ob.empty_display_size = 0.05
    link(ob, parent)
    place_on_board(ob, board, x, y, depth)
    ob["w"] = w
    ob["h"] = h
    return ob


def cylinder(name, radius, height, center_u, mat, verts=24, parent=None):
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bmesh.ops.create_cone(bm, cap_ends=True, segments=verts, radius1=radius, radius2=radius,
                          depth=height)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    for p in me.polygons:
        p.use_smooth = True
    ob = bpy.data.objects.new(name, me)
    ob.location = u2b(center_u)
    return link(ob, parent)


def sphere(name, radius, center_u, mat, parent=None):
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    bmesh.ops.create_uvsphere(bm, u_segments=20, v_segments=12, radius=radius)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    for p in me.polygons:
        p.use_smooth = True
    ob = bpy.data.objects.new(name, me)
    ob.location = u2b(center_u)
    return link(ob, parent)


# ------------------------------------------------------------------------------ room ---

def metre_uvs():
    """UV0 of every mesh = its world position in metres, projected along the face's dominant
    axis (floors and ceilings: x/z, walls: the wall's own horizontal axis and height). The
    materials tile 1 / metresPerTile per UV unit, so a texture keeps its size on every surface
    and lines up across neighbouring objects."""
    bpy.context.view_layer.update()
    for ob in list(COLL.objects):
        if ob.type != "MESH":
            continue
        me = ob.data
        uv = me.uv_layers.active or me.uv_layers.new(name="UVMap")
        mw = ob.matrix_world
        rot = mw.to_3x3()
        for poly in me.polygons:
            n = rot @ poly.normal
            ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
            for li in poly.loop_indices:
                co = mw @ me.vertices[me.loops[li].vertex_index].co
                if az >= ax and az >= ay:      # Blender z is up: floor / ceiling
                    u, v = co.x, co.y
                elif ax >= ay:                 # faces along Blender x
                    u, v = co.y, co.z
                else:                          # faces along Blender y
                    u, v = co.x, co.z
                uv.data[li].uv = (u, v)


def star_mesh(name, r_out, r_in, mat):
    me = bpy.data.meshes.new(name)
    bm = bmesh.new()
    pts = []
    for k in range(10):
        a = math.pi / 2 + k * math.pi / 5
        r = r_out if k % 2 == 0 else r_in
        pts.append((r * math.cos(a), r * math.sin(a)))
    top = [bm.verts.new((x, y, 0.012)) for x, y in pts]
    bot = [bm.verts.new((x, y, 0.0)) for x, y in pts]
    bm.faces.new(top)
    bm.faces.new(bot[::-1])
    for i in range(10):
        j = (i + 1) % 10
        bm.faces.new((bot[i], bot[j], top[j], top[i]))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(me)
    bm.free()
    me.materials.append(mat)
    return link(bpy.data.objects.new(name, me))


# --------------------------------------------------------------------------- preview ---

def render(path, cam_u, look_u, lens, samples, res=(1600, 900)):
    scene = bpy.context.scene
    cam = bpy.data.objects.get("PreviewCam")
    if cam is None:
        cam = bpy.data.objects.new("PreviewCam", bpy.data.cameras.new("PreviewCam"))
        scene.collection.objects.link(cam)
    cam.data.lens = lens
    cam.data.clip_end = 1000  # the window backdrop stands up to about 70 m out
    cam.location = u2b(cam_u)
    direction = u2b(look_u) - cam.location
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = res
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("[hubart] preview " + path)


def preview_textures(layout):
    """Preview only, after the FBX export: give the textured surfaces their image (tiled on the
    metre UVs, or laid once over its own UVs for a 'picture'), so the renders show what Unity will draw.
    An Unlit surface is drawn as emission (it ignores the lights, as in Unity). The exported FBX
    carries material names only; the assembler builds the real materials."""
    tex = {t["name"]: t["file"] for t in layout.get("textures", [])}
    for e in layout["surfaces"]:
        m = MATERIALS.get(e["name"])
        if m is None or not e.get("texture"):
            continue
        path = os.path.join(REPO, "VRChatKatamariDanacyUnity", tex[e["texture"]])
        if not os.path.exists(path):
            continue
        nodes, links = m.node_tree.nodes, m.node_tree.links
        img = nodes.new("ShaderNodeTexImage")
        img.image = bpy.data.images.load(path, check_existing=True)
        coord = nodes.new("ShaderNodeTexCoord")
        mapping = nodes.new("ShaderNodeMapping")
        k = 1.0 if e.get("picture") else 1.0 / e["metresPerTile"]
        mapping.inputs["Scale"].default_value = (k, k, 1.0)
        links.new(coord.outputs["UV"], mapping.inputs["Vector"])
        links.new(mapping.outputs["Vector"], img.inputs["Vector"])
        if e.get("shader", "").startswith("Unlit/"):
            img.extension = "EXTEND"
            out = next(n for n in nodes if n.type == "OUTPUT_MATERIAL")
            emit = nodes.new("ShaderNodeEmission")
            links.new(img.outputs["Color"], emit.inputs["Color"])
            if e["shader"] == "Unlit/Texture":
                links.new(emit.outputs["Emission"], out.inputs["Surface"])
                continue
            # Unlit/Transparent (blended) and Unlit/Transparent Cutout: the picture's alpha
            img.image.alpha_mode = "STRAIGHT"
            clear = nodes.new("ShaderNodeBsdfTransparent")
            mix = nodes.new("ShaderNodeMixShader")
            alpha = img.outputs["Alpha"]
            if e["shader"].endswith("Cutout"):
                step = nodes.new("ShaderNodeMath")
                step.operation = "GREATER_THAN"
                step.inputs[1].default_value = 0.5
                links.new(alpha, step.inputs[0])
                alpha = step.outputs["Value"]
            links.new(alpha, mix.inputs[0])
            links.new(clear.outputs[0], mix.inputs[1])
            links.new(emit.outputs["Emission"], mix.inputs[2])
            links.new(mix.outputs[0], out.inputs["Surface"])
            m.blend_method = "HASHED"  # EEVEE previews: no per-object sorting to get wrong
            m.shadow_method = "NONE"
            continue
        bsdf = nodes.get("Principled BSDF")
        tint = nodes.new("ShaderNodeMixRGB")
        tint.blend_type = "MULTIPLY"
        tint.inputs["Fac"].default_value = 1.0
        tint.inputs["Color2"].default_value = tuple(srgb_to_linear(e["rgb"])) + (1.0,)
        links.new(img.outputs["Color"], tint.inputs["Color1"])
        links.new(tint.outputs["Color"], bsdf.inputs["Base Color"])


# ---------------------------------------------------------------------------- checks ---

def check_handedness():
    """Pins the Unity -> Blender mapping documented on u2b. The import half (that Unity really
    places Anchor_Board_* where hub_layout.json says) is checked by HubAssembler on the imported
    model, which reports any anchor more than 2 cm off."""
    b = u2b((1.0, 2.0, 3.0))
    assert (b.x, b.y, b.z) == (-1.0, -3.0, 2.0), b


LIGHTMAP_UV = "UVLightmap"


def lightmap_uvs(margin=0.004):
    """A second, non-overlapping UV layer on every mesh of the room model (exported as the FBX's
    second UV channel, Unity's uv2): Smart UV Project at 66 degrees, then the islands packed to
    one texel density with `margin` (0-1 units; 4 px of a 1024 map). Unity lightmaps it as it is
    (the import rule keeps generateSecondaryUV off) and Blender bakes into the same layer, so the
    two always match. UV0 (the metre UVs the textures tile on) stays the active render layer."""
    for ob in [o for o in COLL.objects if o.type == "MESH"]:
        me = ob.data
        if LIGHTMAP_UV not in me.uv_layers:
            me.uv_layers.new(name=LIGHTMAP_UV)
        first = me.uv_layers[0]
        layer = me.uv_layers[LIGHTMAP_UV]
        me.uv_layers.active = layer
        bpy.ops.object.select_all(action="DESELECT")
        ob.select_set(True)
        bpy.context.view_layer.objects.active = ob
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.smart_project(angle_limit=math.radians(66), island_margin=margin, area_weight=0.0,
                                 scale_to_bounds=False)
        bpy.ops.uv.pack_islands(rotate=True, margin=margin)
        bpy.ops.object.mode_set(mode="OBJECT")
        me.uv_layers.active = first
        first.active_render = True


def lightmap_uv_overlap(ob, grid=256):
    """Fraction of the lightmap layer's covered texels (on a grid x grid raster) that two or more
    faces cover: 0 for a clean lightmap layout."""
    import numpy as np
    me = ob.data
    if LIGHTMAP_UV not in me.uv_layers:
        return None
    uv = me.uv_layers[LIGHTMAP_UV].data
    count = np.zeros((grid, grid), dtype=np.int32)
    me.calc_loop_triangles()
    for t in me.loop_triangles:
        pts = [uv[li].uv for li in t.loops]
        xs = [p.x * grid for p in pts]
        ys = [p.y * grid for p in pts]
        x0, x1 = max(0, int(min(xs))), min(grid - 1, int(max(xs)))
        y0, y1 = max(0, int(min(ys))), min(grid - 1, int(max(ys)))
        (ax, ay), (bx, by), (cx, cy) = zip(xs, ys)
        area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay)
        if abs(area) < 1e-9:
            continue
        mask = np.zeros_like(count, dtype=bool)
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                px, py = x + 0.5, y + 0.5
                w0 = ((bx - px) * (cy - py) - (cx - px) * (by - py)) / area
                w1 = ((cx - px) * (ay - py) - (ax - px) * (cy - py)) / area
                if w0 >= 0 and w1 >= 0 and w0 + w1 <= 1:
                    mask[y, x] = True
        count[mask] += 1
    covered = (count > 0).sum()
    return float((count > 1).sum()) / covered if covered else 0.0


def join_by_material():
    """One mesh object per material: the hub draws in ~15 calls instead of ~230. Anchors stay."""
    groups = {}
    for ob in list(COLL.objects):
        if ob.type != "MESH" or not ob.data.materials:
            continue
        groups.setdefault(ob.data.materials[0].name, []).append(ob)
    for name, obs in groups.items():
        bpy.ops.object.select_all(action="DESELECT")
        for ob in obs:
            ob.select_set(True)
        bpy.context.view_layer.objects.active = obs[0]
        if len(obs) > 1:
            bpy.ops.object.join()
        joined = bpy.context.view_layer.objects.active
        joined.name = "Art_" + name
        joined.data.name = "Art_" + name


def export_fbx(path, coll=None):
    """Exports the objects of coll (default: the room model's collection)."""
    os.makedirs(os.path.dirname(path), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for ob in list((coll or COLL).objects):  # not all_objects: unsafe after join in Blender 3.6 headless
        ob.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=path, use_selection=True, apply_scale_options="FBX_SCALE_UNITS",
        axis_forward="-Z", axis_up="Y", bake_space_transform=True,
        object_types={"MESH", "EMPTY"}, mesh_smooth_type="FACE", add_leaf_bones=False,
        use_mesh_modifiers=True, use_custom_props=False)
    print("[hubart] fbx " + path + " bytes=" + str(os.path.getsize(path)))
