# KoikatsuMCP

[English](README.md) | **한국어** | [日本語](README.ja.md) | [简体中文](README.zh-CN.md)

Koikatsu 본편(**KK / Unity 5.6.2f1 / Mono .NET 3.5 / BepInEx 5**) CharaMaker를 AI 에이전트가 실시간으로 제어할 수 있게 해주는 **Streamable HTTP MCP (`2025-03-26`) 플러그인 + Blender/`.zipmod` 파이프라인**입니다.

> **지원 범위**: Koikatsu 본편(KK, `Koikatu.exe` / BepInEx 5) 기준입니다. (Koikatsu Sunshine 등 타 타이틀은 현재 공식 지원 대상이 아닙니다.)

---

## Quick Start

1. **Release ZIP 다운로드**: [Releases 페이지](https://github.com/Beer-Bear-DEV/KoikatsuMCP/releases/latest)에서 게임 설치용 **`KoikatsuMCP-v2.0.0.zip`**을 내려받습니다. (이 ZIP은 최상단에 `BepInEx/` 폴더만 포함되어 게임 루트에 불필요한 파일을 남기지 않습니다.)
2. **게임 루트에 압축 해제**: `Koikatu.exe`가 있는 Koikatsu 설치 폴더에 **`KoikatsuMCP-v2.0.0.zip`만** 그대로 압축을 풉니다. 설치 후 아래 구조가 만들어집니다.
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
3. **게임 실행 및 동작 확인**: Koikatsu를 실행한 뒤 웹 브라우저에서 [`http://127.0.0.1:8765/health`](http://127.0.0.1:8765/health)를 열어 `"ok": true` JSON 응답이 나오면 설치 완료입니다.
4. **MCP 클라이언트 연결**: 아래 [MCP 클라이언트 연결 설정](#mcp-클라이언트-연결-설정)을 복사해 붙여 넣으면 바로 사용할 수 있습니다.

---

## 기능별 사전 요건 (3-Tier Requirements)

| 단계 | 사용 가능한 기능 | 필수 요건 |
| --- | --- | --- |
| **Tier 1: 기본 MCP (40+ 도구)** | 얼굴(52)·체형(44) 슬라이더, 통합 스냅샷/원복, 본 기준 4면 턴어라운드 캡처, 악세서리 정밀 배치, 메쉬 버텍스 델타, 선택 모드 연동 | **Koikatsu (KK) + BepInEx 5** (추가 런타임 불필요) |
| **Tier 2: Blender 커스텀 파츠 실시간 프리뷰** | 두상/바디 레퍼런스 추출(`export_rig_reference`), Blender 모델링·익스포트, 게임 재시작 없는 실시간 프리뷰(`preview_custom_mesh`) | **Blender 2.80+ / 4.x / 5.x** (Blender 내장 Python만 사용, **외부 `pip` 불필요**) |
| **Tier 3: `.zipmod` 자동 패키징 (선택)** | `build_zipmod` 도구로 Sideloader `.zipmod` 자동 생성·검증·`mods/` 배포 | **Python 3.9+** + 아래 의존성 설치:<br>`pip install -r "<blenderToolsDir>/requirements.txt"` |

### 선택 Koikatsu 모드 (SoftDependency)

아래 플러그인은 모두 선택 사항이며, 미설치 환경에서도 크래시하지 않고 나머지 도구가 정상 동작합니다.

| 플러그인 | GUID | 연동 기능 |
| --- | --- | --- |
| **KKAPI** | `marco.kkapi` | CharaMaker 상태/캐릭터 감지 보강, MoreAccessories 확장 슬롯 지원 |
| **KK_MaterialEditor** (v5+) | `com.deathweasel.bepinex.materialeditor` | 머티리얼 컬러·플로트·벡터·키워드·셰이더·텍스처 실시간 수정/원복 |
| **KKABMX** | `KKABMX.Core` | 얼굴·몸·사지 본 스케일/위치/회전/길이 슬라이더 배치 제어 |
| **KK_HairAccessoryCustomizer** | `com.deathweasel.bepinex.hairaccessorycustomizer` | 헤어 악세서리 색상·광택 자동 동기화 |

---

## MCP 클라이언트 연결 설정

KoikatsuMCP는 **Streamable HTTP (`POST http://127.0.0.1:8765/mcp`, JSON-RPC 2.0, MCP `2025-03-26`)** 엔드포인트를 제공합니다. (포트 변경 시 `BepInEx/config/com.koikatsu.mcp.cfg`의 `[Server] Port`와 맞춰주세요.)

### 1. Streamable HTTP 네이티브 클라이언트 (Antigravity / Cursor / Claude Code / VS Code)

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

**Claude Code (`.mcp.json`) / VS Code (`.vscode/mcp.json`에서는 최상위 키 `"servers"` 사용)**:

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

### 2. Claude Desktop (로컬 stdio 클라이언트용 `mcp-remote` 브릿지)

Claude Desktop의 `claude_desktop_config.json`은 로컬 `stdio` 방식만 직접 지원하므로, Node.js 환경에서 `mcp-remote` 브릿지를 경유해 연결합니다.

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

> **주의**: `mcp-remote` 사용 시 Node.js(LTS)가 설치되어 있어야 합니다. KoikatsuMCP는 요청-응답형 `POST /mcp`만 제공하며 `GET /mcp` SSE 스트림은 `405 Method Not Allowed`를 반환하므로, 브릿지 버전에 따라 Streamable HTTP(`http-only`) 모드가 필요할 수 있습니다.

---

## 제공 MCP 도구 (총 46개)

| 분류 | 도구 | 설명 |
| --- | --- | --- |
| 상태/카메라/턴어라운드 | `ping`, `get_status`, `enter_maker`, `get_camera`, `set_camera`, `capture_screenshot`, `capture_turnaround`, `reload_core` | 씬·캐릭터·로컬 도구 경로(`blenderToolsDir`, `detectedBlenderExe`, `modsDir`) 조회, 본(`cf_j_head`/`cf_j_spine03`/`cf_j_hips`) 기준 `face_*`/`bust_*`/`full_*` 프리셋, UI 숨김 4면 캡처 + 2x2 시트 |
| 얼굴/몸 & 스냅샷 | `get_face_params`, `get_body_params`, `set_face_params`, `set_body_params`, `save_snapshot`, `list_snapshots`, `restore_snapshot`, `delete_snapshot` | 얼굴(52)·체형(44) 슬라이더 실시간 수정/UI 동기화, ABMX·악세서리·메쉬 델타 포함 통합 스냅샷/원복 |
| Material Editor | `list_materials`, `list_shaders`, `get_material_properties`, `set_material_color`, `set_material_float`, `set_material_vector`, `set_material_keyword`, `set_material_shader`, `set_material_texture`, `reset_material_property` | `KK_MaterialEditor` v5 연동 실시간 머티리얼 조회·수정·원복 |
| 악세서리 & 헤어 악세 | `list_accessories`, `set_accessory_id`, `set_accessory_transform`, `set_accessory_color`, `set_hair_accessory_customizer` | 슬롯 장착/해제, 0.1mm/0.1° 정밀 이동(`addMove[0]`/`[1]`), 컬러 1~4, `KK_HairAccessoryCustomizer` 토글 |
| KKABMX 본 제어 | `list_abmx_bones`, `get_abmx`, `set_abmx` | 얼굴·몸·사지 본 `ScaleModifier`/`PositionModifier`/`RotationModifier`/`LengthModifier` 조회·배치 수정 |
| 메쉬 버텍스 델타 | `list_character_meshes`, `export_mesh_base`, `apply_mesh_vertex_deltas`, `save_mesh_delta_preset`, `load_mesh_delta_preset`, `reset_mesh_vertex_deltas`, `set_body_preview_mode` | `cf_O_face`/`o_body_a` 토폴로지 안전 검증 실시간 스컬프팅 프리뷰 + 목 심(`lock_seam_vertices`) 자동 보호 + 의상 가림 전환 |
| 블렌더 프리뷰 & `.zipmod` | `export_rig_reference`, `preview_custom_mesh`, `update_custom_preview`, `clear_custom_preview`, `build_zipmod` | 두상/바디 가이드 & 어태치 포인트 추출, 재시작 없는 커스텀 헤어/악세 실시간 부착·기존 헤어 숨김, Unity 5.6.2f1 `.zipmod` 자동 빌드·검증·배포 |

---

## 주요 설정 및 보안 안내 (`BepInEx/config/com.koikatsu.mcp.cfg`)

첫 실행 시 `BepInEx/config/com.koikatsu.mcp.cfg`가 자동 생성됩니다.

| 섹션 | 키 | 기본값 | 설명 |
| --- | --- | --- | --- |
| `[Server]` | `BindAddress` | `127.0.0.1` | 로컬 보안상 반드시 루프백(`127.0.0.1`) 유지를 권장합니다. |
| `[Server]` | `Port` | `8765` | HTTP MCP 서버 포트. 타 앱과 충돌 시 변경 후 재실행하세요. |
| `[Server]` | `AutoStart` | `true` | 게임 기동 시 서버 자동 시작 여부. |
| `[Security]` | `AllowedOrigins` | `""` | 추가 허용할 브라우저 `Origin` 목록(쉼표/세미콜론 구분, `*` 불가). 기본은 루프백(`http://127.0.0.1`, `http://localhost`)만 허용하며 외부 `Origin`/`Host`는 `403 Forbidden`으로 차단합니다. |
| `[Security]` | `AllowNonLoopbackBind` | `false` | `false`일 때 비-루프백 `BindAddress` 설정을 `127.0.0.1`로 강제 폴백합니다. 무인증 LAN 노출을 막기 위해 `false`를 유지하세요. |
| `[Security]` | `AdditionalAllowedRoots` | `""` | 파일 읽기 허용 루트를 추가할 때 세미콜론(`;`)으로 구분해 기입합니다. 기본 쓰기는 `UserData/mcp/` 하위로 엄격히 격리됩니다. |
| `[Security]` | `AllowExternalReadPaths` | `false` | `UserData/mcp/` 및 `AdditionalAllowedRoots` 외부 경로 읽기 허용 여부. |
| `[Runtime]` | `RunInBackground` | `true` | 게임 창이 비활성화/최소화 상태여도 MCP 요청을 처리합니다. |
| `[Runtime]` | `EnableHotReload` | `false` | **개발자 전용 Opt-in**. 일반 유저는 `false` 유지 권장(`POST /admin/reload`·`reload_core`·단축키 모두 차단). |
| `[Runtime]` | `HotReloadHotkey` | `None` | 런타임 핫리로드 단축키(`EnableHotReload=true`일 때만 동작). |
| `[Blender]` | `BlenderExePath` | `""` | Blender 실행 파일 명시 경로(비워두면 `PATH`·`Program Files`·레지스트리 자동 탐지). |
| `[Blender]` | `PythonExePath` | `""` | `.zipmod` 빌드용 Python 3 경로(비워두면 자동 탐지, Microsoft Store `WindowsApps` 스텁 자동 제외). |
| `[Logging]` | `EnableFileLog` | `false` | `UserData/mcp/logs/` 일별 추가 파일 로그 활성화(기본은 `BepInEx/LogOutput.log`만 기록). |
| `[Logging]` | `LogLevel` | `Info` | 최소 로그 레벨(`Info`, `Warning`, `Error`). |

---

## AI 스킬 설치 가이드 (일반 유저용 4종, 선택)

[Releases 페이지](https://github.com/Beer-Bear-DEV/KoikatsuMCP/releases/latest)의 별도 배포 파일 **`KoikatsuMCP-skills-v2.0.0.zip`**(또는 이 레포의 `skills/` 폴더)에는 AI 에이전트가 KoikatsuMCP 워크플로우를 정확히 따르도록 돕는 **일반 유저용 스킬 4종**이 들어 있습니다.

- `kk-sculpt-loop/SKILL.md` — 얼굴(52)·체형(44)·KKABMX 반복 조형 및 2x2 턴어라운드 검수
- `kk-lookdev-acc/SKILL.md` — 악세서리 0.1mm/0.1° 배치, `HairAccessoryCustomizer`, `MaterialEditor` v5 룩데브
- `kk-mesh-delta/SKILL.md` — `cf_O_face`/`o_body_a` 목 심 보호 실시간 버텍스 델타 스컬프팅
- `kk-blender-part/SKILL.md` — Blender 레퍼런스 로드 → 커스텀 헤어/악세 제작 → 실시간 프리뷰 → `.zipmod` 빌드

`KoikatsuMCP-skills-v2.0.0.zip`을 사용 중인 AI 에이전트의 스킬 디렉터리(예: Antigravity `~/.gemini/config/skills/` 또는 워크스페이스 `.agents/skills/`)에 바로 압축 해제해 등록하세요. (게임 폴더에는 넣을 필요가 없으며, 레포의 `dev-skills/kk-mcp-dev/`는 C# 플러그인 기여자 전용이므로 일반 유저는 설치하지 않아도 됩니다.)

---

## 트러블슈팅

- **`http://127.0.0.1:8765/health`에 접속되지 않을 때**: `BepInEx/LogOutput.log`에서 `KoikatsuMCP` 로그를 확인하세요. 8765 포트가 이미 사용 중이면 `BepInEx/config/com.koikatsu.mcp.cfg`의 `[Server] Port`를 변경하고 게임을 재시작합니다.
- **경로 거부 오류(`outside allowed roots`)가 발생할 때**: `PathGuard` 보안 샌드박스가 작동한 것입니다. 작업 파일을 `<KoikatsuDir>/UserData/mcp/` 아래(예: `UserData/mcp/work/`)에 두거나 `com.koikatsu.mcp.cfg`의 `[Security] AdditionalAllowedRoots`에 폴더를 추가하세요.
- **`build_zipmod`에서 Python 또는 `UnityPy`/`Pillow` 오류가 날 때**: Python 3.9+를 공식 설치한 뒤 `get_status`가 알려주는 `blenderTools.requirementsTxt` 경로로 `pip install -r "<path>/requirements.txt"`를 실행하세요. Windows Microsoft Store 가짜 스텁(`WindowsApps\python.exe`)은 자동으로 무시됩니다.

---

## 개발자 빌드 및 릴리즈 패키징 (Contributors)

### 1. 로컬 빌드 환경 구성

1. .NET SDK(MSBuild)를 설치합니다. (`Directory.Build.props`가 Koikatsu `Managed` DLL만 참조하는 순수 `net35` + `NoStdLib` 빌드를 강제합니다.)
2. `Directory.Build.props.user.example`을 `Directory.Build.props.user`(gitignored)로 복사하고 `<KoikatsuDir>`에 본인 Koikatsu 설치 경로를 입력합니다. (또는 환경변수 `KOIKATSU_DIR` 설정)

### 2. 빌드·개발·패키징 명령

```powershell
# 1. 전체 빌드 및 <KoikatsuDir>\BepInEx\plugins\KoikatsuMCP\ 배포
powershell -ExecutionPolicy Bypass -File scripts\build.ps1

# 2. Core 무중단 핫리로드 (com.koikatsu.mcp.cfg에서 EnableHotReload = true 설정 필요)
powershell -ExecutionPolicy Bypass -File scripts\hot_reload.ps1

# 3. 콜드 재시작 + 16종 E2E 스모크 테스트 + LogOutput.log 감사
powershell -ExecutionPolicy Bypass -File scripts\dev_test.ps1

# 4. 일반 유저용 Release ZIP 2종 생성 및 자동 검증
#    - dist/KoikatsuMCP-v2.0.0.zip        (게임 루트 설치용, BepInEx/ 전용)
#    - dist/KoikatsuMCP-skills-v2.0.0.zip (AI 클라이언트 스킬 등록용 4종)
powershell -ExecutionPolicy Bypass -File scripts\pack_release.ps1
```

---

## 라이선스

본 프로젝트는 [MIT License](LICENSE)를 따릅니다. (별도 설치하는 Koikatsu 게임 본편 및 타사 BepInEx 모드의 저작권은 각 원저작자에게 있습니다.)