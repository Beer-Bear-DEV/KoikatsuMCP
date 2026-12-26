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
    /// Invokes bundled blender_tools/zipmod_builder.py on a background worker thread (never blocking Unity main thread)
    /// to build and validate Unity 5.6.2f1 Sideloader .zipmod packages.
    /// </summary>
    public sealed class ZipmodService
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
        private readonly IMcpHost _host;
        private readonly EnvironmentDetector _env;

        public ZipmodService(IMcpHost host, EnvironmentDetector env)
        {
            _host = host;
            _env = env;
        }

        public Dictionary<string, object> BuildZipmod(Dictionary<string, object> args)
        {
            string builderScript = ResolveBuilderScript();
            if (string.IsNullOrEmpty(builderScript) || !File.Exists(builderScript))
            {
                string primary = Path.Combine(_host.BlenderToolsDir ?? string.Empty, "zipmod_builder.py");
                string fallback = Path.Combine(Path.Combine(_host.UserDataMcpDir, "scripts"), "zipmod_builder.py");
                throw new FileNotFoundException(
                    "zipmod_builder.py not found. Expected at '" + primary + "' or '" + fallback + "'.");
            }

            string requirementsPath = Path.Combine(Path.GetDirectoryName(builderScript) ?? (_host.BlenderToolsDir ?? string.Empty), "requirements.txt");
            string pythonExe = _env != null ? _env.DetectedPythonExe : string.Empty;
            if (string.IsNullOrEmpty(pythonExe) || !File.Exists(pythonExe))
            {
                throw new InvalidOperationException(
                    "Python 3 executable was not found (Microsoft Store WindowsApps stubs are ignored). "
                    + "Install Python 3.9+ or set [Blender] PythonExePath in BepInEx/config/com.koikatsu.mcp.cfg, "
                    + "then install dependencies: pip install -r \"" + requirementsPath + "\"");
            }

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

            bool isPyLauncher = string.Equals(Path.GetFileName(pythonExe), "py.exe", StringComparison.OrdinalIgnoreCase);
            string pyArgs = (isPyLauncher ? "-3 " : string.Empty)
                + "\"" + builderScript + "\" --spec \"" + tempSpec + "\"";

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
                        throw new TimeoutException("zipmod_builder.py timed out after 120 seconds.");
                    }

                    // Drain remaining buffered async output lines cleanly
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
                            "Missing required Python packages for build_zipmod (UnityPy / Pillow). "
                            + "Run: pip install -r \"" + requirementsPath + "\"");
                    }
                    throw new InvalidOperationException("zipmod_builder.py failed (exit " + exitCode + "): " + combinedErr);
                }

                string trimmed = (stdout ?? string.Empty).Trim();
                var parsed = JsonArgs.AsObject(MiniJson.Deserialize(trimmed));
                if (parsed == null)
                {
                    throw new InvalidOperationException("Unexpected non-JSON output from zipmod_builder.py: " + trimmed);
                }
                return parsed;
            }
            finally
            {
                try { stdoutEof.Close(); } catch { }
                try { stderrEof.Close(); } catch { }
                try { if (File.Exists(tempSpec)) File.Delete(tempSpec); } catch { }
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

        private string ResolveBuilderScript()
        {
            string bundled = !string.IsNullOrEmpty(_host.BlenderToolsDir)
                ? Path.Combine(_host.BlenderToolsDir, "zipmod_builder.py")
                : string.Empty;
            string userOverride = Path.Combine(Path.Combine(_host.UserDataMcpDir, "scripts"), "zipmod_builder.py");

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
