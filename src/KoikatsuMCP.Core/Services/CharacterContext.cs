using System;
using System.Collections.Generic;
using BepInEx.Bootstrap;
using ChaCustom;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KoikatsuMCP.Core.Services
{
    /// <summary>
    /// Isolated adapter for KKAPI so KoikatsuMCP.Core never fails JIT if KKAPI is missing.
    /// </summary>
    internal static class KkapiAdapter
    {
        public static bool IsInsideMaker()
        {
            return KKAPI.Maker.MakerAPI.InsideMaker;
        }

        public static bool IsInsideAndLoaded()
        {
            return KKAPI.Maker.MakerAPI.InsideAndLoaded;
        }

        public static ChaControl GetMakerCharacterControl()
        {
            return KKAPI.Maker.MakerAPI.GetCharacterControl();
        }

        public static CustomBase GetMakerBase()
        {
            return KKAPI.Maker.MakerAPI.GetMakerBase();
        }

        public static GameObject GetAccessoryObject(ChaControl chaCtrl, int slot)
        {
            return KKAPI.Maker.AccessoriesApi.GetAccessoryObject(chaCtrl, slot);
        }

        public static GameObject[] GetAccessoryObjects(ChaControl chaCtrl)
        {
            return KKAPI.Maker.AccessoriesApi.GetAccessoryObjects(chaCtrl);
        }

        public static int GetAccessoryIndex(ChaControl chaCtrl, GameObject go)
        {
            return KKAPI.Maker.AccessoriesApi.GetAccessoryIndex(chaCtrl, go);
        }
    }

    public sealed class CharacterContext
    {
        private const string KkapiGuid = "marco.kkapi";
        private readonly bool _kkapiAvailable;

        public CharacterContext()
        {
            _kkapiAvailable = DetectPlugin(KkapiGuid, "KKAPI.Maker.MakerAPI, KKAPI");
        }

        public bool IsKkapiAvailable { get { return _kkapiAvailable; } }

        public static bool DetectPlugin(string bepInExGuid, string probeTypeName)
        {
            try
            {
                if (Chainloader.PluginInfos != null && Chainloader.PluginInfos.ContainsKey(bepInExGuid))
                {
                    return true;
                }
            }
            catch { }

            try
            {
                return Type.GetType(probeTypeName, false) != null;
            }
            catch
            {
                return false;
            }
        }

        public CustomBase GetCustomBase()
        {
            if (_kkapiAvailable)
            {
                try
                {
                    CustomBase cb = KkapiAdapter.GetMakerBase();
                    if (cb != null) return cb;
                }
                catch { }
            }
            return UnityEngine.Object.FindObjectOfType<CustomBase>();
        }

        public bool IsInsideMaker()
        {
            if (_kkapiAvailable)
            {
                try { return KkapiAdapter.IsInsideMaker(); }
                catch { }
            }
            return GetCustomBase() != null;
        }

        public bool IsInsideMakerAndLoaded()
        {
            if (_kkapiAvailable)
            {
                try { return KkapiAdapter.IsInsideAndLoaded(); }
                catch { }
            }
            CustomBase cb = GetCustomBase();
            return cb != null && cb.chaCtrl != null && cb.chaCtrl.loadEnd;
        }

        public ChaControl GetActiveCharacter()
        {
            if (_kkapiAvailable)
            {
                try
                {
                    ChaControl makerCtrl = KkapiAdapter.GetMakerCharacterControl();
                    if (makerCtrl != null) return makerCtrl;
                }
                catch { }
            }

            CustomBase cb = GetCustomBase();
            if (cb != null && cb.chaCtrl != null)
            {
                return cb.chaCtrl;
            }

            return UnityEngine.Object.FindObjectOfType<ChaControl>();
        }

        public ChaControl RequireActiveCharacter()
        {
            ChaControl chaCtrl = GetActiveCharacter();
            if (chaCtrl == null)
            {
                throw new InvalidOperationException(
                    "No active ChaControl found. Enter CharaMaker (or call enter_maker from Title scene) first.");
            }
            if (chaCtrl.chaFile == null || chaCtrl.fileCustom == null)
            {
                throw new InvalidOperationException("Active ChaControl has no loaded ChaFile custom data yet.");
            }
            return chaCtrl;
        }

        public GameObject[] GetAccessoryObjects(ChaControl chaCtrl)
        {
            if (chaCtrl == null) return new GameObject[0];
            if (_kkapiAvailable)
            {
                try
                {
                    GameObject[] objs = KkapiAdapter.GetAccessoryObjects(chaCtrl);
                    if (objs != null) return objs;
                }
                catch { }
            }
            return chaCtrl.objAccessory ?? new GameObject[0];
        }

        public GameObject GetAccessoryObject(ChaControl chaCtrl, int slot)
        {
            if (chaCtrl == null || slot < 0) return null;
            if (_kkapiAvailable)
            {
                try
                {
                    return KkapiAdapter.GetAccessoryObject(chaCtrl, slot);
                }
                catch { }
            }
            if (chaCtrl.objAccessory != null && slot < chaCtrl.objAccessory.Length)
            {
                return chaCtrl.objAccessory[slot];
            }
            return null;
        }

        public Dictionary<string, object> GetSceneAndCharacterStatus()
        {
            var result = new Dictionary<string, object>();

            string unityScene = string.Empty;
            try { unityScene = SceneManager.GetActiveScene().name ?? string.Empty; } catch { }
            result["activeScene"] = unityScene;

            string loadSceneName = string.Empty;
            string addSceneName = string.Empty;
            bool isNowLoading = false;
            try
            {
                Manager.Scene mgr = UnityEngine.Object.FindObjectOfType<Manager.Scene>();
                if (mgr != null)
                {
                    loadSceneName = mgr.LoadSceneName ?? string.Empty;
                    addSceneName = mgr.AddSceneName ?? string.Empty;
                    isNowLoading = mgr.IsNowLoading;
                }
            }
            catch { }

            result["loadSceneName"] = loadSceneName;
            result["addSceneName"] = addSceneName;
            result["isNowLoading"] = isNowLoading;

            bool insideMaker = IsInsideMaker();
            bool insideAndLoaded = IsInsideMakerAndLoaded();
            result["insideMaker"] = insideMaker;
            result["insideAndLoaded"] = insideAndLoaded;
            result["kkapiAvailable"] = _kkapiAvailable;

            ChaControl chaCtrl = GetActiveCharacter();
            if (chaCtrl != null && chaCtrl.fileParam != null)
            {
                string fullName = (chaCtrl.fileParam.fullname ?? string.Empty).Trim();
                result["hasActiveCharacter"] = true;
                result["characterName"] = fullName;
                result["sex"] = chaCtrl.sex == 0 ? "male" : "female";
                result["loadEnd"] = chaCtrl.loadEnd;
                result["headId"] = chaCtrl.fileFace != null ? chaCtrl.fileFace.headId : -1;
                result["coordinateType"] = chaCtrl.fileStatus != null ? chaCtrl.fileStatus.coordinateType : -1;
                result["faceParamCount"] = chaCtrl.fileFace != null && chaCtrl.fileFace.shapeValueFace != null
                    ? chaCtrl.fileFace.shapeValueFace.Length : 0;
                result["bodyParamCount"] = chaCtrl.fileBody != null && chaCtrl.fileBody.shapeValueBody != null
                    ? chaCtrl.fileBody.shapeValueBody.Length : 0;
            }
            else
            {
                result["hasActiveCharacter"] = false;
                result["characterName"] = string.Empty;
            }

            result["inTitleScene"] = UnityEngine.Object.FindObjectOfType<TitleScene>() != null;
            return result;
        }

        public Dictionary<string, object> EnterMakerFromTitle(string sex)
        {
            if (IsInsideMaker())
            {
                return new Dictionary<string, object>
                {
                    { "ok", true },
                    { "alreadyInsideMaker", true },
                    { "message", "Already inside CharaMaker." }
                };
            }

            TitleScene title = UnityEngine.Object.FindObjectOfType<TitleScene>();
            if (title == null)
            {
                throw new InvalidOperationException("TitleScene not found. Current scene is not the Title menu.");
            }

            bool isMale = string.Equals(sex, "male", StringComparison.OrdinalIgnoreCase);
            if (isMale)
            {
                title.OnCustomMale();
            }
            else
            {
                title.OnCustomFemale();
            }

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "triggered", isMale ? "OnCustomMale" : "OnCustomFemale" },
                { "message", "Triggered CharaMaker transition. Poll get_status until insideAndLoaded is true." }
            };
        }
    }
}
