using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using ChaCustom;
using KoikatsuMCP.Contracts;
using KoikatsuMCP.Core.Protocol;
using UnityEngine;

namespace KoikatsuMCP.Core.Services
{
    public sealed class CameraCaptureService
    {
        private static readonly MethodInfo CameraUpdateMethod =
            typeof(BaseCameraControl_Ver2).GetMethod("CameraUpdate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private readonly IMcpHost _host;
        private readonly CharacterContext _context;
        private readonly CoreCoroutineRunner _coroutines;

        public CameraCaptureService(IMcpHost host, CharacterContext context, CoreCoroutineRunner coroutines)
        {
            _host = host;
            _context = context;
            _coroutines = coroutines;
        }

        public Dictionary<string, object> GetCamera()
        {
            CameraControl_Ver2 camCtrl = UnityEngine.Object.FindObjectOfType<CameraControl_Ver2>();
            if (camCtrl == null)
            {
                throw new InvalidOperationException("CameraControl_Ver2 not found in current scene.");
            }

            Vector3 t = camCtrl.TargetPos;
            Vector3 a = camCtrl.CameraAngle;
            Vector3 dir = camCtrl.CameraDir;
            return new Dictionary<string, object>
            {
                { "ok", true },
                { "targetPos", new List<object> { t.x, t.y, t.z } },
                { "angle", new List<object> { a.x, a.y, a.z } },
                { "yaw", a.y },
                { "pitch", a.x },
                { "cameraDir", new List<object> { dir.x, dir.y, dir.z } },
                { "distance", Mathf.Abs(dir.z) },
                { "fov", camCtrl.CameraFov },
                { "cameraName", camCtrl.thisCmaera != null ? camCtrl.thisCmaera.name : string.Empty }
            };
        }

        public Dictionary<string, object> SetCamera(Dictionary<string, object> args)
        {
            CameraControl_Ver2 camCtrl = UnityEngine.Object.FindObjectOfType<CameraControl_Ver2>();
            if (camCtrl == null)
            {
                throw new InvalidOperationException("CameraControl_Ver2 not found in current scene.");
            }

            ChaControl chaCtrl = _context.GetActiveCharacter();
            string preset = JsonArgs.GetString(args, "preset", null);

            if (!string.IsNullOrEmpty(preset))
            {
                ApplyPreset(camCtrl, chaCtrl, preset);
            }

            Vector3 customTarget;
            object rawTarget = args.ContainsKey("targetPos") ? args["targetPos"] : (args.ContainsKey("target") ? args["target"] : null);
            if (rawTarget != null && JsonArgs.TryParseVector3(rawTarget, out customTarget))
            {
                camCtrl.TargetPos = customTarget;
            }

            Vector3 customAngle;
            if (args.ContainsKey("angle") && JsonArgs.TryParseVector3(args["angle"], out customAngle))
            {
                camCtrl.CameraAngle = customAngle;
            }
            else
            {
                float? yaw = JsonArgs.GetNullableFloat(args, "yaw");
                float? pitch = JsonArgs.GetNullableFloat(args, "pitch");
                if (yaw.HasValue || pitch.HasValue)
                {
                    Vector3 cur = camCtrl.CameraAngle;
                    camCtrl.CameraAngle = new Vector3(
                        pitch.HasValue ? pitch.Value : cur.x,
                        yaw.HasValue ? yaw.Value : cur.y,
                        cur.z);
                }
            }

            float? dist = JsonArgs.GetNullableFloat(args, "distance");
            if (dist.HasValue)
            {
                camCtrl.CameraDir = new Vector3(0f, 0f, -Mathf.Abs(dist.Value));
            }

            float? fov = JsonArgs.GetNullableFloat(args, "fov");
            if (fov.HasValue)
            {
                camCtrl.CameraFov = Mathf.Clamp(fov.Value, 10f, 90f);
            }

            ForceCameraTransformSync(camCtrl);
            return GetCamera();
        }

        private static void ForceCameraTransformSync(CameraControl_Ver2 camCtrl)
        {
            if (camCtrl == null) return;
            try
            {
                if (CameraUpdateMethod != null)
                {
                    CameraUpdateMethod.Invoke(camCtrl, null);
                    return;
                }
            }
            catch { }
            // Fallback direct sync matching BaseCameraControl_Ver2.CameraUpdate
            Quaternion rot = Quaternion.Euler(camCtrl.CameraAngle);
            camCtrl.transform.rotation = rot;
            camCtrl.transform.position = rot * camCtrl.CameraDir + camCtrl.TargetPos;
        }

        public ToolResult CaptureScreenshot(Dictionary<string, object> args)
        {
            int width = Mathf.Clamp(JsonArgs.GetInt(args, "width", 512), 64, 2048);
            int height = Mathf.Clamp(JsonArgs.GetInt(args, "height", 512), 64, 2048);
            bool transparent = JsonArgs.GetBool(args, "transparent", false);
            bool returnBase64 = JsonArgs.GetBool(args, "returnBase64", true);
            string savePath = JsonArgs.GetString(args, "savePath", null);
            string preset = JsonArgs.GetString(args, "cameraPreset", null);

            if (!string.IsNullOrEmpty(preset))
            {
                SetCamera(new Dictionary<string, object> { { "preset", preset } });
            }

            Camera cam = ResolveRenderCamera();
            if (cam == null)
            {
                throw new InvalidOperationException("No active Unity Camera found to capture.");
            }

            Texture2D tex = CaptureCameraToTexture(cam, width, height, transparent);
            byte[] pngBytes;
            try
            {
                pngBytes = tex.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.Destroy(tex);
            }

            string writtenPath = string.Empty;
            if (!string.IsNullOrEmpty(savePath))
            {
                writtenPath = PathGuard.ResolveWriteFile(_host, savePath, "preview", PathGuard.PngExtensions);
                string dir = Path.GetDirectoryName(writtenPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllBytes(writtenPath, pngBytes);
            }

            var meta = new Dictionary<string, object>
            {
                { "ok", true },
                { "width", width },
                { "height", height },
                { "bytes", pngBytes.Length },
                { "transparent", transparent },
                { "cameraName", cam.name },
                { "savedPath", writtenPath }
            };

            if (returnBase64)
            {
                return ToolResult.ImageWithMetadata(Convert.ToBase64String(pngBytes), meta);
            }
            return ToolResult.Json(meta);
        }

        public Dictionary<string, object> CaptureTurnaround(Dictionary<string, object> args)
        {
            string mode = JsonArgs.GetString(args, "mode", "face").Trim().ToLowerInvariant();
            if (mode != "face" && mode != "bust" && mode != "full")
            {
                throw new ArgumentException("Invalid mode '" + mode + "'. Expected: face, bust, or full.");
            }

            int width = Mathf.Clamp(JsonArgs.GetInt(args, "width", 512), 128, 1024);
            int height = Mathf.Clamp(JsonArgs.GetInt(args, "height", 512), 128, 1024);
            bool makeGrid = JsonArgs.GetBool(args, "make_grid", JsonArgs.GetBool(args, "makeGrid", true));
            bool transparent = JsonArgs.GetBool(args, "transparent", false);

            string rawOutputDir = JsonArgs.GetString(args, "output_dir", JsonArgs.GetString(args, "outputDir", null));
            string outputDir = PathGuard.ResolveWriteDirectory(
                _host,
                rawOutputDir,
                "preview",
                "turnaround_" + mode + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));

            var angleNames = new List<string>();
            var rawAngles = JsonArgs.AsList(args.ContainsKey("angles") ? args["angles"] : null);
            if (rawAngles != null && rawAngles.Count > 0)
            {
                foreach (object a in rawAngles)
                {
                    if (a != null && !string.IsNullOrEmpty(a.ToString().Trim()))
                    {
                        angleNames.Add(a.ToString().Trim().ToLowerInvariant());
                    }
                }
            }
            if (angleNames.Count == 0)
            {
                angleNames.Add("front");
                angleNames.Add("34_left");
                angleNames.Add("side_left");
                angleNames.Add("back");
            }

            return _coroutines.RunCoroutineSync<Dictionary<string, object>>(
                (onDone, onError) => CaptureTurnaroundRoutine(mode, angleNames, outputDir, width, height, makeGrid, transparent, onDone, onError),
                45000);
        }

        private IEnumerator CaptureTurnaroundRoutine(
            string mode,
            List<string> angleNames,
            string outputDir,
            int width,
            int height,
            bool makeGrid,
            bool transparent,
            Action<Dictionary<string, object>> onDone,
            Action<Exception> onError)
        {
            CameraControl_Ver2 camCtrl = UnityEngine.Object.FindObjectOfType<CameraControl_Ver2>();
            if (camCtrl == null)
            {
                onError(new InvalidOperationException("CameraControl_Ver2 not found in current scene."));
                yield break;
            }
            Camera cam = ResolveRenderCamera();
            if (cam == null)
            {
                onError(new InvalidOperationException("No active Unity Camera found to capture."));
                yield break;
            }

            ChaControl chaCtrl = _context.GetActiveCharacter();
            CustomBase customBase = _context.GetCustomBase();
            CustomControl customCtrl = customBase != null ? customBase.customCtrl : null;

            // Preserve camera & UI visibility state
            Vector3 savedTarget = camCtrl.TargetPos;
            Vector3 savedAngle = camCtrl.CameraAngle;
            Vector3 savedDir = camCtrl.CameraDir;
            float savedFov = camCtrl.CameraFov;
            bool hadCustomCtrl = customCtrl != null;
            bool savedHideUi = hadCustomCtrl && customCtrl.hideFrontUI;

            var capturedTextures = new List<Texture2D>();
            var imageEntries = new List<object>();
            string gridPath = string.Empty;

            if (!Directory.Exists(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }

            if (hadCustomCtrl)
            {
                customCtrl.hideFrontUI = true;
            }

            Exception caught = null;

            for (int i = 0; i < angleNames.Count; i++)
            {
                string angle = angleNames[i];
                string presetName = angle.StartsWith(mode + "_") || angle.StartsWith("face_") || angle.StartsWith("bust_") || angle.StartsWith("full_")
                    ? angle
                    : mode + "_" + angle;

                try
                {
                    ApplyPreset(camCtrl, chaCtrl, presetName);
                }
                catch (Exception ex)
                {
                    caught = ex;
                    break;
                }

                // Wait for frame update + WaitForEndOfFrame so transforms & render pipeline settle cleanly
                yield return new WaitForEndOfFrame();

                try
                {
                    Texture2D tex = CaptureCameraToTexture(cam, width, height, transparent);
                    byte[] png = tex.EncodeToPNG();
                    string filePath = Path.Combine(outputDir, presetName + ".png");
                    File.WriteAllBytes(filePath, png);

                    imageEntries.Add(new Dictionary<string, object>
                    {
                        { "angle", angle },
                        { "preset", presetName },
                        { "path", filePath },
                        { "bytes", png.Length }
                    });

                    if (makeGrid)
                    {
                        capturedTextures.Add(tex);
                    }
                    else
                    {
                        UnityEngine.Object.Destroy(tex);
                    }
                }
                catch (Exception ex)
                {
                    caught = ex;
                    break;
                }
            }

            if (caught == null && makeGrid && capturedTextures.Count > 0)
            {
                try
                {
                    gridPath = Path.Combine(outputDir, mode + "_turnaround_grid.png");
                    WriteContactSheet(capturedTextures, width, height, gridPath);
                }
                catch (Exception ex)
                {
                    caught = ex;
                }
            }

            // Cleanup textures & restore state
            for (int i = 0; i < capturedTextures.Count; i++)
            {
                if (capturedTextures[i] != null) UnityEngine.Object.Destroy(capturedTextures[i]);
            }

            if (camCtrl != null)
            {
                camCtrl.TargetPos = savedTarget;
                camCtrl.CameraAngle = savedAngle;
                camCtrl.CameraDir = savedDir;
                camCtrl.CameraFov = savedFov;
            }
            if (hadCustomCtrl && customCtrl != null)
            {
                customCtrl.hideFrontUI = savedHideUi;
            }

            if (caught != null)
            {
                onError(caught);
                yield break;
            }

            onDone(new Dictionary<string, object>
            {
                { "ok", true },
                { "mode", mode },
                { "width", width },
                { "height", height },
                { "outputDir", outputDir },
                { "images", imageEntries },
                { "gridPath", gridPath }
            });
        }

        private static void WriteContactSheet(List<Texture2D> tiles, int tileW, int tileH, string outPath)
        {
            int count = tiles.Count;
            int cols = count <= 1 ? 1 : (count <= 4 ? 2 : Mathf.CeilToInt(Mathf.Sqrt(count)));
            int rows = Mathf.CeilToInt((float)count / cols);
            const int pad = 4;

            int gridW = cols * tileW + (cols + 1) * pad;
            int gridH = rows * tileH + (rows + 1) * pad;

            var grid = new Texture2D(gridW, gridH, TextureFormat.RGB24, false);
            try
            {
                var bg = new Color32(26, 28, 34, 255);
                var fill = new Color32[gridW * gridH];
                for (int i = 0; i < fill.Length; i++) fill[i] = bg;
                grid.SetPixels32(fill);

                for (int idx = 0; idx < count; idx++)
                {
                    int col = idx % cols;
                    int row = idx / cols;
                    // Unity Texture2D y=0 is bottom; place row 0 at top
                    int dstX = pad + col * (tileW + pad);
                    int dstY = gridH - pad - (row + 1) * tileH - row * pad;
                    Color[] pixels = tiles[idx].GetPixels(0, 0, tileW, tileH);
                    grid.SetPixels(dstX, dstY, tileW, tileH, pixels);
                }

                grid.Apply();
                File.WriteAllBytes(outPath, grid.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.Destroy(grid);
            }
        }

        private static Texture2D CaptureCameraToTexture(Camera cam, int width, int height, bool transparent)
        {
            RenderTexture prevActive = RenderTexture.active;
            RenderTexture prevTarget = cam.targetTexture;
            Rect prevRect = cam.rect;
            float prevAspect = cam.aspect;
            CameraClearFlags prevClearFlags = cam.clearFlags;
            Color prevBg = cam.backgroundColor;

            RenderTexture rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D tex = new Texture2D(width, height, transparent ? TextureFormat.RGBA32 : TextureFormat.RGB24, false);

            try
            {
                cam.targetTexture = rt;
                cam.rect = new Rect(0f, 0f, 1f, 1f);
                cam.aspect = (float)width / (float)height;
                if (transparent)
                {
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                }
                else if (cam.clearFlags == CameraClearFlags.Depth || cam.clearFlags == CameraClearFlags.Nothing)
                {
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.27f, 0.42f, 0.66f, 1f);
                }

                cam.Render();

                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                return tex;
            }
            catch
            {
                UnityEngine.Object.Destroy(tex);
                throw;
            }
            finally
            {
                cam.targetTexture = prevTarget;
                cam.rect = prevRect;
                cam.aspect = prevAspect;
                cam.ResetAspect();
                cam.clearFlags = prevClearFlags;
                cam.backgroundColor = prevBg;
                RenderTexture.active = prevActive;
                UnityEngine.Object.Destroy(rt);
            }
        }

        private static Camera ResolveRenderCamera()
        {
            CameraControl_Ver2 camCtrl = UnityEngine.Object.FindObjectOfType<CameraControl_Ver2>();
            if (camCtrl != null && camCtrl.thisCmaera != null)
            {
                return camCtrl.thisCmaera;
            }
            if (Camera.main != null) return Camera.main;
            Camera[] all = Camera.allCameras;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].enabled) return all[i];
            }
            return null;
        }

        private static Transform FindBone(ChaControl chaCtrl, string boneName)
        {
            if (chaCtrl == null || string.IsNullOrEmpty(boneName)) return null;
            Transform root = chaCtrl.objBodyBone != null ? chaCtrl.objBodyBone.transform : chaCtrl.transform;
            return FindTransformRecursive(root, boneName);
        }

        public static Transform FindTransformRecursive(Transform parent, string name)
        {
            if (parent == null) return null;
            if (string.Equals(parent.name, name, StringComparison.OrdinalIgnoreCase)) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform hit = FindTransformRecursive(parent.GetChild(i), name);
                if (hit != null) return hit;
            }
            return null;
        }

        private static void ApplyPreset(CameraControl_Ver2 camCtrl, ChaControl chaCtrl, string preset)
        {
            string p = preset.Trim().ToLowerInvariant();
            // Map v1 shorthand presets to unified mode + angle
            if (p == "face") p = "face_front";
            else if (p == "front") p = "bust_front";
            else if (p == "side_left") p = "face_side_left";
            else if (p == "side_right") p = "face_side_right";
            else if (p == "back") p = "bust_back";
            else if (p == "full_body" || p == "fullbody") p = "full_front";

            Vector3 rootPos = chaCtrl != null ? chaCtrl.transform.position : Vector3.zero;
            Transform headBone = FindBone(chaCtrl, "cf_j_head");
            Transform spineBone = FindBone(chaCtrl, "cf_j_spine03");
            Transform hipsBone = FindBone(chaCtrl, "cf_j_hips");

            Vector3 faceTarget = headBone != null
                ? new Vector3(headBone.position.x, headBone.position.y + 0.06f, headBone.position.z)
                : (chaCtrl != null && chaCtrl.objHead != null
                    ? new Vector3(rootPos.x, chaCtrl.objHead.transform.position.y + 0.08f, rootPos.z)
                    : new Vector3(rootPos.x, rootPos.y + 1.34f, rootPos.z));

            Vector3 bustTarget = spineBone != null
                ? new Vector3(spineBone.position.x, spineBone.position.y + 0.08f, spineBone.position.z)
                : new Vector3(rootPos.x, rootPos.y + 1.15f, rootPos.z);

            Vector3 fullTarget = hipsBone != null
                ? new Vector3(hipsBone.position.x, hipsBone.position.y - 0.10f, hipsBone.position.z)
                : new Vector3(rootPos.x, rootPos.y + 0.78f, rootPos.z);

            Vector3 target;
            float distance;
            float pitch = 0f;
            string angleKey;

            if (p.StartsWith("face_"))
            {
                target = faceTarget;
                distance = 0.86f;
                angleKey = p.Substring(5);
            }
            else if (p.StartsWith("bust_"))
            {
                target = bustTarget;
                distance = 1.65f;
                pitch = 2f;
                angleKey = p.Substring(5);
            }
            else if (p.StartsWith("full_"))
            {
                target = fullTarget;
                distance = 4.45f;
                pitch = 2f;
                angleKey = p.Substring(5);
            }
            else
            {
                throw new ArgumentException(
                    "Unknown camera preset '" + preset + "'. Expected face_*, bust_*, or full_* with front|34_left|34_right|side_left|side_right|back.");
            }

            float yaw;
            switch (angleKey)
            {
                case "front": yaw = 180f; break;
                case "34_left": yaw = 145f; break;
                case "34_right": yaw = 215f; break;
                case "side_left": yaw = 90f; break;
                case "side_right": yaw = 270f; break;
                case "back": yaw = 0f; break;
                default:
                    throw new ArgumentException("Unknown camera angle '" + angleKey + "' in preset '" + preset + "'.");
            }

            camCtrl.TargetPos = target;
            camCtrl.CameraAngle = new Vector3(pitch, yaw, 0f);
            camCtrl.CameraDir = new Vector3(0f, 0f, -distance);
            ForceCameraTransformSync(camCtrl);
        }
    }
}
