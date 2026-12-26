---
name: kk-mcp-dev
description: "KoikatsuMCP v2 BepInEx 5 / Unity 5.6.2f1 (.NET 3.5) 플러그인의 개발, 무중단 Core 핫리로드, 전체 빌드, Release ZIP 패키징 및 16종 E2E 스모크 테스트·로그 감사 워크플로우. 사용자가 KoikatsuMCP 플러그인 코드 수정, 새 MCP 도구 추가, 빌드/핫리로드 실행, smoke_test.py 검증, pack_release.ps1 패키징 또는 LogOutput.log 디버깅을 요청할 때 사용하세요."
---
# kk-mcp-dev

`<repo_root>`의 아키텍처 제약(Unity 5.6.2f1 / Mono `.NET 3.5` / BepInEx 5)을 지키면서 안전하게 기능을 개발·핫리로드·E2E 검증·릴리즈 패키징합니다. (기여자·개발자 전용 스킬이며 일반 유저 Release ZIP에는 포함되지 않습니다.)

## When to Use

- KoikatsuMCP에 새 MCP 도구를 추가하거나 기존 핸들러 버그를 수정할 때
- `KoikatsuMCP.Core`, `KoikatsuMCP.Loader`, `KoikatsuMCP.Contracts` 또는 `blender_tools/` 코드를 변경할 때
- 빌드, 무중단 핫리로드, 16종 E2E 스모크 테스트, `LogOutput.log` 오류 감사, Release ZIP 패키징을 실행하거나 안내할 때

## Steps

1. **로컬 빌드 경로 및 아키텍처 제약 확인**:
   - 최초 빌드 전 `Directory.Build.props.user.example`을 `Directory.Build.props.user`(gitignored)로 복사해 `<KoikatsuDir>`를 지정하거나 `KOIKATSU_DIR` 환경변수를 설정합니다.
   - 대상 런타임은 순수 Unity 5.6.2f1 / Mono `.NET 3.5`(`Directory.Build.props`의 `NoStdLib` + Managed DLL 직접 참조)입니다. `.NET 4.x+` 전용 API(`Task`, `ValueTuple`, `Span`, `string.IsNullOrWhiteSpace`, 최신 `HttpClient` 등)를 쓰지 마세요.
   - Streamable HTTP MCP 엔드포인트(`http://127.0.0.1:<Port>/mcp`, 기본 포트 `8765`)와 기존 v1/v2 46개 도구의 하위 호환을 유지합니다.
   - 모든 UnityEngine 및 Koikatsu API 호출은 `MainThreadDispatcher`(`Update()` 큐)를 경유해 메인 스레드에서 실행하고, 파일 읽기/쓰기는 반드시 `PathGuard`를 통과시킵니다.
   - `KKAPI`, `KK_MaterialEditor`, `KKABMX`, `KK_HairAccessoryCustomizer` 연동 코드는 `SoftDependency`와 격리 어댑터로 유지해 미설치 환경에서도 크래시하지 않게 합니다.

2. **변경 레이어 결정**:
   - MCP 툴 핸들러, 카메라, 스냅샷, ABMX, 악세서리, 메쉬 델타, 프리뷰, `.zipmod` 서비스 등 비즈니스 로직은 `src\KoikatsuMCP.Core\`에 구현합니다.
   - `src\KoikatsuMCP.Contracts\`나 `src\KoikatsuMCP.Loader\`는 HTTP 호스트, 보안 가드, 디스패처, 공유 계약 변경이 꼭 필요할 때만 수정합니다(변경 시 게임 재기동 필수).

3. **변경 범위에 맞는 빌드 및 반영**:
   - 일반 배포 표준 구조(`BepInEx\plugins\KoikatsuMCP\`에 3개 DLL + `blender_tools\`) 전체 빌드 및 배포:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\build.ps1
   ```

   - `KoikatsuMCP.Core`만 수정한 경우(사전에 `BepInEx\config\com.koikatsu.mcp.cfg`에서 `[Runtime] EnableHotReload = true` 설정 필요):

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\hot_reload.ps1
   ```

4. **E2E 회귀 검증 및 로그 감사**: 기능 추가나 릴리즈 전에는 콜드 재시작, `/health` 대기, 16종 v1+v2 E2E 테스트(`scripts\smoke_test.py`), `LogOutput.log` 예외 감사를 실행합니다.

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\dev_test.ps1
   ```

5. **Release ZIP 패키징 및 검증**: 일반 유저 배포판 생성 시 `pack_release.ps1`로 게임 설치용 `dist\KoikatsuMCP-v<Version>.zip`(`BepInEx/` 전용 7개 항목)과 AI 스킬용 `dist\KoikatsuMCP-skills-v<Version>.zip`(4개 항목) 2종을 빌드하고 필수 항목·금지 항목 0건 자동 검증 통과를 확인합니다.

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\pack_release.ps1
   ```

## Gotchas

- **워커 스레드 Unity 호출 금지**: `TcpHttpServer` 요청 스레드에서 `ChaControl`, `GameObject`, `SkinnedMeshRenderer` 등에 직접 접근하면 Unity가 예외를 던지거나 불안정해집니다. 항상 `MainThreadDispatcher`로 마샬링하세요.
- **설치 DLL 기준 리플렉션 검증**: 선택 플러그인이나 Koikatsu 내부 API를 바인딩할 때는 추측으로 메서드명을 쓰지 말고 실제 설치된 `Managed` 및 `BepInEx\plugins` DLL 메타데이터 기준으로 확인하세요.
- **보안·기본 설정 보존**: `BepInEx\config\com.koikatsu.mcp.cfg`의 기본값(`BindAddress=127.0.0.1`, `EnableHotReload=false`, `AllowNonLoopbackBind=false`, `AllowExternalReadPaths=false`)과 `<your-mcp-client-config>` 연결 호환성을 깨뜨리지 마세요.
- **PII/로컬 경로 커밋 금지**: `Directory.Build.props.user`나 개인 PC 절대경로·사용자명이 소스/스크립트/문서에 들어가지 않도록 커밋 전 확인하세요.
