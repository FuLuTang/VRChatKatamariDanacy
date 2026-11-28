"""Bakes the hall's lightmap in Blender (Cycles) into the layout Unity allocated.

Input: the lightmap layout Unity exported (VRC Katamari/Hub/Lighting/Export Lightmap Layout,
`.work/hub_bake/lightmap_layout.json`): the lightmap files, where each room renderer sits in them
(lightmapIndex + scaleOffset over its UVLightmap layer), the lights (hub-local Unity axes), the
AO and bake settings, the input and layout hashes.

What it bakes: diffuse light without colour (direct + indirect) times the AO factor
lerp(1, AO, strength), times the exposure - the light a white surface receives, which Unity
multiplies by each material's colour. The room model is the exported HubRoomArt.fbx itself (its
UVLightmap layer is the one Unity lightmaps); the props stand in the room as occluders (cut-out
leaves and window panes let light through) but are not baked. The window backdrop is a
separate model (HubBackdrop.fbx) and is not part of the bake.

  blender -b --factory-startup --python bake_hub_lightmap.py -- --layout <lightmap_layout.json>
      --out <dir> [--region north-atrium] [--samples 256] [--ao 0.4,0.6,0.8]

--region north-atrium bakes only the atrium's north wall stretch (x -3.2..3.2, the 2 m in front of
the north wall: wall, wainscot, sills, floor and ceiling strips); every other texel keeps the
value of Unity's own lightmap file, which is the base image. --ao writes one variant per strength
into <out>/ao040, ao060, ... (previews for the owner); without it, the layout's strength goes to
<out>/current. Each folder holds lightmap_<index>.exr and hub_lightmap_result.json, which VRC
Katamari/Hub/Lighting/Apply Blender Lightmap reads from .work/hub_bake/out/current.
"""
import json
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import hub_blender_parts as R  # noqa: E402

# Ambient sky seen through the openings (Unity's environment lighting plays this part in the
# placeholder bake). Calibrated with the exposure in the north-wall trial.
WORLD_RGB = (0.75, 0.82, 0.95)
WORLD_STRENGTH = 0.25


def args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out = {"layout": "", "out": "", "region": "", "samples": 256, "ao": ""}
    i = 0
    while i < len(argv):
        key = argv[i].lstrip("-")
        out[key] = int(argv[i + 1]) if key == "samples" else argv[i + 1]
        i += 2
    if not out["layout"] or not out["out"]:
        raise SystemExit("usage: -- --layout <lightmap_layout.json> --out <dir> [--region north-atrium] [--samples N] [--ao 0.4,0.6]")
    return out


def b2u(p):
    """Blender world -> Unity hub-local (inverse of R.u2b: Unity (x, y, z) is Blender (-x, -z, y))."""
    return (-p[0], p[2], -p[1])


def build_scene(layout_doc, hub_layout):
    """The room model from its FBX (exact UVLightmap), its surfaces' colours (indirect light
    picks up the floor's warmth), the props as occluders, the lights."""
    import build_hub_hall as H
    H.ARGS = {"samples": 16, "blockout": False}
    bpy.ops.wm.read_factory_settings(use_empty=True)
    R.COLL = bpy.data.collections.new("HubRoomArt")
    bpy.context.scene.collection.children.link(R.COLL)
    H.PROP_COLL = bpy.data.collections.new("HubProps")
    bpy.context.scene.collection.children.link(H.PROP_COLL)
    R.ROOT = bpy.data.objects.new("HubRoomArtGenerated", None)
    R.COLL.objects.link(R.ROOT)
    # Props are placed by the same code as the model's preview (build_hall); the generated room
    # geometry and its materials are then dropped for the exported model.
    M = H.make_materials(hub_layout, False)
    H.build_hall(hub_layout, M)
    for ob in list(R.COLL.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    for m in list(R.MATERIALS.values()):
        bpy.data.materials.remove(m)
    R.MATERIALS.clear()

    fbx = os.path.join(R.REPO, "VRChatKatamariDanacyUnity", hub_layout["model"]["fbx"])
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=fbx)
    room = [o for o in bpy.data.objects if o not in before and o.type == "MESH"]
    names = {e["name"] for e in hub_layout["surfaces"]}
    for ob in room:
        for m in ob.data.materials:
            base = m.name.split(".")[0] if m else ""
            if m is not None and base in names:
                R.MATERIALS[base] = m
        ob.data.uv_layers[0].active_render = True
    R.preview_textures(hub_layout)
    anchor = bpy.data.objects.get("Anchor_Board_Levels")
    if anchor is not None:
        print("[bake] Anchor_Board_Levels unity=(%.3f, %.3f, %.3f)" % b2u(anchor.matrix_world.translation), flush=True)

    cut_out_props(hub_layout)
    # Props the bake ignores (hall.lighting.notOccluders, e.g. the flat rug): seen by the camera
    # in a preview, invisible to every bake ray, so they neither shadow nor bounce.
    skip = set(hub_layout["hall"].get("lighting", {}).get("notOccluders", []))
    for ob in H.PROP_COLL.objects:
        slug = ob.name.split("_", 1)[1] if "_" in ob.name else ""
        if slug in skip:
            for k in ("visible_diffuse", "visible_glossy", "visible_transmission", "visible_shadow",
                      "visible_volume_scatter"):
                setattr(ob, k, False)
    add_lights(layout_doc)
    world = bpy.data.worlds.new("BakeSky")
    bpy.context.scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = WORLD_RGB + (1.0,)
    bg.inputs[1].default_value = WORLD_STRENGTH
    return room


def cut_out_props(hub_layout):
    """The props' cut-out materials (leaves, window panes) let light through: their colour image's
    alpha drives the BSDF alpha, as hub_props.json's records say."""
    with open(os.path.join(HERE, "hub_props.json"), encoding="utf-8") as fh:
        props = json.load(fh)["props"]
    cut = {r["name"]: r.get("cutoff", 0.5) for p in props for r in p.get("materials", []) if r.get("mode") == "cutout"}
    for m in bpy.data.materials:
        if m is None or m.name.split(".")[0] not in cut or not m.use_nodes:
            continue
        nt = m.node_tree
        bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
        img = next((n for n in nt.nodes if n.type == "TEX_IMAGE" and n.image is not None
                    and n.image.colorspace_settings.name != "Non-Color"), None)
        if bsdf is None or img is None:
            continue
        # Unity's Cutout: a texel is fully there (alpha >= cut-off) or fully gone. Cycles would
        # otherwise treat a pane's alpha of ~0.3 as 70 % opaque and stop most of the sun.
        img.image.alpha_mode = "STRAIGHT"
        step = nt.nodes.new("ShaderNodeMath")
        step.operation = "GREATER_THAN"
        step.inputs[1].default_value = cut[m.name.split(".")[0]] - 1e-4
        nt.links.new(img.outputs["Alpha"], step.inputs[0])
        nt.links.new(step.outputs["Value"], bsdf.inputs["Alpha"])
        m.blend_method = "CLIP"


def add_lights(layout_doc):
    scale = layout_doc["bake"]["blenderScale"]
    for spec in layout_doc["lights"]:
        kind = spec["kind"]
        data = bpy.data.lights.new(spec["name"], {"spot": "SPOT", "area": "AREA", "point": "POINT"}[kind])
        data.color = spec["rgb"]
        # A pendant is a spot only to keep its shade's light below it; it keeps the lamps' calibration.
        data.energy = spec["intensity"] * scale["point" if spec["name"].startswith("Pendant") else kind]
        if kind == "spot":
            data.spot_size = math.radians(spec["spotAngleDeg"])
            data.spot_blend = 0.3
            data.shadow_soft_size = spec["shadowRadiusM"]
        elif kind == "area":
            data.shape = "RECTANGLE"
            data.size, data.size_y = spec["areaSize"]
        else:
            data.shadow_soft_size = spec["shadowRadiusM"]
        ob = bpy.data.objects.new(spec["name"], data)
        bpy.context.scene.collection.objects.link(ob)
        ob.location = R.u2b(spec["position"])
        d = Vector(R.u2b(spec["direction"]))
        # A Blender light shines along its local -Z.
        ob.rotation_euler = d.to_track_quat("-Z", "Y").to_euler()


def in_region(region, centre_u, inner_half):
    if not region:
        return True
    if region == "north-atrium":
        x, _, z = centre_u
        return -3.2 <= x <= 3.2 and z >= inner_half[1] - 2.0
    raise SystemExit("unknown region " + region)


def split_targets(room, placements, region, inner_half):
    """For every lightmapped room object, the bake target: its faces in the region, split off
    into their own object (so nothing coincides with the original), with a UVBake layer =
    UVLightmap x scale + offset (where Unity put it). Returns {lightmap index: [objects]}."""
    by_name = {p["object"]: p for p in placements}
    targets = {}
    for ob in room:
        p = by_name.get(ob.name)
        if p is None or ob.hide_render:
            continue
        bm = bmesh.new()
        bm.from_mesh(ob.data)
        mw = ob.matrix_world
        keep = [f for f in bm.faces if in_region(region, b2u(mw @ f.calc_center_median()), inner_half)]
        bm.free()
        if not keep:
            continue
        if region and len(keep) < len(ob.data.polygons):
            bpy.ops.object.select_all(action="DESELECT")
            ob.select_set(True)
            bpy.context.view_layer.objects.active = ob
            bpy.ops.object.mode_set(mode="EDIT")
            bm = bmesh.from_edit_mesh(ob.data)
            for f in bm.faces:
                f.select = in_region(region, b2u(mw @ f.calc_center_median()), inner_half)
            bmesh.update_edit_mesh(ob.data)
            bpy.ops.mesh.separate(type="SELECTED")
            bpy.ops.object.mode_set(mode="OBJECT")
            target = [o for o in bpy.context.selected_objects if o is not ob][0]
        else:
            target = ob
        me = target.data
        src = me.uv_layers[R.LIGHTMAP_UV]
        bake = me.uv_layers.get("UVBake") or me.uv_layers.new(name="UVBake")
        sx, sy, ox, oy = p["scaleOffset"]
        for i, d in enumerate(src.data):
            bake.data[i].uv = (d.uv.x * sx + ox, d.uv.y * sy + oy)
        me.uv_layers.active = bake
        targets.setdefault(p["lightmapIndex"], []).append(target)
    return targets


def float_image(name, w, h, fill=None, source=None):
    img = bpy.data.images.new(name, w, h, alpha=True, float_buffer=True)
    # "Non-Color": the values are written and read as they are. A generated float image left
    # "Linear" is saved sRGB-encoded by Image.save() (0.12 comes back as 0.38).
    img.colorspace_settings.name = "Non-Color"
    if source is not None:
        base = bpy.data.images.load(source)
        base.colorspace_settings.name = "Non-Color"
        px = np.array(base.pixels[:], dtype=np.float32)
        if base.size[0] != w or base.size[1] != h:
            raise SystemExit("%s is %dx%d, the layout says %dx%d" % (source, base.size[0], base.size[1], w, h))
        img.pixels.foreach_set(px)
    elif fill is not None:
        img.pixels.foreach_set(np.tile(np.array(fill, dtype=np.float32), w * h))
    return img


def bake_into(objects, image, bake_type, scene):
    """Bakes `bake_type` of the objects into image (their materials get it as the active node;
    the image is not cleared, so texels outside the objects keep their value)."""
    for ob in objects:
        for m in ob.data.materials:
            nt = m.node_tree
            node = nt.nodes.get("BakeTarget") or nt.nodes.new("ShaderNodeTexImage")
            node.name = "BakeTarget"
            node.image = image
            nt.nodes.active = node
    bpy.ops.object.select_all(action="DESELECT")
    for ob in objects:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = objects[0]
    b = scene.render.bake
    b.use_clear = False
    b.margin = 4
    b.target = "IMAGE_TEXTURES"
    if bake_type == "DIFFUSE":
        b.use_pass_direct, b.use_pass_indirect, b.use_pass_color = True, True, False
    bpy.ops.object.bake(type=bake_type)


def main():
    a = args()
    with open(a["layout"], encoding="utf-8") as fh:
        doc = json.load(fh)
    with open(os.path.join(HERE, "hub_layout.json"), encoding="utf-8") as fh:
        hub_layout = json.load(fh)
    room = build_scene(doc, hub_layout)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    prefs = bpy.context.preferences.addons["cycles"].preferences
    for kind in ("OPTIX", "CUDA", "HIP"):
        try:
            prefs.compute_device_type = kind
            prefs.get_devices()
            if any(d.type == kind for d in prefs.devices):
                for d in prefs.devices:
                    d.use = d.type == kind
                scene.cycles.device = "GPU"
                break
        except TypeError:
            continue
    scene.cycles.samples = a["samples"]
    scene.cycles.max_bounces = doc["bake"]["bounces"]
    scene.cycles.diffuse_bounces = doc["bake"]["bounces"]
    scene.world.light_settings.distance = doc["ao"]["distanceM"]
    print("[bake] device %s, samples %d, region %s" % (scene.cycles.device, a["samples"], a["region"] or "all"), flush=True)

    inner = hub_layout["hall"]["innerHalf"]
    targets = split_targets(room, doc["placements"], a["region"], inner)
    strengths = [float(s) for s in a["ao"].split(",")] if a["ao"] else [doc["ao"]["strength"]]
    exposure = doc["bake"]["exposure"]
    results = {s: [] for s in strengths}
    for lm in doc["lightmaps"]:
        objects = targets.get(lm["index"], [])
        if not objects:
            continue
        w, h = lm["width"], lm["height"]
        diffuse = float_image("diffuse_%d" % lm["index"], w, h, source=lm["file"])
        ao = float_image("ao_%d" % lm["index"], w, h, fill=(-1.0, -1.0, -1.0, 1.0))
        base = np.array(diffuse.pixels[:], dtype=np.float32).reshape(h, w, 4)
        bake_into(objects, diffuse, "DIFFUSE", scene)
        bake_into(objects, ao, "AO", scene)
        d = np.array(diffuse.pixels[:], dtype=np.float32).reshape(h, w, 4)
        o = np.array(ao.pixels[:], dtype=np.float32).reshape(h, w, 4)
        baked = o[..., 0] >= 0.0  # texels the bake wrote (the AO image started at -1)
        print("[bake] lightmap %d: %d of %d texels baked (%.1f%%)" % (lm["index"], int(baked.sum()), w * h,
                                                                   100.0 * baked.mean()), flush=True)
        for s in strengths:
            out = base.copy()
            factor = (1.0 - s) + s * np.clip(o[..., :1], 0.0, 1.0)
            lit = d[..., :3] * exposure * factor
            out[..., :3][baked] = lit[baked]
            out[..., 3] = 1.0
            folder = os.path.join(a["out"], "ao%03d" % round(s * 100) if a["ao"] else "current")
            os.makedirs(folder, exist_ok=True)
            img = float_image("out_%d_%03d" % (lm["index"], round(s * 100)), w, h)
            img.pixels.foreach_set(out.ravel())
            img.file_format = "OPEN_EXR"
            img.filepath_raw = os.path.join(folder, "lightmap_%d.exr" % lm["index"])
            scene.render.image_settings.color_depth = "16"
            img.save()
            results[s].append((folder, lm["index"]))
    for s, files in results.items():
        if not files:
            continue
        folder = files[0][0]
        result = {
            "schema": "katamari.hub-lightmap-result/1",
            "layoutHash": doc["layoutHash"],
            "inputHash": doc["inputHash"],
            "aoStrength": s,
            "exposure": exposure,
            "samples": a["samples"],
            "region": a["region"] or "all",
            "lightmaps": [{"index": i, "file": "lightmap_%d.exr" % i} for _, i in files],
            # where each object was baked: Unity may pack the same rectangles elsewhere after the
            # next Generate Lighting, and Apply moves them over (HubLightmapBake.PlanRemap)
            "placements": doc["placements"],
        }
        with open(os.path.join(folder, "hub_lightmap_result.json"), "w", encoding="utf-8") as fh:
            json.dump(result, fh, indent=1)
        print("[bake] wrote %s (AO %.2f)" % (folder, s), flush=True)


if __name__ == "__main__":
    main()
