using System;
using System.Collections.Generic;
using ChaCustom;
using KoikatsuMCP.Core.Protocol;
using UnityEngine;

namespace KoikatsuMCP.Core.Services
{
    internal static class KkapiAccessoryBridge
    {
        public static ChaFileAccessory.PartsInfo GetPartsInfo(int slot)
        {
#pragma warning disable 0612
            return KKAPI.Maker.AccessoriesApi.GetPartsInfo(slot);
#pragma warning restore 0612
        }

        public static int GetMakerAccessoryCount()
        {
            return KKAPI.Maker.AccessoriesApi.GetMakerAccessoryCount();
        }
    }

    public sealed class AccessoryService
    {
        private const string HairAccGuid = "com.deathweasel.bepinex.hairaccessorycustomizer";
        private readonly CharacterContext _context;
        private readonly bool _hairAccAvailable;

        public AccessoryService(CharacterContext context)
        {
            _context = context;
            _hairAccAvailable = CharacterContext.DetectPlugin(
                HairAccGuid,
                "KK_Plugins.HairAccessoryCustomizer, KK_HairAccessoryCustomizer");
        }

        public bool IsHairAccessoryCustomizerAvailable { get { return _hairAccAvailable; } }

        public Dictionary<string, object> ListAccessories(bool includeEmpty)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            int count = GetSlotCount(chaCtrl);
            var items = new List<object>();

            for (int slot = 0; slot < count; slot++)
            {
                ChaFileAccessory.PartsInfo parts = GetPartsInfo(chaCtrl, slot);
                if (parts == null) continue;
                bool isEmpty = parts.type == (int)ChaListDefine.CategoryNo.ao_none || parts.type == 120;
                if (!includeEmpty && isEmpty) continue;

                items.Add(BuildSlotDto(chaCtrl, slot, parts));
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "totalSlots", count },
                { "returnedCount", items.Count },
                { "hairAccessoryCustomizerAvailable", _hairAccAvailable },
                { "accessories", items }
            };
        }

        public Dictionary<string, object> SetAccessoryId(int slot, string rawType, int id, string parentKey)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            ValidateSlot(chaCtrl, slot);
            int typeInt = ParseAccessoryCategory(rawType);

            string resolvedParent = parentKey;
            if (string.IsNullOrEmpty(resolvedParent) && typeInt != 120)
            {
                try { resolvedParent = chaCtrl.GetAccessoryDefaultParentStr(typeInt, id); }
                catch { resolvedParent = string.Empty; }
            }

            chaCtrl.ChangeAccessory(slot, typeInt, id, resolvedParent ?? string.Empty, true);
            if (typeInt != 120)
            {
                try { chaCtrl.SetAccessoryState(slot, true); } catch { }
            }
            SyncAccessoryUi(slot);

            ChaFileAccessory.PartsInfo updated = GetPartsInfo(chaCtrl, slot);
            var dto = updated != null ? BuildSlotDto(chaCtrl, slot, updated) : new Dictionary<string, object> { { "slot", slot } };
            dto["ok"] = true;
            return dto;
        }

        public Dictionary<string, object> SetAccessoryTransform(Dictionary<string, object> args)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            int slot = JsonArgs.GetInt(args, "slot", -1);
            ValidateSlot(chaCtrl, slot);

            int moveIndex = JsonArgs.GetInt(args, "move_index", JsonArgs.GetInt(args, "moveIndex", 0));
            if (moveIndex < 0 || moveIndex > 1)
            {
                throw new ArgumentException("move_index must be 0 or 1.");
            }
            bool relative = JsonArgs.GetBool(args, "relative", false);

            ChaFileAccessory.PartsInfo parts = GetPartsInfo(chaCtrl, slot);
            if (parts == null || parts.addMove == null)
            {
                throw new InvalidOperationException("PartsInfo unavailable for accessory slot " + slot);
            }

            Vector3 prevPos = parts.addMove[moveIndex, 0];
            Vector3 prevRot = parts.addMove[moveIndex, 1];
            Vector3 prevScl = parts.addMove[moveIndex, 2];

            Vector3 v;
            if (args.ContainsKey("pos") && JsonArgs.TryParseVector3(args["pos"], out v))
            {
                parts.addMove[moveIndex, 0] = relative ? (prevPos + v) : v;
            }
            if (args.ContainsKey("rot") && JsonArgs.TryParseVector3(args["rot"], out v))
            {
                parts.addMove[moveIndex, 1] = relative ? (prevRot + v) : v;
            }
            if (args.ContainsKey("scale") && JsonArgs.TryParseVector3(args["scale"], out v))
            {
                parts.addMove[moveIndex, 2] = relative ? Vector3.Scale(prevScl, v) : v;
            }

            chaCtrl.UpdateAccessoryMoveFromInfo(slot);
            SyncAccessoryUi(slot);

            Vector3 curPos = parts.addMove[moveIndex, 0];
            Vector3 curRot = parts.addMove[moveIndex, 1];
            Vector3 curScl = parts.addMove[moveIndex, 2];

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "slot", slot },
                { "moveIndex", moveIndex },
                { "previous", new Dictionary<string, object>
                    {
                        { "pos", Vec3ToList(prevPos) },
                        { "rot", Vec3ToList(prevRot) },
                        { "scale", Vec3ToList(prevScl) }
                    }
                },
                { "current", new Dictionary<string, object>
                    {
                        { "pos", Vec3ToList(curPos) },
                        { "rot", Vec3ToList(curRot) },
                        { "scale", Vec3ToList(curScl) }
                    }
                }
            };
        }

        public Dictionary<string, object> SetAccessoryColor(int slot, object colorsArg)
        {
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            ValidateSlot(chaCtrl, slot);

            ChaFileAccessory.PartsInfo parts = GetPartsInfo(chaCtrl, slot);
            if (parts == null || parts.color == null)
            {
                throw new InvalidOperationException("PartsInfo color array unavailable for slot " + slot);
            }

            bool modified = false;
            var list = JsonArgs.AsList(colorsArg);
            if (list != null)
            {
                int limit = Math.Min(parts.color.Length, list.Count);
                for (int i = 0; i < limit; i++)
                {
                    if (list[i] == null) continue;
                    Color c;
                    if (!JsonArgs.TryParseColor(list[i], out c))
                    {
                        throw new ArgumentException("Invalid color at index " + i);
                    }
                    parts.color[i] = c;
                    modified = true;
                }
            }
            else
            {
                var obj = JsonArgs.AsObject(colorsArg);
                if (obj != null)
                {
                    foreach (var kv in obj)
                    {
                        int idx;
                        if (!int.TryParse(kv.Key.Trim(), out idx) || idx < 0 || idx >= parts.color.Length) continue;
                        Color c;
                        if (!JsonArgs.TryParseColor(kv.Value, out c))
                        {
                            throw new ArgumentException("Invalid color for index " + kv.Key);
                        }
                        parts.color[idx] = c;
                        modified = true;
                    }
                }
            }

            if (modified)
            {
                chaCtrl.ChangeAccessoryColor(slot);
                SyncAccessoryUi(slot);
            }

            var outColors = new List<object>();
            for (int i = 0; i < parts.color.Length; i++)
            {
                outColors.Add(JsonArgs.ColorToJson(parts.color[i]));
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "slot", slot },
                { "modified", modified },
                { "colors", outColors }
            };
        }

        public Dictionary<string, object> SetHairAccessoryCustomizer(Dictionary<string, object> args)
        {
            if (!_hairAccAvailable)
            {
                throw new InvalidOperationException("KK_HairAccessoryCustomizer (" + HairAccGuid + ") is not loaded.");
            }

            ChaControl chaCtrl = _context.RequireActiveCharacter();
            int slot = JsonArgs.GetInt(args, "slot", -1);
            ValidateSlot(chaCtrl, slot);

            bool? matchHair = args.ContainsKey("match_hair_color") ? (bool?)JsonArgs.GetBool(args, "match_hair_color")
                : (args.ContainsKey("matchHairColor") ? (bool?)JsonArgs.GetBool(args, "matchHairColor") : null);
            bool? useGloss = args.ContainsKey("use_hair_gloss") ? (bool?)JsonArgs.GetBool(args, "use_hair_gloss")
                : (args.ContainsKey("useHairGloss") ? (bool?)JsonArgs.GetBool(args, "useHairGloss") : null);

            Color? outline = null;
            Color tmpC;
            object rawOutline = args.ContainsKey("outline_color") ? args["outline_color"] : (args.ContainsKey("outlineColor") ? args["outlineColor"] : null);
            if (rawOutline != null && JsonArgs.TryParseColor(rawOutline, out tmpC)) outline = tmpC;

            Color? accColor = null;
            object rawAcc = args.ContainsKey("accessory_color") ? args["accessory_color"] : (args.ContainsKey("accessoryColor") ? args["accessoryColor"] : null);
            if (rawAcc != null && JsonArgs.TryParseColor(rawAcc, out tmpC)) accColor = tmpC;

            float? hairLength = JsonArgs.GetNullableFloat(args, "hair_length") ?? JsonArgs.GetNullableFloat(args, "hairLength");

            return HairAccessoryAdapter.SetSlotOptions(chaCtrl, slot, matchHair, useGloss, outline, accColor, hairLength);
        }

        // Snapshot support
        public List<object> ExportAccessoriesSnapshot(ChaControl chaCtrl)
        {
            int count = GetSlotCount(chaCtrl);
            var list = new List<object>();
            for (int slot = 0; slot < count; slot++)
            {
                ChaFileAccessory.PartsInfo p = GetPartsInfo(chaCtrl, slot);
                if (p == null) continue;
                bool visible = chaCtrl.fileStatus != null && chaCtrl.fileStatus.showAccessory != null && slot < chaCtrl.fileStatus.showAccessory.Length
                    ? chaCtrl.fileStatus.showAccessory[slot]
                    : true;

                var colors = new List<object>();
                if (p.color != null)
                {
                    for (int i = 0; i < p.color.Length; i++)
                    {
                        colors.Add("#" + ColorUtility.ToHtmlStringRGBA(p.color[i]));
                    }
                }

                list.Add(new Dictionary<string, object>
                {
                    { "slot", slot },
                    { "type", p.type },
                    { "id", p.id },
                    { "parentKey", p.parentKey ?? string.Empty },
                    { "visible", visible },
                    { "pos0", Vec3ToList(p.addMove[0, 0]) },
                    { "rot0", Vec3ToList(p.addMove[0, 1]) },
                    { "scl0", Vec3ToList(p.addMove[0, 2]) },
                    { "pos1", Vec3ToList(p.addMove[1, 0]) },
                    { "rot1", Vec3ToList(p.addMove[1, 1]) },
                    { "scl1", Vec3ToList(p.addMove[1, 2]) },
                    { "colors", colors }
                });
            }
            return list;
        }

        public int RestoreAccessoriesSnapshot(ChaControl chaCtrl, List<object> snapshotList)
        {
            if (chaCtrl == null || snapshotList == null) return 0;
            int slotCount = GetSlotCount(chaCtrl);
            int restored = 0;

            foreach (object raw in snapshotList)
            {
                var d = JsonArgs.AsObject(raw);
                if (d == null) continue;
                int slot = JsonArgs.GetInt(d, "slot", -1);
                if (slot < 0 || slot >= slotCount) continue;

                ChaFileAccessory.PartsInfo cur = GetPartsInfo(chaCtrl, slot);
                if (cur == null) continue;

                int type = JsonArgs.GetInt(d, "type", 120);
                int id = JsonArgs.GetInt(d, "id", 0);
                string parentKey = JsonArgs.GetString(d, "parentKey", string.Empty);

                bool changed = false;
                if (cur.type != type || cur.id != id || !string.Equals(cur.parentKey ?? string.Empty, parentKey, StringComparison.Ordinal))
                {
                    chaCtrl.ChangeAccessory(slot, type, id, parentKey, true);
                    cur = GetPartsInfo(chaCtrl, slot);
                    changed = true;
                }

                if (cur != null && cur.addMove != null)
                {
                    Vector3 v;
                    if (d.ContainsKey("pos0") && JsonArgs.TryParseVector3(d["pos0"], out v) && cur.addMove[0, 0] != v) { cur.addMove[0, 0] = v; changed = true; }
                    if (d.ContainsKey("rot0") && JsonArgs.TryParseVector3(d["rot0"], out v) && cur.addMove[0, 1] != v) { cur.addMove[0, 1] = v; changed = true; }
                    if (d.ContainsKey("scl0") && JsonArgs.TryParseVector3(d["scl0"], out v) && cur.addMove[0, 2] != v) { cur.addMove[0, 2] = v; changed = true; }
                    if (d.ContainsKey("pos1") && JsonArgs.TryParseVector3(d["pos1"], out v) && cur.addMove[1, 0] != v) { cur.addMove[1, 0] = v; changed = true; }
                    if (d.ContainsKey("rot1") && JsonArgs.TryParseVector3(d["rot1"], out v) && cur.addMove[1, 1] != v) { cur.addMove[1, 1] = v; changed = true; }
                    if (d.ContainsKey("scl1") && JsonArgs.TryParseVector3(d["scl1"], out v) && cur.addMove[1, 2] != v) { cur.addMove[1, 2] = v; changed = true; }

                    var colors = JsonArgs.AsList(d.ContainsKey("colors") ? d["colors"] : null);
                    if (colors != null && cur.color != null)
                    {
                        bool colorChanged = false;
                        for (int i = 0; i < Math.Min(colors.Count, cur.color.Length); i++)
                        {
                            Color c;
                            if (JsonArgs.TryParseColor(colors[i], out c) && cur.color[i] != c)
                            {
                                cur.color[i] = c;
                                colorChanged = true;
                                changed = true;
                            }
                        }
                        if (colorChanged) chaCtrl.ChangeAccessoryColor(slot);
                    }

                    if (changed)
                    {
                        chaCtrl.UpdateAccessoryMoveFromInfo(slot);
                        SyncAccessoryUi(slot);
                        restored++;
                    }
                }
            }
            return restored;
        }

        private Dictionary<string, object> BuildSlotDto(ChaControl chaCtrl, int slot, ChaFileAccessory.PartsInfo parts)
        {
            string typeName = ((ChaListDefine.CategoryNo)parts.type).ToString();
            string itemName = string.Empty;
            if (parts.type != 120 && chaCtrl.lstCtrl != null)
            {
                try
                {
                    ListInfoBase info = chaCtrl.lstCtrl.GetListInfo((ChaListDefine.CategoryNo)parts.type, parts.id);
                    if (info != null) itemName = info.Name ?? string.Empty;
                }
                catch { }
            }

            bool visible = chaCtrl.fileStatus != null && chaCtrl.fileStatus.showAccessory != null && slot < chaCtrl.fileStatus.showAccessory.Length
                ? chaCtrl.fileStatus.showAccessory[slot]
                : true;

            var colors = new List<object>();
            if (parts.color != null)
            {
                for (int i = 0; i < parts.color.Length; i++)
                {
                    colors.Add(JsonArgs.ColorToJson(parts.color[i]));
                }
            }

            var addMoveList = new List<object>();
            if (parts.addMove != null)
            {
                for (int m = 0; m < 2; m++)
                {
                    addMoveList.Add(new Dictionary<string, object>
                    {
                        { "moveIndex", m },
                        { "pos", Vec3ToList(parts.addMove[m, 0]) },
                        { "rot", Vec3ToList(parts.addMove[m, 1]) },
                        { "scale", Vec3ToList(parts.addMove[m, 2]) }
                    });
                }
            }

            var dto = new Dictionary<string, object>
            {
                { "slot", slot },
                { "type", parts.type },
                { "typeName", typeName },
                { "id", parts.id },
                { "name", itemName },
                { "visible", visible },
                { "parentKey", parts.parentKey ?? string.Empty },
                { "addMove", addMoveList },
                { "colors", colors }
            };

            if (_hairAccAvailable && parts.type != 120)
            {
                try
                {
                    Dictionary<string, object> hairInfo = HairAccessoryAdapter.GetSlotInfo(chaCtrl, slot);
                    if (hairInfo != null) dto["hairCustomizer"] = hairInfo;
                }
                catch { }
            }

            return dto;
        }

        private int GetSlotCount(ChaControl chaCtrl)
        {
            if (_context.IsKkapiAvailable && _context.IsInsideMaker())
            {
                try
                {
                    int n = KkapiAccessoryBridge.GetMakerAccessoryCount();
                    if (n > 0) return n;
                }
                catch { }
            }
            if (chaCtrl.nowCoordinate != null && chaCtrl.nowCoordinate.accessory != null && chaCtrl.nowCoordinate.accessory.parts != null)
            {
                return chaCtrl.nowCoordinate.accessory.parts.Length;
            }
            return 20;
        }

        private ChaFileAccessory.PartsInfo GetPartsInfo(ChaControl chaCtrl, int slot)
        {
            if (_context.IsKkapiAvailable && _context.IsInsideMaker())
            {
                try
                {
                    ChaFileAccessory.PartsInfo p = KkapiAccessoryBridge.GetPartsInfo(slot);
                    if (p != null) return p;
                }
                catch { }
            }
            if (chaCtrl.nowCoordinate != null && chaCtrl.nowCoordinate.accessory != null &&
                chaCtrl.nowCoordinate.accessory.parts != null &&
                slot >= 0 && slot < chaCtrl.nowCoordinate.accessory.parts.Length)
            {
                return chaCtrl.nowCoordinate.accessory.parts[slot];
            }
            return null;
        }

        private void ValidateSlot(ChaControl chaCtrl, int slot)
        {
            int count = GetSlotCount(chaCtrl);
            if (slot < 0 || slot >= count)
            {
                throw new ArgumentException("Accessory slot " + slot + " is out of range (0.." + (count - 1) + ").");
            }
        }

        private void SyncAccessoryUi(int slot)
        {
            try
            {
                CustomBase cb = _context.GetCustomBase();
                if (cb == null) return;
                cb.updateCustomUI = true;
                cb.SetUpdateCvsAccessory(slot, true);
            }
            catch { }
        }

        private static int ParseAccessoryCategory(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return 120;
            string s = raw.Trim().ToLowerInvariant();
            int parsed;
            if (int.TryParse(s, out parsed))
            {
                if (parsed >= 120 && parsed <= 130) return parsed;
                throw new ArgumentException("Accessory category int must be 120..130, got: " + parsed);
            }
            switch (s)
            {
                case "none": case "ao_none": return 120;
                case "hair": case "ao_hair": return 121;
                case "head": case "ao_head": return 122;
                case "face": case "ao_face": return 123;
                case "neck": case "ao_neck": return 124;
                case "body": case "ao_body": return 125;
                case "waist": case "ao_waist": return 126;
                case "leg": case "ao_leg": return 127;
                case "arm": case "ao_arm": return 128;
                case "hand": case "ao_hand": return 129;
                case "kokan": case "crotch": case "ao_kokan": return 130;
                default:
                    throw new ArgumentException("Unknown accessory category '" + raw + "'. Use 120..130 or ao_none|ao_hair|ao_head|ao_face|ao_neck|ao_body|ao_waist|ao_leg|ao_arm|ao_hand|ao_kokan.");
            }
        }

        private static List<object> Vec3ToList(Vector3 v)
        {
            return new List<object> { (float)Math.Round(v.x, 4), (float)Math.Round(v.y, 4), (float)Math.Round(v.z, 4) };
        }
    }
}
