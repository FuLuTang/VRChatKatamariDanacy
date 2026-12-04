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
    if "occlusion" in extra:
        # a separate AO image (the Fab stool's _AO.tga): kept on the material for _occlusion_map
        img = nt.nodes.new("ShaderNodeTexImage")
        img.image = bpy.data.images.load(extra["occlusion"])
        img.image.colorspace_settings.name = "Non-Color"
        img.name = img.label = "ExtraOcclusion"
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


# Reach of the ambient occlusion baked into a re-unwrapped prop (the bookcase: its shelf depth).
BAKE_AO_DISTANCE_M = 0.3


def _bake_into(ob, name, size, kind, scene):
    """Bakes one Cycles pass (NORMAL in tangent space, or AO) of ob into a new Non-Color image on
    its active UVs, through an image node made active in every material."""
    img = bpy.data.images.new(name, size, size, alpha=False)
    img.colorspace_settings.name = "Non-Color"
    for m in ob.data.materials:
        nt = m.node_tree
        node = nt.nodes.new("ShaderNodeTexImage")
        node.image = img
        for n in nt.nodes:
            n.select = False
        node.select = True
        nt.nodes.active = node
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    if kind == "NORMAL":
        bpy.ops.object.bake(type="NORMAL", normal_space="TANGENT", margin=4, use_clear=True)
    else:
        bpy.ops.object.bake(type="AO", margin=4, use_clear=True)
    for m in ob.data.materials:  # the bake nodes would be exported as extra images
        for n in [n for n in m.node_tree.nodes if n.type == "TEX_IMAGE" and n.image is img]:
            m.node_tree.nodes.remove(n)
    return img


# What a prop's COLOR_0 becomes (Lead 2026-11-29: the probe-lit props need their occlusion):
# colourful (chroma >= VC_COLOUR_CHROMA, one opaque material) -> baked into the base colour on new
# UVs (bake_vertex_colour); grey ambient occlusion darker than VC_OCCLUSION_MEAN on average -> an
# occlusion image, on UV0 when its charts overlap at most VC_UV0_OVERLAP, else on new UVs
# together with the base colour and normal map (unwrap_with_occlusion). Anything else is dropped
# (printed).
VC_COLOUR_CHROMA = 0.1
# A vertex colour corner greyer than this (max - min channel) is occlusion, not colour.
VC_GREY_CHROMA = 0.06
VC_OCCLUSION_MEAN = 0.95
VC_UV0_OVERLAP = 0.08


def uv_overlap(me, grid=256):
    """Share of the used UV0 texels (grid x grid) covered by more than one triangle."""
    import numpy as np
    uv = me.uv_layers.active
    if uv is None:
        return 1.0
    me.calc_loop_triangles()
    cov = np.zeros((grid, grid), np.int32)
    for t in me.loop_triangles:
        pts = np.array([uv.data[l].uv[:] for l in t.loops]) * grid
        lo = np.floor(pts.min(0)).astype(int)
        hi = np.ceil(pts.max(0)).astype(int)
        xs, ys = np.meshgrid(np.arange(max(lo[0], 0), min(hi[0], grid)) + .5, np.arange(max(lo[1], 0), min(hi[1], grid)) + .5)
        if xs.size == 0:
            continue
        a, b, c = pts
        d1 = (b[0] - a[0]) * (ys - a[1]) - (b[1] - a[1]) * (xs - a[0])
        d2 = (c[0] - b[0]) * (ys - b[1]) - (c[1] - b[1]) * (xs - b[0])
        d3 = (a[0] - c[0]) * (ys - c[1]) - (a[1] - c[1]) * (xs - c[0])
        inside = ((d1 >= 0) & (d2 >= 0) & (d3 >= 0)) | ((d1 <= 0) & (d2 <= 0) & (d3 <= 0))
        cov[ys[inside].astype(int), xs[inside].astype(int)] += 1
    return float((cov > 1).sum()) / max(int((cov > 0).sum()), 1)


def vertex_colour_plan(ob, entry, all_meshes_coloured):
    """'colour', 'occlusion-uv0', 'occlusion-unwrap' or 'none' for the prop's COLOR_0 (see above)."""
    import numpy as np
    if entry.get("bakeVertexColour"):
        return "colour"
    me = ob.data
    if not me.color_attributes or not all_meshes_coloured:
        return "none"
    a = me.color_attributes[0]
    arr = np.zeros(len(a.data) * 4, dtype=np.float32)
    a.data.foreach_get("color", arr)
    rgb = arr.reshape(-1, 4)[:, :3]
    chroma = float((rgb.max(axis=1) - rgb.min(axis=1)).mean())
    mean = float(rgb.mean())
    mats = [m for m in me.materials if m is not None]
    opaque = all(m.blend_method == "OPAQUE" for m in mats)
    emissive = any(n.type == "BSDF_PRINCIPLED" and max(list(n.inputs["Emission"].default_value)[:3]) > 0.01
                   for m in mats if m.use_nodes for n in m.node_tree.nodes)
    overlap = uv_overlap(me)
    print("[props] %s vertex colour mean %.3f chroma %.3f, UV0 overlap %.1f%%" % (ob.name, mean, chroma, 100 * overlap), flush=True)
    if chroma >= VC_COLOUR_CHROMA:
        return "colour" if len(mats) == 1 and opaque else "none"
    if mean >= VC_OCCLUSION_MEAN:
        return "none"
    if overlap <= VC_UV0_OVERLAP:
        return "occlusion-uv0"
    return "occlusion-unwrap" if len(mats) == 1 and opaque and not emissive else "none"


def _occlusion_emission(mat, colour_name):
    """Points the material's output at an emission of vertex colour x its glTF occlusion (when
    linked); returns the previous surface link's socket to restore."""
    nt = mat.node_tree
    out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
    prev = out.inputs["Surface"].links[0].from_socket if out.inputs["Surface"].links else None
    vc = nt.nodes.new("ShaderNodeVertexColor")
    vc.layer_name = colour_name
    em = nt.nodes.new("ShaderNodeEmission")
    sock = _occlusion_socket(mat)
    if sock is not None:
        mul = nt.nodes.new("ShaderNodeMath")
        mul.operation = "MULTIPLY"
        sep = nt.nodes.new("ShaderNodeSeparateColor")
        nt.links.new(vc.outputs["Color"], sep.inputs["Color"])
        nt.links.new(sep.outputs["Red"], mul.inputs[0])
        nt.links.new(sock.links[0].from_socket, mul.inputs[1])
        nt.links.new(mul.outputs["Value"], em.inputs["Color"])
    else:
        nt.links.new(vc.outputs["Color"], em.inputs["Color"])
    nt.links.new(em.outputs["Emission"], out.inputs["Surface"])
    return prev


def _bake_emission(ob, name, size, scene, colour=False):
    """Bakes the materials' current emission into a new image on the active UVs (Non-Color, or
    sRGB for a colour image)."""
    img = bpy.data.images.new(name, size, size, alpha=False)
    img.colorspace_settings.name = "sRGB" if colour else "Non-Color"
    for m in ob.data.materials:
        nt = m.node_tree
        node = nt.nodes.new("ShaderNodeTexImage")
        node.image = img
        for n in nt.nodes:
            n.select = False
        node.select = True
        nt.nodes.active = node
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.bake(type="EMIT", margin=4, use_clear=True)
    for m in ob.data.materials:
        for n in [n for n in m.node_tree.nodes if n.type == "TEX_IMAGE" and n.image is img]:
            m.node_tree.nodes.remove(n)
    return img


def _spread(socket, uvs):
    """Standard deviation of a scalar BSDF input over the sampled texels (0 for a constant)."""
    import numpy as np
    m = _scalar_map(socket)
    if m is None or isinstance(m, float) or uvs is None:
        return 0.0
    h, w = m.shape
    u = np.clip((uvs[:, 0] % 1.0) * w, 0, w - 1).astype(int)
    v = np.clip((uvs[:, 1] % 1.0) * h, 0, h - 1).astype(int)
    return float(m[v, u].std())


def _bake_metallic_gloss(ob, mat, bsdf, slug, size, scene, out_dir):
    """Bakes metallic and 1 - roughness (as emission, read on the source UVs) onto the active
    (new) UVs and writes <slug>_mg0.png (R metallic, A smoothness, linear); returns its name."""
    import numpy as np
    nt = mat.node_tree
    out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
    prev = out.inputs["Surface"].links[0].from_socket if out.inputs["Surface"].links else None
    em = nt.nodes.new("ShaderNodeEmission")
    chans = []
    for sock_name, invert in (("Metallic", False), ("Roughness", True)):
        sock = bsdf.inputs[sock_name]
        val = nt.nodes.new("ShaderNodeValue")
        val.outputs[0].default_value = float(sock.default_value)
        src = sock.links[0].from_socket if sock.links else val.outputs[0]
        if invert:
            inv = nt.nodes.new("ShaderNodeMath")
            inv.operation = "SUBTRACT"
            inv.inputs[0].default_value = 1.0
            nt.links.new(src, inv.inputs[1])
            src = inv.outputs[0]
        nt.links.new(src, em.inputs["Color"])
        nt.links.new(em.outputs["Emission"], out.inputs["Surface"])
        chans.append(_pixels(_bake_emission(ob, "%s_%s" % (slug, sock_name), size, scene))[..., 0].copy())
    if prev is not None:
        nt.links.new(prev, out.inputs["Surface"])
    h, w = chans[0].shape
    px = np.zeros((h, w, 4), dtype=np.float32)
    px[..., 0] = px[..., 1] = px[..., 2] = chans[0]
    px[..., 3] = chans[1]
    name = "%s_mg0" % slug
    img = bpy.data.images.new(name, w, h, alpha=True)
    img.colorspace_settings.name = "Non-Color"
    img.pixels.foreach_set(px.ravel())
    img.filepath_raw = os.path.join(out_dir, name + ".png")
    img.file_format = "PNG"
    img.save()
    return name + ".png"


def _cycles(scene, samples):
    scene.render.engine = "CYCLES"
    scene.cycles.samples = samples
    scene.cycles.device = "CPU"


def bake_vertex_occlusion_uv0(ob, out_dir, slug, size):
    """The grey COLOR_0 (x the glTF occlusion) baked into <slug>_ao0.png on UV0, which every
    material then names as its occlusion: its charts barely overlap, so nothing else changes."""
    scene = bpy.context.scene
    _cycles(scene, 1)
    name = ob.data.color_attributes[0].name
    prev = {m.name: _occlusion_emission(m, name) for m in ob.data.materials}
    ao = _bake_emission(ob, slug + "_vcAO", size, scene)
    for m in ob.data.materials:
        out = next(n for n in m.node_tree.nodes if n.type == "OUTPUT_MATERIAL")
        if prev[m.name] is not None:
            m.node_tree.links.new(prev[m.name], out.inputs["Surface"])
        m["occlusion_file"] = "%s_ao0.png" % slug
    ao.filepath_raw = os.path.join(out_dir, "%s_ao0.png" % slug)
    ao.file_format = "PNG"
    ao.save()
    print("[props] %s baked vertex-colour occlusion on UV0" % slug, flush=True)


def unwrap_with_occlusion(ob, out_dir, slug, size, uvs_cap=None):
    """For a single opaque material whose UV0 charts overlap (shared texels): new non-overlapping
    UVs carrying the base colour, the shading normal (tangent space) and the grey COLOR_0 x glTF
    occlusion, each baked from the source maps on the old UVs. Smoothness and metallic become the
    source's means (a metallic-gloss image on the old UVs would not fit the new ones)."""
    me = ob.data
    mat = me.materials[0]
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    uvs = _uv_samples(ob, 0)
    rough = min(1.0, max(0.0, _scalar(bsdf.inputs["Roughness"], uvs)))
    metal = min(1.0, max(0.0, _scalar(bsdf.inputs["Metallic"], uvs)))
    spread = max(_spread(bsdf.inputs["Roughness"], uvs), _spread(bsdf.inputs["Metallic"], uvs))
    src_uv = me.uv_layers.active.name
    bake_uv = me.uv_layers.new(name="BakeUV")
    me.uv_layers.active = bake_uv
    bpy.context.view_layer.objects.active = ob
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(66), island_margin=0.004)
    bpy.ops.object.mode_set(mode="OBJECT")
    uvn = nt.nodes.new("ShaderNodeUVMap")
    uvn.uv_map = src_uv
    for n in list(nt.nodes):  # every source image reads the old UVs
        if n.type == "TEX_IMAGE":
            nt.links.new(uvn.outputs["UV"], n.inputs["Vector"])
    scene = bpy.context.scene
    _cycles(scene, 4)
    base_src = base_colour_image(mat)
    base = None
    if base_src is not None:
        # as emission (not Cycles' diffuse colour pass, which is black where the surface is metal)
        out = next(n for n in nt.nodes if n.type == "OUTPUT_MATERIAL")
        prev = out.inputs["Surface"].links[0].from_socket if out.inputs["Surface"].links else None
        em = nt.nodes.new("ShaderNodeEmission")
        nt.links.new(base_src.outputs["Color"], em.inputs["Color"])
        nt.links.new(em.outputs["Emission"], out.inputs["Surface"])
        base = _bake_emission(ob, slug + "_unwrapped", size, scene, colour=True)
        if prev is not None:
            nt.links.new(prev, out.inputs["Surface"])
    normal = _bake_into(ob, slug + "_unwrappedN", size, "NORMAL", scene) if bsdf.inputs["Normal"].links else None
    gloss = None
    if spread >= GLOSS_MAP_STD:
        # metallic (R) and smoothness (A) vary over the model (the gold cup on its black base):
        # bake them onto the new UVs as one Unity metallic-gloss image
        gloss = _bake_metallic_gloss(ob, mat, bsdf, slug, size, scene, out_dir)
    prev = _occlusion_emission(mat, me.color_attributes[0].name)
    ao = _bake_emission(ob, slug + "_vcAO", size, scene)
    ao_file = "%s_ao0.png" % slug
    ao.filepath_raw = os.path.join(out_dir, ao_file)
    ao.file_format = "PNG"
    ao.save()
    new = bpy.data.materials.new(mat.name)  # same name: Unity's material record is found by it
    mat.name = mat.name + "_source"
    new.name = new.name.replace(".001", "")
    new.use_nodes = True
    new.use_backface_culling = mat.use_backface_culling  # the source's doubleSided
    new.blend_method = mat.blend_method
    n2 = new.node_tree
    b2 = next(n for n in n2.nodes if n.type == "BSDF_PRINCIPLED")
    b2.inputs["Roughness"].default_value = rough
    b2.inputs["Metallic"].default_value = metal
    if base is not None:
        t = n2.nodes.new("ShaderNodeTexImage")
        t.image = base
        n2.links.new(t.outputs["Color"], b2.inputs["Base Color"])
    else:
        b2.inputs["Base Color"].default_value = bsdf.inputs["Base Color"].default_value
    if normal is not None:
        t = n2.nodes.new("ShaderNodeTexImage")
        t.image = normal
        nm = n2.nodes.new("ShaderNodeNormalMap")
        n2.links.new(t.outputs["Color"], nm.inputs["Color"])
        n2.links.new(nm.outputs["Normal"], b2.inputs["Normal"])
    new["occlusion_file"] = ao_file
    if gloss:
        new["gloss_file"] = gloss
    me.materials.clear()
    me.materials.append(new)
    me.uv_layers.remove(me.uv_layers[src_uv])
    me.uv_layers["BakeUV"].name = "UVMap"
    print("[props] %s unwrapped: base colour, normal and vertex-colour occlusion on new UVs (roughness %.3f, metallic %.3f)"
          % (slug, rough, metal), flush=True)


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
    # The source's COLOR_0 mixes real colour (the book spines) with grey ambient occlusion (the
    # shelves' backs and undersides, down to 0.12): only the colour goes into the base colour, the
    # occlusion comes back as the geometric AO image below (with both, the shelves were black
    # holes, Lead 2026-11-29).
    import numpy as np
    col = me.color_attributes[0]
    arr = np.zeros(len(col.data) * 4, dtype=np.float32)
    col.data.foreach_get("color", arr)
    rgba = arr.reshape(-1, 4)
    grey = (rgba[:, :3].max(axis=1) - rgba[:, :3].min(axis=1)) < VC_GREY_CHROMA
    rgba[grey, :3] = 1.0
    col.data.foreach_set("color", rgba.ravel())
    print("[props] %s vertex colour: %d of %d grey corners (occlusion) set to white, colour kept"
          % (slug, int(grey.sum()), len(rgba)), flush=True)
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
        nlinks = bsdf.inputs["Normal"].links
        if nlinks and nlinks[0].from_node.type == "NORMAL_MAP":
            nimg = upstream_image(nlinks[0].from_node.inputs["Color"])
            if nimg is not None:  # the normal bake reads the source map on the source UVs
                nt.links.new(uvn.outputs["UV"], nimg.inputs["Vector"])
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
    # The source's normal map and its occlusion live on the old UVs too: bake the shading normal
    # (tangent space of the new UVs) and the model's own ambient occlusion (its shelves and
    # recesses; Unity lights the props by probes only, so this is the only occlusion they get).
    normal = _bake_into(ob, slug + "_bakedN", size, "NORMAL", scene)
    scene.cycles.samples = 64
    scene.world = scene.world or bpy.data.worlds.new("BakeWorld")
    scene.world.light_settings.distance = BAKE_AO_DISTANCE_M
    ao = _bake_into(ob, slug + "_bakedAO", size, "AO", scene)
    ao_file = "%s_ao0.png" % slug
    ao.filepath_raw = os.path.join(out_dir, ao_file)
    ao.file_format = "PNG"
    ao.save()
    # One plain material on the baked UVs (double-sided when any source material was).
    culled = all(m.use_backface_culling for m in me.materials if m is not None)
    mat = bpy.data.materials.new(slug + "_baked")
    mat.use_nodes = True
    mat.use_backface_culling = culled
    nt = mat.node_tree
    bsdf = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Roughness"].default_value = 0.8
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = target
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    ntex = nt.nodes.new("ShaderNodeTexImage")
    ntex.image = normal
    nmap = nt.nodes.new("ShaderNodeNormalMap")
    nt.links.new(ntex.outputs["Color"], nmap.inputs["Color"])
    nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    mat["occlusion_file"] = ao_file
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


# An occlusion image is written only where it darkens something: its mean over the texels the
# material shows is below this, or it varies at least OCCLUSION_STD.
OCCLUSION_MEAN = 0.97
OCCLUSION_STD = 0.02


def _occlusion_socket(mat):
    """The glTF importer's occlusion input ('glTF Material Output' group, Occlusion), when linked."""
    for n in mat.node_tree.nodes:
        if n.type == "GROUP" and n.node_tree is not None and n.node_tree.name.startswith("glTF") \
                and "Occlusion" in n.inputs and n.inputs["Occlusion"].links:
            return n.inputs["Occlusion"]
    return None


_OCCLUSION_DONE = {}  # (prop, source image) -> (file, stats): one occlusion image per source image


def _occlusion_map(mat, slug, index, out_dir, cap, uvs):
    """Writes <slug>_ao<index>.png (grey, linear) from the material's occlusion (glTF's ORM red
    channel, or an extra AO image) and returns the file name, or None when there is none or it
    is flat. Unity's Standard reads it as _OcclusionMap: the props are lit by light probes only,
    so this is the occlusion they get (Lead 2026-11-29)."""
    import numpy as np
    extra = mat.node_tree.nodes.get("ExtraOcclusion")
    sock = None if extra is not None and extra.image is not None else _occlusion_socket(mat)
    source = extra if sock is None else upstream_image(sock)
    key = (slug, source.image.name) if source is not None and source.image is not None else None
    if key in _OCCLUSION_DONE:  # another material of this prop reads the same image (split faces)
        return _OCCLUSION_DONE[key]
    if extra is not None and extra.image is not None:
        ao = _pixels(extra.image)[..., 0]
    else:
        ao = _scalar_map(sock) if sock is not None else None
    if ao is None or isinstance(ao, float):
        return None, None
    ao = np.clip(ao, 0, 1)
    if uvs is not None:
        hh, ww = ao.shape
        u = np.clip((uvs[:, 0] % 1.0) * ww, 0, ww - 1).astype(int)
        v = np.clip((uvs[:, 1] % 1.0) * hh, 0, hh - 1).astype(int)
        shown = ao[v, u]
        mean, std = float(shown.mean()), float(shown.std())
    else:
        mean, std = float(ao.mean()), float(ao.std())
    if mean > OCCLUSION_MEAN and std < OCCLUSION_STD:
        return None, (mean, std)
    h, w = ao.shape
    px = np.empty((h, w, 4), dtype=np.float32)
    px[..., 0] = px[..., 1] = px[..., 2] = ao
    px[..., 3] = 1.0
    name = "%s_ao%d" % (slug, index)
    img = bpy.data.images.new(name, w, h, alpha=True, float_buffer=False)
    img.colorspace_settings.name = "Non-Color"
    img.pixels.foreach_set(px.ravel())
    if max(w, h) > cap:
        k = cap / max(w, h)
        img.scale(max(1, int(round(w * k))), max(1, int(round(h * k))))
    img.filepath_raw = os.path.join(out_dir, name + ".png")
    img.file_format = "PNG"
    img.save()
    if key is not None:
        _OCCLUSION_DONE[key] = (name + ".png", (mean, std))
    return name + ".png", (mean, std)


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
        if mat.get("gloss_file"):
            gloss_file = mat["gloss_file"]  # baked onto new UVs (unwrap_with_occlusion)
        else:
            gloss_file = _gloss_map(ob, mat, slug, index, out_dir, cap) if spread >= GLOSS_MAP_STD else None
        print("[props]   %s roughness/metallic spread %.3f%s" % (
            mat.name, spread, " -> metallic-gloss map" if gloss_file else ""), flush=True)
        if mat.get("occlusion_file"):
            ao_file, ao_stats = mat["occlusion_file"], None
        else:
            ao_file, ao_stats = _occlusion_map(mat, slug, index, out_dir, cap, uvs)
        print("[props]   %s occlusion %s%s" % (mat.name, "none" if ao_stats is None and not ao_file else
              ("mean %.3f std %.3f" % ao_stats if ao_stats else "baked"), " -> " + ao_file if ao_file else ""), flush=True)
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
        if ao_file:
            record["occlusion"] = ao_file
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


def split_faces(ob, spec, slug):
    """Moves some faces of spec["material"] to a copy of it named spec["name"], so that material
    can get its own shader (hub_props.json "shader"; owner 2026-11-30). Which faces:
      "shade": {"maxHeightM", "minRadiusM"} - a lamp shade: within maxHeightM of the bottom and at
               least minRadiusM from the vertical axis (both sides; the rod and canopy stay);
      "alphaBelow": a - glass: faces whose base colour image is on average more transparent than
               a over the face (sampled), e.g. a window's panes inside its cut-out frame."""
    import numpy as np
    me = ob.data
    src = next((i for i, m in enumerate(me.materials) if m is not None and m.name == spec["material"]), None)
    if src is None:
        raise RuntimeError("%s: no material %s to split" % (slug, spec["material"]))
    part = me.materials[src].copy()
    part.name = spec["name"]
    me.materials.append(part)
    k = len(me.materials) - 1
    pick = []
    if "shade" in spec:
        top, r0 = spec["shade"]["maxHeightM"], spec["shade"]["minRadiusM"]
        pick = [p for p in me.polygons if p.material_index == src
                and p.center.z <= top and math.hypot(p.center.x, p.center.y) >= r0]
    elif "alphaBelow" in spec:
        node = base_colour_image(me.materials[src])
        if node is None:
            raise RuntimeError("%s: %s has no base colour image to split by" % (slug, spec["material"]))
        alpha = _pixels(node.image)[..., 3]
        h, w = alpha.shape
        uv = me.uv_layers.active
        rng = np.random.default_rng(0)
        for p in me.polygons:
            if p.material_index != src:
                continue
            corners = np.array([uv.data[li].uv[:] for li in p.loop_indices])
            wts = rng.random((16, len(corners)))
            pts = (wts / wts.sum(axis=1, keepdims=True)) @ corners
            u = np.clip((pts[:, 0] % 1.0) * (w - 1), 0, w - 1).astype(int)
            v = np.clip((pts[:, 1] % 1.0) * (h - 1), 0, h - 1).astype(int)
            if alpha[v, u].mean() < spec["alphaBelow"]:
                pick.append(p)
    else:
        raise RuntimeError("%s: split %s needs 'shade' or 'alphaBelow'" % (slug, spec["name"]))
    for p in pick:
        p.material_index = k
    area = sum(p.area for p in pick)
    print("[props] %s split: %d faces (%.3f m2) of %s -> %s" % (slug, len(pick), area, spec["material"], spec["name"]),
          flush=True)
    if not pick:
        raise RuntimeError("%s: split %s took no faces" % (slug, spec["name"]))


def bake_bulb_data(ob, spec, slug):
    """For HubLampShade: writes, per face corner, where the lamp's bulb is as seen from that
    corner into the mesh's only colour attribute (exported linear): R = dot(normal, direction to
    the bulb) * 0.5 + 0.5, G = distance to the bulb / 0.5 m (clamped to 1). The bulb is
    spec["heightM"] above the model's origin (its bottom centre) on its vertical axis. The shader
    reads these instead of the object transform: the hub's props are static-batched, and a
    batched renderer's object-to-world matrix is the identity (owner 2026-12-03: the shade's
    bulb terms came out nowhere). Corners of other materials get R 0.5, G 1 (no bulb)."""
    me = ob.data
    while me.color_attributes:  # removing one invalidates Python references to the others
        me.color_attributes.remove(me.color_attributes[0])
    col = me.color_attributes.new("BulbData", "FLOAT_COLOR", "CORNER")
    me.calc_normals_split()
    shade = {i for i, m in enumerate(me.materials) if m is not None and m.name == spec["material"]}
    if not shade:
        raise RuntimeError("%s: bulbData material %s is not on the mesh" % (slug, spec["material"]))
    from mathutils import Vector
    bulb = Vector((0.0, 0.0, spec["heightM"]))
    values = [0.0] * (len(me.loops) * 4)
    for poly in me.polygons:
        for li in poly.loop_indices:
            r, g = 0.5, 1.0
            if poly.material_index in shade:
                to = bulb - me.vertices[me.loops[li].vertex_index].co
                d = to.length
                to = to / d if d > 1e-6 else to
                # Which side faces the bulb is the face's winding's call (the side Unity draws);
                # the smoothed shading normal only refines it where it agrees: at the rim the
                # source smooths the outside into the inside, and those outer faces read as
                # inside (owner 2026-12-03: a white band round the shade's lower edge).
                side = poly.normal.dot(to)
                ndl = me.loops[li].normal.dot(to)
                if (ndl > 0.0) != (side > 0.0):
                    ndl = side
                r, g = ndl * 0.5 + 0.5, min(d / BULB_DATA_RANGE_M, 1.0)
            values[li * 4:li * 4 + 4] = (r, g, 0.0, 1.0)
    col.data.foreach_set("color", values)
    print("[props] %s bulb data for %s: bulb %.3f m above the origin" % (slug, spec["material"], spec["heightM"]),
          flush=True)


# The distance stored in bake_bulb_data's green channel spans 0..this (metres).
BULB_DATA_RANGE_M = 0.5


def agree_normals(ob, slug, when):
    """Turns every shading normal that points against its face's winding (more than 90 degrees
    from the geometric normal) to the winding's side and returns how many corners it turned.
    Unity draws a face by its winding (back faces culled) and lights it by its normal: a
    disagreeing normal makes a visible face shade as if it faced away (owner 2026-11-30: the
    bookcase's top and the book rows on it were black). Two tevy book rows ship that way; a
    face turned round by fix_double_sided must also carry its normal along."""
    me = ob.data
    me.calc_normals_split()
    normals = [l.normal.copy() for l in me.loops]
    turned = 0
    for poly in me.polygons:
        for li in poly.loop_indices:
            if normals[li].dot(poly.normal) < 0.0:
                normals[li].negate()
                turned += 1
    if turned:
        me.use_auto_smooth = True
        me.normals_split_custom_set(normals)
    print("[props] %s normals (%s): %d of %d corners turned to their face's side" % (slug, when, turned, len(normals)),
          flush=True)
    return turned


# Rays per side and reach for _sees_out, and how much more open the other side must be to turn
# an open sheet's face round.
OPEN_FACE_RAYS = 24
OPEN_FACE_REACH_M = 0.6
OPEN_FACE_MARGIN = 0.25


def _hemisphere(n, count):
    """count fixed directions spread over the hemisphere about n (a Fibonacci spiral)."""
    from mathutils import Vector
    up = Vector((0.0, 0.0, 1.0)) if abs(n.z) < 0.9 else Vector((1.0, 0.0, 0.0))
    t = n.cross(up).normalized()
    b = n.cross(t)
    out = []
    for i in range(count):
        z = (i + 0.5) / count  # cos of the angle from n
        r = math.sqrt(max(0.0, 1.0 - z * z))
        a = i * 2.399963
        out.append((t * (r * math.cos(a)) + b * (r * math.sin(a)) + n * z).normalized())
    return out


def _sees_out(bvh, face, side):
    """Share of rays from face's centre, over the hemisphere on its normal's side (side +1) or the
    other side (-1), that leave the model within OPEN_FACE_REACH_M."""
    n = face.normal * side
    o = face.calc_center_median() + n * 1e-4
    free = 0
    for d in _hemisphere(n, OPEN_FACE_RAYS):
        hit = bvh.ray_cast(o, d, OPEN_FACE_REACH_M)
        if hit[0] is None:
            free += 1
    return free / OPEN_FACE_RAYS


def fix_double_sided(ob, slug, phase="both"):
    """glTF doubleSided (the importer turns back-face culling off) on an opaque material: the
    source relies on both sides being drawn, Unity's Standard culls back faces. Per connected
    piece of such a material (vertices joined by position, so UV seams do not split it), faces wound
    against the rest of their piece are turned (Blender's recalculate-outside on a welded copy;
    the oak bench's seat top faced inwards); an open piece (a sheet: a pot's soil, a single-sided
    board) also gets its back faces built in. Custom normals are
    carried over (negated on turned and back faces). Lead 2026-11-29: the oak bench's seat and the
    aspidistra's pot showed their insides."""
    import bmesh
    me = ob.data
    wanted = {i for i, m in enumerate(me.materials) if m is not None and m.blend_method == "OPAQUE"
              and not m.use_backface_culling}
    if not wanted:
        return
    me.calc_normals_split()
    old_normals = {}
    for poly in me.polygons:
        for li in poly.loop_indices:
            old_normals[(poly.index, me.loops[li].vertex_index)] = tuple(me.loops[li].normal)
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    bm.verts.ensure_lookup_table()
    key = lambda v: (round(v.co.x, 4), round(v.co.y, 4), round(v.co.z, 4))
    faces = [f for f in bm.faces if f.material_index in wanted]
    parent = {f.index: f.index for f in faces}

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a
    by_vert = {}
    for f in faces:
        for v in f.verts:
            by_vert.setdefault(key(v), []).append(f.index)
    for fl in by_vert.values():
        r0 = find(fl[0])
        for fi in fl[1:]:
            r = find(fi)
            if r != r0:
                parent[r] = r0
    islands = {}
    for f in faces:
        islands.setdefault(find(f.index), []).append(f)
    from mathutils.bvhtree import BVHTree
    bvh = BVHTree.FromBMesh(bm)
    flip, double = [], []
    closed_ok = 0
    for isl in islands.values():
        edges = {}
        for f in isl:
            ks = [key(v) for v in f.verts]
            for i in range(len(ks)):
                e = tuple(sorted((ks[i], ks[(i + 1) % len(ks)])))
                edges[e] = edges.get(e, 0) + 1
        closed = all(c >= 2 for c in edges.values())
        # Which faces are wound against the rest: weld the piece by position in a scratch mesh,
        # let Blender make its winding consistent (outward for a closed piece), compare.
        tmp = bmesh.new()
        tv = {}
        made = []
        for f in isl:
            vs = []
            for v in f.verts:
                k = key(v)
                if k not in tv:
                    tv[k] = tmp.verts.new(v.co)
                vs.append(tv[k])
            try:
                made.append((f, tmp.faces.new(vs)))
            except ValueError:  # a face on the same corners twice (its own back face): leave it
                pass
        bmesh.ops.recalc_face_normals(tmp, faces=[t for _, t in made])
        tmp.normal_update()
        wrong = [f for f, t in made if f.normal.dot(t.normal) < 0]
        tmp.free()
        if closed:
            flip += wrong
            if not wrong:
                closed_ok += 1
        else:
            # An open piece (a sheet) has no inside to point away from; winding it consistently
            # turned a lamp shade's inner surface outwards. Each face instead faces the side it
            # is seen from: the side from which more rays leave the model (the bookcase's top
            # panel faced down into the case).
            flip += [f for f in isl if _sees_out(bvh, f, -1.0) > _sees_out(bvh, f, 1.0) + OPEN_FACE_MARGIN]
            double += isl
    flipped = {f.index for f in flip}
    flip_pieces = len({find(f.index) for f in flip})
    double_pieces = len({find(f.index) for f in double})
    n_faces = len(bm.faces)
    if phase == "double":
        flip = []  # oriented already (phase "orient", before the bakes)
        flipped = set()
        flip_pieces = 0
    if phase == "orient":
        double = []  # back faces come after the bakes
        double_pieces = 0
    if flip:
        bmesh.ops.reverse_faces(bm, faces=flip, flip_multires=False)
    face_src, vert_src = {}, {}
    if double:
        dup = bmesh.ops.duplicate(bm, geom=double)
        new_faces = [g for g in dup["geom"] if isinstance(g, bmesh.types.BMFace)]
        for src, dst in dup["face_map"].items():
            if isinstance(src, bmesh.types.BMFace):
                face_src[dst] = src.index
        for src, dst in dup["vert_map"].items():
            if isinstance(src, bmesh.types.BMVert):
                vert_src[dst] = src.index
        bmesh.ops.reverse_faces(bm, faces=new_faces, flip_multires=False)
        bm.faces.index_update()
        bm.verts.index_update()
        face_src = {f.index: i for f, i in face_src.items()}
        vert_src = {v.index: i for v, i in vert_src.items()}
    bm.to_mesh(me)
    bm.free()
    normals = []
    for poly in me.polygons:
        src = poly.index if poly.index < n_faces else face_src[poly.index]
        sign = -1.0 if (poly.index >= n_faces or src in flipped) else 1.0
        for li in poly.loop_indices:
            vi = me.loops[li].vertex_index
            n = old_normals.get((src, vert_src.get(vi, vi)), (0.0, 0.0, 1.0))
            normals.append((sign * n[0], sign * n[1], sign * n[2]))
    me.use_auto_smooth = True
    me.normals_split_custom_set(normals)
    print("[props] %s double-sided (%s): %d closed pieces fine, %d turned the right way round (%d faces), "
          "%d open pieces given back faces (%d faces)" % (slug, phase, closed_ok, flip_pieces, len(flip),
                                                          double_pieces, len(double)), flush=True)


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
    all_coloured = all(bool(o.data.color_attributes) for o in meshes)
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
    for spec in entry.get("split", []):
        split_faces(ob, spec, slug)
    if not entry.get("flatDisc"):
        # Winding first, so the bakes below (ambient occlusion, normal map) see each face from
        # its outer side: the bookcase's top panel faced into the case and baked black.
        fix_double_sided(ob, slug, "orient")
        agree_normals(ob, slug, "source")

    out = os.path.join(out_root, slug)
    os.makedirs(out, exist_ok=True)
    for f in os.listdir(out):  # a re-run must not leave textures the FBX no longer uses
        os.remove(os.path.join(out, f))
    if entry.get("flatDisc"):
        flat_disc(ob, entry["flatDisc"], out, slug)
    else:
        plan = vertex_colour_plan(ob, entry, all_coloured)
        size = int(entry.get("bakeSize", entry.get("maxTexture", 1024)))
        print("[props] %s vertex colour -> %s" % (slug, plan), flush=True)
        if plan == "colour":
            bake_vertex_colour(ob, out, slug, int(entry.get("maxTexture", 1024)))
        elif plan == "occlusion-uv0":
            bake_vertex_occlusion_uv0(ob, out, slug, size)
        elif plan == "occlusion-unwrap":
            unwrap_with_occlusion(ob, out, slug, size)
        # After the bakes: a back face built now would sit on its front face and swallow every AO
        # ray (and give the re-unwrap overlapping charts).
        fix_double_sided(ob, slug, "double")
        agree_normals(ob, slug, "final")
        if entry.get("bulbData"):
            bake_bulb_data(ob, entry["bulbData"], slug)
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
        colors_type="LINEAR",  # data in the colours (bake_bulb_data), not sRGB colour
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
