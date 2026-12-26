---
name: kk-lookdev-acc
description: "Equip and precision-place Koikatsu accessories (0.1mm/0.1deg), sync hair accessory color/gloss via HairAccessoryCustomizer, and perform MaterialEditor v5 shader, color, texture, and gloss lookdev using KoikatsuMCP. Use when adjusting accessory transforms, matching ribbon/hair-accessory colors, or tuning material shaders and textures."
---
# kk-lookdev-acc

Combine accessory slot management, sub-millimeter transform tuning, `KK_HairAccessoryCustomizer`, and `KK_MaterialEditor` v5 lookdev to finish character details and materials cohesively.

## When to Use

- Equipping or replacing vanilla/Sideloader accessory parts and positioning them at 0.1mm / 0.1° precision
- Syncing hair accessory colors and gloss with character hair via `KK_HairAccessoryCustomizer`
- Adjusting skin, eye, hair, clothing, or accessory colors, textures, rim lighting, gloss, or shaders via `KK_MaterialEditor`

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

1. **Back Up with a Snapshot**: Call `save_snapshot` before modifying multiple accessory slots or materials.

2. **Inspect Current Slots & Materials**:
   - Call `list_accessories` to inspect slot indices, categories, part IDs, parent bones, and `addMove[0|1]` transforms.
   - For material work, call `list_materials` and `get_material_properties` first to obtain exact `materialName`, `rendererName`, `objectType`, `slot`, and shader property keys.

3. **Equip & Precision-Position Accessories**:
   - Use `set_accessory_id` to set `slot`, `type`, `id`, and optional `parent_key`.
   - Use `set_accessory_transform` for position (cm; `0.01` = 0.1mm), rotation (deg), and scale on `move_index` `0` or `1`. Prefer `relative=true` for small nudges on already-placed items to preserve existing coordinates.

4. **Color & Hair Accessory Synchronization**:
   - Call `set_accessory_color` to update accessory color slots 1–4 (RGBA/hex).
   - For hair accessories, call `set_hair_accessory_customizer` to configure `match_hair_color`, `use_hair_gloss`, `outline_color`, `accessory_color`, and `hair_length`.

5. **Material Editor v5 Lookdev**:
   - Use `set_material_color`, `set_material_float`, `set_material_vector`, `set_material_keyword`, and `set_material_texture` to refine shading and textures.
   - When switching shaders, call `list_shaders` first to confirm installed shader names, call `set_material_shader`, and immediately re-run `get_material_properties` to inspect the updated shader's property list.

6. **4-View Review & Selective Reset**: Call `capture_turnaround` to inspect front, 3/4, side, and back views for clipping, floating accessories, harsh speculars, or color mismatch. Use `reset_material_property` to revert individual material overrides cleanly.

## Gotchas

- **Soft-Dependency Guards**: `KK_MaterialEditor` and `KK_HairAccessoryCustomizer` are optional plugins. If either is reported unavailable, do not abort—fall back to vanilla accessory color/transform tools and inform the user.
- **PathGuard Texture Sandbox**: Under default security settings (`AllowExternalReadPaths=false`), `set_material_texture(filePath=...)` only reads `.png`/`.jpg`/`.jpeg` files (max 32 MB) inside `<userDataMcpDir>` (`UserData/mcp/`) or directories listed in `[Security] AdditionalAllowedRoots` in `BepInEx/config/com.koikatsu.mcp.cfg`. Place external textures under `UserData/mcp/preview/` or pass `base64Data`.
- **Avoid Overwriting Absolute Transforms**: Passing `relative=false` with partial or zeroed axes wipes existing accessory placement. Read current `addMove` values first or use `relative=true`.
- **Lighting Angle Bias**: Gloss, specular, and rim lighting that look balanced from the front can blow out on side or back views. Always verify with a 4-view turnaround.
