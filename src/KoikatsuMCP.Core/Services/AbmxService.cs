using System;
using System.Collections.Generic;

namespace KoikatsuMCP.Core.Services
{
    /// <summary>
    /// Soft-dependency wrapper for KKABMX so KoikatsuMCP never crashes if KKABMX.dll is absent.
    /// </summary>
    public sealed class AbmxService
    {
        private const string AbmxGuid = "KKABMX.Core";
        private readonly CharacterContext _context;
        private readonly bool _available;

        public AbmxService(CharacterContext context)
        {
            _context = context;
            _available = CharacterContext.DetectPlugin(AbmxGuid, "KKABMX.Core.BoneController, KKABMX");
        }

        public bool IsAvailable { get { return _available; } }

        private void EnsureAvailable()
        {
            if (!_available)
            {
                throw new InvalidOperationException("KKABMX plugin (" + AbmxGuid + ") is not loaded.");
            }
        }

        public Dictionary<string, object> ListBones(bool onlyModified, string category)
        {
            EnsureAvailable();
            return AbmxAdapter.ListBones(_context.RequireActiveCharacter(), onlyModified, category);
        }

        public Dictionary<string, object> GetModifiers(List<string> boneNames)
        {
            EnsureAvailable();
            return AbmxAdapter.GetModifiers(_context.RequireActiveCharacter(), boneNames);
        }

        public Dictionary<string, object> SetModifiers(object rawModifiers, bool resetOthers)
        {
            EnsureAvailable();
            return AbmxAdapter.SetModifiers(_context.RequireActiveCharacter(), rawModifiers, resetOthers);
        }

        public List<object> ExportSnapshot(ChaControl chaCtrl)
        {
            if (!_available || chaCtrl == null) return new List<object>();
            return AbmxAdapter.ExportSnapshot(chaCtrl);
        }

        public int RestoreSnapshot(ChaControl chaCtrl, List<object> saved)
        {
            if (!_available || chaCtrl == null) return 0;
            return AbmxAdapter.RestoreSnapshot(chaCtrl, saved);
        }
    }
}
