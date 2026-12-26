using System;
using System.Collections.Generic;
using KoikatsuMCP.Contracts;
using UnityEngine;

namespace KoikatsuMCP.Core.Services
{
    /// <summary>
    /// Soft-dependency wrapper around KK_MaterialEditor. Safe to instantiate even when
    /// KK_MaterialEditor.dll is not installed.
    /// </summary>
    public sealed class MaterialEditorService
    {
        private const string MaterialEditorGuid = "com.deathweasel.bepinex.materialeditor";
        private readonly IMcpHost _host;
        private readonly CharacterContext _context;
        private readonly bool _available;

        public MaterialEditorService(IMcpHost host, CharacterContext context)
        {
            _host = host;
            _context = context;
            _available = CharacterContext.DetectPlugin(
                MaterialEditorGuid,
                "KK_Plugins.MaterialEditor.MaterialEditorPlugin, KK_MaterialEditor");
        }

        public bool IsAvailable { get { return _available; } }

        private void EnsureAvailable()
        {
            if (!_available)
            {
                throw new InvalidOperationException(
                    "KK_MaterialEditor plugin (" + MaterialEditorGuid + ") is not loaded in this Koikatsu installation.");
            }
        }

        public Dictionary<string, object> ListMaterials(
            string objectType, int? slot, string rendererFilter, string materialFilter, string shaderFilter)
        {
            EnsureAvailable();
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            return MaterialEditorAdapter.ListMaterials(_context, chaCtrl, objectType, slot, rendererFilter, materialFilter, shaderFilter);
        }

        public Dictionary<string, object> ListShaders(string filter)
        {
            EnsureAvailable();
            return MaterialEditorAdapter.ListShaders(filter);
        }

        public Dictionary<string, object> GetMaterialProperties(
            string objectType, int? slot, string materialName, string rendererName, bool includeHidden)
        {
            EnsureAvailable();
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            return MaterialEditorAdapter.GetMaterialProperties(_context, chaCtrl, objectType, slot, materialName, rendererName, includeHidden);
        }

        public Dictionary<string, object> SetMaterialColor(
            string objectType, int? slot, string materialName, string rendererName, string propertyName, Color color)
        {
            EnsureAvailable();
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            return MaterialEditorAdapter.SetMaterialColor(_context, chaCtrl, objectType, slot, materialName, rendererName, propertyName, color);
        }

        public Dictionary<string, object> SetMaterialFloat(
            string objectType, int? slot, string materialName, string rendererName, string propertyName, float value)
        {
            EnsureAvailable();
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            return MaterialEditorAdapter.SetMaterialFloat(_context, chaCtrl, objectType, slot, materialName, rendererName, propertyName, value);
        }

        public Dictionary<string, object> SetMaterialVector(
            string objectType, int? slot, string materialName, string rendererName, string propertyName, Vector4 value)
        {
            EnsureAvailable();
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            return MaterialEditorAdapter.SetMaterialVector(_context, chaCtrl, objectType, slot, materialName, rendererName, propertyName, value);
        }

        public Dictionary<string, object> SetMaterialKeyword(
            string objectType, int? slot, string materialName, string rendererName, string propertyName, bool value)
        {
            EnsureAvailable();
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            return MaterialEditorAdapter.SetMaterialKeyword(_context, chaCtrl, objectType, slot, materialName, rendererName, propertyName, value);
        }

        public Dictionary<string, object> SetMaterialShader(
            string objectType, int? slot, string materialName, string rendererName, string shaderName, int? renderQueue)
        {
            EnsureAvailable();
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            return MaterialEditorAdapter.SetMaterialShader(_context, chaCtrl, objectType, slot, materialName, rendererName, shaderName, renderQueue);
        }

        public Dictionary<string, object> SetMaterialTexture(
            string objectType, int? slot, string materialName, string rendererName, string propertyName,
            string filePath, string base64Data, Vector2? offset, Vector2? scale)
        {
            EnsureAvailable();
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            string validatedPath = !string.IsNullOrEmpty(filePath)
                ? PathGuard.ResolveReadFile(_host, filePath, "preview", PathGuard.TextureExtensions, PathGuard.MaxTextureBytes)
                : null;
            return MaterialEditorAdapter.SetMaterialTexture(
                _context, chaCtrl, objectType, slot, materialName, rendererName, propertyName, validatedPath, base64Data, offset, scale);
        }

        public Dictionary<string, object> ResetMaterialProperty(
            string objectType, int? slot, string materialName, string rendererName, string propertyType, string propertyName)
        {
            EnsureAvailable();
            ChaControl chaCtrl = _context.RequireActiveCharacter();
            return MaterialEditorAdapter.ResetMaterialProperty(
                _context, chaCtrl, objectType, slot, materialName, rendererName, propertyType, propertyName);
        }
    }
}
