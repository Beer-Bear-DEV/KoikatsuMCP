---
name: kk-mesh-delta
description: "Sculpt Koikatsu face (cf_O_face) and body (o_body_a) meshes in Blender and apply topology-validated, neck-seam-protected real-time vertex deltas, presets, and rollbacks via KoikatsuMCP. Use when refining jawline, cheeks, collarbone, or body contours beyond slider limits."
---
# kk-mesh-delta

Sculpt subtle face (`cf_O_face`) and body (`o_body_a`) contours beyond vanilla slider and ABMX limits using Blender vertex deltas, with live preview, topology validation, neck-seam locking, and reusable presets—without restarting Koikatsu.

## When to Use

- Fine-sculpting jawline, cheek contours, or eye-area curves beyond vanilla/ABMX slider ranges
- Refining collarbone, shoulder, waist, or hip silhouettes on the body mesh (`o_body_a`)
- Previewing, saving, reloading, or resetting per-character vertex delta presets in real time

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

2. **Inspect Target Meshes & Topology**: Call `list_character_meshes` to confirm exact `SkinnedMeshRenderer` names (`cf_O_face`, `o_body_a`, etc.), `vertexCount`, and BlendShape counts.

3. **Unobstructed Body Preview Mode**: When sculpting `o_body_a`, call `set_body_preview_mode` with `clothes_state="underwear"` or `"nude"` so clothing does not obscure body contours.

4. **Export Base Mesh & Neck-Seam Mask**: Call `export_mesh_base` with `include_seam_mask=true`. This writes both `<mesh>_base.json` (containing original `vertices` and `neckSeamVertices`) and a companion `.obj` under `<userDataMcpDir>/mesh_deltas/` (`UserData/mcp/mesh_deltas/`).

5. **Topology-Preserving Sculpt & Delta JSON**:
   - Sculpt the exported `.obj` in Blender by moving vertex positions only, preserving exact vertex count and vertex index order.
   - Compute per-vertex deltas (`sculpted_vertex - base_vertex` in Unity local space) and write them as either a sparse map (`{"<index>": [dx, dy, dz]}`) or dense array (`[[dx, dy, dz], ...]`) JSON file inside `UserData/mcp/mesh_deltas/` (or pass them inline via `deltas`).

6. **Apply Deltas Live with Neck-Seam Protection**: Call `apply_mesh_vertex_deltas` with `lock_seam_vertices=true` (and optional `expectedVertexCount`) to apply deformations in real time without restarting. Neck-seam boundary deltas are automatically zeroed to prevent a head-to-body gap.

7. **Multi-Angle Review & Preset Persistence**: Call `capture_turnaround` to inspect face, bust, or full-body views from four angles.
   - If shading artifacts or unwanted distortion appear, immediately restore the clean mesh with `reset_mesh_vertex_deltas` and reduce delta magnitude.
   - Once approved, save the result with `save_mesh_delta_preset` for reuse via `load_mesh_delta_preset`.

8. **Restore Clothing State**: If you changed `set_body_preview_mode`, call `set_body_preview_mode(clothes_state="keep")` when finished.

## Gotchas

- **Never Alter Topology**: Remesh, Subdivision apply, Decimate, or adding/deleting/merging vertices changes `vertexCount` and vertex order; `apply_mesh_vertex_deltas` will reject mismatched meshes to prevent mesh explosion.
- **Keep Neck-Seam Locking Enabled**: Always keep `lock_seam_vertices=true` for `cf_O_face` and `o_body_a`; disabling it creates visible gaps at the head-neck boundary.
- **PathGuard Sandbox**: All exported base meshes, delta JSON files, and presets must reside inside `<userDataMcpDir>/mesh_deltas/` (or `[Security] AdditionalAllowedRoots` for read-only `deltas_path`).
- **BlendShape Interference**: Excessive face deltas can cause eyelid or lip clipping during facial expressions. Apply subtle deltas in small stages.
