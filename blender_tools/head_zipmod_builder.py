"""
Koikatsu Custom Head Sideloader .zipmod Builder & Lossless In-Place Mesh Patcher.

Clones a genuine Unity 5.6.2f1 Koikatsu donor head bundle (e.g. abdata/chara/bo_head_00.unity3d),
applies topology-verified in-place float32 XYZ vertex deltas directly into each target Mesh's
m_VertexData Position channel (m_Channels[0]) without disturbing normals, tangents, UVs,
bone weights, sub-meshes, or m_Shapes blendshapes, recalculates m_LocalAABB, renames
bundle container entries and top-level asset names without collisions, packages a verified
Sideloader .zipmod (manifest.xml + abdata/list/characustom/*.csv + LZ4 .unity3d), and runs
a full post-build reload integrity audit.
"""

import argparse
import csv
import io
import json
import math
import os
import re
import shutil
import struct
import sys
import xml.etree.ElementTree as ET
import zipfile


# Verified directly against vanilla Koikatsu abdata/list/characustom/00.unity3d (bo_head_00, CategoryNo=100)
BO_HEAD_CAT_NO = 100
BO_HEAD_LIST_REF = "Assets/Illusion/assetbundle/chara/list/characustom/00/bo_head_00.bytes"
BO_HEAD_HEADERS = [
    "ID",
    "Kind",
    "Possess",
    "Name",
    "MainManifest",
    "MainAB",
    "MainData",
    "ShapeAnime",
    "MatManifest",
    "MatAB",
    "MatData",
    "MainTexAB",
    "MainTex",
    "ColorMaskAB",
    "ColorMaskTex",
    "ThumbAB",
    "ThumbTex",
]

# Known vanilla head defaults (fallback when standalone CLI is called without explicit donor asset names)
VANILLA_HEAD_DEFAULTS = {
    0: {
        "main_ab": "chara/bo_head_00.unity3d",
        "main_data": "p_cf_head_00",
        "shape_anime": "cf_anmShapeHead_00",
        "mat_data": "cf_m_face_00",
        "main_tex": "cf_face_00_t",
        "color_mask_tex": "cf_face_00_mc",
        "thumb_ab": "chara/thumb/bo_head_00.unity3d",
        "thumb_tex": "p_cf_head_00",
    },
    200: {
        "main_ab": "chara/bo_head_50.unity3d",
        "main_data": "p_cf_head_02",
        "shape_anime": "cf_anmShapeHead_02",
        "mat_data": "cf_m_face_02",
        "main_tex": "cf_face_02_t",
        "color_mask_tex": "cf_face_02_mc",
        "thumb_ab": "chara/thumb/bo_head_50.unity3d",
        "thumb_tex": "p_cf_head_02",
    },
    201: {
        "main_ab": "chara/bo_head_50.unity3d",
        "main_data": "p_cf_head_03",
        "shape_anime": "cf_anmShapeHead_03",
        "mat_data": "cf_m_face_03",
        "main_tex": "cf_face_03_t",
        "color_mask_tex": "cf_face_03_mc",
        "thumb_ab": "chara/thumb/bo_head_50.unity3d",
        "thumb_tex": "p_cf_head_03",
    },
}


def _require_unitypy():
    try:
        import UnityPy
        return UnityPy
    except ImportError as exc:
        req_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "requirements.txt")
        raise RuntimeError(
            "MISSING_DEPENDENCY: UnityPy is required to build head .zipmod packages. "
            f'Install dependencies with: pip install -r "{req_path}"'
        ) from exc


def sanitize_slug(text):
    slug = re.sub(r"[^a-zA-Z0-9_]+", "_", (text or "").strip()).strip("_").lower()
    return slug or "custom_head"


def _channel_elem_size(fmt):
    # Unity 5.6 VertexChannelFormat: 0=Float32, 1=Float16, 2=Color/UNorm8, 3=Byte, 4=UInt32, 10=Float16(alt)
    if fmt in (0, 4):
        return 4
    if fmt in (1, 10):
        return 2
    return 1


def _compute_stream_layout(vertex_data):
    """Computes exact stream strides and 16-byte-aligned starting byte offsets for Unity 5.6.2f1 m_VertexData."""
    vcount = int(vertex_data.m_VertexCount)
    channels = vertex_data.m_Channels
    active = [(i, ch) for i, ch in enumerate(channels) if getattr(ch, "dimension", 0) > 0]
    stream_ids = sorted(set(int(ch.stream) for _, ch in active))

    strides = {}
    for s in stream_ids:
        max_end = 0
        for _, ch in active:
            if int(ch.stream) != s:
                continue
            esz = _channel_elem_size(int(ch.format))
            end = int(ch.offset) + int(ch.dimension) * esz
            if end > max_end:
                max_end = end
        strides[s] = max_end

    offsets = {}
    cursor = 0
    for idx, s in enumerate(stream_ids):
        offsets[s] = cursor
        cursor += vcount * strides[s]
        if len(stream_ids) > 1 and idx < len(stream_ids) - 1:
            rem = cursor % 16
            if rem != 0:
                cursor += 16 - rem

    return strides, offsets, cursor


def _load_deltas_map(deltas_json_path):
    """
    Loads mesh deltas from JSON. Supports:
      1) Direct map: { "cf_O_face": [[dx,dy,dz], ...], "cf_O_tooth": {"0": [dx,dy,dz]} }
      2) Preset wrapper: { "meshes": { "cf_O_face": { "vertexCount": 2695, "deltas": {...} } } }
      3) Wrapped per-mesh entries: { "cf_O_face": { "vertexCount": 2695, "deltas": [...] } }
    """
    if not os.path.isfile(deltas_json_path):
        raise FileNotFoundError(f"Deltas JSON file not found: {deltas_json_path}")

    with open(deltas_json_path, "r", encoding="utf-8") as f:
        raw = json.load(f)

    if not isinstance(raw, dict):
        raise ValueError("Deltas JSON root must be a JSON object mapping mesh names to vertex deltas.")

    if "meshes" in raw and isinstance(raw["meshes"], dict):
        mesh_map = raw["meshes"]
    else:
        mesh_map = raw

    normalized = {}
    for mesh_name, entry in mesh_map.items():
        if not isinstance(mesh_name, str) or not mesh_name.strip():
            continue
        expected_vcount = None
        payload = entry
        if isinstance(entry, dict) and "deltas" in entry:
            expected_vcount = entry.get("vertexCount") or entry.get("expectedVertexCount")
            payload = entry["deltas"]
        normalized[mesh_name.strip()] = {
            "expected_vcount": int(expected_vcount) if expected_vcount is not None else None,
            "payload": payload,
        }
    return normalized


def _parse_mesh_deltas(mesh_name, payload, expected_vcount, actual_vcount):
    """Returns dict[vertex_index -> (dx, dy, dz)] after strict topology validation."""
    if expected_vcount is not None and int(expected_vcount) != actual_vcount:
        raise ValueError(
            f"Topology mismatch for '{mesh_name}': expectedVertexCount={expected_vcount} "
            f"!= donor mesh vertexCount={actual_vcount}"
        )

    deltas = {}
    if isinstance(payload, list):
        if len(payload) == 0:
            return deltas
        if isinstance(payload[0], dict) and ("index" in payload[0] or "i" in payload[0]):
            for item in payload:
                idx = int(item.get("index", item.get("i", -1)))
                if idx < 0 or idx >= actual_vcount:
                    raise ValueError(
                        f"Vertex index {idx} out of bounds for '{mesh_name}' (vertexCount={actual_vcount})"
                    )
                vec = item.get("delta", item.get("d"))
                if not isinstance(vec, (list, tuple)) or len(vec) < 3:
                    raise ValueError(f"Invalid delta vector for '{mesh_name}' vertex {idx}")
                dx, dy, dz = float(vec[0]), float(vec[1]), float(vec[2])
                if dx != 0.0 or dy != 0.0 or dz != 0.0:
                    deltas[idx] = (dx, dy, dz)
            return deltas

        # Dense array MUST match exact vertex count
        if len(payload) != actual_vcount:
            raise ValueError(
                f"Topology mismatch for '{mesh_name}': dense delta array length={len(payload)} "
                f"!= donor mesh vertexCount={actual_vcount}"
            )
        for idx, vec in enumerate(payload):
            if not isinstance(vec, (list, tuple)) or len(vec) < 3:
                raise ValueError(f"Invalid delta vector at '{mesh_name}'[{idx}]")
            dx, dy, dz = float(vec[0]), float(vec[1]), float(vec[2])
            if dx != 0.0 or dy != 0.0 or dz != 0.0:
                deltas[idx] = (dx, dy, dz)
        return deltas

    if isinstance(payload, dict):
        for k, vec in payload.items():
            idx = int(str(k).strip())
            if idx < 0 or idx >= actual_vcount:
                raise ValueError(
                    f"Vertex index {idx} out of bounds for '{mesh_name}' (vertexCount={actual_vcount})"
                )
            if isinstance(vec, dict):
                dx, dy, dz = float(vec["x"]), float(vec["y"]), float(vec["z"])
            elif isinstance(vec, (list, tuple)) and len(vec) >= 3:
                dx, dy, dz = float(vec[0]), float(vec[1]), float(vec[2])
            else:
                raise ValueError(f"Invalid delta vector for '{mesh_name}' vertex {idx}")
            if dx != 0.0 or dy != 0.0 or dz != 0.0:
                deltas[idx] = (dx, dy, dz)
        return deltas

    raise ValueError(f"Unsupported delta container type for '{mesh_name}': {type(payload).__name__}")


def _collect_prefab_meshes(by_id, root_go_pid):
    """
    Walks a head prefab Transform hierarchy and maps both GameObject name and Mesh m_Name
    (case-insensitive) -> Mesh object path_id.
    """
    queue = [root_go_pid]
    seen = set()
    meshes = []
    seen_mesh_pids = set()

    while queue:
        gid = queue.pop(0)
        if gid in seen or gid not in by_id:
            continue
        seen.add(gid)
        gobj = by_id[gid]
        if gobj.type.name != "GameObject":
            continue
        go = gobj.read()
        for comp_pair in getattr(go, "m_Component", []) or []:
            cptr = getattr(comp_pair, "component", comp_pair)
            if isinstance(cptr, tuple):
                cptr = cptr[-1]
            cobj = by_id.get(getattr(cptr, "path_id", 0))
            if not cobj:
                continue
            ct = cobj.type.name
            if ct == "Transform":
                tr = cobj.read()
                for ch in getattr(tr, "m_Children", []) or []:
                    ch_obj = by_id.get(ch.path_id)
                    if ch_obj:
                        ch_tr = ch_obj.read()
                        child_go = getattr(ch_tr, "m_GameObject", None)
                        if child_go and child_go.path_id:
                            queue.append(child_go.path_id)
            elif ct in ("SkinnedMeshRenderer", "MeshFilter"):
                comp = cobj.read()
                mp = getattr(comp, "m_Mesh", None)
                if mp and mp.path_id in by_id and mp.path_id not in seen_mesh_pids:
                    mobj = by_id[mp.path_id]
                    if mobj.type.name == "Mesh":
                        seen_mesh_pids.add(mp.path_id)
                        m = mobj.read()
                        meshes.append({
                            "go_name": go.m_Name,
                            "mesh_name": m.m_Name,
                            "path_id": mp.path_id,
                            "renderer_type": ct,
                        })
    return meshes


def _resolve_donor_metadata(koikatsu_dir, donor_bundle_path, donor_head_id, explicit_meta=None):
    """Resolves donor bundle path and asset names (MainData, ShapeAnime, MatData, MainTex, ColorMaskTex, Thumb)."""
    meta = dict(VANILLA_HEAD_DEFAULTS.get(donor_head_id, VANILLA_HEAD_DEFAULTS[0]))
    if explicit_meta:
        for k, v in explicit_meta.items():
            if v is not None and str(v).strip() != "":
                meta[k] = str(v).strip()

    if not donor_bundle_path:
        ab_rel = meta.get("main_ab") or "chara/bo_head_00.unity3d"
        donor_bundle_path = os.path.join(koikatsu_dir, "abdata", ab_rel.replace("/", os.sep))

    if not os.path.isfile(donor_bundle_path):
        raise FileNotFoundError(
            f"Donor head bundle not found: {donor_bundle_path}. "
            "Pass --donor-bundle pointing to a valid abdata/chara/bo_head_*.unity3d file."
        )

    return os.path.abspath(donor_bundle_path), meta


def _patch_mesh_positions_inplace(mesh_obj, mesh_label, delta_map):
    """
    Adds float32 XYZ deltas in-place into Unity 5.6.2f1 Mesh.m_VertexData Position channel (m_Channels[0]),
    recalculates m_LocalAABB & submesh localAABB, and preserves every other vertex attribute & m_Shapes byte.
    """
    mesh = mesh_obj.read()
    vd = mesh.m_VertexData
    vcount = int(vd.m_VertexCount)
    if vcount <= 0:
        raise ValueError(f"Donor mesh '{mesh_label}' has 0 vertices.")

    pos_ch = vd.m_Channels[0]
    if int(pos_ch.dimension) != 3 or int(pos_ch.format) != 0:
        raise ValueError(
            f"Unsupported Position channel format on '{mesh_label}': "
            f"format={pos_ch.format}, dimension={pos_ch.dimension} (expected float32 dim=3)"
        )

    strides, offsets, expected_total = _compute_stream_layout(vd)
    pos_stream = int(pos_ch.stream)
    pos_stride = strides[pos_stream]
    pos_stream_start = offsets[pos_stream]
    pos_ch_offset = int(pos_ch.offset)

    orig_bytes = bytes(vd.m_DataSize)
    if len(orig_bytes) < pos_stream_start + vcount * pos_stride:
        raise ValueError(
            f"Vertex buffer too small for '{mesh_label}': len={len(orig_bytes)}, "
            f"needed>={pos_stream_start + vcount * pos_stride}"
        )

    buf = bytearray(orig_bytes)
    min_x = min_y = min_z = float("inf")
    max_x = max_y = max_z = float("-inf")
    modified_count = 0
    max_disp = 0.0
    sample_check = None

    for vi in range(vcount):
        off = pos_stream_start + vi * pos_stride + pos_ch_offset
        x, y, z = struct.unpack_from("<3f", buf, off)
        d = delta_map.get(vi)
        if d is not None:
            dx, dy, dz = d
            nx, ny, nz = x + dx, y + dy, z + dz
            struct.pack_into("<3f", buf, off, nx, ny, nz)
            disp = math.sqrt(dx * dx + dy * dy + dz * dz)
            if disp > max_disp:
                max_disp = disp
            modified_count += 1
            if sample_check is None:
                sample_check = {
                    "vertexIndex": vi,
                    "byteOffset": off,
                    "expected": [nx, ny, nz],
                }
            x, y, z = nx, ny, nz

        if x < min_x: min_x = x
        if y < min_y: min_y = y
        if z < min_z: min_z = z
        if x > max_x: max_x = x
        if y > max_y: max_y = y
        if z > max_z: max_z = z

    cx, cy, cz = (min_x + max_x) * 0.5, (min_y + max_y) * 0.5, (min_z + max_z) * 0.5
    ex, ey, ez = (max_x - min_x) * 0.5, (max_y - min_y) * 0.5, (max_z - min_z) * 0.5

    vd.m_DataSize = bytes(buf)
    mesh.m_LocalAABB.m_Center.x = cx
    mesh.m_LocalAABB.m_Center.y = cy
    mesh.m_LocalAABB.m_Center.z = cz
    mesh.m_LocalAABB.m_Extent.x = ex
    mesh.m_LocalAABB.m_Extent.y = ey
    mesh.m_LocalAABB.m_Extent.z = ez

    if getattr(mesh, "m_SubMeshes", None) and len(mesh.m_SubMeshes) == 1:
        sm = mesh.m_SubMeshes[0]
        sm.localAABB.m_Center.x, sm.localAABB.m_Center.y, sm.localAABB.m_Center.z = cx, cy, cz
        sm.localAABB.m_Extent.x, sm.localAABB.m_Extent.y, sm.localAABB.m_Extent.z = ex, ey, ez

    shapes = getattr(mesh, "m_Shapes", None)
    shape_channels = len(getattr(shapes, "channels", []) or []) if shapes else 0
    shape_verts = len(getattr(shapes, "vertices", []) or []) if shapes else 0

    mesh.save()

    return {
        "meshName": mesh.m_Name,
        "vertexCount": vcount,
        "dataBytes": len(orig_bytes),
        "positionStream": pos_stream,
        "positionOffset": pos_ch_offset,
        "positionStride": pos_stride,
        "expectedBufferBytes": expected_total,
        "modifiedVertexCount": modified_count,
        "maxDisplacement": round(max_disp, 6),
        "aabbCenter": [round(cx, 6), round(cy, 6), round(cz, 6)],
        "aabbExtent": [round(ex, 6), round(ey, 6), round(ez, 6)],
        "blendShapeChannels": shape_channels,
        "blendShapeVertices": shape_verts,
        "sampleCheck": sample_check,
    }


def _find_container_entry_by_stem(ab, target_stem):
    """Finds (index, key, asset_info) in AssetBundle.m_Container matching filename stem (case-insensitive)."""
    if not target_stem:
        return None
    want = target_stem.strip().lower()
    for idx, (cname, info) in enumerate(ab.m_Container):
        base = os.path.basename(cname.replace("\\", "/"))
        stem = os.path.splitext(base)[0].lower()
        if stem == want or cname.strip().lower() == want:
            return idx, cname, info
    return None


def patch_donor_head_bundle(donor_bundle_path, donor_meta, deltas_normalized, head_id, slug, ab_rel):
    UnityPy = _require_unitypy()
    with open(donor_bundle_path, "rb") as f:
        donor_bytes = f.read()

    env = UnityPy.load(donor_bytes)
    by_id = {o.path_id: o for o in env.objects}

    ab_obj = next((o for o in env.objects if o.type.name == "AssetBundle"), None)
    if ab_obj is None:
        raise RuntimeError(f"Donor bundle contains no AssetBundle object: {donor_bundle_path}")
    ab = ab_obj.read()

    donor_main_data = donor_meta["main_data"]
    donor_shape_anime = donor_meta["shape_anime"]
    donor_mat_data = donor_meta["mat_data"]
    donor_main_tex = donor_meta["main_tex"]
    donor_color_mask = donor_meta["color_mask_tex"]

    # Locate the donor prefab GameObject via AssetBundle container (fallback to GameObject scan)
    prefab_hit = _find_container_entry_by_stem(ab, donor_main_data)
    prefab_pid = prefab_hit[2].asset.path_id if prefab_hit else None
    if prefab_pid is None or prefab_pid not in by_id:
        for o in env.objects:
            if o.type.name == "GameObject" and o.read().m_Name.lower() == donor_main_data.lower():
                prefab_pid = o.path_id
                break
    if prefab_pid is None:
        raise RuntimeError(
            f"Could not locate donor head prefab '{donor_main_data}' inside {donor_bundle_path}."
        )

    # Discover all meshes belonging to this donor head prefab
    prefab_meshes = _collect_prefab_meshes(by_id, prefab_pid)
    mesh_lookup = {}
    for entry in prefab_meshes:
        mesh_lookup[entry["go_name"].lower()] = entry
        mesh_lookup[entry["mesh_name"].lower()] = entry

    patched_reports = {}
    for req_name, delta_info in deltas_normalized.items():
        match = mesh_lookup.get(req_name.lower())
        if match is None:
            available = sorted(set(e["go_name"] for e in prefab_meshes))
            raise ValueError(
                f"Target head mesh '{req_name}' not found in donor prefab '{donor_main_data}'. "
                f"Available head meshes: {available}"
            )
        mobj = by_id[match["path_id"]]
        actual_vcount = int(mobj.read().m_VertexData.m_VertexCount)
        parsed_deltas = _parse_mesh_deltas(
            req_name, delta_info["payload"], delta_info["expected_vcount"], actual_vcount
        )
        report = _patch_mesh_positions_inplace(mobj, req_name, parsed_deltas)
        report["goName"] = match["go_name"]
        report["rendererType"] = match["renderer_type"]
        patched_reports[match["go_name"]] = report

    # Rename top-level head assets & container paths cleanly to avoid vanilla collisions
    tag = f"kkmcp_{head_id}"
    new_names = {
        "main_data": f"p_cf_head_{tag}",
        "hit_data": f"p_cf_head_{tag}_hit",
        "shape_anime": f"cf_anmShapeHead_{tag}",
        "mat_data": f"cf_m_face_{tag}",
        "main_tex": f"cf_face_{tag}_t",
        "main_tex_low": f"cf_face_{tag}_t_low",
        "color_mask_tex": f"cf_face_{tag}_mc",
        "color_mask_tex_low": f"cf_face_{tag}_mc_low",
    }

    rename_by_donor_stem = {
        donor_main_data.lower(): new_names["main_data"],
        (donor_main_data + "_hit").lower(): new_names["hit_data"],
        donor_shape_anime.lower(): new_names["shape_anime"],
        donor_mat_data.lower(): new_names["mat_data"],
        donor_main_tex.lower(): new_names["main_tex"],
        (donor_main_tex + "_low").lower(): new_names["main_tex_low"],
        donor_color_mask.lower(): new_names["color_mask_tex"],
        (donor_color_mask + "_low").lower(): new_names["color_mask_tex_low"],
    }

    container_prefix = f"assets/kkmcp/head_{head_id}_{slug}"
    new_container = []
    renamed_assets = {}
    for cname, asset_info in ab.m_Container:
        base = os.path.basename(cname.replace("\\", "/"))
        stem, ext = os.path.splitext(base)
        mapped = rename_by_donor_stem.get(stem.lower())
        pid = asset_info.asset.path_id
        if mapped:
            new_key = f"{container_prefix}/{mapped.lower()}{ext.lower()}"
            new_container.append((new_key, asset_info))
            renamed_assets[mapped] = new_key
            if pid in by_id:
                target_obj = by_id[pid]
                if target_obj.type.name in ("GameObject", "TextAsset", "Material", "Texture2D"):
                    tread = target_obj.read()
                    tread.m_Name = mapped
                    tread.save()
        else:
            # Isolate non-selected assets from multi-head donor bundles (e.g. bo_head_50) so nothing collides
            safe_base = f"{stem.lower()}_{tag}{ext.lower()}"
            new_container.append((f"{container_prefix}/donor_other/{safe_base}", asset_info))

    ab.m_Name = ab_rel
    ab.m_Container = new_container
    ab.save()

    bundle_bytes = env.file.save(packer="lz4")
    return bundle_bytes, new_names, renamed_assets, patched_reports


def build_head_manifest_xml(guid, name, version, author, description):
    root = ET.Element("manifest", {"schema-ver": "1"})
    ET.SubElement(root, "guid").text = guid
    ET.SubElement(root, "name").text = name
    ET.SubElement(root, "version").text = version
    ET.SubElement(root, "author").text = author
    ET.SubElement(root, "description").text = description
    ET.SubElement(root, "game").text = "Koikatsu"
    buf = io.BytesIO()
    ET.ElementTree(root).write(buf, encoding="utf-8", xml_declaration=True)
    return buf.getvalue().decode("utf-8")


def build_bo_head_csv(head_id, display_name, ab_rel, new_names, donor_meta):
    ncols = len(BO_HEAD_HEADERS)
    out = io.StringIO()
    writer = csv.writer(out, lineterminator="\r\n")

    def pad_row(val):
        return [val] + [""] * (ncols - 1)

    writer.writerow(pad_row(str(BO_HEAD_CAT_NO)))
    writer.writerow(pad_row("0"))
    writer.writerow(pad_row(BO_HEAD_LIST_REF))
    writer.writerow(BO_HEAD_HEADERS)

    row_map = {
        "ID": str(head_id),
        "Kind": "0",
        "Possess": "1",
        "Name": display_name,
        "MainManifest": "abdata",
        "MainAB": ab_rel,
        "MainData": new_names["main_data"],
        "ShapeAnime": new_names["shape_anime"],
        "MatManifest": "abdata",
        "MatAB": ab_rel,
        "MatData": new_names["mat_data"],
        "MainTexAB": ab_rel,
        "MainTex": new_names["main_tex"],
        "ColorMaskAB": ab_rel,
        "ColorMaskTex": new_names["color_mask_tex"],
        "ThumbAB": donor_meta.get("thumb_ab", ""),
        "ThumbTex": donor_meta.get("thumb_tex", ""),
    }
    writer.writerow([row_map[h] for h in BO_HEAD_HEADERS])
    return out.getvalue().encode("utf-8")


def validate_head_zipmod(zipmod_path, expected_head_id, expected_names, patched_reports):
    UnityPy = _require_unitypy()
    checks = {}

    with zipfile.ZipFile(zipmod_path, "r") as z:
        names = z.namelist()
        if "manifest.xml" not in names:
            raise AssertionError("Missing manifest.xml in head .zipmod")

        # 1. ZIP & manifest.xml
        m_root = ET.fromstring(z.read("manifest.xml"))
        guid = (m_root.findtext("guid") or "").strip()
        mname = (m_root.findtext("name") or "").strip()
        mver = (m_root.findtext("version") or "").strip()
        mauthor = (m_root.findtext("author") or "").strip()
        games = [(g.text or "").strip() for g in m_root.findall("game")]
        assert guid and mname and mver and mauthor, "manifest.xml missing required fields"
        assert "Koikatsu" in games, f"manifest.xml missing <game>Koikatsu</game>: {games}"
        checks["manifest"] = {
            "valid": True,
            "guid": guid,
            "name": mname,
            "version": mver,
            "author": mauthor,
            "games": games,
        }

        # 2. bo_head CSV integrity
        csv_files = [n for n in names if n.startswith("abdata/list/characustom/") and n.endswith(".csv")]
        assert len(csv_files) == 1, f"Expected 1 CSV in zipmod, found {csv_files}"
        csv_text = z.read(csv_files[0]).decode("utf-8-sig")
        rows = list(csv.reader(io.StringIO(csv_text)))
        assert len(rows) >= 5, f"CSV too short ({len(rows)} rows)"
        assert int(rows[0][0]) == BO_HEAD_CAT_NO, f"CSV category mismatch: {rows[0][0]} != {BO_HEAD_CAT_NO}"
        assert rows[3] == BO_HEAD_HEADERS, f"CSV header mismatch: {rows[3]} != {BO_HEAD_HEADERS}"
        data_row = rows[4]
        assert len(data_row) == len(BO_HEAD_HEADERS), (
            f"CSV column count mismatch: {len(data_row)} != {len(BO_HEAD_HEADERS)}"
        )
        row_dict = dict(zip(BO_HEAD_HEADERS, data_row))
        assert int(row_dict["ID"]) == int(expected_head_id), (
            f"CSV ID mismatch: {row_dict['ID']} != {expected_head_id}"
        )
        assert row_dict["MainData"] == expected_names["main_data"], "CSV MainData mismatch"
        assert row_dict["ShapeAnime"] == expected_names["shape_anime"], "CSV ShapeAnime mismatch"
        assert row_dict["MatData"] == expected_names["mat_data"], "CSV MatData mismatch"
        checks["csv"] = {
            "valid": True,
            "file": csv_files[0],
            "categoryNo": BO_HEAD_CAT_NO,
            "columns": len(BO_HEAD_HEADERS),
            "headId": int(row_dict["ID"]),
            "mainAB": row_dict["MainAB"],
            "mainData": row_dict["MainData"],
        }

        # 3. Reload .unity3d with UnityPy and verify container, vertices, AABB, and m_Shapes
        u3d_files = [n for n in names if n.endswith(".unity3d")]
        assert len(u3d_files) == 1, f"Expected 1 .unity3d in zipmod, found {u3d_files}"
        expected_u3d_entry = "abdata/" + row_dict["MainAB"].lstrip("/")
        assert u3d_files[0] == expected_u3d_entry, (
            f"Bundle path mismatch: zip has {u3d_files[0]}, CSV references {expected_u3d_entry}"
        )

        raw_u3d = z.read(u3d_files[0])
        assert len(raw_u3d) > 64 and raw_u3d[:7] == b"UnityFS", "Invalid UnityFS header"

        env = UnityPy.load(raw_u3d)
        by_id = {o.path_id: o for o in env.objects}
        ab_obj = next((o for o in env.objects if o.type.name == "AssetBundle"), None)
        assert ab_obj is not None, "Reloaded .unity3d missing AssetBundle object"
        ab = ab_obj.read()

        required_stems = [
            expected_names["main_data"],
            expected_names["shape_anime"],
            expected_names["mat_data"],
            expected_names["main_tex"],
            expected_names["color_mask_tex"],
        ]
        found_stems = {}
        for stem in required_stems:
            hit = _find_container_entry_by_stem(ab, stem)
            assert hit is not None, f"Container missing required asset '{stem}'"
            found_stems[stem] = hit[1]

        prefab_pid = _find_container_entry_by_stem(ab, expected_names["main_data"])[2].asset.path_id
        reloaded_meshes = _collect_prefab_meshes(by_id, prefab_pid)
        reloaded_lookup = {e["go_name"].lower(): e for e in reloaded_meshes}

        mesh_verifications = {}
        for go_name, orig_rep in patched_reports.items():
            rm = reloaded_lookup.get(go_name.lower())
            assert rm is not None, f"Patched mesh '{go_name}' missing from reloaded prefab"
            md = by_id[rm["path_id"]].read()
            vd = md.m_VertexData
            assert int(vd.m_VertexCount) == orig_rep["vertexCount"], (
                f"Reloaded '{go_name}' vertexCount mismatch: {vd.m_VertexCount} != {orig_rep['vertexCount']}"
            )
            assert len(bytes(vd.m_DataSize)) == orig_rep["dataBytes"], (
                f"Reloaded '{go_name}' m_DataSize byte length changed"
            )

            shapes = getattr(md, "m_Shapes", None)
            r_shape_ch = len(getattr(shapes, "channels", []) or []) if shapes else 0
            r_shape_v = len(getattr(shapes, "vertices", []) or []) if shapes else 0
            assert r_shape_ch == orig_rep["blendShapeChannels"], (
                f"Reloaded '{go_name}' m_Shapes channel count mismatch: {r_shape_ch} != {orig_rep['blendShapeChannels']}"
            )
            assert r_shape_v == orig_rep["blendShapeVertices"], (
                f"Reloaded '{go_name}' m_Shapes vertex count mismatch: {r_shape_v} != {orig_rep['blendShapeVertices']}"
            )

            # Verify recalculated AABB persisted
            rc = [md.m_LocalAABB.m_Center.x, md.m_LocalAABB.m_Center.y, md.m_LocalAABB.m_Center.z]
            re = [md.m_LocalAABB.m_Extent.x, md.m_LocalAABB.m_Extent.y, md.m_LocalAABB.m_Extent.z]
            for i in range(3):
                assert abs(rc[i] - orig_rep["aabbCenter"][i]) < 1e-4, f"AABB center mismatch on '{go_name}'"
                assert abs(re[i] - orig_rep["aabbExtent"][i]) < 1e-4, f"AABB extent mismatch on '{go_name}'"

            # Verify patched vertex coordinates survived save/reload
            sample = orig_rep.get("sampleCheck")
            if sample is not None:
                rx, ry, rz = struct.unpack_from("<3f", bytes(vd.m_DataSize), sample["byteOffset"])
                ex, ey, ez = sample["expected"]
                assert abs(rx - ex) < 1e-5 and abs(ry - ey) < 1e-5 and abs(rz - ez) < 1e-5, (
                    f"Patched vertex mismatch on '{go_name}'[{sample['vertexIndex']}]: "
                    f"got ({rx},{ry},{rz}) expected ({ex},{ey},{ez})"
                )

            mesh_verifications[go_name] = {
                "valid": True,
                "vertexCount": int(vd.m_VertexCount),
                "modifiedVertexCount": orig_rep["modifiedVertexCount"],
                "blendShapeChannels": r_shape_ch,
                "blendShapeVertices": r_shape_v,
                "aabbVerified": True,
            }

        checks["unity3d"] = {
            "valid": True,
            "file": u3d_files[0],
            "bytes": len(raw_u3d),
            "header": "UnityFS",
            "containerAssets": found_stems,
            "prefabMeshCount": len(reloaded_meshes),
            "patchedMeshes": mesh_verifications,
        }

    return checks


def run_build(
    koikatsu_dir,
    donor_bundle,
    donor_head_id,
    deltas_json,
    head_id,
    display_name,
    guid,
    author,
    version,
    output_zipmod,
    deploy_to_mods=False,
    overwrite=True,
    mods_dir="",
    donor_meta_override=None,
):
    if not koikatsu_dir or not os.path.isdir(koikatsu_dir):
        raise ValueError(f"Valid --koikatsu-dir is required, got: {koikatsu_dir!r}")

    head_id = int(head_id)
    donor_head_id = int(donor_head_id)
    display_name = (display_name or "").strip()
    guid = (guid or "").strip()
    author = (author or "KoikatsuMCP").strip()
    version = (version or "1.0.0").strip()
    if not display_name:
        raise ValueError("--display-name is required.")
    if not guid:
        raise ValueError("--guid is required.")
    if not output_zipmod:
        raise ValueError("--output-zipmod is required.")

    donor_path, donor_meta = _resolve_donor_metadata(
        koikatsu_dir, donor_bundle, donor_head_id, explicit_meta=donor_meta_override
    )
    deltas_normalized = _load_deltas_map(deltas_json)
    if not deltas_normalized:
        raise ValueError("Deltas JSON contains no mesh entries to patch.")

    slug = sanitize_slug(display_name)
    ab_rel = f"chara/kkmcp/bo_head_{head_id}_{slug}.unity3d"
    csv_rel = f"abdata/list/characustom/kkmcp_bo_head_{head_id}_{slug}.csv"

    bundle_bytes, new_names, renamed_assets, patched_reports = patch_donor_head_bundle(
        donor_path, donor_meta, deltas_normalized, head_id, slug, ab_rel
    )

    manifest_xml = build_head_manifest_xml(
        guid=guid,
        name=display_name,
        version=version,
        author=author,
        description=f"Custom sculpted Koikatsu head (donor bo_head #{donor_head_id}) built by KoikatsuMCP.",
    )
    csv_bytes = build_bo_head_csv(head_id, display_name, ab_rel, new_names, donor_meta)

    output_path = os.path.abspath(output_zipmod)
    os.makedirs(os.path.dirname(output_path), exist_ok=True)
    with zipfile.ZipFile(output_path, "w") as z:
        z.writestr("manifest.xml", manifest_xml.encode("utf-8"), compress_type=zipfile.ZIP_DEFLATED)
        z.writestr(csv_rel, csv_bytes, compress_type=zipfile.ZIP_DEFLATED)
        # Store already-LZ4-compressed .unity3d uncompressed per Sideloader best practice
        z.writestr("abdata/" + ab_rel, bundle_bytes, compress_type=zipfile.ZIP_STORED)

    validation = validate_head_zipmod(output_path, head_id, new_names, patched_reports)

    deployed_path = ""
    overwritten = False
    if deploy_to_mods:
        target_mods_dir = (mods_dir or os.path.join(koikatsu_dir, "mods")).strip()
        base_name = os.path.basename(output_path)
        if not base_name.lower().endswith(".zipmod"):
            raise ValueError(f"Deploy target must end with .zipmod, got: {base_name}")
        os.makedirs(target_mods_dir, exist_ok=True)
        deployed_path = os.path.abspath(os.path.join(target_mods_dir, base_name))
        if os.path.dirname(deployed_path).lower() != os.path.abspath(target_mods_dir).lower():
            raise PermissionError("Deployment must stay directly inside top-level mods/ directory.")
        overwritten = os.path.isfile(deployed_path)
        if overwritten and not overwrite:
            raise FileExistsError(f"Target .zipmod already exists and overwrite=false: {deployed_path}")
        shutil.copy2(output_path, deployed_path)

    # Strip internal sampleCheck helper field from public report
    public_reports = {}
    for k, rep in patched_reports.items():
        clean = dict(rep)
        clean.pop("sampleCheck", None)
        public_reports[k] = clean

    return {
        "ok": True,
        "backend": "unitypy_donor_head_inplace",
        "donorBundle": donor_path,
        "donorHeadId": donor_head_id,
        "headId": head_id,
        "categoryNo": BO_HEAD_CAT_NO,
        "displayName": display_name,
        "guid": guid,
        "author": author,
        "version": version,
        "mainData": new_names["main_data"],
        "bundlePathInZipmod": "abdata/" + ab_rel,
        "csvPathInZipmod": csv_rel,
        "patchedMeshCount": len(public_reports),
        "patchedMeshes": public_reports,
        "renamedAssets": renamed_assets,
        "outputZipmodPath": output_path,
        "zipmodBytes": os.path.getsize(output_path),
        "validation": validation,
        "deployedToMods": deploy_to_mods,
        "deployedPath": deployed_path,
        "overwritten": overwritten,
        "restartRequired": deploy_to_mods,
        "notice": (
            "Deployed custom head .zipmod to mods/. Restart Koikatsu (Koikatu.exe) so Sideloader registers the new head."
            if deploy_to_mods
            else "Built & validated custom head .zipmod. Copy to mods/ (or pass deploy_to_mods=true) and restart Koikatsu to select it in CharaMaker."
        ),
    }


def main():
    parser = argparse.ArgumentParser(
        description="Build & validate a custom Koikatsu head Sideloader .zipmod via lossless in-place vertex delta patching."
    )
    parser.add_argument("--koikatsu-dir", required=True, help="Koikatsu game root directory")
    parser.add_argument("--donor-bundle", default="", help="Absolute path to donor head .unity3d bundle")
    parser.add_argument("--donor-head-id", type=int, default=0, help="Donor bo_head ID (default: 0)")
    parser.add_argument("--deltas-json", required=True, help="JSON path mapping mesh names to vertex deltas")
    parser.add_argument("--head-id", type=int, required=True, help="New head ID (recommended >= 900)")
    parser.add_argument("--display-name", required=True, help="Display name shown in CharaMaker")
    parser.add_argument("--guid", required=True, help="Unique Sideloader manifest GUID")
    parser.add_argument("--author", default="KoikatsuMCP", help="Manifest author")
    parser.add_argument("--version", default="1.0.0", help="Manifest version")
    parser.add_argument("--output-zipmod", required=True, help="Destination .zipmod path")
    parser.add_argument("--deploy-to-mods", action="store_true", help="Copy output .zipmod to top-level mods/")
    parser.add_argument("--no-overwrite", action="store_true", help="Fail if target .zipmod already exists in mods/")
    parser.add_argument("--mods-dir", default="", help="Optional explicit mods/ directory")
    parser.add_argument("--donor-meta-json", default="", help="Optional JSON string/file overriding donor asset names")

    args = parser.parse_args()

    donor_meta_override = None
    if args.donor_meta_json:
        if os.path.isfile(args.donor_meta_json):
            with open(args.donor_meta_json, "r", encoding="utf-8") as f:
                donor_meta_override = json.load(f)
        else:
            donor_meta_override = json.loads(args.donor_meta_json)

    res = run_build(
        koikatsu_dir=args.koikatsu_dir,
        donor_bundle=args.donor_bundle,
        donor_head_id=args.donor_head_id,
        deltas_json=args.deltas_json,
        head_id=args.head_id,
        display_name=args.display_name,
        guid=args.guid,
        author=args.author,
        version=args.version,
        output_zipmod=args.output_zipmod,
        deploy_to_mods=args.deploy_to_mods,
        overwrite=not args.no_overwrite,
        mods_dir=args.mods_dir,
        donor_meta_override=donor_meta_override,
    )
    print(json.dumps(res, ensure_ascii=False))


if __name__ == "__main__":
    main()
