using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using KoikatsuMCP.Contracts;
using Microsoft.Win32;

namespace KoikatsuMCP.Core.Services
{
    /// <summary>
    /// Detects local Blender and Python executables offline (zero network calls, zero UI popups)
    /// and probes UnityPy/Pillow availability on a background thread so the Unity main thread never blocks.
    /// </summary>
    public sealed class EnvironmentDetector
    {
        private readonly IMcpHost _host;
        private readonly string _detectedBlenderExe;
        private readonly string _detectedPythonExe;
        private volatile bool _pythonProbeCompleted;
        private volatile bool _pythonZipmodReady;

        public EnvironmentDetector(IMcpHost host)
        {
            _host = host;
            _detectedBlenderExe = DetectBlenderExe(host);
            _detectedPythonExe = DetectPythonExe(host);
            _pythonZipmodReady = CheckSitePackagesHeuristic(_detectedPythonExe);

            if (!string.IsNullOrEmpty(_detectedPythonExe))
            {
                ThreadPool.QueueUserWorkItem(RunPythonZipmodProbe);
            }
            else
            {
                _pythonProbeCompleted = true;
                _pythonZipmodReady = false;
            }
        }

        public string DetectedBlenderExe { get { return _detectedBlenderExe; } }
        public string DetectedPythonExe { get { return _detectedPythonExe; } }
        public bool PythonZipmodReady { get { return _pythonZipmodReady; } }
        public bool PythonProbeCompleted { get { return _pythonProbeCompleted; } }

        public Dictionary<string, object> BuildBlenderToolsMetadata()
        {
            string dir = _host.BlenderToolsDir ?? string.Empty;
            string importRef = Path.Combine(dir, "import_kk_reference.py");
            string exportPart = Path.Combine(dir, "export_kk_part.py");
            string zipmodBuilder = Path.Combine(dir, "zipmod_builder.py");
            string headZipmodBuilder = Path.Combine(dir, "head_zipmod_builder.py");
            string reqTxt = Path.Combine(dir, "requirements.txt");

            bool exists = !string.IsNullOrEmpty(dir)
                          && Directory.Exists(dir)
                          && File.Exists(importRef)
                          && File.Exists(exportPart)
                          && File.Exists(zipmodBuilder)
                          && File.Exists(headZipmodBuilder);

            return new Dictionary<string, object>
            {
                { "importReference", importRef },
                { "exportPart", exportPart },
                { "zipmodBuilder", zipmodBuilder },
                { "headZipmodBuilder", headZipmodBuilder },
                { "requirementsTxt", reqTxt },
                { "exists", exists }
            };
        }

        public static bool IsWindowsAppsPythonStub(string path)
        {
            if (string.IsNullOrEmpty(path)) return true;
            try
            {
                string full = Path.GetFullPath(path);
                if (full.IndexOf("\\Microsoft\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localAppData))
                {
                    string stubDir = Path.Combine(localAppData, Path.Combine("Microsoft", "WindowsApps"));
                    if (PathGuard.IsUnderRoot(full, stubDir))
                    {
                        return true;
                    }
                }
                // App execution aliases in WindowsApps also appear as 0-byte reparse points
                var fi = new FileInfo(full);
                if (!fi.Exists || fi.Length == 0)
                {
                    return true;
                }
            }
            catch
            {
                return true;
            }
            return false;
        }

        private void RunPythonZipmodProbe(object state)
        {
            try
            {
                string py = _detectedPythonExe;
                if (string.IsNullOrEmpty(py) || !File.Exists(py))
                {
                    _pythonZipmodReady = false;
                    return;
                }

                bool isPyLauncher = string.Equals(Path.GetFileName(py), "py.exe", StringComparison.OrdinalIgnoreCase);
                var psi = new ProcessStartInfo
                {
                    FileName = py,
                    Arguments = (isPyLauncher ? "-3 " : string.Empty) + "-c \"import UnityPy, PIL\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using (var proc = new Process())
                {
                    proc.StartInfo = psi;
                    proc.OutputDataReceived += delegate { };
                    proc.ErrorDataReceived += delegate { };
                    proc.Start();
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();
                    if (proc.WaitForExit(8000))
                    {
                        _pythonZipmodReady = proc.ExitCode == 0;
                    }
                    else
                    {
                        try { proc.Kill(); } catch { }
                    }
                }
            }
            catch
            {
                _pythonZipmodReady = false;
            }
            finally
            {
                _pythonProbeCompleted = true;
            }
        }

        private static bool CheckSitePackagesHeuristic(string pythonExe)
        {
            if (string.IsNullOrEmpty(pythonExe) || !File.Exists(pythonExe)) return false;
            try
            {
                string pyDir = Path.GetDirectoryName(pythonExe);
                if (string.IsNullOrEmpty(pyDir)) return false;
                // Handle both standard Python root (python.exe -> Lib/site-packages) and venv (Scripts/python.exe -> ../Lib/site-packages)
                string[] siteCandidates = new[]
                {
                    Path.Combine(pyDir, Path.Combine("Lib", "site-packages")),
                    Path.Combine(Path.GetFullPath(Path.Combine(pyDir, "..")), Path.Combine("Lib", "site-packages"))
                };
                for (int i = 0; i < siteCandidates.Length; i++)
                {
                    string sp = siteCandidates[i];
                    if (Directory.Exists(Path.Combine(sp, "UnityPy")) && Directory.Exists(Path.Combine(sp, "PIL")))
                    {
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static string DetectBlenderExe(IMcpHost host)
        {
            // 1. Explicit config override
            if (host != null && !string.IsNullOrEmpty(host.ConfiguredBlenderExe))
            {
                try
                {
                    string configured = Path.GetFullPath(host.ConfiguredBlenderExe);
                    if (File.Exists(configured)) return configured;
                }
                catch { }
            }

            // 2. PATH search
            string fromPath = FindExecutableOnPath("blender.exe", false);
            if (!string.IsNullOrEmpty(fromPath))
            {
                return fromPath;
            }

            // 3. Program Files + Windows Registry (newest version first)
            var candidates = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string[] roots = new[]
            {
                @"C:\Program Files\Blender Foundation",
                Environment.GetEnvironmentVariable("ProgramW6432") != null
                    ? Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432"), "Blender Foundation")
                    : string.Empty
            };

            for (int r = 0; r < roots.Length; r++)
            {
                if (string.IsNullOrEmpty(roots[r]) || !Directory.Exists(roots[r])) continue;
                try
                {
                    foreach (string sub in Directory.GetDirectories(roots[r], "Blender*"))
                    {
                        string exe = Path.Combine(sub, "blender.exe");
                        if (File.Exists(exe))
                        {
                            string full = Path.GetFullPath(exe);
                            if (seen.Add(full)) candidates.Add(full);
                        }
                    }
                }
                catch { }
            }

            CollectBlenderCandidatesFromRegistry(candidates, seen);

            if (candidates.Count == 0) return string.Empty;

            candidates.Sort((a, b) => CompareBlenderVersionDesc(a, b));
            return candidates[0];
        }

        private static void CollectBlenderCandidatesFromRegistry(List<string> candidates, HashSet<string> seen)
        {
            RegistryKey[] uninstallRoots = new[]
            {
                Registry.LocalMachine,
                Registry.CurrentUser
            };
            string[] subPaths = new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };

            for (int r = 0; r < uninstallRoots.Length; r++)
            {
                for (int p = 0; p < subPaths.Length; p++)
                {
                    try
                    {
                        using (RegistryKey key = uninstallRoots[r].OpenSubKey(subPaths[p]))
                        {
                            if (key == null) continue;
                            foreach (string subName in key.GetSubKeyNames())
                            {
                                try
                                {
                                    using (RegistryKey appKey = key.OpenSubKey(subName))
                                    {
                                        if (appKey == null) continue;
                                        string display = appKey.GetValue("DisplayName") as string;
                                        if (string.IsNullOrEmpty(display) || display.IndexOf("Blender", StringComparison.OrdinalIgnoreCase) < 0)
                                        {
                                            continue;
                                        }
                                        string installLoc = appKey.GetValue("InstallLocation") as string;
                                        if (!string.IsNullOrEmpty(installLoc))
                                        {
                                            string exe = Path.Combine(installLoc.Trim().Trim('"'), "blender.exe");
                                            if (File.Exists(exe))
                                            {
                                                string full = Path.GetFullPath(exe);
                                                if (seen.Add(full)) candidates.Add(full);
                                            }
                                        }
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }

            // Also check .blend file shell command association
            try
            {
                using (RegistryKey cmdKey = Registry.ClassesRoot.OpenSubKey(@"blendfile\shell\open\command"))
                {
                    string cmd = cmdKey != null ? cmdKey.GetValue(null) as string : null;
                    string exe = ExtractExeFromShellCommand(cmd);
                    if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                    {
                        string full = Path.GetFullPath(exe);
                        if (seen.Add(full)) candidates.Add(full);
                    }
                }
            }
            catch { }
        }

        private static string ExtractExeFromShellCommand(string cmd)
        {
            if (string.IsNullOrEmpty(cmd)) return null;
            string s = cmd.Trim();
            if (s.StartsWith("\"", StringComparison.Ordinal))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1) return s.Substring(1, end - 1);
            }
            int idx = s.IndexOf("blender.exe", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                return s.Substring(0, idx + "blender.exe".Length).Trim('"');
            }
            return null;
        }

        private static int CompareBlenderVersionDesc(string pathA, string pathB)
        {
            Version va = ParseBlenderVersion(pathA);
            Version vb = ParseBlenderVersion(pathB);
            int cmp = vb.CompareTo(va);
            if (cmp != 0) return cmp;
            return string.Compare(pathB, pathA, StringComparison.OrdinalIgnoreCase);
        }

        private static Version ParseBlenderVersion(string exePath)
        {
            try
            {
                string dirName = Path.GetFileName(Path.GetDirectoryName(exePath) ?? string.Empty) ?? string.Empty;
                var sb = new StringBuilder();
                for (int i = 0; i < dirName.Length; i++)
                {
                    char c = dirName[i];
                    if ((c >= '0' && c <= '9') || c == '.') sb.Append(c);
                    else if (sb.Length > 0) break;
                }
                string verStr = sb.ToString().Trim('.');
                if (!string.IsNullOrEmpty(verStr))
                {
                    string[] segs = verStr.Split('.');
                    int major = segs.Length > 0 ? ParseIntSafe(segs[0]) : 0;
                    int minor = segs.Length > 1 ? ParseIntSafe(segs[1]) : 0;
                    int build = segs.Length > 2 ? ParseIntSafe(segs[2]) : 0;
                    return new Version(major, minor, build);
                }
            }
            catch { }

            try
            {
                FileVersionInfo fvi = FileVersionInfo.GetVersionInfo(exePath);
                return new Version(fvi.FileMajorPart, fvi.FileMinorPart, fvi.FileBuildPart);
            }
            catch
            {
                return new Version(0, 0, 0);
            }
        }

        private static int ParseIntSafe(string s)
        {
            int n;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        private static string DetectPythonExe(IMcpHost host)
        {
            // 1. Explicit config override
            if (host != null && !string.IsNullOrEmpty(host.ConfiguredPythonExe))
            {
                try
                {
                    string configured = Path.GetFullPath(host.ConfiguredPythonExe);
                    if (File.Exists(configured) && !IsWindowsAppsPythonStub(configured))
                    {
                        return configured;
                    }
                }
                catch { }
            }

            // 2. Local virtual environment inside bundled blender_tools
            if (host != null && !string.IsNullOrEmpty(host.BlenderToolsDir))
            {
                string venvPy = Path.Combine(host.BlenderToolsDir, Path.Combine(".venv", Path.Combine("Scripts", "python.exe")));
                if (File.Exists(venvPy) && !IsWindowsAppsPythonStub(venvPy))
                {
                    return Path.GetFullPath(venvPy);
                }
            }

            // 3. Real python.exe on PATH (excluding Microsoft Store WindowsApps stub)
            string pyOnPath = FindExecutableOnPath("python.exe", true);
            if (!string.IsNullOrEmpty(pyOnPath))
            {
                return pyOnPath;
            }

            // 4. Python Launcher py.exe on PATH
            string pyLauncher = FindExecutableOnPath("py.exe", true);
            if (!string.IsNullOrEmpty(pyLauncher))
            {
                return pyLauncher;
            }

            return string.Empty;
        }

        private static string FindExecutableOnPath(string exeName, bool excludeWindowsAppsStub)
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            string[] dirs = pathEnv.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < dirs.Length; i++)
            {
                string dir = dirs[i].Trim().Trim('"');
                if (dir.Length == 0) continue;
                try
                {
                    string candidate = Path.Combine(dir, exeName);
                    if (!File.Exists(candidate)) continue;
                    if (excludeWindowsAppsStub && IsWindowsAppsPythonStub(candidate)) continue;
                    return Path.GetFullPath(candidate);
                }
                catch { }
            }
            return string.Empty;
        }
    }
}
