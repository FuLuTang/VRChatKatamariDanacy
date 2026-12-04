"""Rebuilds the hub props (Assets/VRC_Katamari/Art/Hub/Props/<slug>/) from their downloads, as listed
in Tools/hubart/hub_props.json. Runs on the Windows box (Blender 3.6 and Node there):

    python Tools/hubart/convert_props.py --downloads <dir> --node-dir <dir> --out <dir> [--only slug,slug]

--downloads holds the raw files named in hub_props.json (tevy/*.glb, fab/*.glb, fab/stools_tex/...);
--node-dir is a folder whose node_modules has decode_tevy_glb.mjs's packages (see its header);
--out receives one folder per prop (copy it over Art/Hub/Props afterwards). tevy GLBs are first
decoded to plain GLB + PNG (decode_tevy_glb.mjs), then every prop goes through import_props.py in
headless Blender.
"""

import argparse
import json
import os
import shutil
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
BLENDER = r"C:\Program Files\Blender Foundation\Blender 3.6\blender.exe"
# Material keys set by hand in hub_props.json and kept when a prop is converted again.
MANUAL_MATERIAL_KEYS = ("color", "emission", "shader", "shaderParams", "renderQueue", "bakeSeeThrough")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--downloads", required=True)
    ap.add_argument("--node-dir", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--only", default="")
    ap.add_argument("--blender", default=BLENDER)
    a = ap.parse_args()
    with open(os.path.join(HERE, "hub_props.json"), encoding="utf-8") as fh:
        props = json.load(fh)["props"]
    only = {s for s in a.only.split(",") if s}
    # ES module imports resolve from the script's folder, so the decoder runs from the node folder.
    decoder = os.path.join(a.node_dir, "decode_tevy_glb.mjs")
    shutil.copyfile(os.path.join(HERE, "decode_tevy_glb.mjs"), decoder)
    entries = []
    for p in props:
        if only and p["slug"] not in only:
            continue
        e = {k: v for k, v in p.items() if k not in ("source", "file")}
        src = os.path.join(a.downloads, p["file"])
        if p["source"] == "tevy":
            plain = src[:-4] + ".plain.glb"
            subprocess.run(["node", decoder, src, plain, str(p.get("maxTexture", 1024))],
                           cwd=a.node_dir, check=True, shell=(os.name == "nt"))
            e["glb"] = plain
        else:
            e["glb"] = src
        if e.get("flatDisc", {}).get("texture"):
            # a supplied top view kept beside these tools (Tools/hubart/textures/)
            e["flatDisc"] = dict(e["flatDisc"], texture=os.path.join(HERE, e["flatDisc"]["texture"]))
        if "extraTextures" in e:
            e["extraTextures"] = {k: os.path.join(a.downloads, v) for k, v in e["extraTextures"].items()}
        entries.append(e)
    os.makedirs(a.out, exist_ok=True)
    manifest = os.path.join(a.out, "_manifest.json")
    with open(manifest, "w", encoding="utf-8") as fh:
        json.dump(entries, fh, indent=1)
    subprocess.run([a.blender, "-b", "--factory-startup", "--python", os.path.join(HERE, "import_props.py"), "--",
                    manifest, a.out], check=True)
    # Record each converted model's measured size (the layout checks use it) and its material
    # records (the Unity import applies them) in hub_props.json.
    with open(os.path.join(a.out, "props_report.json"), encoding="utf-8") as fh:
        report = {r["slug"]: r for r in json.load(fh)}
    sizes = {k: [round(v, 3) for v in r["size"]] for k, r in report.items()}
    path = os.path.join(HERE, "hub_props.json")
    with open(path, encoding="utf-8") as fh:
        doc = json.load(fh)
    for p in doc["props"]:
        if p["slug"] in sizes:
            p["size"] = sizes[p["slug"]]
            # Generated: what the Unity import applies to each material (HubPropImportPostprocessor).
            # Hand-set keys (MANUAL_MATERIAL_KEYS, e.g. a colour tint) survive a reconversion.
            old = {m.get("name"): m for m in p.get("materials", [])}
            fresh = report[p["slug"]]["materials"]
            for m in fresh:
                for key in MANUAL_MATERIAL_KEYS:
                    if key in old.get(m["name"], {}):
                        m[key] = old[m["name"]][key]
            p["materials"] = fresh
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(doc, fh, ensure_ascii=False, indent=1)
        fh.write("\n")
    print("[convert_props] %d prop(s) -> %s" % (len(entries), a.out))


if __name__ == "__main__":
    sys.exit(main())
