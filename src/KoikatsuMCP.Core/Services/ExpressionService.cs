using System;
using System.Collections.Generic;
using System.Reflection;
using ChaCustom;
using KoikatsuMCP.Core.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace KoikatsuMCP.Core.Services
{
    public sealed class ExpressionService
    {
        private static readonly BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly FieldInfo DrawDdEyebrowField = typeof(CvsDrawCtrl).GetField("ddEyebrowPtn", AnyInstance);
        private static readonly FieldInfo DrawDdEyesField = typeof(CvsDrawCtrl).GetField("ddEyesPtn", AnyInstance);
        private static readonly FieldInfo DrawDdMouthField = typeof(CvsDrawCtrl).GetField("ddMouthPtn", AnyInstance);
        private static readonly FieldInfo DrawDdEyesLookField = typeof(CvsDrawCtrl).GetField("ddEyesLook", AnyInstance);
        private static readonly FieldInfo DrawDdNeckLookField = typeof(CvsDrawCtrl).GetField("ddNeckLook", AnyInstance);
        private static readonly FieldInfo DrawSldEyesOpenField = typeof(CvsDrawCtrl).GetField("sldEyesOpen", AnyInstance);
        private static readonly FieldInfo DrawSldMouthOpenField = typeof(CvsDrawCtrl).GetField("sldMouthOpen", AnyInstance);
        private static readonly FieldInfo DrawTglBlinkField = typeof(CvsDrawCtrl).GetField("tglBlink", AnyInstance);
        private static readonly FieldInfo DrawObjEyesLookRateField = typeof(CvsDrawCtrl).GetField("objEyesLookRate", AnyInstance);
        private static readonly FieldInfo DrawObjNeckLookRateField = typeof(CvsDrawCtrl).GetField("objNeckLookRate", AnyInstance);
        private static readonly FieldInfo DrawSldEyesLookRateField = typeof(CvsDrawCtrl).GetField("sldEyesLookRate", AnyInstance);
        private static readonly FieldInfo DrawSldNeckLookRateField = typeof(CvsDrawCtrl).GetField("sldNeckLookRate", AnyInstance);

        private static readonly FieldInfo CustomBaseLstNeckLookField = typeof(CustomBase).GetField("lstNeckLook", AnyInstance);

        private static readonly MethodInfo SliderSetMethod =
            typeof(Slider).GetMethod("Set", AnyInstance, null, new[] { typeof(float), typeof(bool) }, null);
        private static readonly MethodInfo ToggleSetMethod =
            typeof(Toggle).GetMethod("Set", AnyInstance, null, new[] { typeof(bool), typeof(bool) }, null);

        private readonly CharacterContext _context;

        public ExpressionService(CharacterContext context)
        {
            _context = context;
        }

        public Dictionary<string, object> GetExpression()
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            return BuildExpressionPayload(chaCtrl);
        }

        public Dictionary<string, object> SetExpression(Dictionary<string, object> args)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            if (args == null || args.Count == 0)
            {
                throw new ArgumentException("At least one expression field is required.");
            }

            int? eyebrowPtn = ReadNullableInt(args, "eyebrow_ptn", "eyebrowPtn");
            int? eyesPtn = ReadNullableInt(args, "eyes_ptn", "eyesPtn");
            float? eyesOpen = ReadNullableFloat(args, "eyes_open", "eyesOpen");
            bool? eyesBlink = ReadNullableBool(args, "eyes_blink", "eyesBlink");
            int? mouthPtn = ReadNullableInt(args, "mouth_ptn", "mouthPtn");
            float? mouthOpen = ReadNullableFloat(args, "mouth_open", "mouthOpen");
            bool? mouthFixed = ReadNullableBool(args, "mouth_fixed", "mouthFixed");
            int? lookEyesPtn = ReadNullableInt(args, "look_eyes_ptn", "lookEyesPtn");
            int? lookNeckPtn = ReadNullableInt(args, "look_neck_ptn", "lookNeckPtn");
            int? lookEyesTargetType = ReadNullableInt(args, "look_eyes_target_type", "lookEyesTargetType");
            int? lookNeckTargetType = ReadNullableInt(args, "look_neck_target_type", "lookNeckTargetType");

            if (!eyebrowPtn.HasValue && !eyesPtn.HasValue && !eyesOpen.HasValue && !eyesBlink.HasValue &&
                !mouthPtn.HasValue && !mouthOpen.HasValue && !mouthFixed.HasValue &&
                !lookEyesPtn.HasValue && !lookNeckPtn.HasValue &&
                !lookEyesTargetType.HasValue && !lookNeckTargetType.HasValue)
            {
                throw new ArgumentException(
                    "No valid expression parameters provided. Supported fields: eyebrow_ptn, eyes_ptn, eyes_open, eyes_blink, mouth_ptn, mouth_open, mouth_fixed, look_eyes_ptn, look_neck_ptn.");
            }

            var warnings = new List<object>();
            var updated = new List<object>();

            int eyebrowMax = GetEyebrowMaxPtn(chaCtrl);
            int eyesMax = GetEyesMaxPtn(chaCtrl);
            int mouthMax = GetMouthMaxPtn(chaCtrl);
            int lookEyesMax = GetLookEyesMaxPtn(chaCtrl);
            int lookNeckMax = GetLookNeckMaxPtn(chaCtrl);

            if (eyebrowPtn.HasValue)
            {
                int val = ClampInt(eyebrowPtn.Value, 0, eyebrowMax, "eyebrow_ptn", warnings);
                chaCtrl.ChangeEyebrowPtn(val, false);
                updated.Add("eyebrow_ptn");
            }

            if (eyesPtn.HasValue)
            {
                int val = ClampEyesPtn(chaCtrl, eyesPtn.Value, eyesMax, warnings);
                chaCtrl.ChangeEyesPtn(val, false);
                updated.Add("eyes_ptn");
            }

            // Apply eyes_blink before eyes_open because ChangeEyesBlinkFlag resets openRate to 1.0 when blink is disabled.
            if (eyesBlink.HasValue)
            {
                chaCtrl.ChangeEyesBlinkFlag(eyesBlink.Value);
                updated.Add("eyes_blink");
            }

            if (eyesOpen.HasValue)
            {
                float val = ClampFloat(eyesOpen.Value, 0f, 1f, "eyes_open", warnings);
                chaCtrl.ChangeEyesOpenMax(val);
                if (!chaCtrl.GetEyesBlinkFlag() && chaCtrl.eyesCtrl != null)
                {
                    chaCtrl.eyesCtrl.SetOpenRateForce(val);
                }
                updated.Add("eyes_open");
            }

            if (mouthPtn.HasValue)
            {
                int val = ClampInt(mouthPtn.Value, 0, mouthMax, "mouth_ptn", warnings);
                chaCtrl.ChangeMouthPtn(val, false);
                updated.Add("mouth_ptn");
            }

            if (mouthFixed.HasValue)
            {
                chaCtrl.ChangeMouthFixed(mouthFixed.Value);
                updated.Add("mouth_fixed");
            }
            else if (mouthOpen.HasValue)
            {
                // Matches CvsDrawCtrl.sldMouthOpen behavior so mouth_open visibly takes effect without voice playback.
                chaCtrl.ChangeMouthFixed(true);
            }

            if (mouthOpen.HasValue)
            {
                float val = ClampFloat(mouthOpen.Value, 0f, 1f, "mouth_open", warnings);
                chaCtrl.ChangeMouthOpenMax(val);
                if (chaCtrl.mouthCtrl != null && chaCtrl.GetMouthFixed())
                {
                    chaCtrl.mouthCtrl.FixedRate = val;
                    chaCtrl.mouthCtrl.SetOpenRateForce(val);
                }
                updated.Add("mouth_open");
            }

            if (lookEyesPtn.HasValue || lookEyesTargetType.HasValue)
            {
                int ptn = lookEyesPtn.HasValue
                    ? ClampInt(lookEyesPtn.Value, 0, lookEyesMax, "look_eyes_ptn", warnings)
                    : chaCtrl.GetLookEyesPtn();

                if (lookEyesPtn.HasValue)
                {
                    chaCtrl.ChangeLookEyesPtn(ptn);
                    updated.Add("look_eyes_ptn");
                }

                int? resolvedTarget = lookEyesTargetType;
                if (!resolvedTarget.HasValue && lookEyesPtn.HasValue)
                {
                    resolvedTarget = FindLookTargetTypeForPattern(GetEyesLookList(), ptn);
                }

                if (resolvedTarget.HasValue)
                {
                    float rate = chaCtrl.fileStatus != null ? chaCtrl.fileStatus.eyesTargetRate : 0.5f;
                    chaCtrl.ChangeLookEyesTarget(resolvedTarget.Value, null, rate, 0f, 1f, 2f);
                    if (lookEyesTargetType.HasValue) updated.Add("look_eyes_target_type");
                }
            }

            if (lookNeckPtn.HasValue || lookNeckTargetType.HasValue)
            {
                int ptn = lookNeckPtn.HasValue
                    ? ClampInt(lookNeckPtn.Value, 0, lookNeckMax, "look_neck_ptn", warnings)
                    : chaCtrl.GetLookNeckPtn();

                if (lookNeckPtn.HasValue)
                {
                    chaCtrl.ChangeLookNeckPtn(ptn, 1f);
                    updated.Add("look_neck_ptn");
                }

                int? resolvedTarget = lookNeckTargetType;
                if (!resolvedTarget.HasValue && lookNeckPtn.HasValue)
                {
                    resolvedTarget = FindLookTargetTypeForPattern(GetNeckLookList(), ptn);
                }

                if (resolvedTarget.HasValue)
                {
                    float rate = chaCtrl.fileStatus != null ? chaCtrl.fileStatus.neckTargetRate : 0.5f;
                    chaCtrl.ChangeLookNeckTarget(resolvedTarget.Value, null, rate, 0f, 1f, 0.8f);
                    if (lookNeckTargetType.HasValue) updated.Add("look_neck_target_type");
                }
            }

            ForceImmediateExpressionUpdate(chaCtrl);
            SyncDrawCtrlUi(chaCtrl);

            Dictionary<string, object> payload = BuildExpressionPayload(chaCtrl);
            payload["updated"] = updated;
            payload["updatedCount"] = updated.Count;
            if (warnings.Count > 0)
            {
                payload["warnings"] = warnings;
            }
            return payload;
        }

        public Dictionary<string, object> ExportSnapshot(ChaControl chaCtrl)
        {
            if (chaCtrl == null || chaCtrl.fileStatus == null) return new Dictionary<string, object>();
            return new Dictionary<string, object>
            {
                { "eyebrow_ptn", chaCtrl.GetEyebrowPtn() },
                { "eyes_ptn", chaCtrl.GetEyesPtn() },
                { "eyes_open", (float)Math.Round(chaCtrl.GetEyesOpenMax(), 5) },
                { "eyes_blink", chaCtrl.GetEyesBlinkFlag() },
                { "mouth_ptn", chaCtrl.GetMouthPtn() },
                { "mouth_open", (float)Math.Round(chaCtrl.GetMouthOpenMax(), 5) },
                { "mouth_fixed", chaCtrl.GetMouthFixed() },
                { "look_eyes_ptn", chaCtrl.GetLookEyesPtn() },
                { "look_neck_ptn", chaCtrl.GetLookNeckPtn() },
                { "look_eyes_target_type", chaCtrl.fileStatus.eyesTargetType },
                { "look_neck_target_type", chaCtrl.fileStatus.neckTargetType }
            };
        }

        public bool RestoreSnapshot(ChaControl chaCtrl, Dictionary<string, object> saved)
        {
            if (chaCtrl == null || saved == null || saved.Count == 0) return false;
            var warnings = new List<object>();

            int? eyebrowPtn = ReadNullableInt(saved, "eyebrow_ptn", "eyebrowPtn");
            int? eyesPtn = ReadNullableInt(saved, "eyes_ptn", "eyesPtn");
            float? eyesOpen = ReadNullableFloat(saved, "eyes_open", "eyesOpen");
            bool? eyesBlink = ReadNullableBool(saved, "eyes_blink", "eyesBlink");
            int? mouthPtn = ReadNullableInt(saved, "mouth_ptn", "mouthPtn");
            float? mouthOpen = ReadNullableFloat(saved, "mouth_open", "mouthOpen");
            bool? mouthFixed = ReadNullableBool(saved, "mouth_fixed", "mouthFixed");
            int? lookEyesPtn = ReadNullableInt(saved, "look_eyes_ptn", "lookEyesPtn");
            int? lookNeckPtn = ReadNullableInt(saved, "look_neck_ptn", "lookNeckPtn");
            int? lookEyesTarget = ReadNullableInt(saved, "look_eyes_target_type", "lookEyesTargetType");
            int? lookNeckTarget = ReadNullableInt(saved, "look_neck_target_type", "lookNeckTargetType");

            if (eyebrowPtn.HasValue)
            {
                chaCtrl.ChangeEyebrowPtn(ClampInt(eyebrowPtn.Value, 0, GetEyebrowMaxPtn(chaCtrl), "eyebrow_ptn", warnings), false);
            }
            if (eyesPtn.HasValue)
            {
                chaCtrl.ChangeEyesPtn(ClampEyesPtn(chaCtrl, eyesPtn.Value, GetEyesMaxPtn(chaCtrl), warnings), false);
            }
            if (eyesBlink.HasValue)
            {
                chaCtrl.ChangeEyesBlinkFlag(eyesBlink.Value);
            }
            if (eyesOpen.HasValue)
            {
                float open = Mathf.Clamp01(eyesOpen.Value);
                chaCtrl.ChangeEyesOpenMax(open);
                if (!chaCtrl.GetEyesBlinkFlag() && chaCtrl.eyesCtrl != null)
                {
                    chaCtrl.eyesCtrl.SetOpenRateForce(open);
                }
            }
            if (mouthPtn.HasValue)
            {
                chaCtrl.ChangeMouthPtn(ClampInt(mouthPtn.Value, 0, GetMouthMaxPtn(chaCtrl), "mouth_ptn", warnings), false);
            }
            if (mouthFixed.HasValue)
            {
                chaCtrl.ChangeMouthFixed(mouthFixed.Value);
            }
            if (mouthOpen.HasValue)
            {
                float open = Mathf.Clamp01(mouthOpen.Value);
                chaCtrl.ChangeMouthOpenMax(open);
                if (chaCtrl.mouthCtrl != null)
                {
                    if (chaCtrl.GetMouthFixed())
                    {
                        chaCtrl.mouthCtrl.FixedRate = open;
                        chaCtrl.mouthCtrl.SetOpenRateForce(open);
                    }
                    else
                    {
                        chaCtrl.mouthCtrl.FixedRate = -1f;
                    }
                }
            }
            if (lookEyesPtn.HasValue)
            {
                chaCtrl.ChangeLookEyesPtn(ClampInt(lookEyesPtn.Value, 0, GetLookEyesMaxPtn(chaCtrl), "look_eyes_ptn", warnings));
            }
            if (lookEyesTarget.HasValue)
            {
                float rate = chaCtrl.fileStatus != null ? chaCtrl.fileStatus.eyesTargetRate : 0.5f;
                chaCtrl.ChangeLookEyesTarget(lookEyesTarget.Value, null, rate, 0f, 1f, 2f);
            }
            if (lookNeckPtn.HasValue)
            {
                chaCtrl.ChangeLookNeckPtn(ClampInt(lookNeckPtn.Value, 0, GetLookNeckMaxPtn(chaCtrl), "look_neck_ptn", warnings), 1f);
            }
            if (lookNeckTarget.HasValue)
            {
                float rate = chaCtrl.fileStatus != null ? chaCtrl.fileStatus.neckTargetRate : 0.5f;
                chaCtrl.ChangeLookNeckTarget(lookNeckTarget.Value, null, rate, 0f, 1f, 0.8f);
            }

            ForceImmediateExpressionUpdate(chaCtrl);
            SyncDrawCtrlUi(chaCtrl);
            return true;
        }

        private Dictionary<string, object> BuildExpressionPayload(ChaControl chaCtrl)
        {
            int eyebrowMax = GetEyebrowMaxPtn(chaCtrl);
            int eyesMax = GetEyesMaxPtn(chaCtrl);
            int mouthMax = GetMouthMaxPtn(chaCtrl);
            int lookEyesMax = GetLookEyesMaxPtn(chaCtrl);
            int lookNeckMax = GetLookNeckMaxPtn(chaCtrl);

            int eyebrowCount = chaCtrl.eyebrowCtrl != null ? chaCtrl.eyebrowCtrl.GetMaxPtn() : 0;
            int eyesCount = GetEyesPtnCount(chaCtrl);
            int mouthCount = chaCtrl.mouthCtrl != null ? chaCtrl.mouthCtrl.GetMaxPtn() : 0;
            int lookEyesCount = lookEyesMax + 1;
            int lookNeckCount = lookNeckMax + 1;

            var ranges = new Dictionary<string, object>
            {
                { "eyebrow_ptn", new Dictionary<string, object> { { "min", 0 }, { "max", eyebrowMax }, { "count", eyebrowCount } } },
                { "eyes_ptn", new Dictionary<string, object> { { "min", 0 }, { "max", eyesMax }, { "count", eyesCount } } },
                { "eyes_open", new Dictionary<string, object> { { "min", 0.0f }, { "max", 1.0f } } },
                { "mouth_ptn", new Dictionary<string, object> { { "min", 0 }, { "max", mouthMax }, { "count", mouthCount } } },
                { "mouth_open", new Dictionary<string, object> { { "min", 0.0f }, { "max", 1.0f } } },
                { "look_eyes_ptn", new Dictionary<string, object> { { "min", 0 }, { "max", lookEyesMax }, { "count", lookEyesCount } } },
                { "look_neck_ptn", new Dictionary<string, object> { { "min", 0 }, { "max", lookNeckMax }, { "count", lookNeckCount } } }
            };

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "eyebrow_ptn", chaCtrl.GetEyebrowPtn() },
                { "eyebrow_max_ptn", eyebrowMax },
                { "eyes_ptn", chaCtrl.GetEyesPtn() },
                { "eyes_max_ptn", eyesMax },
                { "eyes_open", (float)Math.Round(chaCtrl.GetEyesOpenMax(), 4) },
                { "eyes_blink", chaCtrl.GetEyesBlinkFlag() },
                { "mouth_ptn", chaCtrl.GetMouthPtn() },
                { "mouth_max_ptn", mouthMax },
                { "mouth_open", (float)Math.Round(chaCtrl.GetMouthOpenMax(), 4) },
                { "mouth_fixed", chaCtrl.GetMouthFixed() },
                { "look_eyes_ptn", chaCtrl.GetLookEyesPtn() },
                { "look_eyes_max_ptn", lookEyesMax },
                { "look_neck_ptn", chaCtrl.GetLookNeckPtn() },
                { "look_neck_max_ptn", lookNeckMax },
                { "look_eyes_target_type", chaCtrl.fileStatus != null ? chaCtrl.fileStatus.eyesTargetType : 0 },
                { "look_neck_target_type", chaCtrl.fileStatus != null ? chaCtrl.fileStatus.neckTargetType : 0 },
                { "ranges", ranges }
            };
        }

        private static void ForceImmediateExpressionUpdate(ChaControl chaCtrl)
        {
            if (chaCtrl == null) return;
            try { if (chaCtrl.eyebrowCtrl != null) chaCtrl.eyebrowCtrl.CalculateBlendShape(); } catch { }
            try { if (chaCtrl.eyesCtrl != null) chaCtrl.eyesCtrl.CalculateBlendShape(); } catch { }
            try { if (chaCtrl.mouthCtrl != null) chaCtrl.mouthCtrl.CalculateBlendShape(); } catch { }
            try { if (chaCtrl.eyeLookCtrl != null) chaCtrl.eyeLookCtrl.ForceLateUpdate(); } catch { }
            try { if (chaCtrl.neckLookCtrl != null) chaCtrl.neckLookCtrl.ForceLateUpdate(); } catch { }
        }

        private void SyncDrawCtrlUi(ChaControl chaCtrl)
        {
            try
            {
                CustomBase cb = _context.GetCustomBase();
                if (cb == null || cb.customCtrl == null) return;
                CvsDrawCtrl drawCtrl = cb.customCtrl.cmpDrawCtrl;
                if (drawCtrl == null) return;

                int eyebrowIdx = FindDropdownIndexByColumn(cb.lstEyebrow, 0, chaCtrl.GetEyebrowPtn());
                if (eyebrowIdx >= 0) SetTmpDropdownSilently(DrawDdEyebrowField.GetValue(drawCtrl), eyebrowIdx);

                int eyesIdx = FindDropdownIndexByColumn(cb.lstEye, 0, chaCtrl.GetEyesPtn());
                if (eyesIdx >= 0) SetTmpDropdownSilently(DrawDdEyesField.GetValue(drawCtrl), eyesIdx);

                int mouthIdx = FindDropdownIndexByColumn(cb.lstMouth, 0, chaCtrl.GetMouthPtn());
                if (mouthIdx >= 0) SetTmpDropdownSilently(DrawDdMouthField.GetValue(drawCtrl), mouthIdx);

                // In CharaMaker CvsDrawCtrl, tglBlink.isOn means "disable blinking" (inverted relative to ChaFileStatus.eyesBlink).
                Toggle tglBlink = DrawTglBlinkField != null ? DrawTglBlinkField.GetValue(drawCtrl) as Toggle : null;
                SetToggleSilently(tglBlink, !chaCtrl.GetEyesBlinkFlag());

                Slider sldEyesOpen = DrawSldEyesOpenField != null ? DrawSldEyesOpenField.GetValue(drawCtrl) as Slider : null;
                SetSliderSilently(sldEyesOpen, chaCtrl.GetEyesOpenMax());

                Slider sldMouthOpen = DrawSldMouthOpenField != null ? DrawSldMouthOpenField.GetValue(drawCtrl) as Slider : null;
                SetSliderSilently(sldMouthOpen, chaCtrl.GetMouthOpenMax());

                List<ExcelData.Param> lstEyesLook = GetEyesLookList();
                int eyesLookTarget = chaCtrl.fileStatus != null ? chaCtrl.fileStatus.eyesTargetType : 0;
                int eyesLookIdx = FindLookDropdownIndex(lstEyesLook, chaCtrl.GetLookEyesPtn(), eyesLookTarget);
                if (eyesLookIdx >= 0)
                {
                    SetTmpDropdownSilently(DrawDdEyesLookField.GetValue(drawCtrl), eyesLookIdx);
                    SyncLookRateVisibility(drawCtrl, DrawObjEyesLookRateField, lstEyesLook, eyesLookIdx);
                }

                List<ExcelData.Param> lstNeckLook = GetNeckLookList();
                int neckLookTarget = chaCtrl.fileStatus != null ? chaCtrl.fileStatus.neckTargetType : 0;
                int neckLookIdx = FindLookDropdownIndex(lstNeckLook, chaCtrl.GetLookNeckPtn(), neckLookTarget);
                if (neckLookIdx >= 0)
                {
                    SetTmpDropdownSilently(DrawDdNeckLookField.GetValue(drawCtrl), neckLookIdx);
                    SyncLookRateVisibility(drawCtrl, DrawObjNeckLookRateField, lstNeckLook, neckLookIdx);
                }

                Slider sldEyesRate = DrawSldEyesLookRateField != null ? DrawSldEyesLookRateField.GetValue(drawCtrl) as Slider : null;
                if (sldEyesRate != null && chaCtrl.fileStatus != null) SetSliderSilently(sldEyesRate, chaCtrl.fileStatus.eyesTargetRate);

                Slider sldNeckRate = DrawSldNeckLookRateField != null ? DrawSldNeckLookRateField.GetValue(drawCtrl) as Slider : null;
                if (sldNeckRate != null && chaCtrl.fileStatus != null) SetSliderSilently(sldNeckRate, chaCtrl.fileStatus.neckTargetRate);
            }
            catch { }
        }

        private List<ExcelData.Param> GetEyesLookList()
        {
            try
            {
                CustomBase cb = _context.GetCustomBase();
                return cb != null ? cb.lstEyesLook : null;
            }
            catch
            {
                return null;
            }
        }

        private List<ExcelData.Param> GetNeckLookList()
        {
            try
            {
                CustomBase cb = _context.GetCustomBase();
                if (cb == null || CustomBaseLstNeckLookField == null) return null;
                return CustomBaseLstNeckLookField.GetValue(cb) as List<ExcelData.Param>;
            }
            catch
            {
                return null;
            }
        }

        private static void SyncLookRateVisibility(CvsDrawCtrl drawCtrl, FieldInfo objField, List<ExcelData.Param> list, int rowIdx)
        {
            if (objField == null || list == null || rowIdx < 0 || rowIdx >= list.Count) return;
            GameObject go = objField.GetValue(drawCtrl) as GameObject;
            if (go == null) return;
            List<string> cols = list[rowIdx] != null ? list[rowIdx].list : null;
            int flag;
            if (cols != null && cols.Count > 4 && int.TryParse(cols[4], out flag))
            {
                bool active = flag == 1;
                if (go.activeSelf != active) go.SetActive(active);
            }
        }

        private static int FindDropdownIndexByColumn(List<ExcelData.Param> rows, int colIdx, int targetVal)
        {
            if (rows == null) return -1;
            for (int i = 0; i < rows.Count; i++)
            {
                List<string> cols = rows[i] != null ? rows[i].list : null;
                int parsed;
                if (cols != null && cols.Count > colIdx && int.TryParse(cols[colIdx], out parsed) && parsed == targetVal)
                {
                    return i;
                }
            }
            return -1;
        }

        private static int FindLookDropdownIndex(List<ExcelData.Param> rows, int lookPtn, int targetType)
        {
            if (rows == null) return -1;
            int fallback = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                List<string> cols = rows[i] != null ? rows[i].list : null;
                if (cols == null || cols.Count < 4) continue;
                int rowPtn, rowTarget;
                if (!int.TryParse(cols[2], out rowPtn) || rowPtn != lookPtn) continue;
                if (fallback < 0) fallback = i;
                if (int.TryParse(cols[3], out rowTarget) && rowTarget == targetType)
                {
                    return i;
                }
            }
            return fallback;
        }

        private static int? FindLookTargetTypeForPattern(List<ExcelData.Param> rows, int lookPtn)
        {
            if (rows == null) return null;
            for (int i = 0; i < rows.Count; i++)
            {
                List<string> cols = rows[i] != null ? rows[i].list : null;
                if (cols == null || cols.Count < 4) continue;
                int rowPtn, rowTarget;
                if (int.TryParse(cols[2], out rowPtn) && rowPtn == lookPtn && int.TryParse(cols[3], out rowTarget))
                {
                    return rowTarget;
                }
            }
            return null;
        }

        private static void SetTmpDropdownSilently(object dropdownObj, int value)
        {
            if (dropdownObj == null) return;
            try
            {
                Type t = dropdownObj.GetType();
                FieldInfo valField = t.GetField("m_Value", AnyInstance);
                MethodInfo refresh = t.GetMethod("RefreshShownValue", AnyInstance);
                if (valField != null && refresh != null)
                {
                    valField.SetValue(dropdownObj, value);
                    refresh.Invoke(dropdownObj, null);
                }
                else
                {
                    PropertyInfo valProp = t.GetProperty("value", AnyInstance);
                    if (valProp != null && valProp.CanWrite) valProp.SetValue(dropdownObj, value, null);
                }
            }
            catch { }
        }

        private static void SetSliderSilently(Slider slider, float value)
        {
            if (slider == null) return;
            try
            {
                if (SliderSetMethod != null)
                {
                    SliderSetMethod.Invoke(slider, new object[] { value, false });
                }
                else
                {
                    slider.value = value;
                }
            }
            catch { }
        }

        private static void SetToggleSilently(Toggle toggle, bool isOn)
        {
            if (toggle == null) return;
            try
            {
                if (ToggleSetMethod != null)
                {
                    ToggleSetMethod.Invoke(toggle, new object[] { isOn, false });
                }
                else
                {
                    toggle.isOn = isOn;
                }
            }
            catch { }
        }

        private static int GetEyebrowMaxPtn(ChaControl chaCtrl)
        {
            int count = chaCtrl != null && chaCtrl.eyebrowCtrl != null ? chaCtrl.eyebrowCtrl.GetMaxPtn() : 0;
            return count > 0 ? count - 1 : 0;
        }

        private static int GetEyesPtnCount(ChaControl chaCtrl)
        {
            if (chaCtrl == null) return 0;
            try
            {
                if (chaCtrl.lstCtrl != null)
                {
                    Dictionary<int, ListInfoBase> dict = chaCtrl.lstCtrl.GetCategoryInfo(ChaListDefine.CategoryNo.cha_eyeset);
                    if (dict != null && dict.Count > 0) return dict.Count;
                }
            }
            catch { }
            try
            {
                int n = chaCtrl.GetEyesPtnNum();
                if (n > 0) return n;
            }
            catch { }
            return chaCtrl.eyesCtrl != null ? chaCtrl.eyesCtrl.GetMaxPtn() : 0;
        }

        private static int GetEyesMaxPtn(ChaControl chaCtrl)
        {
            if (chaCtrl == null) return 0;
            try
            {
                if (chaCtrl.lstCtrl != null)
                {
                    Dictionary<int, ListInfoBase> dict = chaCtrl.lstCtrl.GetCategoryInfo(ChaListDefine.CategoryNo.cha_eyeset);
                    if (dict != null && dict.Count > 0)
                    {
                        int maxKey = 0;
                        foreach (int k in dict.Keys)
                        {
                            if (k > maxKey) maxKey = k;
                        }
                        return maxKey;
                    }
                }
            }
            catch { }
            int count = GetEyesPtnCount(chaCtrl);
            return count > 0 ? count - 1 : 0;
        }

        private static int ClampEyesPtn(ChaControl chaCtrl, int requested, int maxKey, List<object> warnings)
        {
            int clamped = ClampInt(requested, 0, maxKey, "eyes_ptn", warnings);
            if (chaCtrl != null && chaCtrl.lstCtrl != null)
            {
                Dictionary<int, ListInfoBase> dict = chaCtrl.lstCtrl.GetCategoryInfo(ChaListDefine.CategoryNo.cha_eyeset);
                if (dict != null && dict.Count > 0 && !dict.ContainsKey(clamped))
                {
                    int nearest = 0;
                    int bestDist = int.MaxValue;
                    foreach (int k in dict.Keys)
                    {
                        int d = Math.Abs(k - clamped);
                        if (d < bestDist || (d == bestDist && k < nearest))
                        {
                            bestDist = d;
                            nearest = k;
                        }
                    }
                    warnings.Add("eyes_ptn " + clamped + " not in cha_eyeset; snapped to nearest valid pattern " + nearest + ".");
                    return nearest;
                }
            }
            return clamped;
        }

        private static int GetMouthMaxPtn(ChaControl chaCtrl)
        {
            int count = chaCtrl != null && chaCtrl.mouthCtrl != null ? chaCtrl.mouthCtrl.GetMaxPtn() : 0;
            return count > 0 ? count - 1 : 0;
        }

        private static int GetLookEyesMaxPtn(ChaControl chaCtrl)
        {
            if (chaCtrl != null && chaCtrl.eyeLookCtrl != null && chaCtrl.eyeLookCtrl.eyeLookScript != null &&
                chaCtrl.eyeLookCtrl.eyeLookScript.eyeTypeStates != null &&
                chaCtrl.eyeLookCtrl.eyeLookScript.eyeTypeStates.Length > 0)
            {
                return chaCtrl.eyeLookCtrl.eyeLookScript.eyeTypeStates.Length - 1;
            }
            return 4;
        }

        private static int GetLookNeckMaxPtn(ChaControl chaCtrl)
        {
            if (chaCtrl != null && chaCtrl.neckLookCtrl != null && chaCtrl.neckLookCtrl.neckLookScript != null &&
                chaCtrl.neckLookCtrl.neckLookScript.neckTypeStates != null &&
                chaCtrl.neckLookCtrl.neckLookScript.neckTypeStates.Length > 0)
            {
                return chaCtrl.neckLookCtrl.neckLookScript.neckTypeStates.Length - 1;
            }
            return 5;
        }

        private static int ClampInt(int raw, int min, int max, string fieldName, List<object> warnings)
        {
            if (max < min) max = min;
            if (raw < min)
            {
                warnings.Add("Clamped " + fieldName + " from " + raw + " to " + min + " (valid range " + min + ".." + max + ").");
                return min;
            }
            if (raw > max)
            {
                warnings.Add("Clamped " + fieldName + " from " + raw + " to " + max + " (valid range " + min + ".." + max + ").");
                return max;
            }
            return raw;
        }

        private static float ClampFloat(float raw, float min, float max, string fieldName, List<object> warnings)
        {
            if (raw < min)
            {
                warnings.Add("Clamped " + fieldName + " from " + raw + " to " + min + ".");
                return min;
            }
            if (raw > max)
            {
                warnings.Add("Clamped " + fieldName + " from " + raw + " to " + max + ".");
                return max;
            }
            return raw;
        }

        private static int? ReadNullableInt(Dictionary<string, object> args, string key1, string key2)
        {
            string key = JsonArgs.HasKey(args, key1) ? key1 : (JsonArgs.HasKey(args, key2) ? key2 : null);
            if (key == null) return null;
            int val;
            if (!JsonArgs.TryToInt(args[key], out val))
            {
                throw new ArgumentException("Invalid integer value for '" + key + "'.");
            }
            return val;
        }

        private static float? ReadNullableFloat(Dictionary<string, object> args, string key1, string key2)
        {
            string key = JsonArgs.HasKey(args, key1) ? key1 : (JsonArgs.HasKey(args, key2) ? key2 : null);
            if (key == null) return null;
            float val;
            if (!JsonArgs.TryToFloat(args[key], out val))
            {
                throw new ArgumentException("Invalid numeric value for '" + key + "'.");
            }
            return val;
        }

        private static bool? ReadNullableBool(Dictionary<string, object> args, string key1, string key2)
        {
            string key = JsonArgs.HasKey(args, key1) ? key1 : (JsonArgs.HasKey(args, key2) ? key2 : null);
            if (key == null) return null;
            object raw = args[key];
            if (raw is bool) return (bool)raw;
            bool parsed;
            if (bool.TryParse(raw.ToString(), out parsed)) return parsed;
            throw new ArgumentException("Invalid boolean value for '" + key + "'.");
        }
    }
}
