using System;
using System.Collections.Generic;
using ChaCustom;
using KoikatsuMCP.Core.Protocol;
using UnityEngine;

namespace KoikatsuMCP.Core.Services
{
    public sealed class HairFacePartService
    {
        private static readonly string[] HairSlotNames = new[] { "back", "front", "side", "ext" };
        private static readonly ChaListDefine.CategoryNo[] HairSlotCategories = new[]
        {
            ChaListDefine.CategoryNo.bo_hair_b,
            ChaListDefine.CategoryNo.bo_hair_f,
            ChaListDefine.CategoryNo.bo_hair_s,
            ChaListDefine.CategoryNo.bo_hair_o
        };

        private readonly CharacterContext _context;

        public HairFacePartService(CharacterContext context)
        {
            _context = context;
        }

        // =====================================================================
        // Hair Parts
        // =====================================================================

        public Dictionary<string, object> GetHairParts()
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            return BuildHairPartsPayload(chaCtrl);
        }

        public Dictionary<string, object> SetHairParts(Dictionary<string, object> args)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            if (args == null || args.Count == 0)
            {
                throw new ArgumentException("At least one hair slot or gloss_id field is required.");
            }
            if (chaCtrl.fileHair == null || chaCtrl.fileHair.parts == null || chaCtrl.fileHair.parts.Length < 4)
            {
                throw new InvalidOperationException("Active character ChaFileHair parts are unavailable.");
            }

            var slotPatches = new Dictionary<int, Dictionary<string, object>>();
            var warnings = new List<object>();

            // Support named slot objects: back / front / side / ext (or option)
            for (int i = 0; i < 4; i++)
            {
                string key = HairSlotNames[i];
                if (args.ContainsKey(key))
                {
                    var obj = JsonArgs.AsObject(args[key]);
                    if (obj != null) slotPatches[i] = obj;
                }
            }
            if (!slotPatches.ContainsKey(3) && args.ContainsKey("option"))
            {
                var optObj = JsonArgs.AsObject(args["option"]);
                if (optObj != null) slotPatches[3] = optObj;
            }

            // Support "parts" as object { "back": {...} } or array [ { "slot": "front"|1, ... } ]
            if (args.ContainsKey("parts") && args["parts"] != null)
            {
                var partsObj = JsonArgs.AsObject(args["parts"]);
                if (partsObj != null)
                {
                    foreach (var kv in partsObj)
                    {
                        int slotIdx = ParseHairSlotIndex(kv.Key);
                        var patch = JsonArgs.AsObject(kv.Value);
                        if (slotIdx >= 0 && patch != null) slotPatches[slotIdx] = patch;
                    }
                }
                else
                {
                    var partsArr = JsonArgs.AsList(args["parts"]);
                    if (partsArr != null)
                    {
                        for (int i = 0; i < partsArr.Count; i++)
                        {
                            var patch = JsonArgs.AsObject(partsArr[i]);
                            if (patch == null) continue;
                            int slotIdx = patch.ContainsKey("slot")
                                ? ParseHairSlotIndex(patch["slot"] != null ? patch["slot"].ToString() : string.Empty)
                                : i;
                            if (slotIdx >= 0 && slotIdx < 4) slotPatches[slotIdx] = patch;
                        }
                    }
                }
            }

            // Support single-slot shorthand: { "slot": "front"|1, "id": ..., "base_color": ... }
            if (JsonArgs.HasKey(args, "slot"))
            {
                int slotIdx = ParseHairSlotIndex(args["slot"].ToString());
                if (slotIdx < 0 || slotIdx > 3)
                {
                    throw new ArgumentException("Invalid hair slot '" + args["slot"] + "'. Expected back(0), front(1), side(2), or ext(3).");
                }
                slotPatches[slotIdx] = args;
            }

            int? glossId = ReadNullableInt(args, "gloss_id", "glossId");
            if (slotPatches.Count == 0 && !glossId.HasValue)
            {
                throw new ArgumentException("No valid hair updates provided. Specify back/front/side/ext, slot, parts, or gloss_id.");
            }

            bool forceReload = JsonArgs.GetBool(args, "force_reload", JsonArgs.GetBool(args, "forceReload", false));
            var updatedSlots = new List<object>();
            bool[] touched = new bool[4];
            bool glossUpdated = false;

            if (glossId.HasValue)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_hairgloss, glossId.Value, "gloss_id");
                chaCtrl.fileHair.glossId = glossId.Value;
                chaCtrl.LoadHairGlossMask();
                chaCtrl.ChangeSettingHairGlossMaskAll();
                glossUpdated = true;
            }

            foreach (var kv in slotPatches)
            {
                int slot = kv.Key;
                Dictionary<string, object> patch = kv.Value;
                if (ApplyHairSlotPatch(chaCtrl, slot, patch, forceReload, warnings))
                {
                    touched[slot] = true;
                    updatedSlots.Add(HairSlotNames[slot]);
                }
            }

            SyncHairMakerUi(touched[0], touched[1], touched[2], touched[3], glossUpdated);

            Dictionary<string, object> payload = BuildHairPartsPayload(chaCtrl);
            payload["updatedSlots"] = updatedSlots;
            payload["glossUpdated"] = glossUpdated;
            if (warnings.Count > 0) payload["warnings"] = warnings;
            return payload;
        }

        public Dictionary<string, object> ExportHairSnapshot(ChaControl chaCtrl)
        {
            if (chaCtrl == null || chaCtrl.fileHair == null || chaCtrl.fileHair.parts == null)
            {
                return new Dictionary<string, object>();
            }

            var parts = new List<object>();
            for (int i = 0; i < Math.Min(4, chaCtrl.fileHair.parts.Length); i++)
            {
                ChaFileHair.PartsInfo p = chaCtrl.fileHair.parts[i];
                if (p == null) continue;
                var acsColors = new List<object>();
                if (p.acsColor != null)
                {
                    for (int j = 0; j < p.acsColor.Length; j++)
                    {
                        acsColors.Add("#" + ColorUtility.ToHtmlStringRGBA(p.acsColor[j]));
                    }
                }
                parts.Add(new Dictionary<string, object>
                {
                    { "slot", i },
                    { "id", p.id },
                    { "base_color", "#" + ColorUtility.ToHtmlStringRGBA(p.baseColor) },
                    { "start_color", "#" + ColorUtility.ToHtmlStringRGBA(p.startColor) },
                    { "end_color", "#" + ColorUtility.ToHtmlStringRGBA(p.endColor) },
                    { "outline_color", "#" + ColorUtility.ToHtmlStringRGBA(p.outlineColor) },
                    { "acs_color", acsColors },
                    { "length", (float)Math.Round(p.length, 5) },
                    { "no_shake", p.noShake }
                });
            }

            return new Dictionary<string, object>
            {
                { "gloss_id", chaCtrl.fileHair.glossId },
                { "parts", parts }
            };
        }

        public int RestoreHairSnapshot(ChaControl chaCtrl, Dictionary<string, object> saved)
        {
            if (chaCtrl == null || saved == null || chaCtrl.fileHair == null || chaCtrl.fileHair.parts == null) return 0;

            int restoredCount = 0;
            bool[] touched = new bool[4];
            bool glossChanged = false;
            var warnings = new List<object>();

            int? glossId = ReadNullableInt(saved, "gloss_id", "glossId");
            if (glossId.HasValue && chaCtrl.fileHair.glossId != glossId.Value)
            {
                chaCtrl.fileHair.glossId = glossId.Value;
                chaCtrl.LoadHairGlossMask();
                chaCtrl.ChangeSettingHairGlossMaskAll();
                glossChanged = true;
                restoredCount++;
            }

            var partsList = JsonArgs.AsList(saved.ContainsKey("parts") ? saved["parts"] : null);
            if (partsList != null)
            {
                for (int i = 0; i < partsList.Count; i++)
                {
                    var patch = JsonArgs.AsObject(partsList[i]);
                    if (patch == null) continue;
                    int slot = JsonArgs.GetInt(patch, "slot", i);
                    if (slot < 0 || slot >= 4) continue;
                    if (RestoreHairSlotIfChanged(chaCtrl, slot, patch, warnings))
                    {
                        touched[slot] = true;
                        restoredCount++;
                    }
                }
            }

            if (restoredCount > 0)
            {
                SyncHairMakerUi(touched[0], touched[1], touched[2], touched[3], glossChanged);
            }
            return restoredCount;
        }

        private bool ApplyHairSlotPatch(
            ChaControl chaCtrl,
            int slot,
            Dictionary<string, object> patch,
            bool forceReload,
            List<object> warnings)
        {
            ChaFileHair.PartsInfo p = chaCtrl.fileHair.parts[slot];
            if (p == null) return false;

            bool anyApplied = false;
            bool idReloaded = false;

            if (JsonArgs.HasKey(patch, "gloss_color") || JsonArgs.HasKey(patch, "glossColor"))
            {
                warnings.Add(
                    "Slot '" + HairSlotNames[slot] + "': ChaFileHair.PartsInfo in Koikatsu (KK1) has no per-slot gloss_color field; " +
                    "use root gloss_id (mt_hairgloss) or KK_MaterialEditor instead.");
            }

            int? newId = ReadNullableInt(patch, "id", "part_id");
            if (newId.HasValue)
            {
                ValidateCatalogId(chaCtrl, HairSlotCategories[slot], newId.Value, HairSlotNames[slot] + ".id");
                bool changed = p.id != newId.Value || forceReload;
                p.id = newId.Value;
                if (changed)
                {
                    ReloadHairSlot(chaCtrl, slot);
                    idReloaded = true;
                }
                anyApplied = true;
            }

            Color col;
            bool updBase = false;
            bool updStart = false;
            bool updEnd = false;

            if (TryReadColor(patch, "base_color", "baseColor", out col))
            {
                p.baseColor = new Color(col.r, col.g, col.b, 1f);
                updBase = true;
                anyApplied = true;
            }
            if (TryReadColor(patch, "start_color", "startColor", out col))
            {
                p.startColor = new Color(col.r, col.g, col.b, 1f);
                updStart = true;
                anyApplied = true;
            }
            if (TryReadColor(patch, "end_color", "endColor", out col))
            {
                p.endColor = new Color(col.r, col.g, col.b, 1f);
                updEnd = true;
                anyApplied = true;
            }

            if (updBase || updStart || updEnd || idReloaded)
            {
                chaCtrl.ChangeSettingHairColor(slot, updBase || idReloaded, updStart || idReloaded, updEnd || idReloaded);
            }

            if (TryReadColor(patch, "outline_color", "outlineColor", out col))
            {
                p.outlineColor = new Color(col.r, col.g, col.b, col.a);
                chaCtrl.ChangeSettingHairOutlineColor(slot);
                anyApplied = true;
            }
            else if (idReloaded)
            {
                chaCtrl.ChangeSettingHairOutlineColor(slot);
            }

            object rawAcs = patch.ContainsKey("acs_color")
                ? patch["acs_color"]
                : (patch.ContainsKey("acsColor") ? patch["acsColor"] : null);
            if (rawAcs != null && p.acsColor != null)
            {
                bool acsChanged = ApplyColorArrayPatch(p.acsColor, rawAcs, HairSlotNames[slot] + ".acs_color");
                if (acsChanged)
                {
                    chaCtrl.ChangeSettingHairAcsColor(slot);
                    anyApplied = true;
                }
            }
            else if (idReloaded)
            {
                chaCtrl.ChangeSettingHairAcsColor(slot);
            }

            float? len = ReadNullableFloat(patch, "length", "hairLength");
            if (len.HasValue)
            {
                p.length = Mathf.Clamp(len.Value, 0f, 1f);
                chaCtrl.ChangeSettingHairLength(slot);
                anyApplied = true;
            }
            else if (idReloaded)
            {
                chaCtrl.ChangeSettingHairLength(slot);
            }

            bool? noShake = ReadNullableBool(patch, "no_shake", "noShake");
            if (noShake.HasValue)
            {
                p.noShake = noShake.Value;
                chaCtrl.ChangeShakeHair(slot);
                anyApplied = true;
            }

            return anyApplied;
        }

        private bool RestoreHairSlotIfChanged(ChaControl chaCtrl, int slot, Dictionary<string, object> saved, List<object> warnings)
        {
            ChaFileHair.PartsInfo p = chaCtrl.fileHair.parts[slot];
            if (p == null) return false;

            bool changed = false;
            bool reloaded = false;

            int? savedId = ReadNullableInt(saved, "id", "part_id");
            if (savedId.HasValue && p.id != savedId.Value)
            {
                p.id = savedId.Value;
                ReloadHairSlot(chaCtrl, slot);
                reloaded = true;
                changed = true;
            }

            Color c;
            bool c0 = false, c1 = false, c2 = false;
            if (TryReadColor(saved, "base_color", "baseColor", out c) && !ColorsNearlyEqual(p.baseColor, c))
            {
                p.baseColor = c; c0 = true; changed = true;
            }
            if (TryReadColor(saved, "start_color", "startColor", out c) && !ColorsNearlyEqual(p.startColor, c))
            {
                p.startColor = c; c1 = true; changed = true;
            }
            if (TryReadColor(saved, "end_color", "endColor", out c) && !ColorsNearlyEqual(p.endColor, c))
            {
                p.endColor = c; c2 = true; changed = true;
            }
            if (c0 || c1 || c2 || reloaded)
            {
                chaCtrl.ChangeSettingHairColor(slot, c0 || reloaded, c1 || reloaded, c2 || reloaded);
            }

            if (TryReadColor(saved, "outline_color", "outlineColor", out c) && !ColorsNearlyEqual(p.outlineColor, c))
            {
                p.outlineColor = c;
                chaCtrl.ChangeSettingHairOutlineColor(slot);
                changed = true;
            }
            else if (reloaded)
            {
                chaCtrl.ChangeSettingHairOutlineColor(slot);
            }

            if (saved.ContainsKey("acs_color") && saved["acs_color"] != null && p.acsColor != null)
            {
                if (ApplyColorArrayPatchIfDifferent(p.acsColor, saved["acs_color"]))
                {
                    chaCtrl.ChangeSettingHairAcsColor(slot);
                    changed = true;
                }
                else if (reloaded)
                {
                    chaCtrl.ChangeSettingHairAcsColor(slot);
                }
            }

            float? len = ReadNullableFloat(saved, "length", "hairLength");
            if (len.HasValue && Math.Abs(p.length - len.Value) > 1e-4f)
            {
                p.length = len.Value;
                chaCtrl.ChangeSettingHairLength(slot);
                changed = true;
            }
            else if (reloaded)
            {
                chaCtrl.ChangeSettingHairLength(slot);
            }

            bool? noShake = ReadNullableBool(saved, "no_shake", "noShake");
            if (noShake.HasValue && p.noShake != noShake.Value)
            {
                p.noShake = noShake.Value;
                chaCtrl.ChangeShakeHair(slot);
                changed = true;
            }

            return changed;
        }

        private static void ReloadHairSlot(ChaControl chaCtrl, int slot)
        {
            switch (slot)
            {
                case 0: chaCtrl.ChangeHairBack(true); break;
                case 1: chaCtrl.ChangeHairFront(true); break;
                case 2: chaCtrl.ChangeHairSide(true); break;
                case 3: chaCtrl.ChangeHairOption(true); break;
            }
        }

        private Dictionary<string, object> BuildHairPartsPayload(ChaControl chaCtrl)
        {
            var payload = new Dictionary<string, object>
            {
                { "ok", true },
                { "gloss_id", chaCtrl.fileHair.glossId },
                { "gloss_name", ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_hairgloss, chaCtrl.fileHair.glossId) },
                { "gloss_color_supported", false }
            };

            var partsArr = new List<object>();
            for (int i = 0; i < 4; i++)
            {
                ChaFileHair.PartsInfo p = chaCtrl.fileHair.parts[i];
                var acsColors = new List<object>();
                if (p != null && p.acsColor != null)
                {
                    for (int j = 0; j < p.acsColor.Length; j++)
                    {
                        acsColors.Add(JsonArgs.ColorToJson(p.acsColor[j]));
                    }
                }

                int acsCount = 0;
                try { acsCount = chaCtrl.GetHairAcsColorNum(i); } catch { }

                var slotDto = new Dictionary<string, object>
                {
                    { "slot", i },
                    { "slot_name", HairSlotNames[i] },
                    { "id", p != null ? p.id : 0 },
                    { "name", p != null ? ResolvePartName(chaCtrl, HairSlotCategories[i], p.id) : string.Empty },
                    { "base_color", p != null ? JsonArgs.ColorToJson(p.baseColor) : null },
                    { "start_color", p != null ? JsonArgs.ColorToJson(p.startColor) : null },
                    { "end_color", p != null ? JsonArgs.ColorToJson(p.endColor) : null },
                    { "outline_color", p != null ? JsonArgs.ColorToJson(p.outlineColor) : null },
                    { "gloss_color", null },
                    { "acs_color", acsColors },
                    { "acs_color_count", acsCount },
                    { "length", p != null ? (float)Math.Round(p.length, 4) : 0f },
                    { "no_shake", p != null && p.noShake }
                };

                payload[HairSlotNames[i]] = slotDto;
                partsArr.Add(slotDto);
            }

            payload["parts"] = partsArr;
            return payload;
        }

        private void SyncHairMakerUi(bool back, bool front, bool side, bool ext, bool etc)
        {
            try
            {
                CustomBase cb = _context.GetCustomBase();
                if (cb == null) return;
                cb.updateCustomUI = true;
                if (back) cb.updateCvsHairBack = true;
                if (front) cb.updateCvsHairFront = true;
                if (side) cb.updateCvsHairSide = true;
                if (ext) cb.updateCvsHairExtension = true;
                if (etc) cb.updateCvsHairEtc = true;
            }
            catch { }
        }

        // =====================================================================
        // Face Parts & Makeup
        // =====================================================================

        public Dictionary<string, object> GetFaceParts()
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            return BuildFacePartsPayload(chaCtrl);
        }

        public Dictionary<string, object> SetFaceParts(Dictionary<string, object> args)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            if (args == null || args.Count == 0)
            {
                throw new ArgumentException("At least one face part or makeup field is required.");
            }
            if (chaCtrl.fileFace == null)
            {
                throw new InvalidOperationException("Active character ChaFileFace is unavailable.");
            }

            ChaFileFace face = chaCtrl.fileFace;
            ChaFileMakeup makeup = GetActiveMakeup(chaCtrl);
            var updated = new List<object>();

            bool uiFaceAll = false;
            bool uiEyebrow = false;
            bool uiEye01 = false;
            bool uiEye02 = false;
            bool uiMouth = false;
            bool uiMakeup = false;

            // 1) Head ID FIRST because ChangeHead rebuilds head meshes/renderers/textures from fileFace.
            int? headId = ReadNullableInt(args, "head_id", "headId");
            bool forceHeadReload = JsonArgs.GetBool(args, "force_head_reload", false);
            if (headId.HasValue)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.bo_head, headId.Value, "head_id");
                bool changed = face.headId != headId.Value || forceHeadReload;
                face.headId = headId.Value;
                if (changed)
                {
                    chaCtrl.ChangeHead(headId.Value, true);
                }
                updated.Add("head_id");
                uiFaceAll = true;
            }

            // 2) Eyebrow
            int? eyebrowId = ReadNullableInt(args, "eyebrow_id", "eyebrowId");
            if (eyebrowId.HasValue)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_eyebrow, eyebrowId.Value, "eyebrow_id");
                face.eyebrowId = eyebrowId.Value;
                chaCtrl.ChangeSettingEyebrow();
                updated.Add("eyebrow_id");
                uiEyebrow = true;
            }

            Color col;
            if (TryReadColor(args, "eyebrow_color", "eyebrowColor", out col))
            {
                face.eyebrowColor = col;
                chaCtrl.ChangeSettingEyebrowColor();
                updated.Add("eyebrow_color");
                uiEyebrow = true;
            }

            // 3) Eyelashes / Eyelines (KK1: eyelineUpId, eyelineDownId, eyelineColor)
            int? eyelineUpId = ReadNullableInt(args, "eyelashes_id", "eyeline_up_id") ?? ReadNullableInt(args, "eyelashesId", "eyelineUpId");
            if (eyelineUpId.HasValue)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_eyeline_up, eyelineUpId.Value, "eyelashes_id");
                face.eyelineUpId = eyelineUpId.Value;
                chaCtrl.ChangeSettingEyelineUp();
                updated.Add("eyelashes_id");
                uiEye01 = true;
            }

            int? eyelineDownId = ReadNullableInt(args, "eyelashes_down_id", "eyeline_down_id") ?? ReadNullableInt(args, "eyelashesDownId", "eyelineDownId");
            if (eyelineDownId.HasValue)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_eyeline_down, eyelineDownId.Value, "eyelashes_down_id");
                face.eyelineDownId = eyelineDownId.Value;
                chaCtrl.ChangeSettingEyelineDown();
                updated.Add("eyelashes_down_id");
                uiEye01 = true;
            }

            if (TryReadColor(args, "eyelashes_color", "eyeline_color", out col) ||
                TryReadColor(args, "eyelashesColor", "eyelineColor", out col))
            {
                face.eyelineColor = col;
                chaCtrl.ChangeSettingEyelineColor();
                updated.Add("eyelashes_color");
                uiEye01 = true;
            }

            // 4) Eyes (pupil[0] = left, pupil[1] = right; optional "eye" shorthand applies to both)
            Dictionary<string, object> eyeBoth = args.ContainsKey("eye") ? JsonArgs.AsObject(args["eye"]) : null;
            Dictionary<string, object> eyeLeft = args.ContainsKey("eye_left")
                ? JsonArgs.AsObject(args["eye_left"])
                : (args.ContainsKey("eyeLeft") ? JsonArgs.AsObject(args["eyeLeft"]) : null);
            Dictionary<string, object> eyeRight = args.ContainsKey("eye_right")
                ? JsonArgs.AsObject(args["eye_right"])
                : (args.ContainsKey("eyeRight") ? JsonArgs.AsObject(args["eyeRight"]) : null);

            if (eyeBoth != null)
            {
                if (eyeLeft == null) eyeLeft = eyeBoth;
                if (eyeRight == null) eyeRight = eyeBoth;
            }

            if (eyeLeft != null && face.pupil != null && face.pupil.Length > 0)
            {
                bool bTex, mTex, colOff;
                if (ApplyPupilPatch(chaCtrl, face.pupil[0], eyeLeft, "eye_left", out bTex, out mTex, out colOff))
                {
                    chaCtrl.ChangeSettingEyeL(bTex, mTex, colOff);
                    updated.Add("eye_left");
                    uiEye02 = true;
                }
            }

            if (eyeRight != null && face.pupil != null && face.pupil.Length > 1)
            {
                bool bTex, mTex, colOff;
                if (ApplyPupilPatch(chaCtrl, face.pupil[1], eyeRight, "eye_right", out bTex, out mTex, out colOff))
                {
                    chaCtrl.ChangeSettingEyeR(bTex, mTex, colOff);
                    updated.Add("eye_right");
                    uiEye02 = true;
                }
            }

            // 5) Eye Highlights (Up / Down)
            int? hlUpId = ReadNullableInt(args, "hl_up_id", "hlUpId");
            if (hlUpId.HasValue)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_eye_hi_up, hlUpId.Value, "hl_up_id");
                face.hlUpId = hlUpId.Value;
                chaCtrl.ChangeSettingEyeHiUp();
                updated.Add("hl_up_id");
                uiEye02 = true;
            }
            if (TryReadColor(args, "hl_up_color", "hlUpColor", out col))
            {
                face.hlUpColor = col;
                chaCtrl.ChangeSettingEyeHiUpColor();
                updated.Add("hl_up_color");
                uiEye02 = true;
            }
            float? hlUpY = ReadNullableFloat(args, "hl_up_y", "hlUpY");
            if (hlUpY.HasValue)
            {
                face.hlUpY = Mathf.Clamp01(hlUpY.Value);
                chaCtrl.ChangeSettingEyeHLUpPosY();
                updated.Add("hl_up_y");
                uiEye02 = true;
            }

            int? hlDownId = ReadNullableInt(args, "hl_down_id", "hlDownId");
            if (hlDownId.HasValue)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_eye_hi_down, hlDownId.Value, "hl_down_id");
                face.hlDownId = hlDownId.Value;
                chaCtrl.ChangeSettingEyeHiDown();
                updated.Add("hl_down_id");
                uiEye02 = true;
            }
            if (TryReadColor(args, "hl_down_color", "hlDownColor", out col))
            {
                face.hlDownColor = col;
                chaCtrl.ChangeSettingEyeHiDownColor();
                updated.Add("hl_down_color");
                uiEye02 = true;
            }
            float? hlDownY = ReadNullableFloat(args, "hl_down_y", "hlDownY");
            if (hlDownY.HasValue)
            {
                face.hlDownY = Mathf.Clamp01(hlDownY.Value);
                chaCtrl.ChangeSettingEyeHLDownPosY();
                updated.Add("hl_down_y");
                uiEye02 = true;
            }

            // 6) Sclera / White of Eye (optional)
            bool updWhiteTex = false;
            bool updWhiteCol = false;
            int? whiteId = ReadNullableInt(args, "white_id", "whiteId");
            if (whiteId.HasValue)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_eye_white, whiteId.Value, "white_id");
                face.whiteId = whiteId.Value;
                updWhiteTex = true;
                updated.Add("white_id");
            }
            if (TryReadColor(args, "white_base_color", "whiteBaseColor", out col))
            {
                face.whiteBaseColor = col;
                updWhiteCol = true;
                updated.Add("white_base_color");
            }
            if (TryReadColor(args, "white_sub_color", "whiteSubColor", out col))
            {
                face.whiteSubColor = col;
                updWhiteCol = true;
                updated.Add("white_sub_color");
            }
            if (updWhiteTex || updWhiteCol)
            {
                chaCtrl.ChangeSettingWhiteOfEye(updWhiteTex, updWhiteCol);
                uiEye02 = true;
            }

            // 7) Double Tooth (fang)
            bool? doubleTooth = ReadNullableBool(args, "double_tooth", "doubleTooth");
            if (doubleTooth.HasValue)
            {
                face.doubleTooth = doubleTooth.Value;
                chaCtrl.VisibleDoubleTooth();
                updated.Add("double_tooth");
                uiMouth = true;
            }

            // 8) Baked face-texture overlays (cheek + lipline)
            bool cmTexCheek = false;
            bool cmColCheek = false;
            bool cmTexLipLine = false;
            bool cmColLipLine = false;

            int? cheekId = ReadNullableInt(args, "cheek_id", "cheekId");
            if (cheekId.HasValue && makeup != null)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_cheek, cheekId.Value, "cheek_id");
                makeup.cheekId = cheekId.Value;
                cmTexCheek = true;
                updated.Add("cheek_id");
                uiMakeup = true;
            }
            if (makeup != null && TryReadColor(args, "cheek_color", "cheekColor", out col))
            {
                makeup.cheekColor = col;
                cmColCheek = true;
                updated.Add("cheek_color");
                uiMakeup = true;
            }

            int? liplineId = ReadNullableInt(args, "lipline_id", "lipLineId");
            if (liplineId.HasValue)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_lipline, liplineId.Value, "lipline_id");
                face.lipLineId = liplineId.Value;
                cmTexLipLine = true;
                updated.Add("lipline_id");
                uiMouth = true;
            }
            if (TryReadColor(args, "lipline_color", "lipLineColor", out col))
            {
                face.lipLineColor = col;
                cmColLipLine = true;
                updated.Add("lipline_color");
                uiMouth = true;
            }

            if (cmTexCheek || cmTexLipLine || cmColCheek || cmColLipLine)
            {
                if (cmTexCheek || cmTexLipLine)
                {
                    chaCtrl.AddUpdateCMFaceTexFlags(false, false, false, false, cmTexCheek, cmTexLipLine, false);
                }
                if (cmColCheek || cmColLipLine)
                {
                    chaCtrl.AddUpdateCMFaceColorFlags(false, false, false, false, cmColCheek, cmColLipLine, false);
                }
                chaCtrl.CreateFaceTexture();
                chaCtrl.SetFaceBaseMaterial();
            }

            // 9) Eyeshadow & Lip (shader overlays on customTexCtrlFace.matDraw)
            int? eyeshadowId = ReadNullableInt(args, "eyeshadow_id", "eyeshadowId");
            if (eyeshadowId.HasValue && makeup != null)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_eyeshadow, eyeshadowId.Value, "eyeshadow_id");
                makeup.eyeshadowId = eyeshadowId.Value;
                chaCtrl.ChangeSettingEyeShadow();
                updated.Add("eyeshadow_id");
                uiMakeup = true;
            }
            if (makeup != null && TryReadColor(args, "eyeshadow_color", "eyeshadowColor", out col))
            {
                makeup.eyeshadowColor = col;
                chaCtrl.ChangeSettingEyeShadowColor();
                updated.Add("eyeshadow_color");
                uiMakeup = true;
            }

            int? lipId = ReadNullableInt(args, "lip_id", "lipId");
            if (lipId.HasValue && makeup != null)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_lip, lipId.Value, "lip_id");
                makeup.lipId = lipId.Value;
                chaCtrl.ChangeSettingLip();
                updated.Add("lip_id");
                uiMakeup = true;
            }
            if (makeup != null && TryReadColor(args, "lip_color", "lipColor", out col))
            {
                makeup.lipColor = col;
                chaCtrl.ChangeSettingLipColor();
                updated.Add("lip_color");
                uiMakeup = true;
            }

            if (updated.Count == 0)
            {
                throw new ArgumentException("No valid face part parameters provided.");
            }

            SyncFacePartsMakerUi(uiFaceAll, uiEyebrow, uiEye01, uiEye02, uiMouth, uiMakeup);

            Dictionary<string, object> payload = BuildFacePartsPayload(chaCtrl);
            payload["updated"] = updated;
            payload["updatedCount"] = updated.Count;
            return payload;
        }

        public Dictionary<string, object> ExportFaceSnapshot(ChaControl chaCtrl)
        {
            if (chaCtrl == null || chaCtrl.fileFace == null) return new Dictionary<string, object>();
            ChaFileFace f = chaCtrl.fileFace;
            ChaFileMakeup m = GetActiveMakeup(chaCtrl);

            var dict = new Dictionary<string, object>
            {
                { "head_id", f.headId },
                { "eyebrow_id", f.eyebrowId },
                { "eyebrow_color", "#" + ColorUtility.ToHtmlStringRGBA(f.eyebrowColor) },
                { "eyelashes_id", f.eyelineUpId },
                { "eyelashes_down_id", f.eyelineDownId },
                { "eyelashes_color", "#" + ColorUtility.ToHtmlStringRGBA(f.eyelineColor) },
                { "hl_up_id", f.hlUpId },
                { "hl_up_color", "#" + ColorUtility.ToHtmlStringRGBA(f.hlUpColor) },
                { "hl_up_y", (float)Math.Round(f.hlUpY, 5) },
                { "hl_down_id", f.hlDownId },
                { "hl_down_color", "#" + ColorUtility.ToHtmlStringRGBA(f.hlDownColor) },
                { "hl_down_y", (float)Math.Round(f.hlDownY, 5) },
                { "white_id", f.whiteId },
                { "white_base_color", "#" + ColorUtility.ToHtmlStringRGBA(f.whiteBaseColor) },
                { "white_sub_color", "#" + ColorUtility.ToHtmlStringRGBA(f.whiteSubColor) },
                { "lipline_id", f.lipLineId },
                { "lipline_color", "#" + ColorUtility.ToHtmlStringRGBA(f.lipLineColor) },
                { "double_tooth", f.doubleTooth }
            };

            if (f.pupil != null && f.pupil.Length >= 2)
            {
                dict["eye_left"] = ExportPupilSnapshot(f.pupil[0]);
                dict["eye_right"] = ExportPupilSnapshot(f.pupil[1]);
            }

            if (m != null)
            {
                dict["cheek_id"] = m.cheekId;
                dict["cheek_color"] = "#" + ColorUtility.ToHtmlStringRGBA(m.cheekColor);
                dict["eyeshadow_id"] = m.eyeshadowId;
                dict["eyeshadow_color"] = "#" + ColorUtility.ToHtmlStringRGBA(m.eyeshadowColor);
                dict["lip_id"] = m.lipId;
                dict["lip_color"] = "#" + ColorUtility.ToHtmlStringRGBA(m.lipColor);
            }

            return dict;
        }

        public bool RestoreFaceSnapshot(ChaControl chaCtrl, Dictionary<string, object> saved)
        {
            if (chaCtrl == null || saved == null || saved.Count == 0 || chaCtrl.fileFace == null) return false;

            ChaFileFace f = chaCtrl.fileFace;
            ChaFileMakeup m = GetActiveMakeup(chaCtrl);
            bool anyChanged = false;
            bool headChanged = false;

            int? headId = ReadNullableInt(saved, "head_id", "headId");
            if (headId.HasValue && f.headId != headId.Value)
            {
                f.headId = headId.Value;
                chaCtrl.ChangeHead(headId.Value, true);
                headChanged = true;
                anyChanged = true;
            }

            int? iv;
            float? fv;
            bool? bv;
            Color c;

            iv = ReadNullableInt(saved, "eyebrow_id", "eyebrowId");
            if (iv.HasValue && (f.eyebrowId != iv.Value || headChanged))
            {
                f.eyebrowId = iv.Value;
                chaCtrl.ChangeSettingEyebrow();
                anyChanged = true;
            }
            if (TryReadColor(saved, "eyebrow_color", "eyebrowColor", out c) && (!ColorsNearlyEqual(f.eyebrowColor, c) || headChanged))
            {
                f.eyebrowColor = c;
                chaCtrl.ChangeSettingEyebrowColor();
                anyChanged = true;
            }

            iv = ReadNullableInt(saved, "eyelashes_id", "eyeline_up_id");
            if (iv.HasValue && (f.eyelineUpId != iv.Value || headChanged))
            {
                f.eyelineUpId = iv.Value;
                chaCtrl.ChangeSettingEyelineUp();
                anyChanged = true;
            }
            iv = ReadNullableInt(saved, "eyelashes_down_id", "eyeline_down_id");
            if (iv.HasValue && (f.eyelineDownId != iv.Value || headChanged))
            {
                f.eyelineDownId = iv.Value;
                chaCtrl.ChangeSettingEyelineDown();
                anyChanged = true;
            }
            if (TryReadColor(saved, "eyelashes_color", "eyeline_color", out c) && (!ColorsNearlyEqual(f.eyelineColor, c) || headChanged))
            {
                f.eyelineColor = c;
                chaCtrl.ChangeSettingEyelineColor();
                anyChanged = true;
            }

            if (f.pupil != null && f.pupil.Length >= 2)
            {
                var leftSaved = JsonArgs.AsObject(saved.ContainsKey("eye_left") ? saved["eye_left"] : null);
                if (leftSaved != null)
                {
                    bool bTex, mTex, colOff;
                    if (RestorePupilIfChanged(f.pupil[0], leftSaved, headChanged, out bTex, out mTex, out colOff))
                    {
                        chaCtrl.ChangeSettingEyeL(bTex, mTex, colOff);
                        anyChanged = true;
                    }
                }
                var rightSaved = JsonArgs.AsObject(saved.ContainsKey("eye_right") ? saved["eye_right"] : null);
                if (rightSaved != null)
                {
                    bool bTex, mTex, colOff;
                    if (RestorePupilIfChanged(f.pupil[1], rightSaved, headChanged, out bTex, out mTex, out colOff))
                    {
                        chaCtrl.ChangeSettingEyeR(bTex, mTex, colOff);
                        anyChanged = true;
                    }
                }
            }

            iv = ReadNullableInt(saved, "hl_up_id", "hlUpId");
            if (iv.HasValue && (f.hlUpId != iv.Value || headChanged)) { f.hlUpId = iv.Value; chaCtrl.ChangeSettingEyeHiUp(); anyChanged = true; }
            if (TryReadColor(saved, "hl_up_color", "hlUpColor", out c) && (!ColorsNearlyEqual(f.hlUpColor, c) || headChanged)) { f.hlUpColor = c; chaCtrl.ChangeSettingEyeHiUpColor(); anyChanged = true; }
            fv = ReadNullableFloat(saved, "hl_up_y", "hlUpY");
            if (fv.HasValue && (Math.Abs(f.hlUpY - fv.Value) > 1e-4f || headChanged)) { f.hlUpY = fv.Value; chaCtrl.ChangeSettingEyeHLUpPosY(); anyChanged = true; }

            iv = ReadNullableInt(saved, "hl_down_id", "hlDownId");
            if (iv.HasValue && (f.hlDownId != iv.Value || headChanged)) { f.hlDownId = iv.Value; chaCtrl.ChangeSettingEyeHiDown(); anyChanged = true; }
            if (TryReadColor(saved, "hl_down_color", "hlDownColor", out c) && (!ColorsNearlyEqual(f.hlDownColor, c) || headChanged)) { f.hlDownColor = c; chaCtrl.ChangeSettingEyeHiDownColor(); anyChanged = true; }
            fv = ReadNullableFloat(saved, "hl_down_y", "hlDownY");
            if (fv.HasValue && (Math.Abs(f.hlDownY - fv.Value) > 1e-4f || headChanged)) { f.hlDownY = fv.Value; chaCtrl.ChangeSettingEyeHLDownPosY(); anyChanged = true; }

            bool updWhiteTex = false;
            bool updWhiteCol = false;
            iv = ReadNullableInt(saved, "white_id", "whiteId");
            if (iv.HasValue && (f.whiteId != iv.Value || headChanged)) { f.whiteId = iv.Value; updWhiteTex = true; anyChanged = true; }
            if (TryReadColor(saved, "white_base_color", "whiteBaseColor", out c) && (!ColorsNearlyEqual(f.whiteBaseColor, c) || headChanged)) { f.whiteBaseColor = c; updWhiteCol = true; anyChanged = true; }
            if (TryReadColor(saved, "white_sub_color", "whiteSubColor", out c) && (!ColorsNearlyEqual(f.whiteSubColor, c) || headChanged)) { f.whiteSubColor = c; updWhiteCol = true; anyChanged = true; }
            if (updWhiteTex || updWhiteCol) chaCtrl.ChangeSettingWhiteOfEye(updWhiteTex, updWhiteCol);

            bv = ReadNullableBool(saved, "double_tooth", "doubleTooth");
            if (bv.HasValue && (f.doubleTooth != bv.Value || headChanged))
            {
                f.doubleTooth = bv.Value;
                chaCtrl.VisibleDoubleTooth();
                anyChanged = true;
            }

            bool cmTexCheek = false, cmColCheek = false, cmTexLipLine = false, cmColLipLine = false;
            if (m != null)
            {
                iv = ReadNullableInt(saved, "cheek_id", "cheekId");
                if (iv.HasValue && (m.cheekId != iv.Value || headChanged)) { m.cheekId = iv.Value; cmTexCheek = true; anyChanged = true; }
                if (TryReadColor(saved, "cheek_color", "cheekColor", out c) && (!ColorsNearlyEqual(m.cheekColor, c) || headChanged)) { m.cheekColor = c; cmColCheek = true; anyChanged = true; }
            }
            iv = ReadNullableInt(saved, "lipline_id", "lipLineId");
            if (iv.HasValue && (f.lipLineId != iv.Value || headChanged)) { f.lipLineId = iv.Value; cmTexLipLine = true; anyChanged = true; }
            if (TryReadColor(saved, "lipline_color", "lipLineColor", out c) && (!ColorsNearlyEqual(f.lipLineColor, c) || headChanged)) { f.lipLineColor = c; cmColLipLine = true; anyChanged = true; }

            if (cmTexCheek || cmTexLipLine || cmColCheek || cmColLipLine)
            {
                if (cmTexCheek || cmTexLipLine) chaCtrl.AddUpdateCMFaceTexFlags(false, false, false, false, cmTexCheek, cmTexLipLine, false);
                if (cmColCheek || cmColLipLine) chaCtrl.AddUpdateCMFaceColorFlags(false, false, false, false, cmColCheek, cmColLipLine, false);
                chaCtrl.CreateFaceTexture();
                chaCtrl.SetFaceBaseMaterial();
            }

            if (m != null)
            {
                iv = ReadNullableInt(saved, "eyeshadow_id", "eyeshadowId");
                if (iv.HasValue && (m.eyeshadowId != iv.Value || headChanged)) { m.eyeshadowId = iv.Value; chaCtrl.ChangeSettingEyeShadow(); anyChanged = true; }
                if (TryReadColor(saved, "eyeshadow_color", "eyeshadowColor", out c) && (!ColorsNearlyEqual(m.eyeshadowColor, c) || headChanged)) { m.eyeshadowColor = c; chaCtrl.ChangeSettingEyeShadowColor(); anyChanged = true; }

                iv = ReadNullableInt(saved, "lip_id", "lipId");
                if (iv.HasValue && (m.lipId != iv.Value || headChanged)) { m.lipId = iv.Value; chaCtrl.ChangeSettingLip(); anyChanged = true; }
                if (TryReadColor(saved, "lip_color", "lipColor", out c) && (!ColorsNearlyEqual(m.lipColor, c) || headChanged)) { m.lipColor = c; chaCtrl.ChangeSettingLipColor(); anyChanged = true; }
            }

            if (anyChanged)
            {
                SyncFacePartsMakerUi(true, true, true, true, true, true);
            }
            return anyChanged;
        }

        private Dictionary<string, object> BuildFacePartsPayload(ChaControl chaCtrl)
        {
            ChaFileFace f = chaCtrl.fileFace;
            bool useCoordMakeup = chaCtrl.nowCoordinate != null && chaCtrl.nowCoordinate.enableMakeup && chaCtrl.nowCoordinate.makeup != null;
            ChaFileMakeup m = GetActiveMakeup(chaCtrl);

            var dict = new Dictionary<string, object>
            {
                { "ok", true },
                { "head_id", f.headId },
                { "head_name", ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.bo_head, f.headId) },
                { "eyebrow_id", f.eyebrowId },
                { "eyebrow_name", ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_eyebrow, f.eyebrowId) },
                { "eyebrow_color", JsonArgs.ColorToJson(f.eyebrowColor) },
                { "eyelashes_id", f.eyelineUpId },
                { "eyelashes_name", ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_eyeline_up, f.eyelineUpId) },
                { "eyelashes_down_id", f.eyelineDownId },
                { "eyelashes_down_name", ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_eyeline_down, f.eyelineDownId) },
                { "eyelashes_color", JsonArgs.ColorToJson(f.eyelineColor) },
                { "eye_left", f.pupil != null && f.pupil.Length > 0 ? BuildPupilDto(chaCtrl, f.pupil[0]) : null },
                { "eye_right", f.pupil != null && f.pupil.Length > 1 ? BuildPupilDto(chaCtrl, f.pupil[1]) : null },
                { "hl_up_id", f.hlUpId },
                { "hl_up_name", ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_eye_hi_up, f.hlUpId) },
                { "hl_up_color", JsonArgs.ColorToJson(f.hlUpColor) },
                { "hl_up_y", (float)Math.Round(f.hlUpY, 4) },
                { "hl_down_id", f.hlDownId },
                { "hl_down_name", ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_eye_hi_down, f.hlDownId) },
                { "hl_down_color", JsonArgs.ColorToJson(f.hlDownColor) },
                { "hl_down_y", (float)Math.Round(f.hlDownY, 4) },
                { "white_id", f.whiteId },
                { "white_base_color", JsonArgs.ColorToJson(f.whiteBaseColor) },
                { "white_sub_color", JsonArgs.ColorToJson(f.whiteSubColor) },
                { "makeup_source", useCoordMakeup ? "coordinate" : "base" },
                { "coordinate_makeup_enabled", useCoordMakeup },
                { "cheek_id", m != null ? m.cheekId : 0 },
                { "cheek_name", m != null ? ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_cheek, m.cheekId) : string.Empty },
                { "cheek_color", m != null ? JsonArgs.ColorToJson(m.cheekColor) : null },
                { "eyeshadow_id", m != null ? m.eyeshadowId : 0 },
                { "eyeshadow_name", m != null ? ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_eyeshadow, m.eyeshadowId) : string.Empty },
                { "eyeshadow_color", m != null ? JsonArgs.ColorToJson(m.eyeshadowColor) : null },
                { "lip_id", m != null ? m.lipId : 0 },
                { "lip_name", m != null ? ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_lip, m.lipId) : string.Empty },
                { "lip_color", m != null ? JsonArgs.ColorToJson(m.lipColor) : null },
                { "lipline_id", f.lipLineId },
                { "lipline_name", ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_lipline, f.lipLineId) },
                { "lipline_color", JsonArgs.ColorToJson(f.lipLineColor) },
                { "double_tooth", f.doubleTooth }
            };
            return dict;
        }

        private static Dictionary<string, object> BuildPupilDto(ChaControl chaCtrl, ChaFileFace.PupilInfo p)
        {
            if (p == null) return null;
            return new Dictionary<string, object>
            {
                { "id", p.id },
                { "name", ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_eye, p.id) },
                { "base_color", JsonArgs.ColorToJson(p.baseColor) },
                { "sub_color", JsonArgs.ColorToJson(p.subColor) },
                { "grad_mask_id", p.gradMaskId },
                { "grad_mask_name", ResolvePartName(chaCtrl, ChaListDefine.CategoryNo.mt_eye_gradation, p.gradMaskId) },
                { "grad_blend", (float)Math.Round(p.gradBlend, 4) },
                { "grad_offset_y", (float)Math.Round(p.gradOffsetY, 4) },
                { "grad_scale", (float)Math.Round(p.gradScale, 4) }
            };
        }

        private static Dictionary<string, object> ExportPupilSnapshot(ChaFileFace.PupilInfo p)
        {
            if (p == null) return null;
            return new Dictionary<string, object>
            {
                { "id", p.id },
                { "base_color", "#" + ColorUtility.ToHtmlStringRGBA(p.baseColor) },
                { "sub_color", "#" + ColorUtility.ToHtmlStringRGBA(p.subColor) },
                { "grad_mask_id", p.gradMaskId },
                { "grad_blend", (float)Math.Round(p.gradBlend, 5) },
                { "grad_offset_y", (float)Math.Round(p.gradOffsetY, 5) },
                { "grad_scale", (float)Math.Round(p.gradScale, 5) }
            };
        }

        private bool ApplyPupilPatch(
            ChaControl chaCtrl,
            ChaFileFace.PupilInfo target,
            Dictionary<string, object> patch,
            string prefix,
            out bool updateBaseTex,
            out bool updateMaskTex,
            out bool updateColorAndOffset)
        {
            updateBaseTex = false;
            updateMaskTex = false;
            updateColorAndOffset = false;
            if (target == null || patch == null) return false;

            int? id = ReadNullableInt(patch, "id", "pupil_id");
            if (id.HasValue)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_eye, id.Value, prefix + ".id");
                target.id = id.Value;
                updateBaseTex = true;
            }

            int? gradMaskId = ReadNullableInt(patch, "grad_mask_id", "gradMaskId");
            if (gradMaskId.HasValue)
            {
                ValidateCatalogId(chaCtrl, ChaListDefine.CategoryNo.mt_eye_gradation, gradMaskId.Value, prefix + ".grad_mask_id");
                target.gradMaskId = gradMaskId.Value;
                updateMaskTex = true;
            }

            Color col;
            if (TryReadColor(patch, "base_color", "baseColor", out col))
            {
                target.baseColor = col;
                updateColorAndOffset = true;
            }
            if (TryReadColor(patch, "sub_color", "subColor", out col))
            {
                target.subColor = col;
                updateColorAndOffset = true;
            }

            float? gradBlend = ReadNullableFloat(patch, "grad_blend", "gradBlend");
            if (gradBlend.HasValue)
            {
                target.gradBlend = Mathf.Clamp01(gradBlend.Value);
                updateColorAndOffset = true;
            }
            float? gradOffsetY = ReadNullableFloat(patch, "grad_offset_y", "gradOffsetY");
            if (gradOffsetY.HasValue)
            {
                target.gradOffsetY = Mathf.Clamp01(gradOffsetY.Value);
                updateColorAndOffset = true;
            }
            float? gradScale = ReadNullableFloat(patch, "grad_scale", "gradScale");
            if (gradScale.HasValue)
            {
                target.gradScale = Mathf.Clamp01(gradScale.Value);
                updateColorAndOffset = true;
            }

            return updateBaseTex || updateMaskTex || updateColorAndOffset;
        }

        private static bool RestorePupilIfChanged(
            ChaFileFace.PupilInfo target,
            Dictionary<string, object> saved,
            bool forceAll,
            out bool updateBaseTex,
            out bool updateMaskTex,
            out bool updateColorAndOffset)
        {
            updateBaseTex = forceAll;
            updateMaskTex = forceAll;
            updateColorAndOffset = forceAll;
            if (target == null || saved == null) return false;

            int? id = ReadNullableInt(saved, "id", "pupil_id");
            if (id.HasValue && target.id != id.Value) { target.id = id.Value; updateBaseTex = true; }

            int? gradMaskId = ReadNullableInt(saved, "grad_mask_id", "gradMaskId");
            if (gradMaskId.HasValue && target.gradMaskId != gradMaskId.Value) { target.gradMaskId = gradMaskId.Value; updateMaskTex = true; }

            Color c;
            if (TryReadColor(saved, "base_color", "baseColor", out c) && !ColorsNearlyEqual(target.baseColor, c)) { target.baseColor = c; updateColorAndOffset = true; }
            if (TryReadColor(saved, "sub_color", "subColor", out c) && !ColorsNearlyEqual(target.subColor, c)) { target.subColor = c; updateColorAndOffset = true; }

            float? fv;
            fv = ReadNullableFloat(saved, "grad_blend", "gradBlend");
            if (fv.HasValue && Math.Abs(target.gradBlend - fv.Value) > 1e-4f) { target.gradBlend = fv.Value; updateColorAndOffset = true; }
            fv = ReadNullableFloat(saved, "grad_offset_y", "gradOffsetY");
            if (fv.HasValue && Math.Abs(target.gradOffsetY - fv.Value) > 1e-4f) { target.gradOffsetY = fv.Value; updateColorAndOffset = true; }
            fv = ReadNullableFloat(saved, "grad_scale", "gradScale");
            if (fv.HasValue && Math.Abs(target.gradScale - fv.Value) > 1e-4f) { target.gradScale = fv.Value; updateColorAndOffset = true; }

            return updateBaseTex || updateMaskTex || updateColorAndOffset;
        }

        private void SyncFacePartsMakerUi(bool faceAll, bool eyebrow, bool eye01, bool eye02, bool mouth, bool makeup)
        {
            try
            {
                CustomBase cb = _context.GetCustomBase();
                if (cb == null) return;
                cb.updateCustomUI = true;
                if (faceAll) cb.updateCvsFaceAll = true;
                if (eyebrow) cb.updateCvsEyebrow = true;
                if (eye01) cb.updateCvsEye01 = true;
                if (eye02) cb.updateCvsEye02 = true;
                if (mouth) cb.updateCvsMouth = true;
                if (makeup)
                {
                    cb.updateCvsBaseMakeup = true;
                    CvsMakeup[] makeupPanels = UnityEngine.Object.FindObjectsOfType<CvsMakeup>();
                    if (makeupPanels != null)
                    {
                        for (int i = 0; i < makeupPanels.Length; i++)
                        {
                            if (makeupPanels[i] != null && makeupPanels[i].gameObject.activeInHierarchy)
                            {
                                try { makeupPanels[i].UpdateCustomUI(); } catch { }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        // =====================================================================
        // Helpers
        // =====================================================================

        private static ChaFileMakeup GetActiveMakeup(ChaControl chaCtrl)
        {
            if (chaCtrl == null) return null;
            if (chaCtrl.nowCoordinate != null && chaCtrl.nowCoordinate.enableMakeup && chaCtrl.nowCoordinate.makeup != null)
            {
                return chaCtrl.nowCoordinate.makeup;
            }
            return chaCtrl.fileFace != null ? chaCtrl.fileFace.baseMakeup : null;
        }

        private static string ResolvePartName(ChaControl chaCtrl, ChaListDefine.CategoryNo category, int id)
        {
            if (chaCtrl == null || chaCtrl.lstCtrl == null) return string.Empty;
            try
            {
                ListInfoBase info = chaCtrl.lstCtrl.GetListInfo(category, id);
                return info != null ? (info.Name ?? string.Empty) : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static void ValidateCatalogId(ChaControl chaCtrl, ChaListDefine.CategoryNo category, int id, string fieldName)
        {
            if (chaCtrl == null || chaCtrl.lstCtrl == null) return;
            Dictionary<int, ListInfoBase> dict = chaCtrl.lstCtrl.GetCategoryInfo(category);
            if (dict != null && dict.Count > 0 && !dict.ContainsKey(id))
            {
                throw new ArgumentException(
                    "Invalid " + fieldName + " (" + id + "): not found in category " + category +
                    ". Call list_part_catalog to inspect installed part IDs.");
            }
        }

        private static int ParseHairSlotIndex(string raw)
        {
            switch ((raw ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "0": case "back": case "b": case "hair_back": return 0;
                case "1": case "front": case "f": case "hair_front": return 1;
                case "2": case "side": case "s": case "hair_side": return 2;
                case "3": case "ext": case "option": case "ahoge": case "o": case "hair_ext": return 3;
                default: return -1;
            }
        }

        private static bool ApplyColorArrayPatch(Color[] target, object raw, string fieldName)
        {
            bool changed = false;
            var list = JsonArgs.AsList(raw);
            if (list != null)
            {
                int limit = Math.Min(target.Length, list.Count);
                for (int i = 0; i < limit; i++)
                {
                    if (list[i] == null) continue;
                    Color c;
                    if (!JsonArgs.TryParseColor(list[i], out c))
                    {
                        throw new ArgumentException("Invalid color at " + fieldName + "[" + i + "].");
                    }
                    target[i] = new Color(c.r, c.g, c.b, 1f);
                    changed = true;
                }
                return changed;
            }

            var obj = JsonArgs.AsObject(raw);
            if (obj != null)
            {
                foreach (var kv in obj)
                {
                    int idx;
                    if (!int.TryParse(kv.Key.Trim(), out idx) || idx < 0 || idx >= target.Length) continue;
                    Color c;
                    if (!JsonArgs.TryParseColor(kv.Value, out c))
                    {
                        throw new ArgumentException("Invalid color at " + fieldName + "[" + kv.Key + "].");
                    }
                    target[idx] = new Color(c.r, c.g, c.b, 1f);
                    changed = true;
                }
                return changed;
            }

            throw new ArgumentException("Invalid " + fieldName + ". Expected an array of colors or index map.");
        }

        private static bool ApplyColorArrayPatchIfDifferent(Color[] target, object raw)
        {
            bool changed = false;
            var list = JsonArgs.AsList(raw);
            if (list == null) return false;
            int limit = Math.Min(target.Length, list.Count);
            for (int i = 0; i < limit; i++)
            {
                Color c;
                if (list[i] != null && JsonArgs.TryParseColor(list[i], out c) && !ColorsNearlyEqual(target[i], c))
                {
                    target[i] = c;
                    changed = true;
                }
            }
            return changed;
        }

        private static bool ColorsNearlyEqual(Color a, Color b)
        {
            return Math.Abs(a.r - b.r) < 0.004f &&
                   Math.Abs(a.g - b.g) < 0.004f &&
                   Math.Abs(a.b - b.b) < 0.004f &&
                   Math.Abs(a.a - b.a) < 0.004f;
        }

        private static bool TryReadColor(Dictionary<string, object> args, string key1, string key2, out Color color)
        {
            color = Color.white;
            string key = JsonArgs.HasKey(args, key1) ? key1 : (JsonArgs.HasKey(args, key2) ? key2 : null);
            if (key == null) return false;
            if (!JsonArgs.TryParseColor(args[key], out color))
            {
                throw new ArgumentException("Invalid color value for '" + key + "'. Use #RRGGBB, #RRGGBBAA, [r,g,b,a], or {r,g,b,a}.");
            }
            return true;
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
