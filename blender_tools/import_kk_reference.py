"""
Blender utility: Import Koikatsu rig reference exported by KoikatsuMCP `export_rig_reference`.

Usage inside Blender Scripting tab or headless CLI:
    blender --python import_kk_reference.py -- --ref-dir "<KoikatsuDir>/UserData/mcp/rig_reference/ref_..."
"""

import argparse
import json
import os
import sys

import bpy
import mathutils


def unity_to_blender_pos(u):
    """Unity Y-up left-handed (x, y, z) -> Blender Z-up right-handed (-x, -z, y)."""
    return (-float(u[0]), -float(u[2]), float(u[1]))


def parse_obj_unity_to_blender(obj_path):
    verts = []
    uvs = []
    faces = []
    face_uvs = []
    with open(obj_path, "r", encoding="utf-8") as f:
        for raw in f:
            line = raw.strip()
            if not line or line.startswith("#"):
                continue
            parts = line.split()
            if parts[0] == "v" and len(parts) >= 4:
                verts.append(unity_to_blender_pos(parts[1:4]))
            elif parts[0] == "vt" and len(parts) >= 3:
                uvs.append((float(parts[1]), float(parts[2])))
            elif parts[0] == "f" and len(parts) >= 4:
                v_idx = []
                t_idx = []
                for tok in parts[1:]:
                    comps = tok.split("/")
                    vi = int(comps[0])
                    v_idx.append(vi - 1 if vi > 0 else len(verts) + vi)
                    if len(comps) > 1 and comps[1]:
                        ti = int(comps[1])
                        t_idx.append(ti - 1 if ti > 0 else len(uvs) + ti)
                # Flip winding due to handedness change (LH -> RH)
                v_idx.reverse()
                t_idx.reverse()
                faces.append(tuple(v_idx))
                face_uvs.append(tuple(t_idx) if len(t_idx) == len(v_idx) else None)
    return verts, uvs, faces, face_uvs


def ensure_collection(name):
    col = bpy.data.collections.get(name)
    if col is None:
        col = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(col)
    return col


def import_guide_mesh(obj_path, name, collection):
    verts, uvs, faces, face_uvs = parse_obj_unity_to_blender(obj_path)
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    if uvs:
        uv_layer = mesh.uv_layers.new(name="UVMap")
        for poly, f_uv in zip(mesh.polygons, face_uvs):
            if not f_uv:
                continue
            for loop_idx, ti in zip(poly.loop_indices, f_uv):
                if 0 <= ti < len(uvs):
                    uv_layer.data[loop_idx].uv = uvs[ti]
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    collection.objects.link(obj)
    obj.display_type = "SOLID"
    return obj


def import_rig_reference(ref_dir):
    ref_json_path = os.path.join(ref_dir, "rig_reference.json")
    if not os.path.isfile(ref_json_path):
        raise FileNotFoundError(f"rig_reference.json not found in {ref_dir}")

    with open(ref_json_path, "r", encoding="utf-8") as f:
        ref = json.load(f)

    root_col = ensure_collection("KK_Reference")
    bones_col = ensure_collection("KK_AttachPoints")

    # Import guide meshes (face, body, optional hair)
    meshes = ref.get("meshes", {})
    for key in ("face", "body"):
        p = meshes.get(key)
        if p and os.path.isfile(p):
            import_guide_mesh(p, f"KK_Guide_{key}", root_col)

    for idx, hp in enumerate(meshes.get("existingHair", []) or []):
        if hp and os.path.isfile(hp):
            import_guide_mesh(hp, f"KK_Guide_Hair_{idx}", root_col)

    # Create Empty locators for attach points and key bones
    bones = ref.get("bones", {})
    for bone_name, binfo in bones.items():
        pos_u = binfo.get("rootLocalPos") or binfo.get("worldPos") or [0, 0, 0]
        empty = bpy.data.objects.new(bone_name, None)
        empty.empty_display_type = "ARROWS" if bone_name.startswith("a_n_") else "PLAIN_AXES"
        empty.empty_display_size = 0.025
        empty.location = mathutils.Vector(unity_to_blender_pos(pos_u))
        bones_col.objects.link(empty)

    print(f"[KoikatsuMCP] Imported rig reference from {ref_dir}: {len(bones)} attach/bone locators.")


def main():
    argv = sys.argv
    if "--" in argv:
        argv = argv[argv.index("--") + 1:]
    else:
        argv = []

    parser = argparse.ArgumentParser(description="Import Koikatsu rig reference into Blender.")
    parser.add_argument("--ref-dir", required=True, help="Directory produced by export_rig_reference")
    args = parser.parse_args(argv)
    import_rig_reference(args.ref_dir)


if __name__ == "__main__":
    main()
