using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using KoikatsuMCP.Contracts;

namespace KoikatsuMCP.Core.Services
{
    /// <summary>
    /// Centralized filesystem sandbox guard enforcing write isolation under UserData/mcp,
    /// allowlisted read roots, extension/size limits, and Windows reserved device name sanitization.
    /// </summary>
    public static class PathGuard
    {
        public const long MaxTextureBytes = 32L * 1024L * 1024L;
        public const long MaxMeshBytes = 64L * 1024L * 1024L;

        public static readonly string[] PngExtensions = new[] { ".png" };
        public static readonly string[] TextureExtensions = new[] { ".png", ".jpg", ".jpeg" };
        public static readonly string[] PreviewMeshExtensions = new[] { ".json", ".obj" };
        public static readonly string[] MeshExtensions = new[] { ".json", ".obj", ".fbx" };
        public static readonly string[] DeltaExtensions = new[] { ".json" };
        public static readonly string[] ZipmodExtensions = new[] { ".zipmod" };

        private static readonly HashSet<string> WindowsReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        public static string NormalizeAndCheckUnderRoot(string path, string allowedRoot)
        {
            if (string.IsNullOrEmpty(path) || path.Trim().Length == 0)
            {
                throw new ArgumentException("Path must not be empty.");
            }
            if (path.IndexOf('\0') >= 0)
            {
                throw new ArgumentException("Path contains invalid null character.");
            }
            if (string.IsNullOrEmpty(allowedRoot) || allowedRoot.Trim().Length == 0)
            {
                throw new InvalidOperationException("Allowed root directory is not configured.");
            }

            string fullPath = Path.GetFullPath(path);
            string fullRoot = NormalizeRootPath(allowedRoot);

            if (!IsPathUnderNormalizedRoot(fullPath, fullRoot))
            {
                throw new UnauthorizedAccessException("Path '" + path + "' resolves outside allowed root '" + fullRoot + "'.");
            }
            return fullPath;
        }

        public static bool IsUnderRoot(string fullPath, string allowedRoot)
        {
            if (string.IsNullOrEmpty(fullPath) || string.IsNullOrEmpty(allowedRoot)) return false;
            try
            {
                string normPath = Path.GetFullPath(fullPath);
                string normRoot = NormalizeRootPath(allowedRoot);
                return IsPathUnderNormalizedRoot(normPath, normRoot);
            }
            catch
            {
                return false;
            }
        }

        public static string ResolveWriteDirectory(IMcpHost host, string rawDir, string defaultSubDir, string defaultLeafName)
        {
            string mcpRoot = NormalizeRootPath(host.UserDataMcpDir);
            string baseDir = string.IsNullOrEmpty(defaultSubDir) ? mcpRoot : Path.Combine(mcpRoot, defaultSubDir);

            string target;
            if (string.IsNullOrEmpty(rawDir) || rawDir.Trim().Length == 0)
            {
                target = Path.Combine(baseDir, defaultLeafName);
            }
            else
            {
                string trimmed = rawDir.Trim();
                if (trimmed.IndexOf('\0') >= 0) throw new ArgumentException("Output directory contains invalid null character.");
                target = Path.IsPathRooted(trimmed) ? trimmed : Path.Combine(baseDir, trimmed);
            }

            string full = NormalizeAndCheckUnderRoot(target, mcpRoot);
            ValidateNoReservedSegments(full, mcpRoot);
            return full;
        }

        public static string ResolveWriteFile(IMcpHost host, string rawPath, string defaultSubDir, string[] allowedExtensions)
        {
            if (string.IsNullOrEmpty(rawPath) || rawPath.Trim().Length == 0)
            {
                throw new ArgumentException("Output file path is required.");
            }
            string trimmed = rawPath.Trim();
            if (trimmed.IndexOf('\0') >= 0)
            {
                throw new ArgumentException("Output file path contains invalid null character.");
            }

            string mcpRoot = NormalizeRootPath(host.UserDataMcpDir);
            string baseDir = string.IsNullOrEmpty(defaultSubDir) ? mcpRoot : Path.Combine(mcpRoot, defaultSubDir);
            string candidate = Path.IsPathRooted(trimmed) ? trimmed : Path.Combine(baseDir, trimmed);

            string full = NormalizeAndCheckUnderRoot(candidate, mcpRoot);
            ValidateNoReservedSegments(full, mcpRoot);
            ValidateExtension(full, allowedExtensions);
            return full;
        }

        public static string ResolveReadFile(
            IMcpHost host,
            string rawPath,
            string defaultSubDir,
            string[] allowedExtensions,
            long maxBytes)
        {
            if (string.IsNullOrEmpty(rawPath) || rawPath.Trim().Length == 0)
            {
                throw new ArgumentException("Input file path is required.");
            }
            string trimmed = rawPath.Trim();
            if (trimmed.IndexOf('\0') >= 0)
            {
                throw new ArgumentException("Input file path contains invalid null character.");
            }

            string mcpRoot = NormalizeRootPath(host.UserDataMcpDir);
            string baseDir = string.IsNullOrEmpty(defaultSubDir) ? mcpRoot : Path.Combine(mcpRoot, defaultSubDir);
            string full = Path.GetFullPath(Path.IsPathRooted(trimmed) ? trimmed : Path.Combine(baseDir, trimmed));

            if (!host.AllowExternalReadPaths)
            {
                bool allowed = IsPathUnderNormalizedRoot(full, mcpRoot);
                if (!allowed)
                {
                    List<string> extraRoots = ParseAllowedRoots(host.AdditionalAllowedRoots);
                    for (int i = 0; i < extraRoots.Count; i++)
                    {
                        if (IsPathUnderNormalizedRoot(full, extraRoots[i]))
                        {
                            allowed = true;
                            break;
                        }
                    }
                }

                if (!allowed)
                {
                    throw new UnauthorizedAccessException(
                        "Read path '" + rawPath + "' is outside allowed roots (UserData/mcp). "
                        + "Place the file under UserData/mcp, add its directory to [Security] AdditionalAllowedRoots, "
                        + "or enable [Security] AllowExternalReadPaths in BepInEx/config/com.koikatsu.mcp.cfg.");
                }
            }

            ValidateExtension(full, allowedExtensions);

            if (!File.Exists(full))
            {
                throw new FileNotFoundException("File not found: " + full);
            }

            if (maxBytes > 0)
            {
                var fi = new FileInfo(full);
                if (fi.Length > maxBytes)
                {
                    throw new ArgumentException(
                        "File exceeds maximum allowed size (" + (maxBytes / (1024L * 1024L)) + " MB): " + full);
                }
            }

            return full;
        }

        public static string ResolveModsDeployPath(string modsDir, string outputZipmodPath)
        {
            if (string.IsNullOrEmpty(modsDir) || modsDir.Trim().Length == 0)
            {
                throw new InvalidOperationException("Mods directory path is not configured.");
            }
            string fileName = Path.GetFileName(outputZipmodPath ?? string.Empty);
            if (string.IsNullOrEmpty(fileName) || fileName.IndexOfAny(new[] { '\\', '/', ':', '\0' }) >= 0)
            {
                throw new ArgumentException("Invalid .zipmod file name for mods deployment: " + (outputZipmodPath ?? "<null>"));
            }
            ValidateExtension(fileName, ZipmodExtensions);
            if (IsReservedWindowsDeviceName(fileName))
            {
                throw new ArgumentException("Invalid reserved Windows file name for mods deployment: " + fileName);
            }

            string normMods = NormalizeRootPath(modsDir);
            string fullDest = Path.GetFullPath(Path.Combine(normMods, fileName));
            string destDir = NormalizeRootPath(Path.GetDirectoryName(fullDest));
            if (!string.Equals(destDir, normMods, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("Deployment must target the top-level mods/ directory directly.");
            }
            return fullDest;
        }

        public static string SanitizeFileSegment(string raw, string fallback, bool allowDots)
        {
            var sb = new StringBuilder();
            string src = (raw ?? string.Empty).Trim();
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                    (c >= '0' && c <= '9') || c == '_' || c == '-' || (allowDots && c == '.'))
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }

            string s = allowDots ? sb.ToString().Trim('.') : sb.ToString();
            if (string.IsNullOrEmpty(s))
            {
                s = string.IsNullOrEmpty(fallback) ? "item" : fallback;
            }

            if (IsReservedWindowsDeviceName(s))
            {
                s = "_" + s;
            }
            return s;
        }

        public static bool IsReservedWindowsDeviceName(string segment)
        {
            if (string.IsNullOrEmpty(segment)) return false;
            string trimmed = segment.Trim().TrimEnd('.');
            if (trimmed.Length == 0) return false;
            int dotIdx = trimmed.IndexOf('.');
            string baseName = dotIdx >= 0 ? trimmed.Substring(0, dotIdx) : trimmed;
            return WindowsReservedNames.Contains(baseName);
        }

        private static string NormalizeRootPath(string root)
        {
            string full = Path.GetFullPath(root);
            string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            // Preserve drive root like "C:\"
            if (trimmed.Length == 2 && trimmed[1] == ':')
            {
                return trimmed + Path.DirectorySeparatorChar;
            }
            return trimmed;
        }

        private static bool IsPathUnderNormalizedRoot(string fullPath, string normalizedRoot)
        {
            if (string.Equals(fullPath, normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            string rootWithSep = normalizedRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? normalizedRoot
                : normalizedRoot + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase);
        }

        private static void ValidateExtension(string path, string[] allowedExtensions)
        {
            if (allowedExtensions == null || allowedExtensions.Length == 0) return;
            string ext = Path.GetExtension(path) ?? string.Empty;
            for (int i = 0; i < allowedExtensions.Length; i++)
            {
                if (string.Equals(ext, allowedExtensions[i], StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            throw new ArgumentException(
                "Disallowed file extension '" + ext + "' for '" + Path.GetFileName(path)
                + "'. Allowed: " + string.Join(", ", allowedExtensions));
        }

        private static void ValidateNoReservedSegments(string fullPath, string normalizedRoot)
        {
            if (string.Equals(fullPath, normalizedRoot, StringComparison.OrdinalIgnoreCase)) return;
            string rel = fullPath.Length > normalizedRoot.Length
                ? fullPath.Substring(normalizedRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                : string.Empty;
            if (rel.Length == 0) return;
            string[] parts = rel.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                if (IsReservedWindowsDeviceName(parts[i]))
                {
                    throw new ArgumentException("Path contains a reserved Windows device name: '" + parts[i] + "'.");
                }
            }
        }

        private static List<string> ParseAllowedRoots(string raw)
        {
            var roots = new List<string>();
            if (string.IsNullOrEmpty(raw)) return roots;
            string[] parts = raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string item = parts[i].Trim();
                if (item.Length == 0) continue;
                try
                {
                    roots.Add(NormalizeRootPath(item));
                }
                catch { }
            }
            return roots;
        }
    }
}
