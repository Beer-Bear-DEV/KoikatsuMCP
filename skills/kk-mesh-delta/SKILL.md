---
name: kk-mesh-delta
description: "Sculpt Koikatsu face (cf_O_face), head sub-meshes (cf_O_tooth, cf_O_eyeline, cf_O_eyeline_low, cf_O_mayuge, etc.), and body (o_body_a) meshes in Blender, apply topology-validated real-time vertex deltas with neck-seam protection, and package custom sculpted heads into validated Sideloader bo_head .zipmod archives via build_head_zipmod. Use when refining jawline, cheeks, teeth, eyelashes, eyebrows, body contours, or building a permanent custom head mod."
---
# kk-mesh-delta

Sculpt face (`cf_O_face`), head sub-meshes (`cf_O_tooth`, `cf_O_canine`, `cf_O_eyeline`, `cf_O_eyeline_low`, `cf_O_mayuge`, `cf_O_noseline`, `o_tang`, etc.), and body (`o_body_a`) contours beyond vanilla slider and ABMX limits using Blender vertex deltas, with live preview, topology validation, neck-seam locking, reusable presets, and lossless custom head `.zipmod` packaging (`build_head_zipmod`).

## When to Use

- Fine-sculpting jawline, cheek contours, or eye-area curves beyond vanilla/ABMX slider ranges
- Reshaping head sub-meshes such as teeth (`cf_O_tooth`, `cf_O_canine`), eyelashes (`cf_O_eyeline`, `cf_O_eyeline_low`), or eyebrows (`cf_O_mayuge`)
- Refining collarbone, shoulder, waist, or hip silhouettes on the body mesh (`o_body_a`)
- Previewing, saving, reloading, or resetting per-character vertex delta presets in real time
- Packaging approved head mesh/sub-mesh deltas into a standalone Sideloader `bo_head` `.zipmod` with all expression BlendShapes (`m_Shapes`) preserved intact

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

1. **Save a Pre-Edit Snapshot**: Call `save_snapshot` first to back up the baseline character state.

2. **Inspect Target Meshes & Topology**: Call `list_character_meshes` (pass `include_inactive=true` to see hidden sub-meshes such as `cf_O_canine` or gag eyes) to confirm exact mesh names (`cf_O_face`, `cf_O_tooth`, `cf_O_eyeline`, `cf_O_eyeline_low`, `cf_O_mayuge`, `o_body_a`, etc.), `rendererType`, `isHeadSubMesh`, `supportsNeckSeamLock`, `vertexCount`, and BlendShape counts.

3. **Unobstructed Body Preview Mode**: When sculpting `o_body_a`, call `set_body_preview_mode` with `clothes_state="underwear"` or `"nude"` so clothing does not obscure body contours.

4. **Export Base Mesh & Neck-Seam Mask**: Call `export_mesh_base` with `include_seam_mask=true` for each target mesh (`cf_O_face`, `cf_O_tooth`, `cf_O_eyeline`, `o_body_a`, etc.). This writes both `<mesh>_base.json` (containing original `vertices`, `boundaryVertices`, and `neckSeamVertices`) and a companion `.obj` under `<userDataMcpDir>/mesh_deltas/` (`UserData/mcp/mesh_deltas/`).

5. **Topology-Preserving Sculpt & Delta JSON**:
   - Sculpt the exported `.obj` in Blender by moving vertex positions only, preserving exact vertex count and vertex index order.
   - Compute per-vertex deltas (`sculpted_vertex - base_vertex` in Unity local space) and write them as either a sparse map (`{"<index>": [dx, dy, dz]}`) or dense array (`[[dx, dy, dz], ...]`) JSON file inside `UserData/mcp/mesh_deltas/` (or pass them inline via `deltas`).

6. **Apply Deltas Live with Automatic Neck-Seam Branching**: Call `apply_mesh_vertex_deltas` with `lock_seam_vertices=true` (and optional `expectedVertexCount`) to apply deformations in real time without restarting.
   - For `cf_O_face` and `o_body_a`, neck-seam boundary deltas are automatically zeroed to prevent a head-to-body gap.
   - For independent head sub-meshes (`cf_O_tooth`, `cf_O_eyeline`, `cf_O_eyeline_low`, `cf_O_mayuge`, etc.), neck-seam locking is automatically skipped so open-edge meshes can be sculpted freely.

7. **Multi-Angle Review & Preset Persistence**: Call `capture_turnaround` to inspect face, bust, or full-body views from four angles.
   - If shading artifacts or unwanted distortion appear, immediately restore the clean mesh with `reset_mesh_vertex_deltas` and reduce delta magnitude.
   - Once approved, save the result with `save_mesh_delta_preset` for reuse via `load_mesh_delta_preset` (or persist via `save_snapshot`).

8. **Package as a Standalone Custom Head `.zipmod` (Optional)**:
   - To bake live head deltas (`cf_O_face`, `cf_O_tooth`, `cf_O_eyeline`, `cf_O_mayuge`, etc.) permanently into a selectable CharaMaker Head Type (`bo_head`), call `build_head_zipmod` with `head_id` (recommended `>= 900`), `display_name`, `guid`, optional `donor_head_id` (defaults to the currently equipped head), optional `preset_path` (omit to auto-collect all active live head sub-mesh deltas), and `deploy_to_mods=false` (or `true` to copy directly into top-level `mods/`).
   - `build_head_zipmod` performs lossless in-place float32 XYZ patching on a cloned vanilla donor `.unity3d`, recalculating `m_LocalAABB` while preserving all normals, UVs, bone weights, and `m_Shapes` expression BlendShapes untouched.
   - Verify `validation.manifest.valid`, `validation.csv.valid`, and `validation.unity3d.valid` are all `true`. If `deploy_to_mods=true`, inform the user to restart Koikatsu so Sideloader registers the new head.

9. **Restore Clothing State**: If you changed `set_body_preview_mode`, call `set_body_preview_mode(clothes_state="keep")` when finished.

## Gotchas

- **Never Alter Topology**: Remesh, Subdivision apply, Decimate, or adding/deleting/merging vertices changes `vertexCount` and vertex order; both `apply_mesh_vertex_deltas` and `build_head_zipmod` reject mismatched meshes to prevent mesh explosion.
- **Keep Neck-Seam Locking Enabled**: Always keep `lock_seam_vertices=true`; it automatically locks the neck boundary on `cf_O_face` and `o_body_a` without interfering with independent head sub-meshes like teeth, eyelashes, or eyebrows.
- **Vanilla Donor Bundle for `build_head_zipmod`**: `build_head_zipmod` patches a standalone `.unity3d` under `abdata/` (e.g. `donor_head_id=0` -> `abdata/chara/bo_head_00.unity3d`, `200`/`201` -> `bo_head_50.unity3d`). If a third-party zipmod head is equipped, pass a compatible vanilla `donor_head_id` explicitly.
- **PathGuard Sandbox**: All exported base meshes, delta JSON files, presets, and `.zipmod` outputs must reside inside `<userDataMcpDir>` (`UserData/mcp/mesh_deltas/` and `UserData/mcp/zipmod_out/`).
- **BlendShape Interference**: Excessive face or sub-mesh deltas can cause eyelid, tooth, or lip clipping during facial expressions. Always verify with `set_expression` before baking a custom head `.zipmod`.
