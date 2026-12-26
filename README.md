# KoikatsuMCP

**English** | [한국어](README.ko.md) | [日本語](README.ja.md) | [简体中文](README.zh-CN.md)

A **Streamable HTTP MCP (`2025-03-26`) plugin + Blender/`.zipmod` pipeline** that lets AI agents control **Koikatsu (KK / Unity 5.6.2f1 / Mono .NET 3.5 / BepInEx 5)** CharaMaker in real time.

> **Supported Title**: Koikatsu base game (KK, `Koikatu.exe` / BepInEx 5). Other titles such as Koikatsu Sunshine (KKS) are not officially supported yet.

---

## Quick Start

1. **Download the Release ZIP**: Download **`KoikatsuMCP-v2.0.0.zip`** from the [Releases page](https://github.com/Beer-Bear-DEV/KoikatsuMCP/releases/latest). (This archive contains only a top-level `BepInEx/` folder, so it will not clutter your game root directory.)
2. **Extract to Game Root**: Extract **only `KoikatsuMCP-v2.0.0.zip`** directly into your Koikatsu installation folder (where `Koikatu.exe` is located). The resulting layout should look like this:
   ```text
   <KoikatsuDir>/
   └── BepInEx/
       └── plugins/
           └── KoikatsuMCP/
               ├── KoikatsuMCP.dll
               ├── KoikatsuMCP.Contracts.dll
               ├── KoikatsuMCP.Core.dll
               └── blender_tools/
                   ├── import_kk_reference.py
                   ├── export_kk_part.py
                   ├── zipmod_builder.py
                   └── requirements.txt
   ```
3. **Launch & Verify**: Start Koikatsu and open [`http://127.0.0.1:8765/health`](http://127.0.0.1:8765/health) in a browser. If you receive a JSON response containing `"ok": true`, installation succeeded.
4. **Connect Your MCP Client**: Copy one of the snippets in [MCP Client Configuration](#mcp-client-configuration) below and start using it right away.

---

## Requirements by Tier (3-Tier Requirements)

| Tier | Available Features | Requirements |
| --- | --- | --- |
| **Tier 1: Core MCP (40+ tools)** | Face (52) & body (44) sliders, unified snapshots/restore, bone-anchored 4-angle turnaround capture, precision accessory placement, mesh vertex deltas, optional mod integrations | **Koikatsu (KK) + BepInEx 5** (no extra runtime needed) |
| **Tier 2: Blender Custom Part Live Preview** | Head/body rig reference export (`export_rig_reference`), Blender modeling & export, restart-free live preview (`preview_custom_mesh`) | **Blender 2.80+ / 4.x / 5.x** (uses Blender's bundled Python only; **no external `pip` required**) |
| **Tier 3: Automated `.zipmod` Packaging (Optional)** | Build, validate, and deploy Sideloader `.zipmod` packages to `mods/` via `build_zipmod` | **Python 3.9+** + dependencies:<br>`pip install -r "<blenderToolsDir>/requirements.txt"` |

### Optional Koikatsu Mods (SoftDependency)

All plugins below are optional. If any are not installed, KoikatsuMCP will not crash and all remaining tools will continue working normally.

| Plugin | GUID | Integrated Features |
| --- | --- | --- |
| **KKAPI** | `marco.kkapi` | Enhanced CharaMaker state/character detection, MoreAccessories extended slot support |
| **KK_MaterialEditor** (v5+) | `com.deathweasel.bepinex.materialeditor` | Real-time material color/float/vector/keyword/shader/texture editing & reset |
| **KKABMX** | `KKABMX.Core` | Batch control of face/body/limb bone `Scale`/`Position`/`Rotation`/`Length` sliders |
| **KK_HairAccessoryCustomizer** | `com.deathweasel.bepinex.hairaccessorycustomizer` | Automatic hair accessory color & gloss synchronization |

---

## MCP Client Configuration

KoikatsuMCP exposes a **Streamable HTTP (`POST http://127.0.0.1:8765/mcp`, JSON-RPC 2.0, MCP `2025-03-26`)** endpoint. (If you change the port, match `[Server] Port` in `BepInEx/config/com.koikatsu.mcp.cfg`.)

### 1. Native Streamable HTTP Clients (Antigravity / Cursor / Claude Code / VS Code)

**Antigravity (`mcp_config.json`) / Cursor (`~/.cursor/mcp.json`)**:

```json
{
  "mcpServers": {
    "koikatsu": {
      "url": "[http://127.0.0.1:8765/mcp](http://127.0.0.1:8765/mcp)"
    }
  }
}
```

**Claude Code (`.mcp.json`) / VS Code (use top-level `"servers"` key in `.vscode/mcp.json`)**:

```json
{
  "mcpServers": {
    "koikatsu": {
      "type": "http",
      "url": "[http://127.0.0.1:8765/mcp](http://127.0.0.1:8765/mcp)"
    }
  }
}
```

### 2. Claude Desktop (`mcp-remote` Bridge for Local `stdio` Clients)

Because Claude Desktop's `claude_desktop_config.json` only supports local `stdio` servers directly, connect via `mcp-remote` using Node.js:

```json
{
  "mcpServers": {
    "koikatsu": {
      "command": "npx",
      "args": ["-y", "mcp-remote", "[http://127.0.0.1:8765/mcp](http://127.0.0.1:8765/mcp)", "--allow-http"]
    }
  }
}
```

> **Note**: Node.js (LTS) must be installed to use `mcp-remote`. KoikatsuMCP serves request-response `POST /mcp` only and returns `405 Method Not Allowed` for `GET /mcp` SSE streams; depending on your `mcp-remote` version, Streamable HTTP (`http-only`) transport options may be required.

---

## Available MCP Tools (46 Total)

| Category | Tools | Description |
| --- | --- | --- |
| Status / Camera / Turnaround | `ping`, `get_status`, `enter_maker`, `get_camera`, `set_camera`, `capture_screenshot`, `capture_turnaround`, `reload_core` | Query scene/character/local paths (`blenderToolsDir`, `detectedBlenderExe`, `modsDir`), bone-anchored (`cf_j_head`/`cf_j_spine03`/`cf_j_hips`) `face_*`/`bust_*`/`full_*` presets, UI-hidden 4-angle capture + 2x2 sheet |
| Face / Body & Snapshots | `get_face_params`, `get_body_params`, `set_face_params`, `set_body_params`, `save_snapshot`, `list_snapshots`, `restore_snapshot`, `delete_snapshot` | Real-time face (52) & body (44) slider edits with UI sync, unified snapshot/restore including ABMX, accessories, and mesh deltas |
| Material Editor | `list_materials`, `list_shaders`, `get_material_properties`, `set_material_color`, `set_material_float`, `set_material_vector`, `set_material_keyword`, `set_material_shader`, `set_material_texture`, `reset_material_property` | Live material inspection, editing, and reset via `KK_MaterialEditor` v5 |
| Accessories & Hair Acc | `list_accessories`, `set_accessory_id`, `set_accessory_transform`, `set_accessory_color`, `set_hair_accessory_customizer` | Slot equip/unequip, 0.1 mm / 0.1° precision transforms (`addMove[0]`/`[1]`), Colors 1–4, `KK_HairAccessoryCustomizer` toggle |
| KKABMX Bone Control | `list_abmx_bones`, `get_abmx`, `set_abmx` | Query and batch-edit `ScaleModifier`/`PositionModifier`/`RotationModifier`/`LengthModifier` for face/body/limb bones |
| Mesh Vertex Deltas | `list_character_meshes`, `export_mesh_base`, `apply_mesh_vertex_deltas`, `save_mesh_delta_preset`, `load_mesh_delta_preset`, `reset_mesh_vertex_deltas`, `set_body_preview_mode` | Topology-verified live sculpting preview for `cf_O_face`/`o_body_a` with automatic neck seam protection (`lock_seam_vertices`) & clothing preview toggle |
| Blender Preview & `.zipmod` | `export_rig_reference`, `preview_custom_mesh`, `update_custom_preview`, `clear_custom_preview`, `build_zipmod` | Export head/body rig guides & attach points, restart-free live custom hair/accessory preview with base hair hiding, automated Unity 5.6.2f1 `.zipmod` build/verify/deploy |

---

## Configuration & Security (`BepInEx/config/com.koikatsu.mcp.cfg`)

`BepInEx/config/com.koikatsu.mcp.cfg` is automatically generated on first launch.

| Section | Key | Default | Description |
| --- | --- | --- | --- |
| `[Server]` | `BindAddress` | `127.0.0.1` | Strongly recommended to keep on loopback (`127.0.0.1`) for local security. |
| `[Server]` | `Port` | `8765` | HTTP MCP server port. Change and restart the game if it conflicts with another app. |
| `[Server]` | `AutoStart` | `true` | Automatically start the MCP server when the game launches. |
| `[Security]` | `AllowedOrigins` | `""` | Additional allowed browser `Origin` entries (comma/semicolon-separated; `*` is disallowed). Only loopback (`http://127.0.0.1`, `http://localhost`) is allowed by default; external `Origin`/`Host` requests are rejected with `403 Forbidden`. |
| `[Security]` | `AllowNonLoopbackBind` | `false` | When `false`, non-loopback `BindAddress` values fall back to `127.0.0.1`. Keep `false` to prevent unauthenticated LAN exposure. |
| `[Security]` | `AdditionalAllowedRoots` | `""` | Semicolon-separated (`;`) extra allowed directories for file reads. File writes are strictly sandboxed under `UserData/mcp/`. |
| `[Security]` | `AllowExternalReadPaths` | `false` | Allow reading files outside `UserData/mcp/` and `AdditionalAllowedRoots`. |
| `[Runtime]` | `RunInBackground` | `true` | Keep processing MCP requests while the game window is unfocused or minimized. |
| `[Runtime]` | `EnableHotReload` | `false` | **Developer opt-in only**. Keep `false` for regular use (blocks `POST /admin/reload`, `reload_core`, and the hotkey). |
| `[Runtime]` | `HotReloadHotkey` | `None` | Runtime hot-reload shortcut key (active only when `EnableHotReload = true`). |
| `[Blender]` | `BlenderExePath` | `""` | Explicit path to `blender.exe` (auto-detected via `PATH`, `Program Files`, and Windows Registry if blank). |
| `[Blender]` | `PythonExePath` | `""` | Explicit Python 3 path for `.zipmod` builds (auto-detected if blank; Microsoft Store `WindowsApps` stubs are automatically ignored). |
| `[Logging]` | `EnableFileLog` | `false` | Enable extra daily log files under `UserData/mcp/logs/` (by default only `BepInEx/LogOutput.log` is used). |
| `[Logging]` | `LogLevel` | `Info` | Minimum log level (`Info`, `Warning`, `Error`). |

---

## AI Skills Installation Guide (4 End-User Skills, Optional)

The separate **`KoikatsuMCP-skills-v2.0.0.zip`** archive on the [Releases page](https://github.com/Beer-Bear-DEV/KoikatsuMCP/releases/latest) (or the `skills/` folder in this repository) includes **4 end-user skills** that guide AI agents through KoikatsuMCP workflows:

- `kk-sculpt-loop/SKILL.md` — Iterative face (52), body (44), and KKABMX sculpting with 2x2 turnaround inspection
- `kk-lookdev-acc/SKILL.md` — 0.1 mm / 0.1° accessory placement, `HairAccessoryCustomizer`, and `MaterialEditor` v5 lookdev
- `kk-mesh-delta/SKILL.md` — Real-time `cf_O_face`/`o_body_a` vertex delta sculpting with neck seam protection
- `kk-blender-part/SKILL.md` — Blender reference import → custom hair/accessory modeling → live preview → `.zipmod` build

Extract `KoikatsuMCP-skills-v2.0.0.zip` directly into your AI agent's skills directory (e.g., Antigravity `~/.gemini/config/skills/` or workspace `.agents/skills/`). (Do not place it in the game folder. `dev-skills/kk-mcp-dev/` in this repo is for C# plugin contributors only and is not needed for regular users.)

---

## Troubleshooting

- **Cannot reach `http://127.0.0.1:8765/health`**: Check `KoikatsuMCP` entries in `BepInEx/LogOutput.log`. If port `8765` is already in use, change `[Server] Port` in `BepInEx/config/com.koikatsu.mcp.cfg` and restart the game.
- **Path rejected (`outside allowed roots`)**: The `PathGuard` security sandbox blocked access. Place working files under `<KoikatsuDir>/UserData/mcp/` (e.g., `UserData/mcp/work/`) or add your folder to `[Security] AdditionalAllowedRoots` in `com.koikatsu.mcp.cfg`.
- **Python or `UnityPy`/`Pillow` errors in `build_zipmod`**: Install official Python 3.9+ and run `pip install -r "<path>/requirements.txt"` using the `blenderTools.requirementsTxt` path returned by `get_status`. Windows Microsoft Store stubs (`WindowsApps\python.exe`) are ignored automatically.

---

## Building from Source & Release Packaging (Contributors)

### 1. Local Build Setup

1. Install the .NET SDK (MSBuild). (`Directory.Build.props` enforces pure `net35` + `NoStdLib` compilation referencing only Koikatsu's `Managed` DLLs.)
2. Copy `Directory.Build.props.user.example` to `Directory.Build.props.user` (gitignored) and set `<KoikatsuDir>` to your Koikatsu installation path (or set the `KOIKATSU_DIR` environment variable).

### 2. Build, Dev & Packaging Commands

```powershell
# 1. Full build and deploy to <KoikatsuDir>\BepInEx\plugins\KoikatsuMCP\
powershell -ExecutionPolicy Bypass -File scripts\build.ps1

# 2. Zero-downtime Core hot reload (requires EnableHotReload = true in com.koikatsu.mcp.cfg)
powershell -ExecutionPolicy Bypass -File scripts\hot_reload.ps1

# 3. Cold restart + 16-item E2E smoke test + LogOutput.log audit
powershell -ExecutionPolicy Bypass -File scripts\dev_test.ps1

# 4. Build and auto-verify both end-user Release ZIPs:
#    - dist/KoikatsuMCP-v2.0.0.zip        (game root install, BepInEx/ only)
#    - dist/KoikatsuMCP-skills-v2.0.0.zip (4 end-user AI skills)
powershell -ExecutionPolicy Bypass -File scripts\pack_release.ps1
```

---

## License

This project is licensed under the [MIT License](LICENSE). (Koikatsu itself and third-party BepInEx plugins installed separately belong to their respective copyright holders.)