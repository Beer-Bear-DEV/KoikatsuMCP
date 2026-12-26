using System;
using System.Collections.Generic;

namespace KoikatsuMCP.Core.Services
{
    public static class ShapeParamNames
    {
        // Verified against Assembly-CSharp.dll ChaFileDefine.cf_headshapename (52 entries)
        public static readonly string[] FaceEnglishNames = new[]
        {
            "face_width",              // 0: 顔全体横幅
            "face_upper_depth",        // 1: 顔上部前後
            "face_upper_height",       // 2: 顔上部上下
            "face_upper_size",         // 3: 顔上部サイズ
            "face_lower_depth",        // 4: 顔下部前後
            "face_lower_width",        // 5: 顔下部横幅
            "jaw_lower_height",        // 6: 顎下部上下
            "jaw_lower_depth",         // 7: 顎下部奥行
            "jaw_height",              // 8: 顎上下
            "jaw_width",               // 9: 顎幅
            "jaw_depth",               // 10: 顎前後
            "chin_tip_height",         // 11: 顎先上下
            "chin_tip_depth",          // 12: 顎先前後
            "chin_tip_width",          // 13: 顎先幅
            "cheekbone_width",         // 14: 頬骨幅
            "cheekbone_depth",         // 15: 頬骨前後
            "cheek_width",             // 16: 頬幅
            "cheek_depth",             // 17: 頬前後
            "cheek_height",            // 18: 頬上下
            "eyebrow_height",          // 19: 眉毛上下
            "eyebrow_spacing",         // 20: 眉毛横位置
            "eyebrow_angle_z",         // 21: 眉毛角度Z軸
            "eyebrow_inner_shape",     // 22: 眉毛内側形状
            "eyebrow_outer_shape",     // 23: 眉毛外側形状
            "upper_eyelid_shape_1",    // 24: 上まぶた形状１
            "upper_eyelid_shape_2",    // 25: 上まぶた形状２
            "upper_eyelid_shape_3",    // 26: 上まぶた形状３
            "lower_eyelid_shape_1",    // 27: 下まぶた形状１
            "lower_eyelid_shape_2",    // 28: 下まぶた形状２
            "lower_eyelid_shape_3",    // 29: 下まぶた形状３
            "eye_vertical_pos",        // 30: 目上下
            "eye_spacing",             // 31: 目横位置
            "eye_depth",               // 32: 目前後
            "eye_angle",               // 33: 目の角度
            "eye_height",              // 34: 目の縦幅
            "eye_width",               // 35: 目の横幅
            "eye_inner_corner_x",      // 36: 目頭左右位置
            "eye_outer_corner_y",      // 37: 目尻上下位置
            "nose_tip_height",         // 38: 鼻先高さ
            "nose_vertical_pos",       // 39: 鼻上下
            "nose_bridge_height",      // 40: 鼻筋高さ
            "mouth_vertical_pos",      // 41: 口上下
            "mouth_width",             // 42: 口横幅
            "mouth_depth",             // 43: 口前後
            "mouth_upper_shape",       // 44: 口形状上
            "mouth_lower_shape",       // 45: 口形状下
            "mouth_corner_shape",      // 46: 口形状口角
            "ear_size",                // 47: 耳サイズ
            "ear_angle_y",             // 48: 耳角度Y軸
            "ear_angle_z",             // 49: 耳角度Z軸
            "ear_upper_shape",         // 50: 耳上部形状
            "ear_lower_shape"          // 51: 耳下部形状
        };

        // Verified against Assembly-CSharp.dll ChaFileDefine.cf_bodyshapename (44 entries)
        public static readonly string[] BodyEnglishNames = new[]
        {
            "height",                  // 0: 身長
            "head_size",               // 1: 頭サイズ
            "neck_width",              // 2: 首周り幅
            "neck_depth",              // 3: 首周り奥
            "bust_size",               // 4: 胸サイズ
            "bust_height",             // 5: 胸上下位置
            "bust_direction",          // 6: 胸の左右開き
            "bust_spacing",            // 7: 胸の左右位置
            "bust_angle",              // 8: 胸上下角度
            "bust_length",             // 9: 胸の尖り
            "bust_roundness",          // 10: 胸形状
            "areola_puffiness",        // 11: 乳輪の膨らみ
            "nipple_width",            // 12: 乳首太さ
            "nipple_depth",            // 13: 乳首立ち
            "shoulder_torso_width",    // 14: 胴体肩周り幅
            "shoulder_torso_depth",    // 15: 胴体肩周り奥
            "upper_torso_width",       // 16: 胴体上幅
            "upper_torso_depth",       // 17: 胴体上奥
            "lower_torso_width",       // 18: 胴体下幅
            "lower_torso_depth",       // 19: 胴体下奥
            "waist_height",            // 20: ウエスト位置
            "belly_depth",             // 21: 腹部
            "upper_hip_width",         // 22: 腰上幅
            "upper_hip_depth",         // 23: 腰上奥
            "lower_hip_width",         // 24: 腰下幅
            "lower_hip_depth",         // 25: 腰下奥
            "butt_size",               // 26: 尻
            "butt_angle",              // 27: 尻角度
            "upper_thigh_width",       // 28: 太もも上幅
            "upper_thigh_depth",       // 29: 太もも上奥
            "lower_thigh_width",       // 30: 太もも下幅
            "lower_thigh_depth",       // 31: 太もも下奥
            "knee_width",              // 32: 膝下幅
            "knee_depth",              // 33: 膝下奥
            "calf_size",               // 34: ふくらはぎ
            "ankle_width",             // 35: 足首幅
            "ankle_depth",             // 36: 足首奥
            "shoulder_width",          // 37: 肩幅
            "shoulder_depth",          // 38: 肩奥
            "upper_arm_width",         // 39: 上腕幅
            "upper_arm_depth",         // 40: 上腕奥
            "elbow_width",             // 41: 肘周り幅
            "elbow_depth",             // 42: 肘周り奥
            "forearm_size"             // 43: 前腕
        };

        public static string GetFaceJapaneseName(int index)
        {
            string[] arr = ChaFileDefine.cf_headshapename;
            if (arr != null && index >= 0 && index < arr.Length) return arr[index];
            return "face_" + index;
        }

        public static string GetFaceEnglishName(int index)
        {
            if (index >= 0 && index < FaceEnglishNames.Length) return FaceEnglishNames[index];
            return "face_" + index;
        }

        public static string GetBodyJapaneseName(int index)
        {
            string[] arr = ChaFileDefine.cf_bodyshapename;
            if (arr != null && index >= 0 && index < arr.Length) return arr[index];
            return "body_" + index;
        }

        public static string GetBodyEnglishName(int index)
        {
            if (index >= 0 && index < BodyEnglishNames.Length) return BodyEnglishNames[index];
            return "body_" + index;
        }

        public static bool TryResolveFaceIndex(string key, int maxCount, out int index)
        {
            return TryResolveIndex(key, maxCount, ChaFileDefine.cf_headshapename, FaceEnglishNames, out index);
        }

        public static bool TryResolveBodyIndex(string key, int maxCount, out int index)
        {
            return TryResolveIndex(key, maxCount, ChaFileDefine.cf_bodyshapename, BodyEnglishNames, out index);
        }

        private static bool TryResolveIndex(string key, int maxCount, string[] jpNames, string[] enNames, out int index)
        {
            index = -1;
            if (string.IsNullOrEmpty(key)) return false;
            string trimmed = key.Trim().Trim('"');

            int parsed;
            if (int.TryParse(trimmed, out parsed))
            {
                if (parsed >= 0 && parsed < maxCount)
                {
                    index = parsed;
                    return true;
                }
                return false;
            }

            if (jpNames != null)
            {
                int limit = Math.Min(maxCount, jpNames.Length);
                for (int i = 0; i < limit; i++)
                {
                    if (string.Equals(jpNames[i], trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        return true;
                    }
                }
            }

            if (enNames != null)
            {
                string norm = NormalizeAlias(trimmed);
                int limit = Math.Min(maxCount, enNames.Length);
                for (int i = 0; i < limit; i++)
                {
                    if (string.Equals(NormalizeAlias(enNames[i]), norm, StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        return true;
                    }
                }
            }

            return false;
        }

        private static string NormalizeAlias(string s)
        {
            return s.Replace(" ", "_").Replace("-", "_").ToLowerInvariant();
        }
    }
}
