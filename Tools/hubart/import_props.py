"""Converts the hub's downloaded props (tevy.dev CC0 GLBs, Fab GLBs) into one FBX per prop with its
own textures beside it, for Assets/VRC_Katamari/Art/Hub/Props/<slug>/ (each prop keeps its own
materials; owner 2026-11-26). Run in headless Blender (3.6 on the Windows box):

    blender -b --factory-startup --python Tools/hubart/import_props.py -- <manifest.json> <out_dir>

manifest.json: a list of {"slug", "glb", "maxTexture"?, "extraTextures"?, "rotateDeg"?, "scale"?,
"flatDisc"? {"segments", "bakeSize", "matchRGB", "centreFill"}, "decimate"? {"targetTris", "symmetryX"},
"bakeVertexColour"? true}. bakeVertexColour is for a prop whose colour lives in its vertex colours
(the bookcase's book spines); the converter prints the measured chroma so the choice is checkable. "glb" is a plain GLB
(tevy files are first run through decode_tevy_glb.mjs: meshopt + KTX2 -> plain + PNG). Fab's
5 Stylized Stools GLB carries no images; "extraTextures" names the texture files to bind to its
single material ({"baseColor": path, "normal": path}).

What happens to each prop: import the GLB (glTF Y-up -> Blender Z-up by the importer), link each
material's base-colour image straight into the BSDF (direct_base_colour: the FBX exporter only
follows a direct link), delete see-through glass faces (drop_glass), join all
its meshes into one object named after the slug (materials stay separate submeshes), apply every
node transform into the mesh with bpy's own transform_apply (normals are transformed by Blender
itself - no hand-written n @ inv(M).T), set the origin to the bottom centre, save every image as
<slug>_<n>.png (longest side capped at maxTexture, default 1024) next to the FBX, and export with
the project's prop settings (forward -Z, up Y, baked space transform, FBX_SCALE_UNITS - the same as
hub_blender_parts.export_fbx), so a prop that faces glTF +Z faces Unity +Z. Prints one
"[props] <slug> tris=.. size=(x, y, z) materials=.. textures=.." line per prop (Unity axes, metres).
"""

import json
import math
import os
import sys

import bpy


def args():
    argv = sys.argv[sys.argv.index("--") + 1:]
    return argv[0], argv[1]


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def bind_extra_textures(mat, extra):
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    if "baseColor" in extra:
        img = nt.nodes.new("ShaderNodeTexImage")
        img.image = bpy.data.images.load(extra["baseColor"])
        nt.links.new(img.outputs["Color"], bsdf.inputs["Base Color"])
    for key, socket in (("roughness", "Roughness"), ("metallic", "Metallic")):
        if key in extra:
            img = nt.nodes.new("ShaderNodeTexImage")
            img.image = bpy.data.images.load(extra[key])
            img.image.colorspace_settings.name = "Non-Color"
            nt.links.new(img.outputs["Color"], bsdf.inputs[socket])
    if "normal" in extra:
        img = nt.nodes.new("ShaderNodeTexImage")
        img.image = bpy.data.images.load(extra["normal"])
        img.image.colorspace_settings.name = "Non-Color"
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nt.links.new(img.outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])


def upstream_image(socket, depth=0):
    """The image texture feeding a socket through mix/multiply/group nodes (glTF vertex-colour
    multiply), or None."""
    for link in socket.links:
        node = link.from_node
        if node.type == "TEX_IMAGE" and node.image:
            return node
        if depth < 4:
            for inp in node.inputs:
                found = upstream_image(inp, depth + 1)
                if found is not None:
                    return found
    return None


def base_colour_image(mat):
    """The base-colour image of a glTF-imported material. The importer may route it through a
    vertex-colour MIX (and, with KHR_materials_sheen, put the BSDF behind an ADD shader), so look
    first upstream of Base Color, then for the image node the importer named '<material>_color' /
    the one feeding a MIX colour input."""
    nt = mat.node_tree
    bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is not None:
        found = upstream_image(bsdf.inputs["Base Color"])
        if found is not None:
            return found
    for n in nt.nodes:
        if n.type == "MIX":
            for inp in n.inputs:
                found = upstream_image(inp)
                if found is not None and found.image.colorspace_settings.name != "Non-Color":
                    return found
    return None


def direct_base_colour(mat):
    """Blender's glTF importer puts a vertex-colour multiply (MIX node) between the base-colour image
    and the BSDF; its FBX exporter only follows a direct Image -> Base Color link, so the exported
    material would lose its texture (the prop comes out white in Unity). Re-link the image straight
    into Base Color (and its alpha into Alpha), dropping the vertex-colour tint, which these props
    do not use."""
    nt = mat.node_tree
    bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None:
        return
    base = bsdf.inputs["Base Color"]
    img = base_colour_image(mat)
    if img is None or (base.links and base.links[0].from_node == img):
        return
    for link in list(base.links):
        nt.links.remove(link)
    nt.links.new(img.outputs["Color"], base)
    alpha = bsdf.inputs["Alpha"]
    if alpha.links and upstream_image(alpha) is img:
        for link in list(alpha.links):
            nt.links.remove(link)
        nt.links.new(img.outputs["Alpha"], alpha)
    # A sheen material's output is BSDF + velvet through an ADD shader; point the output at the
    # BSDF so the exporter sees a plain Principled material.
    out = next((n for n in nt.nodes if n.type == "OUTPUT_MATERIAL"), None)
    if out is not None and out.inputs["Surface"].links and out.inputs["Surface"].links[0].from_node != bsdf:
        nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])


def drop_glass(ob):
    """Delete the faces of see-through glass materials (KHR_materials_transmission, e.g. the glazing
    of a framed print): exported as an opaque white plane it would hide what is behind it, and the
    hub's shader has no transmission."""
    import bmesh
    glass = {i for i, m in enumerate(ob.data.materials) if m and m.use_nodes and any(
        n.type == "BSDF_PRINCIPLED" and n.inputs["Transmission"].default_value > 0.5 for n in m.node_tree.nodes)}
    if not glass:
        return
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.material_index in glass], context="FACES")
    bm.to_mesh(ob.data)
    bm.free()
    for i in sorted(glass, reverse=True):
        ob.data.materials.pop(index=i)


def bake_top_down(ob, size, out_png, match_rgb=None, spec_centre_fill=0.0):
    """Render the prop straight down (orthographic, even white light) into a square image: the
    look of a flat prop whose texture follows its geometry, not its outline (the jute rug's UVs
    run along the rope, so no planar UV fit can reuse its texture). match_rgb (0-255) scales the
    rug's mean colour to a reference (the catalogue thumbnail), so the baked tone matches it."""
    import numpy as np
    scene = bpy.context.scene
    xs = [ (ob.matrix_world @ v.co).x for v in ob.data.vertices]
    ys = [ (ob.matrix_world @ v.co).y for v in ob.data.vertices]
    zs = [ (ob.matrix_world @ v.co).z for v in ob.data.vertices]
    cx, cy = (min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2
    span = max(max(xs) - min(xs), max(ys) - min(ys))
    cam = bpy.data.objects.new("BakeCam", bpy.data.cameras.new("BakeCam"))
    scene.collection.objects.link(cam)
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = span
    cam.location = (cx, cy, max(zs) + 1.0)
    cam.rotation_euler = (0.0, 0.0, 0.0)
    scene.camera = cam
    world = bpy.data.worlds.new("BakeWorld")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (1, 1, 1, 1)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world
    scene.render.engine = "BLENDER_EEVEE"
    scene.view_settings.view_transform = "Standard"
    scene.render.film_transparent = True
    scene.render.resolution_x = scene.render.resolution_y = size
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.filepath = out_png
    bpy.ops.render.render(write_still=True)
    bpy.data.objects.remove(cam, do_unlink=True)
    img = bpy.data.images.load(out_png)
    px = np.array(img.pixels[:], dtype=np.float32).reshape(-1, 4)
    # The low-poly rope leaves gaps between its coils that render transparent (black on the
    # disc): composite every pixel over the rope's mean colour first.
    solid = px[:, 3] > 0.99
    rope = px[solid, :3].mean(axis=0)
    a_ = px[:, 3:4]
    px[:, :3] = px[:, :3] * a_ + rope * (1.0 - a_)
    if match_rgb:
        inside = solid
        mean = px[inside, :3].mean(axis=0)
        gain = (np.array(match_rgb, dtype=np.float32) / 255.0) / np.maximum(mean, 1e-4)
        px[:, :3] = np.clip(px[:, :3] * gain, 0.0, 1.0)
        print("[props] bake mean %s -> gain %s" % (np.round(mean * 255).tolist(), np.round(gain, 3).tolist()), flush=True)
    fill = float(spec_centre_fill) if spec_centre_fill else 0.0
    if fill > 0.0:
        # The rope's start at the rug centre renders as a black knot; paint the inner circle
        # (radius = fill x rug radius) with the mean colour of the ring just outside it.
        img_px = px.reshape(size, size, 4)
        yy, xx = np.mgrid[0:size, 0:size]
        rr = np.hypot(xx - (size - 1) / 2, yy - (size - 1) / 2) / (size / 2)
        ring = img_px[(rr > fill) & (rr < fill * 1.8)][:, :3].mean(axis=0)
        w = np.clip((fill * 1.5 - rr) / (fill * 0.5), 0.0, 1.0)[..., None]  # full inside, fading out
        img_px[..., :3] = img_px[..., :3] * (1.0 - w) + ring * w
        px = img_px.reshape(-1, 4)
    px[:, 3] = 1.0  # the disc covers the round area only; the corners are never sampled
    img.pixels[:] = px.ravel().tolist()
    img.filepath_raw = out_png
    img.file_format = "PNG"
    img.save()
    return img, (cx, cy, span)


def top_view_texture(path, size, out_png, match_rgb=None):
    """A supplied top view of the flat prop (a square image the round prop fills edge to edge,
    e.g. a generated braided-jute rug) as its texture: resized to size, the corners outside the
    disc filled with the disc's mean colour, the mean optionally matched to match_rgb (0-255).
    Same output as bake_top_down, for props whose model texture cannot show the look."""
    import numpy as np
    src = bpy.data.images.load(path)
    if src.size[0] != size or src.size[1] != size:
        src.scale(size, size)
    px = np.array(src.pixels[:], dtype=np.float32).reshape(size, size, 4)
    yy, xx = np.mgrid[0:size, 0:size]
    rr = np.hypot(xx - (size - 1) / 2, yy - (size - 1) / 2) / (size / 2)
    inside = rr < 0.97
    mean = px[inside, :3].mean(axis=0)
    if match_rgb:
        gain = (np.array(match_rgb, dtype=np.float32) / 255.0) / np.maximum(mean, 1e-4)
        px[..., :3] = np.clip(px[..., :3] * gain, 0.0, 1.0)
        print("[props] top view mean %s -> gain %s" % (np.round(mean * 255).tolist(), np.round(gain, 3).tolist()), flush=True)
        mean = px[inside, :3].mean(axis=0)
    px[~inside, :3] = mean  # the white backdrop around the disc (never sampled; no bright rim in the mips)
    px[..., 3] = 1.0
    img = bpy.data.images.new(os.path.basename(out_png)[:-4], size, size)
    img.pixels[:] = px.ravel().tolist()
    img.filepath_raw = out_png
    img.file_format = "PNG"
    img.save()
    # the disc is measured from the model (bake_top_down's geometry part)
    return img


def flat_disc(ob, spec, out_dir, slug):
    """Replace a flat prop's mesh (the round jute rug: its weave is modelled in 4 950 triangles)
    with a thin disc of spec["segments"] sides at the same diameter. Its look comes from a
    top-down render of the original (bake_top_down), mapped planar onto the disc, with one plain
    material (owner 2026-11-26: the rug is a flat disc with the jute look)."""
    import bmesh
    if spec.get("texture"):
        # owner 2026-11-27: the rug shows its concentric braid from a supplied top view
        xs = [(ob.matrix_world @ v.co).x for v in ob.data.vertices]
        ys = [(ob.matrix_world @ v.co).y for v in ob.data.vertices]
        cx, cy = (min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2
        span = max(max(xs) - min(xs), max(ys) - min(ys))
        img = top_view_texture(spec["texture"], int(spec.get("bakeSize", 1024)),
                               os.path.join(out_dir, "%s_0.png" % slug), spec.get("matchRGB"))
    else:
        img, (cx, cy, span) = bake_top_down(ob, int(spec.get("bakeSize", 1024)),
                                            os.path.join(out_dir, "%s_0.png" % slug), spec.get("matchRGB"),
                                            spec.get("centreFill", 0.0))
    me = ob.data
    zs = [v.co.z for v in me.vertices]
    top = max(zs)
    r = span / 2
    n = int(spec.get("segments", 48))
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.new("UVMap")
    centre = bm.verts.new((cx, cy, top))
    ring = [bm.verts.new((cx + r * math.cos(2 * math.pi * k / n), cy + r * math.sin(2 * math.pi * k / n), top))
            for k in range(n)]
    for k in range(n):
        f = bm.faces.new((centre, ring[k], ring[(k + 1) % n]))
        for loop in f.loops:
            loop[uvl].uv = (0.5 + (loop.vert.co.x - cx) / span, 0.5 + (loop.vert.co.y - cy) / span)
    bm.normal_update()
    for layer in list(me.uv_layers):
        me.uv_layers.remove(layer)
    bm.to_mesh(me)
    bm.free()
    mat = bpy.data.materials.new(slug + "_baked")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(nd for nd in nt.nodes if nd.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Roughness"].default_value = 0.95
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = img
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    me.materials.clear()
    me.materials.append(mat)


def decimate(ob, spec):
    """Blender's Decimate (collapse) down to spec["targetTris"] triangles, with UV seams and
    sharp edges kept (the window's mullions are thin boxes; a free collapse rounds them off)."""
    tris = sum(len(p.vertices) - 2 for p in ob.data.polygons)
    target = int(spec["targetTris"])
    if tris <= target:
        return
    mod = ob.modifiers.new("Decimate", "DECIMATE")
    mod.decimate_type = "COLLAPSE"
    mod.ratio = target / tris
    mod.use_collapse_triangulate = True
    mod.use_symmetry = bool(spec.get("symmetryX", False))
    if mod.use_symmetry:
        mod.symmetry_axis = "X"
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.modifier_apply(modifier=mod.name)
    after = sum(len(p.vertices) - 2 for p in ob.data.polygons)
    print("[props] %s decimate %d -> %d tris" % (ob.name, tris, after), flush=True)


def vertex_colour_chroma(ob):
    """Mean colourfulness (max - min channel) of the mesh's first colour attribute, 0 when it
    has none. tevy uses COLOR_0 two ways: grey ambient occlusion (chroma ~0; dropping it only
    flattens the shading a little) or real colour (the bookcase's book spines; chroma ~0.2)."""
    import numpy as np
    if not ob.data.color_attributes:
        return 0.0
    a = ob.data.color_attributes[0]
    arr = np.zeros(len(a.data) * 4, dtype=np.float32)
    a.data.foreach_get("color", arr)
    rgb = arr.reshape(-1, 4)[:, :3]
    return float((rgb.max(axis=1) - rgb.min(axis=1)).mean())


def bake_vertex_colour(ob, out_dir, slug, size):
    """Bake base-colour texture x vertex colour into one new texture on a fresh non-overlapping
    UV layout (Cycles DIFFUSE colour pass), for props whose colour lives in COLOR_0: Unity's
    Standard shader ignores vertex colours, and the source UVs overlap (all book spines share
    one white patch), so the colour cannot be painted into the source texture. The prop then
    has one material with that texture as UV0; its normal / ORM maps (on the old UVs) are
    dropped."""
    me = ob.data
    src_uv = me.uv_layers.active.name
    bake_uv = me.uv_layers.new(name="BakeUV")
    me.uv_layers.active = bake_uv
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(66), island_margin=0.004)
    bpy.ops.object.mode_set(mode="OBJECT")
    target = bpy.data.images.new(slug + "_baked", size, size, alpha=False)
    colour_name = me.color_attributes[0].name
    for m in me.materials:
        nt = m.node_tree
        bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
        base_img = base_colour_image(m)
        uvn = nt.nodes.new("ShaderNodeUVMap")
        uvn.uv_map = src_uv
        mul = nt.nodes.new("ShaderNodeMixRGB")
        mul.blend_type = "MULTIPLY"
        mul.inputs["Fac"].default_value = 1.0
        vc = nt.nodes.new("ShaderNodeVertexColor")
        vc.layer_name = colour_name
        if base_img is not None:
            nt.links.new(uvn.outputs["UV"], base_img.inputs["Vector"])
            nt.links.new(base_img.outputs["Color"], mul.inputs["Color1"])
        else:
            mul.inputs["Color1"].default_value = tuple(bsdf.inputs["Base Color"].default_value)
        nt.links.new(vc.outputs["Color"], mul.inputs["Color2"])
        for link in list(bsdf.inputs["Base Color"].links):
            nt.links.remove(link)
        nt.links.new(mul.outputs["Color"], bsdf.inputs["Base Color"])
        tgt = nt.nodes.new("ShaderNodeTexImage")
        tgt.image = target
        for n in nt.nodes:
            n.select = False
        tgt.select = True
        nt.nodes.active = tgt
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 4
    scene.cycles.device = "CPU"
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.ops.object.bake(type="DIFFUSE", pass_filter={"COLOR"}, margin=4, use_clear=True)
    path = os.path.join(out_dir, "%s_0.png" % slug)
    target.filepath_raw = path
    target.file_format = "PNG"
    target.save()
    # One plain material on the baked UVs.
    mat = bpy.data.materials.new(slug + "_baked")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Roughness"].default_value = 0.8
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = target
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    me.materials.clear()
    me.materials.append(mat)
    # Removing a layer invalidates Python references to the others: look the bake layer up again.
    me.uv_layers.remove(me.uv_layers[src_uv])
    me.uv_layers["BakeUV"].name = "UVMap"
    print("[props] %s baked vertex colour into %s" % (slug, os.path.basename(path)), flush=True)


# ------------------------------------------------------------------ materials ---
#
# What Unity's Standard shader gets for each prop material is decided here, from the source
# material, and written into Tools/hubart/hub_props.json ("materials", per prop) by
# convert_props.py; HubPropImportPostprocessor applies exactly that on import. The FBX keeps only
# the base-colour, normal and emission images; glTF's ORM image (R occlusion, G roughness,
# B metal) is read here and reduced to one smoothness and one metallic value per material,
# because Standard has no slot for that channel packing.


def _uv_samples(ob, mat_index, count=20000):
    """UV0 points spread over the material's faces in proportion to their UV area (the texels it
    shows, each about equally weighted). Face corners alone would over-weight a low-poly model's
    border (a painting's four corners all sit on its frame). Seeded, so a rerun gives the same
    values."""
    import numpy as np
    me = ob.data
    uv = me.uv_layers.active
    if uv is None:
        return None
    me.calc_loop_triangles()
    tris = [t.loops[:] for t in me.loop_triangles if t.material_index == mat_index]
    if not tris:
        return None
    pts = np.array([[uv.data[li].uv[:] for li in t] for t in tris], dtype=np.float64)  # (n, 3, 2)
    e1, e2 = pts[:, 1] - pts[:, 0], pts[:, 2] - pts[:, 0]
    area = 0.5 * np.abs(e1[:, 0] * e2[:, 1] - e1[:, 1] * e2[:, 0])
    if area.sum() <= 0:
        return pts.reshape(-1, 2).astype(np.float32)
    rng = np.random.default_rng(0)
    pick = rng.choice(len(tris), size=count, p=area / area.sum())
    r1, r2 = rng.random(count), rng.random(count)
    flip = r1 + r2 > 1
    r1[flip], r2[flip] = 1 - r1[flip], 1 - r2[flip]
    out = pts[pick, 0] + e1[pick] * r1[:, None] + e2[pick] * r2[:, None]
    return out.astype(np.float32)


def _sample(image, uvs):
    import numpy as np
    w, h = image.size
    px = np.array(image.pixels[:], dtype=np.float32).reshape(h, w, image.channels)
    u = np.clip((uvs[:, 0] % 1.0) * w, 0, w - 1).astype(int)
    v = np.clip((uvs[:, 1] % 1.0) * h, 0, h - 1).astype(int)
    return px[v, u]


def _pixels(image):
    import numpy as np
    w, h = image.size
    return np.array(image.pixels[:], dtype=np.float32).reshape(h, w, image.channels)


def _scalar_map(socket):
    """The value a scalar BSDF input takes at every texel of its image (an h x w array, in
    Blender's bottom-up row order), a float for a constant, or None for a graph this does not
    follow. Same graph rules as _scalar."""
    if not socket.links:
        return float(socket.default_value)
    node = socket.links[0].from_node
    out = socket.links[0].from_socket
    if node.type == "MATH" and node.operation == "MULTIPLY":
        a, b = _scalar_map(node.inputs[0]), _scalar_map(node.inputs[1])
        if a is None or b is None:
            return None
        if not isinstance(a, float) and not isinstance(b, float) and a.shape != b.shape:
            return None
        return a * b
    if node.type in ("SEPARATE_COLOR", "SEPRGB", "SEPCOLOR"):
        src = node.inputs[0].links[0].from_node if node.inputs[0].links else None
        if src is None or src.type != "TEX_IMAGE" or src.image is None:
            return None
        channel = {"Red": 0, "Green": 1, "Blue": 2, "R": 0, "G": 1, "B": 2}[out.name]
        return _pixels(src.image)[..., channel]
    if node.type == "TEX_IMAGE" and node.image is not None:
        return _pixels(node.image)[..., 0]
    return None


# A material whose roughness or metallic varies this much (standard deviation over the texels it
# shows) gets a Unity metallic-gloss image (R metallic, A smoothness) instead of constants: the
# trophy's gold cup and black base, the beam's worn and smooth faces (Lead 2026-11-27).
GLOSS_MAP_STD = 0.2


def _gloss_map(ob, mat, slug, index, out_dir, cap):
    """Writes <slug>_mg<index>.png (R = G = B metallic, A = 1 - roughness, linear) from the
    material's roughness/metallic graph, at its image's size (capped); returns the file name, or
    None when the graph has no image or the two images differ in size."""
    import numpy as np
    bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    rough = _scalar_map(bsdf.inputs["Roughness"])
    metal = _scalar_map(bsdf.inputs["Metallic"])
    if rough is None or metal is None or (isinstance(rough, float) and isinstance(metal, float)):
        return None
    shape = rough.shape if not isinstance(rough, float) else metal.shape
    if not isinstance(metal, float) and metal.shape != shape:
        return None
    rough = np.broadcast_to(np.clip(rough, 0, 1), shape)
    metal = np.broadcast_to(np.clip(metal, 0, 1), shape)
    h, w = shape
    px = np.empty((h, w, 4), dtype=np.float32)
    px[..., 0] = px[..., 1] = px[..., 2] = metal
    px[..., 3] = 1.0 - rough
    name = "%s_mg%d" % (slug, index)
    img = bpy.data.images.new(name, w, h, alpha=True, float_buffer=False)
    img.colorspace_settings.name = "Non-Color"
    img.alpha_mode = "STRAIGHT"
    img.pixels.foreach_set(px.ravel())
    if max(w, h) > cap:
        k = cap / max(w, h)
        img.scale(max(1, int(round(w * k))), max(1, int(round(h * k))))
    path = os.path.join(out_dir, name + ".png")
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    return name + ".png"


def _scalar(socket, uvs):
    """Mean value a scalar BSDF input takes over the material's texels: a constant, an image
    channel (through a Separate node), or a product with a factor (a Math multiply)."""
    if not socket.links:
        return float(socket.default_value)
    node = socket.links[0].from_node
    out = socket.links[0].from_socket
    if node.type == "MATH":
        values = [_scalar(i, uvs) for i in node.inputs[:2]]
        return values[0] * values[1] if node.operation == "MULTIPLY" else values[0]
    if node.type in ("SEPARATE_COLOR", "SEPRGB", "SEPCOLOR"):
        src = node.inputs[0].links[0].from_node if node.inputs[0].links else None
        if src is None or src.type != "TEX_IMAGE" or src.image is None or uvs is None:
            return 0.0
        channel = {"Red": 0, "Green": 1, "Blue": 2, "R": 0, "G": 1, "B": 2}[out.name]
        return float(_sample(src.image, uvs)[:, channel].mean())
    if node.type == "TEX_IMAGE" and node.image is not None and uvs is not None:
        return float(_sample(node.image, uvs)[:, 0].mean())
    return float(socket.default_value) if hasattr(socket, "default_value") else 0.0


def _bake_scalar(nt, socket, value):
    for link in list(socket.links):
        nt.links.remove(link)
    socket.default_value = value


def _normal_image(bsdf):
    links = bsdf.inputs["Normal"].links
    if not links or links[0].from_node.type != "NORMAL_MAP":
        return None, 1.0
    nm = links[0].from_node
    img = upstream_image(nm.inputs["Color"])
    return (img.image if img is not None else None), float(nm.inputs["Strength"].default_value)


def analyse_materials(ob, entry, out_dir, slug):
    """One record per material (Unity's material description name = the Blender material name):
    render mode, cut-off, back faces, smoothness and metallic (the means over the texels the
    material shows), emission, and - when either varies by GLOSS_MAP_STD or more - a
    metallic-gloss image. Bakes roughness/metallic down to constants and drops the ORM image
    nodes, so the FBX names only the images Unity uses."""
    import numpy as np
    records = []
    cap = int(entry.get("maxTexture", 1024))
    for index, mat in enumerate(ob.data.materials):
        if mat is None or not mat.use_nodes:
            continue
        nt = mat.node_tree
        bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
        if bsdf is None:
            continue
        uvs = _uv_samples(ob, index)
        roughness = min(1.0, max(0.0, _scalar(bsdf.inputs["Roughness"], uvs)))
        metallic = min(1.0, max(0.0, _scalar(bsdf.inputs["Metallic"], uvs)))
        spread = 0.0
        for sock in ("Roughness", "Metallic"):
            m = _scalar_map(bsdf.inputs[sock])
            if m is not None and not isinstance(m, float) and uvs is not None:
                hh, ww = m.shape
                u = np.clip((uvs[:, 0] % 1.0) * ww, 0, ww - 1).astype(int)
                v = np.clip((uvs[:, 1] % 1.0) * hh, 0, hh - 1).astype(int)
                spread = max(spread, float(m[v, u].std()))
        gloss_file = _gloss_map(ob, mat, slug, index, out_dir, cap) if spread >= GLOSS_MAP_STD else None
        print("[props]   %s roughness/metallic spread %.3f%s" % (
            mat.name, spread, " -> metallic-gloss map" if gloss_file else ""), flush=True)
        _bake_scalar(nt, bsdf.inputs["Roughness"], roughness)
        _bake_scalar(nt, bsdf.inputs["Metallic"], metallic)
        # glTF MASK (leaves) and BLEND (the window: its panes are fully transparent texels) both
        # become Standard Cutout: no sorting, no half-transparent ghosting, works with baking.
        cut = mat.blend_method in ("CLIP", "BLEND", "HASHED")
        record = {
            "name": mat.name,
            "mode": "cutout" if cut else "opaque",
            "smoothness": round(1.0 - roughness, 3),
            "metallic": round(metallic, 3),
        }
        if gloss_file:
            record["metallicGloss"] = gloss_file
        if cut:
            record["cutoff"] = round(float(mat.alpha_threshold), 3) if mat.blend_method == "CLIP" else 0.5
        # glTF doubleSided -> the importer turns back-face culling off; Standard culls, so the
        # converter builds the back faces of cut-out leaves (CLIP) into the mesh. A window (BLEND)
        # is seen from the room side only and does not get them.
        record["backFaces"] = bool(mat.blend_method == "CLIP" and not mat.use_backface_culling)
        strength = float(bsdf.inputs["Emission Strength"].default_value) if "Emission Strength" in bsdf.inputs else 1.0
        emission = list(bsdf.inputs["Emission"].default_value)[:3]
        if max(emission) * strength > 0.01:
            record["emission"] = [round(c * strength, 3) for c in emission]
        records.append(record)
    # Keep only what Standard uses: the base-colour image and the normal map. Everything else
    # (the ORM image, the glTF occlusion group, separate/math nodes) is removed, so neither the FBX
    # nor the texture folder carries an image no material slot reads.
    for mat in ob.data.materials:
        if mat is None or not mat.use_nodes:
            continue
        nt = mat.node_tree
        bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
        keep = {bsdf, next((n for n in nt.nodes if n.type == "OUTPUT_MATERIAL"), None)}
        base = base_colour_image(mat)
        if base is not None:
            keep.add(base)
        links = bsdf.inputs["Normal"].links if bsdf is not None else []
        if links and links[0].from_node.type == "NORMAL_MAP":
            keep.add(links[0].from_node)
            img = upstream_image(links[0].from_node.inputs["Color"])
            if img is not None:
                keep.add(img)
                nt.links.new(img.outputs["Color"], links[0].from_node.inputs["Color"])
        for n in list(nt.nodes):
            if n not in keep:
                nt.nodes.remove(n)
    return records


def build_back_faces(ob, records):
    """Duplicate, with flipped winding, the faces of every material whose record says
    backFaces (cut-out leaves): Standard draws front faces only."""
    import bmesh
    wanted = {i for i, m in enumerate(ob.data.materials) if m is not None and any(
        r["name"] == m.name and r.get("backFaces") for r in records)}
    if not wanted:
        return 0
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    faces = [f for f in bm.faces if f.material_index in wanted]
    dup = bmesh.ops.duplicate(bm, geom=faces)
    new_faces = [g for g in dup["geom"] if isinstance(g, bmesh.types.BMFace)]
    bmesh.ops.reverse_faces(bm, faces=new_faces, flip_multires=False)
    bm.to_mesh(ob.data)
    bm.free()
    return len(new_faces)


def convert(entry, out_root):
    reset()
    slug = entry["slug"]
    bpy.ops.import_scene.gltf(filepath=entry["glb"])
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    bpy.ops.object.select_all(action="DESELECT")
    for o in meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active
    world = ob.matrix_world.copy()
    ob.parent = None
    ob.matrix_world = world
    # Source fixes recorded in the manifest: "rotateDeg" (Blender XYZ degrees, e.g. a beam
    # modelled standing up laid along Unity z) and "scale" (a source authored at the wrong size).
    if entry.get("rotateDeg"):
        from mathutils import Euler
        ob.matrix_world = Euler([math.radians(d) for d in entry["rotateDeg"]], "XYZ").to_matrix().to_4x4() @ ob.matrix_world
    if entry.get("scale"):
        from mathutils import Matrix
        ob.matrix_world = Matrix.Scale(float(entry["scale"]), 4) @ ob.matrix_world
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    for o in list(bpy.context.scene.objects):
        if o != ob:
            bpy.data.objects.remove(o, do_unlink=True)
    ob.name = slug
    ob.data.name = slug
    # Origin at the bottom centre of the bounds (Blender z is up).
    xs = [v.co.x for v in ob.data.vertices]
    ys = [v.co.y for v in ob.data.vertices]
    zs = [v.co.z for v in ob.data.vertices]
    cx, cy, z0 = (min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, min(zs)
    for v in ob.data.vertices:
        v.co.x -= cx
        v.co.y -= cy
        v.co.z -= z0
    ob.data.update()

    if entry.get("extraTextures"):
        for m in ob.data.materials:
            bind_extra_textures(m, entry["extraTextures"])
    for m in ob.data.materials:
        if m and m.use_nodes:
            direct_base_colour(m)
    drop_glass(ob)
    if entry.get("decimate"):
        decimate(ob, entry["decimate"])

    out = os.path.join(out_root, slug)
    os.makedirs(out, exist_ok=True)
    for f in os.listdir(out):  # a re-run must not leave textures the FBX no longer uses
        os.remove(os.path.join(out, f))
    if entry.get("flatDisc"):
        flat_disc(ob, entry["flatDisc"], out, slug)
    elif entry.get("bakeVertexColour"):
        chroma = vertex_colour_chroma(ob)
        print("[props] %s vertex colour chroma %.3f" % (slug, chroma), flush=True)
        bake_vertex_colour(ob, out, slug, int(entry.get("maxTexture", 1024)))
    records = analyse_materials(ob, entry, out, slug)
    back = build_back_faces(ob, records)
    if back:
        print("[props] %s built %d back faces for cut-out surfaces" % (slug, back), flush=True)
    cap = int(entry.get("maxTexture", 1024))
    saved = 0
    files = {}
    for i, img in enumerate(sorted({n.image for m in ob.data.materials if m and m.use_nodes
                                    for n in m.node_tree.nodes if n.type == "TEX_IMAGE" and n.image},
                                   key=lambda im: im.name)):
        w, h = img.size
        if max(w, h) > cap:
            k = cap / max(w, h)
            img.scale(max(1, int(round(w * k))), max(1, int(round(h * k))))
        path = os.path.join(out, "%s_%d.png" % (slug, i))
        img.filepath_raw = path
        img.file_format = "PNG"
        img.save()
        img.filepath = path
        if img.packed_file:
            img.unpack(method="REMOVE")
        files[img.name] = os.path.basename(path)
        saved += 1
    # Which file each material shows, for the import rules (normal maps, cut-out alpha).
    for mat in ob.data.materials:
        rec = next((r for r in records if mat is not None and r["name"] == mat.name), None)
        if rec is None or not mat.use_nodes:
            continue
        bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
        base = base_colour_image(mat)
        if base is not None and base.image.name in files:
            rec["baseColor"] = files[base.image.name]
        normal, strength = _normal_image(bsdf)
        if normal is not None and normal.name in files:
            rec["normal"] = files[normal.name]
            rec["normalScale"] = round(strength, 3)

    fbx = os.path.join(out, slug + ".fbx")
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=fbx, use_selection=True, apply_scale_options="FBX_SCALE_UNITS",
        axis_forward="-Z", axis_up="Y", bake_space_transform=True, object_types={"MESH"},
        mesh_smooth_type="FACE", add_leaf_bones=False, use_mesh_modifiers=True,
        path_mode="RELATIVE", embed_textures=False)
    tris = sum(len(p.vertices) - 2 for p in ob.data.polygons)
    size = (max(xs) - min(xs), max(zs) - min(zs), max(ys) - min(ys))  # Unity x, y(up), z
    print("[props] %s tris=%d size=(%.3f, %.3f, %.3f) materials=%d textures=%d fbx_bytes=%d" % (
        slug, tris, size[0], size[1], size[2], len(records), saved, os.path.getsize(fbx)), flush=True)
    for r in records:
        print("[props]   %s" % json.dumps(r), flush=True)
    return {"slug": slug, "triangles": tris, "size": [round(s, 4) for s in size], "materials": records,
            "textures": saved}


def main():
    manifest, out_root = args()
    with open(manifest, encoding="utf-8") as fh:
        entries = json.load(fh)
    report = [convert(e, out_root) for e in entries]
    with open(os.path.join(out_root, "props_report.json"), "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)


if __name__ == "__main__":
    main()
