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
    public sealed class CustomPreviewService
    {
        private sealed class PreviewEntry
        {
            public string Id;
            public string Kind;
            public string AttachBone;
            public GameObject RootObject;
            public Mesh Mesh;
            public Material Material;
            public Texture2D Texture;
            public Renderer Renderer;
        }

        private static readonly string[] KeyReferenceBones = new[]
        {
            "cf_j_head", "cf_s_head", "cf_j_neck", "cf_s_neck",
            "cf_j_spine01", "cf_j_spine02", "cf_j_spine03", "cf_j_hips",
            "a_n_headtop", "a_n_headflont", "a_n_headside",
            "a_n_hair_pony", "a_n_hair_twin_L", "a_n_hair_twin_R", "a_n_hair_pin",
            "a_n_hair_pin_R", "a_n_earrings_L", "a_n_earrings_R", "a_n_megane",
            "a_n_nose", "a_n_mouth", "a_n_neck", "a_n_bust_f", "a_n_back"
        };

        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private readonly IMcpHost _host;
        private readonly CharacterContext _context;
        private readonly Dictionary<string, PreviewEntry> _previews = new Dictionary<string, PreviewEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, bool> _hiddenHairOriginalStates = new Dictionary<int, bool>();

        public CustomPreviewService(IMcpHost host, CharacterContext context)
        {
            _host = host;
            _context = context;
        }

        public Dictionary<string, object> ExportRigReference(string outputDir, bool includeBody, bool includeExistingHair)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            outputDir = PathGuard.ResolveWriteDirectory(
                _host,
                outputDir,
                "rig_reference",
                "ref_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.CreateDirectory(outputDir);

            var exportedMeshes = new Dictionary<string, object>();
            Transform charRoot = chaCtrl.transform;

            // Export head/face guide mesh baked in character-root space
            try
            {
                SkinnedMeshRenderer faceSmr = MeshDeltaService.FindSkinnedMesh(chaCtrl, "cf_O_face");
                string faceObj = Path.Combine(outputDir, "cf_O_face.obj");
                ExportBakedObj(faceSmr, charRoot, faceObj);
                exportedMeshes["face"] = faceObj;
            }
            catch { }

            if (includeBody)
            {
                try
                {
                    SkinnedMeshRenderer bodySmr = MeshDeltaService.FindSkinnedMesh(chaCtrl, "o_body_a");
                    string bodyObj = Path.Combine(outputDir, "o_body_a.obj");
                    ExportBakedObj(bodySmr, charRoot, bodyObj);
                    exportedMeshes["body"] = bodyObj;
                }
                catch { }
            }

            if (includeExistingHair && chaCtrl.objHair != null)
            {
                var hairFiles = new List<object>();
                for (int i = 0; i < chaCtrl.objHair.Length; i++)
                {
                    GameObject hObj = chaCtrl.objHair[i];
                    if (hObj == null) continue;
                    SkinnedMeshRenderer[] hSmrs = hObj.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                    for (int j = 0; j < hSmrs.Length; j++)
                    {
                        if (hSmrs[j] == null || hSmrs[j].sharedMesh == null) continue;
                        string hp = Path.Combine(outputDir, "hair_" + i + "_" + j + "_" + Sanitize(hSmrs[j].name) + ".obj");
                        ExportBakedObj(hSmrs[j], charRoot, hp);
                        hairFiles.Add(hp);
                    }
                }
                exportedMeshes["existingHair"] = hairFiles;
            }

            // Collect key bones & attach points + cf_J_Hair* bones
            var bonesMap = new Dictionary<string, object>(StringComparer.Ordinal);
            Transform[] allTransforms = chaCtrl.GetComponentsInChildren<Transform>(true);
            var keySet = new HashSet<string>(KeyReferenceBones, StringComparer.OrdinalIgnoreCase);

            foreach (Transform t in allTransforms)
            {
                if (t == null) continue;
                bool keep = keySet.Contains(t.name) ||
                            t.name.StartsWith("a_n_", StringComparison.OrdinalIgnoreCase) ||
                            t.name.StartsWith("cf_J_Hair", StringComparison.OrdinalIgnoreCase);
                if (!keep || bonesMap.ContainsKey(t.name)) continue;

                Vector3 rootLocalPos = charRoot.InverseTransformPoint(t.position);
                Quaternion rootLocalRot = Quaternion.Inverse(charRoot.rotation) * t.rotation;

                bonesMap[t.name] = new Dictionary<string, object>
                {
                    { "parent", t.parent != null ? t.parent.name : string.Empty },
                    { "worldPos", Vec3ToList(t.position) },
                    { "worldEuler", Vec3ToList(t.eulerAngles) },
                    { "worldQuat", new List<object> { t.rotation.x, t.rotation.y, t.rotation.z, t.rotation.w } },
                    { "rootLocalPos", Vec3ToList(rootLocalPos) },
                    { "rootLocalEuler", Vec3ToList(rootLocalRot.eulerAngles) },
                    { "localPos", Vec3ToList(t.localPosition) },
                    { "localEuler", Vec3ToList(t.localEulerAngles) },
                    { "localScale", Vec3ToList(t.localScale) }
                };
            }

            var rigRef = new Dictionary<string, object>
            {
                { "schemaVersion", 1 },
                { "exportedAt", DateTime.Now.ToString("o") },
                { "characterName", chaCtrl.fileParam != null ? (chaCtrl.fileParam.fullname ?? string.Empty).Trim() : string.Empty },
                { "coordinateSystem", new Dictionary<string, object>
                    {
                        { "unityUp", "Y" },
                        { "unityForward", "Z" },
                        { "unityHandedness", "left" },
                        { "unitScaleMeters", 1.0 },
                        { "unityToBlenderPosition", "x_bl = -x_u, y_bl = -z_u, z_bl = y_u" },
                        { "blenderToUnityPosition", "x_u = -x_bl, y_u = z_bl, z_u = -y_bl" }
                    }
                },
                { "characterRoot", new Dictionary<string, object>
                    {
                        { "worldPos", Vec3ToList(charRoot.position) },
                        { "worldEuler", Vec3ToList(charRoot.eulerAngles) }
                    }
                },
                { "meshes", exportedMeshes },
                { "bones", bonesMap }
            };

            string refJsonPath = Path.Combine(outputDir, "rig_reference.json");
            File.WriteAllText(refJsonPath, MiniJson.Serialize(rigRef), Utf8NoBom);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "outputDir", outputDir },
                { "rigReferencePath", refJsonPath },
                { "meshes", exportedMeshes },
                { "boneCount", bonesMap.Count }
            };
        }

        public Dictionary<string, object> PreviewCustomMesh(Dictionary<string, object> args)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();

            string id = JsonArgs.GetString(args, "id", "preview_" + DateTime.Now.ToString("HHmmss"));
            string rawMeshPath = JsonArgs.GetString(args, "mesh_path", JsonArgs.GetString(args, "meshPath", null));
            string meshPath = PathGuard.ResolveReadFile(_host, rawMeshPath, "preview", PathGuard.PreviewMeshExtensions, PathGuard.MaxMeshBytes);

            string rawTexturePath = JsonArgs.GetString(args, "texture_path", JsonArgs.GetString(args, "texturePath", null));
            string texturePath = !string.IsNullOrEmpty(rawTexturePath)
                ? PathGuard.ResolveReadFile(_host, rawTexturePath, "preview", PathGuard.TextureExtensions, PathGuard.MaxTextureBytes)
                : null;
            string kind = JsonArgs.GetString(args, "kind", "accessory").Trim().ToLowerInvariant();
            string attachBone = JsonArgs.GetString(args, "attach_bone", JsonArgs.GetString(args, "attachBone", "cf_j_head"));
            string shaderTemplate = JsonArgs.GetString(args, "shader_template", JsonArgs.GetString(args, "shaderTemplate", kind == "hair" ? "hair" : "accessory"));

            // Replace existing preview with same id cleanly
            if (_previews.ContainsKey(id))
            {
                RemoveSinglePreview(id);
            }

            List<string> boneNames = null;
            Mesh mesh = LoadMeshFromFile(meshPath, out boneNames);

            Transform parentBone = CameraCaptureService.FindTransformRecursive(chaCtrl.transform, attachBone);
            if (parentBone == null)
            {
                parentBone = chaCtrl.objHeadBone != null ? chaCtrl.objHeadBone.transform : chaCtrl.transform;
            }

            var go = new GameObject("KoikatsuMCP_Preview_" + id);
            go.layer = chaCtrl.objHead != null ? chaCtrl.objHead.layer : parentBone.gameObject.layer;
            go.transform.SetParent(parentBone, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localEulerAngles = Vector3.zero;
            go.transform.localScale = Vector3.one;

            Vector3 v;
            if (args.ContainsKey("pos") && JsonArgs.TryParseVector3(args["pos"], out v)) go.transform.localPosition = v;
            if (args.ContainsKey("rot") && JsonArgs.TryParseVector3(args["rot"], out v)) go.transform.localEulerAngles = v;
            if (args.ContainsKey("scale") && JsonArgs.TryParseVector3(args["scale"], out v)) go.transform.localScale = v;

            Material mat = CloneKoikatsuMaterial(chaCtrl, shaderTemplate);
            // Ensure donor cutout alpha masks don't clip custom preview geometry unexpectedly
            if (mat.HasProperty("_AlphaMask")) mat.SetTexture("_AlphaMask", Texture2D.whiteTexture);
            if (mat.HasProperty("_ColorMask")) mat.SetTexture("_ColorMask", Texture2D.whiteTexture);
            if (mat.HasProperty("_DetailMask")) mat.SetTexture("_DetailMask", Texture2D.blackTexture);

            Texture2D tex = null;
            if (!string.IsNullOrEmpty(texturePath))
            {
                if (!File.Exists(texturePath)) throw new FileNotFoundException("Texture file not found: " + texturePath);
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                tex.LoadImage(File.ReadAllBytes(texturePath));
                tex.Apply();
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            }

            Color col;
            if (args.ContainsKey("color") && JsonArgs.TryParseColor(args["color"], out col))
            {
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
                if (mat.HasProperty("_Color2")) mat.SetColor("_Color2", col);
                if (mat.HasProperty("_Color3")) mat.SetColor("_Color3", col);
                if (mat.HasProperty("_Color4")) mat.SetColor("_Color4", col);
                if (mat.HasProperty("_ShadowColor")) mat.SetColor("_ShadowColor", new Color(col.r * 0.78f, col.g * 0.78f, col.b * 0.78f, col.a));
                if (mat.HasProperty("_LineColor")) mat.SetColor("_LineColor", new Color(col.r * 0.45f, col.g * 0.45f, col.b * 0.45f, 1f));
            }

            Renderer renderer;
            if (boneNames != null && boneNames.Count > 0 && mesh.boneWeights != null && mesh.boneWeights.Length == mesh.vertexCount)
            {
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                Transform[] resolvedBones = new Transform[boneNames.Count];
                Matrix4x4[] bindPoses = new Matrix4x4[boneNames.Count];
                for (int i = 0; i < boneNames.Count; i++)
                {
                    Transform b = CameraCaptureService.FindTransformRecursive(chaCtrl.transform, boneNames[i]) ?? parentBone;
                    resolvedBones[i] = b;
                    bindPoses[i] = b.worldToLocalMatrix * go.transform.localToWorldMatrix;
                }
                mesh.bindposes = bindPoses;
                smr.bones = resolvedBones;
                smr.rootBone = parentBone;
                smr.sharedMesh = mesh;
                smr.sharedMaterial = mat;
                renderer = smr;
            }
            else
            {
                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                renderer = mr;
            }

            // Optional temporary hiding of vanilla hair parts
            var hiddenSlots = new List<object>();
            var hideList = JsonArgs.AsList(args.ContainsKey("hide_hair_parts") ? args["hide_hair_parts"] : (args.ContainsKey("hideHairParts") ? args["hideHairParts"] : null));
            if (hideList != null && chaCtrl.objHair != null)
            {
                foreach (object item in hideList)
                {
                    int hairIdx = ParseHairPartIndex(item != null ? item.ToString() : string.Empty);
                    if (hairIdx >= 0 && hairIdx < chaCtrl.objHair.Length && chaCtrl.objHair[hairIdx] != null)
                    {
                        if (!_hiddenHairOriginalStates.ContainsKey(hairIdx))
                        {
                            _hiddenHairOriginalStates[hairIdx] = chaCtrl.objHair[hairIdx].activeSelf;
                        }
                        chaCtrl.objHair[hairIdx].SetActive(false);
                        hiddenSlots.Add(hairIdx);
                    }
                }
            }

            _previews[id] = new PreviewEntry
            {
                Id = id,
                Kind = kind,
                AttachBone = parentBone.name,
                RootObject = go,
                Mesh = mesh,
                Material = mat,
                Texture = tex,
                Renderer = renderer
            };

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "id", id },
                { "kind", kind },
                { "attachBone", parentBone.name },
                { "shader", mat.shader != null ? mat.shader.name : string.Empty },
                { "vertexCount", mesh.vertexCount },
                { "triangleCount", mesh.triangles.Length / 3 },
                { "hiddenHairParts", hiddenSlots },
                { "pos", Vec3ToList(go.transform.localPosition) },
                { "rot", Vec3ToList(go.transform.localEulerAngles) },
                { "scale", Vec3ToList(go.transform.localScale) }
            };
        }

        public Dictionary<string, object> UpdateCustomPreview(Dictionary<string, object> args)
        {
            string id = JsonArgs.GetString(args, "id", null);
            if (string.IsNullOrEmpty(id) || !_previews.ContainsKey(id))
            {
                throw new InvalidOperationException("Preview mesh '" + (id ?? "<null>") + "' not found.");
            }
            PreviewEntry entry = _previews[id];
            if (entry.RootObject == null)
            {
                _previews.Remove(id);
                throw new InvalidOperationException("Preview mesh '" + id + "' was destroyed.");
            }

            Vector3 v;
            if (args.ContainsKey("pos") && JsonArgs.TryParseVector3(args["pos"], out v)) entry.RootObject.transform.localPosition = v;
            if (args.ContainsKey("rot") && JsonArgs.TryParseVector3(args["rot"], out v)) entry.RootObject.transform.localEulerAngles = v;
            if (args.ContainsKey("scale") && JsonArgs.TryParseVector3(args["scale"], out v)) entry.RootObject.transform.localScale = v;

            if (args.ContainsKey("visible") && args["visible"] != null)
            {
                entry.RootObject.SetActive(JsonArgs.GetBool(args, "visible", true));
            }

            Color col;
            if (args.ContainsKey("color") && JsonArgs.TryParseColor(args["color"], out col) && entry.Material != null)
            {
                if (entry.Material.HasProperty("_Color")) entry.Material.SetColor("_Color", col);
                if (entry.Material.HasProperty("_Color2")) entry.Material.SetColor("_Color2", col);
            }

            string rawTexPath = JsonArgs.GetString(args, "texture_path", JsonArgs.GetString(args, "texturePath", null));
            if (!string.IsNullOrEmpty(rawTexPath))
            {
                string texPath = PathGuard.ResolveReadFile(_host, rawTexPath, "preview", PathGuard.TextureExtensions, PathGuard.MaxTextureBytes);
                if (entry.Texture != null) UnityEngine.Object.Destroy(entry.Texture);
                entry.Texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                entry.Texture.LoadImage(File.ReadAllBytes(texPath));
                entry.Texture.Apply();
                if (entry.Material != null && entry.Material.HasProperty("_MainTex"))
                {
                    entry.Material.SetTexture("_MainTex", entry.Texture);
                }
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "id", id },
                { "visible", entry.RootObject.activeSelf },
                { "pos", Vec3ToList(entry.RootObject.transform.localPosition) },
                { "rot", Vec3ToList(entry.RootObject.transform.localEulerAngles) },
                { "scale", Vec3ToList(entry.RootObject.transform.localScale) }
            };
        }

        public Dictionary<string, object> ClearCustomPreview(string id)
        {
            string target = string.IsNullOrEmpty(id) ? "all" : id.Trim();
            var removed = new List<object>();

            if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string key in new List<string>(_previews.Keys))
                {
                    RemoveSinglePreview(key);
                    removed.Add(key);
                }
            }
            else if (_previews.ContainsKey(target))
            {
                RemoveSinglePreview(target);
                removed.Add(target);
            }

            int restoredHairCount = 0;
            if (_previews.Count == 0 && _hiddenHairOriginalStates.Count > 0)
            {
                ChaControl chaCtrl = _context.GetActiveCharacter();
                if (chaCtrl != null && chaCtrl.objHair != null)
                {
                    foreach (var kv in _hiddenHairOriginalStates)
                    {
                        if (kv.Key >= 0 && kv.Key < chaCtrl.objHair.Length && chaCtrl.objHair[kv.Key] != null)
                        {
                            chaCtrl.objHair[kv.Key].SetActive(kv.Value);
                            restoredHairCount++;
                        }
                    }
                }
                _hiddenHairOriginalStates.Clear();
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "target", target },
                { "removedCount", removed.Count },
                { "removedIds", removed },
                { "restoredHairPartCount", restoredHairCount }
            };
        }

        public void Shutdown()
        {
            try { ClearCustomPreview("all"); } catch { }
        }

        private void RemoveSinglePreview(string key)
        {
            PreviewEntry e;
            if (!_previews.TryGetValue(key, out e)) return;
            if (e.RootObject != null) UnityEngine.Object.Destroy(e.RootObject);
            if (e.Mesh != null) UnityEngine.Object.Destroy(e.Mesh);
            if (e.Material != null) UnityEngine.Object.Destroy(e.Material);
            if (e.Texture != null) UnityEngine.Object.Destroy(e.Texture);
            _previews.Remove(key);
        }

        private static Material CloneKoikatsuMaterial(ChaControl chaCtrl, string template)
        {
            string t = (template ?? "accessory").Trim().ToLowerInvariant();
            Material src = null;

            if (t == "hair" && chaCtrl.objHair != null)
            {
                for (int i = 0; i < chaCtrl.objHair.Length && src == null; i++)
                {
                    if (chaCtrl.objHair[i] == null) continue;
                    Renderer r = chaCtrl.objHair[i].GetComponentInChildren<Renderer>(false);
                    if (r != null && r.sharedMaterial != null) src = r.sharedMaterial;
                }
            }

            if (src == null && t == "accessory" && chaCtrl.objAccessory != null)
            {
                for (int i = 0; i < chaCtrl.objAccessory.Length && src == null; i++)
                {
                    if (chaCtrl.objAccessory[i] == null) continue;
                    Renderer r = chaCtrl.objAccessory[i].GetComponentInChildren<Renderer>(false);
                    if (r != null && r.sharedMaterial != null) src = r.sharedMaterial;
                }
            }

            if (src == null && chaCtrl.objClothes != null)
            {
                for (int i = 0; i < chaCtrl.objClothes.Length && src == null; i++)
                {
                    if (chaCtrl.objClothes[i] == null) continue;
                    Renderer r = chaCtrl.objClothes[i].GetComponentInChildren<Renderer>(false);
                    if (r != null && r.sharedMaterial != null) src = r.sharedMaterial;
                }
            }

            if (src != null)
            {
                Material clone = new Material(src);
                clone.name = "KoikatsuMCP_PreviewMat_" + t;
                return clone;
            }

            Shader sh = Shader.Find("Shader Forge/main_hair")
                        ?? Shader.Find("Shader Forge/main_opaque")
                        ?? Shader.Find("Standard");
            return new Material(sh);
        }

        private static void ExportBakedObj(SkinnedMeshRenderer smr, Transform charRoot, string outPath)
        {
            Mesh baked = new Mesh();
            try
            {
                smr.BakeMesh(baked);
                Vector3[] v = baked.vertices;
                Transform tr = smr.transform;
                for (int i = 0; i < v.Length; i++)
                {
                    v[i] = charRoot.InverseTransformPoint(tr.TransformPoint(v[i]));
                }
                MeshDeltaService.WriteObjFile(outPath, smr.name, v, baked.normals, baked.uv, baked.triangles);
            }
            finally
            {
                UnityEngine.Object.Destroy(baked);
            }
        }

        private static Mesh LoadMeshFromFile(string path, out List<string> boneNames)
        {
            boneNames = null;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".json")
            {
                return LoadMeshFromJson(path, out boneNames);
            }
            return LoadMeshFromObj(path);
        }

        private static Mesh LoadMeshFromJson(string path, out List<string> boneNames)
        {
            boneNames = null;
            var obj = JsonArgs.AsObject(MiniJson.Deserialize(File.ReadAllText(path, Encoding.UTF8)));
            if (obj == null) throw new FormatException("Invalid mesh JSON: " + path);

            var vList = JsonArgs.AsList(obj.ContainsKey("vertices") ? obj["vertices"] : null);
            var tList = JsonArgs.AsList(obj.ContainsKey("triangles") ? obj["triangles"] : null);
            if (vList == null || tList == null || vList.Count == 0)
            {
                throw new FormatException("Mesh JSON must contain non-empty 'vertices' and 'triangles'.");
            }

            var verts = new Vector3[vList.Count];
            for (int i = 0; i < vList.Count; i++) JsonArgs.TryParseVector3(vList[i], out verts[i]);

            var tris = new int[tList.Count];
            for (int i = 0; i < tList.Count; i++) JsonArgs.TryToInt(tList[i], out tris[i]);

            var mesh = new Mesh();
            mesh.name = Path.GetFileNameWithoutExtension(path);
            mesh.vertices = verts;
            mesh.triangles = tris;

            var uvList = JsonArgs.AsList(obj.ContainsKey("uv") ? obj["uv"] : null);
            if (uvList != null && uvList.Count == verts.Length)
            {
                var uvs = new Vector2[uvList.Count];
                for (int i = 0; i < uvList.Count; i++) JsonArgs.TryParseVector2(uvList[i], out uvs[i]);
                mesh.uv = uvs;
            }

            var nList = JsonArgs.AsList(obj.ContainsKey("normals") ? obj["normals"] : null);
            if (nList != null && nList.Count == verts.Length)
            {
                var norms = new Vector3[nList.Count];
                for (int i = 0; i < nList.Count; i++) JsonArgs.TryParseVector3(nList[i], out norms[i]);
                mesh.normals = norms;
            }
            else
            {
                mesh.RecalculateNormals();
            }

            var bnList = JsonArgs.AsList(obj.ContainsKey("boneNames") ? obj["boneNames"] : null);
            var bwList = JsonArgs.AsList(obj.ContainsKey("boneWeights") ? obj["boneWeights"] : null);
            if (bnList != null && bwList != null && bwList.Count == verts.Length)
            {
                boneNames = new List<string>();
                for (int i = 0; i < bnList.Count; i++) boneNames.Add(bnList[i] != null ? bnList[i].ToString() : string.Empty);

                var bws = new BoneWeight[bwList.Count];
                for (int i = 0; i < bwList.Count; i++)
                {
                    var row = JsonArgs.AsList(bwList[i]);
                    if (row != null && row.Count >= 2)
                    {
                        BoneWeight bw = new BoneWeight();
                        int bi; float w;
                        if (JsonArgs.TryToInt(row[0], out bi)) bw.boneIndex0 = bi;
                        if (JsonArgs.TryToFloat(row[1], out w)) bw.weight0 = w;
                        if (row.Count >= 4) { if (JsonArgs.TryToInt(row[2], out bi)) bw.boneIndex1 = bi; if (JsonArgs.TryToFloat(row[3], out w)) bw.weight1 = w; }
                        if (row.Count >= 6) { if (JsonArgs.TryToInt(row[4], out bi)) bw.boneIndex2 = bi; if (JsonArgs.TryToFloat(row[5], out w)) bw.weight2 = w; }
                        if (row.Count >= 8) { if (JsonArgs.TryToInt(row[6], out bi)) bw.boneIndex3 = bi; if (JsonArgs.TryToFloat(row[7], out w)) bw.weight3 = w; }
                        bws[i] = bw;
                    }
                }
                mesh.boneWeights = bws;
            }

            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh LoadMeshFromObj(string path)
        {
            var rawV = new List<Vector3>();
            var rawVt = new List<Vector2>();
            var rawVn = new List<Vector3>();

            var outV = new List<Vector3>();
            var outVt = new List<Vector2>();
            var outVn = new List<Vector3>();
            var outTris = new List<int>();
            var dedup = new Dictionary<string, int>(StringComparer.Ordinal);
            bool anyUv = false;
            bool anyNorm = false;

            var inv = CultureInfo.InvariantCulture;
            foreach (string rawLine in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line[0] == '#') continue;
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;

                if (parts[0] == "v" && parts.Length >= 4)
                {
                    rawV.Add(new Vector3(
                        float.Parse(parts[1], inv),
                        float.Parse(parts[2], inv),
                        float.Parse(parts[3], inv)));
                }
                else if (parts[0] == "vt" && parts.Length >= 3)
                {
                    rawVt.Add(new Vector2(float.Parse(parts[1], inv), float.Parse(parts[2], inv)));
                }
                else if (parts[0] == "vn" && parts.Length >= 4)
                {
                    rawVn.Add(new Vector3(
                        float.Parse(parts[1], inv),
                        float.Parse(parts[2], inv),
                        float.Parse(parts[3], inv)));
                }
                else if (parts[0] == "f" && parts.Length >= 4)
                {
                    int[] poly = new int[parts.Length - 1];
                    for (int i = 1; i < parts.Length; i++)
                    {
                        string token = parts[i];
                        int idx;
                        if (!dedup.TryGetValue(token, out idx))
                        {
                            string[] comps = token.Split('/');
                            int vi = ResolveObjIndex(int.Parse(comps[0], inv), rawV.Count);
                            int ti = comps.Length > 1 && !string.IsNullOrEmpty(comps[1]) ? ResolveObjIndex(int.Parse(comps[1], inv), rawVt.Count) : -1;
                            int ni = comps.Length > 2 && !string.IsNullOrEmpty(comps[2]) ? ResolveObjIndex(int.Parse(comps[2], inv), rawVn.Count) : -1;

                            idx = outV.Count;
                            outV.Add(vi >= 0 && vi < rawV.Count ? rawV[vi] : Vector3.zero);
                            if (ti >= 0 && ti < rawVt.Count) { outVt.Add(rawVt[ti]); anyUv = true; } else outVt.Add(Vector2.zero);
                            if (ni >= 0 && ni < rawVn.Count) { outVn.Add(rawVn[ni]); anyNorm = true; } else outVn.Add(Vector3.up);
                            dedup[token] = idx;
                        }
                        poly[i - 1] = idx;
                    }
                    // Fan triangulate n-gons
                    for (int i = 1; i + 1 < poly.Length; i++)
                    {
                        outTris.Add(poly[0]);
                        outTris.Add(poly[i]);
                        outTris.Add(poly[i + 1]);
                    }
                }
            }

            if (outV.Count == 0 || outTris.Count == 0)
            {
                throw new FormatException("OBJ file contains no valid geometry: " + path);
            }

            var mesh = new Mesh();
            mesh.name = Path.GetFileNameWithoutExtension(path);
            mesh.vertices = outV.ToArray();
            mesh.triangles = outTris.ToArray();
            if (anyUv) mesh.uv = outVt.ToArray();
            if (anyNorm) mesh.normals = outVn.ToArray();
            else mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static int ResolveObjIndex(int objIdx, int count)
        {
            return objIdx > 0 ? objIdx - 1 : count + objIdx;
        }

        private static int ParseHairPartIndex(string s)
        {
            switch ((s ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "back": case "b": case "0": return 0;
                case "front": case "f": case "1": return 1;
                case "side": case "s": case "2": return 2;
                case "ext": case "option": case "ahoge": case "o": case "3": return 3;
                default: return -1;
            }
        }

        private static List<object> Vec3ToList(Vector3 v)
        {
            return new List<object> { (float)Math.Round(v.x, 5), (float)Math.Round(v.y, 5), (float)Math.Round(v.z, 5) };
        }

        private static string Sanitize(string s)
        {
            return PathGuard.SanitizeFileSegment(s, "mesh", false);
        }
    }
}
