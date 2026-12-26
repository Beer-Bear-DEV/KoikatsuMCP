---
name: kk-mcp-dev
description: "Develop, hot-reload, test, and package the KoikatsuMCP BepInEx 5 / Unity 5.6.2f1 (.NET 3.5) plugin and Blender/.zipmod pipeline. Use when modifying KoikatsuMCP C# or Python code, adding MCP tools, running build/hot-reload/E2E smoke tests, auditing BepInEx/LogOutput.log, or building Release ZIP archives."
---
# kk-mcp-dev

Develop, build, hot-reload, run E2E regression tests, and package releases for KoikatsuMCP while preserving strict Unity 5.6.2f1 / Mono `.NET 3.5` / BepInEx 5 compatibility and security invariants. *(Contributor-only skill; excluded from end-user Release ZIP archives.)*

## When to Use

- Adding new MCP tools or fixing bugs across `KoikatsuMCP.Contracts`, `KoikatsuMCP.Loader`, `KoikatsuMCP.Core`, or `blender_tools/`
- Running full builds, opt-in Core hot-reloads, 16-suite E2E smoke tests, or `BepInEx/LogOutput.log` audits
- Packaging and verifying dual end-user Release ZIP archives via `scripts/pack_release.ps1`

## Steps

1. **Configure Local Build Environment & Respect Runtime Constraints**:
   - Copy `Directory.Build.props.user.example` to `Directory.Build.props.user` (gitignored) and set `<KoikatsuDir>`, or set the `KOIKATSU_DIR` environment variable.
   - Target runtime is pure Unity 5.6.2f1 / Mono `.NET 3.5` (`Directory.Build.props` enforces `net35`, `LangVersion 7.3`, `NoStdLib=true`, and direct Koikatsu `Managed` DLL references). Never use `.NET 4.x+` APIs (`Task`, `ValueTuple`, `Span`, `string.IsNullOrWhiteSpace`, modern `HttpClient`, etc.).
   - Preserve Streamable HTTP MCP (`http://127.0.0.1:<Port>/mcp`, default `8765`, MCP `2025-03-26`) and backward compatibility across all 46 existing tools.
   - Marshal every UnityEngine and Koikatsu API call onto the Unity main thread via `MainThreadDispatcher` (`Update()` queue), and enforce `PathGuard` on every file read/write.
   - Keep `KKAPI`, `KK_MaterialEditor`, `KKABMX`, and `KK_HairAccessoryCustomizer` behind `SoftDependency` + isolated static adapter classes so missing plugins never cause JIT `TypeLoadException`.

2. **Choose the Right Architectural Layer**:
   - Implement MCP tool handlers, camera/turnaround, snapshots, ABMX, accessories, mesh deltas, custom previews, environment detection, and `.zipmod` orchestration inside `src/KoikatsuMCP.Core/`.
   - Modify `src/KoikatsuMCP.Contracts/` or `src/KoikatsuMCP.Loader/` only when changing the HTTP server, security guards (`Origin`/`Host`/CORS), `MainThreadDispatcher`, config bindings, or `IMcpHost` contracts (requires a cold Koikatsu restart).

3. **Build & Deploy**:
   - Standard full build and deployment to `<KoikatsuDir>\BepInEx\plugins\KoikatsuMCP\` (all 3 DLLs + `blender_tools/`):
     ```powershell
     powershell -ExecutionPolicy Bypass -File scripts\build.ps1
     ```
   - Fast Core-only hot-reload when editing only `KoikatsuMCP.Core` (requires developer opt-in `[Runtime] EnableHotReload = true` in `<KoikatsuDir>\BepInEx\config\com.koikatsu.mcp.cfg`):
     ```powershell
     powershell -ExecutionPolicy Bypass -File scripts\hot_reload.ps1
     ```

4. **Run E2E Regression & Log Audit**:
   - Execute cold restart, `/health` readiness wait, 16-suite `scripts/smoke_test.py` (including Wave 1–2 `Origin`/`Host`/`404` JSON/`PathGuard`/hot-reload guard tests), and `BepInEx/LogOutput.log` audit:
     ```powershell
     powershell -ExecutionPolicy Bypass -File scripts\dev_test.ps1
     ```
   - Pass `-EnableHotReload` to `dev_test.ps1` when explicitly verifying live `POST /admin/reload` reload cycles.

5. **Package & Verify Dual Release ZIPs**:
   - Build and self-verify both release archives under `dist/`:
     - `dist/KoikatsuMCP-v<Version>.zip` — game install archive (`BepInEx/` top-level only, 7 required entries, 0 forbidden entries)
     - `dist/KoikatsuMCP-skills-v<Version>.zip` — optional AI client skills archive (4 user `kk-*/SKILL.md` entries, strictly excluding `dev-skills/kk-mcp-dev`)
     ```powershell
     powershell -ExecutionPolicy Bypass -File scripts\pack_release.ps1
     ```

## Gotchas

- **No Unity Calls on Worker Threads**: Accessing `ChaControl`, `GameObject`, or `SkinnedMeshRenderer` directly from `TcpHttpServer` worker threads causes Unity exceptions or crashes. Always marshal through `MainThreadDispatcher`.
- **Inspect Real Installed DLLs**: When binding optional plugins or Koikatsu internals, inspect metadata from the actual `Managed` and `BepInEx/plugins` DLLs instead of guessing API signatures.
- **Preserve Production Security Defaults**: Never flip default `BepInEx/config/com.koikatsu.mcp.cfg` security settings (`BindAddress=127.0.0.1`, `EnableHotReload=false`, `HotReloadHotkey=None`, `AllowNonLoopbackBind=false`, `AllowExternalReadPaths=false`, `EnableFileLog=false`, and zero `Access-Control-Allow-Origin: *`).
- **Keep Repository PII-Free**: Never commit `Directory.Build.props.user`, `__pycache__/`, `*.pyc`, `dist/`, or hardcoded personal paths/usernames into source, scripts, skills, or docs.
