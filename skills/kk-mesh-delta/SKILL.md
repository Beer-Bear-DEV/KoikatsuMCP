---
name: kk-mesh-delta
description: "KoikatsuMCP v2를 이용해 코이카츠 캐릭터의 얼굴(cf_O_face)과 바디(o_body_a) 메쉬를 블렌더로 스컬프팅하고, 토폴로지 검증 및 목 심(Neck Seam) 보호 상태로 실시간 버텍스 델타를 적용·저장·원복하는 워크플로우. 사용자가 슬라이더로 안 잡히는 턱선·광대·쇄골·바디 라인 버텍스 스컬프팅, 메쉬 델타 프리뷰 또는 프리셋 저장을 요청할 때 사용하세요."
---
# kk-mesh-delta

슬라이더와 ABMX만으로 표현하기 어려운 얼굴(`cf_O_face`)과 바디(`o_body_a`)의 세밀한 곡선을 Blender 버텍스 델타로 스컬프팅하고, 게임 재시작 없이 안전하게 프리뷰·프리셋화합니다.

## When to Use

- 얼굴 턱선, 볼살, 눈매 주변 등 바닐라/ABMX 슬라이더 한계를 넘는 정밀 스컬프팅이 필요할 때
- 쇄골, 어깨 라인, 허리·골반 곡선 등 바디 메쉬(`o_body_a`)의 세부 굴곡을 다듬을 때
- 블렌더에서 만든 버텍스 델타를 실시간 프리뷰하거나 캐릭터별 프리셋으로 저장·재적용·원복할 때

## Steps

1. **사전 스냅샷 저장**: `save_snapshot`을 먼저 호출해 원본 캐릭터 상태를 백업합니다.

2. **대상 메쉬 및 버텍스 수 확인**: `list_character_meshes`를 호출해 실제 활성 `SkinnedMeshRenderer` 이름(`cf_O_face`, `o_body_a` 등)과 `vertexCount`, BlendShape 구성을 확인합니다.

3. **바디 검수 시 의상 가림 해제**: `o_body_a` 등 체형 메쉬를 다룰 때는 `set_body_preview_mode`로 의상 표시 상태를 전환(`underwear` 또는 `nude`)해 가려진 굴곡과 경계를 정확히 확인합니다.

4. **토폴로지 기준 메쉬 덤프**: `export_mesh_base`를 `include_seam_mask=true` 옵션으로 실행합니다. `UserData/mcp/mesh_deltas/` 아래에 기준 JSON(`<mesh>_base.json`, `vertices`·`neckSeamVertices` 포함)과 Blender 스컬프팅용 동반 `.obj` 파일이 함께 생성됩니다.

5. **토폴로지 보존 스컬프팅 및 델타 JSON 작성**: Blender에서 내보낸 `.obj`의 버텍스 순서를 유지한 채 위치만 이동해 스컬프팅합니다. 변형된 정점 좌표에서 기준 JSON의 원본 `vertices`를 뺀 차분(`sculpted - base`, Unity 로컬 좌표계)을 희소 맵(`{"<index>": [dx, dy, dz]}`) 또는 밀집 배열(`[[dx, dy, dz], ...]`) JSON으로 `UserData/mcp/mesh_deltas/` 아래에 저장하거나 `deltas` 인자로 직접 전달합니다. (버텍스 수나 인덱스 순서가 바뀌면 적용 단계에서 안전하게 거부됩니다.)

6. **목 심 보호 상태로 실시간 적용**: `apply_mesh_vertex_deltas`를 `lock_seam_vertices=true`로 호출해 게임 재시작 없이 결과를 반영합니다. 목 경계 버텍스 델타를 0으로 고정해 머리와 몸 사이가 갈라지는 현상을 예방합니다.

7. **다각도 검수 및 프리셋 확정**: `capture_turnaround`로 얼굴 또는 상반신/전신 4면을 확인합니다.
   - 음영 깨짐이나 원치 않는 변형이 보이면 `reset_mesh_vertex_deltas`로 즉시 원본 복구 후 델타 강도를 조절합니다.
   - 결과가 만족스러우면 `save_mesh_delta_preset`으로 저장해 추후 `load_mesh_delta_preset`으로 재사용할 수 있게 합니다.

8. **의상 상태 원복**: 바디 작업을 위해 `set_body_preview_mode`를 변경했다면 작업 종료 시 원래 의상 상태로 되돌립니다.

## Gotchas

- **토폴로지 변형 금지**: Blender에서 Remesh, Subdivision 적용, Decimate, 버텍스 추가·삭제·병합을 수행하면 `vertexCount`와 인덱스가 달라져 메쉬 폭발 방지를 위해 적용이 거부됩니다.
- **목 심 갈라짐 주의**: `cf_O_face`나 `o_body_a` 수정 시 `lock_seam_vertices=true`를 유지하세요. 끄면 머리와 목 연결부에 눈에 띄는 틈이 생깁니다.
- **BlendShape 간섭 점검**: 얼굴 메쉬에 과도한 델타를 넣으면 표정 BlendShape 동작 시 눈꺼풀이나 입술이 관통할 수 있으므로 미세 폭으로 단계적 적용하세요.
