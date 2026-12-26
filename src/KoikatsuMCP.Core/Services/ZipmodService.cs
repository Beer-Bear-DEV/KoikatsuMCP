using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using KoikatsuMCP.Contracts;
using KoikatsuMCP.Core.Protocol;

namespace KoikatsuMCP.Core.Services
{
    /// <summary>
    /// Invokes bundled blender_tools/zipmod_builder.py and head_zipmod_builder.py on a background worker thread
    /// (never blocking Unity main thread) to build and validate Unity 5.6.2f1 Sideloader .zipmod packages.
    /// </summary>
    public sealed class ZipmodService
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private readonly IMcpHost _host;
        private readonly EnvironmentDetector _env;
        private readonly CharacterContext _context;
        private readonly MeshDeltaService _meshDeltaService;

        public ZipmodService(IMcpHost host, EnvironmentDetector env, CharacterContext context, MeshDeltaService meshDeltaService)
        {
            _host = host;
            _env = env;
            _context = context;
            _meshDeltaService = meshDeltaService;
        }

        public Dictionary<string, object> BuildZipmod(Dictionary<string, object> args)
        {
            string builderScript = ResolveToolScript("zipmod_builder.py");
            string pythonExe;
            string requirementsPath;
            EnsurePythonEnvironment(builderScript, "build_zipmod", out pythonExe, out requirementsPath);

            string partType = JsonArgs.GetString(args, "part_type", JsonArgs.GetString(args, "partType", string.Empty));
            int? partId = JsonArgs.GetNullableInt(args, "part_id") ?? JsonArgs.GetNullableInt(args, "partId");
            string displayName = JsonArgs.GetString(args, "display_name", JsonArgs.GetString(args, "displayName", string.Empty));
            string rawMeshPath = JsonArgs.GetString(args, "mesh_fbx_or_json", JsonArgs.GetString(args, "meshPath", string.Empty));
            string manifestGuid = JsonArgs.GetString(args, "manifest_guid", JsonArgs.GetString(args, "manifestGuid", string.Empty));
            string rawOutputPath = JsonArgs.GetString(args, "output_zipmod_path", JsonArgs.GetString(args, "outputZipmodPath", string.Empty));
            bool deployToMods = JsonArgs.GetBool(args, "deploy_to_mods", JsonArgs.GetBool(args, "deployToMods", false));
            bool overwrite = JsonArgs.GetBool(args, "overwrite", true);
            string parentBone = JsonArgs.GetString(args, "parent_bone", JsonArgs.GetString(args, "parentBone", string.Empty));
            string author = JsonArgs.GetString(args, "author", "KoikatsuMCP");
            string version = JsonArgs.GetString(args, "version", "1.0.0");

            if (string.IsNullOrEmpty(partType)) throw new ArgumentException("'part_type' is required.");
            if (!partId.HasValue) throw new ArgumentException("'part_id' is required.");
            if (string.IsNullOrEmpty(displayName)) throw new ArgumentException("'display_name' is required.");
            if (string.IsNullOrEmpty(rawMeshPath)) throw new ArgumentException("'mesh_fbx_or_json' is required.");
            if (string.IsNullOrEmpty(manifestGuid)) throw new ArgumentException("'manifest_guid' is required.");
            if (string.IsNullOrEmpty(rawOutputPath)) throw new ArgumentException("'output_zipmod_path' is required.");

            // Enforce PathGuard read/write sandbox and size/extension checks
            string meshPath = PathGuard.ResolveReadFile(_host, rawMeshPath, "preview", PathGuard.MeshExtensions, PathGuard.MaxMeshBytes);
            string outputPath = PathGuard.ResolveWriteFile(_host, rawOutputPath, "zipmod_out", PathGuard.ZipmodExtensions);
            object rawTextures = args.ContainsKey("texture_paths")
                ? args["texture_paths"]
                : (args.ContainsKey("texturePaths") ? args["texturePaths"] : null);
            object safeTextures = ValidateTexturePaths(rawTextures);

            string gameRoot = _host.GameRootDir;
            string modsDir = Path.Combine(gameRoot, "mods");

            if (deployToMods)
            {
                string deployTarget = PathGuard.ResolveModsDeployPath(modsDir, outputPath);
                if (!overwrite && File.Exists(deployTarget))
                {
                    throw new InvalidOperationException(
                        "Target .zipmod already exists in mods/ and overwrite=false: " + deployTarget);
                }
            }

            var spec = new Dictionary<string, object>
            {
                { "part_type", partType },
                { "part_id", partId.Value },
                { "display_name", displayName },
                { "mesh_path", meshPath },
                { "texture_paths", safeTextures },
                { "manifest_guid", manifestGuid },
                { "output_zipmod_path", outputPath },
                { "deploy_to_mods", deployToMods },
                { "overwrite", overwrite },
                { "parent_bone", parentBone },
                { "author", author },
                { "version", version },
                { "koikatsu_dir", gameRoot },
                { "mods_dir", modsDir },
                { "blender_exe", _env != null ? (_env.DetectedBlenderExe ?? string.Empty) : string.Empty }
            };

            string tempSpec = Path.Combine(Path.GetTempPath(), "kk_zipmod_spec_" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(tempSpec, MiniJson.Serialize(spec), Utf8NoBom);

            try
            {
                string pyArgs = "\"" + builderScript + "\" --spec \"" + tempSpec + "\"";
                return RunPythonJsonBuilder(pythonExe, pyArgs, "zipmod_builder.py", "build_zipmod", requirementsPath);
            }
            finally
            {
                try { if (File.Exists(tempSpec)) File.Delete(tempSpec); } catch { }
            }
        }

        private sealed class HeadBuildContextSnapshot
        {
            public int DonorHeadId;
            public string DonorMainAb;
            public Dictionary<string, object> DonorMeta;
            public Dictionary<string, object> LiveHeadDeltas;
        }

        public Dictionary<string, object> BuildHeadZipmod(Dictionary<string, object> args)
        {
            string builderScript = ResolveToolScript("head_zipmod_builder.py");
            string pythonExe;
            string requirementsPath;
            EnsurePythonEnvironment(builderScript, "build_head_zipmod", out pythonExe, out requirementsPath);

            int? headId = JsonArgs.GetNullableInt(args, "head_id") ?? JsonArgs.GetNullableInt(args, "headId");
            string displayName = JsonArgs.GetString(args, "display_name", JsonArgs.GetString(args, "displayName", string.Empty));
            string guid = JsonArgs.GetString(args, "guid", JsonArgs.GetString(args, "manifest_guid", JsonArgs.GetString(args, "manifestGuid", string.Empty)));
            int? explicitDonorHeadId = JsonArgs.GetNullableInt(args, "donor_head_id") ?? JsonArgs.GetNullableInt(args, "donorHeadId");
            string rawPresetPath = JsonArgs.GetString(args, "preset_path", JsonArgs.GetString(args, "presetPath", string.Empty));
            string rawOutputPath = JsonArgs.GetString(args, "output_zipmod_path", JsonArgs.GetString(args, "outputZipmodPath", string.Empty));
            bool deployToMods = JsonArgs.GetBool(args, "deploy_to_mods", JsonArgs.GetBool(args, "deployToMods", false));
            bool overwrite = JsonArgs.GetBool(args, "overwrite", true);
            string author = JsonArgs.GetString(args, "author", "KoikatsuMCP");
            string version = JsonArgs.GetString(args, "version", "1.0.0");

            if (!headId.HasValue) throw new ArgumentException("'head_id' is required (recommended >= 900).");
            if (string.IsNullOrEmpty(displayName) || displayName.Trim().Length == 0) throw new ArgumentException("'display_name' is required.");
            if (string.IsNullOrEmpty(guid) || guid.Trim().Length == 0) throw new ArgumentException("'guid' is required.");

            bool usePresetFile = !string.IsNullOrEmpty(rawPresetPath) && rawPresetPath.Trim().Length > 0;
            string resolvedPresetPath = usePresetFile
                ? PathGuard.ResolveReadFile(_host, rawPresetPath, "mesh_deltas", PathGuard.DeltaExtensions, PathGuard.MaxMeshBytes)
                : null;

            string defaultFileName = "head_" + headId.Value + "_" + PathGuard.SanitizeFileSegment(displayName, "custom_head", false) + ".zipmod";
            string targetOutputInput = !string.IsNullOrEmpty(rawOutputPath) && rawOutputPath.Trim().Length > 0
                ? rawOutputPath
                : defaultFileName;
            string outputPath = PathGuard.ResolveWriteFile(_host, targetOutputInput, "zipmod_out", PathGuard.ZipmodExtensions);

            string gameRoot = _host.GameRootDir;
            string modsDir = Path.Combine(gameRoot, "mods");

            if (deployToMods)
            {
                string deployTarget = PathGuard.ResolveModsDeployPath(modsDir, outputPath);
                if (!overwrite && File.Exists(deployTarget))
                {
                    throw new InvalidOperationException(
                        "Target .zipmod already exists in mods/ and overwrite=false: " + deployTarget);
                }
            }

            // Collect donor head info and active live head mesh deltas on Unity main thread
            HeadBuildContextSnapshot snap = _host.InvokeOnMainThread(() =>
            {
                ChaControl chaCtrl = _context.RequireActiveCharacter();
                int donorId = explicitDonorHeadId.HasValue
                    ? explicitDonorHeadId.Value
                    : (chaCtrl.fileFace != null ? chaCtrl.fileFace.headId : 0);

                var meta = new Dictionary<string, object>();
                string mainAb = string.Empty;
                if (chaCtrl.lstCtrl != null)
                {
                    ListInfoBase info = chaCtrl.lstCtrl.GetListInfo(ChaListDefine.CategoryNo.bo_head, donorId);
                    if (info != null)
                    {
                        mainAb = SafeListInfo(info, ChaListDefine.KeyType.MainAB);
                        meta["main_ab"] = mainAb;
                        meta["main_data"] = SafeListInfo(info, ChaListDefine.KeyType.MainData);
                        meta["shape_anime"] = SafeListInfo(info, ChaListDefine.KeyType.ShapeAnime);
                        meta["mat_data"] = SafeListInfo(info, ChaListDefine.KeyType.MatData);
                        meta["main_tex"] = SafeListInfo(info, ChaListDefine.KeyType.MainTex);
                        meta["color_mask_tex"] = SafeListInfo(info, ChaListDefine.KeyType.ColorMaskTex);
                        meta["thumb_ab"] = SafeListInfo(info, ChaListDefine.KeyType.ThumbAB);
                        meta["thumb_tex"] = SafeListInfo(info, ChaListDefine.KeyType.ThumbTex);
                    }
                }

                Dictionary<string, object> liveDeltas = !usePresetFile && _meshDeltaService != null
                    ? _meshDeltaService.ExportActiveHeadDeltasDense(chaCtrl)
                    : null;

                return new HeadBuildContextSnapshot
                {
                    DonorHeadId = donorId,
                    DonorMainAb = mainAb,
                    DonorMeta = meta,
                    LiveHeadDeltas = liveDeltas
                };
            }, 15000);

            if (!usePresetFile && (snap.LiveHeadDeltas == null || snap.LiveHeadDeltas.Count == 0))
            {
                throw new InvalidOperationException(
                    "No active head mesh deltas found on the active character. "
                    + "Apply vertex deltas to head meshes (e.g. cf_O_face, cf_O_tooth, cf_O_eyeline, cf_O_mayuge) first, "
                    + "or pass 'preset_path' pointing to a saved deltas/preset JSON file.");
            }

            string donorBundlePath = string.Empty;
            if (!string.IsNullOrEmpty(snap.DonorMainAb))
            {
                string candidate = Path.Combine(Path.Combine(gameRoot, "abdata"), snap.DonorMainAb.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                {
                    donorBundlePath = Path.GetFullPath(candidate);
                }
                else
                {
                    throw new FileNotFoundException(
                        "Donor head #" + snap.DonorHeadId + " bundle '" + snap.DonorMainAb + "' does not exist as a standalone file under abdata/ "
                        + "(it may be packaged inside a third-party .zipmod). Specify a vanilla donor_head_id (e.g. 0 for bo_head_00, 200 or 201 for bo_head_50).");
                }
            }

            string tempDeltasFile = null;
            string tempMetaFile = null;
            try
            {
                string deltasJsonArgPath = resolvedPresetPath;
                if (!usePresetFile)
                {
                    tempDeltasFile = Path.Combine(Path.GetTempPath(), "kk_head_deltas_" + Guid.NewGuid().ToString("N") + ".json");
                    File.WriteAllText(tempDeltasFile, MiniJson.Serialize(snap.LiveHeadDeltas), Utf8NoBom);
                    deltasJsonArgPath = tempDeltasFile;
                }

                var argBuilder = new StringBuilder();
                argBuilder.Append('"').Append(builderScript).Append('"');
                AppendArg(argBuilder, "--koikatsu-dir", gameRoot);
                if (!string.IsNullOrEmpty(donorBundlePath))
                {
                    AppendArg(argBuilder, "--donor-bundle", donorBundlePath);
                }
                AppendArg(argBuilder, "--donor-head-id", snap.DonorHeadId.ToString());
                AppendArg(argBuilder, "--deltas-json", deltasJsonArgPath);
                AppendArg(argBuilder, "--head-id", headId.Value.ToString());
                AppendArg(argBuilder, "--display-name", displayName.Trim());
                AppendArg(argBuilder, "--guid", guid.Trim());
                AppendArg(argBuilder, "--author", author);
                AppendArg(argBuilder, "--version", version);
                AppendArg(argBuilder, "--output-zipmod", outputPath);

                if (snap.DonorMeta != null && snap.DonorMeta.Count > 0)
                {
                    tempMetaFile = Path.Combine(Path.GetTempPath(), "kk_head_donor_meta_" + Guid.NewGuid().ToString("N") + ".json");
                    File.WriteAllText(tempMetaFile, MiniJson.Serialize(snap.DonorMeta), Utf8NoBom);
                    AppendArg(argBuilder, "--donor-meta-json", tempMetaFile);
                }

                if (deployToMods)
                {
                    argBuilder.Append(" --deploy-to-mods");
                    AppendArg(argBuilder, "--mods-dir", modsDir);
                    if (!overwrite) argBuilder.Append(" --no-overwrite");
                }

                Dictionary<string, object> result = RunPythonJsonBuilder(
                    pythonExe, argBuilder.ToString(), "head_zipmod_builder.py", "build_head_zipmod", requirementsPath);
                result["usedLiveDeltas"] = !usePresetFile;
                if (usePresetFile) result["presetPath"] = resolvedPresetPath;
                return result;
            }
            finally
            {
                try { if (!string.IsNullOrEmpty(tempDeltasFile) && File.Exists(tempDeltasFile)) File.Delete(tempDeltasFile); } catch { }
                try { if (!string.IsNullOrEmpty(tempMetaFile) && File.Exists(tempMetaFile)) File.Delete(tempMetaFile); } catch { }
            }
        }

        private void EnsurePythonEnvironment(string builderScript, string toolName, out string pythonExe, out string requirementsPath)
        {
            if (string.IsNullOrEmpty(builderScript) || !File.Exists(builderScript))
            {
                throw new FileNotFoundException(
                    "Builder script not found for " + toolName + ". Expected at '" + (builderScript ?? string.Empty) + "'.");
            }

            requirementsPath = Path.Combine(Path.GetDirectoryName(builderScript) ?? (_host.BlenderToolsDir ?? string.Empty), "requirements.txt");
            pythonExe = _env != null ? _env.DetectedPythonExe : string.Empty;
            if (string.IsNullOrEmpty(pythonExe) || !File.Exists(pythonExe))
            {
                throw new InvalidOperationException(
                    "Python 3 executable was not found (Microsoft Store WindowsApps stubs are ignored). "
                    + "Install Python 3.9+ or set [Blender] PythonExePath in BepInEx/config/com.koikatsu.mcp.cfg, "
                    + "then install dependencies: pip install -r \"" + requirementsPath + "\"");
            }
            if (_env != null && _env.PythonProbeCompleted && !_env.PythonZipmodReady)
            {
                throw new InvalidOperationException(
                    "Python zipmod dependencies (UnityPy / Pillow) are not ready for " + toolName + ". "
                    + "Run: pip install -r \"" + requirementsPath + "\"");
            }
        }

        private static Dictionary<string, object> RunPythonJsonBuilder(
            string pythonExe,
            string scriptAndArgs,
            string scriptLabel,
            string toolName,
            string requirementsPath)
        {
            bool isPyLauncher = string.Equals(Path.GetFileName(pythonExe), "py.exe", StringComparison.OrdinalIgnoreCase);
            string pyArgs = (isPyLauncher ? "-3 " : string.Empty) + scriptAndArgs;

            var stdoutSb = new StringBuilder();
            var stderrSb = new StringBuilder();
            var stdoutEof = new ManualResetEvent(false);
            var stderrEof = new ManualResetEvent(false);

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = pythonExe,
                    Arguments = pyArgs,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                int exitCode;
                using (var proc = new Process())
                {
                    proc.StartInfo = psi;
                    proc.OutputDataReceived += (sender, e) =>
                    {
                        if (e.Data == null)
                        {
                            try { stdoutEof.Set(); } catch { }
                        }
                        else
                        {
                            lock (stdoutSb)
                            {
                                stdoutSb.AppendLine(e.Data);
                            }
                        }
                    };
                    proc.ErrorDataReceived += (sender, e) =>
                    {
                        if (e.Data == null)
                        {
                            try { stderrEof.Set(); } catch { }
                        }
                        else
                        {
                            lock (stderrSb)
                            {
                                stderrSb.AppendLine(e.Data);
                            }
                        }
                    };

                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    if (!proc.WaitForExit(120000))
                    {
                        try { proc.Kill(); } catch { }
                        throw new TimeoutException(scriptLabel + " timed out after 120 seconds.");
                    }

                    stdoutEof.WaitOne(5000);
                    stderrEof.WaitOne(5000);
                    exitCode = proc.ExitCode;
                }

                string stdout;
                string stderr;
                lock (stdoutSb) { stdout = stdoutSb.ToString(); }
                lock (stderrSb) { stderr = stderrSb.ToString(); }

                if (exitCode != 0)
                {
                    string combinedErr = !string.IsNullOrEmpty(stderr) ? stderr.Trim() : stdout.Trim();
                    if (IsMissingPythonPackageError(combinedErr))
                    {
                        throw new InvalidOperationException(
                            "Missing required Python packages for " + toolName + " (UnityPy / Pillow). "
                            + "Run: pip install -r \"" + requirementsPath + "\"");
                    }
                    throw new InvalidOperationException(scriptLabel + " failed (exit " + exitCode + "): " + combinedErr);
                }

                string trimmed = (stdout ?? string.Empty).Trim();
                var parsed = JsonArgs.AsObject(MiniJson.Deserialize(trimmed));
                if (parsed == null)
                {
                    throw new InvalidOperationException("Unexpected non-JSON output from " + scriptLabel + ": " + trimmed);
                }
                return parsed;
            }
            finally
            {
                try { stdoutEof.Close(); } catch { }
                try { stderrEof.Close(); } catch { }
            }
        }

        private static void AppendArg(StringBuilder sb, string flag, string value)
        {
            string safeVal = (value ?? string.Empty).Replace("\"", "\\\"");
            sb.Append(' ').Append(flag).Append(" \"").Append(safeVal).Append('"');
        }

        private static string SafeListInfo(ListInfoBase info, ChaListDefine.KeyType key)
        {
            try
            {
                string val = info.GetInfo(key);
                return val != null && val != "0" ? val : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private object ValidateTexturePaths(object rawTextures)
        {
            if (rawTextures == null) return null;

            string singleStr = rawTextures as string;
            if (singleStr != null)
            {
                if (singleStr.Trim().Length == 0) return null;
                return PathGuard.ResolveReadFile(_host, singleStr, "preview", PathGuard.TextureExtensions, PathGuard.MaxTextureBytes);
            }

            var dict = JsonArgs.AsObject(rawTextures);
            if (dict != null)
            {
                var safeDict = new Dictionary<string, object>();
                foreach (var kv in dict)
                {
                    string val = kv.Value != null ? kv.Value.ToString() : string.Empty;
                    if (val.Trim().Length == 0) continue;
                    safeDict[kv.Key] = PathGuard.ResolveReadFile(_host, val, "preview", PathGuard.TextureExtensions, PathGuard.MaxTextureBytes);
                }
                return safeDict;
            }

            var list = JsonArgs.AsList(rawTextures);
            if (list != null)
            {
                var safeList = new List<object>();
                for (int i = 0; i < list.Count; i++)
                {
                    string val = list[i] != null ? list[i].ToString() : string.Empty;
                    if (val.Trim().Length == 0) continue;
                    safeList.Add(PathGuard.ResolveReadFile(_host, val, "preview", PathGuard.TextureExtensions, PathGuard.MaxTextureBytes));
                }
                return safeList;
            }

            return null;
        }

        private static bool IsMissingPythonPackageError(string err)
        {
            if (string.IsNullOrEmpty(err)) return false;
            bool isImportErr = err.IndexOf("ModuleNotFoundError", StringComparison.OrdinalIgnoreCase) >= 0
                               || err.IndexOf("ImportError", StringComparison.OrdinalIgnoreCase) >= 0
                               || err.IndexOf("MISSING_DEPENDENCY", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isImportErr) return false;
            return err.IndexOf("UnityPy", StringComparison.OrdinalIgnoreCase) >= 0
                   || err.IndexOf("PIL", StringComparison.OrdinalIgnoreCase) >= 0
                   || err.IndexOf("Pillow", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private string ResolveToolScript(string scriptName)
        {
            string bundled = !string.IsNullOrEmpty(_host.BlenderToolsDir)
                ? Path.Combine(_host.BlenderToolsDir, scriptName)
                : string.Empty;
            string userOverride = Path.Combine(Path.Combine(_host.UserDataMcpDir, "scripts"), scriptName);

            if (!string.IsNullOrEmpty(bundled) && File.Exists(bundled))
            {
                return bundled;
            }
            if (File.Exists(userOverride))
            {
                return userOverride;
            }
            return bundled;
        }
    }
}
