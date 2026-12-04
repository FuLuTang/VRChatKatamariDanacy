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


def cull_back_faces(mat):
    """Preview only: the material's back faces are not drawn, in EEVEE and in Cycles (a Geometry
    'Backfacing' switch to a transparent shader), as Unity's Standard shader does. A prop with
    built-in back faces (its doubleSided source) would otherwise show the inward-facing copy."""
    if mat is None or not mat.use_nodes or mat.get("culled"):
        return
    nt = mat.node_tree
    out = next((n for n in nt.nodes if n.type == "OUTPUT_MATERIAL"), None)
    if out is None or not out.inputs["Surface"].links:
        return
    surface = out.inputs["Surface"].links[0].from_socket
    geo = nt.nodes.new("ShaderNodeNewGeometry")
    clear = nt.nodes.new("ShaderNodeBsdfTransparent")
    mix = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(geo.outputs["Backfacing"], mix.inputs[0])
    nt.links.new(surface, mix.inputs[1])
    nt.links.new(clear.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs["Surface"])
    mat.use_backface_culling = True
    mat["culled"] = True


def _param(rec, name, default):
    v = rec.get("shaderParams", {}).get(name, default)
    return v if isinstance(v, (int, float)) else tuple(v[:3])


def preview_hub_shader(mat, rec):
    """Preview only: draws a prop material whose hub_props.json record names a hub shader
    (Assets/VRC_Katamari/Art/Hub/Shaders) with the same terms and the record's parameters, so the
    renders show what Unity will draw (owner 2026-11-30). The lamp shade reads its bulb data from
    the mesh's vertex colours, as the shader does.
      HubLampShade  : Standard-like lit + inside glow + light through the shade + rim, capped.
      HubWindowGlass: nearly clear, Fresnel alpha, faint reflection, slight tint."""
    nt = mat.node_tree
    nodes, links = nt.nodes, nt.links
    out = next(n for n in nodes if n.type == "OUTPUT_MATERIAL")
    bsdf = next((n for n in nodes if n.type == "BSDF_PRINCIPLED"), None)
    shader = rec.get("shader")

    def math_node(op, a=None, b=None):
        n = nodes.new("ShaderNodeMath")
        n.operation = op
        for i, x in enumerate((a, b)):
            if x is None:
                continue
            if isinstance(x, (int, float)):
                n.inputs[i].default_value = x
            else:
                links.new(x, n.inputs[i])
        return n.outputs[0]

    def vec_node(op, a, b=None):
        n = nodes.new("ShaderNodeVectorMath")
        n.operation = op
        for i, x in enumerate((a, b)):
            if x is None:
                continue
            if isinstance(x, tuple):
                n.inputs[i].default_value = x
            else:
                links.new(x, n.inputs[i])
        return n.outputs["Value" if op in ("DOT_PRODUCT", "LENGTH") else "Vector"]

    def colour_scale(colour, scalar):
        n = nodes.new("ShaderNodeVectorMath")
        n.operation = "SCALE"
        if isinstance(colour, tuple):
            n.inputs[0].default_value = colour
        else:
            links.new(colour, n.inputs[0])
        links.new(scalar, n.inputs["Scale"])
        return n.outputs["Vector"]

    facing = nodes.new("ShaderNodeLayerWeight").outputs["Facing"]
    if shader == "HubLampShade":
        # the bulb data the shader reads, from the mesh's vertex colours (import_props.bake_bulb_data):
        # R = dot(normal, to bulb) * 0.5 + 0.5, G = distance / 0.5 m
        col = nodes.new("ShaderNodeVertexColor")
        col.layer_name = "BulbData"  # import_props.bake_bulb_data
        sep = nodes.new("ShaderNodeSeparateColor")
        links.new(col.outputs["Color"], sep.inputs["Color"])
        ndl = math_node("SUBTRACT", math_node("MULTIPLY", sep.outputs["Red"], 2.0), 1.0)
        dist = math_node("MULTIPLY", sep.outputs["Green"], 0.5)
        k = math_node("DIVIDE", dist, float(_param(rec, "_FalloffM", 0.15)))
        near = math_node("DIVIDE", 1.0, math_node("ADD", 1.0, math_node("MULTIPLY", k, k)))
        inside = math_node("MINIMUM", math_node("MAXIMUM", math_node("MULTIPLY", ndl, 4.0), 0.0), 1.0)
        img = next((n for n in nodes if n.type == "TEX_IMAGE" and n.image is not None
                    and n.image.colorspace_settings.name != "Non-Color"), None)
        albedo = img.outputs["Color"] if img is not None else bsdf.inputs["Base Color"].default_value[:3]
        tint = _param(rec, "_InnerTint", (0.95, 0.9, 0.8))
        bulb_col = _param(rec, "_BulbColor", (1, 0.82, 0.6))
        mix = nodes.new("ShaderNodeMixRGB")
        links.new(inside, mix.inputs["Fac"])
        if isinstance(albedo, tuple):
            mix.inputs["Color1"].default_value = albedo + (1.0,)
        else:
            links.new(albedo, mix.inputs["Color1"])
        mix.inputs["Color2"].default_value = tint + (1.0,)
        links.new(mix.outputs["Color"], bsdf.inputs["Base Color"])
        glow_k = math_node("MULTIPLY", math_node("MULTIPLY", math_node("MAXIMUM", ndl, 0.0), near),
                           float(_param(rec, "_InnerGlow", 0.8)))
        glow = colour_scale(tuple(a * b for a, b in zip(tint, bulb_col)), glow_k)
        thr_k = math_node("MULTIPLY", math_node("MULTIPLY", math_node("MAXIMUM", math_node("MULTIPLY", ndl, -1.0), 0.0), near),
                          float(_param(rec, "_Transmission", 0.3)))
        tinted = vec_node("MULTIPLY", albedo if not isinstance(albedo, tuple) else tuple(albedo), bulb_col)
        through = colour_scale(tinted, thr_k)
        rim_k = math_node("MULTIPLY", math_node("POWER", facing, float(_param(rec, "_FresnelPower", 4.0))),
                          float(_param(rec, "_RimStrength", 0.08)))
        rim = colour_scale(_param(rec, "_RimColor", (1, 0.9, 0.75)), rim_k)
        total = vec_node("ADD", vec_node("ADD", glow, through), rim)
        cap = float(_param(rec, "_EmissionMax", 0.9))
        capped = vec_node("MINIMUM", total, (cap, cap, cap))
        links.new(capped, bsdf.inputs["Emission"])
        bsdf.inputs["Emission Strength"].default_value = 1.0
    elif shader == "HubWindowGlass":
        f = math_node("POWER", facing, float(_param(rec, "_FresnelPower", 5.0)))
        a = math_node("MINIMUM", math_node("ADD", float(_param(rec, "_CenterAlpha", 0.05)),
                                           math_node("MULTIPLY", f, float(_param(rec, "_EdgeAlpha", 0.35)))), 1.0)
        clear = nodes.new("ShaderNodeBsdfTransparent")
        tint = nodes.new("ShaderNodeEmission")
        tint.inputs["Color"].default_value = _param(rec, "_Tint", (0.86, 0.92, 0.95)) + (1.0,)
        tint.inputs["Strength"].default_value = 0.8  # the light probes' level in the room, roughly
        veil = nodes.new("ShaderNodeMixShader")
        links.new(a, veil.inputs["Fac"])
        links.new(clear.outputs[0], veil.inputs[1])
        links.new(tint.outputs[0], veil.inputs[2])
        gloss = nodes.new("ShaderNodeBsdfGlossy")
        gloss.inputs["Roughness"].default_value = 0.1 + 0.05 * float(_param(rec, "_ReflectionMip", 2.0))
        floor = float(_param(rec, "_ReflectionFloor", 0.15))
        refl = nodes.new("ShaderNodeMixShader")  # strength x (floor + (1 - floor) f) of a mirror
        links.new(math_node("MULTIPLY", math_node("ADD", floor, math_node("MULTIPLY", f, 1.0 - floor)),
                            float(_param(rec, "_ReflectionStrength", 0.3))), refl.inputs["Fac"])
        links.new(clear.outputs[0], refl.inputs[1])
        links.new(gloss.outputs[0], refl.inputs[2])
        add = nodes.new("ShaderNodeAddShader")
        links.new(veil.outputs[0], add.inputs[0])
        links.new(refl.outputs[0], add.inputs[1])
        surface = add.outputs[0]
        strength = float(_param(rec, "_StreakStrength", 0.0))
        if strength > 0:
            # the shader's highlight streaks: bands along the wall's horizontal turned by the angle
            geo = nodes.new("ShaderNodeNewGeometry")
            along = nodes.new("ShaderNodeVectorMath")
            along.operation = "CROSS_PRODUCT"
            along.inputs[0].default_value = (0.0, 0.0, 1.0)
            links.new(geo.outputs["True Normal"], along.inputs[1])
            unit = nodes.new("ShaderNodeVectorMath")
            unit.operation = "NORMALIZE"
            links.new(along.outputs[0], unit.inputs[0])
            dot = nodes.new("ShaderNodeVectorMath")
            dot.operation = "DOT_PRODUCT"
            links.new(geo.outputs["Position"], dot.inputs[0])
            links.new(unit.outputs[0], dot.inputs[1])
            sep = nodes.new("ShaderNodeSeparateXYZ")
            links.new(geo.outputs["Position"], sep.inputs[0])
            ang = math.radians(float(_param(rec, "_StreakAngleDeg", 55.0)))
            t = math_node("ADD", math_node("MULTIPLY", dot.outputs["Value"], math.cos(ang)),
                          math_node("MULTIPLY", sep.outputs["Z"], math.sin(ang)))
            spacing = float(_param(rec, "_StreakSpacingM", 1.1))
            local = math_node("SUBTRACT", t, math_node("MULTIPLY", math_node("FLOOR", math_node("DIVIDE", t, spacing)), spacing))
            w = float(_param(rec, "_StreakWidthM", 0.1))

            def band(a, b):
                return math_node("MULTIPLY", math_node("GREATER_THAN", local, a), math_node("LESS_THAN", local, b))
            streak = math_node("MAXIMUM", band(0.0, w), band(1.5 * w, 1.85 * w))
            k = math_node("MULTIPLY", math_node("MULTIPLY", streak, strength),
                          math_node("ADD", 0.6, math_node("MULTIPLY", f, 0.4)))
            glint = nodes.new("ShaderNodeEmission")
            glint.inputs["Color"].default_value = (1.0, 1.0, 1.0, 1.0)
            links.new(k, glint.inputs["Strength"])
            plus = nodes.new("ShaderNodeAddShader")
            links.new(surface, plus.inputs[0])
            links.new(glint.outputs[0], plus.inputs[1])
            surface = plus.outputs[0]
        links.new(surface, out.inputs["Surface"])
        mat.blend_method = "BLEND"
        mat.shadow_method = "NONE"
        mat.use_backface_culling = False
        mat["culled"] = True  # both sides drawn (Cull Off): keep cull_back_faces away
    mat["hub_shader"] = shader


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
