// Decodes a tevy.dev GLB into a plain GLB that Blender's importer reads: meshopt-compressed and
// quantized geometry are expanded (EXT_meshopt_compression, KHR_mesh_quantization), the KTX2 /
// Basis textures (KHR_texture_basisu) are transcoded to PNG, and KHR_materials_specular is dropped. Geometry, UVs, materials and node
// names are unchanged; only the encodings are. Used by Tools/hubart/import_props.py.
//
//   node decode_tevy_glb.mjs <in.glb> <out.glb> [maxTextureSize]
//
// Run from the folder whose node_modules holds: @gltf-transform/core|extensions|functions 4.5.1,
// meshoptimizer 1.2.0, three 0.181.0 (its examples/jsm/libs/basis transcoder), sharp 0.35.3.
// maxTextureSize (default 1024) caps each decoded image's longer side.

import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { NodeIO } from '@gltf-transform/core';
import { ALL_EXTENSIONS } from '@gltf-transform/extensions';
import { dequantize } from '@gltf-transform/functions';
import { MeshoptDecoder } from 'meshoptimizer';
import sharp from 'sharp';

const [, , inPath, outPath, maxArg] = process.argv;
const maxSize = Number(maxArg || 1024);

// three's Basis transcoder (emscripten module) runs in Node without a browser.
async function basis() {
  const dir = path.join(process.cwd(), 'node_modules', 'three', 'examples', 'jsm', 'libs', 'basis');
  const src = fs.readFileSync(path.join(dir, 'basis_transcoder.js'), 'utf8');
  const wasmBinary = fs.readFileSync(path.join(dir, 'basis_transcoder.wasm'));
  const sandbox = { module: { exports: {} }, exports: {}, console, WebAssembly, TextDecoder, URL, setTimeout, clearTimeout,
                   performance, Promise, Uint8Array, crypto: globalThis.crypto };
  sandbox.globalThis = sandbox;
  vm.runInNewContext(src + '\n;module.exports = BASIS;', sandbox);
  const mod = await sandbox.module.exports({ wasmBinary });
  mod.initializeBasis();
  return mod;
}

function ktx2ToRgba(B, bytes) {
  const file = new B.KTX2File(new Uint8Array(bytes));
  try {
    if (!file.isValid()) throw new Error('invalid KTX2');
    const w = file.getWidth(), h = file.getHeight();
    if (!file.startTranscoding()) throw new Error('startTranscoding failed');
    const fmt = 13; // cTFRGBA32
    const size = file.getImageTranscodedSizeInBytes(0, 0, 0, fmt);
    const dst = new Uint8Array(size);
    if (!file.transcodeImage(dst, 0, 0, 0, fmt, 0, -1, -1)) throw new Error('transcodeImage failed');
    return { w, h, rgba: dst };
  } finally {
    file.close(); file.delete();
  }
}

await MeshoptDecoder.ready;
const io = new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({ 'meshopt.decoder': MeshoptDecoder });
const doc = await io.read(inPath);
await doc.transform(dequantize());

const B = await basis();
let decoded = 0;
for (const tex of doc.getRoot().listTextures()) {
  if (tex.getMimeType() !== 'image/ktx2') continue;
  const { w, h, rgba } = ktx2ToRgba(B, tex.getImage());
  let img = sharp(Buffer.from(rgba), { raw: { width: w, height: h, channels: 4 } });
  if (Math.max(w, h) > maxSize) img = img.resize({ width: w >= h ? maxSize : undefined, height: h > w ? maxSize : undefined });
  tex.setImage(new Uint8Array(await img.png().toBuffer())).setMimeType('image/png');
  decoded++;
}
// KHR_materials_specular is dropped as well: Blender 3.6's importer rebuilds the material around it
// so that its FBX exporter no longer finds the base-colour image (the prop comes out white), and the
// Unity Standard Lite shader has no use for it.
for (const name of ['KHR_texture_basisu', 'EXT_meshopt_compression', 'KHR_mesh_quantization', 'KHR_materials_specular']) {
  const ext = doc.getRoot().listExtensionsUsed().find(e => e.extensionName === name);
  if (ext) ext.dispose();
}
await io.write(outPath, doc);
console.log(`[decode] ${path.basename(inPath)} textures=${decoded} -> ${path.basename(outPath)}`);
