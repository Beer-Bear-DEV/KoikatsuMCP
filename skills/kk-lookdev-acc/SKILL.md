---
name: kk-lookdev-acc
description: "KoikatsuMCP v2로 악세서리 슬롯 장착, 0.1mm/0.1도 정밀 배치, HairAccessoryCustomizer 헤어 컬러 동기화, MaterialEditor v5 셰이더·텍스처·광택 룩데브를 수행하는 워크플로우. 사용자가 코이카츠 악세서리 위치/회전/스케일 미세 조정, 리본·헤어악세 색 맞추기, 머티리얼 셰이더/컬러/텍스처/광택 보정을 요청할 때 사용하세요."
---
# kk-lookdev-acc

악세서리 슬롯 장착·정밀 트랜스폼 보정과 `HairAccessoryCustomizer`, `MaterialEditor` v5를 결합해 코이카츠 캐릭터의 최종 디테일과 질감을 통일감 있게 마감합니다.

## When to Use

- 사용자가 악세서리 슬롯에 바닐라 또는 Sideloader 파츠를 장착/교체하거나 0.1mm·0.1도 단위로 위치를 보정하려 할 때
- 헤어 악세서리의 색상과 광택을 캐릭터 헤어와 자연스럽게 동기화(`HairAccessoryCustomizer`)할 때
- `MaterialEditor`로 피부, 눈, 머리카락, 의상, 악세서리의 컬러·텍스처·림라이트·광택·셰이더를 조정할 때

## Steps

1. **사전 스냅샷 백업**: 여러 슬롯이나 머티리얼을 건드리기 전에 `save_snapshot`을 호출해 기준 상태를 보관합니다.

2. **현재 슬롯 및 머티리얼 조회**: 수정 전 `list_accessories`로 모든 슬롯의 인덱스, 파츠 ID, 부모 본, `addMove[0|1]` 값을 확인합니다. 머티리얼 작업이라면 `list_materials`와 `get_material_properties`로 정확한 머티리얼명과 프로퍼티 키를 먼저 조회합니다.

3. **악세서리 장착 및 정밀 배치**:
   - 파츠 변경이 필요하면 `set_accessory_id`로 슬롯, 타입, 파츠 ID, 부모 본을 설정합니다.
   - 위치·회전·스케일 보정은 `set_accessory_transform`을 사용합니다. 이미 배치된 파츠를 살짝 밀 때는 기존 좌표 유실을 막기 위해 `relative=true`로 소폭 조정합니다.

4. **컬러 및 헤어 악세서리 동기화**: `set_accessory_color`로 컬러 1~4(RGBA)를 맞춥니다. 헤어 악세서리라면 `set_hair_accessory_customizer`로 `match_hair_color`, `use_hair_gloss` 등 헤어 동기화 옵션을 적용합니다.

5. **Material Editor 룩데브 조정**: `set_material_color`, `set_material_float`, `set_material_vector`, `set_material_keyword`, `set_material_texture`로 질감과 색감을 보정합니다.
   - 셰이더 교체가 필요하면 먼저 `list_shaders`로 설치된 셰이더 이름을 확인한 뒤 `set_material_shader`를 호출하고, 변경 직후 `get_material_properties`를 다시 조회해 갱신된 프로퍼티 목록을 기준으로 수정합니다.

6. **4면 검수 및 선택적 원복**: `capture_turnaround`로 정면·3/4·측면·후면을 촬영해 악세서리 관통, 공중 부양, 과도한 하이라이트나 색 튐을 확인합니다. 특정 머티리얼 속성만 되돌릴 때는 `reset_material_property`를 사용합니다.

## Gotchas

- **소프트 의존성 가드**: `KK_MaterialEditor`와 `KK_HairAccessoryCustomizer`는 선택 플러그인이므로 미설치 응답이 돌아오면 오류로 중단하지 말고 사용 가능한 기본 컬러/트랜스폼 도구로 대체 안내하세요.
- **텍스처 파일 경로 샌드박스**: `set_material_texture(filePath=...)`는 기본 보안 정책상 `UserData/mcp/` 하위(또는 `BepInEx/config/com.koikatsu.mcp.cfg`의 `[Security] AdditionalAllowedRoots`에 등록된 폴더)의 `.png`/`.jpg`/`.jpeg` 파일만 읽습니다. 외부 텍스처를 적용할 때는 `UserData/mcp/preview/`로 복사하거나 `base64Data`를 사용하세요.
- **절대 좌표 덮어쓰기 실수**: 미세 이동 시 `relative=false`로 일부 축만 넘기거나 0으로 초기화하면 기존 세팅이 날아갈 수 있으니, 현재 `addMove` 값을 먼저 읽거나 `relative=true`를 사용하세요.
- **조명 각도 착시**: 광택(`Gloss`/`Specular`)과 림라이트는 정면에서 적당해 보여도 측면·후면에서 과하게 탈 수 있으므로 반드시 4면 턴어라운드로 확인하세요.
