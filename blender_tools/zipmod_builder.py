"""
Koikatsu Sideloader .zipmod Builder & Integrity Validator.

Uses the UnityPy template patcher backend against genuine vanilla Unity 5.6.2f1
Koikatsu abdata .unity3d templates:
  - Traverses the chosen prefab's Transform hierarchy to patch its actual linked Mesh
    (Position/Normal/Tangent/UV0/UV1 vertex streams, uint16 IndexBuffer, SubMesh,
    LocalAABB, and BoneWeights m_Skin).
  - Lazily imports Pillow and patches the prefab Material's linked Texture2D only when
    a texture is supplied.
  - Updates the AssetBundle container key and prefab root GameObject name to match
    the generated CSV MainData.
  - Generates official Sideloader manifest.xml and Koikatsu list/characustom/*.csv.
  - Runs full structural + UnityPy prefab-level reload integrity checks on the output .zipmod.
"""

import argparse
import csv
import glob
import io
import json
import math
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile


def _require_unitypy():
    try:
        import UnityPy  # noqa: F401
        return UnityPy
    except ImportError as exc:
        req_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "requirements.txt")
        raise RuntimeError(
            f"MISSING_DEPENDENCY: UnityPy is required to build .zipmod packages. "
            f'Install dependencies with: pip install -r "{req_path}"'
        ) from exc


def _require_pil_image():
    try:
        from PIL import Image
        return Image
    except ImportError as exc:
        req_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "requirements.txt")
        raise RuntimeError(
            f"MISSING_DEPENDENCY: Pillow (PIL) is required to patch Texture2D images. "
            f'Install dependencies with: pip install -r "{req_path}"'
        ) from exc


# Verified directly against vanilla Koikatsu abdata/list/characustom/00.unity3d
PART_SPECS = {
    "bo_hair_b": {
        "cat_no": 101,
        "list_ref": "Assets/Illusion/assetbundle/chara/list/characustom/00/bo_hair_b_00.bytes",
        "headers": ["ID", "Kind", "Possess", "Name", "MainManifest", "MainAB", "MainData", "SetHair", "ThumbAB", "ThumbTex"],
        "template_kind": "hair",
        "default_parent": "",
    },
    "bo_hair_f": {
        "cat_no": 102,
        "list_ref": "Assets/Illusion/assetbundle/chara/list/characustom/00/bo_hair_f_00.bytes",
        "headers": ["ID", "Kind", "Possess", "Name", "MainManifest", "MainAB", "MainData", "ThumbAB", "ThumbTex"],
        "template_kind": "hair",
        "default_parent": "",
    },
    "bo_hair_s": {
        "cat_no": 103,
        "list_ref": "Assets/Illusion/assetbundle/chara/list/characustom/00/bo_hair_s_00.bytes",
        "headers": ["ID", "Kind", "Possess", "Name", "MainManifest", "MainAB", "MainData", "ThumbAB", "ThumbTex"],
        "template_kind": "hair",
        "default_parent": "",
    },
    "bo_hair_o": {
        "cat_no": 104,
        "list_ref": "Assets/Illusion/assetbundle/chara/list/characustom/00/bo_hair_o_00.bytes",
        "headers": ["ID", "Kind", "Possess", "Name", "MainManifest", "MainAB", "MainData", "ThumbAB", "ThumbTex"],
        "template_kind": "hair",
        "default_parent": "",
    },
    "ao_hair": {
        "cat_no": 121,
        "list_ref": "Assets/Illusion/assetbundle/chara/list/characustom/00/ao_hair_00.bytes",
        "headers": ["ID", "Kind", "Possess", "Name", "MainManifest", "MainAB", "MainData", "Parent", "ThumbAB", "ThumbTex"],
        "template_kind": "accessory",
        "default_parent": "a_n_hair_pin",
    },
    "ao_head": {
        "cat_no": 122,
        "list_ref": "Assets/Illusion/assetbundle/chara/list/characustom/00/ao_head_00.bytes",
        "headers": ["ID", "Kind", "Possess", "Name", "MainManifest", "MainAB", "MainData", "Parent", "HideHair", "ThumbAB", "ThumbTex"],
        "template_kind": "accessory",
        "default_parent": "a_n_headtop",
    },
}


def sanitize_slug(text):
    slug = re.sub(r"[^a-zA-Z0-9_]+", "_", (text or "").strip()).strip("_").lower()
    return slug or "custom_part"


def _blender_version_key(exe_path):
    parent = os.path.basename(os.path.dirname(exe_path))
    m = re.search(r"(\d+)(?:\.(\d+))?(?:\.(\d+))?", parent)
    if m:
        return tuple(int(g or 0) for g in m.groups())
    return (0, 0, 0)


def find_blender_exe(explicit_path=None):
    """Locates blender.exe via explicit path, PATH, Program Files, or Windows Registry."""
    if explicit_path:
        cleaned = explicit_path.strip().strip('"')
        if cleaned and os.path.isfile(cleaned):
            return os.path.abspath(cleaned)

    from_path = shutil.which("blender")
    if from_path and os.path.isfile(from_path):
        return os.path.abspath(from_path)

    candidates = []
    seen = set()

    def _add(p):
        if p and os.path.isfile(p):
            norm = os.path.abspath(p)
            key = norm.lower()
            if key not in seen:
                seen.add(key)
                candidates.append(norm)

    for pattern in (
        r"C:\Program Files\Blender Foundation\Blender *\blender.exe",
        os.path.join(os.environ.get("ProgramW6432", r"C:\Program Files"), "Blender Foundation", "Blender *", "blender.exe"),
    ):
        for hit in glob.glob(pattern):
            _add(hit)

    if sys.platform == "win32":
        try:
            import winreg

            uninstall_paths = (
                (winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                (winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                (winreg.HKEY_CURRENT_USER, r"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            )
            for hive, sub_path in uninstall_paths:
                try:
                    with winreg.OpenKey(hive, sub_path) as root_key:
                        idx = 0
                        while True:
                            try:
                                name = winreg.EnumKey(root_key, idx)
                                idx += 1
                            except OSError:
                                break
                            try:
                                with winreg.OpenKey(root_key, name) as app_key:
                                    disp, _ = winreg.QueryValueEx(app_key, "DisplayName")
                                    if "blender" not in str(disp).lower():
                                        continue
                                    inst, _ = winreg.QueryValueEx(app_key, "InstallLocation")
                                    _add(os.path.join(str(inst).strip().strip('"'), "blender.exe"))
                            except OSError:
                                pass
                except OSError:
                    pass

            try:
                with winreg.OpenKey(winreg.HKEY_CLASSES_ROOT, r"blendfile\shell\open\command") as cmd_key:
                    cmd, _ = winreg.QueryValueEx(cmd_key, "")
                    m = re.search(r'"([^"]*blender\.exe)"', str(cmd), re.IGNORECASE)
                    if m:
                        _add(m.group(1))
            except OSError:
                pass
        except ImportError:
            pass

    if not candidates:
        return None
    candidates.sort(key=_blender_version_key, reverse=True)
    return candidates[0]


def load_mesh_geometry(mesh_path, blender_exe=None):
    """Loads vertices, normals, uvs, triangles from .json, .obj, or .fbx."""
    if not os.path.isfile(mesh_path):
        raise FileNotFoundError(f"Mesh input file not found: {mesh_path}")

    ext = os.path.splitext(mesh_path)[1].lower()
    if ext == ".json":
        with open(mesh_path, "r", encoding="utf-8") as f:
            data = json.load(f)
        verts = [tuple(map(float, v[:3])) for v in data["vertices"]]
        tris = [int(i) for i in data["triangles"]]
        norms = [tuple(map(float, n[:3])) for n in data.get("normals", [])]
        uvs = [tuple(map(float, u[:2])) for u in data.get("uv", [])]
        return normalize_geometry(verts, norms, uvs, tris)

    if ext == ".obj":
        return parse_obj(mesh_path)

    if ext == ".fbx":
        resolved_blender = find_blender_exe(blender_exe)
        if resolved_blender:
            with tempfile.TemporaryDirectory() as tmpdir:
                script = (
                    "import bpy, sys\n"
                    "bpy.ops.wm.read_factory_settings(use_empty=True)\n"
                    f"bpy.ops.import_scene.fbx(filepath={mesh_path!r})\n"
                    "meshes = [o for o in bpy.data.objects if o.type == 'MESH']\n"
                    "if not meshes: raise RuntimeError('No mesh in FBX')\n"
                    "bpy.context.view_layer.objects.active = meshes[0]\n"
                    f"sys.path.insert(0, {os.path.dirname(os.path.abspath(__file__))!r})\n"
                    "import export_kk_part\n"
                    f"export_kk_part.export_part(meshes[0].name, {tmpdir!r}, 'fbx_tmp', None, False)\n"
                )
                py_path = os.path.join(tmpdir, "conv.py")
                with open(py_path, "w", encoding="utf-8") as f:
                    f.write(script)
                proc = subprocess.run(
                    [resolved_blender, "--background", "--python", py_path],
                    capture_output=True,
                    text=True,
                    timeout=60,
                )
                jpath = os.path.join(tmpdir, "fbx_tmp_preview.json")
                if proc.returncode == 0 and os.path.isfile(jpath):
                    return load_mesh_geometry(jpath)
        return parse_ascii_fbx(mesh_path)

    raise ValueError(f"Unsupported mesh extension '{ext}'. Use .json, .obj, or .fbx.")


def parse_obj(path):
    raw_v, raw_vt, raw_vn = [], [], []
    out_v, out_vt, out_vn, out_tris = [], [], [], []
    dedup = {}
    with open(path, "r", encoding="utf-8", errors="replace") as f:
        for raw in f:
            line = raw.strip()
            if not line or line.startswith("#"):
                continue
            parts = line.split()
            if parts[0] == "v" and len(parts) >= 4:
                raw_v.append((float(parts[1]), float(parts[2]), float(parts[3])))
            elif parts[0] == "vt" and len(parts) >= 3:
                raw_vt.append((float(parts[1]), float(parts[2])))
            elif parts[0] == "vn" and len(parts) >= 4:
                raw_vn.append((float(parts[1]), float(parts[2]), float(parts[3])))
            elif parts[0] == "f" and len(parts) >= 4:
                poly = []
                for tok in parts[1:]:
                    idx = dedup.get(tok)
                    if idx is None:
                        comps = tok.split("/")
                        vi = int(comps[0])
                        vi = vi - 1 if vi > 0 else len(raw_v) + vi
                        ti = int(comps[1]) if len(comps) > 1 and comps[1] else None
                        if ti is not None:
                            ti = ti - 1 if ti > 0 else len(raw_vt) + ti
                        ni = int(comps[2]) if len(comps) > 2 and comps[2] else None
                        if ni is not None:
                            ni = ni - 1 if ni > 0 else len(raw_vn) + ni
                        idx = len(out_v)
                        dedup[tok] = idx
                        out_v.append(raw_v[vi])
                        out_vt.append(raw_vt[ti] if (ti is not None and 0 <= ti < len(raw_vt)) else (0.0, 0.0))
                        out_vn.append(raw_vn[ni] if (ni is not None and 0 <= ni < len(raw_vn)) else (0.0, 1.0, 0.0))
                    poly.append(idx)
                for i in range(1, len(poly) - 1):
                    out_tris.extend([poly[0], poly[i], poly[i + 1]])
    return normalize_geometry(out_v, out_vn, out_vt, out_tris)


def parse_ascii_fbx(path):
    with open(path, "rb") as f:
        head = f.read(32)
    if head.startswith(b"Kaydara FBX Binary"):
        raise RuntimeError(
            "Binary FBX requires Blender (configure [Blender] BlenderExePath or install Blender) "
            "or exporting lightweight .json/.obj via blender_tools/export_kk_part.py."
        )
    with open(path, "r", encoding="utf-8", errors="replace") as f:
        text = f.read()
    vm = re.search(r"Vertices:\s*\*\d+\s*\{\s*a:\s*([0-9eE.,+\-\s]+)\}", text)
    pm = re.search(r"PolygonVertexIndex:\s*\*\d+\s*\{\s*a:\s*([0-9,+\-\s]+)\}", text)
    if not vm or not pm:
        raise ValueError("Could not locate Vertices/PolygonVertexIndex blocks in ASCII FBX.")
    nums = [float(x) for x in vm.group(1).replace("\n", "").split(",") if x.strip()]
    verts = [(nums[i], nums[i + 1], nums[i + 2]) for i in range(0, len(nums) - 2, 3)]
    raw_idx = [int(x) for x in pm.group(1).replace("\n", "").split(",") if x.strip()]
    tris = []
    poly = []
    for idx in raw_idx:
        if idx < 0:
            poly.append((-idx) - 1)
            for i in range(1, len(poly) - 1):
                tris.extend([poly[0], poly[i], poly[i + 1]])
            poly = []
        else:
            poly.append(idx)
    return normalize_geometry(verts, [], [], tris)


def normalize_geometry(verts, norms, uvs, tris):
    if not verts or not tris:
        raise ValueError("Mesh geometry is empty (0 vertices or 0 triangles).")
    if len(verts) > 65535:
        raise ValueError(f"Unity 5.6 uint16 IndexBuffer limit exceeded: {len(verts)} vertices (max 65535).")
    vcount = len(verts)
    if len(uvs) != vcount:
        uvs = [(0.0, 0.0)] * vcount
    if len(norms) != vcount:
        acc = [[0.0, 0.0, 0.0] for _ in range(vcount)]
        for i in range(0, len(tris) - 2, 3):
            a, b, c = tris[i], tris[i + 1], tris[i + 2]
            va, vb, vc = verts[a], verts[b], verts[c]
            ux, uy, uz = vb[0] - va[0], vb[1] - va[1], vb[2] - va[2]
            wx, wy, wz = vc[0] - va[0], vc[1] - va[1], vc[2] - va[2]
            nx = uy * wz - uz * wy
            ny = uz * wx - ux * wz
            nz = ux * wy - uy * wx
            for idx in (a, b, c):
                acc[idx][0] += nx
                acc[idx][1] += ny
                acc[idx][2] += nz
        norms = []
        for nx, ny, nz in acc:
            l = math.sqrt(nx * nx + ny * ny + nz * nz)
            norms.append((nx / l, ny / l, nz / l) if l > 1e-8 else (0.0, 1.0, 0.0))
    return verts, norms, uvs, tris


def resolve_template_bundle(koikatsu_dir, template_kind, part_type=None):
    """Resolves genuine vanilla Koikatsu abdata/chara/*.unity3d templates (no third-party modpack dependency)."""
    ab_chara = os.path.join(koikatsu_dir, "abdata", "chara")
    if template_kind == "hair":
        candidates = [
            os.path.join(ab_chara, "bo_hair_o_00.unity3d"),
            os.path.join(ab_chara, "bo_hair_s_00.unity3d"),
            os.path.join(ab_chara, "bo_hair_f_00.unity3d"),
            os.path.join(ab_chara, "bo_hair_b_00.unity3d"),
        ]
    else:
        if part_type == "ao_hair":
            candidates = [
                os.path.join(ab_chara, "ao_hair_00.unity3d"),
                os.path.join(ab_chara, "ao_head_00.unity3d"),
            ]
        else:
            candidates = [
                os.path.join(ab_chara, "ao_head_00.unity3d"),
                os.path.join(ab_chara, "ao_hair_00.unity3d"),
            ]

    for c in candidates:
        if os.path.isfile(c):
            with open(c, "rb") as f:
                return f.read(), c

    raise FileNotFoundError(
        f"No vanilla Unity 5.6.2f1 template .unity3d found for '{template_kind}' under {ab_chara}"
    )


def pack_unity56_vertex_data(channels, verts, norms, uvs):
    """Packs vertices cleanly into Unity 5.6.2f1 m_VertexData multi-stream layout."""
    vcount = len(verts)
    active = [(i, ch) for i, ch in enumerate(channels) if ch.dimension > 0]
    stream_ids = sorted(set(ch.stream for _, ch in active))

    stream_strides = {}
    for s in stream_ids:
        max_end = 0
        for _, ch in active:
            if ch.stream != s:
                continue
            elem_size = 4 if ch.format == 0 else (2 if ch.format in (1, 10) else 1)
            end = ch.offset + ch.dimension * elem_size
            if end > max_end:
                max_end = end
        stream_strides[s] = max_end

    out = bytearray()
    for s in stream_ids:
        stride = stream_strides[s]
        stream_buf = bytearray(vcount * stride)
        s_channels = [(i, ch) for i, ch in active if ch.stream == s]
        for vi in range(vcount):
            base = vi * stride
            vx, vy, vz = verts[vi]
            nx, ny, nz = norms[vi]
            u, v = uvs[vi]
            for ch_idx, ch in s_channels:
                off = base + ch.offset
                if ch_idx == 0:  # Position (float3)
                    struct.pack_into("<3f", stream_buf, off, vx, vy, vz)
                elif ch_idx == 1:  # Normal (float3)
                    struct.pack_into("<3f", stream_buf, off, nx, ny, nz)
                elif ch_idx == 2:  # Color (rgba8 or float4)
                    if ch.format == 2:
                        struct.pack_into("<4B", stream_buf, off, 255, 255, 255, 255)
                    elif ch.dimension == 4:
                        struct.pack_into("<4f", stream_buf, off, 1.0, 1.0, 1.0, 1.0)
                elif ch_idx in (3, 4, 5, 6):  # UV0..UV3 (float2)
                    struct.pack_into("<2f", stream_buf, off, u, v)
                elif ch_idx == 7:  # Tangent (float4)
                    struct.pack_into("<4f", stream_buf, off, 1.0, 0.0, 0.0, 1.0)
        out.extend(stream_buf)
        if len(stream_ids) > 1 and (len(out) % 16) != 0 and s != stream_ids[-1]:
            out.extend(b"\x00" * (16 - (len(out) % 16)))

    return bytes(out)


def _collect_prefab_assets(by_id, root_go_pid):
    """Walks a prefab GameObject's Transform hierarchy to collect its linked Mesh and Texture2D path_ids."""
    queue = [root_go_pid]
    seen = set()
    mesh_pids = []
    mat_pids = []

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
            cid = getattr(cptr, "path_id", 0)
            cobj = by_id.get(cid)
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
            elif ct in ("MeshFilter", "SkinnedMeshRenderer"):
                comp = cobj.read()
                mp = getattr(comp, "m_Mesh", None)
                if mp and mp.path_id in by_id and mp.path_id not in mesh_pids:
                    mesh_pids.append(mp.path_id)
                if ct == "SkinnedMeshRenderer":
                    for mptr in getattr(comp, "m_Materials", []) or []:
                        if mptr and mptr.path_id in by_id and mptr.path_id not in mat_pids:
                            mat_pids.append(mptr.path_id)
            elif ct == "MeshRenderer":
                comp = cobj.read()
                for mptr in getattr(comp, "m_Materials", []) or []:
                    if mptr and mptr.path_id in by_id and mptr.path_id not in mat_pids:
                        mat_pids.append(mptr.path_id)

    tex_entries = []
    for mid in mat_pids:
        mobj = by_id.get(mid)
        if not mobj or mobj.type.name != "Material":
            continue
        mat = mobj.read()
        sp = getattr(mat, "m_SavedProperties", None)
        if sp:
            for tname, tenv in getattr(sp, "m_TexEnvs", []) or []:
                tptr = getattr(tenv, "m_Texture", None)
                if tptr and tptr.path_id in by_id:
                    tobj = by_id[tptr.path_id]
                    if tobj.type.name == "Texture2D":
                        tex_entries.append((tname, tptr.path_id))

    return mesh_pids, tex_entries


def _select_template_prefab(ab, by_id, want_main_tex):
    """Selects the cleanest GameObject container entry with linked Mesh (preferring single-mesh + _MainTex)."""
    best = None
    best_score = -1

    for idx, (cname, asset_info) in enumerate(ab.m_Container):
        pid = asset_info.asset.path_id
        obj = by_id.get(pid)
        if not obj or obj.type.name != "GameObject":
            continue
        mesh_pids, tex_entries = _collect_prefab_assets(by_id, pid)
        if not mesh_pids:
            continue

        # Score: prefer non-low LOD, single-mesh prefabs, and prefabs with _MainTex when texture is supplied
        score = 10
        if len(mesh_pids) == 1:
            score += 50
        if not cname.lower().endswith("_low.prefab"):
            score += 20
        has_main_tex = any(tname in ("_MainTex", "MainTex") for tname, _ in tex_entries)
        if want_main_tex and has_main_tex:
            score += 30
        elif tex_entries:
            score += 5

        if score > best_score:
            best_score = score
            best = (idx, pid, mesh_pids, tex_entries)

    return best


def patch_unity3d_bundle(template_bytes, asset_name, bundle_ab_path, verts, norms, uvs, tris, main_tex_path):
    UnityPy = _require_unitypy()
    env = UnityPy.load(template_bytes)
    by_id = {o.path_id: o for o in env.objects}

    xs = [v[0] for v in verts]
    ys = [v[1] for v in verts]
    zs = [v[2] for v in verts]
    cx, cy, cz = (min(xs) + max(xs)) * 0.5, (min(ys) + max(ys)) * 0.5, (min(zs) + max(zs)) * 0.5
    ex, ey, ez = (max(xs) - min(xs)) * 0.5, (max(ys) - min(ys)) * 0.5, (max(zs) - min(zs)) * 0.5

    patched_meshes = 0
    patched_textures = 0
    prefab_path_id = None
    target_mesh_pid = None
    target_tex_pid = None
    want_tex = bool(main_tex_path and os.path.isfile(main_tex_path))

    for obj in env.objects:
        if obj.type.name == "AssetBundle":
            ab = obj.read()
            ab.m_Name = bundle_ab_path
            selected = _select_template_prefab(ab, by_id, want_tex)
            if selected is not None:
                chosen_idx, prefab_path_id, mesh_pids, tex_entries = selected
                target_mesh_pid = mesh_pids[0]
                for tname, tpid in tex_entries:
                    if tname in ("_MainTex", "MainTex"):
                        target_tex_pid = tpid
                        break
                if target_tex_pid is None and tex_entries:
                    target_tex_pid = tex_entries[0][1]
                _, old_info = ab.m_Container[chosen_idx]
                ab.m_Container[chosen_idx] = (asset_name, old_info)
            ab.save()
            break

    if prefab_path_id is not None and prefab_path_id in by_id:
        go = by_id[prefab_path_id].read()
        go.m_Name = asset_name
        go.save()

    # Patch the prefab's actual linked Mesh (fallback to first Mesh only if template had no GameObject link)
    mesh_obj = by_id.get(target_mesh_pid) if target_mesh_pid is not None else None
    if mesh_obj is None:
        mesh_obj = next((o for o in env.objects if o.type.name == "Mesh"), None)

    idx_bytes = struct.pack(f"<{len(tris)}H", *tris)
    if mesh_obj is not None:
        mesh = mesh_obj.read()
        mesh.m_Name = asset_name + "_mesh"
        vd = mesh.m_VertexData
        vd.m_VertexCount = len(verts)
        vd.m_DataSize = pack_unity56_vertex_data(vd.m_Channels, verts, norms, uvs)
        mesh.m_IndexBuffer = idx_bytes
        if mesh.m_SubMeshes:
            sm = mesh.m_SubMeshes[0]
            sm.firstByte = 0
            sm.indexCount = len(tris)
            sm.firstVertex = 0
            sm.vertexCount = len(verts)
            sm.localAABB.m_Center.x, sm.localAABB.m_Center.y, sm.localAABB.m_Center.z = cx, cy, cz
            sm.localAABB.m_Extent.x, sm.localAABB.m_Extent.y, sm.localAABB.m_Extent.z = ex, ey, ez
            mesh.m_SubMeshes = [sm]
        mesh.m_LocalAABB.m_Center.x, mesh.m_LocalAABB.m_Center.y, mesh.m_LocalAABB.m_Center.z = cx, cy, cz
        mesh.m_LocalAABB.m_Extent.x, mesh.m_LocalAABB.m_Extent.y, mesh.m_LocalAABB.m_Extent.z = ex, ey, ez

        if hasattr(mesh, "m_Skin") and mesh.m_Skin:
            sample_bw = mesh.m_Skin[0]
            bw_cls = type(sample_bw)
            new_skin = []
            for _ in range(len(verts)):
                bw = (
                    bw_cls(
                        weight_0_=1.0, weight_1_=0.0, weight_2_=0.0, weight_3_=0.0,
                        boneIndex_0_=0, boneIndex_1_=0, boneIndex_2_=0, boneIndex_3_=0,
                    )
                    if hasattr(sample_bw, "weight_0_")
                    else sample_bw
                )
                new_skin.append(bw)
            mesh.m_Skin = new_skin

        mesh.save()
        patched_meshes = 1

    # Lazily import Pillow and patch linked Texture2D only when a texture image is supplied
    if want_tex:
        Image = _require_pil_image()
        tex_obj = by_id.get(target_tex_pid) if target_tex_pid is not None else None
        if tex_obj is None:
            tex_obj = next((o for o in env.objects if o.type.name == "Texture2D"), None)
        if tex_obj is not None:
            pil_img = Image.open(main_tex_path).convert("RGBA")
            tex = tex_obj.read()
            tex.image = pil_img
            tex.save()
            patched_textures = 1

    if patched_meshes == 0:
        raise RuntimeError("Template .unity3d contained no Mesh objects to patch.")

    bundle_bytes = env.file.save(packer="lz4")
    return bundle_bytes, patched_meshes, patched_textures


def build_manifest_xml(guid, name, version, author, description):
    root = ET.Element("manifest", {"schema-ver": "1"})
    ET.SubElement(root, "guid").text = guid
    ET.SubElement(root, "name").text = name
    ET.SubElement(root, "version").text = version
    ET.SubElement(root, "author").text = author
    ET.SubElement(root, "description").text = description
    buf = io.BytesIO()
    ET.ElementTree(root).write(buf, encoding="utf-8", xml_declaration=True)
    return buf.getvalue().decode("utf-8")


def build_characustom_csv(part_type, part_id, display_name, ab_path, asset_name, parent_bone):
    spec = PART_SPECS[part_type]
    headers = spec["headers"]
    ncols = len(headers)

    out = io.StringIO()
    writer = csv.writer(out, lineterminator="\r\n")

    def pad_row(first_val):
        return [first_val] + [""] * (ncols - 1)

    writer.writerow(pad_row(str(spec["cat_no"])))
    writer.writerow(pad_row("0"))
    writer.writerow(pad_row(spec["list_ref"]))
    writer.writerow(headers)

    row_map = {
        "ID": str(part_id),
        "Kind": "0",
        "Possess": "1",
        "Name": display_name,
        "MainManifest": "abdata",
        "MainAB": ab_path,
        "MainData": asset_name,
        "Parent": parent_bone or spec["default_parent"],
        "HideHair": "0",
        "SetHair": "0",
        "ThumbAB": "",
        "ThumbTex": "",
    }
    writer.writerow([row_map[h] for h in headers])
    return out.getvalue().encode("utf-8")


def validate_zipmod(zipmod_path, expected_part_type, expected_asset_name, expected_vcount):
    UnityPy = _require_unitypy()
    checks = {}
    with zipfile.ZipFile(zipmod_path, "r") as z:
        names = z.namelist()
        if "manifest.xml" not in names:
            raise AssertionError("Missing manifest.xml in .zipmod")

        # 1. Validate manifest.xml
        m_root = ET.fromstring(z.read("manifest.xml"))
        guid = (m_root.findtext("guid") or "").strip()
        mname = (m_root.findtext("name") or "").strip()
        mver = (m_root.findtext("version") or "").strip()
        assert guid and mname and mver, "manifest.xml missing guid/name/version"
        checks["manifest"] = {"valid": True, "guid": guid, "name": mname, "version": mver}

        # 2. Validate CSV
        csv_files = [n for n in names if n.startswith("abdata/list/characustom/") and n.endswith(".csv")]
        assert len(csv_files) == 1, f"Expected 1 CSV in zipmod, found {csv_files}"
        csv_text = z.read(csv_files[0]).decode("utf-8-sig")
        rows = list(csv.reader(io.StringIO(csv_text)))
        expected_headers = PART_SPECS[expected_part_type]["headers"]
        assert len(rows) >= 5, f"CSV too short ({len(rows)} rows)"
        assert int(rows[0][0]) == PART_SPECS[expected_part_type]["cat_no"], "CSV category mismatch"
        assert rows[3] == expected_headers, f"CSV header mismatch: {rows[3]} vs {expected_headers}"
        seen_ids = set()
        for r in rows[4:]:
            assert len(r) == len(expected_headers), f"CSV column count mismatch: {len(r)} vs {len(expected_headers)}"
            rid = r[0].strip()
            assert rid.isdigit() and rid not in seen_ids, f"Invalid or duplicate CSV ID: {rid}"
            seen_ids.add(rid)
        checks["csv"] = {"valid": True, "file": csv_files[0], "columns": len(expected_headers), "rows": len(rows) - 4}

        # 3. Validate .unity3d header + UnityPy reload + linked prefab Mesh vertexCount
        u3d_files = [n for n in names if n.endswith(".unity3d")]
        assert len(u3d_files) == 1, f"Expected 1 .unity3d in zipmod, found {u3d_files}"
        raw_u3d = z.read(u3d_files[0])
        assert len(raw_u3d) > 64, "Empty or truncated .unity3d bundle"
        assert raw_u3d[:7] == b"UnityFS", f"Invalid .unity3d header: {raw_u3d[:16]!r}"

        env = UnityPy.load(raw_u3d)
        by_id = {o.path_id: o for o in env.objects}
        container_map = {}
        for obj in env.objects:
            if obj.type.name == "AssetBundle":
                ab = obj.read()
                container_map = {k: info.asset.path_id for k, info in ab.m_Container}
                break

        assert expected_asset_name in container_map, (
            f"MainData '{expected_asset_name}' missing from AssetBundle container"
        )
        prefab_pid = container_map[expected_asset_name]
        linked_mesh_pids, _ = _collect_prefab_assets(by_id, prefab_pid)
        linked_vcounts = []
        for mpid in linked_mesh_pids:
            md = by_id[mpid].read()
            linked_vcounts.append(md.m_VertexData.m_VertexCount)

        assert expected_vcount in linked_vcounts, (
            f"Patched prefab '{expected_asset_name}' linked mesh vertexCount {expected_vcount} "
            f"not found in reloaded linked meshes {linked_vcounts}"
        )
        checks["unity3d"] = {
            "valid": True,
            "file": u3d_files[0],
            "bytes": len(raw_u3d),
            "header": "UnityFS",
            "containerAssetFound": True,
            "prefabLinkedMeshVertexCounts": linked_vcounts,
        }

    return checks


def resolve_main_texture(texture_paths):
    if not texture_paths:
        return None
    if isinstance(texture_paths, str):
        return texture_paths if os.path.isfile(texture_paths) else None
    if isinstance(texture_paths, dict):
        for k in ("MainTex", "_MainTex", "main", "albedo", "diffuse"):
            if k in texture_paths and texture_paths[k] and os.path.isfile(texture_paths[k]):
                return texture_paths[k]
        for v in texture_paths.values():
            if isinstance(v, str) and os.path.isfile(v):
                return v
    if isinstance(texture_paths, list):
        for v in texture_paths:
            if isinstance(v, str) and os.path.isfile(v):
                return v
    return None


def run_build(spec):
    part_type = spec["part_type"].strip().lower()
    if part_type not in PART_SPECS:
        raise ValueError(f"Unsupported part_type '{part_type}'. Expected one of {sorted(PART_SPECS.keys())}")

    koikatsu_dir = (spec.get("koikatsu_dir") or os.environ.get("KOIKATSU_DIR") or "").strip()
    if not koikatsu_dir or not os.path.isdir(koikatsu_dir):
        raise ValueError(
            "Valid 'koikatsu_dir' is required in spec JSON (or KOIKATSU_DIR environment variable)."
        )

    part_id = int(spec["part_id"])
    display_name = spec["display_name"].strip()
    manifest_guid = spec["manifest_guid"].strip()
    output_path = os.path.abspath(spec["output_zipmod_path"])
    mods_dir = (spec.get("mods_dir") or os.path.join(koikatsu_dir, "mods")).strip()
    deploy_to_mods = bool(spec.get("deploy_to_mods", False))
    overwrite = bool(spec.get("overwrite", True))
    author = spec.get("author") or "KoikatsuMCP"
    version = spec.get("version") or "1.0.0"
    parent_bone = (spec.get("parent_bone") or "").strip()
    blender_exe = (spec.get("blender_exe") or "").strip() or None

    verts, norms, uvs, tris = load_mesh_geometry(spec["mesh_path"], blender_exe=blender_exe)
    main_tex_path = resolve_main_texture(spec.get("texture_paths"))

    slug = sanitize_slug(display_name)
    asset_name = f"kk_{part_type}_{part_id}_{slug}"
    ab_rel = f"chara/kkmcp/{slug}_{part_id}.unity3d"
    csv_rel = f"abdata/list/characustom/kkmcp_{part_type}_{part_id}.csv"

    backend = "unitypy_template"

    template_bytes, template_src = resolve_template_bundle(
        koikatsu_dir, PART_SPECS[part_type]["template_kind"], part_type=part_type
    )
    bundle_bytes, patched_meshes, patched_textures = patch_unity3d_bundle(
        template_bytes, asset_name, ab_rel, verts, norms, uvs, tris, main_tex_path
    )

    manifest_xml = build_manifest_xml(
        manifest_guid,
        display_name,
        version,
        author,
        f"Auto-packaged {part_type} mod via KoikatsuMCP ({backend}).",
    )
    csv_bytes = build_characustom_csv(part_type, part_id, display_name, ab_rel, asset_name, parent_bone)

    os.makedirs(os.path.dirname(output_path), exist_ok=True)
    with zipfile.ZipFile(output_path, "w") as z:
        z.writestr("manifest.xml", manifest_xml.encode("utf-8"), compress_type=zipfile.ZIP_DEFLATED)
        z.writestr(csv_rel, csv_bytes, compress_type=zipfile.ZIP_DEFLATED)
        # Sideloader best practice: store .unity3d uncompressed inside ZIP (already LZ4 compressed)
        z.writestr("abdata/" + ab_rel, bundle_bytes, compress_type=zipfile.ZIP_STORED)

    validation = validate_zipmod(output_path, part_type, asset_name, len(verts))

    deployed_path = ""
    overwritten = False
    if deploy_to_mods:
        base_name = os.path.basename(output_path)
        if not base_name.lower().endswith(".zipmod"):
            raise ValueError(f"Deploy target must have .zipmod extension, got: {base_name}")
        os.makedirs(mods_dir, exist_ok=True)
        deployed_path = os.path.abspath(os.path.join(mods_dir, base_name))
        if os.path.dirname(deployed_path).lower() != os.path.abspath(mods_dir).lower():
            raise PermissionError("Deployment must stay directly inside top-level mods/ directory.")
        overwritten = os.path.isfile(deployed_path)
        if overwritten and not overwrite:
            raise FileExistsError(f"Target .zipmod already exists and overwrite=false: {deployed_path}")
        shutil.copy2(output_path, deployed_path)

    return {
        "ok": True,
        "backend": backend,
        "templateSource": template_src,
        "partType": part_type,
        "categoryNo": PART_SPECS[part_type]["cat_no"],
        "partId": part_id,
        "displayName": display_name,
        "assetName": asset_name,
        "bundlePathInZipmod": "abdata/" + ab_rel,
        "csvPathInZipmod": csv_rel,
        "vertexCount": len(verts),
        "triangleCount": len(tris) // 3,
        "patchedMeshes": patched_meshes,
        "patchedTextures": patched_textures,
        "outputZipmodPath": output_path,
        "zipmodBytes": os.path.getsize(output_path),
        "validation": validation,
        "deployedToMods": deploy_to_mods,
        "deployedPath": deployed_path,
        "overwritten": overwritten,
        "restartRequired": deploy_to_mods,
        "notice": (
            "Deployed to mods/. Restart Koikatsu (Koikatu.exe) so Sideloader registers the new .zipmod."
            if deploy_to_mods
            else "Built & validated .zipmod. Copy to mods/ (or pass deploy_to_mods=true) and restart Koikatsu to load formally."
        ),
    }


def main():
    parser = argparse.ArgumentParser(description="Build & validate Koikatsu Sideloader .zipmod")
    parser.add_argument("--spec", required=True, help="JSON spec file path")
    args = parser.parse_args()
    with open(args.spec, "r", encoding="utf-8") as f:
        spec = json.load(f)
    res = run_build(spec)
    print(json.dumps(res, ensure_ascii=False))


if __name__ == "__main__":
    main()
