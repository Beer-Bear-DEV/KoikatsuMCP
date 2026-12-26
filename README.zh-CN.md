# KoikatsuMCP

[English](README.md) | [한국어](README.ko.md) | [日本語](README.ja.md) | **简体中文**

专为 **Koikatsu! 恋活本体（KK / Unity 5.6.2f1 / Mono .NET 3.5 / BepInEx 5）** 捏人界面（CharaMaker）打造的 **Streamable HTTP MCP（`2025-03-26`）插件 + Blender / `.zipmod` 自动化管线**，支持 AI Agent 实时控制角色造型与材质。

> **支持范围**：仅支持 Koikatsu! 本体（KK，`Koikatu.exe` / BepInEx 5）。暂不官方支持 Koikatsu Sunshine 等其他作品。

---

## 快速上手 (Quick Start)

1. **下载发布包**：前往 [Releases 页面](https://github.com/Beer-Bear-DEV/KoikatsuMCP/releases/latest) 下载游戏安装用 **`KoikatsuMCP-v2.0.0.zip`**。（该压缩包顶层仅包含 `BepInEx/` 目录，不会污染游戏根目录。）
2. **解压到游戏根目录**：将 **`KoikatsuMCP-v2.0.0.zip`** 直接解压至 `Koikatu.exe` 所在的 Koikatsu 安装目录。解压后目录结构如下：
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
3. **启动游戏并验证**：启动 Koikatsu 后，在浏览器打开 [`http://127.0.0.1:8765/health`](http://127.0.0.1:8765/health)，若返回包含 `"ok": true` 的 JSON 即表示安装成功。
4. **连接 MCP 客户端**：复制下方 [MCP 客户端连接配置](#mcp-客户端连接配置) 即可立即使用。

---

## 分级前置要求 (3-Tier Requirements)

| 级别 | 可用功能 | 前置要求 |
| --- | --- | --- |
| **Tier 1：基础 MCP（40+ 工具）** | 脸部（52）与体型（44）滑块、统一快照与回滚、骨骼基准四视图环拍、饰品精密定位、网格顶点 Delta 雕刻、可选 Mod 联动 | **Koikatsu (KK) + BepInEx 5**（无需额外运行环境） |
| **Tier 2：Blender 自定义部件实时预览** | 导出头部/身体参考模型与挂点（`export_rig_reference`）、Blender 建模导出、免重启游戏实时预览（`preview_custom_mesh`） | **Blender 2.80+ / 4.x / 5.x**（仅使用 Blender 内置 Python，**无需外部 `pip`**） |
| **Tier 3：`.zipmod` 自动打包（可选）** | 通过 `build_zipmod` 自动构建、校验并部署 Sideloader `.zipmod` 至 `mods/` | **Python 3.9+** + 依赖安装：<br>`pip install -r "<blenderToolsDir>/requirements.txt"` |

### 可选 Koikatsu 插件 (SoftDependency)

以下插件均为可选项；未安装时不会导致游戏崩溃，其余工具仍可正常运行。

| 插件 | GUID | 联动功能 |
| --- | --- | --- |
| **KKAPI** | `marco.kkapi` | 增强捏人界面状态与角色检测、支持 MoreAccessories 扩展槽位 |
| **KK_MaterialEditor** (v5+) | `com.deathweasel.bepinex.materialeditor` | 实时查看、修改并重置材质颜色、Float、Vector、关键字、着色器与贴图 |
| **KKABMX** | `KKABMX.Core` | 批量控制脸部、身体与四肢骨骼的 Scale / Position / Rotation / Length 滑块 |
| **KK_HairAccessoryCustomizer** | `com.deathweasel.bepinex.hairaccessorycustomizer` | 自动同步发饰颜色与光泽 |

---

## MCP 客户端连接配置

KoikatsuMCP 提供 **Streamable HTTP（`POST http://127.0.0.1:8765/mcp`，JSON-RPC 2.0，MCP `2025-03-26`）** 接口。（如修改端口，请与 `BepInEx/config/com.koikatsu.mcp.cfg` 中的 `[Server] Port` 保持一致。）

### 1. 原生 Streamable HTTP 客户端（Antigravity / Cursor / Claude Code / VS Code）

**Antigravity (`mcp_config.json`) / Cursor (`~/.cursor/mcp.json`)**：

```json
{
  "mcpServers": {
    "koikatsu": {
      "url": "[http://127.0.0.1:8765/mcp](http://127.0.0.1:8765/mcp)"
    }
  }
}
```

**Claude Code (`.mcp.json`) / VS Code（`.vscode/mcp.json` 请将顶层键名改为 `"servers"`）**：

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

### 2. Claude Desktop（本地 `stdio` 客户端 `mcp-remote` 桥接）

Claude Desktop 的 `claude_desktop_config.json` 仅直接支持本地 `stdio` 模式，需在 Node.js 环境下通过 `mcp-remote` 桥接连接：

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

> **注意**：使用 `mcp-remote` 需要预先安装 Node.js（LTS）。KoikatsuMCP 仅提供请求-响应模式的 `POST /mcp`，对 `GET /mcp` SSE 流会返回 `405 Method Not Allowed`；视桥接工具版本不同，可能需要指定 Streamable HTTP（`http-only`）传输参数。

---

## 提供的 MCP 工具（共 46 个）

| 分类 | 工具 | 说明 |
| --- | --- | --- |
| 状态 / 相机 / 环拍 | `ping`, `get_status`, `enter_maker`, `get_camera`, `set_camera`, `capture_screenshot`, `capture_turnaround`, `reload_core` | 查询场景/角色/本地工具路径（`blenderToolsDir`、`detectedBlenderExe`、`modsDir`），基于骨骼（`cf_j_head`/`cf_j_spine03`/`cf_j_hips`）的 `face_*`/`bust_*`/`full_*` 预设，隐藏 UI 四视图环拍 + 2x2 拼图 |
| 脸型 / 体型与快照 | `get_face_params`, `get_body_params`, `set_face_params`, `set_body_params`, `save_snapshot`, `list_snapshots`, `restore_snapshot`, `delete_snapshot` | 脸部（52）与体型（44）滑块实时调节并同步 UI；包含 ABMX、饰品与网格 Delta 的统一快照保存/回滚 |
| Material Editor | `list_materials`, `list_shaders`, `get_material_properties`, `set_material_color`, `set_material_float`, `set_material_vector`, `set_material_keyword`, `set_material_shader`, `set_material_texture`, `reset_material_property` | 联动 `KK_MaterialEditor` v5 实时查询、编辑与重置材质 |
| 饰品与发饰 | `list_accessories`, `set_accessory_id`, `set_accessory_transform`, `set_accessory_color`, `set_hair_accessory_customizer` | 槽位穿戴/卸下、0.1mm / 0.1° 精密变换（`addMove[0]`/`[1]`）、颜色 1~4、`KK_HairAccessoryCustomizer` 开关 |
| KKABMX 骨骼控制 | `list_abmx_bones`, `get_abmx`, `set_abmx` | 查询并批量修改脸部/身体/四肢骨骼的 `ScaleModifier`/`PositionModifier`/`RotationModifier`/`LengthModifier` |
| 网格顶点 Delta | `list_character_meshes`, `export_mesh_base`, `apply_mesh_vertex_deltas`, `save_mesh_delta_preset`, `load_mesh_delta_preset`, `reset_mesh_vertex_deltas`, `set_body_preview_mode` | `cf_O_face`/`o_body_a` 带拓扑校验的实时顶点雕刻预览、颈部接缝（`lock_seam_vertices`）自动锁定、服装遮挡预览切换 |
| Blender 预览与 `.zipmod` | `export_rig_reference`, `preview_custom_mesh`, `update_custom_preview`, `clear_custom_preview`, `build_zipmod` | 导出头部/身体参考模型与挂点、免重启实时挂载自定义头发/饰品并隐藏原发、Unity 5.6.2f1 `.zipmod` 自动构建/校验/部署 |

---

## 主要配置与安全说明 (`BepInEx/config/com.koikatsu.mcp.cfg`)

首次启动游戏时会自动生成 `BepInEx/config/com.koikatsu.mcp.cfg`。

| 分节 | 键名 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `[Server]` | `BindAddress` | `127.0.0.1` | 出于本地安全考虑，强烈建议保持回环地址（`127.0.0.1`）。 |
| `[Server]` | `Port` | `8765` | HTTP MCP 服务端口。若与其他程序冲突，请修改后重启游戏。 |
| `[Server]` | `AutoStart` | `true` | 游戏启动时是否自动启动 MCP 服务。 |
| `[Security]` | `AllowedOrigins` | `""` | 额外允许的浏览器 `Origin` 列表（逗号或分号分隔，禁止 `*`）。默认仅放行回环来源（`http://127.0.0.1`、`http://localhost`），外部 `Origin`/`Host` 将返回 `403 Forbidden`。 |
| `[Security]` | `AllowNonLoopbackBind` | `false` | 为 `false` 时，非回环的 `BindAddress` 会强制回退为 `127.0.0.1`。请保持 `false` 以免向局域网无认证暴露。 |
| `[Security]` | `AdditionalAllowedRoots` | `""` | 额外允许文件读取的根目录（用分号 `;` 分隔）。文件写入严格隔离在 `UserData/mcp/` 目录内。 |
| `[Security]` | `AllowExternalReadPaths` | `false` | 是否允许读取 `UserData/mcp/` 及 `AdditionalAllowedRoots` 之外的路径。 |
| `[Runtime]` | `RunInBackground` | `true` | 游戏窗口失焦或最小化时继续处理 MCP 请求。 |
| `[Runtime]` | `EnableHotReload` | `false` | **开发者专用 Opt-in**。普通用户建议保持 `false`（同时禁用 `POST /admin/reload`、`reload_core` 与热键）。 |
| `[Runtime]` | `HotReloadHotkey` | `None` | 运行时热重载快捷键（仅在 `EnableHotReload = true` 时生效）。 |
| `[Blender]` | `BlenderExePath` | `""` | 指定 `blender.exe` 路径（留空时自动从 `PATH`、`Program Files` 与注册表检测）。 |
| `[Blender]` | `PythonExePath` | `""` | `.zipmod` 构建所用 Python 3 路径（留空时自动检测，并自动忽略 Microsoft Store 的 `WindowsApps` 假桩）。 |
| `[Logging]` | `EnableFileLog` | `false` | 是否在 `UserData/mcp/logs/` 额外写入按日分割的日志文件（默认仅写入 `BepInEx/LogOutput.log`）。 |
| `[Logging]` | `LogLevel` | `Info` | 最低日志级别（`Info`、`Warning`、`Error`）。 |

---

## AI 技能安装指南（普通用户向 4 项，可选）

[Releases 页面](https://github.com/Beer-Bear-DEV/KoikatsuMCP/releases/latest)提供的独立压缩包 **`KoikatsuMCP-skills-v2.0.0.zip`**（或本仓库的 `skills/` 目录）包含 **4 个普通用户向技能**，可引导 AI Agent 严格遵循 KoikatsuMCP 工作流：

- `kk-sculpt-loop/SKILL.md` — 脸部（52）、体型（44）与 KKABMX 迭代捏脸及 2x2 四视图验收
- `kk-lookdev-acc/SKILL.md` — 饰品 0.1mm/0.1° 精密摆放、`HairAccessoryCustomizer` 与 `MaterialEditor` v5 材质调优
- `kk-mesh-delta/SKILL.md` — `cf_O_face`/`o_body_a` 颈部接缝保护实时顶点 Delta 雕刻
- `kk-blender-part/SKILL.md` — Blender 参考导入 → 自定义头发/饰品制作 → 实时预览 → `.zipmod` 构建

将 `KoikatsuMCP-skills-v2.0.0.zip` 直接解压至你使用的 AI Agent 技能目录（例如 Antigravity `~/.gemini/config/skills/` 或工作区 `.agents/skills/`）即可。（无需放入游戏目录；仓库内的 `dev-skills/kk-mcp-dev/` 仅供 C# 插件开发者使用，普通用户无需安装。）

---

## 故障排查 (Troubleshooting)

- **无法访问 `http://127.0.0.1:8765/health`**：请检查 `BepInEx/LogOutput.log` 中的 `KoikatsuMCP` 日志。若 `8765` 端口被占用，请修改 `BepInEx/config/com.koikatsu.mcp.cfg` 的 `[Server] Port` 后重启游戏。
- **出现路径拒绝错误（`outside allowed roots`）**：这说明 `PathGuard` 安全沙箱已拦截越界访问。请将工作文件放在 `<KoikatsuDir>/UserData/mcp/` 下（如 `UserData/mcp/work/`），或在 `com.koikatsu.mcp.cfg` 的 `[Security] AdditionalAllowedRoots` 中添加对应目录。
- **`build_zipmod` 报 Python 或 `UnityPy`/`Pillow` 缺失错误**：请安装官方 Python 3.9+，并依据 `get_status` 返回的 `blenderTools.requirementsTxt` 路径执行 `pip install -r "<path>/requirements.txt"`。Windows 应用商店自带的假桩（`WindowsApps\python.exe`）会被自动忽略。

---

## 开发者构建与发布打包 (Contributors)

### 1. 本地构建环境配置

1. 安装 .NET SDK（MSBuild）。（`Directory.Build.props` 会强制执行仅引用 Koikatsu `Managed` DLL 的纯 `net35` + `NoStdLib` 构建。）
2. 将 `Directory.Build.props.user.example` 复制为 `Directory.Build.props.user`（已被 `.gitignore` 忽略），并在 `<KoikatsuDir>` 中填入本机 Koikatsu 安装路径（或配置 `KOIKATSU_DIR` 环境变量）。

### 2. 构建、开发与打包命令

```powershell
# 1. 全量构建并部署到 <KoikatsuDir>\BepInEx\plugins\KoikatsuMCP\
powershell -ExecutionPolicy Bypass -File scripts\build.ps1

# 2. Core 无停机热重载（需在 com.koikatsu.mcp.cfg 中设置 EnableHotReload = true）
powershell -ExecutionPolicy Bypass -File scripts\hot_reload.ps1

# 3. 冷重启 + 16 项 E2E 冒烟测试 + LogOutput.log 审计
powershell -ExecutionPolicy Bypass -File scripts\dev_test.ps1

# 4. 生成并自动校验两份普通用户发布包：
#    - dist/KoikatsuMCP-v2.0.0.zip        (游戏根目录安装用，仅含 BepInEx/)
#    - dist/KoikatsuMCP-skills-v2.0.0.zip (AI 客户端技能注册用 4 项)
powershell -ExecutionPolicy Bypass -File scripts\pack_release.ps1
```

---

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。（另行安装的 Koikatsu 游戏本体及第三方 BepInEx 插件版权归各自原作者所有。）