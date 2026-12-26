using System;
using System.Collections.Generic;
using KK_Plugins;
using KoikatsuMCP.Core.Protocol;
using UnityEngine;

namespace KoikatsuMCP.Core.Services
{
    /// <summary>
    /// Isolated adapter for KK_HairAccessoryCustomizer so absence never crashes JIT.
    /// </summary>
    internal static class HairAccessoryAdapter
    {
        public static Dictionary<string, object> GetSlotInfo(ChaControl chaCtrl, int slot)
        {
            var ctrl = chaCtrl != null ? chaCtrl.GetComponent<HairAccessoryCustomizer.HairAccessoryController>() : null;
            if (ctrl == null) return null;

            bool isHairAcc = false;
            try { isHairAcc = ctrl.IsHairAccessory(slot); } catch { }
            if (!isHairAcc) return null;

            return new Dictionary<string, object>
            {
                { "isHairAccessory", true },
                { "matchHairColor", ctrl.GetColorMatch(slot) },
                { "useHairGloss", ctrl.GetHairGloss(slot) },
                { "outlineColor", JsonArgs.ColorToJson(ctrl.GetOutlineColor(slot)) },
                { "accessoryColor", JsonArgs.ColorToJson(ctrl.GetAccessoryColor(slot)) },
                { "hairLength", ctrl.GetHairLength(slot) }
            };
        }

        public static Dictionary<string, object> SetSlotOptions(
            ChaControl chaCtrl,
            int slot,
            bool? matchHairColor,
            bool? useHairGloss,
            Color? outlineColor,
            Color? accessoryColor,
            float? hairLength)
        {
            var ctrl = chaCtrl.GetComponent<HairAccessoryCustomizer.HairAccessoryController>();
            if (ctrl == null)
            {
                throw new InvalidOperationException("HairAccessoryController not found on active character.");
            }

            if (!ctrl.IsHairAccessory(slot))
            {
                throw new InvalidOperationException("Accessory slot " + slot + " is not recognized as a hair accessory by KK_HairAccessoryCustomizer.");
            }

            ctrl.InitHairAccessoryInfo(slot);

            if (matchHairColor.HasValue) ctrl.SetColorMatch(matchHairColor.Value, slot);
            if (useHairGloss.HasValue) ctrl.SetHairGloss(useHairGloss.Value, slot);
            if (outlineColor.HasValue) ctrl.SetOutlineColor(outlineColor.Value, slot);
            if (accessoryColor.HasValue) ctrl.SetAccessoryColor(accessoryColor.Value, slot);
            if (hairLength.HasValue) ctrl.SetHairLength(hairLength.Value, slot);

            ctrl.UpdateAccessory(slot, true);

            return new Dictionary<string, object>
            {
                { "ok", true },
                { "slot", slot },
                { "isHairAccessory", true },
                { "matchHairColor", ctrl.GetColorMatch(slot) },
                { "useHairGloss", ctrl.GetHairGloss(slot) },
                { "outlineColor", JsonArgs.ColorToJson(ctrl.GetOutlineColor(slot)) },
                { "accessoryColor", JsonArgs.ColorToJson(ctrl.GetAccessoryColor(slot)) },
                { "hairLength", ctrl.GetHairLength(slot) }
            };
        }
    }
}
