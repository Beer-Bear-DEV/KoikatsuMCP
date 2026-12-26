---
name: kk-blender-part
description: "KoikatsuMCP v2와 Blender 파이프라인으로 코이카츠용 커스텀 헤어 모드 및 악세서리를 제작하고, 게임 재시작 없는 실시간 프리뷰와 4면 검수를 거쳐 정식 Sideloader .zipmod로 패키징하는 워크플로우. 사용자가 블렌더로 코이카츠 헤어/리본/악세서리 제작, 커스텀 메쉬 즉시 부착 프리뷰, .zipmod 빌드 및 mods 배포를 요청할 때 사용하세요."
---
# kk-blender-part

코이카츠 캐릭터 기준 레퍼런스를 추출해 Blender에서 헤어·악세서리를 제작하고, 게임 재시작 없는 실시간 프리뷰로 다각도 검수한 뒤 정식 Sideloader `.zipmod`까지 패키징합니다.

## When to Use

- 사용자가 Blender로 코이카츠용 새 헤어(앞머리/뒷머리/옆머리/아호게)나 리본·장신구 등 악세서리를 제작하려 할 때
- 제작한 커스텀 메쉬와 텍스처를 게임 재시작 없이 CharaMaker 캐릭터에 바로 씌워 확인하고 싶을 때
- 검수가 끝난 커스텀 파츠를 `manifest.xml`과 CSV, Unity 5.6.2f1 `.unity3d`가 포함된 `.zipmod`로 빌드·배포할 때

## Steps

1. **환경 경로 조회 및 캐릭터 레퍼런스 추출**:
   - 먼저 `get_status`를 호출해 CharaMaker 상태와 함께 서버가 반환하는 실제 경로(`blenderToolsDir`, `blenderTools`, `detectedBlenderExe`, `userDataMcpDir`, `modsDir`, `pythonZipmodReady`)를 확인합니다.
   - `export_rig_reference`를 실행해 두상/바디 기준 메쉬와 핵심 본·어태치 포인트(`cf_j_head`, `cf_j_neck`, `a_n_headtop`, `a_n_hair_twin_L/R` 등)를 `<userDataMcpDir>/rig_reference/` 아래로 내보냅니다.

2. **Blender 기준 가이드 로드**: `get_status`에서 얻은 `<detectedBlenderExe>`와 `<blenderToolsDir>/import_kk_reference.py`를 사용해 추출된 두상·상반신 가이드와 어태치 포인트 Empty를 Blender 씬에 코이카츠 규격 축과 스케일로 불러옵니다. (외부 `pip` 패키지 없이 Blender 내장 Python만으로 동작합니다.)

3. **모델링 및 파트 익스포트**: 가이드에 맞춰 메쉬 제작·UV·텍스처·웨이트 작업을 마친 뒤 `<blenderToolsDir>/export_kk_part.py`를 실행합니다.
   - 출력 폴더(`--out-dir`)는 기본 `PathGuard` 보안 정책에서 별도 설정 없이 바로 읽을 수 있도록 **`<userDataMcpDir>/work/<part_name>`**으로 지정합니다.
   - 런타임 프리뷰용 경량 파일(`<part_name>_preview.json`/`.obj` + `.png`)과 정식 빌드용 `.fbx`가 함께 출력됩니다.

4. **게임 재시작 없는 실시간 프리뷰 부착**: `preview_custom_mesh`로 `<userDataMcpDir>/work/<part_name>/<part_name>_preview.json`과 텍스처를 지정 본에 즉시 부착합니다.
   - 교체용 헤어를 테스트할 때는 `hide_hair_parts`로 겹치는 기존 헤어 파트(`front`, `back`, `side`, `ext`)를 임시 숨김 처리해 순수 실루엣만 확인합니다.

5. **4면 턴어라운드 검수 및 반복 보정**: `capture_turnaround(mode="face"|"bust", make_grid=true)`로 정면·3/4·측면·후면을 촬영해 두피 관통, 붕 뜸, 좌우 비대칭, 셰이더 톤을 점검합니다.
   - 미세 위치·회전·스케일·컬러·텍스처 보정은 `update_custom_preview`로 즉시 반영합니다.
   - 형태 자체를 고쳐야 하면 Blender에서 수정 후 3~5단계를 반복합니다.

6. **프리뷰 정리**: 시각 검수를 통과하면 `clear_custom_preview`를 호출해 임시 프리뷰를 제거하고 숨겨두었던 기존 헤어 파트를 정상 복구합니다.

7. **정식 Sideloader `.zipmod` 빌드 및 검증**:
   - `get_status`의 `pythonZipmodReady`가 `false`라면 사용자에게 `pip install -r "<blenderToolsDir>/requirements.txt"` 설치를 안내합니다.
   - `build_zipmod`로 대상 파트 타입, ID, 표시명, GUID를 지정하고 `output_zipmod_path`는 `<userDataMcpDir>/zipmod_out/<part_name>.zipmod`(또는 상대경로 `<part_name>.zipmod`)로 지정해 `.zipmod`를 생성하고 `manifest.xml`·CSV·`.unity3d` 무결성 검증 통과를 확인합니다.

8. **배포 후 재시작 안내**: `deploy_to_mods=true`로 `mods/` 최상위 폴더에 배포한 경우, 신규 `.zipmod`는 Sideloader 초기화 시점에 읽히므로 정식 장착 확인을 위해 게임 재시작이 필요함을 사용자에게 명확히 알립니다.

## Gotchas

- **하드코딩 경로 금지**: `blender_tools/*.py` 경로를 추측하지 말고 항상 `get_status` 응답의 `blenderToolsDir` / `blenderTools` 절대경로를 사용하세요.
- **경로 샌드박스(PathGuard)**: 기본 보안 설정(`AllowExternalReadPaths=false`)에서는 읽기/쓰기가 `<userDataMcpDir>` 하위만 허용됩니다. Blender 출력 폴더를 `<userDataMcpDir>/work/<part_name>`으로 두면 추가 설정 없이 매끄럽게 동작하며, 외부 폴더를 써야 한다면 `BepInEx/config/com.koikatsu.mcp.cfg`의 `[Security] AdditionalAllowedRoots`에 등록하도록 안내하세요.
- **레퍼런스 생략 금지**: `export_rig_reference`와 `import_kk_reference.py`를 건너뛰고 임의 좌표로 모델링하면 Unity Y-up과 Blender Z-up 차이 때문에 파츠가 뒤집히거나 두상에서 크게 벗어납니다.
- **프리뷰 잔류 주의**: `clear_custom_preview`를 호출하지 않고 작업을 마치면 기존 헤어 파트가 숨겨진 채 남거나 임시 메쉬가 겹쳐 보일 수 있습니다.
- **무결성 검증 필수**: `.zipmod` 생성 결과에서 CSV 컬럼 수, ID 중복, `.unity3d` 오류가 보고되면 `mods` 폴더로 배포하지 말고 원인을 먼저 해결하세요.
