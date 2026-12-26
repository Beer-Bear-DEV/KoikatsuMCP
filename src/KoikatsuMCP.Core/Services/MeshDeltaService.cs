using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using KoikatsuMCP.Contracts;
using KoikatsuMCP.Core.Protocol;
using UnityEngine;

namespace KoikatsuMCP.Core.Services
{
    public sealed class MeshDeltaService
    {
        private sealed class MeshTarget
        {
            public Component Component;
            public SkinnedMeshRenderer SkinnedRenderer;
            public MeshFilter StaticFilter;
            public Renderer RenderComponent;

            public int InstanceId { get { return Component.GetInstanceID(); } }
            public string Name { get { return Component.name; } }
            public Transform Transform { get { return Component.transform; } }
            public GameObject GameObject { get { return Component.gameObject; } }
            public bool IsSkinned { get { return SkinnedRenderer != null; } }
            public string RendererType { get { return IsSkinned ? "SkinnedMeshRenderer" : "MeshFilter"; } }

            public Mesh SharedMesh
            {
                get { return IsSkinned ? SkinnedRenderer.sharedMesh : (StaticFilter != null ? StaticFilter.sharedMesh : null); }
                set
                {
                    if (IsSkinned) SkinnedRenderer.sharedMesh = value;
                    else if (StaticFilter != null) StaticFilter.sharedMesh = value;
                }
            }

            public bool IsActiveAndEnabled
            {
                get
                {
                    if (Component == null || GameObject == null || !GameObject.activeInHierarchy) return false;
                    if (RenderComponent != null) return RenderComponent.enabled;
                    return true;
                }
            }

            public Material[] SharedMaterials
            {
                get { return RenderComponent != null ? RenderComponent.sharedMaterials : null; }
            }
        }

        private sealed class MeshState
        {
            public MeshTarget Target;
            public string MeshName;
            public Mesh OriginalSharedMesh;
            public Mesh RuntimeCloneMesh;
            public Vector3[] OriginalVertices;
            public Vector3[] OriginalNormals;
            public Vector3[] CurrentDeltas;
            public HashSet<int> BoundaryVertices;
            public HashSet<int> NeckSeamVertices;
            public bool HasNeckSeam;
            public bool IsHeadSubMesh;
        }

        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private readonly IMcpHost _host;
        private readonly CharacterContext _context;
        private readonly Dictionary<int, MeshState> _statesByTargetId = new Dictionary<int, MeshState>();
        private byte[] _savedClothesState;

        public MeshDeltaService(IMcpHost host, CharacterContext context)
        {
            _host = host;
            _context = context;
        }

        private string DeltasDir
        {
            get
            {
                string dir = Path.Combine(_host.UserDataMcpDir, "mesh_deltas");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static bool IsNeckSeamMesh(string meshName)
        {
            if (string.IsNullOrEmpty(meshName)) return false;
            string lower = meshName.Trim().ToLowerInvariant();
            if (lower == "cf_o_face" || lower == "o_body_a") return true;
            if (lower.Contains("atari") || lower.Contains("hit")) return false;
            if (lower.Contains("face") && !lower.Contains("paint")) return true;
            if (lower.StartsWith("o_body_")) return true;
            return false;
        }

        public static bool IsDescendantOf(Transform child, Transform ancestor)
        {
            if (child == null || ancestor == null) return false;
            Transform cur = child;
            while (cur != null)
            {
                if (cur == ancestor) return true;
                cur = cur.parent;
            }
            return false;
        }

        public Dictionary<string, object> ListCharacterMeshes(bool includeInactive)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            List<MeshTarget> targets = CollectMeshTargets(chaCtrl, includeInactive);
            Transform headRoot = chaCtrl.objHead != null ? chaCtrl.objHead.transform : null;
            var list = new List<object>(targets.Count);

            for (int t = 0; t < targets.Count; t++)
            {
                MeshTarget target = targets[t];
                Mesh m = target.SharedMesh;
                if (m == null) continue;
                Bounds b = m.bounds;

                var mats = new List<object>();
                Material[] sharedMats = target.SharedMaterials;
                if (sharedMats != null)
                {
                    for (int i = 0; i < sharedMats.Length; i++)
                    {
                        mats.Add(sharedMats[i] != null ? sharedMats[i].name : string.Empty);
                    }
                }

                bool hasDeltas = _statesByTargetId.ContainsKey(target.InstanceId);
                bool isHeadSub = IsDescendantOf(target.Transform, headRoot);
                bool hasNeckSeam = IsNeckSeamMesh(target.Name);

                list.Add(new Dictionary<string, object>
                {
                    { "name", target.Name },
                    { "meshAssetName", m.name },
                    { "rendererType", target.RendererType },
                    { "path", GetRelativePath(chaCtrl.transform, target.Transform) },
                    { "active", target.IsActiveAndEnabled },
                    { "isHeadSubMesh", isHeadSub },
                    { "supportsNeckSeamLock", hasNeckSeam },
                    { "vertexCount", m.vertexCount },
                    { "subMeshCount", m.subMeshCount },
                    { "blendShapeCount", m.blendShapeCount },
                    { "boundsMin", Vec3ToList(b.min) },
                    { "boundsMax", Vec3ToList(b.max) },
                    { "materials", mats },
                    { "hasActiveDeltas", hasDeltas }
                });
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "count", list.Count },
                { "meshes", list }
            };
        }

        public Dictionary<string, object> ExportMeshBase(
            string meshName,
            string outputPath,
            bool includeWeights,
            bool includeSeamMask)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            MeshTarget target = FindMeshTarget(chaCtrl, string.IsNullOrEmpty(meshName) ? "cf_O_face" : meshName);

            // Always read clean base topology (never delta-modified vertices)
            MeshState existing;
            Mesh baseMesh = _statesByTargetId.TryGetValue(target.InstanceId, out existing) && existing.OriginalSharedMesh != null
                ? existing.OriginalSharedMesh
                : target.SharedMesh;

            Vector3[] verts = baseMesh.vertices;
            Vector3[] normals = baseMesh.normals;
            Vector2[] uvs = baseMesh.uv;
            int[] tris = baseMesh.triangles;

            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = Path.Combine(DeltasDir, SanitizeFileName(target.Name) + "_base.json");
            }
            else
            {
                outputPath = PathGuard.ResolveWriteFile(_host, outputPath, "mesh_deltas", PathGuard.DeltaExtensions);
            }
            string dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var vertList = new List<object>(verts.Length);
            var worldVertList = new List<object>(verts.Length);
            Transform tr = target.Transform;
            for (int i = 0; i < verts.Length; i++)
            {
                vertList.Add(Vec3ToList(verts[i]));
                worldVertList.Add(Vec3ToList(tr.TransformPoint(verts[i])));
            }

            var normList = new List<object>(normals != null ? normals.Length : 0);
            if (normals != null)
            {
                for (int i = 0; i < normals.Length; i++) normList.Add(Vec3ToList(normals[i]));
            }

            var uvList = new List<object>(uvs != null ? uvs.Length : 0);
            if (uvs != null)
            {
                for (int i = 0; i < uvs.Length; i++) uvList.Add(new List<object> { uvs[i].x, uvs[i].y });
            }

            var triList = new List<object>(tris.Length);
            for (int i = 0; i < tris.Length; i++) triList.Add(tris[i]);

            var blendShapes = new List<object>();
            for (int i = 0; i < baseMesh.blendShapeCount; i++)
            {
                blendShapes.Add(new Dictionary<string, object>
                {
                    { "index", i },
                    { "name", baseMesh.GetBlendShapeName(i) },
                    { "weight", target.IsSkinned ? target.SkinnedRenderer.GetBlendShapeWeight(i) : 0f }
                });
            }

            bool hasNeckSeam = IsNeckSeamMesh(target.Name);
            bool isHeadSub = IsDescendantOf(target.Transform, chaCtrl.objHead != null ? chaCtrl.objHead.transform : null);

            var payload = new Dictionary<string, object>
            {
                { "meshName", target.Name },
                { "meshAssetName", baseMesh.name },
                { "rendererType", target.RendererType },
                { "isHeadSubMesh", isHeadSub },
                { "supportsNeckSeamLock", hasNeckSeam },
                { "vertexCount", verts.Length },
                { "triangleIndexCount", tris.Length },
                { "boundsMin", Vec3ToList(baseMesh.bounds.min) },
                { "boundsMax", Vec3ToList(baseMesh.bounds.max) },
                { "vertices", vertList },
                { "worldVertices", worldVertList },
                { "normals", normList },
                { "uv", uvList },
                { "triangles", triList },
                { "blendShapes", blendShapes }
            };

            int boundaryCount = 0;
            int neckSeamCount = 0;
            if (includeSeamMask)
            {
                HashSet<int> boundary;
                HashSet<int> neckSeam;
                ComputeBoundaryAndNeckSeam(chaCtrl, target, baseMesh, out boundary, out neckSeam);
                var bList = SortedList(boundary);
                var nList = SortedList(neckSeam);
                payload["boundaryVertices"] = bList;
                payload["neckSeamVertices"] = nList;
                boundaryCount = bList.Count;
                neckSeamCount = nList.Count;
            }

            if (includeWeights && target.IsSkinned)
            {
                var boneNames = new List<object>();
                Transform[] bones = target.SkinnedRenderer.bones;
                if (bones != null)
                {
                    for (int i = 0; i < bones.Length; i++)
                    {
                        boneNames.Add(bones[i] != null ? bones[i].name : string.Empty);
                    }
                }
                BoneWeight[] bws = baseMesh.boneWeights;
                var weightList = new List<object>(bws != null ? bws.Length : 0);
                if (bws != null)
                {
                    for (int i = 0; i < bws.Length; i++)
                    {
                        BoneWeight bw = bws[i];
                        weightList.Add(new List<object> { bw.boneIndex0, bw.weight0, bw.boneIndex1, bw.weight1, bw.boneIndex2, bw.weight2, bw.boneIndex3, bw.weight3 });
                    }
                }
                payload["boneNames"] = boneNames;
                payload["boneWeights"] = weightList;
            }

            File.WriteAllText(outputPath, MiniJson.Serialize(payload), Utf8NoBom);

            // Also emit companion .obj for direct Blender sculpting with preserved vertex order
            string objPath = Path.ChangeExtension(outputPath, ".obj");
            WriteObjFile(objPath, target.Name, verts, normals, uvs, tris);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "meshName", target.Name },
                { "rendererType", target.RendererType },
                { "isHeadSubMesh", isHeadSub },
                { "supportsNeckSeamLock", hasNeckSeam },
                { "vertexCount", verts.Length },
                { "triangleCount", tris.Length / 3 },
                { "blendShapeCount", baseMesh.blendShapeCount },
                { "boundaryVertexCount", boundaryCount },
                { "neckSeamVertexCount", neckSeamCount },
                { "outputPath", outputPath },
                { "objPath", objPath }
            };
        }

        public Dictionary<string, object> ApplyMeshVertexDeltas(Dictionary<string, object> args)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            string meshName = JsonArgs.GetString(args, "mesh_name", JsonArgs.GetString(args, "meshName", "cf_O_face"));
            bool additive = JsonArgs.GetBool(args, "additive", false);
            bool lockSeam = JsonArgs.GetBool(args, "lock_seam_vertices", JsonArgs.GetBool(args, "lockSeamVertices", true));
            bool recalcNormals = JsonArgs.GetBool(args, "recalc_normals", JsonArgs.GetBool(args, "recalcNormals", true));

            string deltasPath = JsonArgs.GetString(args, "deltas_path", JsonArgs.GetString(args, "deltasPath", null));
            object rawDeltas = args.ContainsKey("deltas") ? args["deltas"] : null;
            int? expectedVertexCount = JsonArgs.GetNullableInt(args, "expectedVertexCount") ?? JsonArgs.GetNullableInt(args, "vertexCount");

            if (!string.IsNullOrEmpty(deltasPath))
            {
                string safeDeltasPath = PathGuard.ResolveReadFile(_host, deltasPath, "mesh_deltas", PathGuard.DeltaExtensions, PathGuard.MaxMeshBytes);
                object parsed = MiniJson.Deserialize(File.ReadAllText(safeDeltasPath, Encoding.UTF8));
                var fileObj = JsonArgs.AsObject(parsed);
                if (fileObj != null)
                {
                    expectedVertexCount = expectedVertexCount ?? JsonArgs.GetNullableInt(fileObj, "vertexCount") ?? JsonArgs.GetNullableInt(fileObj, "expectedVertexCount");
                    rawDeltas = fileObj.ContainsKey("deltas") ? fileObj["deltas"] : fileObj;
                }
                else
                {
                    rawDeltas = parsed;
                }
            }

            if (rawDeltas == null)
            {
                throw new ArgumentException("Either 'deltas' or 'deltas_path' is required.");
            }

            MeshTarget target = FindMeshTarget(chaCtrl, meshName);
            MeshState state = GetOrCreateMeshState(chaCtrl, target);
            int vCount = state.OriginalVertices.Length;

            if (expectedVertexCount.HasValue && expectedVertexCount.Value != vCount)
            {
                throw new ArgumentException(
                    "Topology mismatch for '" + target.Name + "': expectedVertexCount=" + expectedVertexCount.Value
                    + " does not match actual sharedMesh.vertexCount=" + vCount + ". Aborted to prevent mesh explosion.");
            }

            var incoming = ParseAndValidateDeltas(rawDeltas, vCount, target.Name);

            // Neck-seam vertex locking applies ONLY to cf_O_face / o_body_a; independent head sub-meshes
            // (teeth, eyelashes, eyebrows, eyes, tongue, etc.) are never artificially locked.
            bool effectiveLockSeam = lockSeam && state.HasNeckSeam && state.NeckSeamVertices.Count > 0;

            int appliedNonZero = 0;
            int lockedSeamHits = 0;
            float maxDisplacement = 0f;

            Vector3[] nextDeltas = additive
                ? (Vector3[])state.CurrentDeltas.Clone()
                : new Vector3[vCount];

            foreach (var kv in incoming)
            {
                int idx = kv.Key;
                Vector3 d = kv.Value;
                if (effectiveLockSeam && state.NeckSeamVertices.Contains(idx))
                {
                    if (d.sqrMagnitude > 1e-12f) lockedSeamHits++;
                    nextDeltas[idx] = Vector3.zero;
                    continue;
                }
                nextDeltas[idx] = additive ? (nextDeltas[idx] + d) : d;
            }

            if (effectiveLockSeam)
            {
                foreach (int seamIdx in state.NeckSeamVertices)
                {
                    if (seamIdx >= 0 && seamIdx < vCount) nextDeltas[seamIdx] = Vector3.zero;
                }
            }

            var finalVerts = new Vector3[vCount];
            for (int i = 0; i < vCount; i++)
            {
                Vector3 d = nextDeltas[i];
                float mag = d.magnitude;
                if (mag > 1e-7f)
                {
                    appliedNonZero++;
                    if (mag > maxDisplacement) maxDisplacement = mag;
                }
                finalVerts[i] = state.OriginalVertices[i] + d;
            }

            state.CurrentDeltas = nextDeltas;
            state.RuntimeCloneMesh.vertices = finalVerts;
            if (recalcNormals)
            {
                state.RuntimeCloneMesh.RecalculateNormals();
            }
            state.RuntimeCloneMesh.RecalculateBounds();
            target.SharedMesh = state.RuntimeCloneMesh;

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "meshName", target.Name },
                { "rendererType", target.RendererType },
                { "isHeadSubMesh", state.IsHeadSubMesh },
                { "hasNeckSeam", state.HasNeckSeam },
                { "neckSeamLockApplied", effectiveLockSeam },
                { "vertexCount", vCount },
                { "modifiedVertexCount", appliedNonZero },
                { "lockedSeamVertexCount", state.NeckSeamVertices.Count },
                { "lockedSeamDeltasSuppressed", lockedSeamHits },
                { "maxDisplacement", (float)Math.Round(maxDisplacement, 6) },
                { "additive", additive },
                { "recalcNormals", recalcNormals }
            };
        }

        public Dictionary<string, object> ResetMeshVertexDeltas(string meshName)
        {
            string target = string.IsNullOrEmpty(meshName) ? "all" : meshName.Trim();
            var resetNames = new List<object>();

            var idsToRemove = new List<int>();
            foreach (var kv in _statesByTargetId)
            {
                MeshState st = kv.Value;
                if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(st.MeshName, target, StringComparison.OrdinalIgnoreCase))
                {
                    if (st.Target != null && st.Target.Component != null && st.OriginalSharedMesh != null)
                    {
                        st.Target.SharedMesh = st.OriginalSharedMesh;
                    }
                    if (st.RuntimeCloneMesh != null)
                    {
                        UnityEngine.Object.Destroy(st.RuntimeCloneMesh);
                        st.RuntimeCloneMesh = null;
                    }
                    resetNames.Add(st.MeshName);
                    idsToRemove.Add(kv.Key);
                }
            }

            foreach (int id in idsToRemove) _statesByTargetId.Remove(id);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "target", target },
                { "resetCount", resetNames.Count },
                { "resetMeshes", resetNames }
            };
        }

        public Dictionary<string, object> SaveMeshDeltaPreset(string name, string meshName)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("'name' is required.");
            string safe = SanitizeFileName(name);
            string filter = string.IsNullOrEmpty(meshName) ? "all" : meshName.Trim();

            var meshesData = ExportActiveDeltasPayload(filter);
            string filePath = Path.Combine(DeltasDir, safe + ".json");
            var root = new Dictionary<string, object>
            {
                { "name", safe },
                { "savedAt", DateTime.Now.ToString("o") },
                { "meshes", meshesData }
            };
            File.WriteAllText(filePath, MiniJson.Serialize(root), Utf8NoBom);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "name", safe },
                { "meshCount", meshesData.Count },
                { "filePath", filePath }
            };
        }

        public Dictionary<string, object> LoadMeshDeltaPreset(string name, bool lockSeam, bool recalcNormals)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("'name' is required.");
            string safe = SanitizeFileName(name);
            string filePath = Path.Combine(DeltasDir, safe + ".json");
            if (!File.Exists(filePath)) throw new FileNotFoundException("Mesh delta preset not found: " + filePath);

            var root = JsonArgs.AsObject(MiniJson.Deserialize(File.ReadAllText(filePath, Encoding.UTF8)));
            var meshesObj = root != null ? JsonArgs.AsObject(root.ContainsKey("meshes") ? root["meshes"] : null) : null;
            int count = RestoreActiveDeltasPayload(meshesObj, lockSeam, recalcNormals);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "name", safe },
                { "appliedMeshCount", count },
                { "filePath", filePath }
            };
        }

        public Dictionary<string, object> SetBodyPreviewMode(string clothesState)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            string mode = string.IsNullOrEmpty(clothesState) ? "keep" : clothesState.Trim().ToLowerInvariant();
            byte[] cur = chaCtrl.fileStatus != null ? chaCtrl.fileStatus.clothesState : null;

            if (mode == "keep" || mode == "restore")
            {
                if (_savedClothesState != null)
                {
                    for (int k = 0; k < _savedClothesState.Length; k++)
                    {
                        chaCtrl.SetClothesState(k, _savedClothesState[k], false);
                    }
                    chaCtrl.UpdateClothesStateAll();
                    _savedClothesState = null;
                }
            }
            else if (mode == "nude")
            {
                if (_savedClothesState == null && cur != null) _savedClothesState = (byte[])cur.Clone();
                chaCtrl.SetClothesStateAll(3);
                chaCtrl.UpdateClothesStateAll();
            }
            else if (mode == "underwear")
            {
                if (_savedClothesState == null && cur != null) _savedClothesState = (byte[])cur.Clone();
                // ClothesKind: 0=top, 1=bot, 2=bra, 3=shorts, 4=gloves, 5=panst, 6=socks, 7=shoes_in, 8=shoes_out
                chaCtrl.SetClothesStateAll(3);
                chaCtrl.SetClothesState((int)ChaFileDefine.ClothesKind.bra, 0, false);
                chaCtrl.SetClothesState((int)ChaFileDefine.ClothesKind.shorts, 0, false);
                chaCtrl.UpdateClothesStateAll();
            }
            else
            {
                throw new ArgumentException("Invalid clothes_state '" + clothesState + "'. Use keep, underwear, or nude.");
            }

            var statesOut = new List<object>();
            if (chaCtrl.fileStatus != null && chaCtrl.fileStatus.clothesState != null)
            {
                for (int i = 0; i < chaCtrl.fileStatus.clothesState.Length; i++)
                {
                    statesOut.Add((int)chaCtrl.fileStatus.clothesState[i]);
                }
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "clothesStateMode", mode },
                { "hasSavedOriginal", _savedClothesState != null },
                { "clothesStates", statesOut }
            };
        }

        // Snapshot hooks
        public Dictionary<string, object> ExportActiveDeltasPayload(string meshFilter = "all")
        {
            var outMap = new Dictionary<string, object>();
            foreach (var kv in _statesByTargetId)
            {
                MeshState st = kv.Value;
                if (st.Target == null || st.Target.Component == null || st.CurrentDeltas == null) continue;
                if (!string.Equals(meshFilter, "all", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(st.MeshName, meshFilter, StringComparison.OrdinalIgnoreCase)) continue;

                var sparse = new Dictionary<string, object>();
                for (int i = 0; i < st.CurrentDeltas.Length; i++)
                {
                    if (st.CurrentDeltas[i].sqrMagnitude > 1e-12f)
                    {
                        sparse[i.ToString()] = Vec3ToList(st.CurrentDeltas[i]);
                    }
                }
                if (sparse.Count > 0)
                {
                    outMap[st.MeshName] = new Dictionary<string, object>
                    {
                        { "vertexCount", st.OriginalVertices.Length },
                        { "deltas", sparse }
                    };
                }
            }
            return outMap;
        }

        /// <summary>
        /// Collects dense per-vertex deltas for all active modified meshes under the active character's head hierarchy
        /// in the format { "cf_O_face": [[dx,dy,dz], ...], "cf_O_tooth": [[dx,dy,dz], ...] } for head_zipmod_builder.py.
        /// </summary>
        public Dictionary<string, object> ExportActiveHeadDeltasDense(ChaControl chaCtrl)
        {
            var outMap = new Dictionary<string, object>(StringComparer.Ordinal);
            if (chaCtrl == null) return outMap;

            Transform headRoot = chaCtrl.objHead != null ? chaCtrl.objHead.transform : null;
            foreach (var kv in _statesByTargetId)
            {
                MeshState st = kv.Value;
                if (st.Target == null || st.Target.Component == null || st.CurrentDeltas == null) continue;
                bool isHead = st.IsHeadSubMesh || IsDescendantOf(st.Target.Transform, headRoot);
                if (!isHead) continue;

                bool anyNonZero = false;
                for (int i = 0; i < st.CurrentDeltas.Length; i++)
                {
                    if (st.CurrentDeltas[i].sqrMagnitude > 1e-12f)
                    {
                        anyNonZero = true;
                        break;
                    }
                }
                if (!anyNonZero) continue;

                var dense = new List<object>(st.CurrentDeltas.Length);
                for (int i = 0; i < st.CurrentDeltas.Length; i++)
                {
                    Vector3 d = st.CurrentDeltas[i];
                    dense.Add(new List<object> { d.x, d.y, d.z });
                }
                outMap[st.MeshName] = dense;
            }
            return outMap;
        }

        public int RestoreActiveDeltasPayload(Dictionary<string, object> meshesObj, bool lockSeam, bool recalcNormals)
        {
            ResetMeshVertexDeltas("all");
            if (meshesObj == null || meshesObj.Count == 0) return 0;

            int applied = 0;
            foreach (var kv in meshesObj)
            {
                var entry = JsonArgs.AsObject(kv.Value);
                if (entry == null) continue;
                var applyArgs = new Dictionary<string, object>
                {
                    { "mesh_name", kv.Key },
                    { "deltas", entry.ContainsKey("deltas") ? entry["deltas"] : entry },
                    { "additive", false },
                    { "lock_seam_vertices", lockSeam },
                    { "recalc_normals", recalcNormals }
                };
                int? vc = JsonArgs.GetNullableInt(entry, "vertexCount");
                if (vc.HasValue) applyArgs["expectedVertexCount"] = vc.Value;

                ApplyMeshVertexDeltas(applyArgs);
                applied++;
            }
            return applied;
        }

        public void Shutdown()
        {
            try
            {
                if (_savedClothesState != null)
                {
                    if (_context.GetActiveCharacter() != null)
                    {
                        SetBodyPreviewMode("keep");
                    }
                    else
                    {
                        _savedClothesState = null;
                    }
                }
            }
            catch { }
            try { ResetMeshVertexDeltas("all"); } catch { }
        }

        private MeshState GetOrCreateMeshState(ChaControl chaCtrl, MeshTarget target)
        {
            int id = target.InstanceId;
            MeshState state;
            if (_statesByTargetId.TryGetValue(id, out state) &&
                state.Target != null && state.Target.Component == target.Component &&
                state.RuntimeCloneMesh != null)
            {
                return state;
            }

            Mesh orig = target.SharedMesh;
            if (orig == null) throw new InvalidOperationException(target.RendererType + " '" + target.Name + "' has null sharedMesh.");

            Mesh clone = UnityEngine.Object.Instantiate(orig);
            clone.name = orig.name + "_MCPDelta";
            clone.MarkDynamic();

            HashSet<int> boundary;
            HashSet<int> neckSeam;
            ComputeBoundaryAndNeckSeam(chaCtrl, target, orig, out boundary, out neckSeam);

            bool hasNeckSeam = IsNeckSeamMesh(target.Name);
            bool isHeadSub = IsDescendantOf(target.Transform, chaCtrl.objHead != null ? chaCtrl.objHead.transform : null);

            state = new MeshState
            {
                Target = target,
                MeshName = target.Name,
                OriginalSharedMesh = orig,
                RuntimeCloneMesh = clone,
                OriginalVertices = (Vector3[])orig.vertices.Clone(),
                OriginalNormals = orig.normals != null ? (Vector3[])orig.normals.Clone() : new Vector3[orig.vertexCount],
                CurrentDeltas = new Vector3[orig.vertexCount],
                BoundaryVertices = boundary,
                NeckSeamVertices = neckSeam,
                HasNeckSeam = hasNeckSeam,
                IsHeadSubMesh = isHeadSub
            };
            _statesByTargetId[id] = state;
            return state;
        }

        private static List<MeshTarget> CollectMeshTargets(ChaControl chaCtrl, bool includeInactive)
        {
            var targets = new List<MeshTarget>();
            var seenGoIds = new HashSet<int>();

            SkinnedMeshRenderer[] smrs = chaCtrl.GetComponentsInChildren<SkinnedMeshRenderer>(includeInactive);
            for (int i = 0; i < smrs.Length; i++)
            {
                SkinnedMeshRenderer smr = smrs[i];
                if (smr == null || smr.sharedMesh == null) continue;
                if (IsPreviewObject(smr.transform)) continue;
                seenGoIds.Add(smr.gameObject.GetInstanceID());
                targets.Add(new MeshTarget
                {
                    Component = smr,
                    SkinnedRenderer = smr,
                    RenderComponent = smr
                });
            }

            MeshFilter[] filters = chaCtrl.GetComponentsInChildren<MeshFilter>(includeInactive);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i];
                if (mf == null || mf.sharedMesh == null) continue;
                if (IsPreviewObject(mf.transform)) continue;
                if (seenGoIds.Contains(mf.gameObject.GetInstanceID())) continue;
                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                targets.Add(new MeshTarget
                {
                    Component = mf,
                    StaticFilter = mf,
                    RenderComponent = mr
                });
            }

            return targets;
        }

        private static bool IsPreviewObject(Transform tr)
        {
            Transform cur = tr;
            while (cur != null)
            {
                if (cur.name != null && cur.name.StartsWith("KoikatsuMCP_Preview_", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                cur = cur.parent;
            }
            return false;
        }

        private static MeshTarget FindMeshTarget(ChaControl chaCtrl, string meshName)
        {
            List<MeshTarget> all = CollectMeshTargets(chaCtrl, true);
            Transform headRoot = chaCtrl.objHead != null ? chaCtrl.objHead.transform : null;

            MeshTarget exactHead = null;
            MeshTarget exactActive = null;
            MeshTarget exactAny = null;
            MeshTarget partial = null;

            for (int i = 0; i < all.Count; i++)
            {
                MeshTarget t = all[i];
                Mesh m = t.SharedMesh;
                if (m == null) continue;

                bool isExact = string.Equals(t.Name, meshName, StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(m.name, meshName, StringComparison.OrdinalIgnoreCase);
                if (isExact)
                {
                    if (exactHead == null && IsDescendantOf(t.Transform, headRoot)) exactHead = t;
                    if (exactActive == null && t.IsActiveAndEnabled) exactActive = t;
                    if (exactAny == null) exactAny = t;
                }
                else if (partial == null && t.Name.IndexOf(meshName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    partial = t;
                }
            }

            MeshTarget chosen = exactHead ?? exactActive ?? exactAny ?? partial;
            if (chosen != null) return chosen;
            throw new InvalidOperationException("Mesh '" + meshName + "' not found on active character. Call list_character_meshes.");
        }

        private static Dictionary<int, Vector3> ParseAndValidateDeltas(object rawDeltas, int expectedCount, string meshName)
        {
            var map = new Dictionary<int, Vector3>();

            // Case 1: Array — either dense [[dx,dy,dz], ...] OR sparse [{"index": i, "delta": [dx,dy,dz]}, ...]
            var arr = JsonArgs.AsList(rawDeltas);
            if (arr != null)
            {
                if (arr.Count == 0) return map;
                var firstObj = JsonArgs.AsObject(arr[0]);
                if (firstObj != null && (firstObj.ContainsKey("index") || firstObj.ContainsKey("i")))
                {
                    for (int k = 0; k < arr.Count; k++)
                    {
                        var item = JsonArgs.AsObject(arr[k]);
                        if (item == null) continue;
                        int idx = JsonArgs.GetInt(item, "index", JsonArgs.GetInt(item, "i", -1));
                        if (idx < 0 || idx >= expectedCount)
                        {
                            throw new ArgumentException("Vertex index " + idx + " out of bounds for '" + meshName + "' (vertexCount=" + expectedCount + ").");
                        }
                        Vector3 d;
                        object rawD = item.ContainsKey("delta") ? item["delta"] : (item.ContainsKey("d") ? item["d"] : item);
                        if (!JsonArgs.TryParseVector3(rawD, out d))
                        {
                            throw new ArgumentException("Invalid delta vector at sparse item #" + k);
                        }
                        map[idx] = d;
                    }
                    return map;
                }

                // Dense array — MUST match exact vertexCount!
                if (arr.Count != expectedCount)
                {
                    throw new ArgumentException(
                        "Vertex count mismatch for '" + meshName + "': dense deltas length=" + arr.Count
                        + " != sharedMesh.vertexCount=" + expectedCount + ". Rejected for topology safety.");
                }
                for (int i = 0; i < arr.Count; i++)
                {
                    Vector3 d;
                    if (!JsonArgs.TryParseVector3(arr[i], out d))
                    {
                        throw new ArgumentException("Invalid delta vector at vertex index " + i);
                    }
                    map[i] = d;
                }
                return map;
            }

            // Case 2: Sparse object { "12": [dx, dy, dz], ... }
            var dict = JsonArgs.AsObject(rawDeltas);
            if (dict != null)
            {
                foreach (var kv in dict)
                {
                    int idx;
                    if (!int.TryParse(kv.Key.Trim(), out idx) || idx < 0 || idx >= expectedCount)
                    {
                        throw new ArgumentException("Invalid or out-of-range vertex index '" + kv.Key + "' for '" + meshName + "' (vertexCount=" + expectedCount + ").");
                    }
                    Vector3 d;
                    if (!JsonArgs.TryParseVector3(kv.Value, out d))
                    {
                        throw new ArgumentException("Invalid delta vector for vertex index " + idx);
                    }
                    map[idx] = d;
                }
                return map;
            }

            throw new ArgumentException("Unsupported deltas format. Pass dense [[dx,dy,dz],...], sparse {\"idx\":[dx,dy,dz]}, or [{\"index\":idx,\"delta\":[dx,dy,dz]}].");
        }

        private static void ComputeBoundaryAndNeckSeam(
            ChaControl chaCtrl,
            MeshTarget target,
            Mesh mesh,
            out HashSet<int> boundaryVertices,
            out HashSet<int> neckSeamVertices)
        {
            boundaryVertices = new HashSet<int>();
            neckSeamVertices = new HashSet<int>();

            Vector3[] verts = mesh.vertices;
            int[] tris = mesh.triangles;
            if (verts == null || tris == null || verts.Length == 0) return;

            // Weld spatially coincident split-UV vertices so internal UV seams are NOT treated as open boundaries
            var posToGroup = new Dictionary<long, int>();
            int[] vertToGroup = new int[verts.Length];
            var groupToVerts = new List<List<int>>();

            for (int i = 0; i < verts.Length; i++)
            {
                long key = QuantizePosKey(verts[i]);
                int g;
                if (!posToGroup.TryGetValue(key, out g))
                {
                    g = groupToVerts.Count;
                    posToGroup[key] = g;
                    groupToVerts.Add(new List<int>());
                }
                vertToGroup[i] = g;
                groupToVerts[g].Add(i);
            }

            var edgeCounts = new Dictionary<long, int>();
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int a = vertToGroup[tris[t]];
                int b = vertToGroup[tris[t + 1]];
                int c = vertToGroup[tris[t + 2]];
                CountEdge(edgeCounts, a, b);
                CountEdge(edgeCounts, b, c);
                CountEdge(edgeCounts, c, a);
            }

            var boundaryGroups = new HashSet<int>();
            foreach (var kv in edgeCounts)
            {
                if (kv.Value == 1)
                {
                    int g1 = (int)(kv.Key >> 32);
                    int g2 = (int)(kv.Key & 0xFFFFFFFFL);
                    boundaryGroups.Add(g1);
                    boundaryGroups.Add(g2);
                }
            }

            foreach (int g in boundaryGroups)
            {
                foreach (int vIdx in groupToVerts[g]) boundaryVertices.Add(vIdx);
            }

            // Only cf_O_face and o_body_a have a head-neck seam; independent sub-meshes (teeth, eyelashes, eyebrows, etc.)
            // intentionally keep neckSeamVertices empty so sculpting them is never blocked by boundary locking.
            if (!IsNeckSeamMesh(target.Name))
            {
                return;
            }

            string nameLower = (target.Name ?? string.Empty).ToLowerInvariant();
            bool isFace = nameLower.Contains("face");
            bool isBody = nameLower.Contains("body");

            Transform neckBone = CameraCaptureService.FindTransformRecursive(
                chaCtrl.objBodyBone != null ? chaCtrl.objBodyBone.transform : chaCtrl.transform, "cf_j_neck");
            Transform headBone = CameraCaptureService.FindTransformRecursive(
                chaCtrl.objBodyBone != null ? chaCtrl.objBodyBone.transform : chaCtrl.transform, "cf_j_head");

            Mesh baked = target.IsSkinned ? new Mesh() : null;
            try
            {
                Vector3[] evalVerts = verts;
                if (target.IsSkinned && baked != null)
                {
                    target.SkinnedRenderer.BakeMesh(baked);
                    evalVerts = baked.vertices;
                }
                Transform tr = target.Transform;

                float minY = float.MaxValue;
                float maxY = float.MinValue;
                foreach (int idx in boundaryVertices)
                {
                    if (idx >= evalVerts.Length) continue;
                    float wy = tr.TransformPoint(evalVerts[idx]).y;
                    if (wy < minY) minY = wy;
                    if (wy > maxY) maxY = wy;
                }

                float neckY = neckBone != null ? neckBone.position.y : (isFace ? minY : maxY);
                float headY = headBone != null ? headBone.position.y : neckY + 0.08f;

                foreach (int idx in boundaryVertices)
                {
                    if (idx >= evalVerts.Length) continue;
                    Vector3 wp = tr.TransformPoint(evalVerts[idx]);
                    if (isFace)
                    {
                        if (wp.y <= Math.Max(minY + 0.045f, headY - 0.005f))
                        {
                            neckSeamVertices.Add(idx);
                        }
                    }
                    else if (isBody)
                    {
                        if (wp.y >= Math.Min(maxY - 0.045f, neckY - 0.02f))
                        {
                            neckSeamVertices.Add(idx);
                        }
                    }
                }
            }
            catch
            {
                Bounds b = mesh.bounds;
                foreach (int idx in boundaryVertices)
                {
                    float y = verts[idx].y;
                    if (isFace && y <= b.min.y + b.size.y * 0.25f) neckSeamVertices.Add(idx);
                    else if (isBody && y >= b.max.y - b.size.y * 0.12f) neckSeamVertices.Add(idx);
                }
            }
            finally
            {
                if (baked != null) UnityEngine.Object.Destroy(baked);
            }
        }

        private static long QuantizePosKey(Vector3 v)
        {
            long qx = (long)Math.Round(v.x * 5000.0) & 0x1FFFFFL;
            long qy = (long)Math.Round(v.y * 5000.0) & 0x1FFFFFL;
            long qz = (long)Math.Round(v.z * 5000.0) & 0x1FFFFFL;
            return (qx << 42) | (qy << 21) | qz;
        }

        private static void CountEdge(Dictionary<long, int> counts, int u, int v)
        {
            if (u == v) return;
            int lo = u < v ? u : v;
            int hi = u < v ? v : u;
            long key = ((long)lo << 32) | (uint)hi;
            int cur;
            counts.TryGetValue(key, out cur);
            counts[key] = cur + 1;
        }

        public static SkinnedMeshRenderer FindSkinnedMesh(ChaControl chaCtrl, string meshName)
        {
            SkinnedMeshRenderer[] all = chaCtrl.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer partial = null;
            foreach (SkinnedMeshRenderer smr in all)
            {
                if (smr == null || smr.sharedMesh == null) continue;
                if (string.Equals(smr.name, meshName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(smr.sharedMesh.name, meshName, StringComparison.OrdinalIgnoreCase))
                {
                    return smr;
                }
                if (partial == null && smr.name.IndexOf(meshName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    partial = smr;
                }
            }
            if (partial != null) return partial;
            throw new InvalidOperationException("SkinnedMeshRenderer '" + meshName + "' not found on active character. Call list_character_meshes.");
        }

        public static void WriteObjFile(string path, string objName, Vector3[] verts, Vector3[] normals, Vector2[] uvs, int[] tris)
        {
            var sb = new StringBuilder(verts.Length * 48);
            sb.Append("# Exported by KoikatsuMCP (Unity Y-up local coordinates)\n");
            sb.Append("o ").Append(objName).Append('\n');

            var inv = CultureInfo.InvariantCulture;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                sb.Append("v ")
                  .Append(v.x.ToString("R", inv)).Append(' ')
                  .Append(v.y.ToString("R", inv)).Append(' ')
                  .Append(v.z.ToString("R", inv)).Append('\n');
            }
            bool hasUv = uvs != null && uvs.Length == verts.Length;
            if (hasUv)
            {
                for (int i = 0; i < uvs.Length; i++)
                {
                    sb.Append("vt ")
                      .Append(uvs[i].x.ToString("R", inv)).Append(' ')
                      .Append(uvs[i].y.ToString("R", inv)).Append('\n');
                }
            }
            bool hasNorm = normals != null && normals.Length == verts.Length;
            if (hasNorm)
            {
                for (int i = 0; i < normals.Length; i++)
                {
                    Vector3 n = normals[i];
                    sb.Append("vn ")
                      .Append(n.x.ToString("R", inv)).Append(' ')
                      .Append(n.y.ToString("R", inv)).Append(' ')
                      .Append(n.z.ToString("R", inv)).Append('\n');
                }
            }

            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int i0 = tris[t] + 1;
                int i1 = tris[t + 1] + 1;
                int i2 = tris[t + 2] + 1;
                sb.Append("f ");
                AppendFaceVert(sb, i0, hasUv, hasNorm); sb.Append(' ');
                AppendFaceVert(sb, i1, hasUv, hasNorm); sb.Append(' ');
                AppendFaceVert(sb, i2, hasUv, hasNorm); sb.Append('\n');
            }

            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        }

        private static void AppendFaceVert(StringBuilder sb, int idx, bool hasUv, bool hasNorm)
        {
            if (hasUv && hasNorm) sb.Append(idx).Append('/').Append(idx).Append('/').Append(idx);
            else if (hasUv) sb.Append(idx).Append('/').Append(idx);
            else if (hasNorm) sb.Append(idx).Append("//").Append(idx);
            else sb.Append(idx);
        }

        private static List<object> SortedList(HashSet<int> set)
        {
            var arr = new List<int>(set);
            arr.Sort();
            var outList = new List<object>(arr.Count);
            for (int i = 0; i < arr.Count; i++) outList.Add(arr[i]);
            return outList;
        }

        private static string GetRelativePath(Transform root, Transform child)
        {
            var parts = new List<string>();
            Transform cur = child;
            while (cur != null && cur != root)
            {
                parts.Add(cur.name);
                cur = cur.parent;
            }
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        private static List<object> Vec3ToList(Vector3 v)
        {
            return new List<object> { (float)Math.Round(v.x, 6), (float)Math.Round(v.y, 6), (float)Math.Round(v.z, 6) };
        }

        private static string SanitizeFileName(string raw)
        {
            return PathGuard.SanitizeFileSegment(raw, "mesh", false);
        }
    }
}
