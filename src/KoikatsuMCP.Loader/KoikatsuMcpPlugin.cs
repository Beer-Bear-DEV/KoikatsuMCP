using System;
using System.IO;
using System.Reflection;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using KoikatsuMCP.Contracts;
using UnityEngine;

namespace KoikatsuMCP.Loader
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersionConst)]
    [BepInDependency("marco.kkapi", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.deathweasel.bepinex.materialeditor", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("KKABMX.Core", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.deathweasel.bepinex.hairaccessorycustomizer", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class KoikatsuMcpPlugin : BaseUnityPlugin, IMcpHost
    {
        public const string PluginGuid = "com.koikatsu.mcp";
        public const string PluginName = "KoikatsuMCP";
        public const string PluginVersionConst = "2.0.0";

        private ConfigEntry<string> _cfgBindAddress;
        private ConfigEntry<int> _cfgPort;
        private ConfigEntry<bool> _cfgAutoStart;
        private ConfigEntry<int> _cfgMainThreadTimeoutMs;
        private ConfigEntry<bool> _cfgRunInBackground;
        private ConfigEntry<bool> _cfgEnableHotReload;
        private ConfigEntry<KeyCode> _cfgHotReloadHotkey;
        private ConfigEntry<string> _cfgCoreDllPath;

        private ConfigEntry<string> _cfgAllowedOrigins;
        private ConfigEntry<bool> _cfgAllowNonLoopbackBind;
        private ConfigEntry<string> _cfgAdditionalAllowedRoots;
        private ConfigEntry<bool> _cfgAllowExternalReadPaths;

        private ConfigEntry<string> _cfgBlenderExePath;
        private ConfigEntry<string> _cfgPythonExePath;

        private ConfigEntry<bool> _cfgEnableFileLog;
        private ConfigEntry<string> _cfgLogLevel;

        private MainThreadDispatcher _dispatcher;
        private TcpHttpServer _httpServer;
        private readonly object _coreLock = new object();
        private readonly object _logLock = new object();
        private IKoikatsuMcpCore _activeCore;
        private int _coreLoadCount;
        private int _shutdownExecuted;
        private string _resolvedCorePath;
        private string _userDataMcpDir;
        private string _pluginDir;
        private string _gameRootDir;
        private string _blenderToolsDir;
        private string _logsDir;

        public string PluginVersion { get { return PluginVersionConst; } }
        public string BindAddress
        {
            get
            {
                if (_httpServer != null && !string.IsNullOrEmpty(_httpServer.EffectiveBindAddress))
                {
                    return _httpServer.EffectiveBindAddress;
                }
                return _cfgBindAddress != null ? _cfgBindAddress.Value : "127.0.0.1";
            }
        }
        public int Port { get { return _cfgPort != null ? _cfgPort.Value : 8765; } }
        public int CoreLoadCount { get { return _coreLoadCount; } }
        public string CoreDllPath { get { return _resolvedCorePath; } }
        public string UserDataMcpDir { get { return _userDataMcpDir; } }
        public string PluginDir { get { return _pluginDir; } }
        public string GameRootDir { get { return _gameRootDir; } }
        public string BlenderToolsDir { get { return _blenderToolsDir; } }
        public bool IsHotReloadEnabled { get { return _cfgEnableHotReload != null && _cfgEnableHotReload.Value; } }
        public string ConfiguredBlenderExe { get { return _cfgBlenderExePath != null && _cfgBlenderExePath.Value != null ? _cfgBlenderExePath.Value.Trim() : string.Empty; } }
        public string ConfiguredPythonExe { get { return _cfgPythonExePath != null && _cfgPythonExePath.Value != null ? _cfgPythonExePath.Value.Trim() : string.Empty; } }
        public string AdditionalAllowedRoots { get { return _cfgAdditionalAllowedRoots != null && _cfgAdditionalAllowedRoots.Value != null ? _cfgAdditionalAllowedRoots.Value : string.Empty; } }
        public bool AllowExternalReadPaths { get { return _cfgAllowExternalReadPaths != null && _cfgAllowExternalReadPaths.Value; } }

        public bool RunInBackground
        {
            get { return Application.runInBackground; }
            set
            {
                Application.runInBackground = value;
                if (_cfgRunInBackground != null && _cfgRunInBackground.Value != value)
                {
                    _cfgRunInBackground.Value = value;
                }
            }
        }

        private void Awake()
        {
            _dispatcher = new MainThreadDispatcher(Thread.CurrentThread.ManagedThreadId);

            // Preserve compatibility with existing com.koikatsu.mcp.cfg section & keys
            _cfgBindAddress = Config.Bind("Server", "BindAddress", "127.0.0.1",
                "HTTP server bind address (keep 127.0.0.1 for local security)");
            _cfgPort = Config.Bind("Server", "Port", 8765,
                "HTTP port for Streamable HTTP MCP endpoint (/mcp)");
            _cfgAutoStart = Config.Bind("Server", "AutoStart", true,
                "Automatically start the MCP server when the game launches");
            _cfgMainThreadTimeoutMs = Config.Bind("Server", "MainThreadTimeoutMs", 15000,
                "Timeout in milliseconds for Unity main thread marshaling");

            _cfgRunInBackground = Config.Bind("Runtime", "RunInBackground", true,
                "Keep Unity updating and serving MCP requests when Koikatsu is unfocused/minimized");
            _cfgEnableHotReload = Config.Bind("Runtime", "EnableHotReload", false,
                "Developer opt-in: allow runtime hot-reloading of KoikatsuMCP.Core.dll via /admin/reload, reload_core, or hotkey");
            _cfgHotReloadHotkey = Config.Bind("Runtime", "HotReloadHotkey", KeyCode.None,
                "Optional hotkey to hot-reload KoikatsuMCP.Core.dll at runtime (requires EnableHotReload=true)");
            _cfgCoreDllPath = Config.Bind("Runtime", "CoreDllPath", "",
                "Optional custom path to KoikatsuMCP.Core.dll (empty = plugin folder by default, or BepInEx/scripts when EnableHotReload=true)");

            _cfgAllowedOrigins = Config.Bind("Security", "AllowedOrigins", "",
                "Comma- or semicolon-separated extra allowed HTTP Origin values for browser clients (loopback http://127.0.0.1 and http://localhost are allowed by default; wildcard * is rejected)");
            _cfgAllowNonLoopbackBind = Config.Bind("Security", "AllowNonLoopbackBind", false,
                "Allow binding to non-loopback addresses (e.g. 0.0.0.0). Keep false for local security; enabling exposes unauthenticated MCP control on your network.");
            _cfgAdditionalAllowedRoots = Config.Bind("Security", "AdditionalAllowedRoots", "",
                "Semicolon-separated extra directory paths allowed for file operations in addition to UserData/mcp");
            _cfgAllowExternalReadPaths = Config.Bind("Security", "AllowExternalReadPaths", false,
                "Allow reading mesh/texture files outside UserData/mcp and AdditionalAllowedRoots");

            _cfgBlenderExePath = Config.Bind("Blender", "BlenderExePath", "",
                "Optional explicit path to blender.exe (empty = auto-detect)");
            _cfgPythonExePath = Config.Bind("Blender", "PythonExePath", "",
                "Optional explicit path to python.exe for zipmod_builder.py (empty = auto-detect)");

            _cfgEnableFileLog = Config.Bind("Logging", "EnableFileLog", false,
                "Write additional daily log files under UserData/mcp/logs (BepInEx LogOutput.log is always used)");
            _cfgLogLevel = Config.Bind("Logging", "LogLevel", "Info",
                "Minimum log level for KoikatsuMCP logs: Info, Warning, or Error");

            _gameRootDir = Path.GetFullPath(Paths.GameRootPath);
            string locationDir = Info != null && !string.IsNullOrEmpty(Info.Location)
                ? Path.GetDirectoryName(Info.Location)
                : null;
            _pluginDir = Path.GetFullPath(!string.IsNullOrEmpty(locationDir) ? locationDir : Paths.PluginPath);
            _blenderToolsDir = Path.Combine(_pluginDir, "blender_tools");
            _userDataMcpDir = Path.GetFullPath(Path.Combine(_gameRootDir, Path.Combine("UserData", "mcp")));
            _logsDir = Path.Combine(_userDataMcpDir, "logs");
            try
            {
                Directory.CreateDirectory(_userDataMcpDir);
                if (_cfgEnableFileLog.Value)
                {
                    Directory.CreateDirectory(_logsDir);
                }
                Directory.CreateDirectory(Path.Combine(_userDataMcpDir, "snapshots"));
                Directory.CreateDirectory(Path.Combine(_userDataMcpDir, "preview"));
            }
            catch (Exception ex)
            {
                Logger.LogWarning("Could not create UserData/mcp directories: " + ex.Message);
            }

            if (_cfgRunInBackground.Value)
            {
                Application.runInBackground = true;
            }

            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;

            _resolvedCorePath = ResolveCorePath();
            LogInfo("KoikatsuMCP Loader v" + PluginVersionConst + " Awake (Bind=" + BindAddress + ":" + Port + ", Core=" + _resolvedCorePath + ")");

            string reloadMsg;
            if (!LoadCoreInternal(out reloadMsg))
            {
                LogError("Initial core load failed: " + reloadMsg);
            }

            if (_cfgAutoStart.Value)
            {
                StartServer();
            }
        }

        private void Update()
        {
            if (_cfgRunInBackground != null && _cfgRunInBackground.Value && !Application.runInBackground)
            {
                Application.runInBackground = true;
            }

            if (_dispatcher != null)
            {
                _dispatcher.ProcessQueue(32);
            }

            if (_cfgEnableHotReload != null && _cfgEnableHotReload.Value && _cfgHotReloadHotkey != null)
            {
                KeyCode key = _cfgHotReloadHotkey.Value;
                if (key != KeyCode.None && Input.GetKeyDown(key))
                {
                    string msg;
                    if (TryHotReload(out msg))
                    {
                        LogInfo("[Hotkey Reload] " + msg);
                    }
                    else
                    {
                        LogError("[Hotkey Reload Failed] " + msg);
                    }
                }
            }
        }

        private void OnApplicationQuit()
        {
            ShutdownPlugin();
        }

        private void OnDestroy()
        {
            ShutdownPlugin();
        }

        private void ShutdownPlugin()
        {
            if (Interlocked.Exchange(ref _shutdownExecuted, 1) != 0)
            {
                return;
            }

            try
            {
                AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
            }
            catch { }

            if (_httpServer != null)
            {
                _httpServer.Stop();
                _httpServer = null;
            }

            lock (_coreLock)
            {
                if (_activeCore != null)
                {
                    try { _activeCore.Shutdown(); } catch { }
                    _activeCore = null;
                }
            }

            if (_dispatcher != null)
            {
                _dispatcher.Dispose();
                _dispatcher = null;
            }
        }

        private Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            if (args == null || string.IsNullOrEmpty(args.Name)) return null;
            string simpleName = new AssemblyName(args.Name).Name;
            if (string.Equals(simpleName, "KoikatsuMCP.Contracts", StringComparison.OrdinalIgnoreCase))
            {
                return typeof(IKoikatsuMcpCore).Assembly;
            }
            if (string.Equals(simpleName, "KoikatsuMCP", StringComparison.OrdinalIgnoreCase))
            {
                return typeof(KoikatsuMcpPlugin).Assembly;
            }

            // Resolve already-loaded BepInEx plugin assemblies (e.g., KKAPI, KK_MaterialEditor)
            foreach (Assembly loaded in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (string.Equals(loaded.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase))
                    {
                        return loaded;
                    }
                }
                catch { }
            }
            return null;
        }

        private string ResolveCorePath()
        {
            if (_cfgCoreDllPath != null && _cfgCoreDllPath.Value != null)
            {
                string customPath = _cfgCoreDllPath.Value.Trim();
                if (customPath.Length > 0)
                {
                    return Path.GetFullPath(customPath);
                }
            }

            string scriptsPath = Path.Combine(Path.Combine(Paths.BepInExRootPath, "scripts"), "KoikatsuMCP.Core.dll");
            string pluginSibling = Path.Combine(_pluginDir ?? Paths.PluginPath, "KoikatsuMCP.Core.dll");

            if (IsHotReloadEnabled && File.Exists(scriptsPath))
            {
                return scriptsPath;
            }

            if (File.Exists(pluginSibling))
            {
                return pluginSibling;
            }

            if (File.Exists(scriptsPath))
            {
                return scriptsPath;
            }

            return IsHotReloadEnabled ? scriptsPath : pluginSibling;
        }

        private void StartServer()
        {
            string configuredBind = _cfgBindAddress != null ? _cfgBindAddress.Value : "127.0.0.1";
            string allowedOrigins = _cfgAllowedOrigins != null ? _cfgAllowedOrigins.Value : string.Empty;
            bool allowNonLoopback = _cfgAllowNonLoopbackBind != null && _cfgAllowNonLoopbackBind.Value;

            try
            {
                _httpServer = new TcpHttpServer(
                    configuredBind,
                    Port,
                    allowedOrigins,
                    allowNonLoopback,
                    DispatchHttpRequest,
                    LogInfo,
                    LogWarning,
                    LogError);
                _httpServer.Start();
            }
            catch (Exception ex)
            {
                _httpServer = null;
                LogError("Failed to start MCP HTTP Server on " + configuredBind + ":" + Port + " -> " + ex);
            }
        }

        private McpHttpResponse DispatchHttpRequest(McpHttpRequest request)
        {
            // Admin hot-reload endpoint lives in Loader so recovery works even if Core fails to load
            if (string.Equals(request.Path, "/admin/reload", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(request.Method, "POST", StringComparison.OrdinalIgnoreCase))
            {
                if (!IsHotReloadEnabled)
                {
                    return McpHttpResponse.Json(403, "{\"ok\":false,\"error\":\"Hot reload is disabled in config ([Runtime] EnableHotReload = false)\"}", "Forbidden");
                }
                string msg = null;
                bool ok = InvokeOnMainThread(() => TryHotReload(out msg), _cfgMainThreadTimeoutMs.Value);
                string body = "{\"ok\":" + (ok ? "true" : "false")
                    + ",\"coreLoadCount\":" + _coreLoadCount
                    + ",\"message\":" + EscapeJson(msg ?? string.Empty) + "}";
                return McpHttpResponse.Json(ok ? 200 : 500, body);
            }

            IKoikatsuMcpCore core;
            lock (_coreLock)
            {
                core = _activeCore;
            }

            if (core == null)
            {
                if (string.Equals(request.Path, "/health", StringComparison.OrdinalIgnoreCase))
                {
                    return McpHttpResponse.Json(503,
                        "{\"ok\":false,\"pluginVersion\":" + EscapeJson(PluginVersionConst)
                        + ",\"error\":\"KoikatsuMCP.Core.dll is not loaded\",\"coreDllPath\":" + EscapeJson(_resolvedCorePath) + "}",
                        "Service Unavailable");
                }
                return McpHttpResponse.Json(503,
                    "{\"jsonrpc\":\"2.0\",\"error\":{\"code\":-32000,\"message\":\"KoikatsuMCP.Core.dll is not loaded. Ensure KoikatsuMCP.Core.dll is placed next to KoikatsuMCP.dll (or in BepInEx/scripts when EnableHotReload=true).\"}}",
                    "Service Unavailable");
            }

            return core.HandleHttpRequest(request);
        }

        public bool TryHotReload(out string message)
        {
            if (!IsHotReloadEnabled)
            {
                message = "Hot reload is disabled in config ([Runtime] EnableHotReload = false).";
                return false;
            }
            _resolvedCorePath = ResolveCorePath();
            return LoadCoreInternal(out message);
        }

        private bool LoadCoreInternal(out string message)
        {
            try
            {
                if (!File.Exists(_resolvedCorePath))
                {
                    message = "Core DLL not found at: " + _resolvedCorePath;
                    return false;
                }

                // Read bytes so Windows never locks KoikatsuMCP.Core.dll on disk
                byte[] rawBytes = File.ReadAllBytes(_resolvedCorePath);
                Assembly asm = Assembly.Load(rawBytes);

                Type coreType = null;
                foreach (Type t in asm.GetExportedTypes())
                {
                    if (!t.IsAbstract && !t.IsInterface && typeof(IKoikatsuMcpCore).IsAssignableFrom(t))
                    {
                        coreType = t;
                        break;
                    }
                }

                if (coreType == null)
                {
                    message = "No exported type implementing IKoikatsuMcpCore found in " + _resolvedCorePath;
                    return false;
                }

                var newCore = (IKoikatsuMcpCore)Activator.CreateInstance(coreType);
                newCore.Initialize(this);

                IKoikatsuMcpCore oldCore;
                lock (_coreLock)
                {
                    oldCore = _activeCore;
                    _activeCore = newCore;
                    _coreLoadCount++;
                }

                if (oldCore != null)
                {
                    try { oldCore.Shutdown(); }
                    catch (Exception ex) { LogWarning("Previous core shutdown warning: " + ex.Message); }
                }

                message = "Loaded KoikatsuMCP.Core v" + newCore.CoreVersion + " (generation #" + _coreLoadCount + ", " + rawBytes.Length + " bytes)";
                LogInfo(message);
                return true;
            }
            catch (Exception ex)
            {
                message = "Failed to load core: " + ex.Message;
                LogError(message + "\n" + ex);
                return false;
            }
        }

        public T InvokeOnMainThread<T>(Func<T> func, int timeoutMs)
        {
            int effectiveTimeout = timeoutMs > 0 ? timeoutMs : (_cfgMainThreadTimeoutMs != null ? _cfgMainThreadTimeoutMs.Value : 15000);
            return _dispatcher.Invoke(func, effectiveTimeout);
        }

        public void InvokeOnMainThread(Action action, int timeoutMs)
        {
            int effectiveTimeout = timeoutMs > 0 ? timeoutMs : (_cfgMainThreadTimeoutMs != null ? _cfgMainThreadTimeoutMs.Value : 15000);
            _dispatcher.Invoke(action, effectiveTimeout);
        }

        public void LogInfo(string message)
        {
            if (GetMinLogSeverity() > 0) return;
            Logger.LogInfo(message);
            WriteFileLog("INFO", message);
        }

        public void LogWarning(string message)
        {
            if (GetMinLogSeverity() > 1) return;
            Logger.LogWarning(message);
            WriteFileLog("WARN", message);
        }

        public void LogError(string message)
        {
            Logger.LogError(message);
            WriteFileLog("ERROR", message);
        }

        private int GetMinLogSeverity()
        {
            if (_cfgLogLevel == null || string.IsNullOrEmpty(_cfgLogLevel.Value)) return 0;
            string lvl = _cfgLogLevel.Value.Trim();
            if (string.Equals(lvl, "Error", StringComparison.OrdinalIgnoreCase)) return 2;
            if (string.Equals(lvl, "Warning", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(lvl, "Warn", StringComparison.OrdinalIgnoreCase)) return 1;
            return 0;
        }

        private void WriteFileLog(string level, string message)
        {
            if (_cfgEnableFileLog == null || !_cfgEnableFileLog.Value) return;
            if (string.IsNullOrEmpty(_logsDir)) return;
            try
            {
                string file = Path.Combine(_logsDir, "koikatsu-mcp-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] [" + level + "] " + message + Environment.NewLine;
                lock (_logLock)
                {
                    if (!Directory.Exists(_logsDir))
                    {
                        Directory.CreateDirectory(_logsDir);
                    }
                    File.AppendAllText(file, line);
                }
            }
            catch { }
        }

        private static string EscapeJson(string value)
        {
            if (value == null) return "null";
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n") + "\"";
        }
    }
}
