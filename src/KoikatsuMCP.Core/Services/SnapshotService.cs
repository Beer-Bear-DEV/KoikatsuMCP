using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using KoikatsuMCP.Contracts;
using KoikatsuMCP.Core.Protocol;

namespace KoikatsuMCP.Core.Services
{
    public sealed class SnapshotRecord
    {
        public string Name;
        public string CreatedAt;
        public string CharacterName;
        public float[] FaceValues;
        public float[] BodyValues;
        public float BustSoftness;
        public float BustWeight;
        public List<object> AbmxModifiers;
        public List<object> Accessories;
        public Dictionary<string, object> MeshDeltas;
        public Dictionary<string, object> Expression;
        public Dictionary<string, object> HairParts;
        public Dictionary<string, object> FaceParts;
    }

    public sealed class SnapshotService
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private readonly IMcpHost _host;
        private readonly CharacterContext _context;
        private readonly ShapeParamService _shapeService;
        private readonly AbmxService _abmxService;
        private readonly AccessoryService _accessoryService;
        private readonly MeshDeltaService _meshDeltaService;
        private readonly ExpressionService _expressionService;
        private readonly HairFacePartService _hairFacePartService;
        private readonly Dictionary<string, SnapshotRecord> _memorySnapshots =
            new Dictionary<string, SnapshotRecord>(StringComparer.OrdinalIgnoreCase);

        public SnapshotService(
            IMcpHost host,
            CharacterContext context,
            ShapeParamService shapeService,
            AbmxService abmxService,
            AccessoryService accessoryService,
            MeshDeltaService meshDeltaService,
            ExpressionService expressionService,
            HairFacePartService hairFacePartService)
        {
            _host = host;
            _context = context;
            _shapeService = shapeService;
            _abmxService = abmxService;
            _accessoryService = accessoryService;
            _meshDeltaService = meshDeltaService;
            _expressionService = expressionService;
            _hairFacePartService = hairFacePartService;
        }

        private string SnapshotsDir
        {
            get
            {
                string dir = Path.Combine(_host.UserDataMcpDir, "snapshots");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public Dictionary<string, object> SaveSnapshot(string name, bool saveToDisk)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            string snapName = SanitizeName(string.IsNullOrEmpty(name)
                ? "snap_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")
                : name);

            List<object> abmx = _abmxService != null ? _abmxService.ExportSnapshot(chaCtrl) : new List<object>();
            List<object> accs = _accessoryService != null ? _accessoryService.ExportAccessoriesSnapshot(chaCtrl) : new List<object>();
            Dictionary<string, object> deltas = _meshDeltaService != null ? _meshDeltaService.ExportActiveDeltasPayload("all") : new Dictionary<string, object>();
            Dictionary<string, object> expr = _expressionService != null ? _expressionService.ExportSnapshot(chaCtrl) : new Dictionary<string, object>();
            Dictionary<string, object> hairParts = _hairFacePartService != null ? _hairFacePartService.ExportHairSnapshot(chaCtrl) : new Dictionary<string, object>();
            Dictionary<string, object> faceParts = _hairFacePartService != null ? _hairFacePartService.ExportFaceSnapshot(chaCtrl) : new Dictionary<string, object>();

            var rec = new SnapshotRecord
            {
                Name = snapName,
                CreatedAt = DateTime.Now.ToString("o"),
                CharacterName = chaCtrl.fileParam != null ? (chaCtrl.fileParam.fullname ?? string.Empty).Trim() : string.Empty,
                FaceValues = (float[])chaCtrl.fileFace.shapeValueFace.Clone(),
                BodyValues = (float[])chaCtrl.fileBody.shapeValueBody.Clone(),
                BustSoftness = chaCtrl.fileBody.bustSoftness,
                BustWeight = chaCtrl.fileBody.bustWeight,
                AbmxModifiers = abmx,
                Accessories = accs,
                MeshDeltas = deltas,
                Expression = expr,
                HairParts = hairParts,
                FaceParts = faceParts
            };

            _memorySnapshots[snapName] = rec;

            string filePath = null;
            if (saveToDisk)
            {
                filePath = Path.Combine(SnapshotsDir, snapName + ".json");
                File.WriteAllText(filePath, MiniJson.Serialize(ToJson(rec)), Utf8NoBom);
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "name", rec.Name },
                { "createdAt", rec.CreatedAt },
                { "characterName", rec.CharacterName },
                { "faceCount", rec.FaceValues.Length },
                { "bodyCount", rec.BodyValues.Length },
                { "abmxCount", abmx.Count },
                { "accessorySlotCount", accs.Count },
                { "meshDeltaCount", deltas.Count },
                { "hasExpression", expr.Count > 0 },
                { "hasHairParts", hairParts.Count > 0 },
                { "hasFaceParts", faceParts.Count > 0 },
                { "savedToDisk", saveToDisk },
                { "filePath", filePath ?? string.Empty }
            };
        }

        public Dictionary<string, object> ListSnapshots()
        {
            var seen = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in _memorySnapshots)
            {
                seen[kv.Key] = new Dictionary<string, object>
                {
                    { "name", kv.Value.Name },
                    { "createdAt", kv.Value.CreatedAt },
                    { "characterName", kv.Value.CharacterName },
                    { "inMemory", true },
                    { "onDisk", false }
                };
            }

            if (Directory.Exists(SnapshotsDir))
            {
                foreach (string file in Directory.GetFiles(SnapshotsDir, "*.json"))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    Dictionary<string, object> entry;
                    if (seen.TryGetValue(name, out entry))
                    {
                        entry["onDisk"] = true;
                        entry["filePath"] = file;
                    }
                    else
                    {
                        string createdAt = File.GetLastWriteTime(file).ToString("o");
                        string charName = string.Empty;
                        try
                        {
                            var parsed = JsonArgs.AsObject(MiniJson.Deserialize(File.ReadAllText(file, Encoding.UTF8)));
                            if (parsed != null)
                            {
                                createdAt = JsonArgs.GetString(parsed, "createdAt", createdAt);
                                charName = JsonArgs.GetString(parsed, "characterName", string.Empty);
                            }
                        }
                        catch { }

                        seen[name] = new Dictionary<string, object>
                        {
                            { "name", name },
                            { "createdAt", createdAt },
                            { "characterName", charName },
                            { "inMemory", false },
                            { "onDisk", true },
                            { "filePath", file }
                        };
                    }
                }
            }

            var list = new List<object>();
            foreach (var v in seen.Values) list.Add(v);
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "count", list.Count },
                { "snapshots", list }
            };
        }

        public Dictionary<string, object> RestoreSnapshot(
            string name,
            bool restoreFace,
            bool restoreBody,
            bool restoreAbmx,
            bool restoreAccessories,
            bool restoreMeshDeltas,
            bool restoreExpression = true,
            bool restoreHairParts = true,
            bool restoreFaceParts = true)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("Snapshot 'name' is required.");
            }

            ChaControl chaCtrl = _context.RequireActiveCharacter();
            string safeName = SanitizeName(name);
            SnapshotRecord rec = LoadRecord(safeName);
            if (rec == null)
            {
                throw new FileNotFoundException("Snapshot not found: " + safeName);
            }

            // Restore face parts first so any head_id ChangeHead reload happens before sliders, expression, and mesh deltas.
            bool restoredFaceParts = false;
            if (restoreFaceParts && _hairFacePartService != null && rec.FaceParts != null && rec.FaceParts.Count > 0)
            {
                restoredFaceParts = _hairFacePartService.RestoreFaceSnapshot(chaCtrl, rec.FaceParts);
            }

            int restoredHairParts = 0;
            if (restoreHairParts && _hairFacePartService != null && rec.HairParts != null && rec.HairParts.Count > 0)
            {
                restoredHairParts = _hairFacePartService.RestoreHairSnapshot(chaCtrl, rec.HairParts);
            }

            if (restoreFace && rec.FaceValues != null)
            {
                _shapeService.ApplyFaceArray(chaCtrl, rec.FaceValues);
            }
            if (restoreBody && rec.BodyValues != null)
            {
                _shapeService.ApplyBodyArray(chaCtrl, rec.BodyValues, rec.BustSoftness, rec.BustWeight);
            }

            bool restoredExpression = false;
            if (restoreExpression && _expressionService != null && rec.Expression != null && rec.Expression.Count > 0)
            {
                restoredExpression = _expressionService.RestoreSnapshot(chaCtrl, rec.Expression);
            }

            int restoredAbmx = 0;
            if (restoreAbmx && _abmxService != null && _abmxService.IsAvailable && rec.AbmxModifiers != null)
            {
                restoredAbmx = _abmxService.RestoreSnapshot(chaCtrl, rec.AbmxModifiers);
            }

            int restoredAccs = 0;
            if (restoreAccessories && _accessoryService != null && rec.Accessories != null)
            {
                restoredAccs = _accessoryService.RestoreAccessoriesSnapshot(chaCtrl, rec.Accessories);
            }

            int restoredDeltas = 0;
            if (restoreMeshDeltas && _meshDeltaService != null && rec.MeshDeltas != null)
            {
                restoredDeltas = _meshDeltaService.RestoreActiveDeltasPayload(rec.MeshDeltas, true, true);
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "name", rec.Name },
                { "restoredFace", restoreFace && rec.FaceValues != null },
                { "restoredBody", restoreBody && rec.BodyValues != null },
                { "faceCount", rec.FaceValues != null ? rec.FaceValues.Length : 0 },
                { "bodyCount", rec.BodyValues != null ? rec.BodyValues.Length : 0 },
                { "restoredAbmxCount", restoredAbmx },
                { "restoredAccessoryCount", restoredAccs },
                { "restoredMeshDeltaCount", restoredDeltas },
                { "restoredExpression", restoredExpression },
                { "restoredHairPartCount", restoredHairParts },
                { "restoredFaceParts", restoredFaceParts }
            };
        }

        public Dictionary<string, object> DeleteSnapshot(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("Snapshot 'name' is required.");
            }
            string safeName = SanitizeName(name);
            bool removedMem = _memorySnapshots.Remove(safeName);
            bool removedDisk = false;
            string filePath = Path.Combine(SnapshotsDir, safeName + ".json");
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
                removedDisk = true;
            }
            return new Dictionary<string, object>
            {
                { "ok", removedMem || removedDisk },
                { "name", safeName },
                { "removedFromMemory", removedMem },
                { "removedFromDisk", removedDisk }
            };
        }

        private SnapshotRecord LoadRecord(string safeName)
        {
            SnapshotRecord rec;
            if (_memorySnapshots.TryGetValue(safeName, out rec))
            {
                return rec;
            }

            string filePath = Path.Combine(SnapshotsDir, safeName + ".json");
            if (!File.Exists(filePath)) return null;

            var parsed = JsonArgs.AsObject(MiniJson.Deserialize(File.ReadAllText(filePath, Encoding.UTF8)));
            if (parsed == null) return null;

            rec = FromJson(parsed, safeName);
            _memorySnapshots[safeName] = rec;
            return rec;
        }

        private static Dictionary<string, object> ToJson(SnapshotRecord rec)
        {
            var faceList = new List<object>();
            if (rec.FaceValues != null) foreach (float f in rec.FaceValues) faceList.Add(f);
            var bodyList = new List<object>();
            if (rec.BodyValues != null) foreach (float f in rec.BodyValues) bodyList.Add(f);

            return new Dictionary<string, object>
            {
                { "schemaVersion", 3 },
                { "name", rec.Name },
                { "createdAt", rec.CreatedAt },
                { "characterName", rec.CharacterName },
                { "faceValues", faceList },
                { "bodyValues", bodyList },
                { "bustSoftness", rec.BustSoftness },
                { "bustWeight", rec.BustWeight },
                { "abmxModifiers", rec.AbmxModifiers ?? new List<object>() },
                { "accessories", rec.Accessories ?? new List<object>() },
                { "meshDeltas", rec.MeshDeltas ?? new Dictionary<string, object>() },
                { "expression", rec.Expression ?? new Dictionary<string, object>() },
                { "hairParts", rec.HairParts ?? new Dictionary<string, object>() },
                { "faceParts", rec.FaceParts ?? new Dictionary<string, object>() }
            };
        }

        private static SnapshotRecord FromJson(Dictionary<string, object> obj, string fallbackName)
        {
            var rec = new SnapshotRecord
            {
                Name = JsonArgs.GetString(obj, "name", fallbackName),
                CreatedAt = JsonArgs.GetString(obj, "createdAt", string.Empty),
                CharacterName = JsonArgs.GetString(obj, "characterName", string.Empty),
                BustSoftness = JsonArgs.GetFloat(obj, "bustSoftness", 0.5f),
                BustWeight = JsonArgs.GetFloat(obj, "bustWeight", 0.5f),
                AbmxModifiers = JsonArgs.AsList(obj.ContainsKey("abmxModifiers") ? obj["abmxModifiers"] : null),
                Accessories = JsonArgs.AsList(obj.ContainsKey("accessories") ? obj["accessories"] : null),
                MeshDeltas = JsonArgs.AsObject(obj.ContainsKey("meshDeltas") ? obj["meshDeltas"] : null),
                Expression = JsonArgs.AsObject(obj.ContainsKey("expression") ? obj["expression"] : null),
                HairParts = JsonArgs.AsObject(obj.ContainsKey("hairParts") ? obj["hairParts"] : (obj.ContainsKey("hair_parts") ? obj["hair_parts"] : null)),
                FaceParts = JsonArgs.AsObject(obj.ContainsKey("faceParts") ? obj["faceParts"] : (obj.ContainsKey("face_parts") ? obj["face_parts"] : null))
            };

            var faceList = JsonArgs.AsList(obj.ContainsKey("faceValues") ? obj["faceValues"] : null);
            if (faceList != null)
            {
                rec.FaceValues = new float[faceList.Count];
                for (int i = 0; i < faceList.Count; i++)
                {
                    float v;
                    JsonArgs.TryToFloat(faceList[i], out v);
                    rec.FaceValues[i] = v;
                }
            }

            var bodyList = JsonArgs.AsList(obj.ContainsKey("bodyValues") ? obj["bodyValues"] : null);
            if (bodyList != null)
            {
                rec.BodyValues = new float[bodyList.Count];
                for (int i = 0; i < bodyList.Count; i++)
                {
                    float v;
                    JsonArgs.TryToFloat(bodyList[i], out v);
                    rec.BodyValues[i] = v;
                }
            }

            return rec;
        }

        private static string SanitizeName(string raw)
        {
            return PathGuard.SanitizeFileSegment(raw, "snapshot", true);
        }
    }
}
