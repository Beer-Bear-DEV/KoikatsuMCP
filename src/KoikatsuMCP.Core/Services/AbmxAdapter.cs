using System;
using System.Collections.Generic;
using KKABMX.Core;
using KoikatsuMCP.Core.Protocol;
using UnityEngine;

namespace KoikatsuMCP.Core.Services
{
    /// <summary>
    /// Isolated adapter for KKABMX v5.x so absence of KKABMX.dll never breaks JIT.
    /// </summary>
    internal static class AbmxAdapter
    {
        private static readonly Dictionary<string, string> BoneAliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "head", "cf_s_head" },
                { "upper_head", "cf_J_FaceUp_ty" },
                { "upper head", "cf_J_FaceUp_ty" },
                { "neck", "cf_s_neck" },
                { "waist01", "cf_s_waist01" },
                { "waist02", "cf_s_waist02" },
                { "shoulder_l", "cf_s_shoulder02_L" },
                { "shoulder_r", "cf_s_shoulder02_R" }
            };

        private static BoneController GetController(ChaControl chaCtrl)
        {
            BoneController ctrl = chaCtrl.GetComponent<BoneController>();
            if (ctrl == null)
            {
                throw new InvalidOperationException("KKABMX BoneController component not found on active character.");
            }
            return ctrl;
        }

        private static ChaFileDefine.CoordinateType CurrentCoord(ChaControl chaCtrl)
        {
            return chaCtrl.fileStatus != null
                ? (ChaFileDefine.CoordinateType)chaCtrl.fileStatus.coordinateType
                : (ChaFileDefine.CoordinateType)0;
        }

        public static Dictionary<string, object> ListBones(ChaControl chaCtrl, bool onlyModified, string category)
        {
            BoneController ctrl = GetController(chaCtrl);
            ChaFileDefine.CoordinateType coord = CurrentCoord(chaCtrl);
            string cat = string.IsNullOrEmpty(category) ? "all" : category.Trim().ToLowerInvariant();

            var modMap = new Dictionary<string, BoneModifier>(StringComparer.OrdinalIgnoreCase);
            foreach (BoneModifier m in ctrl.GetAllModifiers())
            {
                if (m != null && !string.IsNullOrEmpty(m.BoneName))
                {
                    modMap[m.BoneName] = m;
                }
            }

            var boneNames = new List<string>();
            if (onlyModified)
            {
                foreach (var kv in modMap)
                {
                    BoneModifierData data = kv.Value.GetModifier(coord);
                    if (data != null && !data.IsEmpty()) boneNames.Add(kv.Key);
                }
            }
            else
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string b in ctrl.GetAllPossibleBoneNames())
                {
                    if (!string.IsNullOrEmpty(b) && seen.Add(b)) boneNames.Add(b);
                }
                foreach (string b in modMap.Keys)
                {
                    if (seen.Add(b)) boneNames.Add(b);
                }
            }

            boneNames.Sort(StringComparer.OrdinalIgnoreCase);

            var items = new List<object>();
            foreach (string b in boneNames)
            {
                string boneCat = ClassifyBone(b);
                if (cat != "all" && boneCat != cat) continue;

                BoneModifier mod;
                modMap.TryGetValue(b, out mod);
                BoneModifierData data = mod != null ? mod.GetModifier(coord) : null;
                bool isMod = data != null && !data.IsEmpty();

                var entry = new Dictionary<string, object>
                {
                    { "boneName", b },
                    { "category", boneCat },
                    { "modified", isMod }
                };
                if (isMod)
                {
                    entry["scale"] = Vec3ToList(data.ScaleModifier);
                    entry["position"] = Vec3ToList(data.PositionModifier);
                    entry["rotation"] = Vec3ToList(data.RotationModifier);
                    entry["length"] = (float)Math.Round(data.LengthModifier, 5);
                }
                items.Add(entry);
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "category", cat },
                { "onlyModified", onlyModified },
                { "count", items.Count },
                { "bones", items }
            };
        }

        public static Dictionary<string, object> GetModifiers(ChaControl chaCtrl, List<string> boneNames)
        {
            BoneController ctrl = GetController(chaCtrl);
            ChaFileDefine.CoordinateType coord = CurrentCoord(chaCtrl);

            var resultList = new List<object>();
            if (boneNames == null || boneNames.Count == 0)
            {
                foreach (BoneModifier mod in ctrl.GetAllModifiers())
                {
                    if (mod == null) continue;
                    BoneModifierData data = mod.GetModifier(coord);
                    if (data == null || data.IsEmpty()) continue;
                    resultList.Add(BuildModifierDto(mod, data));
                }
            }
            else
            {
                foreach (string rawName in boneNames)
                {
                    string resolved = ResolveBoneName(ctrl, rawName);
                    BoneModifier mod = ctrl.GetModifier(resolved, BoneLocation.BodyTop);
                    BoneModifierData data = mod != null ? mod.GetModifier(coord) : BoneModifierData.Default;
                    resultList.Add(new Dictionary<string, object>
                    {
                        { "boneName", resolved },
                        { "exists", mod != null },
                        { "modified", mod != null && data != null && !data.IsEmpty() },
                        { "scale", Vec3ToList(data != null ? data.ScaleModifier : Vector3.one) },
                        { "position", Vec3ToList(data != null ? data.PositionModifier : Vector3.zero) },
                        { "rotation", Vec3ToList(data != null ? data.RotationModifier : Vector3.zero) },
                        { "length", data != null ? (float)Math.Round(data.LengthModifier, 5) : 1f }
                    });
                }
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "coordinateIndex", (int)coord },
                { "count", resultList.Count },
                { "modifiers", resultList }
            };
        }

        public static Dictionary<string, object> SetModifiers(ChaControl chaCtrl, object rawModifiers, bool resetOthers)
        {
            BoneController ctrl = GetController(chaCtrl);
            ChaFileDefine.CoordinateType coord = CurrentCoord(chaCtrl);

            var requested = ParseModifierSpecs(ctrl, rawModifiers);
            if (requested.Count == 0 && !resetOthers)
            {
                throw new ArgumentException("No ABMX modifiers provided.");
            }

            var requestedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in requested) requestedSet.Add(r.BoneName);

            int resetCount = 0;
            if (resetOthers)
            {
                var existing = new List<BoneModifier>(ctrl.GetAllModifiers());
                foreach (BoneModifier m in existing)
                {
                    if (m != null && !requestedSet.Contains(m.BoneName))
                    {
                        m.Reset();
                        resetCount++;
                    }
                }
            }

            var updated = new List<object>();
            foreach (var spec in requested)
            {
                BoneModifier mod = ctrl.GetModifier(spec.BoneName, BoneLocation.BodyTop)
                                   ?? ctrl.GetOrAddModifier(spec.BoneName, BoneLocation.BodyTop);
                if (mod == null)
                {
                    throw new InvalidOperationException("Could not create ABMX BoneModifier for bone '" + spec.BoneName + "'.");
                }

                BoneModifierData data = mod.GetModifier(coord);
                if (spec.Reset)
                {
                    data.Clear();
                }
                else
                {
                    if (spec.Scale.HasValue) data.ScaleModifier = spec.Scale.Value;
                    if (spec.Position.HasValue) data.PositionModifier = spec.Position.Value;
                    if (spec.Rotation.HasValue) data.RotationModifier = spec.Rotation.Value;
                    if (spec.Length.HasValue) data.LengthModifier = spec.Length.Value;
                }

                updated.Add(BuildModifierDto(mod, data));
            }

            ctrl.NeedsBaselineUpdate = true;
            ctrl.NeedsFullRefresh = true;

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "updatedCount", updated.Count },
                { "resetCount", resetCount },
                { "updated", updated }
            };
        }

        public static List<object> ExportSnapshot(ChaControl chaCtrl)
        {
            BoneController ctrl = chaCtrl.GetComponent<BoneController>();
            var list = new List<object>();
            if (ctrl == null) return list;

            ChaFileDefine.CoordinateType coord = CurrentCoord(chaCtrl);
            foreach (BoneModifier mod in ctrl.GetAllModifiers())
            {
                if (mod == null) continue;
                BoneModifierData data = mod.GetModifier(coord);
                if (data == null || data.IsEmpty()) continue;
                list.Add(BuildModifierDto(mod, data));
            }
            return list;
        }

        public static int RestoreSnapshot(ChaControl chaCtrl, List<object> savedModifiers)
        {
            BoneController ctrl = chaCtrl.GetComponent<BoneController>();
            if (ctrl == null) return 0;

            ChaFileDefine.CoordinateType coord = CurrentCoord(chaCtrl);
            // Reset all current modifiers first, then re-apply saved ones
            foreach (BoneModifier m in new List<BoneModifier>(ctrl.GetAllModifiers()))
            {
                if (m != null)
                {
                    BoneModifierData d = m.GetModifier(coord);
                    if (d != null) d.Clear();
                }
            }

            int restored = 0;
            if (savedModifiers != null)
            {
                foreach (object raw in savedModifiers)
                {
                    var obj = JsonArgs.AsObject(raw);
                    if (obj == null) continue;
                    string boneName = JsonArgs.GetString(obj, "boneName", null);
                    if (string.IsNullOrEmpty(boneName)) continue;

                    BoneModifier mod = ctrl.GetModifier(boneName, BoneLocation.BodyTop)
                                       ?? ctrl.GetOrAddModifier(boneName, BoneLocation.BodyTop);
                    if (mod == null) continue;

                    BoneModifierData data = mod.GetModifier(coord);
                    Vector3 v;
                    if (obj.ContainsKey("scale") && JsonArgs.TryParseVector3(obj["scale"], out v)) data.ScaleModifier = v;
                    if (obj.ContainsKey("position") && JsonArgs.TryParseVector3(obj["position"], out v)) data.PositionModifier = v;
                    if (obj.ContainsKey("rotation") && JsonArgs.TryParseVector3(obj["rotation"], out v)) data.RotationModifier = v;
                    float? len = JsonArgs.GetNullableFloat(obj, "length");
                    if (len.HasValue) data.LengthModifier = len.Value;
                    restored++;
                }
            }

            ctrl.NeedsBaselineUpdate = true;
            ctrl.NeedsFullRefresh = true;
            return restored;
        }

        private sealed class ModifierSpec
        {
            public string BoneName;
            public Vector3? Scale;
            public Vector3? Position;
            public Vector3? Rotation;
            public float? Length;
            public bool Reset;
        }

        private static List<ModifierSpec> ParseModifierSpecs(BoneController ctrl, object rawModifiers)
        {
            var list = new List<ModifierSpec>();
            var dict = JsonArgs.AsObject(rawModifiers);
            if (dict != null)
            {
                foreach (var kv in dict)
                {
                    var entry = JsonArgs.AsObject(kv.Value);
                    if (entry == null) continue;
                    list.Add(ParseSingleSpec(ctrl, kv.Key, entry));
                }
                return list;
            }

            var arr = JsonArgs.AsList(rawModifiers);
            if (arr != null)
            {
                foreach (object item in arr)
                {
                    var entry = JsonArgs.AsObject(item);
                    if (entry == null) continue;
                    string b = JsonArgs.GetString(entry, "boneName", JsonArgs.GetString(entry, "bone", null));
                    if (string.IsNullOrEmpty(b)) continue;
                    list.Add(ParseSingleSpec(ctrl, b, entry));
                }
            }
            return list;
        }

        private static ModifierSpec ParseSingleSpec(BoneController ctrl, string rawBone, Dictionary<string, object> obj)
        {
            var spec = new ModifierSpec
            {
                BoneName = ResolveBoneName(ctrl, rawBone),
                Reset = JsonArgs.GetBool(obj, "reset", false)
            };

            Vector3 v;
            object rawScale = obj.ContainsKey("scale") ? obj["scale"] : (obj.ContainsKey("ScaleModifier") ? obj["ScaleModifier"] : null);
            if (rawScale != null && JsonArgs.TryParseVector3(rawScale, out v)) spec.Scale = v;

            object rawPos = obj.ContainsKey("position") ? obj["position"] : (obj.ContainsKey("PositionModifier") ? obj["PositionModifier"] : null);
            if (rawPos != null && JsonArgs.TryParseVector3(rawPos, out v)) spec.Position = v;

            object rawRot = obj.ContainsKey("rotation") ? obj["rotation"] : (obj.ContainsKey("RotationModifier") ? obj["RotationModifier"] : null);
            if (rawRot != null && JsonArgs.TryParseVector3(rawRot, out v)) spec.Rotation = v;

            spec.Length = JsonArgs.GetNullableFloat(obj, "length") ?? JsonArgs.GetNullableFloat(obj, "LengthModifier");
            return spec;
        }

        private static string ResolveBoneName(BoneController ctrl, string rawName)
        {
            string trimmed = (rawName ?? string.Empty).Trim();
            string aliased;
            if (BoneAliases.TryGetValue(trimmed, out aliased))
            {
                trimmed = aliased;
            }

            // Case-insensitive match against actual possible bone names on this character
            foreach (string possible in ctrl.GetAllPossibleBoneNames())
            {
                if (string.Equals(possible, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return possible;
                }
            }
            // Also try common shoulder shorthand cf_s_shoulder_L/R -> cf_s_shoulder02_L/R if exact missing
            if (string.Equals(trimmed, "cf_s_shoulder_L", StringComparison.OrdinalIgnoreCase)) return ResolveIfPresent(ctrl, "cf_s_shoulder02_L", trimmed);
            if (string.Equals(trimmed, "cf_s_shoulder_R", StringComparison.OrdinalIgnoreCase)) return ResolveIfPresent(ctrl, "cf_s_shoulder02_R", trimmed);
            return trimmed;
        }

        private static string ResolveIfPresent(BoneController ctrl, string candidate, string fallback)
        {
            foreach (string possible in ctrl.GetAllPossibleBoneNames())
            {
                if (string.Equals(possible, candidate, StringComparison.OrdinalIgnoreCase)) return possible;
            }
            return fallback;
        }

        private static string ClassifyBone(string boneName)
        {
            string b = (boneName ?? string.Empty).ToLowerInvariant();
            if (b.Contains("head") || b.Contains("face") || b.Contains("eye") || b.Contains("mayu") ||
                b.Contains("nose") || b.Contains("mouth") || b.Contains("cheek") || b.Contains("chin") ||
                b.Contains("ear") || b.Contains("hair") || b.Contains("jaw") || b.Contains("tang"))
            {
                return "head";
            }
            if (b.Contains("shoulder") || b.Contains("arm") || b.Contains("elbow") || b.Contains("hand") ||
                b.Contains("wrist") || b.Contains("finger") || b.Contains("thumb") || b.Contains("index") ||
                b.Contains("middle") || b.Contains("ring") || b.Contains("little") ||
                b.Contains("thigh") || b.Contains("leg") || b.Contains("knee") || b.Contains("ankle") ||
                b.Contains("foot") || b.Contains("toe"))
            {
                return "limbs";
            }
            return "body";
        }

        private static Dictionary<string, object> BuildModifierDto(BoneModifier mod, BoneModifierData data)
        {
            return new Dictionary<string, object>
            {
                { "boneName", mod.BoneName },
                { "boneLocation", mod.BoneLocation.ToString() },
                { "isCoordinateSpecific", mod.IsCoordinateSpecific() },
                { "scale", Vec3ToList(data.ScaleModifier) },
                { "position", Vec3ToList(data.PositionModifier) },
                { "rotation", Vec3ToList(data.RotationModifier) },
                { "length", (float)Math.Round(data.LengthModifier, 5) }
            };
        }

        private static List<object> Vec3ToList(Vector3 v)
        {
            return new List<object> { (float)Math.Round(v.x, 5), (float)Math.Round(v.y, 5), (float)Math.Round(v.z, 5) };
        }
    }
}
