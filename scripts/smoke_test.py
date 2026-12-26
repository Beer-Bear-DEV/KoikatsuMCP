import argparse
import base64
import concurrent.futures
import http.client
import json
import math
import os
import struct
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile
import zlib


class McpClient:
    def __init__(self, base_url):
        self.base_url = base_url.rstrip("/")
        self.mcp_url = self.base_url + "/mcp"
        self.req_id = 0
        self.session_id = None

    def http_json(self, method, path, body=None, timeout=60):
        url = self.base_url + path
        data = json.dumps(body).encode("utf-8") if body is not None else None
        headers = {"Accept": "application/json"}
        if data is not None:
            headers["Content-Type"] = "application/json; charset=utf-8"
        if self.session_id:
            headers["Mcp-Session-Id"] = self.session_id
        req = urllib.request.Request(url, data=data, headers=headers, method=method)
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            sid = resp.headers.get("Mcp-Session-Id")
            if sid:
                self.session_id = sid
            raw = resp.read().decode("utf-8")
            return resp.status, (json.loads(raw) if raw.strip() else None)

    def rpc(self, method, params=None, timeout=60):
        self.req_id += 1
        payload = {"jsonrpc": "2.0", "id": self.req_id, "method": method}
        if params is not None:
            payload["params"] = params
        status, data = self.http_json("POST", "/mcp", payload, timeout=timeout)
        assert status == 200, f"Expected HTTP 200 for {method}, got {status}"
        assert "error" not in data, f"JSON-RPC error on {method}: {data.get('error')}"
        return data["result"]

    def call_tool(self, name, arguments=None, expect_image=False, allow_error=False, timeout=60):
        res = self.rpc("tools/call", {"name": name, "arguments": arguments or {}}, timeout=timeout)
        if not allow_error:
            assert not res.get("isError", False), f"Tool '{name}' returned error: {res}"
        content = res.get("content", [])
        assert len(content) >= 1, f"Tool '{name}' returned empty content"
        parsed = json.loads(content[0]["text"])
        if allow_error:
            return res, parsed
        if expect_image:
            img_blocks = [c for c in content if c.get("type") == "image"]
            assert len(img_blocks) == 1, f"Tool '{name}' missing image block"
            return parsed, img_blocks[0]["data"]
        return parsed


def make_tiny_png(path, r=255, g=64, b=160, a=255, size=16):
    def chunk(tag, data):
        return struct.pack("!I", len(data)) + tag + data + struct.pack("!I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    raw = b"".join(b"\x00" + bytes([r, g, b, a]) * size for _ in range(size))
    ihdr = struct.pack("!IIBBBBB", size, size, 8, 6, 0, 0, 0)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)


def make_test_crown_mesh_json(path):
    """Generates a double-sided 3D golden crown ring in Unity meters anchored at a_n_headtop."""
    verts, norms, uvs, tris = [], [], [], []
    segs = 20
    r_bot, r_top = 0.055, 0.068
    y_bot, y_top = -0.005, 0.042
    for i in range(segs):
        ang = 2.0 * math.pi * i / segs
        ca, sa = math.cos(ang), math.sin(ang)
        u = i / float(segs)
        verts.append([r_bot * ca, y_bot, r_bot * sa])
        norms.append([ca, 0.0, sa])
        uvs.append([u, 0.0])
        peak = 0.014 if (i % 2 == 0) else 0.0
        verts.append([r_top * ca, y_top + peak, r_top * sa])
        norms.append([ca, 0.3, sa])
        uvs.append([u, 1.0])
    for i in range(segs):
        ni = (i + 1) % segs
        a, b = i * 2, i * 2 + 1
        c, d = ni * 2, ni * 2 + 1
        # Both windings so crown is clearly visible from outside & inside at every angle
        tris.extend([a, b, d, a, d, c, a, d, b, a, c, d])
    with open(path, "w", encoding="utf-8") as f:
        json.dump({
            "name": "mcp_test_crown",
            "vertexCount": len(verts),
            "vertices": verts,
            "normals": norms,
            "uv": uvs,
            "triangles": tris,
        }, f)


def wait_for_maker(client, timeout_sec=90):
    deadline = time.time() + timeout_sec
    triggered = False
    while time.time() < deadline:
        st = client.call_tool("get_status")
        if st.get("insideAndLoaded") and st.get("hasActiveCharacter"):
            return st
        if st.get("inTitleScene") and not triggered and not st.get("isNowLoading"):
            print("  [nav] In TitleScene -> triggering enter_maker(sex='female')...")
            client.call_tool("enter_maker", {"sex": "female"})
            triggered = True
        time.sleep(2.0)
    raise RuntimeError("Timed out waiting for Koikatsu CharaMaker to finish loading")


def run_tests(base_url, proof_dir, expect_hot_reload=False):
    client = McpClient(base_url)

    print("[1/20] Testing /health & MCP initialize / tools/list / ping...")
    code, health = client.http_json("GET", "/health")
    assert code == 200 and health["ok"], f"/health failed: {health}"

    if not proof_dir:
        mcp_dir = health.get("userDataMcpDir")
        assert mcp_dir, "Server /health did not return userDataMcpDir; pass --proof-dir explicitly."
        proof_dir = os.path.join(mcp_dir, "preview", "smoke_v2_proof")
    os.makedirs(proof_dir, exist_ok=True)

    init_res = client.rpc("initialize", {
        "protocolVersion": "2025-03-26",
        "clientInfo": {"name": "koikatsu-mcp-v2-smoke", "version": "2.0.0"},
        "capabilities": {},
    })
    assert init_res["serverInfo"]["name"] == "KoikatsuMCP"
    status, _ = client.http_json("POST", "/mcp", {"jsonrpc": "2.0", "method": "notifications/initialized"})
    assert status == 202

    tools_res = client.rpc("tools/list")
    tool_names = {t["name"] for t in tools_res["tools"]}
    required = {
        # v1
        "ping", "get_status", "capture_screenshot", "set_camera",
        "get_face_params", "get_body_params", "set_face_params", "set_body_params",
        "save_snapshot", "list_snapshots", "restore_snapshot", "delete_snapshot",
        "list_materials", "list_shaders", "get_material_properties",
        "set_material_color", "set_material_float", "set_material_shader",
        "set_material_texture", "reset_material_property", "reload_core",
        # v2
        "get_camera", "capture_turnaround",
        "list_accessories", "set_accessory_id", "set_accessory_transform",
        "set_accessory_color", "set_hair_accessory_customizer",
        "list_abmx_bones", "get_abmx", "set_abmx",
        "list_character_meshes", "export_mesh_base", "apply_mesh_vertex_deltas",
        "save_mesh_delta_preset", "load_mesh_delta_preset", "reset_mesh_vertex_deltas",
        "set_body_preview_mode",
        "export_rig_reference", "preview_custom_mesh", "update_custom_preview",
        "clear_custom_preview", "build_zipmod",
        # v2.1 expression, catalog, hair & face parts
        "get_expression", "set_expression",
        "list_part_catalog",
        "get_hair_parts", "set_hair_parts",
        "get_face_parts", "set_face_parts",
        # v2.2 custom head zipmod pipeline
        "build_head_zipmod",
    }
    missing = required - tool_names
    assert not missing, f"Missing required MCP tools: {missing}"
    assert client.call_tool("ping")["pong"] is True
    print(f"  PASS ({len(tool_names)} MCP tools registered)")

    print("[2/20] Waiting for CharaMaker active character...")
    st = wait_for_maker(client)
    print(f"  PASS (scene={st['activeScene']}, char='{st['characterName']}', ME={st['materialEditorAvailable']}, ABMX={st['abmxAvailable']}, HairAcc={st['hairAccessoryCustomizerAvailable']})")
    assert st["faceParamCount"] == 52 and st["bodyParamCount"] == 44
    assert st["materialEditorAvailable"] and st["abmxAvailable"] and st["hairAccessoryCustomizerAvailable"]
    for env_key in ("pluginDir", "gameRootDir", "modsDir", "userDataMcpDir", "blenderToolsDir", "blenderTools", "detectedBlenderExe", "detectedPythonExe", "pythonZipmodReady"):
        assert env_key in st, f"get_status missing Wave 2 environment key: {env_key}"

    print("[3/20] v1: Testing save_snapshot (v3 schema) & list_snapshots...")
    snap_name = "smoke_v2_baseline"
    snap = client.call_tool("save_snapshot", {"name": snap_name, "saveToDisk": True})
    assert snap["ok"] and snap["faceCount"] == 52 and snap["bodyCount"] == 44
    assert snap.get("hasExpression") is True and snap.get("hasHairParts") is True and snap.get("hasFaceParts") is True
    assert os.path.isfile(snap["filePath"])
    with open(snap["filePath"], "r", encoding="utf-8") as sf:
        snap_disk = json.load(sf)
    assert snap_disk.get("schemaVersion") == 3
    assert "expression" in snap_disk and "hairParts" in snap_disk and "faceParts" in snap_disk
    assert any(s["name"] == snap_name for s in client.call_tool("list_snapshots")["snapshots"])
    print(f"  PASS (saved {snap['filePath']})")

    print("[4/20] v1: Testing get_face_params & set_face_params...")
    face_before = client.call_tool("get_face_params")
    orig_34 = next(p["value"] for p in face_before["params"] if p["index"] == 34)
    test_34 = round(0.87 if abs(orig_34 - 0.87) > 0.05 else 0.33, 3)
    res_f = client.call_tool("set_face_params", {"values": {"eye_height": test_34, "口形状口角": 0.92}})
    assert res_f["ok"] and res_f["updatedCount"] == 2
    cur_34 = next(p["value"] for p in client.call_tool("get_face_params", {"filter": "eye_height"})["params"] if p["index"] == 34)
    assert abs(cur_34 - test_34) < 1e-3
    print(f"  PASS (face[34]: {orig_34} -> {cur_34})")

    print("[5/20] v1: Testing get_body_params & set_body_params...")
    body_before = client.call_tool("get_body_params")
    orig_0 = next(p["value"] for p in body_before["params"] if p["index"] == 0)
    test_0 = round(0.77 if abs(orig_0 - 0.77) > 0.05 else 0.42, 3)
    assert client.call_tool("set_body_params", {"name": "height", "value": test_0})["updatedCount"] == 1
    cur_0 = next(p["value"] for p in client.call_tool("get_body_params", {"filter": "0"})["params"] if p["index"] == 0)
    assert abs(cur_0 - test_0) < 1e-3
    print(f"  PASS (body[0]: {orig_0} -> {cur_0})")

    print("[6/20] v1: Testing restore_snapshot rollback...")
    assert client.call_tool("restore_snapshot", {"name": snap_name})["ok"]
    r34 = next(p["value"] for p in client.call_tool("get_face_params")["params"] if p["index"] == 34)
    r0 = next(p["value"] for p in client.call_tool("get_body_params")["params"] if p["index"] == 0)
    assert abs(r34 - orig_34) < 1e-3 and abs(r0 - orig_0) < 1e-3
    print(f"  PASS (face[34]={r34}, body[0]={r0} restored)")

    print("[7/20] v1: Testing Material Editor (list, get_properties, set color/float/tex/shader + reset)...")
    mats = client.call_tool("list_materials")
    assert mats["materialCount"] > 0 and client.call_tool("list_shaders")["count"] > 0
    target_mat, target_props = None, None
    for m in [x for x in mats["materials"] if x["objectType"] in ("Hair", "Character", "Clothing")][:15]:
        p = client.call_tool("get_material_properties", {
            "objectType": m["objectType"], "slot": m["slot"],
            "materialName": m["materialName"], "rendererName": m["rendererName"],
        })
        if p.get("colors") and p.get("floats") and p.get("textures"):
            target_mat, target_props = m, p
            break
    assert target_mat is not None
    c_prop, f_prop, t_prop = target_props["colors"][0]["name"], target_props["floats"][0]["name"], target_props["textures"][0]["name"]
    bt = {"objectType": target_mat["objectType"], "slot": target_mat["slot"], "materialName": target_mat["materialName"], "rendererName": target_mat["rendererName"]}
    assert client.call_tool("set_material_color", {**bt, "propertyName": "_" + c_prop, "color": "#44AAFF"})["ok"]
    assert client.call_tool("set_material_float", {**bt, "propertyName": f_prop, "value": 0.42})["ok"]
    tmp_png = os.path.join(proof_dir, "kk_v2_me_tex.png")
    make_tiny_png(tmp_png, size=8)
    try:
        t_res = client.call_tool("set_material_texture", {**bt, "propertyName": t_prop, "filePath": tmp_png})
        assert t_res["ok"] and t_res["width"] == 8
    finally:
        if os.path.exists(tmp_png):
            os.remove(tmp_png)
    assert client.call_tool("set_material_shader", {**bt, "shaderName": target_mat["shaderName"], "renderQueue": 2005})["renderQueue"] == 2005
    for pt, pn in [("color", c_prop), ("float", f_prop), ("texture", t_prop), ("renderQueue", ""), ("shader", "")]:
        assert client.call_tool("reset_material_property", {**bt, "propertyType": pt, "propertyName": pn})["ok"]
    print(f"  PASS ({target_mat['objectType']}[{target_mat['slot']}]:{target_mat['materialName']})")

    print("[8/20] v1+v2: Testing get_camera, set_camera presets, & capture_screenshot...")
    cam = client.call_tool("set_camera", {"preset": "face_34_left"})
    assert cam["ok"] and abs(cam["yaw"] - 145.0) < 1.0
    cam_read = client.call_tool("get_camera")
    assert cam_read["ok"] and abs(cam_read["yaw"] - 145.0) < 1.0
    shot_meta, b64_png = client.call_tool("capture_screenshot", {"width": 256, "height": 256, "returnBase64": True}, expect_image=True)
    assert shot_meta["ok"] and base64.b64decode(b64_png)[:8] == b"\x89PNG\r\n\x1a\n"
    print(f"  PASS (yaw={cam_read['yaw']}, fov={cam_read['fov']}, screenshot={shot_meta['bytes']}B)")

    print("[9/20] v2 Smoke #1: Testing capture_turnaround (face & full 4-view + 2x2 contact sheet)...")
    ta_face = client.call_tool("capture_turnaround", {
        "mode": "face",
        "angles": ["front", "34_left", "side_left", "back"],
        "output_dir": os.path.join(proof_dir, "turnaround_face"),
        "make_grid": True,
        "width": 384,
        "height": 384,
    })
    assert ta_face["ok"] and len(ta_face["images"]) == 4 and os.path.isfile(ta_face["gridPath"])
    for im in ta_face["images"]:
        assert os.path.isfile(im["path"]) and im["bytes"] > 1000

    ta_full = client.call_tool("capture_turnaround", {
        "mode": "full",
        "angles": ["front", "34_left", "side_left", "back"],
        "output_dir": os.path.join(proof_dir, "turnaround_full"),
        "make_grid": True,
        "width": 384,
        "height": 384,
    })
    assert ta_full["ok"] and len(ta_full["images"]) == 4 and os.path.isfile(ta_full["gridPath"])
    print(f"  PASS (face grid={ta_face['gridPath']}, full grid={ta_full['gridPath']})")

    print("[10/20] v2 Smoke #2: Testing accessories + set_accessory_transform + HairAccessoryCustomizer...")
    acc_all = client.call_tool("list_accessories", {"include_empty": True})
    assert acc_all["ok"] and acc_all["totalSlots"] >= 20
    # Find an empty slot so we don't clobber an existing slot
    empty_slot = next((a["slot"] for a in acc_all["accessories"] if a["type"] == 120), 19)
    # Equip vanilla ao_head part id=20 (あほ毛 / p_acs_ahoge01, genuine ChaCustomHairComponent accessory)
    eq = client.call_tool("set_accessory_id", {"slot": empty_slot, "type": "ao_head", "id": 20})
    assert eq["ok"] and eq["type"] == 122 and eq["id"] == 20

    # Precision transform (0.1mm = 0.01cm, 0.1 deg)
    tr1 = client.call_tool("set_accessory_transform", {
        "slot": empty_slot, "move_index": 0,
        "pos": [1.25, 2.34, -0.51], "rot": [10.5, 22.3, -5.1], "scale": [1.1, 1.1, 1.1], "relative": False
    })
    assert tr1["ok"] and abs(tr1["current"]["pos"][0] - 1.25) < 1e-3 and abs(tr1["current"]["rot"][1] - 22.3) < 1e-2
    tr2 = client.call_tool("set_accessory_transform", {
        "slot": empty_slot, "move_index": 0, "pos": [0.01, 0.0, 0.0], "relative": True
    })
    assert tr2["ok"] and abs(tr2["current"]["pos"][0] - 1.26) < 1e-3

    # Accessory color
    col_res = client.call_tool("set_accessory_color", {"slot": empty_slot, "colors": ["#FF8844", "#4488FF"]})
    assert col_res["ok"] and col_res["modified"]

    # HairAccessoryCustomizer toggle
    hac = client.call_tool("set_hair_accessory_customizer", {
        "slot": empty_slot, "match_hair_color": True, "use_hair_gloss": False
    })
    assert hac["ok"] and hac["matchHairColor"] is True and hac["useHairGloss"] is False

    # Restore empty slot cleanly
    un_eq = client.call_tool("set_accessory_id", {"slot": empty_slot, "type": "ao_none", "id": 0})
    assert un_eq["ok"] and un_eq["type"] == 120
    print(f"  PASS (slot={empty_slot}: equip ao_head#20, 0.1mm transform, color, HairAccessoryCustomizer matchHair=True/gloss=False, unequip)")

    print("[11/20] v2 Smoke #3: Testing KKABMX face + body bones & snapshot rollback...")
    head_bones = client.call_tool("list_abmx_bones", {"category": "head"})
    body_bones = client.call_tool("list_abmx_bones", {"category": "body"})
    limb_bones = client.call_tool("list_abmx_bones", {"category": "limbs"})
    assert head_bones["count"] > 0 and body_bones["count"] > 0 and limb_bones["count"] > 0

    abmx_before = client.call_tool("get_abmx", {"bone_names": ["cf_s_head", "cf_s_waist01", "cf_s_shoulder_L"]})
    orig_head_scl = abmx_before["modifiers"][0]["scale"]

    abmx_set = client.call_tool("set_abmx", {
        "modifiers": {
            "cf_s_head": {"scale": [1.08, 1.04, 1.02], "length": 1.05},
            "cf_s_waist01": {"scale": [0.92, 1.0, 0.94]},
            "cf_s_shoulder_L": {"scale": [1.06, 1.0, 1.0]},
            "cf_s_shoulder_R": {"scale": [1.06, 1.0, 1.0]},
        }
    })
    assert abmx_set["ok"] and abmx_set["updatedCount"] == 4
    abmx_check = client.call_tool("get_abmx", {"bone_names": ["cf_s_head", "cf_s_waist01"]})
    assert abs(abmx_check["modifiers"][0]["scale"][0] - 1.08) < 1e-3
    assert abs(abmx_check["modifiers"][1]["scale"][0] - 0.92) < 1e-3

    # Roll back via v2 restore_snapshot and verify exact restoration!
    client.call_tool("restore_snapshot", {"name": snap_name})
    abmx_restored = client.call_tool("get_abmx", {"bone_names": ["cf_s_head", "cf_s_waist01"]})
    assert abs(abmx_restored["modifiers"][0]["scale"][0] - orig_head_scl[0]) < 1e-3
    print(f"  PASS (bones head={head_bones['count']}, body={body_bones['count']}, limbs={limb_bones['count']}; cf_s_head/waist/shoulders modified & rolled back)")

    print("[12/20] v2 Smoke #4: Testing face & body mesh vertex deltas + neck seam protection + preset + body preview mode...")
    meshes = client.call_tool("list_character_meshes")
    mesh_names = {m["name"] for m in meshes["meshes"]}
    assert "cf_O_face" in mesh_names and "o_body_a" in mesh_names, f"Expected cf_O_face & o_body_a in {mesh_names}"

    face_exp = client.call_tool("export_mesh_base", {"mesh_name": "cf_O_face", "include_seam_mask": True})
    body_exp = client.call_tool("export_mesh_base", {"mesh_name": "o_body_a", "include_seam_mask": True})
    assert face_exp["ok"] and face_exp["neckSeamVertexCount"] > 0 and os.path.isfile(face_exp["objPath"])
    assert body_exp["ok"] and body_exp["neckSeamVertexCount"] > 0 and os.path.isfile(body_exp["objPath"])

    # Verify topology mismatch safety guard rejects wrong vertexCount
    err_res, _ = client.call_tool("apply_mesh_vertex_deltas", {
        "mesh_name": "cf_O_face", "expectedVertexCount": 999999, "deltas": {"0": [0.01, 0, 0]}
    }, allow_error=True)
    assert err_res.get("isError") is True, "Topology mismatch guard failed to reject invalid vertexCount"

    # Build sparse test deltas targeting BOTH neck seam vertices (must be locked to 0!) AND safe non-seam vertices!
    with open(face_exp["outputPath"], "r", encoding="utf-8") as f:
        face_json = json.load(f)
    with open(body_exp["outputPath"], "r", encoding="utf-8") as f:
        body_json = json.load(f)

    face_seam = set(face_json["neckSeamVertices"])
    body_seam = set(body_json["neckSeamVertices"])

    face_deltas = {}
    for idx in list(face_seam)[:5]:
        face_deltas[str(idx)] = [0.05, 0.05, 0.05]  # Should be suppressed by lock_seam_vertices=True!
    non_seam_face = [i for i in range(face_json["vertexCount"]) if i not in face_seam][:40]
    for idx in non_seam_face:
        face_deltas[str(idx)] = [0.0, 0.002, 0.004]

    body_deltas = {}
    for idx in list(body_seam)[:5]:
        body_deltas[str(idx)] = [0.05, 0.05, 0.05]  # Should be suppressed!
    non_seam_body = [i for i in range(body_json["vertexCount"]) if i not in body_seam][:40]
    for idx in non_seam_body:
        body_deltas[str(idx)] = [0.0, 0.0, 0.005]

    df = client.call_tool("apply_mesh_vertex_deltas", {"mesh_name": "cf_O_face", "deltas": face_deltas, "lock_seam_vertices": True})
    db = client.call_tool("apply_mesh_vertex_deltas", {"mesh_name": "o_body_a", "deltas": body_deltas, "lock_seam_vertices": True})
    assert df["ok"] and df["lockedSeamDeltasSuppressed"] == 5 and df["modifiedVertexCount"] == len(non_seam_face)
    assert db["ok"] and db["lockedSeamDeltasSuppressed"] == 5 and db["modifiedVertexCount"] == len(non_seam_body)

    # Test body preview mode (underwear -> screenshot -> restore keep) + preset save/load + reset
    assert client.call_tool("set_body_preview_mode", {"clothes_state": "underwear"})["ok"]
    client.call_tool("capture_screenshot", {
        "cameraPreset": "bust_front", "width": 384, "height": 384,
        "savePath": os.path.join(proof_dir, "mesh_delta_preview.png"), "returnBase64": False,
    })
    assert client.call_tool("set_body_preview_mode", {"clothes_state": "keep"})["ok"]

    preset_res = client.call_tool("save_mesh_delta_preset", {"name": "smoke_delta_preset"})
    assert preset_res["ok"] and preset_res["meshCount"] == 2
    assert client.call_tool("reset_mesh_vertex_deltas", {"mesh_name": "all"})["resetCount"] == 2
    assert client.call_tool("load_mesh_delta_preset", {"name": "smoke_delta_preset"})["appliedMeshCount"] == 2
    assert client.call_tool("reset_mesh_vertex_deltas", {"mesh_name": "all"})["resetCount"] == 2
    if os.path.exists(preset_res["filePath"]):
        os.remove(preset_res["filePath"])
    print(f"  PASS (face seam={face_exp['neckSeamVertexCount']}, body seam={body_exp['neckSeamVertexCount']}; 5/5 seam deltas locked; preset+reset OK)")

    print("[13/20] v2 Smoke #5: Testing export_rig_reference + live preview_custom_mesh + turnaround + clear...")
    ref_dir = os.path.join(proof_dir, "rig_ref")
    rig_res = client.call_tool("export_rig_reference", {"output_dir": ref_dir, "include_body": True, "include_existing_hair": False})
    assert rig_res["ok"] and rig_res["boneCount"] >= 10 and os.path.isfile(rig_res["rigReferencePath"])
    with open(rig_res["rigReferencePath"], "r", encoding="utf-8") as f:
        rig_json = json.load(f)
    assert "cf_j_head" in rig_json["bones"] and "a_n_headtop" in rig_json["bones"]

    crown_json = os.path.join(proof_dir, "test_crown_preview.json")
    crown_tex = os.path.join(proof_dir, "test_crown_tex.png")
    make_test_crown_mesh_json(crown_json)
    make_tiny_png(crown_tex, r=255, g=215, b=40, size=32)

    prev_res = client.call_tool("preview_custom_mesh", {
        "id": "smoke_crown",
        "mesh_path": crown_json,
        "texture_path": crown_tex,
        "kind": "accessory",
        "attach_bone": "a_n_headtop",
        "shader_template": "accessory",
        "pos": [0.0, 0.0, 0.0],
        "scale": [1.0, 1.0, 1.0],
        "color": "#FFD730",
        "hide_hair_parts": ["ext"],
    })
    assert prev_res["ok"] and prev_res["vertexCount"] == 40
    upd_res = client.call_tool("update_custom_preview", {"id": "smoke_crown", "pos": [0.0, 0.005, 0.0], "visible": True})
    assert upd_res["ok"]

    ta_prev = client.call_tool("capture_turnaround", {
        "mode": "bust",
        "angles": ["front", "34_left", "side_left", "back"],
        "output_dir": os.path.join(proof_dir, "turnaround_custom_preview"),
        "make_grid": True,
        "width": 384,
        "height": 384,
    })
    assert ta_prev["ok"] and os.path.isfile(ta_prev["gridPath"])

    clr_res = client.call_tool("clear_custom_preview", {"id": "all"})
    assert clr_res["ok"] and clr_res["removedCount"] == 1
    print(f"  PASS (rig bones={rig_res['boneCount']}, preview attached -> 4-view grid={ta_prev['gridPath']} -> cleared & hair restored)")

    print("[14/20] v2 Smoke #6: Testing build_zipmod for ao_head & bo_hair_o + full integrity validation...")
    zip_acc = os.path.join(proof_dir, "test_ao_head_950901.zipmod")
    zip_hair = os.path.join(proof_dir, "test_bo_hair_o_950902.zipmod")

    z1 = client.call_tool("build_zipmod", {
        "part_type": "ao_head",
        "part_id": 950901,
        "display_name": "MCP Test Crown",
        "mesh_fbx_or_json": crown_json,
        "texture_paths": {"MainTex": crown_tex},
        "manifest_guid": "koikatsumcp.smoke.ao_head_950901",
        "output_zipmod_path": zip_acc,
        "deploy_to_mods": False,
    })
    assert z1["ok"] and os.path.isfile(zip_acc)
    assert z1["validation"]["manifest"]["valid"] and z1["validation"]["csv"]["valid"] and z1["validation"]["unity3d"]["valid"]

    z2 = client.call_tool("build_zipmod", {
        "part_type": "bo_hair_o",
        "part_id": 950902,
        "display_name": "MCP Test Ahoge",
        "mesh_fbx_or_json": crown_json,
        "texture_paths": {"MainTex": crown_tex},
        "manifest_guid": "koikatsumcp.smoke.bo_hair_o_950902",
        "output_zipmod_path": zip_hair,
        "deploy_to_mods": False,
    })
    assert z2["ok"] and os.path.isfile(zip_hair)
    assert z2["validation"]["manifest"]["valid"] and z2["validation"]["csv"]["valid"] and z2["validation"]["unity3d"]["valid"]
    print(f"  PASS (ao_head={z1['zipmodBytes']}B [{z1['backend']}], bo_hair_o={z2['zipmodBytes']}B; manifest+CSV+UnityFS+UnityPy verified)")

    print("[15/20] v2.1: Testing get_expression & set_expression (partial update, blink off, clamp guard)...")
    expr_orig = client.call_tool("get_expression")
    assert expr_orig["ok"] and expr_orig["eyebrow_max_ptn"] > 0 and expr_orig["eyes_max_ptn"] > 0 and expr_orig["mouth_max_ptn"] > 0
    assert "ranges" in expr_orig and "eyebrow_ptn" in expr_orig["ranges"]

    target_eb = 1 if expr_orig["eyebrow_ptn"] != 1 else 2
    target_ey = 1 if expr_orig["eyes_ptn"] != 1 else 2
    target_mo = 1 if expr_orig["mouth_ptn"] != 1 else 2
    target_le = 3 if expr_orig["look_eyes_ptn"] != 3 else 1
    target_ln = 3 if expr_orig["look_neck_ptn"] != 3 else 1

    expr_set = client.call_tool("set_expression", {
        "eyebrow_ptn": target_eb,
        "eyes_ptn": target_ey,
        "eyes_open": 0.55,
        "eyes_blink": False,
        "mouth_ptn": target_mo,
        "mouth_open": 0.42,
        "look_eyes_ptn": target_le,
        "look_neck_ptn": target_ln,
    })
    assert expr_set["ok"] and expr_set["updatedCount"] == 8
    expr_check = client.call_tool("get_expression")
    assert expr_check["eyebrow_ptn"] == target_eb
    assert expr_check["eyes_ptn"] == target_ey
    assert expr_check["eyes_blink"] is False
    assert abs(expr_check["eyes_open"] - 0.55) < 1e-3
    assert expr_check["mouth_ptn"] == target_mo
    assert expr_check["mouth_fixed"] is True
    assert abs(expr_check["mouth_open"] - 0.42) < 1e-3
    assert expr_check["look_eyes_ptn"] == target_le
    assert expr_check["look_neck_ptn"] == target_ln

    # Out-of-range clamp verification
    expr_clamp = client.call_tool("set_expression", {"eyebrow_ptn": 9999, "eyes_open": 2.5})
    assert expr_clamp["ok"] and expr_clamp["eyebrow_ptn"] == expr_orig["eyebrow_max_ptn"]
    assert abs(expr_clamp["eyes_open"] - 1.0) < 1e-3
    assert len(expr_clamp.get("warnings", [])) >= 2
    print(f"  PASS (eyebrow 0..{expr_orig['eyebrow_max_ptn']}, eyes 0..{expr_orig['eyes_max_ptn']}, mouth 0..{expr_orig['mouth_max_ptn']}; blink/open/gaze/clamp OK)")

    print("[16/20] v2.1: Testing list_part_catalog across all 13 aliases (pagination, search, mod metadata)...")
    catalog_aliases = [
        "hair_back", "hair_front", "hair_side", "hair_ext",
        "head", "eyebrow", "eyelashes", "eye",
        "eye_hl_up", "eye_hl_down", "cheek", "eyeshadow", "lip",
    ]
    catalog_samples = {}
    for alias in catalog_aliases:
        cat_res = client.call_tool("list_part_catalog", {"category": alias, "offset": 0, "limit": 10})
        assert cat_res["ok"] and cat_res["total_count"] > 0 and len(cat_res["items"]) > 0, f"Empty catalog for {alias}: {cat_res}"
        first_item = cat_res["items"][0]
        for k in ("id", "name", "manifest", "is_mod"):
            assert k in first_item, f"Catalog item missing '{k}': {first_item}"
        catalog_samples[alias] = cat_res["items"]

    # Pagination & limit cap check
    page_a = client.call_tool("list_part_catalog", {"category": "hair_front", "offset": 0, "limit": 5})
    page_b = client.call_tool("list_part_catalog", {"category": "hair_front", "offset": 1, "limit": 5})
    assert page_a["limit"] == 5 and len(page_a["items"]) > 1
    assert page_b["items"][0]["id"] == page_a["items"][1]["id"]
    capped = client.call_tool("list_part_catalog", {"category": "hair_front", "offset": 0, "limit": 500})
    assert capped["limit"] == 200 and len(capped["items"]) <= 200

    # Case-insensitive search check
    sample_target = next((it for it in catalog_samples["hair_front"] if it["name"]), catalog_samples["hair_front"][0])
    needle = sample_target["name"][:3] if sample_target["name"] else str(sample_target["id"])
    searched = client.call_tool("list_part_catalog", {"category": "hair_front", "search": needle.lower(), "limit": 50})
    assert searched["ok"] and searched["total_count"] >= 1
    assert any(it["id"] == sample_target["id"] for it in searched["items"])

    bad_cat_res, _ = client.call_tool("list_part_catalog", {"category": "nonexistent_category_xyz"}, allow_error=True)
    assert bad_cat_res.get("isError") is True
    print(f"  PASS (all 13 categories populated, pagination+limit cap 200+search '{needle}' verified)")

    print("[17/20] v2.1: Testing get/set_hair_parts, get/set_face_parts & unified v3 snapshot rollback...")
    hair_orig = client.call_tool("get_hair_parts")
    face_orig = client.call_tool("get_face_parts")
    assert hair_orig["ok"] and len(hair_orig["parts"]) == 4 and face_orig["ok"]

    alt_front = next((it["id"] for it in catalog_samples["hair_front"] if it["id"] != hair_orig["front"]["id"]), hair_orig["front"]["id"])
    gloss_cat = client.call_tool("list_part_catalog", {"category": "hair_gloss", "limit": 10})
    alt_gloss = next((it["id"] for it in gloss_cat["items"] if it["id"] != hair_orig["gloss_id"]), hair_orig["gloss_id"])
    hair_set = client.call_tool("set_hair_parts", {
        "gloss_id": alt_gloss,
        "front": {
            "id": alt_front,
            "base_color": "#CC4488",
            "start_color": "#EE88BB",
            "end_color": "#772255",
            "outline_color": "#331122",
            "acs_color": ["#22CC88", "#FFCC22"],
            "length": 0.65,
        }
    })
    assert hair_set["ok"] and "front" in hair_set["updatedSlots"] and hair_set["glossUpdated"] is True
    hair_check = client.call_tool("get_hair_parts")
    assert hair_check["gloss_id"] == alt_gloss
    assert hair_check["front"]["id"] == alt_front
    assert hair_check["front"]["base_color"]["hex"].startswith("#CC4488")
    assert hair_check["front"]["start_color"]["hex"].startswith("#EE88BB")
    assert hair_check["front"]["end_color"]["hex"].startswith("#772255")
    assert hair_check["front"]["outline_color"]["hex"].startswith("#331122")
    assert hair_check["front"]["acs_color"][0]["hex"].startswith("#22CC88")
    assert abs(hair_check["front"]["length"] - 0.65) < 1e-3

    bad_hair_res, _ = client.call_tool("set_hair_parts", {"front": {"id": 9999999}}, allow_error=True)
    assert bad_hair_res.get("isError") is True

    alt_head = next((it["id"] for it in catalog_samples["head"] if it["id"] != face_orig["head_id"]), face_orig["head_id"])
    alt_eyebrow = next((it["id"] for it in catalog_samples["eyebrow"] if it["id"] != face_orig["eyebrow_id"]), face_orig["eyebrow_id"])
    alt_lash = next((it["id"] for it in catalog_samples["eyelashes"] if it["id"] != face_orig["eyelashes_id"]), face_orig["eyelashes_id"])
    alt_eye = next((it["id"] for it in catalog_samples["eye"] if it["id"] != face_orig["eye_left"]["id"]), face_orig["eye_left"]["id"])
    alt_cheek = next((it["id"] for it in catalog_samples["cheek"] if it["id"] != face_orig["cheek_id"]), face_orig["cheek_id"])
    alt_shadow = next((it["id"] for it in catalog_samples["eyeshadow"] if it["id"] != face_orig["eyeshadow_id"]), face_orig["eyeshadow_id"])
    alt_lip = next((it["id"] for it in catalog_samples["lip"] if it["id"] != face_orig["lip_id"]), face_orig["lip_id"])
    toggled_tooth = not face_orig["double_tooth"]

    face_set = client.call_tool("set_face_parts", {
        "head_id": alt_head,
        "eyebrow_id": alt_eyebrow,
        "eyebrow_color": "#553322",
        "eyelashes_id": alt_lash,
        "eyelashes_color": "#221111",
        "eye_left": {
            "id": alt_eye,
            "base_color": "#3377EE",
            "sub_color": "#88CCFF",
            "grad_blend": 0.6,
            "grad_offset_y": 0.45,
            "grad_scale": 0.55,
        },
        "eye_right": {
            "id": alt_eye,
            "base_color": "#EE4477",
            "sub_color": "#FF99BB",
        },
        "hl_up_color": "#FFEEFF",
        "cheek_id": alt_cheek,
        "cheek_color": "#FF8899AA",
        "eyeshadow_id": alt_shadow,
        "eyeshadow_color": "#AA669988",
        "lip_id": alt_lip,
        "lip_color": "#DD5566CC",
        "double_tooth": toggled_tooth,
    })
    assert face_set["ok"] and face_set["updatedCount"] >= 11
    face_check = client.call_tool("get_face_parts")
    assert face_check["head_id"] == alt_head
    assert face_check["eyebrow_id"] == alt_eyebrow
    assert face_check["eyelashes_id"] == alt_lash
    assert face_check["eye_left"]["id"] == alt_eye and face_check["eye_left"]["base_color"]["hex"].startswith("#3377EE")
    assert face_check["eye_right"]["base_color"]["hex"].startswith("#EE4477")
    assert face_check["cheek_id"] == alt_cheek and face_check["eyeshadow_id"] == alt_shadow and face_check["lip_id"] == alt_lip
    assert face_check["double_tooth"] is toggled_tooth

    # Unified snapshot rollback must cleanly revert expression, hair_parts, and face_parts!
    rst = client.call_tool("restore_snapshot", {"name": snap_name})
    assert rst["ok"] and rst["restoredExpression"] is True and rst["restoredHairPartCount"] >= 1 and rst["restoredFaceParts"] is True

    expr_after = client.call_tool("get_expression")
    assert expr_after["eyebrow_ptn"] == expr_orig["eyebrow_ptn"]
    assert expr_after["eyes_ptn"] == expr_orig["eyes_ptn"]
    assert expr_after["eyes_blink"] == expr_orig["eyes_blink"]
    assert abs(expr_after["eyes_open"] - expr_orig["eyes_open"]) < 1e-3
    assert expr_after["mouth_ptn"] == expr_orig["mouth_ptn"]
    assert abs(expr_after["mouth_open"] - expr_orig["mouth_open"]) < 1e-3
    assert expr_after["look_eyes_ptn"] == expr_orig["look_eyes_ptn"]
    assert expr_after["look_neck_ptn"] == expr_orig["look_neck_ptn"]

    hair_after = client.call_tool("get_hair_parts")
    assert hair_after["gloss_id"] == hair_orig["gloss_id"]
    assert hair_after["front"]["id"] == hair_orig["front"]["id"]
    assert hair_after["front"]["base_color"]["hex"] == hair_orig["front"]["base_color"]["hex"]
    assert abs(hair_after["front"]["length"] - hair_orig["front"]["length"]) < 1e-3

    face_after = client.call_tool("get_face_parts")
    assert face_after["head_id"] == face_orig["head_id"]
    assert face_after["eyebrow_id"] == face_orig["eyebrow_id"]
    assert face_after["eyelashes_id"] == face_orig["eyelashes_id"]
    assert face_after["eye_left"]["id"] == face_orig["eye_left"]["id"]
    assert face_after["eye_left"]["base_color"]["hex"] == face_orig["eye_left"]["base_color"]["hex"]
    assert face_after["eye_right"]["base_color"]["hex"] == face_orig["eye_right"]["base_color"]["hex"]
    assert face_after["cheek_id"] == face_orig["cheek_id"]
    assert face_after["eyeshadow_id"] == face_orig["eyeshadow_id"]
    assert face_after["lip_id"] == face_orig["lip_id"]
    assert face_after["double_tooth"] == face_orig["double_tooth"]
    print(f"  PASS (hair front->{alt_front}, heterochromia+makeup+double_tooth={toggled_tooth}, full v3 snapshot rollback verified)")

    # Clean up baseline snapshot
    client.call_tool("delete_snapshot", {"name": snap_name})

    print("[18/20] v2.2: Testing head sub-mesh deltas (cf_O_tooth/eyeline/face) + snapshot + build_head_zipmod + reset...")
    all_meshes = client.call_tool("list_character_meshes", {"include_inactive": True})
    mesh_by_name = {m["name"]: m for m in all_meshes["meshes"]}
    for sub in ("cf_O_face", "cf_O_tooth", "cf_O_eyeline", "cf_O_eyeline_low", "cf_O_mayuge"):
        assert sub in mesh_by_name, f"Expected head sub-mesh '{sub}' in list_character_meshes"
        assert mesh_by_name[sub]["isHeadSubMesh"] is True
    assert mesh_by_name["cf_O_face"]["supportsNeckSeamLock"] is True
    assert mesh_by_name["cf_O_tooth"]["supportsNeckSeamLock"] is False
    assert mesh_by_name["cf_O_eyeline"]["supportsNeckSeamLock"] is False

    tooth_exp = client.call_tool("export_mesh_base", {"mesh_name": "cf_O_tooth", "include_seam_mask": True})
    assert tooth_exp["ok"] and tooth_exp["neckSeamVertexCount"] == 0 and tooth_exp["supportsNeckSeamLock"] is False
    assert os.path.isfile(tooth_exp["outputPath"]) and os.path.isfile(tooth_exp["objPath"])

    # Apply subtle deltas to cf_O_tooth, cf_O_eyeline, and cf_O_face (non-seam) with lock_seam_vertices=True
    tooth_deltas = {str(i): [0.0, 0.0005, 0.0005] for i in range(10)}
    dt = client.call_tool("apply_mesh_vertex_deltas", {"mesh_name": "cf_O_tooth", "deltas": tooth_deltas, "lock_seam_vertices": True})
    assert dt["ok"] and dt["modifiedVertexCount"] == 10 and dt["lockedSeamDeltasSuppressed"] == 0 and dt["neckSeamLockApplied"] is False

    eyeline_deltas = {str(i): [0.0, 0.0003, 0.0] for i in range(5)}
    de = client.call_tool("apply_mesh_vertex_deltas", {"mesh_name": "cf_O_eyeline", "deltas": eyeline_deltas, "lock_seam_vertices": True})
    assert de["ok"] and de["modifiedVertexCount"] == 5 and de["lockedSeamDeltasSuppressed"] == 0 and de["neckSeamLockApplied"] is False

    face_sub_deltas = {str(idx): [0.0, 0.0004, 0.0004] for idx in non_seam_face[:8]}
    dfs = client.call_tool("apply_mesh_vertex_deltas", {"mesh_name": "cf_O_face", "deltas": face_sub_deltas, "lock_seam_vertices": True})
    assert dfs["ok"] and dfs["modifiedVertexCount"] == 8 and dfs["neckSeamLockApplied"] is True

    # Verify snapshot saves & restores extended head sub-mesh deltas
    sub_snap = "smoke_v22_head_sub"
    client.call_tool("save_snapshot", {"name": sub_snap, "saveToDisk": False})
    assert client.call_tool("reset_mesh_vertex_deltas", {"mesh_name": "all"})["resetCount"] == 3
    sub_rst = client.call_tool("restore_snapshot", {"name": sub_snap})
    assert sub_rst["ok"] and sub_rst["restoredMeshDeltaCount"] == 3
    client.call_tool("delete_snapshot", {"name": sub_snap})

    # Build & validate lossless donor head .zipmod directly from live head sub-mesh deltas
    zip_head = os.path.join(proof_dir, "test_bo_head_950.zipmod")
    hz = client.call_tool("build_head_zipmod", {
        "head_id": 950,
        "display_name": "MCP Smoke Head",
        "guid": "koikatsumcp.smoke.bo_head_950",
        "output_zipmod_path": zip_head,
        "deploy_to_mods": False,
    })
    assert hz["ok"] and hz["usedLiveDeltas"] is True and os.path.isfile(zip_head)
    assert hz["patchedMeshCount"] == 3
    assert hz["validation"]["manifest"]["valid"] is True
    assert hz["validation"]["csv"]["valid"] is True and hz["validation"]["csv"]["columns"] == 17
    assert hz["validation"]["unity3d"]["valid"] is True
    for mname in ("cf_O_face", "cf_O_tooth", "cf_O_eyeline"):
        mv = hz["validation"]["unity3d"]["patchedMeshes"][mname]
        assert mv["valid"] is True and mv["aabbVerified"] is True and mv["blendShapeChannels"] > 0

    # Cleanly reset all modified head sub-meshes and confirm clean state
    rst_all = client.call_tool("reset_mesh_vertex_deltas", {"mesh_name": "all"})
    assert rst_all["ok"] and rst_all["resetCount"] == 3
    post_meshes = {m["name"]: m for m in client.call_tool("list_character_meshes", {"include_inactive": True})["meshes"]}
    assert post_meshes["cf_O_tooth"]["hasActiveDeltas"] is False
    assert post_meshes["cf_O_face"]["hasActiveDeltas"] is False
    print(f"  PASS (head sub-meshes cf_O_face/tooth/eyeline sculpted, snapshot-restored, bo_head#950={hz['zipmodBytes']}B validated w/ m_Shapes intact, reset OK)")

    print("[19/20] Testing hot-reload policy (POST /admin/reload & reload_core guard)...")
    before_gen = client.call_tool("ping")["coreLoadCount"]
    if expect_hot_reload:
        code, reload_resp = client.http_json("POST", "/admin/reload")
        assert code == 200 and reload_resp["ok"]
        after_ping = client.call_tool("ping")
        assert after_ping["coreLoadCount"] == before_gen + 1
        print(f"  PASS (hot-reload enabled: core gen #{before_gen} -> #{after_ping['coreLoadCount']})")
    else:
        try:
            code, reload_resp = client.http_json("POST", "/admin/reload")
            assert code == 200 and reload_resp["ok"]
            after_ping = client.call_tool("ping")
            assert after_ping["coreLoadCount"] == before_gen + 1
            print(f"  PASS (hot-reload active: core gen #{before_gen} -> #{after_ping['coreLoadCount']})")
        except urllib.error.HTTPError as he:
            assert he.code == 403, f"Expected HTTP 403 when EnableHotReload=false, got {he.code}"
            rc_res, _ = client.call_tool("reload_core", allow_error=True)
            assert rc_res.get("isError") is True, "reload_core bypassed EnableHotReload=false guard!"
            print("  PASS (default production guard: /admin/reload -> 403 & reload_core -> isError=True)")

    print("[20/20] Testing security guards (Origin/Host/404 JSON/PathGuard), errors, & 6x concurrency...")
    parsed_base = urllib.parse.urlparse(base_url)
    host_addr = parsed_base.hostname or "127.0.0.1"
    host_port = parsed_base.port or 8765

    # 1) Malicious Origin -> 403 on POST /mcp and OPTIONS /mcp
    for meth in ("POST", "OPTIONS"):
        conn = http.client.HTTPConnection(host_addr, host_port, timeout=10)
        try:
            conn.request(meth, "/mcp", body=b"{}" if meth == "POST" else None, headers={
                "Host": f"{host_addr}:{host_port}",
                "Origin": "https://evil.example",
                "Content-Type": "application/json",
            })
            r = conn.getresponse()
            r.read()
            assert r.status == 403, f"Expected 403 for disallowed Origin on {meth} /mcp, got {r.status}"
        finally:
            conn.close()

    # 2) Malicious Host (DNS Rebinding) -> 403 on GET /health
    conn = http.client.HTTPConnection(host_addr, host_port, timeout=10)
    try:
        conn.request("GET", "/health", headers={"Host": f"evil.example:{host_port}"})
        r = conn.getresponse()
        r.read()
        assert r.status == 403, f"Expected 403 for disallowed Host header, got {r.status}"
    finally:
        conn.close()

    # 3) 404 with quote in path must still return valid JSON
    conn = http.client.HTTPConnection(host_addr, host_port, timeout=10)
    try:
        conn.request("GET", '/foo"bar', headers={"Host": f"{host_addr}:{host_port}"})
        r = conn.getresponse()
        raw_404 = r.read().decode("utf-8")
        assert r.status == 404, f"Expected 404 for unknown path, got {r.status}"
        parsed_404 = json.loads(raw_404)
        assert "error" in parsed_404, f"Invalid 404 JSON payload: {parsed_404}"
    finally:
        conn.close()

    # 4) PathGuard write sandbox blocks traversal outside UserData/mcp
    pg_res, _ = client.call_tool("capture_screenshot", {
        "width": 64, "height": 64, "savePath": "../../BepInEx/evil.png", "returnBase64": False
    }, allow_error=True)
    assert pg_res.get("isError") is True, "PathGuard failed to reject ../../BepInEx/evil.png traversal!"

    try:
        client.http_json("GET", "/mcp")
        raise AssertionError("Expected HTTP 405 on GET /mcp")
    except urllib.error.HTTPError as he:
        assert he.code == 405

    req = urllib.request.Request(client.mcp_url, data=b"{bad json", headers={"Content-Type": "application/json"}, method="POST")
    with urllib.request.urlopen(req, timeout=10) as resp:
        assert json.loads(resp.read().decode("utf-8"))["error"]["code"] == -32700

    st_code, unk_res = client.http_json("POST", "/mcp", {
        "jsonrpc": "2.0", "id": 9999, "method": "tools/call",
        "params": {"name": "nonexistent_tool", "arguments": {}}
    })
    assert st_code == 200 and unk_res["error"]["code"] == -32602

    bad_mat_res, _ = client.call_tool("get_material_properties", {"materialName": "no_such_mat_xyz"}, allow_error=True)
    assert bad_mat_res.get("isError") is True

    def worker(idx):
        c = McpClient(base_url)
        tool = ("get_face_params", "list_materials", "list_accessories", "list_character_meshes")[idx % 4]
        return c.call_tool(tool)["ok"]

    with concurrent.futures.ThreadPoolExecutor(max_workers=6) as ex:
        assert all(ex.map(worker, range(6)))
    print("  PASS (Origin/Host 403, 404 valid JSON, PathGuard traversal block, 405, -32700, -32602, & 6x concurrency)")

    print("\nALL 20 v1+v2 E2E SMOKE TEST SUITES PASSED!")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--url", default="http://127.0.0.1:8765")
    parser.add_argument("--koikatsu-dir", default=os.environ.get("KOIKATSU_DIR", ""))
    parser.add_argument("--proof-dir", default="")
    parser.add_argument("--expect-hot-reload", action="store_true")
    args = parser.parse_args()
    try:
        run_tests(args.url, args.proof_dir, expect_hot_reload=args.expect_hot_reload)
    except Exception as exc:
        print(f"\nSMOKE TEST FAILED: {exc}", file=sys.stderr)
        sys.exit(1)
