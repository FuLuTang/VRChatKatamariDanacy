# Hub props: sources and licences

One folder per prop: `<slug>.fbx` and its textures `<slug>_<n>.png`, converted from the downloaded GLB by [Tools/hubart/import_props.py](<../../../../../../Tools/hubart/import_props.py>) in headless Blender 3.6 (tevy files first through [decode_tevy_glb.mjs](<../../../../../../Tools/hubart/decode_tevy_glb.mjs>): meshopt + KTX2 decoded to plain geometry + PNG). Each prop keeps its own materials (owner 2026-11-26). The per-prop conversion options are in [hub_props.json](<../../../../../../Tools/hubart/hub_props.json>); rebuild with [convert_props.py](<../../../../../../Tools/hubart/convert_props.py>). Geometry is the source's; changes made in conversion are listed per prop. Units metres, Unity axes (y up); size is the converted bounds.

## tevy.dev (CC0 1.0)

Licence: [CC0 1.0 Universal](https://creativecommons.org/publicdomain/zero/1.0/) as stated in the catalogue `https://tevy.dev/models.json` (field `license: CC0-1.0`, catalogue generated 2026-11-10). Downloaded 2026-11-26; sha256 checked against the catalogue.

| Folder | Model | Version | LOD | Source file | sha256 (source) | Triangles | Size x × y × z | Changes |
|---|---|---|---|---|---|---|---|---|
| `library-oak-bookcase/` | [Library Oak Bookcase](https://tevy.dev/models/library-oak-bookcase) | v1 | 1 | `/models/library-oak-bookcase/v1/lod1.glb` | `3d9543c0d9b8bd57…` | 1192 | 1.62 × 3.00 × 0.48 | KHR_materials_specular dropped; its colour lives in vertex colours (book spines), baked with the base texture into one new texture on new UVs (normal / ORM maps dropped) |
| `upright-book-row/` | [Upright Book Row](https://tevy.dev/models/upright-book-row) | v1 | 2 | `/models/upright-book-row/v1/lod2.glb` | `e955ce67e2b2eff1…` | 768 | 0.31 × 0.24 × 0.19 | KHR_materials_specular / vertex-colour tint dropped |
| `book-row-with-leaning-book/` | [Book Row with Leaning Book](https://tevy.dev/models/book-row-with-leaning-book) | v1 | 2 | `/models/book-row-with-leaning-book/v1/lod2.glb` | `0ff431e4940a0b75…` | 448 | 0.25 × 0.24 × 0.20 | KHR_materials_specular / vertex-colour tint dropped |
| `lying-book-stack/` | [Lying Book Stack](https://tevy.dev/models/lying-book-stack) | v1 | 2 | `/models/lying-book-stack/v1/lod2.glb` | `97085d834fbbb12b…` | 320 | 0.21 × 0.09 × 0.16 | KHR_materials_specular / vertex-colour tint dropped |
| `sofa/` | [Wooden Frame Sofa](https://tevy.dev/models/sofa) | v1 | 1 | `/models/sofa/v1/lod1.glb` | `274a792bec3e78fb…` | 956 | 1.62 × 0.86 × 0.79 | KHR_materials_specular / vertex-colour tint dropped |
| `sage-linen-cushion/` | [Sage Linen Cushion](https://tevy.dev/models/sage-linen-cushion) | v1 | 2 | `/models/sage-linen-cushion/v1/lod2.glb` | `a9b3a37ee858df91…` | 144 | 0.46 × 0.14 × 0.46 | KHR_materials_specular / vertex-colour tint dropped |
| `striped-lumbar-cushion/` | [Striped Lumbar Cushion](https://tevy.dev/models/striped-lumbar-cushion) | v1 | 2 | `/models/striped-lumbar-cushion/v1/lod2.glb` | `5256933a7b652076…` | 144 | 0.56 × 0.13 × 0.32 | KHR_materials_specular / vertex-colour tint dropped |
| `coast-at-dusk-painting/` | [Coast at Dusk Painting](https://tevy.dev/models/coast-at-dusk-painting) | v1 | 0 | `/models/coast-at-dusk-painting/v1/lod0.glb` | `aab07c24d7c80587…` | 150 | 0.95 × 0.75 × 0.05 | KHR_materials_specular / vertex-colour tint dropped |
| `winter-village-oil-painting/` | [Winter Village Oil Painting](https://tevy.dev/models/winter-village-oil-painting) | v1 | 2 | `/models/winter-village-oil-painting/v1/lod2.glb` | `dcaf05ce539fd7bd…` | 100 | 0.79 × 0.59 × 0.05 | KHR_materials_specular / vertex-colour tint dropped |
| `pastoral-landscape-oil-painting/` | [Pastoral Landscape Oil Painting](https://tevy.dev/models/pastoral-landscape-oil-painting) | v1 | 2 | `/models/pastoral-landscape-oil-painting/v1/lod2.glb` | `68c45264409ec2cc…` | 284 | 1.17 × 0.87 × 0.06 | KHR_materials_specular / vertex-colour tint dropped |
| `framed-botanical-print/` | [Framed Botanical Print](https://tevy.dev/models/framed-botanical-print) | v1 | 2 | `/models/framed-botanical-print/v1/lod2.glb` | `d59d8ccfede66168…` | 100 | 0.40 × 0.50 × 0.02 | KHR_materials_specular / vertex-colour tint dropped; glass pane removed |
| `dome-pendant-lamp/` | [Dome Pendant Lamp](https://tevy.dev/models/dome-pendant-lamp) | v1 | 1 | `/models/dome-pendant-lamp/v1/lod1.glb` | `ddc5c48d432f583e…` | 712 | 0.39 × 0.92 × 0.37 | KHR_materials_specular / vertex-colour tint dropped |
| `potted-houseplant/` | [Potted Houseplant](https://tevy.dev/models/potted-houseplant) | v1 | 2 | `/models/potted-houseplant/v1/lod2.glb` | `1bea63f1a6b8d431…` | 1096 | 1.54 × 1.20 × 1.36 | KHR_materials_specular / vertex-colour tint dropped |
| `potted-aspidistra/` | [Potted Aspidistra](https://tevy.dev/models/potted-aspidistra) | v1 | 2 | `/models/potted-aspidistra/v1/lod2.glb` | `5b5fd81db595e275…` | 294 | 0.61 × 0.89 × 0.77 | KHR_materials_specular / vertex-colour tint dropped |
| `oak-plank-bench/` | [Oak Plank Bench](https://tevy.dev/models/oak-plank-bench) | v1 | 0 | `/models/oak-plank-bench/v1/lod0.glb` | `b3c213f35b3c65a8…` | 84 | 3.00 × 0.46 × 0.30 | KHR_materials_specular / vertex-colour tint dropped |
| `empty-mall-bench/` | [Empty Mall Bench](https://tevy.dev/models/empty-mall-bench) | v1 | 2 | `/models/empty-mall-bench/v1/lod2.glb` | `0f6e181cd04737df…` | 240 | 1.80 × 0.89 × 0.65 | KHR_materials_specular / vertex-colour tint dropped |
| `gold-cup-trophy/` | [Gold Cup Trophy](https://tevy.dev/models/gold-cup-trophy) | v1 | 2 | `/models/gold-cup-trophy/v1/lod2.glb` | `737bfa277a3ed9b0…` | 122 | 0.32 × 0.54 × 0.32 | KHR_materials_specular / vertex-colour tint dropped |
| `a-frame-chalkboard-sign/` | [A-Frame Chalkboard Sign](https://tevy.dev/models/a-frame-chalkboard-sign) | v1 | 1 | `/models/a-frame-chalkboard-sign/v1/lod1.glb` | `e9173227d7854bd2…` | 560 | 0.62 × 0.99 × 0.47 | KHR_materials_specular / vertex-colour tint dropped |
| `wooden-crate/` | [Wooden Crate](https://tevy.dev/models/wooden-crate) | v1 | 1 | `/models/wooden-crate/v1/lod1.glb` | `349a512e502598d8…` | 240 | 0.60 × 0.60 × 0.60 | KHR_materials_specular / vertex-colour tint dropped |
| `round-jute-rug/` | [Round Jute Rug](https://tevy.dev/models/round-jute-rug) | v1 | 2 | `/models/round-jute-rug/v1/lod2.glb` | `9818e2b847b4e375…` | 48 | 1.48 × 0.00 × 1.48 | mesh replaced by a 48-sided flat disc (owner: flat rug); its one texture is a top-down render of the original, tone set to a light jute (200, 172, 128), the rope-end knot at the centre painted over |

## Fab (Fab Standard License)

Licence: Fab **Standard License** ([EULA](https://www.fab.com/eula)); owner 2026-11-26 allowed these into the repository (the repository is to become private). Claimed free ("Add to My Library") and downloaded on 2026-11-26 around 17:15–17:30 UTC with the owner's signed-in Fab account. Read back on each listing page before claiming: the price text "Free", no €/$ price, and "License terms: Standard License".

| Folder | Listing | Publisher | Read back | Source file | Bytes | Triangles | Size x × y × z | Changes |
|---|---|---|---|---|---|---|---|---|
| `fab-urban-arched-window/` | [Urban Miscellaneous Window Arched Mixed Weathered](https://www.fab.com/listings/d1a6cbd5-07fc-4f57-aa14-7a7ad1b1bcf0) | Quixel Megascans | "Free"; "Standard License" | `urban_miscellaneous_window_arched_mixed_weathered_xivofg0dw_low.glb (Low quality)` | 2960696 | 1500 | 1.32 × 2.16 × 0.37 | Blender Decimate (collapse, X-symmetric) 5 344 → 1 500 triangles |
| `fab-wooden-beam/` | [Wooden Beam](https://www.fab.com/listings/6b7559aa-79c4-4e8d-931a-6be7ab22c1a9) | Quixel Megascans | "Free"; "Standard License" | `wooden_beam_tgnheinfa_low.glb (Low quality)` | 564360 | 32 | 0.19 × 0.14 × 3.03 | rotated 90° so the beam lies along z (source stands upright) |
| `fab-stylized-stools/` | [5 Stylized Stools](https://www.fab.com/listings/9ff152ce-4077-4ce3-ae7b-3ac7cb70125c) | (listing seller) | "Free"; "Standard License" | `stylized_stools_fbx.glb + stylized_stool_textures.zip (Additional files)` | 52604 | 1474 | 0.52 × 0.40 × 0.49 | scaled ×0.3 (source authored ~3× too large); textures: T_Stylized_Stool_01 BaseColor, Normal, Roughness and Metallic from the zip (93 669 882 B, kept out of the repo) |

The 5 Stylized Stools listing's converted GLB holds one stool (`SM_Stylized_Stool_01`, 1 474 triangles); the other four are only in the listing's FBX zip and are not used.


`round-jute-rug_0.png` (2026-11-27, owner: 3.0 m across, braid visible): no longer a top-down render of the tevy model. It is a generated top view (`image_generate`, gpt-image, prompt: a round braided jute rug, concentric coils, pale straw, top-down), kept as `Tools/hubart/textures/round-jute-rug_top.jpg`; `import_props.py` resizes it to 1024 and matches its mean colour to (176, 156, 118) (`hub_props.json` `flatDisc`). The disc mesh is still built from the tevy model's outline.
