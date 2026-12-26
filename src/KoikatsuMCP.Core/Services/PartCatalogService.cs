using System;
using System.Collections.Generic;
using System.Reflection;

namespace KoikatsuMCP.Core.Services
{
    /// <summary>
    /// Reflection-based soft lookup for Sideloader UniversalAutoResolver so KoikatsuMCP.Core
    /// keeps zero hard compile/load dependency on Sideloader.dll.
    /// </summary>
    internal static class SideloaderLookup
    {
        private const string SideloaderGuid = "com.bepis.bepinex.sideloader";
        private static bool _initialized;
        private static bool _available;
        private static MethodInfo _tryGetResInfoMethod;
        private static PropertyInfo _guidProp;

        private static void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;

            try
            {
                if (!CharacterContext.DetectPlugin(SideloaderGuid, "Sideloader.AutoResolver.UniversalAutoResolver, Sideloader"))
                {
                    return;
                }

                Type uarType = Type.GetType("Sideloader.AutoResolver.UniversalAutoResolver, Sideloader", false);
                if (uarType == null)
                {
                    foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        try
                        {
                            uarType = asm.GetType("Sideloader.AutoResolver.UniversalAutoResolver", false);
                            if (uarType != null) break;
                        }
                        catch { }
                    }
                }
                if (uarType == null) return;

                _tryGetResInfoMethod = uarType.GetMethod(
                    "TryGetResolutionInfo",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(ChaListDefine.CategoryNo), typeof(int) },
                    null);

                if (_tryGetResInfoMethod != null)
                {
                    Type resType = _tryGetResInfoMethod.ReturnType;
                    _guidProp = resType != null ? resType.GetProperty("GUID", BindingFlags.Public | BindingFlags.Instance) : null;
                    _available = _guidProp != null;
                }
            }
            catch
            {
                _available = false;
            }
        }

        public static bool IsAvailable
        {
            get
            {
                EnsureInitialized();
                return _available;
            }
        }

        public static bool TryGetModGuid(ChaListDefine.CategoryNo category, int localSlot, out string guid)
        {
            guid = null;
            EnsureInitialized();
            if (!_available || _tryGetResInfoMethod == null || _guidProp == null) return false;
            try
            {
                object info = _tryGetResInfoMethod.Invoke(null, new object[] { category, localSlot });
                if (info == null) return false;
                object rawGuid = _guidProp.GetValue(info, null);
                guid = rawGuid != null ? rawGuid.ToString() : string.Empty;
                return !string.IsNullOrEmpty(guid);
            }
            catch
            {
                return false;
            }
        }
    }

    public sealed class PartCatalogService
    {
        private static readonly Dictionary<string, ChaListDefine.CategoryNo> CategoryAliases =
            new Dictionary<string, ChaListDefine.CategoryNo>(StringComparer.OrdinalIgnoreCase)
            {
                // Primary documented aliases
                { "hair_back", ChaListDefine.CategoryNo.bo_hair_b },
                { "hair_front", ChaListDefine.CategoryNo.bo_hair_f },
                { "hair_side", ChaListDefine.CategoryNo.bo_hair_s },
                { "hair_ext", ChaListDefine.CategoryNo.bo_hair_o },
                { "head", ChaListDefine.CategoryNo.bo_head },
                { "eyebrow", ChaListDefine.CategoryNo.mt_eyebrow },
                { "eyelashes", ChaListDefine.CategoryNo.mt_eyeline_up },
                { "eye", ChaListDefine.CategoryNo.mt_eye },
                { "eye_hl_up", ChaListDefine.CategoryNo.mt_eye_hi_up },
                { "eye_hl_down", ChaListDefine.CategoryNo.mt_eye_hi_down },
                { "cheek", ChaListDefine.CategoryNo.mt_cheek },
                { "eyeshadow", ChaListDefine.CategoryNo.mt_eyeshadow },
                { "lip", ChaListDefine.CategoryNo.mt_lip },

                // Companion & raw enum aliases
                { "hair_option", ChaListDefine.CategoryNo.bo_hair_o },
                { "hair_gloss", ChaListDefine.CategoryNo.mt_hairgloss },
                { "eyeline_up", ChaListDefine.CategoryNo.mt_eyeline_up },
                { "eyeline_down", ChaListDefine.CategoryNo.mt_eyeline_down },
                { "eyelashes_down", ChaListDefine.CategoryNo.mt_eyeline_down },
                { "eye_grad", ChaListDefine.CategoryNo.mt_eye_gradation },
                { "eye_gradation", ChaListDefine.CategoryNo.mt_eye_gradation },
                { "eye_white", ChaListDefine.CategoryNo.mt_eye_white },
                { "lipline", ChaListDefine.CategoryNo.mt_lipline },
                { "nose", ChaListDefine.CategoryNo.mt_nose },
                { "mole", ChaListDefine.CategoryNo.mt_mole },
                { "face_detail", ChaListDefine.CategoryNo.mt_face_detail }
            };

        private readonly CharacterContext _context;

        public PartCatalogService(CharacterContext context)
        {
            _context = context;
        }

        public Dictionary<string, object> ListPartCatalog(string category, string search, int offset, int limit)
        {
            if (string.IsNullOrEmpty(category) || string.IsNullOrEmpty(category.Trim()))
            {
                throw new ArgumentException("Parameter 'category' is required.");
            }

            ChaListDefine.CategoryNo catNo;
            string normalizedCategory;
            if (!TryResolveCategory(category, out catNo, out normalizedCategory))
            {
                throw new ArgumentException(
                    "Unknown part catalog category '" + category + "'. Supported aliases: " +
                    "hair_back, hair_front, hair_side, hair_ext, hair_gloss, head, eyebrow, eyelashes, eyelashes_down, " +
                    "eye, eye_grad, eye_hl_up, eye_hl_down, eye_white, cheek, eyeshadow, lip, lipline, or any ChaListDefine.CategoryNo name.");
            }

            ChaControl chaCtrl = _context.RequireActiveCharacter();
            ChaListControl lstCtrl = chaCtrl.lstCtrl;
            if (lstCtrl == null)
            {
                throw new InvalidOperationException("Active character ChaListControl is unavailable.");
            }

            int clampedOffset = offset < 0 ? 0 : offset;
            int clampedLimit = limit <= 0 ? 50 : (limit > 200 ? 200 : limit);
            string needle = search != null ? search.Trim() : string.Empty;
            bool hasSearch = needle.Length > 0;

            Dictionary<int, ListInfoBase> dict = lstCtrl.GetCategoryInfo(catNo);
            int categoryTotal = dict != null ? dict.Count : 0;

            var sortedIds = new List<int>(categoryTotal);
            if (dict != null)
            {
                foreach (int id in dict.Keys) sortedIds.Add(id);
                sortedIds.Sort();
            }

            var matched = new List<Dictionary<string, object>>();
            for (int i = 0; i < sortedIds.Count; i++)
            {
                int id = sortedIds[i];
                ListInfoBase info = dict[id];
                if (info == null) continue;

                string name = info.Name ?? string.Empty;
                string manifest;
                bool isMod;
                ResolveManifestInfo(catNo, id, info, out manifest, out isMod);

                if (hasSearch &&
                    name.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0 &&
                    manifest.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0 &&
                    id.ToString().IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                matched.Add(new Dictionary<string, object>
                {
                    { "id", id },
                    { "name", name },
                    { "manifest", manifest },
                    { "is_mod", isMod }
                });
            }

            int totalCount = matched.Count;
            var page = new List<object>();
            for (int i = clampedOffset; i < totalCount && page.Count < clampedLimit; i++)
            {
                page.Add(matched[i]);
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "category", normalizedCategory },
                { "category_no", (int)catNo },
                { "category_enum", catNo.ToString() },
                { "search", needle },
                { "offset", clampedOffset },
                { "limit", clampedLimit },
                { "total_count", totalCount },
                { "category_total_count", categoryTotal },
                { "returned_count", page.Count },
                { "has_more", (clampedOffset + page.Count) < totalCount },
                { "sideloader_available", SideloaderLookup.IsAvailable },
                { "items", page }
            };
        }

        public static bool TryResolveCategory(string raw, out ChaListDefine.CategoryNo catNo, out string normalizedAlias)
        {
            catNo = ChaListDefine.CategoryNo.bo_head;
            normalizedAlias = string.Empty;
            if (string.IsNullOrEmpty(raw)) return false;

            string key = raw.Trim().ToLowerInvariant();
            if (CategoryAliases.TryGetValue(key, out catNo))
            {
                normalizedAlias = key;
                return true;
            }

            int numericId;
            if (int.TryParse(key, out numericId) && Enum.IsDefined(typeof(ChaListDefine.CategoryNo), numericId))
            {
                catNo = (ChaListDefine.CategoryNo)numericId;
                normalizedAlias = catNo.ToString();
                return true;
            }

            foreach (ChaListDefine.CategoryNo val in Enum.GetValues(typeof(ChaListDefine.CategoryNo)))
            {
                if (string.Equals(val.ToString(), key, StringComparison.OrdinalIgnoreCase))
                {
                    catNo = val;
                    normalizedAlias = val.ToString();
                    return true;
                }
            }

            return false;
        }

        private static void ResolveManifestInfo(
            ChaListDefine.CategoryNo catNo,
            int id,
            ListInfoBase info,
            out string manifest,
            out bool isMod)
        {
            string guid;
            if (SideloaderLookup.TryGetModGuid(catNo, id, out guid))
            {
                manifest = guid;
                isMod = true;
                return;
            }

            string rawManifest = string.Empty;
            try { rawManifest = info.GetInfo(ChaListDefine.KeyType.MainManifest) ?? string.Empty; } catch { }
            if (string.IsNullOrEmpty(rawManifest) || rawManifest == "0")
            {
                try
                {
                    string matManifest = info.GetInfo(ChaListDefine.KeyType.MatManifest) ?? string.Empty;
                    if (!string.IsNullOrEmpty(matManifest) && matManifest != "0") rawManifest = matManifest;
                }
                catch { }
            }

            if (rawManifest == "0") rawManifest = string.Empty;
            manifest = rawManifest;
            isMod = !string.IsNullOrEmpty(rawManifest) &&
                    !string.Equals(rawManifest, "abdata", StringComparison.OrdinalIgnoreCase);
        }
    }
}
