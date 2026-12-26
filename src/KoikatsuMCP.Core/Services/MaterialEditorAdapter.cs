using System;
using System.Collections.Generic;
using System.IO;
using KK_Plugins.MaterialEditor;
using MaterialEditorAPI;
using KoikatsuMCP.Core.Protocol;
using UnityEngine;

namespace KoikatsuMCP.Core.Services
{
    /// <summary>
    /// Isolated strongly-typed adapter for KK_MaterialEditor v5.0+.
    /// Only referenced when MaterialEditorService.IsAvailable is true.
    /// </summary>
    internal static class MaterialEditorAdapter
    {
        private sealed class ResolvedTarget
        {
            public MaterialEditorCharaController Controller;
            public MaterialEditorCharaController.ObjectType ObjectType;
            public int Slot;
            public GameObject TargetObject;
            public Renderer Renderer;
            public Material Material;
        }

        private sealed class FallbackPropertyDef
        {
            public readonly string Name;
            public readonly MaterialAPI.ShaderPropertyType Type;

            public FallbackPropertyDef(string name, MaterialAPI.ShaderPropertyType type)
            {
                Name = name;
                Type = type;
            }
        }

        private static readonly FallbackPropertyDef[] FallbackProperties = new[]
        {
            new FallbackPropertyDef("Color", MaterialAPI.ShaderPropertyType.Color),
            new FallbackPropertyDef("Color2", MaterialAPI.ShaderPropertyType.Color),
            new FallbackPropertyDef("Color3", MaterialAPI.ShaderPropertyType.Color),
            new FallbackPropertyDef("Color4", MaterialAPI.ShaderPropertyType.Color),
            new FallbackPropertyDef("ShadowColor", MaterialAPI.ShaderPropertyType.Color),
            new FallbackPropertyDef("SpecularColor", MaterialAPI.ShaderPropertyType.Color),
            new FallbackPropertyDef("LineColor", MaterialAPI.ShaderPropertyType.Color),
            new FallbackPropertyDef("OutlineColor", MaterialAPI.ShaderPropertyType.Color),
            new FallbackPropertyDef("RimColor", MaterialAPI.ShaderPropertyType.Color),
            new FallbackPropertyDef("EmissionColor", MaterialAPI.ShaderPropertyType.Color),
            new FallbackPropertyDef("MainTex", MaterialAPI.ShaderPropertyType.Texture),
            new FallbackPropertyDef("ColorMask", MaterialAPI.ShaderPropertyType.Texture),
            new FallbackPropertyDef("DetailMask", MaterialAPI.ShaderPropertyType.Texture),
            new FallbackPropertyDef("BumpMap", MaterialAPI.ShaderPropertyType.Texture),
            new FallbackPropertyDef("NormalMap", MaterialAPI.ShaderPropertyType.Texture),
            new FallbackPropertyDef("NormalMapDetail", MaterialAPI.ShaderPropertyType.Texture),
            new FallbackPropertyDef("HairGloss", MaterialAPI.ShaderPropertyType.Texture),
            new FallbackPropertyDef("GlossMask", MaterialAPI.ShaderPropertyType.Texture),
            new FallbackPropertyDef("AlphaMask", MaterialAPI.ShaderPropertyType.Texture),
            new FallbackPropertyDef("LineMask", MaterialAPI.ShaderPropertyType.Texture),
            new FallbackPropertyDef("anotherRamp", MaterialAPI.ShaderPropertyType.Texture),
            new FallbackPropertyDef("RimPower", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("RimV", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("ShadowExtend", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("ShadowExtendAnother", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("SpeclarHeight", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("SpecularPower", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("SpecularPowerNail", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("DetailRLine", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("DetailBLine", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("LineWidthS", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("OutlineWidth", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("AlphaEx", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("Cutoff", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("NipSpecular", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("Liquidface", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("Smoothness", MaterialAPI.ShaderPropertyType.Float),
            new FallbackPropertyDef("Metallic", MaterialAPI.ShaderPropertyType.Float)
        };

        private static MaterialEditorCharaController GetController(ChaControl chaCtrl)
        {
            MaterialEditorCharaController ctrl = MaterialEditorPlugin.GetCharaController(chaCtrl);
            if (ctrl == null)
            {
                throw new InvalidOperationException("MaterialEditorCharaController not found on active character.");
            }
            return ctrl;
        }

        private static List<ResolvedTarget> EnumerateAllTargets(CharacterContext context, ChaControl chaCtrl, MaterialEditorCharaController ctrl)
        {
            var results = new List<ResolvedTarget>();
            var claimedRenderers = new HashSet<int>();

            // 1. Hair (slots 0..objHair.Length-1)
            if (chaCtrl.objHair != null)
            {
                for (int i = 0; i < chaCtrl.objHair.Length; i++)
                {
                    CollectFromGameObject(results, claimedRenderers, ctrl,
                        MaterialEditorCharaController.ObjectType.Hair, i, chaCtrl.objHair[i]);
                }
            }

            // 2. Clothing (slots 0..objClothes.Length-1)
            if (chaCtrl.objClothes != null)
            {
                for (int i = 0; i < chaCtrl.objClothes.Length; i++)
                {
                    CollectFromGameObject(results, claimedRenderers, ctrl,
                        MaterialEditorCharaController.ObjectType.Clothing, i, chaCtrl.objClothes[i]);
                }
            }

            // 3. Accessories (via KKAPI AccessoriesApi to support MoreAccessories >20 slots)
            GameObject[] accObjs = context.GetAccessoryObjects(chaCtrl);
            if (accObjs != null)
            {
                for (int i = 0; i < accObjs.Length; i++)
                {
                    CollectFromGameObject(results, claimedRenderers, ctrl,
                        MaterialEditorCharaController.ObjectType.Accessory, i, accObjs[i]);
                }
            }

            // 4. Character (body, head, eyes, face, etc. — anything on chaCtrl.gameObject not already owned above)
            CollectFromGameObject(results, claimedRenderers, ctrl,
                MaterialEditorCharaController.ObjectType.Character, 0, chaCtrl.gameObject);

            return results;
        }

        private static void CollectFromGameObject(
            List<ResolvedTarget> output,
            HashSet<int> claimedRenderers,
            MaterialEditorCharaController ctrl,
            MaterialEditorCharaController.ObjectType objType,
            int slot,
            GameObject go)
        {
            if (go == null) return;
            IEnumerable<Renderer> renderers = MaterialAPI.GetRendererList(go);
            if (renderers == null) return;

            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                int id = r.GetInstanceID();
                if (!claimedRenderers.Add(id)) continue;

                IEnumerable<Material> mats = MaterialAPI.GetMaterials(go, r);
                if (mats == null) continue;

                foreach (Material m in mats)
                {
                    if (m == null) continue;
                    output.Add(new ResolvedTarget
                    {
                        Controller = ctrl,
                        ObjectType = objType,
                        Slot = slot,
                        TargetObject = go,
                        Renderer = r,
                        Material = m
                    });
                }
            }
        }

        public static Dictionary<string, object> ListMaterials(
            CharacterContext context,
            ChaControl chaCtrl,
            string objectTypeFilter,
            int? slotFilter,
            string rendererFilter,
            string materialFilter,
            string shaderFilter)
        {
            MaterialEditorCharaController ctrl = GetController(chaCtrl);
            MaterialEditorCharaController.ObjectType? parsedType = ParseObjectTypeOrNull(objectTypeFilter);
            List<ResolvedTarget> all = EnumerateAllTargets(context, chaCtrl, ctrl);

            var items = new List<object>();
            var rendererSet = new HashSet<int>();

            foreach (ResolvedTarget t in all)
            {
                if (parsedType.HasValue && t.ObjectType != parsedType.Value) continue;
                if (slotFilter.HasValue && t.Slot != slotFilter.Value) continue;

                string rName = t.Renderer.name ?? string.Empty;
                string mName = CleanMaterialName(t.Material.name);
                string sName = t.Material.shader != null ? CleanShaderName(t.Material.shader.name) : string.Empty;

                if (!string.IsNullOrEmpty(rendererFilter) &&
                    rName.IndexOf(rendererFilter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                if (!string.IsNullOrEmpty(materialFilter) &&
                    mName.IndexOf(materialFilter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                if (!string.IsNullOrEmpty(shaderFilter) &&
                    sName.IndexOf(shaderFilter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                rendererSet.Add(t.Renderer.GetInstanceID());
                items.Add(new Dictionary<string, object>
                {
                    { "objectType", t.ObjectType.ToString() },
                    { "slot", t.Slot },
                    { "rendererName", rName },
                    { "rendererEnabled", t.Renderer.enabled },
                    { "materialName", mName },
                    { "rawMaterialName", t.Material.name ?? string.Empty },
                    { "shaderName", sName },
                    { "renderQueue", t.Material.renderQueue }
                });
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "characterName", chaCtrl.fileParam != null ? (chaCtrl.fileParam.fullname ?? string.Empty).Trim() : string.Empty },
                { "coordinateIndex", ctrl.CurrentCoordinateIndex },
                { "rendererCount", rendererSet.Count },
                { "materialCount", items.Count },
                { "materials", items }
            };
        }

        public static Dictionary<string, object> ListShaders(string filter)
        {
            var items = new List<object>();
            if (MaterialEditorPluginBase.LoadedShaders != null)
            {
                foreach (var kv in MaterialEditorPluginBase.LoadedShaders)
                {
                    string name = kv.Key ?? string.Empty;
                    if (!string.IsNullOrEmpty(filter) &&
                        name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }
                    items.Add(new Dictionary<string, object>
                    {
                        { "name", name },
                        { "loaded", kv.Value != null && kv.Value.Shader != null },
                        { "renderQueue", kv.Value != null && kv.Value.RenderQueue.HasValue ? (object)kv.Value.RenderQueue.Value : null }
                    });
                }
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "count", items.Count },
                { "shaders", items }
            };
        }

        public static Dictionary<string, object> GetMaterialProperties(
            CharacterContext context,
            ChaControl chaCtrl,
            string objectTypeStr,
            int? slot,
            string materialName,
            string rendererName,
            bool includeHidden)
        {
            ResolvedTarget target = ResolveSingleTarget(context, chaCtrl, objectTypeStr, slot, materialName, rendererName);
            Material mat = target.Material;
            MaterialEditorCharaController ctrl = target.Controller;
            string shaderName = mat.shader != null ? CleanShaderName(mat.shader.name) : string.Empty;

            // Gather candidate properties from KK_MaterialEditor's XMLShaderProperties + default + fallback list
            var candidateProps = new Dictionary<string, MaterialAPI.ShaderPropertyType>(StringComparer.Ordinal);
            var propMeta = new Dictionary<string, MaterialEditorPluginBase.ShaderPropertyData>(StringComparer.Ordinal);

            if (MaterialEditorPluginBase.XMLShaderProperties != null)
            {
                Dictionary<string, MaterialEditorPluginBase.ShaderPropertyData> shaderMap;
                if (!string.IsNullOrEmpty(shaderName) && MaterialEditorPluginBase.XMLShaderProperties.TryGetValue(shaderName, out shaderMap) && shaderMap != null)
                {
                    foreach (var kv in shaderMap)
                    {
                        if (!includeHidden && kv.Value != null && kv.Value.Hidden) continue;
                        string cleanKey = NormalizePropertyName(kv.Key);
                        candidateProps[cleanKey] = kv.Value != null ? kv.Value.Type : MaterialAPI.ShaderPropertyType.Float;
                        propMeta[cleanKey] = kv.Value;
                    }
                }

                Dictionary<string, MaterialEditorPluginBase.ShaderPropertyData> defaultMap;
                if (MaterialEditorPluginBase.XMLShaderProperties.TryGetValue("default", out defaultMap) && defaultMap != null)
                {
                    foreach (var kv in defaultMap)
                    {
                        if (!includeHidden && kv.Value != null && kv.Value.Hidden) continue;
                        string cleanKey = NormalizePropertyName(kv.Key);
                        if (!candidateProps.ContainsKey(cleanKey))
                        {
                            candidateProps[cleanKey] = kv.Value != null ? kv.Value.Type : MaterialAPI.ShaderPropertyType.Float;
                            propMeta[cleanKey] = kv.Value;
                        }
                    }
                }
            }

            foreach (FallbackPropertyDef fb in FallbackProperties)
            {
                if (!candidateProps.ContainsKey(fb.Name))
                {
                    candidateProps[fb.Name] = fb.Type;
                }
            }

            var colors = new List<object>();
            var floats = new List<object>();
            var vectors = new List<object>();
            var textures = new List<object>();
            var keywords = new List<object>();

            foreach (var kv in candidateProps)
            {
                string propName = kv.Key;
                MaterialAPI.ShaderPropertyType propType = kv.Value;
                string shaderProp = "_" + propName;

                if (propType == MaterialAPI.ShaderPropertyType.Keyword)
                {
                    bool enabled = mat.IsKeywordEnabled(propName) || mat.IsKeywordEnabled(shaderProp);
                    bool? meVal = SafeGet(() => ctrl.GetMaterialKeywordPropertyValue(target.Slot, target.ObjectType, mat, propName, target.TargetObject));
                    keywords.Add(new Dictionary<string, object>
                    {
                        { "name", propName },
                        { "value", enabled },
                        { "modifiedByME", meVal.HasValue }
                    });
                    continue;
                }

                if (!mat.HasProperty(shaderProp)) continue;

                MaterialEditorPluginBase.ShaderPropertyData meta;
                propMeta.TryGetValue(propName, out meta);

                if (propType == MaterialAPI.ShaderPropertyType.Color)
                {
                    Color live = mat.GetColor(shaderProp);
                    Color? meVal = SafeGet(() => ctrl.GetMaterialColorPropertyValue(target.Slot, target.ObjectType, mat, propName, target.TargetObject));
                    Color? origVal = SafeGet(() => ctrl.GetMaterialColorPropertyValueOriginal(target.Slot, target.ObjectType, mat, propName, target.TargetObject));
                    var entry = new Dictionary<string, object>
                    {
                        { "name", propName },
                        { "shaderProperty", shaderProp },
                        { "value", JsonArgs.ColorToJson(live) },
                        { "modifiedByME", meVal.HasValue }
                    };
                    if (origVal.HasValue) entry["original"] = JsonArgs.ColorToJson(origVal.Value);
                    colors.Add(entry);
                }
                else if (propType == MaterialAPI.ShaderPropertyType.Float)
                {
                    float live = mat.GetFloat(shaderProp);
                    float? meVal = SafeGet(() => ctrl.GetMaterialFloatPropertyValue(target.Slot, target.ObjectType, mat, propName, target.TargetObject));
                    float? origVal = SafeGet(() => ctrl.GetMaterialFloatPropertyValueOriginal(target.Slot, target.ObjectType, mat, propName, target.TargetObject));
                    var entry = new Dictionary<string, object>
                    {
                        { "name", propName },
                        { "shaderProperty", shaderProp },
                        { "value", live },
                        { "modifiedByME", meVal.HasValue }
                    };
                    if (origVal.HasValue) entry["original"] = origVal.Value;
                    if (meta != null && meta.MinValue.HasValue) entry["min"] = meta.MinValue.Value;
                    if (meta != null && meta.MaxValue.HasValue) entry["max"] = meta.MaxValue.Value;
                    floats.Add(entry);
                }
                else if (propType == MaterialAPI.ShaderPropertyType.Vector)
                {
                    Vector4 live = mat.GetVector(shaderProp);
                    Vector4? meVal = SafeGet(() => ctrl.GetMaterialVectorPropertyValue(target.Slot, target.ObjectType, mat, propName, target.TargetObject));
                    vectors.Add(new Dictionary<string, object>
                    {
                        { "name", propName },
                        { "shaderProperty", shaderProp },
                        { "value", new List<object> { live.x, live.y, live.z, live.w } },
                        { "modifiedByME", meVal.HasValue }
                    });
                }
                else if (propType == MaterialAPI.ShaderPropertyType.Texture)
                {
                    Texture tex = mat.GetTexture(shaderProp);
                    Vector2 offset = mat.GetTextureOffset(shaderProp);
                    Vector2 scale = mat.GetTextureScale(shaderProp);
                    Texture meTex = SafeGet(() => ctrl.GetMaterialTexture(target.Slot, target.ObjectType, mat, propName, target.TargetObject));
                    textures.Add(new Dictionary<string, object>
                    {
                        { "name", propName },
                        { "shaderProperty", shaderProp },
                        { "hasTexture", tex != null },
                        { "textureName", tex != null ? tex.name : string.Empty },
                        { "width", tex != null ? tex.width : 0 },
                        { "height", tex != null ? tex.height : 0 },
                        { "offset", new List<object> { offset.x, offset.y } },
                        { "scale", new List<object> { scale.x, scale.y } },
                        { "modifiedByME", meTex != null }
                    });
                }
            }

            string meShader = SafeGet(() => ctrl.GetMaterialShader(target.Slot, target.ObjectType, mat, target.TargetObject));
            string origShader = SafeGet(() => ctrl.GetMaterialShaderOriginal(target.Slot, target.ObjectType, mat, target.TargetObject));
            int? meQueue = SafeGet(() => ctrl.GetMaterialShaderRenderQueue(target.Slot, target.ObjectType, mat, target.TargetObject));

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "objectType", target.ObjectType.ToString() },
                { "slot", target.Slot },
                { "rendererName", target.Renderer.name ?? string.Empty },
                { "materialName", CleanMaterialName(mat.name) },
                { "shaderName", shaderName },
                { "shaderModifiedByME", !string.IsNullOrEmpty(meShader) },
                { "originalShaderName", origShader ?? string.Empty },
                { "renderQueue", mat.renderQueue },
                { "renderQueueModifiedByME", meQueue.HasValue },
                { "colors", colors },
                { "floats", floats },
                { "vectors", vectors },
                { "textures", textures },
                { "keywords", keywords }
            };
        }

        public static Dictionary<string, object> SetMaterialColor(
            CharacterContext context,
            ChaControl chaCtrl,
            string objectTypeStr,
            int? slot,
            string materialName,
            string rendererName,
            string propertyName,
            Color color)
        {
            ResolvedTarget target = ResolveSingleTarget(context, chaCtrl, objectTypeStr, slot, materialName, rendererName);
            string cleanProp = NormalizePropertyName(propertyName);
            string shaderProp = "_" + cleanProp;

            if (!target.Material.HasProperty(shaderProp))
            {
                throw new ArgumentException("Material '" + CleanMaterialName(target.Material.name)
                    + "' (shader '" + (target.Material.shader != null ? target.Material.shader.name : "null")
                    + "') does not have property '" + shaderProp + "'.");
            }

            Color before = target.Material.GetColor(shaderProp);
            target.Controller.SetMaterialColorProperty(target.Slot, target.ObjectType, target.Material, cleanProp, color, target.TargetObject, true);
            Color after = target.Material.GetColor(shaderProp);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "objectType", target.ObjectType.ToString() },
                { "slot", target.Slot },
                { "materialName", CleanMaterialName(target.Material.name) },
                { "propertyName", cleanProp },
                { "previous", JsonArgs.ColorToJson(before) },
                { "value", JsonArgs.ColorToJson(after) }
            };
        }

        public static Dictionary<string, object> SetMaterialFloat(
            CharacterContext context,
            ChaControl chaCtrl,
            string objectTypeStr,
            int? slot,
            string materialName,
            string rendererName,
            string propertyName,
            float value)
        {
            ResolvedTarget target = ResolveSingleTarget(context, chaCtrl, objectTypeStr, slot, materialName, rendererName);
            string cleanProp = NormalizePropertyName(propertyName);
            string shaderProp = "_" + cleanProp;

            if (!target.Material.HasProperty(shaderProp))
            {
                throw new ArgumentException("Material '" + CleanMaterialName(target.Material.name) + "' does not have property '" + shaderProp + "'.");
            }

            float before = target.Material.GetFloat(shaderProp);
            target.Controller.SetMaterialFloatProperty(target.Slot, target.ObjectType, target.Material, cleanProp, value, target.TargetObject, true);
            float after = target.Material.GetFloat(shaderProp);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "objectType", target.ObjectType.ToString() },
                { "slot", target.Slot },
                { "materialName", CleanMaterialName(target.Material.name) },
                { "propertyName", cleanProp },
                { "previous", before },
                { "value", after }
            };
        }

        public static Dictionary<string, object> SetMaterialVector(
            CharacterContext context,
            ChaControl chaCtrl,
            string objectTypeStr,
            int? slot,
            string materialName,
            string rendererName,
            string propertyName,
            Vector4 value)
        {
            ResolvedTarget target = ResolveSingleTarget(context, chaCtrl, objectTypeStr, slot, materialName, rendererName);
            string cleanProp = NormalizePropertyName(propertyName);
            string shaderProp = "_" + cleanProp;

            if (!target.Material.HasProperty(shaderProp))
            {
                throw new ArgumentException("Material '" + CleanMaterialName(target.Material.name) + "' does not have property '" + shaderProp + "'.");
            }

            Vector4 before = target.Material.GetVector(shaderProp);
            target.Controller.SetMaterialVectorProperty(target.Slot, target.ObjectType, target.Material, cleanProp, value, target.TargetObject, true);
            Vector4 after = target.Material.GetVector(shaderProp);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "objectType", target.ObjectType.ToString() },
                { "slot", target.Slot },
                { "materialName", CleanMaterialName(target.Material.name) },
                { "propertyName", cleanProp },
                { "previous", new List<object> { before.x, before.y, before.z, before.w } },
                { "value", new List<object> { after.x, after.y, after.z, after.w } }
            };
        }

        public static Dictionary<string, object> SetMaterialKeyword(
            CharacterContext context,
            ChaControl chaCtrl,
            string objectTypeStr,
            int? slot,
            string materialName,
            string rendererName,
            string propertyName,
            bool value)
        {
            ResolvedTarget target = ResolveSingleTarget(context, chaCtrl, objectTypeStr, slot, materialName, rendererName);
            string prop = (propertyName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(prop)) throw new ArgumentException("'propertyName' is required.");

            target.Controller.SetMaterialKeywordProperty(target.Slot, target.ObjectType, target.Material, prop, value, target.TargetObject, true);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "objectType", target.ObjectType.ToString() },
                { "slot", target.Slot },
                { "materialName", CleanMaterialName(target.Material.name) },
                { "propertyName", prop },
                { "value", value }
            };
        }

        public static Dictionary<string, object> SetMaterialShader(
            CharacterContext context,
            ChaControl chaCtrl,
            string objectTypeStr,
            int? slot,
            string materialName,
            string rendererName,
            string shaderName,
            int? renderQueue)
        {
            ResolvedTarget target = ResolveSingleTarget(context, chaCtrl, objectTypeStr, slot, materialName, rendererName);
            string beforeShader = target.Material.shader != null ? CleanShaderName(target.Material.shader.name) : string.Empty;
            int beforeQueue = target.Material.renderQueue;

            if (!string.IsNullOrEmpty(shaderName))
            {
                target.Controller.SetMaterialShader(target.Slot, target.ObjectType, target.Material, shaderName, target.TargetObject, true);
            }
            if (renderQueue.HasValue)
            {
                target.Controller.SetMaterialShaderRenderQueue(target.Slot, target.ObjectType, target.Material, renderQueue.Value, target.TargetObject, true);
            }

            string afterShader = target.Material.shader != null ? CleanShaderName(target.Material.shader.name) : string.Empty;
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "objectType", target.ObjectType.ToString() },
                { "slot", target.Slot },
                { "materialName", CleanMaterialName(target.Material.name) },
                { "previousShader", beforeShader },
                { "shaderName", afterShader },
                { "previousRenderQueue", beforeQueue },
                { "renderQueue", target.Material.renderQueue }
            };
        }

        public static Dictionary<string, object> SetMaterialTexture(
            CharacterContext context,
            ChaControl chaCtrl,
            string objectTypeStr,
            int? slot,
            string materialName,
            string rendererName,
            string propertyName,
            string filePath,
            string base64Data,
            Vector2? offset,
            Vector2? scale)
        {
            ResolvedTarget target = ResolveSingleTarget(context, chaCtrl, objectTypeStr, slot, materialName, rendererName);
            string cleanProp = NormalizePropertyName(propertyName);
            string shaderProp = "_" + cleanProp;

            if (!target.Material.HasProperty(shaderProp))
            {
                throw new ArgumentException("Material '" + CleanMaterialName(target.Material.name) + "' does not have texture property '" + shaderProp + "'.");
            }

            byte[] bytes = null;
            if (!string.IsNullOrEmpty(filePath))
            {
                if (!File.Exists(filePath))
                {
                    throw new FileNotFoundException("Texture file not found: " + filePath);
                }
                bytes = File.ReadAllBytes(filePath);
            }
            else if (!string.IsNullOrEmpty(base64Data))
            {
                bytes = Convert.FromBase64String(base64Data);
                if (bytes.Length > PathGuard.MaxTextureBytes)
                {
                    throw new ArgumentException("Decoded base64 texture exceeds maximum allowed size (32 MB).");
                }
            }

            if (bytes != null && bytes.Length > 0)
            {
                target.Controller.SetMaterialTexture(target.Slot, target.ObjectType, target.Material, cleanProp, bytes, target.TargetObject);
            }

            if (offset.HasValue)
            {
                target.Controller.SetMaterialTextureOffset(target.Slot, target.ObjectType, target.Material, cleanProp, offset.Value, target.TargetObject, true);
            }
            if (scale.HasValue)
            {
                target.Controller.SetMaterialTextureScale(target.Slot, target.ObjectType, target.Material, cleanProp, scale.Value, target.TargetObject, true);
            }

            Texture tex = target.Material.GetTexture(shaderProp);
            Vector2 curOffset = target.Material.GetTextureOffset(shaderProp);
            Vector2 curScale = target.Material.GetTextureScale(shaderProp);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "objectType", target.ObjectType.ToString() },
                { "slot", target.Slot },
                { "materialName", CleanMaterialName(target.Material.name) },
                { "propertyName", cleanProp },
                { "bytesApplied", bytes != null ? bytes.Length : 0 },
                { "width", tex != null ? tex.width : 0 },
                { "height", tex != null ? tex.height : 0 },
                { "offset", new List<object> { curOffset.x, curOffset.y } },
                { "scale", new List<object> { curScale.x, curScale.y } }
            };
        }

        public static Dictionary<string, object> ResetMaterialProperty(
            CharacterContext context,
            ChaControl chaCtrl,
            string objectTypeStr,
            int? slot,
            string materialName,
            string rendererName,
            string propertyType,
            string propertyName)
        {
            ResolvedTarget target = ResolveSingleTarget(context, chaCtrl, objectTypeStr, slot, materialName, rendererName);
            string kind = (propertyType ?? string.Empty).Trim().ToLowerInvariant();
            string cleanProp = NormalizePropertyName(propertyName);

            switch (kind)
            {
                case "color":
                    target.Controller.RemoveMaterialColorProperty(target.Slot, target.ObjectType, target.Material, cleanProp, target.TargetObject, true);
                    break;
                case "float":
                    target.Controller.RemoveMaterialFloatProperty(target.Slot, target.ObjectType, target.Material, cleanProp, target.TargetObject, true);
                    break;
                case "vector":
                    target.Controller.RemoveMaterialVectorProperty(target.Slot, target.ObjectType, target.Material, cleanProp, target.TargetObject, true);
                    break;
                case "keyword":
                    target.Controller.RemoveMaterialKeywordProperty(target.Slot, target.ObjectType, target.Material, (propertyName ?? string.Empty).Trim(), target.TargetObject, true);
                    break;
                case "texture":
                    target.Controller.RemoveMaterialTexture(target.Slot, target.ObjectType, target.Material, cleanProp, target.TargetObject, false);
                    break;
                case "textureoffset":
                case "offset":
                    target.Controller.RemoveMaterialTextureOffset(target.Slot, target.ObjectType, target.Material, cleanProp, target.TargetObject, true);
                    break;
                case "texturescale":
                case "scale":
                    target.Controller.RemoveMaterialTextureScale(target.Slot, target.ObjectType, target.Material, cleanProp, target.TargetObject, true);
                    break;
                case "shader":
                    target.Controller.RemoveMaterialShader(target.Slot, target.ObjectType, target.Material, target.TargetObject, true);
                    break;
                case "renderqueue":
                case "queue":
                    target.Controller.RemoveMaterialShaderRenderQueue(target.Slot, target.ObjectType, target.Material, target.TargetObject, true);
                    break;
                default:
                    throw new ArgumentException("Unknown propertyType '" + propertyType
                        + "'. Expected: color, float, vector, keyword, texture, offset, scale, shader, or renderQueue.");
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "objectType", target.ObjectType.ToString() },
                { "slot", target.Slot },
                { "materialName", CleanMaterialName(target.Material.name) },
                { "propertyType", kind },
                { "propertyName", cleanProp }
            };
        }

        private static ResolvedTarget ResolveSingleTarget(
            CharacterContext context,
            ChaControl chaCtrl,
            string objectTypeStr,
            int? slot,
            string materialName,
            string rendererName)
        {
            if (string.IsNullOrEmpty(materialName))
            {
                throw new ArgumentException("'materialName' is required.");
            }

            MaterialEditorCharaController ctrl = GetController(chaCtrl);
            MaterialEditorCharaController.ObjectType? parsedType = ParseObjectTypeOrNull(objectTypeStr);
            string targetMatClean = CleanMaterialName(materialName);

            List<ResolvedTarget> all = EnumerateAllTargets(context, chaCtrl, ctrl);

            // First pass: exact clean materialName match
            foreach (ResolvedTarget t in all)
            {
                if (parsedType.HasValue && t.ObjectType != parsedType.Value) continue;
                if (slot.HasValue && t.Slot != slot.Value) continue;
                if (!string.IsNullOrEmpty(rendererName) &&
                    !string.Equals(t.Renderer.name, rendererName, StringComparison.OrdinalIgnoreCase)) continue;

                if (string.Equals(CleanMaterialName(t.Material.name), targetMatClean, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(t.Material.name, materialName, StringComparison.OrdinalIgnoreCase))
                {
                    return t;
                }
            }

            // Second pass: substring fallback when unambiguous
            ResolvedTarget partial = null;
            foreach (ResolvedTarget t in all)
            {
                if (parsedType.HasValue && t.ObjectType != parsedType.Value) continue;
                if (slot.HasValue && t.Slot != slot.Value) continue;
                if (!string.IsNullOrEmpty(rendererName) &&
                    (t.Renderer.name == null || t.Renderer.name.IndexOf(rendererName, StringComparison.OrdinalIgnoreCase) < 0)) continue;

                if (CleanMaterialName(t.Material.name).IndexOf(targetMatClean, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    partial = t;
                    break;
                }
            }

            if (partial != null) return partial;

            throw new InvalidOperationException(
                "Material not found: materialName='" + materialName + "'"
                + (parsedType.HasValue ? ", objectType=" + parsedType.Value : string.Empty)
                + (slot.HasValue ? ", slot=" + slot.Value : string.Empty)
                + (!string.IsNullOrEmpty(rendererName) ? ", rendererName='" + rendererName + "'" : string.Empty)
                + ". Call list_materials to inspect available targets.");
        }

        private static MaterialEditorCharaController.ObjectType? ParseObjectTypeOrNull(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            switch (raw.Trim().ToLowerInvariant())
            {
                case "character":
                case "body":
                case "face":
                case "head":
                case "chara":
                    return MaterialEditorCharaController.ObjectType.Character;
                case "hair":
                    return MaterialEditorCharaController.ObjectType.Hair;
                case "clothing":
                case "clothes":
                case "cloth":
                    return MaterialEditorCharaController.ObjectType.Clothing;
                case "accessory":
                case "accessories":
                case "acc":
                    return MaterialEditorCharaController.ObjectType.Accessory;
                default:
                    throw new ArgumentException("Invalid objectType '" + raw + "'. Use Character, Hair, Clothing, or Accessory.");
            }
        }

        private static string NormalizePropertyName(string propName)
        {
            if (string.IsNullOrEmpty(propName)) return string.Empty;
            string s = propName.Trim();
            while (s.StartsWith("_")) s = s.Substring(1);
            return s;
        }

        private static string CleanMaterialName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string s = raw.Replace(" (Instance)", string.Empty).Replace("(Instance)", string.Empty).Trim();
            return s;
        }

        private static string CleanShaderName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            return raw.Replace(" (Instance)", string.Empty).Trim();
        }

        private static T SafeGet<T>(Func<T> getter)
        {
            try { return getter(); }
            catch { return default(T); }
        }
    }
}
