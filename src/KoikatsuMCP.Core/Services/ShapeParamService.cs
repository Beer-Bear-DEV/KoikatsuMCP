using System;
using System.Collections.Generic;
using ChaCustom;
using KoikatsuMCP.Core.Protocol;

namespace KoikatsuMCP.Core.Services
{
    public sealed class ShapeParamService
    {
        private readonly CharacterContext _context;

        public ShapeParamService(CharacterContext context)
        {
            _context = context;
        }

        public Dictionary<string, object> GetFaceParams(string filter)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            float[] arr = chaCtrl.fileFace.shapeValueFace;
            return BuildParamList("face", chaCtrl, arr, filter);
        }

        public Dictionary<string, object> GetBodyParams(string filter)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            float[] arr = chaCtrl.fileBody.shapeValueBody;
            var res = BuildParamList("body", chaCtrl, arr, filter);
            res["bustSoftness"] = chaCtrl.fileBody.bustSoftness;
            res["bustWeight"] = chaCtrl.fileBody.bustWeight;
            return res;
        }

        public Dictionary<string, object> SetFaceParams(Dictionary<string, object> args)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            float[] arr = chaCtrl.fileFace.shapeValueFace;
            var updates = ExtractUpdates(args, true, arr.Length);
            if (updates.Count == 0)
            {
                throw new ArgumentException("No valid face parameters provided. Pass 'values' object or 'index'/'name' + 'value'.");
            }

            var applied = new List<object>();
            var warnings = new List<object>();

            foreach (var item in updates)
            {
                if (!item.Resolved)
                {
                    warnings.Add("Unknown face parameter key: " + item.RawKey);
                    continue;
                }

                float oldVal = arr[item.Index];
                chaCtrl.SetShapeFaceValue(item.Index, item.Value);
                applied.Add(new Dictionary<string, object>
                {
                    { "index", item.Index },
                    { "name", ShapeParamNames.GetFaceJapaneseName(item.Index) },
                    { "englishName", ShapeParamNames.GetFaceEnglishName(item.Index) },
                    { "previous", oldVal },
                    { "value", arr[item.Index] }
                });
            }

            if (applied.Count > 0)
            {
                chaCtrl.UpdateShapeFace();
                SyncFaceMakerUi();
            }

            var result = new Dictionary<string, object>
            {
                { "ok", true },
                { "target", "face" },
                { "updatedCount", applied.Count },
                { "updated", applied }
            };
            if (warnings.Count > 0) result["warnings"] = warnings;
            return result;
        }

        public Dictionary<string, object> SetBodyParams(Dictionary<string, object> args)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            float[] arr = chaCtrl.fileBody.shapeValueBody;
            var updates = ExtractUpdates(args, false, arr.Length);

            float? bustSoftness = JsonArgs.GetNullableFloat(args, "bustSoftness");
            float? bustWeight = JsonArgs.GetNullableFloat(args, "bustWeight");

            if (updates.Count == 0 && !bustSoftness.HasValue && !bustWeight.HasValue)
            {
                throw new ArgumentException("No valid body parameters provided. Pass 'values' object or 'index'/'name' + 'value'.");
            }

            var applied = new List<object>();
            var warnings = new List<object>();
            bool bustTouched = false;

            foreach (var item in updates)
            {
                if (!item.Resolved)
                {
                    warnings.Add("Unknown body parameter key: " + item.RawKey);
                    continue;
                }

                float oldVal = arr[item.Index];
                chaCtrl.SetShapeBodyValue(item.Index, item.Value);
                if (item.Index >= 4 && item.Index <= 13) bustTouched = true;
                applied.Add(new Dictionary<string, object>
                {
                    { "index", item.Index },
                    { "name", ShapeParamNames.GetBodyJapaneseName(item.Index) },
                    { "englishName", ShapeParamNames.GetBodyEnglishName(item.Index) },
                    { "previous", oldVal },
                    { "value", arr[item.Index] }
                });
            }

            if (bustSoftness.HasValue)
            {
                chaCtrl.fileBody.bustSoftness = bustSoftness.Value;
                chaCtrl.UpdateBustSoftness();
                bustTouched = true;
            }
            if (bustWeight.HasValue)
            {
                chaCtrl.fileBody.bustWeight = bustWeight.Value;
                chaCtrl.UpdateBustGravity();
                bustTouched = true;
            }

            if (applied.Count > 0 || bustTouched)
            {
                chaCtrl.UpdateShapeBody();
                if (bustTouched)
                {
                    chaCtrl.UpdateBustSoftnessAndGravity();
                }
                SyncBodyMakerUi();
            }

            var result = new Dictionary<string, object>
            {
                { "ok", true },
                { "target", "body" },
                { "updatedCount", applied.Count },
                { "updated", applied },
                { "bustSoftness", chaCtrl.fileBody.bustSoftness },
                { "bustWeight", chaCtrl.fileBody.bustWeight }
            };
            if (warnings.Count > 0) result["warnings"] = warnings;
            return result;
        }

        public void ApplyFaceArray(ChaControl chaCtrl, float[] values)
        {
            if (chaCtrl == null || values == null) return;
            float[] target = chaCtrl.fileFace.shapeValueFace;
            int count = Math.Min(target.Length, values.Length);
            for (int i = 0; i < count; i++)
            {
                chaCtrl.SetShapeFaceValue(i, values[i]);
            }
            chaCtrl.UpdateShapeFace();
            SyncFaceMakerUi();
        }

        public void ApplyBodyArray(ChaControl chaCtrl, float[] values, float? bustSoftness, float? bustWeight)
        {
            if (chaCtrl == null || values == null) return;
            float[] target = chaCtrl.fileBody.shapeValueBody;
            int count = Math.Min(target.Length, values.Length);
            for (int i = 0; i < count; i++)
            {
                chaCtrl.SetShapeBodyValue(i, values[i]);
            }
            if (bustSoftness.HasValue)
            {
                chaCtrl.fileBody.bustSoftness = bustSoftness.Value;
                chaCtrl.UpdateBustSoftness();
            }
            if (bustWeight.HasValue)
            {
                chaCtrl.fileBody.bustWeight = bustWeight.Value;
                chaCtrl.UpdateBustGravity();
            }
            chaCtrl.UpdateShapeBody();
            chaCtrl.UpdateBustSoftnessAndGravity();
            SyncBodyMakerUi();
        }

        private void SyncFaceMakerUi()
        {
            try
            {
                CustomBase cb = _context.GetCustomBase();
                if (cb == null) return;
                cb.updateCustomUI = true;
                cb.updateCvsFaceAll = true;
                cb.updateCvsEar = true;
                cb.updateCvsChin = true;
                cb.updateCvsCheek = true;
                cb.updateCvsEyebrow = true;
                cb.updateCvsEye01 = true;
                cb.updateCvsEye02 = true;
                cb.updateCvsNose = true;
                cb.updateCvsMouth = true;
                cb.updateCvsFaceShapeAll = true;
            }
            catch { }
        }

        private void SyncBodyMakerUi()
        {
            try
            {
                CustomBase cb = _context.GetCustomBase();
                if (cb == null) return;
                cb.updateCustomUI = true;
                cb.updateCvsBodyAll = true;
                cb.updateCvsBreast = true;
                cb.updateCvsBodyUpper = true;
                cb.updateCvsBodyLower = true;
                cb.updateCvsArm = true;
                cb.updateCvsLeg = true;
                cb.updateCvsBodyShapeAll = true;
            }
            catch { }
        }

        private static Dictionary<string, object> BuildParamList(string target, ChaControl chaCtrl, float[] arr, string filter)
        {
            bool isFace = target == "face";
            var items = new List<object>();
            string f = string.IsNullOrEmpty(filter) ? null : filter.Trim();

            for (int i = 0; i < arr.Length; i++)
            {
                string jp = isFace ? ShapeParamNames.GetFaceJapaneseName(i) : ShapeParamNames.GetBodyJapaneseName(i);
                string en = isFace ? ShapeParamNames.GetFaceEnglishName(i) : ShapeParamNames.GetBodyEnglishName(i);

                if (f != null &&
                    jp.IndexOf(f, StringComparison.OrdinalIgnoreCase) < 0 &&
                    en.IndexOf(f, StringComparison.OrdinalIgnoreCase) < 0 &&
                    i.ToString() != f)
                {
                    continue;
                }

                items.Add(new Dictionary<string, object>
                {
                    { "index", i },
                    { "name", jp },
                    { "englishName", en },
                    { "value", arr[i] }
                });
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "target", target },
                { "characterName", chaCtrl.fileParam != null ? (chaCtrl.fileParam.fullname ?? string.Empty).Trim() : string.Empty },
                { "totalCount", arr.Length },
                { "returnedCount", items.Count },
                { "params", items }
            };
        }

        private sealed class ParamUpdate
        {
            public string RawKey;
            public bool Resolved;
            public int Index;
            public float Value;
        }

        private static List<ParamUpdate> ExtractUpdates(Dictionary<string, object> args, bool isFace, int maxCount)
        {
            var list = new List<ParamUpdate>();
            if (args == null) return list;

            // Batch mode: "values": { "34": 0.65, "eye_height": 0.65, "目の縦幅": 0.65 }
            var valuesObj = JsonArgs.AsObject(args.ContainsKey("values") ? args["values"] : null);
            if (valuesObj != null)
            {
                foreach (var kv in valuesObj)
                {
                    float val;
                    if (!JsonArgs.TryToFloat(kv.Value, out val))
                    {
                        throw new ArgumentException("Invalid numeric value for parameter '" + kv.Key + "'");
                    }
                    int idx;
                    bool ok = isFace
                        ? ShapeParamNames.TryResolveFaceIndex(kv.Key, maxCount, out idx)
                        : ShapeParamNames.TryResolveBodyIndex(kv.Key, maxCount, out idx);
                    list.Add(new ParamUpdate { RawKey = kv.Key, Resolved = ok, Index = idx, Value = val });
                }
            }

            // Batch array mode: "items": [ { "index": 34, "value": 0.65 }, { "name": "eye_height", "value": 0.65 } ]
            var itemsArr = JsonArgs.AsList(args.ContainsKey("items") ? args["items"] : null);
            if (itemsArr != null)
            {
                foreach (object rawItem in itemsArr)
                {
                    var itemObj = JsonArgs.AsObject(rawItem);
                    if (itemObj == null) continue;
                    string key = JsonArgs.HasKey(itemObj, "index")
                        ? JsonArgs.GetString(itemObj, "index")
                        : JsonArgs.GetString(itemObj, "name");
                    float? val = JsonArgs.GetNullableFloat(itemObj, "value");
                    if (string.IsNullOrEmpty(key) || !val.HasValue) continue;

                    int idx;
                    bool ok = isFace
                        ? ShapeParamNames.TryResolveFaceIndex(key, maxCount, out idx)
                        : ShapeParamNames.TryResolveBodyIndex(key, maxCount, out idx);
                    list.Add(new ParamUpdate { RawKey = key, Resolved = ok, Index = idx, Value = val.Value });
                }
            }

            // Single mode: "index" or "name" + "value"
            if (list.Count == 0 && JsonArgs.HasKey(args, "value"))
            {
                string key = JsonArgs.HasKey(args, "index")
                    ? JsonArgs.GetString(args, "index")
                    : JsonArgs.GetString(args, "name");
                float? val = JsonArgs.GetNullableFloat(args, "value");
                if (!string.IsNullOrEmpty(key) && val.HasValue)
                {
                    int idx;
                    bool ok = isFace
                        ? ShapeParamNames.TryResolveFaceIndex(key, maxCount, out idx)
                        : ShapeParamNames.TryResolveBodyIndex(key, maxCount, out idx);
                    list.Add(new ParamUpdate { RawKey = key, Resolved = ok, Index = idx, Value = val.Value });
                }
            }

            return list;
        }
    }
}
