---
name: kk-sculpt-loop
description: "Iteratively sculpt Koikatsu character face (52) and body (44) sliders, expressions/gaze, non-slider face parts, and KKABMX bone modifiers using KoikatsuMCP, verifying every adjustment with bone-anchored 2x2 turnaround captures and snapshot rollbacks. Use when adjusting facial features, expressions, body proportions, KKABMX bone scales, reference-based likeness tuning, or multi-angle turnaround comparisons."
---
# kk-sculpt-loop

Iteratively refine Koikatsu character proportions and likeness by combining face/body sliders, `KKABMX` bone modifiers, unified snapshots, and fixed-angle 4-view turnaround captures.

## When to Use

- Adjusting facial impressions, features, or body proportions on a Koikatsu character
- Refining likeness over multiple turns against a reference image or concept
- Tuning head, shoulder, waist, torso, or limb ratios with `KKABMX` bone scale/position/rotation/length modifiers
- Comparing before-and-after edits with fixed-framing 2x2 turnaround contact sheets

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

1. **Verify Connection & CharaMaker State**: Run Step 0 if needed, then confirm via `get_status` that the MCP server (default `http://127.0.0.1:8765/mcp`, configurable in `BepInEx/config/com.koikatsu.mcp.cfg`) and an active CharaMaker character are loaded.

2. **Create a Baseline Snapshot**: Before modifying any parameter, call `save_snapshot` to back up the initial state. Unified snapshots store face/body sliders, expression/gaze state, hair/face parts & makeup, `KKABMX` bone modifiers, accessories, and active mesh deltas for safe rollback.

3. **Stabilize Expression & Gaze Before Capture**: Call `get_expression` and `set_expression` (for example `eyes_blink=false` to avoid mid-blink captures, and `look_eyes_ptn`/`look_neck_ptn` for consistent gaze) before taking turnaround screenshots.

4. **Capture Baseline Turnaround**: Call `capture_turnaround` with `mode="face"`, `mode="bust"`, or `mode="full"` and `make_grid=true` to establish a 2x2 visual baseline. Bone-anchored presets (`cf_j_head`, `cf_j_spine03`, `cf_j_hips`) keep camera framing identical across iterations.

5. **Read Current Values First**: Call `get_face_params`, `get_body_params`, `get_face_parts`, `list_abmx_bones`, and `get_abmx` to inspect existing values before making edits so you do not overwrite unrelated proportions.

6. **Apply Small Incremental Edits**: Use `set_face_params`, `set_body_params`, `set_face_parts`, `set_expression`, and `set_abmx` in modest increments rather than extreme jumps. Establish primary proportions (head size, shoulders, waist, hips, limbs) before fine-tuning facial details, eye styles/colors, lashes, makeup, or expressions.

7. **Multi-Angle Review & Branching**: Re-run `capture_turnaround` to inspect front, 3/4, side, and back views together.
   - If the edit improved the silhouette, save milestone snapshots with `save_snapshot` and continue refining.
   - If proportions break or clipping appears, immediately roll back with `restore_snapshot` and retry with smaller deltas.

## Gotchas

- **Use Native Expression & Face Part Controls (Never Paint Expressions on Skin)**: Never paint facial expressions, half-lidded eyes, open mouths, or teeth/fangs onto skin textures. Always use `set_expression` (`eyebrow_ptn`, `eyes_ptn`, `eyes_open`, `eyes_blink`, `mouth_ptn`, `mouth_open`, `look_eyes_ptn`, `look_neck_ptn`) and `set_face_parts` (`double_tooth`, `cheek_id`/`cheek_color`, `eyelashes_id`/`eyelashes_color`, `eyeshadow_id`, `lip_id`, etc.) first.
- **Avoid Front-View Bias**: Pushing eyes, nose, or jaw solely for the front view often flattens or exaggerates the profile. Always verify all four turnaround angles.
- **KKABMX Soft Dependency**: `KKABMX` is optional. If `get_status` reports `abmxAvailable: false` (or ABMX tools report unavailable), do not abort—continue using vanilla face/body sliders.
- **Isolate One Region per Turn**: Changing major face and full-body bone proportions in a single step makes side effects hard to trace. Iterate region by region.
