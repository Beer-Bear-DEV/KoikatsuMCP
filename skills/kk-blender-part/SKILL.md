---
name: kk-blender-part
description: "Build custom Koikatsu hair and accessory parts in Blender with KoikatsuMCP, preview them live in CharaMaker without restarting, review 4-view turnarounds, and package validated Sideloader .zipmod archives. Use when modeling custom hair/ribbons/accessories, attaching live custom mesh previews, or building and deploying .zipmod packages."
---
# kk-blender-part

Export character rig references from Koikatsu, model custom hair or accessories in Blender with exact scale and axes, preview them live inside CharaMaker with zero restarts, and package validated Unity 5.6.2f1 Sideloader `.zipmod` archives.

## When to Use

- Modeling new Koikatsu hair parts (`bo_hair_f`, `bo_hair_b`, `bo_hair_s`, `bo_hair_o`) or accessories (`ao_hair`, `ao_head`, ribbons, ornaments) in Blender
- Previewing custom meshes and textures directly on the active CharaMaker character without restarting the game
- Packaging reviewed custom parts into verified Sideloader `.zipmod` files (`manifest.xml`, CSV, Unity 5.6.2f1 `.unity3d`) and optionally deploying to `mods/`

## Step 0: Auto-Launch Game & Enter CharaMaker (If Server Is Unreachable)

1. Check connectivity via `GET http://127.0.0.1:8765/health` (or the configured `[Server] Port` in `BepInEx/config/com.koikatsu.mcp.cfg`) or call `ping`.
2. If the server does not respond:
   - Check `"$env:KOIKATSU_DIR\Koikatu.exe"`. If `KOIKATSU_DIR` is unset or `Koikatu.exe` is missing, ask the user once for their Koikatsu installation directory.
   - Launch Koikatsu directly in windowed mode (bypassing `InitSetting.exe`; **do not minimize the game window**, as Unity rendering and screenshot capture require an active non-minimized window):
     ```powershell
     Start-Process "<KoikatsuDir>\Koikatu.exe" -WorkingDirectory "<KoikatsuDir>" -ArgumentList "-screen-fullscreen 0 -screen-width 1280 -screen-height 720"
     ```
   - Poll `http://127.0.0.1:8765/health` (or configured port) every **3 seconds** for up to **60 seconds** until `"ok": true`.
3. Call `get_status`. If `insideAndLoaded` is `false` (not yet inside CharaMaker), call `enter_maker` (`sex="female"` or the user's requested sex) and wait until `get_status` reports `insideAndLoaded: true` and `hasActiveCharacter: true`. If `enter_maker` fails immediately after the splash screen, wait **3 seconds** and retry **once**.

## Steps

1. **Match Closest Installed Hair Base First (Before Modeling Hair in Blender)**:
   - Never build an entire hairstyle from scratch as a low-poly Blender mesh before checking installed vanilla and Sideloader parts.
   - Call `list_part_catalog` (`hair_back`, `hair_front`, `hair_side`, `hair_ext`) to find the closest installed hair parts, and apply the base style, length, gloss mask (`gloss_id`), and gradient colors (`base_color`, `start_color`, `end_color`, `outline_color`) via `set_hair_parts`.
   - Reserve Blender modeling for unique silhouette details that installed parts cannot cover (for example custom ahoge, distinct stray locks, ribbons, or ornaments).

2. **Discover Environment Paths & Export Rig Reference**:
   - Call `get_status` and read the live environment paths returned by the server: `blenderToolsDir`, `blenderTools` (`importReference`, `exportPart`, `zipmodBuilder`, `requirementsTxt`, `exists`), `detectedBlenderExe`, `userDataMcpDir`, `modsDir`, and `pythonZipmodReady`.
   - Call `export_rig_reference` (pass `include_existing_hair=true` when sculpting supplemental hair details around the chosen base hair) to export baked head/body/hair guide `.obj` meshes and key bone/attach-point transforms (`cf_j_head`, `cf_j_neck`, `a_n_headtop`, `a_n_hair_twin_L/R`, etc.) into `<userDataMcpDir>/rig_reference/`.

3. **Import Guides into Blender**: Run `<detectedBlenderExe>` with `<blenderToolsDir>/import_kk_reference.py` to load the head/body/hair guide meshes and attach-point Empties into Blender at exact Koikatsu scale and axis conversion. (Uses Blender's built-in Python only; no external `pip` packages required.)

4. **Model & Export the Custom Part**: After modeling, UV unwrapping, texturing, and optional weight painting against the guides, run `<blenderToolsDir>/export_kk_part.py`.
   - Set `--out-dir` to **`<userDataMcpDir>/work/<part_name>`** so the exported files stay inside the default `PathGuard` sandbox with zero extra config.
   - This emits runtime preview files (`<part_name>_preview.json` / `.obj` + copied `.png` textures) alongside `<part_name>.fbx` for `.zipmod` packaging.

5. **Attach Live Preview (Zero Restart)**: Call `preview_custom_mesh` with `<userDataMcpDir>/work/<part_name>/<part_name>_preview.json` and texture attached to the target bone (`cf_j_head`, `a_n_headtop`, etc.).
   - When previewing a full replacement hair slot, pass `hide_hair_parts` (`["front"]`, `["back"]`, `["side"]`, `["ext"]`) to temporarily hide overlapping vanilla hair parts; omit it when previewing supplemental strands/ribbons over the chosen base hair.

6. **4-View Turnaround Inspection & Iteration**: Call `capture_turnaround(mode="face"|"bust", make_grid=true)` to inspect front, 3/4, side, and back views for scalp clipping, floating gaps, asymmetry, and shader tone.
   - Fine-tune position, rotation, scale, color, texture, or visibility live via `update_custom_preview`.
   - For geometry changes, edit in Blender and repeat Steps 4–6.

7. **Clean Up Live Preview**: Once visually approved, call `clear_custom_preview` to remove temporary preview meshes and automatically restore any hidden vanilla hair parts.

8. **Build & Validate Sideloader `.zipmod`**:
   - If `get_status` reported `pythonZipmodReady: false`, instruct the user to install dependencies with `pip install -r "<blenderToolsDir>/requirements.txt"`.
   - Call `build_zipmod` with `part_type`, `part_id` (recommended `>= 900000`), `display_name`, `mesh_fbx_or_json`, `texture_paths`, `manifest_guid`, and `output_zipmod_path` under `<userDataMcpDir>/zipmod_out/<part_name>.zipmod` (or relative filename `<part_name>.zipmod`). Verify that `validation.manifest.valid`, `validation.csv.valid`, and `validation.unity3d.valid` are all `true`.

9. **Deploy & Restart Notice**: When `deploy_to_mods=true` is used (deploys strictly to top-level `mods/` with optional `overwrite` control), inform the user clearly that Koikatsu must be restarted so Sideloader registers the new `.zipmod`.

## Gotchas

- **Supplement, Don't Reinvent Base Hair**: Modeling a full low-poly hairstyle from scratch in Blender usually looks worse and lacks Koikatsu's hair rigging/shading. Match the closest vanilla/mod hair via `list_part_catalog` + `set_hair_parts` first, and only model the missing signature details in Blender.
- **Never Hardcode Script Paths**: Always read `blenderToolsDir`, `blenderTools`, and `detectedBlenderExe` from `get_status` instead of guessing paths.
- **PathGuard Sandbox**: By default (`AllowExternalReadPaths=false`), read/write paths are restricted to `<userDataMcpDir>` (`UserData/mcp/`). Writing Blender outputs to `<userDataMcpDir>/work/<part_name>` works out of the box; for external folders, add them to `[Security] AdditionalAllowedRoots` in `BepInEx/config/com.koikatsu.mcp.cfg`.
- **Never Skip Rig Reference**: Modeling without `export_rig_reference` + `import_kk_reference.py` leads to inverted axes or major scale/position mismatch between Blender Z-up RH and Unity Y-up LH.
- **Always Clear Preview**: Leaving active previews uncleaned leaves temporary meshes attached or vanilla hair parts hidden.
- **Verify Integrity Before Deploying**: Never deploy a `.zipmod` to `mods/` if CSV column count, duplicate ID, or `.unity3d` reload validation fails.
