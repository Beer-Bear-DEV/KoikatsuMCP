"""
Blender utility: Export selected hair or accessory mesh from Blender into:
  1) Runtime preview files (<name>_preview.json + <name>_preview.obj) in Unity Y-up LH coordinates
     for instant `preview_custom_mesh` inspection inside Koikatsu CharaMaker (zero restart).
  2) Unity-compatible FBX (<name>.fbx) + copied PNG textures for `build_zipmod`.

Usage:
    blender my_hair.blend --background --python export_kk_part.py -- \
        --object "MyHair" --out-dir "<output_dir>/my_hair" --name "my_hair" --attach-bone "cf_j_head"
"""

import argparse
import json
import os
import shutil
import sys

import bmesh
import bpy


def blender_to_unity_pos(v):
    """Blender Z-up right-handed (x, y, z) -> Unity Y-up left-handed (-x, z, -y)."""
    return [-float(v.x), float(v.z), -float(v.y)]


def blender_to_unity_norm(n):
    return [-float(n.x), float(n.z), -float(n.y)]


def export_part(obj_name, out_dir, export_name, attach_bone=None, export_fbx=True):
    os.makedirs(out_dir, exist_ok=True)

    obj = bpy.data.objects.get(obj_name) if obj_name else bpy.context.active_object
    if obj is None or obj.type != "MESH":
        raise RuntimeError(f"Target mesh object not found or not a MESH: {obj_name}")

    # Optional relative offset to an attach-point Empty (e.g. cf_j_head or a_n_headtop)
    origin_world = bpy.data.objects[attach_bone].matrix_world.translation.copy() if (attach_bone and attach_bone in bpy.data.objects) else None

    depsgraph = bpy.context.evaluated_depsgraph_get()
    eval_obj = obj.evaluated_get(depsgraph)
    temp_mesh = eval_obj.to_mesh()

    bm = bmesh.new()
    bm.from_mesh(temp_mesh)
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bm.to_mesh(temp_mesh)
    bm.free()

    if hasattr(temp_mesh, "calc_normals_split"):
        temp_mesh.calc_normals_split()
    corner_normals = getattr(temp_mesh, "corner_normals", None)
    uv_layer = temp_mesh.uv_layers.active.data if temp_mesh.uv_layers.active else None

    # Vertex group names for optional SkinnedMeshRenderer weights
    vg_names = [vg.name for vg in obj.vertex_groups]

    world_mat = eval_obj.matrix_world
    norm_mat = world_mat.to_3x3().inverted_safe().transposed()

    out_verts = []
    out_norms = []
    out_uvs = []
    out_tris = []
    out_weights = []
    dedup = {}

    for poly in temp_mesh.polygons:
        if len(poly.loop_indices) != 3:
            continue
        tri = []
        for loop_idx in poly.loop_indices:
            loop = temp_mesh.loops[loop_idx]
            vi = loop.vertex_index
            v_world = world_mat @ temp_mesh.vertices[vi].co
            if origin_world is not None:
                v_world = v_world - origin_world
            raw_normal = corner_normals[loop_idx].vector if corner_normals is not None else loop.normal
            n_world = (norm_mat @ raw_normal).normalized()
            uv = uv_layer[loop_idx].uv if uv_layer is not None else (0.0, 0.0)

            key = (vi, round(uv[0], 5), round(uv[1], 5), round(n_world.x, 4), round(n_world.y, 4), round(n_world.z, 4))
            idx = dedup.get(key)
            if idx is None:
                idx = len(out_verts)
                dedup[key] = idx
                out_verts.append(blender_to_unity_pos(v_world))
                out_norms.append(blender_to_unity_norm(n_world))
                out_uvs.append([float(uv[0]), float(uv[1])])

                if vg_names:
                    v_groups = sorted(
                        [(g.group, g.weight) for g in temp_mesh.vertices[vi].groups if g.weight > 1e-4],
                        key=lambda x: x[1],
                        reverse=True,
                    )[:4]
                    total_w = sum(w for _, w in v_groups) or 1.0
                    row = []
                    for g_idx, w in v_groups:
                        row.extend([int(g_idx), float(w / total_w)])
                    while len(row) < 8:
                        row.extend([0, 0.0])
                    out_weights.append(row)
            tri.append(idx)

        # Flip winding order for Blender RH -> Unity LH
        out_tris.extend([tri[0], tri[2], tri[1]])

    eval_obj.to_mesh_clear()

    if not out_verts or not out_tris:
        raise RuntimeError(f"Exported mesh '{obj.name}' has 0 vertices or triangles.")

    # 1. Write lightweight runtime preview JSON
    preview_json = os.path.join(out_dir, f"{export_name}_preview.json")
    payload = {
        "name": export_name,
        "sourceObject": obj.name,
        "attachBone": attach_bone or "cf_j_head",
        "vertexCount": len(out_verts),
        "triangleCount": len(out_tris) // 3,
        "vertices": out_verts,
        "normals": out_norms,
        "uv": out_uvs,
        "triangles": out_tris,
    }
    if vg_names and len(out_weights) == len(out_verts):
        payload["boneNames"] = vg_names
        payload["boneWeights"] = out_weights

    with open(preview_json, "w", encoding="utf-8") as f:
        json.dump(payload, f)

    # 2. Write companion Unity-space OBJ
    preview_obj = os.path.join(out_dir, f"{export_name}_preview.obj")
    with open(preview_obj, "w", encoding="utf-8") as f:
        f.write(f"# KoikatsuMCP exported part: {export_name} (Unity Y-up LH)\n")
        f.write(f"o {export_name}\n")
        for v in out_verts:
            f.write(f"v {v[0]:.6f} {v[1]:.6f} {v[2]:.6f}\n")
        for uv in out_uvs:
            f.write(f"vt {uv[0]:.6f} {uv[1]:.6f}\n")
        for n in out_norms:
            f.write(f"vn {n[0]:.6f} {n[1]:.6f} {n[2]:.6f}\n")
        for i in range(0, len(out_tris), 3):
            a, b, c = out_tris[i] + 1, out_tris[i + 1] + 1, out_tris[i + 2] + 1
            f.write(f"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}\n")

    # 3. Copy linked image textures if available
    copied_textures = []
    for slot in obj.material_slots:
        mat = slot.material
        if not mat or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image:
                img = node.image
                dst_tex = os.path.join(out_dir, f"{export_name}_{os.path.basename(img.filepath or (img.name + '.png'))}")
                if not dst_tex.lower().endswith((".png", ".jpg", ".jpeg")):
                    dst_tex += ".png"
                try:
                    if img.packed_file:
                        raw_bytes = img.packed_file.data
                        if raw_bytes and (
                            raw_bytes[:8] == b"\x89PNG\r\n\x1a\n"
                            or raw_bytes[:3] == b"\xff\xd8\xff"
                        ):
                            with open(dst_tex, "wb") as tf:
                                tf.write(raw_bytes)
                        else:
                            orig_filepath_raw = img.filepath_raw
                            orig_file_format = img.file_format
                            try:
                                img.filepath_raw = dst_tex
                                img.file_format = "PNG"
                                img.save()
                            finally:
                                img.filepath_raw = orig_filepath_raw
                                img.file_format = orig_file_format
                    elif img.filepath and os.path.isfile(bpy.path.abspath(img.filepath)):
                        shutil.copy2(bpy.path.abspath(img.filepath), dst_tex)
                    if os.path.isfile(dst_tex):
                        copied_textures.append(dst_tex)
                except Exception as exc:
                    print(f"[KoikatsuMCP] Warning: could not export texture {img.name}: {exc}")

    # 4. Export Unity-compatible FBX for formal .zipmod build
    fbx_path = ""
    if export_fbx:
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        fbx_path = os.path.join(out_dir, f"{export_name}.fbx")
        bpy.ops.export_scene.fbx(
            filepath=fbx_path,
            use_selection=True,
            apply_unit_scale=True,
            apply_scale_options="FBX_SCALE_ALL",
            axis_forward="-Z",
            axis_up="Y",
            bake_space_transform=True,
            use_mesh_modifiers=True,
            add_leaf_bones=False,
        )

    result = {
        "ok": True,
        "name": export_name,
        "vertexCount": len(out_verts),
        "triangleCount": len(out_tris) // 3,
        "previewJson": preview_json,
        "previewObj": preview_obj,
        "fbxPath": fbx_path,
        "textures": copied_textures,
    }
    print(json.dumps(result, ensure_ascii=False))


def main():
    argv = sys.argv
    if "--" in argv:
        argv = argv[argv.index("--") + 1:]
    else:
        argv = []

    parser = argparse.ArgumentParser(description="Export Blender hair/accessory mesh for KoikatsuMCP.")
    parser.add_argument("--object", default="", help="Mesh object name (default: active object)")
    parser.add_argument("--out-dir", required=True, help="Output directory")
    parser.add_argument("--name", required=True, help="Base export filename")
    parser.add_argument("--attach-bone", default="", help="Optional Empty attach point name to zero origin against")
    parser.add_argument("--no-fbx", action="store_true", help="Skip FBX export")
    args = parser.parse_args(argv)
    export_part(args.object, args.out_dir, args.name, args.attach_bone or None, not args.no_fbx)


if __name__ == "__main__":
    main()
