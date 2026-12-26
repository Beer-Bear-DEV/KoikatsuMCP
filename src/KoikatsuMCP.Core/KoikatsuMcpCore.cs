using System;
using System.Collections.Generic;
using System.IO;
using KoikatsuMCP.Contracts;
using KoikatsuMCP.Core.Protocol;
using KoikatsuMCP.Core.Services;
using UnityEngine;

namespace KoikatsuMCP.Core
{
    public sealed class KoikatsuMcpCore : IKoikatsuMcpCore
    {
        public const string CoreVersionConst = "2.0.0";

        private IMcpHost _host;
        private McpProtocolHandler _mcp;
        private CoreCoroutineRunner _coroutines;
        private CharacterContext _context;
        private EnvironmentDetector _env;
        private ShapeParamService _shapeService;
        private AccessoryService _accessoryService;
        private AbmxService _abmxService;
        private MeshDeltaService _meshDeltaService;
        private ExpressionService _expressionService;
        private PartCatalogService _partCatalogService;
        private HairFacePartService _hairFacePartService;
        private SnapshotService _snapshotService;
        private MaterialEditorService _materialService;
        private CameraCaptureService _cameraService;
        private CustomPreviewService _customPreviewService;
        private ZipmodService _zipmodService;

        public string CoreVersion { get { return CoreVersionConst; } }

        public void Initialize(IMcpHost host)
        {
            _host = host;
            _coroutines = new CoreCoroutineRunner(_host);
            _context = new CharacterContext();
            _env = new EnvironmentDetector(_host);
            _shapeService = new ShapeParamService(_context);
            _accessoryService = new AccessoryService(_context);
            _abmxService = new AbmxService(_context);
            _meshDeltaService = new MeshDeltaService(_host, _context);
            _expressionService = new ExpressionService(_context);
            _partCatalogService = new PartCatalogService(_context);
            _hairFacePartService = new HairFacePartService(_context);
            _snapshotService = new SnapshotService(
                _host, _context, _shapeService, _abmxService, _accessoryService,
                _meshDeltaService, _expressionService, _hairFacePartService);
            _materialService = new MaterialEditorService(_host, _context);
            _cameraService = new CameraCaptureService(_host, _context, _coroutines);
            _customPreviewService = new CustomPreviewService(_host, _context);
            _zipmodService = new ZipmodService(_host, _env, _context, _meshDeltaService);

            string instructions =
                "KoikatsuMCP v2 controls Koikatsu (Unity 5.6.2f1 / BepInEx 5) CharaMaker live over Streamable HTTP (/mcp). " +
                "Supports face/body sliders, facial expression & gaze control, installed part catalog lookup, " +
                "hair/face parts & makeup control, unified snapshots (with expression/hair/face parts/ABMX/accessories/mesh deltas), " +
                "KK_MaterialEditor, bone-anchored turnaround capture, accessory & HairAccessoryCustomizer control, " +
                "KKABMX bone modifiers, real-time face/body vertex delta sculpting with neck-seam protection, " +
                "live Blender custom mesh preview, and .zipmod packaging.";

            _mcp = new McpProtocolHandler(_host, CoreVersionConst, instructions);
            RegisterAllTools();

            _host.LogInfo("KoikatsuMCP.Core v" + CoreVersionConst + " initialized (" + _mcp.ToolCount + " tools, KKAPI=" +
                          _context.IsKkapiAvailable + ", ME=" + _materialService.IsAvailable +
                          ", ABMX=" + _abmxService.IsAvailable + ", HairAcc=" + _accessoryService.IsHairAccessoryCustomizerAvailable + ")");
        }

        public void Shutdown()
        {
            _host.LogInfo("KoikatsuMCP.Core shutting down.");
            try { if (_customPreviewService != null) _host.InvokeOnMainThread(() => _customPreviewService.Shutdown(), 5000); } catch { }
            try { if (_meshDeltaService != null) _host.InvokeOnMainThread(() => _meshDeltaService.Shutdown(), 5000); } catch { }
            try { if (_coroutines != null) _coroutines.Dispose(); } catch { }
        }

        public McpHttpResponse HandleHttpRequest(McpHttpRequest request)
        {
            string path = (request.Path ?? string.Empty).TrimEnd('/');
            if (string.IsNullOrEmpty(path)) path = "/";

            if (string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(path, "/health", StringComparison.OrdinalIgnoreCase) || path == "/"))
            {
                return HandleHealthGet();
            }

            if (string.Equals(path, "/mcp", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(request.Method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    return _mcp.HandleMcpPost(request);
                }
                if (string.Equals(request.Method, "DELETE", StringComparison.OrdinalIgnoreCase))
                {
                    return McpHttpResponse.Empty(200, "OK");
                }
                var notAllowed = McpHttpResponse.Json(405, "{\"error\":\"Use POST /mcp for JSON-RPC 2.0 MCP requests\"}", "Method Not Allowed");
                notAllowed.ExtraHeaders["Allow"] = "POST, DELETE, OPTIONS";
                return notAllowed;
            }

            return McpHttpResponse.Json(404, MiniJson.Serialize(new Dictionary<string, object>
            {
                { "error", "Not found: " + path }
            }), "Not Found");
        }

        private McpHttpResponse HandleHealthGet()
        {
            try
            {
                Dictionary<string, object> payload = _host.InvokeOnMainThread(() => BuildStatusPayload(), 2500);
                return McpHttpResponse.Json(200, MiniJson.Serialize(payload));
            }
            catch (TimeoutException)
            {
                return McpHttpResponse.Json(503, MiniJson.Serialize(new Dictionary<string, object>
                {
                    { "ok", false },
                    { "initializing", true },
                    { "error", "Unity main thread busy during startup or scene load." }
                }), "Service Unavailable");
            }
        }

        private Dictionary<string, object> BuildStatusPayload()
        {
            Dictionary<string, object> st = _context.GetSceneAndCharacterStatus();
            st["ok"] = true;
            st["pluginVersion"] = _host.PluginVersion;
            st["coreVersion"] = CoreVersionConst;
            st["coreLoadCount"] = _host.CoreLoadCount;
            st["port"] = _host.Port;
            st["bindAddress"] = _host.BindAddress;
            st["toolCount"] = _mcp.ToolCount;
            st["materialEditorAvailable"] = _materialService.IsAvailable;
            st["abmxAvailable"] = _abmxService.IsAvailable;
            st["hairAccessoryCustomizerAvailable"] = _accessoryService.IsHairAccessoryCustomizerAvailable;
            st["runInBackground"] = _host.RunInBackground;
            st["userDataMcpDir"] = _host.UserDataMcpDir;
            st["pluginDir"] = _host.PluginDir;
            st["gameRootDir"] = _host.GameRootDir;
            st["modsDir"] = Path.Combine(_host.GameRootDir, "mods");
            st["blenderToolsDir"] = _host.BlenderToolsDir;
            st["blenderTools"] = _env != null ? _env.BuildBlenderToolsMetadata() : new Dictionary<string, object>();
            st["detectedBlenderExe"] = _env != null ? (_env.DetectedBlenderExe ?? string.Empty) : string.Empty;
            st["detectedPythonExe"] = _env != null ? (_env.DetectedPythonExe ?? string.Empty) : string.Empty;
            st["pythonZipmodReady"] = _env != null && _env.PythonZipmodReady;
            return st;
        }

        private void RegisterAllTools()
        {
            // =====================================================================
            // v1 Core: Status, Camera, Capture, Admin
            // =====================================================================
            _mcp.Register(new ToolDefinition
            {
                Name = "ping",
                Description = "Fast health check confirming KoikatsuMCP is reachable and responsive.",
                InputSchema = SchemaBuilder.Object(null),
                Handler = args => ToolResult.Json(new Dictionary<string, object>
                {
                    { "ok", true },
                    { "pong", true },
                    { "timestamp", DateTime.Now.ToString("o") },
                    { "pluginVersion", _host.PluginVersion },
                    { "coreVersion", CoreVersionConst },
                    { "coreLoadCount", _host.CoreLoadCount }
                })
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "get_status",
                Description = "Returns current Unity/Koikatsu scene name, CharaMaker status, active character info, and plugin adapter availability.",
                InputSchema = SchemaBuilder.Object(null),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => BuildStatusPayload(), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "enter_maker",
                Description = "When Koikatsu is on the Title screen, transitions automatically into Female or Male CharaMaker.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "sex", SchemaBuilder.PropEnum("Character maker mode (default: female)", "female", "male") }
                }),
                Handler = args =>
                {
                    string sex = JsonArgs.GetString(args, "sex", "female");
                    return ToolResult.Json(_host.InvokeOnMainThread(() => _context.EnterMakerFromTitle(sex), 15000));
                }
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "get_camera",
                Description = "Gets current CharaMaker camera (CameraControl_Ver2) targetPos, angle (pitch/yaw), distance, and FOV.",
                InputSchema = SchemaBuilder.Object(null),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _cameraService.GetCamera(), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_camera",
                Description = "Moves the CharaMaker camera to a bone-anchored preset (face_*, bust_*, full_* or v1 shorthands) or custom target/yaw/pitch/distance/fov.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "preset", SchemaBuilder.Prop("string", "Preset: face_front|face_34_left|face_34_right|face_side_left|face_side_right|face_back|bust_front|bust_34_left|bust_side_left|bust_back|full_front|full_34_left|full_side_left|full_back (or v1 face|front|side_left|side_right|back|full_body)") },
                    { "target", SchemaBuilder.Prop("array", "Optional [x, y, z] target position") },
                    { "targetPos", SchemaBuilder.Prop("array", "Alias for target [x, y, z]") },
                    { "angle", SchemaBuilder.Prop("array", "Optional [pitch, yaw, roll] Euler angles") },
                    { "yaw", SchemaBuilder.Prop("number", "Optional yaw angle in degrees (180=front, 145=34_left, 90=side_left, 0=back)") },
                    { "pitch", SchemaBuilder.Prop("number", "Optional pitch angle in degrees") },
                    { "distance", SchemaBuilder.Prop("number", "Optional camera distance from target") },
                    { "fov", SchemaBuilder.Prop("number", "Optional vertical field of view (10-90)") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _cameraService.SetCamera(args), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "capture_screenshot",
                Description = "Captures the active viewport to PNG via offscreen RenderTexture, optionally saving to disk and/or returning base64 image.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "width", SchemaBuilder.Prop("integer", "Image width in pixels (64-2048, default 512)") },
                    { "height", SchemaBuilder.Prop("integer", "Image height in pixels (64-2048, default 512)") },
                    { "transparent", SchemaBuilder.Prop("boolean", "Use transparent RGBA background (default false)") },
                    { "savePath", SchemaBuilder.Prop("string", "Optional file path or filename under UserData/mcp/preview") },
                    { "returnBase64", SchemaBuilder.Prop("boolean", "Return MCP image content block (default true)") },
                    { "cameraPreset", SchemaBuilder.Prop("string", "Optional camera preset before capturing") }
                }),
                Handler = args => _host.InvokeOnMainThread(() => _cameraService.CaptureScreenshot(args), 15000)
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "capture_turnaround",
                Description = "Captures multi-angle turnaround PNGs (WaitForEndOfFrame, UI hidden) for face/bust/full modes and optionally composes a 2x2 contact sheet.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "angles", SchemaBuilder.Prop("array", "Angle list (default: [\"front\", \"34_left\", \"side_left\", \"back\"])") },
                    { "mode", SchemaBuilder.PropEnum("Framing mode anchored to character bones (default: face)", "face", "bust", "full") },
                    { "output_dir", SchemaBuilder.Prop("string", "Output directory (relative to UserData/mcp/preview or absolute)") },
                    { "make_grid", SchemaBuilder.Prop("boolean", "Generate 2x2 contact sheet PNG (default true)") },
                    { "width", SchemaBuilder.Prop("integer", "Per-angle tile width (128-1024, default 512)") },
                    { "height", SchemaBuilder.Prop("integer", "Per-angle tile height (128-1024, default 512)") },
                    { "transparent", SchemaBuilder.Prop("boolean", "Transparent RGBA background (default false)") }
                }),
                Handler = args => ToolResult.Json(_cameraService.CaptureTurnaround(args))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "reload_core",
                Description = "Hot-reloads KoikatsuMCP.Core.dll without restarting Koikatsu (requires [Runtime] EnableHotReload=true in config).",
                InputSchema = SchemaBuilder.Object(null),
                Handler = args =>
                {
                    if (!_host.IsHotReloadEnabled)
                    {
                        return ToolResult.Error("Hot reload is disabled in config ([Runtime] EnableHotReload = false).");
                    }
                    string msg = null;
                    bool ok = _host.InvokeOnMainThread(() => _host.TryHotReload(out msg), 15000);
                    if (!ok)
                    {
                        return ToolResult.Error(msg ?? "Hot reload failed.");
                    }
                    return ToolResult.Json(new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "coreLoadCount", _host.CoreLoadCount },
                        { "message", msg ?? string.Empty }
                    });
                }
            });

            // =====================================================================
            // v1 Core: Face & Body Parameters + Snapshots (v2 extended)
            // =====================================================================
            _mcp.Register(new ToolDefinition
            {
                Name = "get_face_params",
                Description = "Gets all 52 ChaFileFace shapeValueFace slider values with index, Japanese name, and English alias.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "filter", SchemaBuilder.Prop("string", "Optional substring filter on index, Japanese name, or English name") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() =>
                    _shapeService.GetFaceParams(JsonArgs.GetString(args, "filter", null)), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "get_body_params",
                Description = "Gets all 44 ChaFileBody shapeValueBody slider values (plus bustSoftness/bustWeight) with index, Japanese name, and English alias.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "filter", SchemaBuilder.Prop("string", "Optional substring filter on index, Japanese name, or English name") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() =>
                    _shapeService.GetBodyParams(JsonArgs.GetString(args, "filter", null)), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_face_params",
                Description = "Updates one or multiple face shape sliders (by index, Japanese name, or English alias), immediately recalculates face mesh, and syncs CharaMaker UI.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "values", SchemaBuilder.Prop("object", "Batch map of {key: float}") },
                    { "items", SchemaBuilder.Prop("array", "Optional batch list of {\"index\"|\"name\", \"value\"}") },
                    { "index", SchemaBuilder.Prop("integer", "Single-update slider index (0-51)") },
                    { "name", SchemaBuilder.Prop("string", "Single-update slider Japanese name or English alias") },
                    { "value", SchemaBuilder.Prop("number", "Single-update float value") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _shapeService.SetFaceParams(args), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_body_params",
                Description = "Updates one or multiple body shape sliders (and optional bustSoftness/bustWeight), immediately recalculates body mesh, and syncs CharaMaker UI.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "values", SchemaBuilder.Prop("object", "Batch map of {key: float}") },
                    { "items", SchemaBuilder.Prop("array", "Optional batch list of {\"index\"|\"name\", \"value\"}") },
                    { "index", SchemaBuilder.Prop("integer", "Single-update slider index (0-43)") },
                    { "name", SchemaBuilder.Prop("string", "Single-update slider Japanese name or English alias") },
                    { "value", SchemaBuilder.Prop("number", "Single-update float value") },
                    { "bustSoftness", SchemaBuilder.Prop("number", "Optional bust softness float") },
                    { "bustWeight", SchemaBuilder.Prop("number", "Optional bust gravity/weight float") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _shapeService.SetBodyParams(args), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "save_snapshot",
                Description = "Saves face & body shape parameters, expression state, hair/face parts & makeup, ABMX bone modifiers, accessory state, and active mesh vertex deltas to memory & JSON for full rollback.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "name", SchemaBuilder.Prop("string", "Snapshot name (auto-generated timestamp if omitted)") },
                    { "saveToDisk", SchemaBuilder.Prop("boolean", "Persist JSON file under UserData/mcp/snapshots (default true)") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() =>
                    _snapshotService.SaveSnapshot(JsonArgs.GetString(args, "name", null), JsonArgs.GetBool(args, "saveToDisk", true)), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "list_snapshots",
                Description = "Lists available in-memory and disk snapshots.",
                InputSchema = SchemaBuilder.Object(null),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _snapshotService.ListSnapshots(), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "restore_snapshot",
                Description = "Restores face/body sliders, expression state, hair/face parts, ABMX modifiers, accessories, and active mesh vertex deltas from a named snapshot.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "name", SchemaBuilder.Prop("string", "Snapshot name to restore") },
                    { "restoreFace", SchemaBuilder.Prop("boolean", "Restore face sliders (default true)") },
                    { "restoreBody", SchemaBuilder.Prop("boolean", "Restore body sliders (default true)") },
                    { "restoreAbmx", SchemaBuilder.Prop("boolean", "Restore ABMX bone modifiers (default true)") },
                    { "restoreAccessories", SchemaBuilder.Prop("boolean", "Restore changed accessory slots (default true)") },
                    { "restoreMeshDeltas", SchemaBuilder.Prop("boolean", "Restore active mesh vertex deltas (default true)") },
                    { "restoreExpression", SchemaBuilder.Prop("boolean", "Restore facial expression & gaze state (default true)") },
                    { "restoreHairParts", SchemaBuilder.Prop("boolean", "Restore hair part IDs, colors, length, and gloss (default true)") },
                    { "restoreFaceParts", SchemaBuilder.Prop("boolean", "Restore non-slider face parts and makeup (default true)") }
                }, "name"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _snapshotService.RestoreSnapshot(
                    JsonArgs.GetString(args, "name", null),
                    JsonArgs.GetBool(args, "restoreFace", true),
                    JsonArgs.GetBool(args, "restoreBody", true),
                    JsonArgs.GetBool(args, "restoreAbmx", true),
                    JsonArgs.GetBool(args, "restoreAccessories", true),
                    JsonArgs.GetBool(args, "restoreMeshDeltas", true),
                    JsonArgs.GetBool(args, "restoreExpression", JsonArgs.GetBool(args, "restore_expression", true)),
                    JsonArgs.GetBool(args, "restoreHairParts", JsonArgs.GetBool(args, "restore_hair_parts", true)),
                    JsonArgs.GetBool(args, "restoreFaceParts", JsonArgs.GetBool(args, "restore_face_parts", true))), 20000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "delete_snapshot",
                Description = "Deletes a named snapshot from memory and disk.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "name", SchemaBuilder.Prop("string", "Snapshot name to delete") }
                }, "name"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() =>
                    _snapshotService.DeleteSnapshot(JsonArgs.GetString(args, "name", null)), 15000))
            });

            // =====================================================================
            // v1 Core: Material Editor (KK_MaterialEditor v5)
            // =====================================================================
            _mcp.Register(new ToolDefinition
            {
                Name = "list_materials",
                Description = "Lists renderers, materials, shaders, objectType, and slot on the active character via KK_MaterialEditor.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "objectType", SchemaBuilder.PropEnum("Filter by object category", "Character", "Hair", "Clothing", "Accessory") },
                    { "slot", SchemaBuilder.Prop("integer", "Filter by part/accessory slot index") },
                    { "rendererFilter", SchemaBuilder.Prop("string", "Substring filter on rendererName") },
                    { "materialFilter", SchemaBuilder.Prop("string", "Substring filter on materialName") },
                    { "shaderFilter", SchemaBuilder.Prop("string", "Substring filter on shaderName") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _materialService.ListMaterials(
                    JsonArgs.GetString(args, "objectType", null),
                    JsonArgs.GetNullableInt(args, "slot"),
                    JsonArgs.GetString(args, "rendererFilter", null),
                    JsonArgs.GetString(args, "materialFilter", null),
                    JsonArgs.GetString(args, "shaderFilter", null)), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "list_shaders",
                Description = "Lists shaders loaded in KK_MaterialEditor.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "filter", SchemaBuilder.Prop("string", "Optional substring filter on shader name") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() =>
                    _materialService.ListShaders(JsonArgs.GetString(args, "filter", null)), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "get_material_properties",
                Description = "Inspects all Color, Float, Vector, Texture, Keyword, and Shader properties of a target material.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "materialName", SchemaBuilder.Prop("string", "Target material name (from list_materials)") },
                    { "objectType", SchemaBuilder.PropEnum("Optional object category", "Character", "Hair", "Clothing", "Accessory") },
                    { "slot", SchemaBuilder.Prop("integer", "Optional slot index") },
                    { "rendererName", SchemaBuilder.Prop("string", "Optional renderer name to disambiguate") },
                    { "includeHidden", SchemaBuilder.Prop("boolean", "Include hidden XML shader properties (default false)") }
                }, "materialName"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _materialService.GetMaterialProperties(
                    JsonArgs.GetString(args, "objectType", null),
                    JsonArgs.GetNullableInt(args, "slot"),
                    JsonArgs.GetString(args, "materialName", null),
                    JsonArgs.GetString(args, "rendererName", null),
                    JsonArgs.GetBool(args, "includeHidden", false)), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_material_color",
                Description = "Sets a Material Color property via KK_MaterialEditor.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "materialName", SchemaBuilder.Prop("string", "Target material name") },
                    { "propertyName", SchemaBuilder.Prop("string", "Shader property name (e.g. Color, _Color, ShadowColor)") },
                    { "color", SchemaBuilder.Prop("string", "Hex string (#RRGGBB or #RRGGBBAA), [r,g,b,a], or {r,g,b,a}") },
                    { "objectType", SchemaBuilder.PropEnum("Optional object category", "Character", "Hair", "Clothing", "Accessory") },
                    { "slot", SchemaBuilder.Prop("integer", "Optional slot index") },
                    { "rendererName", SchemaBuilder.Prop("string", "Optional renderer name") }
                }, "materialName", "propertyName", "color"),
                Handler = args =>
                {
                    Color color;
                    if (!args.ContainsKey("color") || !JsonArgs.TryParseColor(args["color"], out color))
                    {
                        return ToolResult.Error("Invalid 'color'. Use #RRGGBB, #RRGGBBAA, [r,g,b,a], or {r,g,b,a}.");
                    }
                    return ToolResult.Json(_host.InvokeOnMainThread(() => _materialService.SetMaterialColor(
                        JsonArgs.GetString(args, "objectType", null),
                        JsonArgs.GetNullableInt(args, "slot"),
                        JsonArgs.GetString(args, "materialName", null),
                        JsonArgs.GetString(args, "rendererName", null),
                        JsonArgs.GetString(args, "propertyName", null),
                        color), 15000));
                }
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_material_float",
                Description = "Sets a Material Float property via KK_MaterialEditor.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "materialName", SchemaBuilder.Prop("string", "Target material name") },
                    { "propertyName", SchemaBuilder.Prop("string", "Shader float property name") },
                    { "value", SchemaBuilder.Prop("number", "Float value") },
                    { "objectType", SchemaBuilder.PropEnum("Optional object category", "Character", "Hair", "Clothing", "Accessory") },
                    { "slot", SchemaBuilder.Prop("integer", "Optional slot index") },
                    { "rendererName", SchemaBuilder.Prop("string", "Optional renderer name") }
                }, "materialName", "propertyName", "value"),
                Handler = args =>
                {
                    float? val = JsonArgs.GetNullableFloat(args, "value");
                    if (!val.HasValue) return ToolResult.Error("Numeric 'value' is required.");
                    return ToolResult.Json(_host.InvokeOnMainThread(() => _materialService.SetMaterialFloat(
                        JsonArgs.GetString(args, "objectType", null),
                        JsonArgs.GetNullableInt(args, "slot"),
                        JsonArgs.GetString(args, "materialName", null),
                        JsonArgs.GetString(args, "rendererName", null),
                        JsonArgs.GetString(args, "propertyName", null),
                        val.Value), 15000));
                }
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_material_vector",
                Description = "Sets a Material Vector4 property via KK_MaterialEditor.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "materialName", SchemaBuilder.Prop("string", "Target material name") },
                    { "propertyName", SchemaBuilder.Prop("string", "Shader vector property name") },
                    { "value", SchemaBuilder.Prop("array", "[x, y, z, w] or {x, y, z, w}") },
                    { "objectType", SchemaBuilder.PropEnum("Optional object category", "Character", "Hair", "Clothing", "Accessory") },
                    { "slot", SchemaBuilder.Prop("integer", "Optional slot index") },
                    { "rendererName", SchemaBuilder.Prop("string", "Optional renderer name") }
                }, "materialName", "propertyName", "value"),
                Handler = args =>
                {
                    Vector4 vec;
                    if (!args.ContainsKey("value") || !JsonArgs.TryParseVector4(args["value"], out vec))
                        return ToolResult.Error("Invalid 'value'. Use [x, y, z, w] or {x, y, z, w}.");
                    return ToolResult.Json(_host.InvokeOnMainThread(() => _materialService.SetMaterialVector(
                        JsonArgs.GetString(args, "objectType", null),
                        JsonArgs.GetNullableInt(args, "slot"),
                        JsonArgs.GetString(args, "materialName", null),
                        JsonArgs.GetString(args, "rendererName", null),
                        JsonArgs.GetString(args, "propertyName", null),
                        vec), 15000));
                }
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_material_keyword",
                Description = "Enables or disables a Material shader keyword via KK_MaterialEditor.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "materialName", SchemaBuilder.Prop("string", "Target material name") },
                    { "propertyName", SchemaBuilder.Prop("string", "Shader keyword name") },
                    { "value", SchemaBuilder.Prop("boolean", "true or false") },
                    { "objectType", SchemaBuilder.PropEnum("Optional object category", "Character", "Hair", "Clothing", "Accessory") },
                    { "slot", SchemaBuilder.Prop("integer", "Optional slot index") },
                    { "rendererName", SchemaBuilder.Prop("string", "Optional renderer name") }
                }, "materialName", "propertyName", "value"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _materialService.SetMaterialKeyword(
                    JsonArgs.GetString(args, "objectType", null),
                    JsonArgs.GetNullableInt(args, "slot"),
                    JsonArgs.GetString(args, "materialName", null),
                    JsonArgs.GetString(args, "rendererName", null),
                    JsonArgs.GetString(args, "propertyName", null),
                    JsonArgs.GetBool(args, "value", false)), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_material_shader",
                Description = "Sets a Material's shader and/or renderQueue via KK_MaterialEditor.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "materialName", SchemaBuilder.Prop("string", "Target material name") },
                    { "shaderName", SchemaBuilder.Prop("string", "Shader name (from list_shaders)") },
                    { "renderQueue", SchemaBuilder.Prop("integer", "Optional custom renderQueue") },
                    { "objectType", SchemaBuilder.PropEnum("Optional object category", "Character", "Hair", "Clothing", "Accessory") },
                    { "slot", SchemaBuilder.Prop("integer", "Optional slot index") },
                    { "rendererName", SchemaBuilder.Prop("string", "Optional renderer name") }
                }, "materialName"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _materialService.SetMaterialShader(
                    JsonArgs.GetString(args, "objectType", null),
                    JsonArgs.GetNullableInt(args, "slot"),
                    JsonArgs.GetString(args, "materialName", null),
                    JsonArgs.GetString(args, "rendererName", null),
                    JsonArgs.GetString(args, "shaderName", null),
                    JsonArgs.GetNullableInt(args, "renderQueue")), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_material_texture",
                Description = "Applies a PNG/JPG texture (filePath or base64Data) and/or UV offset/scale to a Material texture slot via KK_MaterialEditor.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "materialName", SchemaBuilder.Prop("string", "Target material name") },
                    { "propertyName", SchemaBuilder.Prop("string", "Texture property name (e.g. MainTex, _MainTex, HairGloss)") },
                    { "filePath", SchemaBuilder.Prop("string", "Absolute local path to PNG/JPG image file") },
                    { "base64Data", SchemaBuilder.Prop("string", "Optional base64-encoded PNG/JPG bytes") },
                    { "offset", SchemaBuilder.Prop("array", "Optional UV offset [x, y]") },
                    { "scale", SchemaBuilder.Prop("array", "Optional UV scale [x, y]") },
                    { "objectType", SchemaBuilder.PropEnum("Optional object category", "Character", "Hair", "Clothing", "Accessory") },
                    { "slot", SchemaBuilder.Prop("integer", "Optional slot index") },
                    { "rendererName", SchemaBuilder.Prop("string", "Optional renderer name") }
                }, "materialName", "propertyName"),
                Handler = args =>
                {
                    Vector2? offset = null;
                    Vector2 tmp;
                    if (args.ContainsKey("offset") && JsonArgs.TryParseVector2(args["offset"], out tmp)) offset = tmp;
                    Vector2? scale = null;
                    if (args.ContainsKey("scale") && JsonArgs.TryParseVector2(args["scale"], out tmp)) scale = tmp;

                    return ToolResult.Json(_host.InvokeOnMainThread(() => _materialService.SetMaterialTexture(
                        JsonArgs.GetString(args, "objectType", null),
                        JsonArgs.GetNullableInt(args, "slot"),
                        JsonArgs.GetString(args, "materialName", null),
                        JsonArgs.GetString(args, "rendererName", null),
                        JsonArgs.GetString(args, "propertyName", null),
                        JsonArgs.GetString(args, "filePath", null),
                        JsonArgs.GetString(args, "base64Data", null),
                        offset,
                        scale), 15000));
                }
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "reset_material_property",
                Description = "Removes a KK_MaterialEditor override and reverts the property back to its original value.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "materialName", SchemaBuilder.Prop("string", "Target material name") },
                    { "propertyType", SchemaBuilder.PropEnum("Property category to reset", "color", "float", "vector", "keyword", "texture", "offset", "scale", "shader", "renderQueue") },
                    { "propertyName", SchemaBuilder.Prop("string", "Property name (not required for shader/renderQueue)") },
                    { "objectType", SchemaBuilder.PropEnum("Optional object category", "Character", "Hair", "Clothing", "Accessory") },
                    { "slot", SchemaBuilder.Prop("integer", "Optional slot index") },
                    { "rendererName", SchemaBuilder.Prop("string", "Optional renderer name") }
                }, "materialName", "propertyType"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _materialService.ResetMaterialProperty(
                    JsonArgs.GetString(args, "objectType", null),
                    JsonArgs.GetNullableInt(args, "slot"),
                    JsonArgs.GetString(args, "materialName", null),
                    JsonArgs.GetString(args, "rendererName", null),
                    JsonArgs.GetString(args, "propertyType", null),
                    JsonArgs.GetString(args, "propertyName", null)), 15000))
            });

            // =====================================================================
            // v2 Module 2: Accessories & HairAccessoryCustomizer
            // =====================================================================
            _mcp.Register(new ToolDefinition
            {
                Name = "list_accessories",
                Description = "Lists all accessory slots in the active coordinate with category, part ID, name, visibility, addMove[0..1] transforms, colors, parent bone, and HairAccessoryCustomizer options.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "include_empty", SchemaBuilder.Prop("boolean", "Include empty ao_none slots (default false)") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() =>
                    _accessoryService.ListAccessories(JsonArgs.GetBool(args, "include_empty", JsonArgs.GetBool(args, "includeEmpty", false))), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_accessory_id",
                Description = "Equips or unequips a vanilla or Sideloader mod accessory part (e.g. ao_hair 121, ao_head 122) in the given slot and refreshes immediately.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "slot", SchemaBuilder.Prop("integer", "Accessory slot index (0-based)") },
                    { "type", SchemaBuilder.Prop("string", "Category ID (120-130) or name (ao_none, ao_hair, ao_head, ao_face, ao_neck, ao_body, ao_waist, ao_leg, ao_arm, ao_hand, ao_kokan)") },
                    { "id", SchemaBuilder.Prop("integer", "Part ID within the category") },
                    { "parent_key", SchemaBuilder.Prop("string", "Optional parent attach key (e.g. a_n_headtop, a_n_headside); default uses part default") }
                }, "slot", "type", "id"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _accessoryService.SetAccessoryId(
                    JsonArgs.GetInt(args, "slot", -1),
                    JsonArgs.GetString(args, "type", "120"),
                    JsonArgs.GetInt(args, "id", 0),
                    JsonArgs.GetString(args, "parent_key", JsonArgs.GetString(args, "parentKey", null))), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_accessory_transform",
                Description = "Precision-adjusts accessory addMove[0|1] position (cm; 0.01=0.1mm), rotation (deg), and scale with absolute or relative delta and immediate CharaMaker update.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "slot", SchemaBuilder.Prop("integer", "Accessory slot index") },
                    { "move_index", SchemaBuilder.Prop("integer", "0 = Adjust 01 (default), 1 = Adjust 02") },
                    { "pos", SchemaBuilder.Prop("array", "Optional [x, y, z] position in cm") },
                    { "rot", SchemaBuilder.Prop("array", "Optional [x, y, z] Euler rotation in degrees") },
                    { "scale", SchemaBuilder.Prop("array", "Optional [x, y, z] scale multiplier") },
                    { "relative", SchemaBuilder.Prop("boolean", "If true, adds pos/rot deltas and multiplies scale (default false)") }
                }, "slot"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _accessoryService.SetAccessoryTransform(args), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_accessory_color",
                Description = "Gets or updates accessory color slots 1-4 (RGBA/hex) and refreshes immediately.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "slot", SchemaBuilder.Prop("integer", "Accessory slot index") },
                    { "colors", SchemaBuilder.Prop("array", "Optional array of up to 4 colors (#RRGGBB/#RRGGBBAA/[r,g,b,a]) or object {\"0\":\"#...\"}; omit to read current colors") }
                }, "slot"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() =>
                    _accessoryService.SetAccessoryColor(JsonArgs.GetInt(args, "slot", -1), args.ContainsKey("colors") ? args["colors"] : null), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_hair_accessory_customizer",
                Description = "Toggles KK_HairAccessoryCustomizer options (match_hair_color, use_hair_gloss, outline_color, accessory_color, hair_length) on a hair accessory slot.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "slot", SchemaBuilder.Prop("integer", "Accessory slot index") },
                    { "match_hair_color", SchemaBuilder.Prop("boolean", "Toggle Match Color With Hair") },
                    { "use_hair_gloss", SchemaBuilder.Prop("boolean", "Toggle Use Hair Gloss") },
                    { "outline_color", SchemaBuilder.Prop("string", "Optional hair outline color (#RRGGBB)") },
                    { "accessory_color", SchemaBuilder.Prop("string", "Optional secondary accessory color (#RRGGBB)") },
                    { "hair_length", SchemaBuilder.Prop("number", "Optional hair length float") }
                }, "slot"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _accessoryService.SetHairAccessoryCustomizer(args), 15000))
            });

            // =====================================================================
            // v2 Module 3: KKABMX Bone Sliders (Face + Body + Limbs)
            // =====================================================================
            _mcp.Register(new ToolDefinition
            {
                Name = "list_abmx_bones",
                Description = "Lists available or modified KKABMX BoneController bones grouped by head/body/limbs.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "only_modified", SchemaBuilder.Prop("boolean", "Return only currently modified bones (default false)") },
                    { "category", SchemaBuilder.PropEnum("Filter by anatomical category (default: all)", "all", "head", "body", "limbs") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _abmxService.ListBones(
                    JsonArgs.GetBool(args, "only_modified", JsonArgs.GetBool(args, "onlyModified", false)),
                    JsonArgs.GetString(args, "category", "all")), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "get_abmx",
                Description = "Reads KKABMX ScaleModifier, PositionModifier, RotationModifier, and LengthModifier for specified bones (or all modified bones).",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "bone_names", SchemaBuilder.Prop("array", "Optional array of bone names (e.g. [\"cf_s_head\", \"cf_s_waist01\"])") }
                }),
                Handler = args =>
                {
                    List<string> names = null;
                    var raw = JsonArgs.AsList(args.ContainsKey("bone_names") ? args["bone_names"] : (args.ContainsKey("boneNames") ? args["boneNames"] : null));
                    if (raw != null)
                    {
                        names = new List<string>();
                        foreach (object o in raw) if (o != null) names.Add(o.ToString());
                    }
                    return ToolResult.Json(_host.InvokeOnMainThread(() => _abmxService.GetModifiers(names), 15000));
                }
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_abmx",
                Description = "Batch-updates KKABMX face/body/limb bone modifiers (scale, position, rotation, length) and triggers NeedsBaselineUpdate/NeedsFullRefresh immediately.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "modifiers", SchemaBuilder.Prop("object", "Map {\"cf_s_head\": {\"scale\":[1,1,1], \"position\":[0,0,0], \"length\":1.0}} or array of {\"boneName\", ...}") },
                    { "reset_others", SchemaBuilder.Prop("boolean", "Reset all other modified bones not listed (default false)") }
                }, "modifiers"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _abmxService.SetModifiers(
                    args.ContainsKey("modifiers") ? args["modifiers"] : null,
                    JsonArgs.GetBool(args, "reset_others", JsonArgs.GetBool(args, "resetOthers", false))), 15000))
            });

            // =====================================================================
            // v2 Module 4: Real-Time Face/Body Mesh Vertex Deltas
            // =====================================================================
            _mcp.Register(new ToolDefinition
            {
                Name = "list_character_meshes",
                Description = "Lists all SkinnedMeshRenderers and MeshFilters on the active character (name, rendererType, isHeadSubMesh, supportsNeckSeamLock, vertexCount, bounds, materials, blendShapeCount, active delta flag).",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "include_inactive", SchemaBuilder.Prop("boolean", "Include inactive renderers (default false)") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() =>
                    _meshDeltaService.ListCharacterMeshes(JsonArgs.GetBool(args, "include_inactive", JsonArgs.GetBool(args, "includeInactive", false))), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "export_mesh_base",
                Description = "Dumps base SkinnedMeshRenderer topology (vertices, worldVertices, normals, UV, triangles, blendShapes, optional weights & neck seam vertex indices) to JSON + companion .obj for Blender sculpting.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "mesh_name", SchemaBuilder.Prop("string", "Target SkinnedMeshRenderer name (default: cf_O_face; also supports o_body_a, etc.)") },
                    { "output_path", SchemaBuilder.Prop("string", "Optional output JSON file path") },
                    { "include_weights", SchemaBuilder.Prop("boolean", "Include boneNames & boneWeights (default false)") },
                    { "include_seam_mask", SchemaBuilder.Prop("boolean", "Detect & export open boundary and neckSeamVertices indices (default true)") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _meshDeltaService.ExportMeshBase(
                    JsonArgs.GetString(args, "mesh_name", JsonArgs.GetString(args, "meshName", "cf_O_face")),
                    JsonArgs.GetString(args, "output_path", JsonArgs.GetString(args, "outputPath", null)),
                    JsonArgs.GetBool(args, "include_weights", JsonArgs.GetBool(args, "includeWeights", false)),
                    JsonArgs.GetBool(args, "include_seam_mask", JsonArgs.GetBool(args, "includeSeamMask", true))), 20000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "apply_mesh_vertex_deltas",
                Description = "Applies topology-validated vertex deltas to a character mesh (cf_O_face, o_body_a, or head sub-meshes such as cf_O_tooth, cf_O_eyeline, cf_O_eyeline_low, cf_O_mayuge) in real time without restart; neck-seam locking applies only to cf_O_face and o_body_a.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "mesh_name", SchemaBuilder.Prop("string", "Target SkinnedMeshRenderer name (default: cf_O_face)") },
                    { "deltas_path", SchemaBuilder.Prop("string", "Path to JSON delta file") },
                    { "deltas", SchemaBuilder.Prop("object", "Inline dense [[dx,dy,dz],...] array or sparse {\"idx\":[dx,dy,dz]} map") },
                    { "additive", SchemaBuilder.Prop("boolean", "Add to current deltas instead of replacing (default false)") },
                    { "lock_seam_vertices", SchemaBuilder.Prop("boolean", "Zero out neck seam boundary deltas to prevent head-body gap (default true)") },
                    { "recalc_normals", SchemaBuilder.Prop("boolean", "Recalculate mesh normals after update (default true)") },
                    { "expectedVertexCount", SchemaBuilder.Prop("integer", "Optional strict topology guard") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _meshDeltaService.ApplyMeshVertexDeltas(args), 20000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "reset_mesh_vertex_deltas",
                Description = "Restores original cached vertices/normals for one mesh or all modified meshes.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "mesh_name", SchemaBuilder.Prop("string", "Mesh name (e.g. cf_O_face, o_body_a) or 'all' (default: all)") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() =>
                    _meshDeltaService.ResetMeshVertexDeltas(JsonArgs.GetString(args, "mesh_name", JsonArgs.GetString(args, "meshName", "all"))), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "save_mesh_delta_preset",
                Description = "Saves currently active vertex deltas to UserData/mcp/mesh_deltas/<name>.json.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "name", SchemaBuilder.Prop("string", "Preset name") },
                    { "mesh_name", SchemaBuilder.Prop("string", "Specific mesh name or 'all' (default: all)") }
                }, "name"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _meshDeltaService.SaveMeshDeltaPreset(
                    JsonArgs.GetString(args, "name", null),
                    JsonArgs.GetString(args, "mesh_name", JsonArgs.GetString(args, "meshName", "all"))), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "load_mesh_delta_preset",
                Description = "Loads and applies a saved mesh delta preset from UserData/mcp/mesh_deltas/<name>.json.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "name", SchemaBuilder.Prop("string", "Preset name") },
                    { "lock_seam_vertices", SchemaBuilder.Prop("boolean", "Lock neck seam vertices (default true)") },
                    { "recalc_normals", SchemaBuilder.Prop("boolean", "Recalculate normals (default true)") }
                }, "name"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _meshDeltaService.LoadMeshDeltaPreset(
                    JsonArgs.GetString(args, "name", null),
                    JsonArgs.GetBool(args, "lock_seam_vertices", JsonArgs.GetBool(args, "lockSeamVertices", true)),
                    JsonArgs.GetBool(args, "recalc_normals", JsonArgs.GetBool(args, "recalcNormals", true))), 20000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_body_preview_mode",
                Description = "Quickly switches clothing visibility (keep|underwear|nude) for unobstructed body sculpting review and restores original states on 'keep'.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "clothes_state", SchemaBuilder.PropEnum("Clothing preview mode", "keep", "underwear", "nude") }
                }, "clothes_state"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() =>
                    _meshDeltaService.SetBodyPreviewMode(JsonArgs.GetString(args, "clothes_state", JsonArgs.GetString(args, "clothesState", "keep"))), 15000))
            });

            // =====================================================================
            // v2 Module 5: Blender Reference, Live Custom Mesh Preview & .zipmod
            // =====================================================================
            _mcp.Register(new ToolDefinition
            {
                Name = "export_rig_reference",
                Description = "Exports baked head/body/hair guide .obj meshes and key attach-point bone transforms (rig_reference.json) with Unity<->Blender coordinate specs.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "output_dir", SchemaBuilder.Prop("string", "Output directory path") },
                    { "include_body", SchemaBuilder.Prop("boolean", "Include o_body_a.obj guide (default true)") },
                    { "include_existing_hair", SchemaBuilder.Prop("boolean", "Include existing hair .obj meshes (default false)") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _customPreviewService.ExportRigReference(
                    JsonArgs.GetString(args, "output_dir", JsonArgs.GetString(args, "outputDir", null)),
                    JsonArgs.GetBool(args, "include_body", JsonArgs.GetBool(args, "includeBody", true)),
                    JsonArgs.GetBool(args, "include_existing_hair", JsonArgs.GetBool(args, "includeExistingHair", false))), 25000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "preview_custom_mesh",
                Description = "Instantiates a Blender-exported .obj or .json mesh + optional PNG texture using live Koikatsu shaders attached to a character bone without restarting Koikatsu.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "id", SchemaBuilder.Prop("string", "Unique preview identifier") },
                    { "mesh_path", SchemaBuilder.Prop("string", "Path to .obj or lightweight .json mesh") },
                    { "texture_path", SchemaBuilder.Prop("string", "Optional PNG/JPG texture path") },
                    { "kind", SchemaBuilder.PropEnum("Part type (default: accessory)", "hair", "accessory") },
                    { "attach_bone", SchemaBuilder.Prop("string", "Target bone name (default: cf_j_head)") },
                    { "shader_template", SchemaBuilder.PropEnum("Koikatsu shader template to clone", "hair", "accessory", "opaque") },
                    { "pos", SchemaBuilder.Prop("array", "Optional local [x, y, z] position in meters") },
                    { "rot", SchemaBuilder.Prop("array", "Optional local [x, y, z] Euler rotation") },
                    { "scale", SchemaBuilder.Prop("array", "Optional local [x, y, z] scale") },
                    { "color", SchemaBuilder.Prop("string", "Optional tint color (#RRGGBB)") },
                    { "hide_hair_parts", SchemaBuilder.Prop("array", "Optional vanilla hair slots to hide temporarily (e.g. [\"front\",\"back\",\"side\",\"ext\"])") }
                }, "id", "mesh_path"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _customPreviewService.PreviewCustomMesh(args), 20000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "update_custom_preview",
                Description = "Updates position, rotation, scale, color, texture, or visibility of an active custom preview mesh in real time.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "id", SchemaBuilder.Prop("string", "Preview identifier") },
                    { "pos", SchemaBuilder.Prop("array", "Optional [x, y, z] local position") },
                    { "rot", SchemaBuilder.Prop("array", "Optional [x, y, z] local rotation") },
                    { "scale", SchemaBuilder.Prop("array", "Optional [x, y, z] local scale") },
                    { "color", SchemaBuilder.Prop("string", "Optional color (#RRGGBB)") },
                    { "texture_path", SchemaBuilder.Prop("string", "Optional PNG/JPG texture path") },
                    { "visible", SchemaBuilder.Prop("boolean", "Optional active visibility toggle") }
                }, "id"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _customPreviewService.UpdateCustomPreview(args), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "clear_custom_preview",
                Description = "Removes one or all active custom preview meshes and automatically restores any hidden vanilla hair parts.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "id", SchemaBuilder.Prop("string", "Preview id or 'all' (default: all)") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() =>
                    _customPreviewService.ClearCustomPreview(JsonArgs.GetString(args, "id", "all")), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "build_zipmod",
                Description = "Packages a hair or accessory mesh + textures into a verified Unity 5.6.2f1 Sideloader .zipmod (manifest.xml + list/characustom/*.csv + .unity3d) and optionally deploys to mods/.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "part_type", SchemaBuilder.PropEnum("Koikatsu part category", "ao_hair", "ao_head", "bo_hair_f", "bo_hair_b", "bo_hair_s", "bo_hair_o") },
                    { "part_id", SchemaBuilder.Prop("integer", "Numeric part ID in CSV (recommended >= 900000 to avoid collisions)") },
                    { "display_name", SchemaBuilder.Prop("string", "Display name shown in CharaMaker") },
                    { "mesh_fbx_or_json", SchemaBuilder.Prop("string", "Path to .json, .obj, or .fbx mesh") },
                    { "texture_paths", SchemaBuilder.Prop("object", "Optional map {\"MainTex\":\"...\", \"ThumbTex\":\"...\"} or list of PNG/JPG paths") },
                    { "manifest_guid", SchemaBuilder.Prop("string", "Unique Sideloader manifest GUID (e.g. com.example.custom_hair01)") },
                    { "output_zipmod_path", SchemaBuilder.Prop("string", "Destination .zipmod file path under UserData/mcp") },
                    { "deploy_to_mods", SchemaBuilder.Prop("boolean", "Copy built .zipmod into Koikatsu mods/ folder (default false; requires game restart)") },
                    { "overwrite", SchemaBuilder.Prop("boolean", "Allow overwriting an existing .zipmod with the same filename in mods/ when deploy_to_mods=true (default true)") },
                    { "parent_bone", SchemaBuilder.Prop("string", "Optional parent attach key for accessories (default: a_n_headtop / a_n_hair_pin)") },
                    { "author", SchemaBuilder.Prop("string", "Optional author name for manifest.xml") },
                    { "version", SchemaBuilder.Prop("string", "Optional semver version for manifest.xml (default: 1.0.0)") }
                }, "part_type", "part_id", "display_name", "mesh_fbx_or_json", "manifest_guid", "output_zipmod_path"),
                // Runs Python builder on HTTP background thread so Unity main thread never blocks
                Handler = args => ToolResult.Json(_zipmodService.BuildZipmod(args))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "build_head_zipmod",
                Description = "Clones a vanilla donor head .unity3d, applies lossless in-place XYZ vertex deltas (preserving normals, UVs, weights, and all m_Shapes blendshapes) from live head mesh deltas or a preset JSON, validates the rebuilt Unity 5.6.2f1 Sideloader bo_head .zipmod, and optionally deploys to mods/.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "head_id", SchemaBuilder.Prop("integer", "New bo_head ID (recommended >= 900 to avoid vanilla/mod collisions)") },
                    { "display_name", SchemaBuilder.Prop("string", "Display name shown in CharaMaker Head Type list") },
                    { "guid", SchemaBuilder.Prop("string", "Unique Sideloader manifest GUID (e.g. com.example.custom_head_901)") },
                    { "donor_head_id", SchemaBuilder.Prop("integer", "Optional donor bo_head ID to clone (defaults to active character's current head_id)") },
                    { "preset_path", SchemaBuilder.Prop("string", "Optional JSON path of mesh deltas/preset under UserData/mcp/mesh_deltas; omit to auto-collect all active live head sub-mesh deltas") },
                    { "output_zipmod_path", SchemaBuilder.Prop("string", "Optional output .zipmod path under UserData/mcp/zipmod_out (auto-named if omitted)") },
                    { "deploy_to_mods", SchemaBuilder.Prop("boolean", "Copy built .zipmod to top-level Koikatsu mods/ folder (default false; requires game restart)") },
                    { "overwrite", SchemaBuilder.Prop("boolean", "Allow overwriting an existing .zipmod in mods/ when deploy_to_mods=true (default true)") },
                    { "author", SchemaBuilder.Prop("string", "Optional manifest author (default: KoikatsuMCP)") },
                    { "version", SchemaBuilder.Prop("string", "Optional manifest version (default: 1.0.0)") }
                }, "head_id", "display_name", "guid"),
                // Collects donor/deltas on main thread briefly, then executes Python builder on worker thread
                Handler = args => ToolResult.Json(_zipmodService.BuildHeadZipmod(args))
            });

            // =====================================================================
            // v2 Module 6: Facial Expression, Gaze, Part Catalog & Hair/Face Parts
            // =====================================================================
            _mcp.Register(new ToolDefinition
            {
                Name = "get_expression",
                Description = "Gets current facial expression & gaze state (eyebrow_ptn, eyes_ptn, eyes_open, eyes_blink, mouth_ptn, mouth_open, mouth_fixed, look_eyes_ptn, look_neck_ptn) along with valid 0..max pattern ranges.",
                InputSchema = SchemaBuilder.Object(null),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _expressionService.GetExpression(), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_expression",
                Description = "Partially updates facial expression & gaze (eyebrow_ptn, eyes_ptn, eyes_open, eyes_blink, mouth_ptn, mouth_open, mouth_fixed, look_eyes_ptn, look_neck_ptn), safely clamping out-of-range values and syncing CharaMaker CvsDrawCtrl UI.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "eyebrow_ptn", SchemaBuilder.Prop("integer", "Eyebrow expression pattern index (0..eyebrow_max_ptn)") },
                    { "eyes_ptn", SchemaBuilder.Prop("integer", "Eye expression pattern index (0..eyes_max_ptn)") },
                    { "eyes_open", SchemaBuilder.Prop("number", "Eye openness (0.0 closed to 1.0 fully open; e.g. 0.55 for half-lidded)") },
                    { "eyes_blink", SchemaBuilder.Prop("boolean", "Enable/disable automatic blinking (set false during captures to prevent closed-eye frames)") },
                    { "mouth_ptn", SchemaBuilder.Prop("integer", "Mouth expression pattern index (0..mouth_max_ptn)") },
                    { "mouth_open", SchemaBuilder.Prop("number", "Mouth openness (0.0 closed to 1.0 fully open; automatically fixes mouth open rate)") },
                    { "mouth_fixed", SchemaBuilder.Prop("boolean", "Optional lock flag for mouth open rate (defaults to true when mouth_open is set)") },
                    { "look_eyes_ptn", SchemaBuilder.Prop("integer", "Eye gaze pattern (0=no_look, 1=target/camera, 2=away, 3=forward, 4=control)") },
                    { "look_neck_ptn", SchemaBuilder.Prop("integer", "Neck gaze pattern (0=animation, 1=target/camera, 2=away, 3=forward, 4=fix, 5=control)") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _expressionService.SetExpression(args), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "list_part_catalog",
                Description = "Searches and paginates installed vanilla and Sideloader mod parts via ChaListControl.GetCategoryInfo, returning {id, name, manifest, is_mod} plus total_count.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "category", SchemaBuilder.Prop("string", "Category alias: hair_back, hair_front, hair_side, hair_ext, hair_gloss, head, eyebrow, eyelashes, eyelashes_down, eye, eye_grad, eye_hl_up, eye_hl_down, eye_white, cheek, eyeshadow, lip, lipline (or any ChaListDefine.CategoryNo name)") },
                    { "search", SchemaBuilder.Prop("string", "Optional case-insensitive substring filter on part name, ID, or mod manifest") },
                    { "offset", SchemaBuilder.Prop("integer", "Pagination start offset (default 0)") },
                    { "limit", SchemaBuilder.Prop("integer", "Maximum items to return (default 50, max 200)") }
                }, "category"),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _partCatalogService.ListPartCatalog(
                    JsonArgs.GetString(args, "category", null),
                    JsonArgs.GetString(args, "search", string.Empty),
                    JsonArgs.GetInt(args, "offset", 0),
                    JsonArgs.GetInt(args, "limit", 50)), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "get_hair_parts",
                Description = "Gets hair gloss_id and all 4 hair slots (back=0, front=1, side=2, ext=3): id, name, base_color, start_color, end_color, outline_color, acs_color[], length, and no_shake.",
                InputSchema = SchemaBuilder.Object(null),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _hairFacePartService.GetHairParts(), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_hair_parts",
                Description = "Partially updates hair slots (back/front/side/ext or single slot) including id, base_color, start_color, end_color, outline_color, acs_color[], length, no_shake, and root gloss_id; reloads modified slots and syncs CharaMaker UI.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "back", SchemaBuilder.Prop("object", "Partial update for back hair (slot 0): {id, base_color, start_color, end_color, outline_color, acs_color, length, no_shake}") },
                    { "front", SchemaBuilder.Prop("object", "Partial update for front hair (slot 1): {id, base_color, start_color, end_color, outline_color, acs_color, length, no_shake}") },
                    { "side", SchemaBuilder.Prop("object", "Partial update for side hair (slot 2): {id, base_color, start_color, end_color, outline_color, acs_color, length, no_shake}") },
                    { "ext", SchemaBuilder.Prop("object", "Partial update for extension/ahoge hair (slot 3): {id, base_color, start_color, end_color, outline_color, acs_color, length, no_shake}") },
                    { "gloss_id", SchemaBuilder.Prop("integer", "Optional root hair gloss mask ID (category hair_gloss / mt_hairgloss)") },
                    { "slot", SchemaBuilder.Prop("string", "Optional single-slot shorthand ('back'|'front'|'side'|'ext' or 0..3) paired with top-level slot fields") },
                    { "id", SchemaBuilder.Prop("integer", "Single-slot shorthand hair part ID") },
                    { "base_color", SchemaBuilder.Prop("string", "Single-slot shorthand base color (#RRGGBB)") },
                    { "start_color", SchemaBuilder.Prop("string", "Single-slot shorthand top/root gradient color (#RRGGBB)") },
                    { "end_color", SchemaBuilder.Prop("string", "Single-slot shorthand tip gradient color (#RRGGBB)") },
                    { "outline_color", SchemaBuilder.Prop("string", "Single-slot shorthand outline color (#RRGGBB)") },
                    { "acs_color", SchemaBuilder.Prop("array", "Single-slot shorthand hair accessory color array") },
                    { "length", SchemaBuilder.Prop("number", "Single-slot shorthand hair length (0.0..1.0)") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _hairFacePartService.SetHairParts(args), 20000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "get_face_parts",
                Description = "Gets non-slider face parts and makeup: head_id, eyebrow, eyelashes/eyelines, eye_left/eye_right (pupil id/colors/gradation), hl_up/hl_down, sclera/white, cheek, eyeshadow, lip, lipline, and double_tooth.",
                InputSchema = SchemaBuilder.Object(null),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _hairFacePartService.GetFaceParts(), 15000))
            });

            _mcp.Register(new ToolDefinition
            {
                Name = "set_face_parts",
                Description = "Partially updates non-slider face parts & makeup (head_id, eyebrow_id/color, eyelashes_id/down_id/color, eye_left/eye_right/eye, hl_up/hl_down, cheek_id/color, eyeshadow_id/color, lip_id/color, lipline_id/color, double_tooth), refreshes rendering immediately, and syncs CharaMaker UI.",
                InputSchema = SchemaBuilder.Object(new Dictionary<string, object>
                {
                    { "head_id", SchemaBuilder.Prop("integer", "Head mesh ID (category head / bo_head)") },
                    { "eyebrow_id", SchemaBuilder.Prop("integer", "Eyebrow texture ID (category eyebrow)") },
                    { "eyebrow_color", SchemaBuilder.Prop("string", "Eyebrow color (#RRGGBB/#RRGGBBAA)") },
                    { "eyelashes_id", SchemaBuilder.Prop("integer", "Upper eyelashes/eyeline ID (category eyelashes / mt_eyeline_up)") },
                    { "eyelashes_down_id", SchemaBuilder.Prop("integer", "Lower eyelashes/eyeline ID (category eyelashes_down / mt_eyeline_down)") },
                    { "eyelashes_color", SchemaBuilder.Prop("string", "Eyelashes/eyeline color (#RRGGBB/#RRGGBBAA)") },
                    { "eye_left", SchemaBuilder.Prop("object", "Left pupil patch: {id, base_color, sub_color, grad_mask_id, grad_blend, grad_offset_y, grad_scale}") },
                    { "eye_right", SchemaBuilder.Prop("object", "Right pupil patch: {id, base_color, sub_color, grad_mask_id, grad_blend, grad_offset_y, grad_scale}") },
                    { "eye", SchemaBuilder.Prop("object", "Optional shorthand pupil patch applied to both eye_left and eye_right") },
                    { "hl_up_id", SchemaBuilder.Prop("integer", "Upper eye highlight ID (category eye_hl_up)") },
                    { "hl_up_color", SchemaBuilder.Prop("string", "Upper eye highlight color (#RRGGBB/#RRGGBBAA)") },
                    { "hl_up_y", SchemaBuilder.Prop("number", "Upper eye highlight vertical position (0.0..1.0)") },
                    { "hl_down_id", SchemaBuilder.Prop("integer", "Lower eye highlight ID (category eye_hl_down)") },
                    { "hl_down_color", SchemaBuilder.Prop("string", "Lower eye highlight color (#RRGGBB/#RRGGBBAA)") },
                    { "hl_down_y", SchemaBuilder.Prop("number", "Lower eye highlight vertical position (0.0..1.0)") },
                    { "cheek_id", SchemaBuilder.Prop("integer", "Cheek/blush makeup ID (category cheek)") },
                    { "cheek_color", SchemaBuilder.Prop("string", "Cheek/blush color (#RRGGBB/#RRGGBBAA)") },
                    { "eyeshadow_id", SchemaBuilder.Prop("integer", "Eyeshadow ID (category eyeshadow)") },
                    { "eyeshadow_color", SchemaBuilder.Prop("string", "Eyeshadow color (#RRGGBB/#RRGGBBAA)") },
                    { "lip_id", SchemaBuilder.Prop("integer", "Lip makeup ID (category lip)") },
                    { "lip_color", SchemaBuilder.Prop("string", "Lip color (#RRGGBB/#RRGGBBAA)") },
                    { "lipline_id", SchemaBuilder.Prop("integer", "Lip line texture ID (category lipline)") },
                    { "lipline_color", SchemaBuilder.Prop("string", "Lip line color (#RRGGBB/#RRGGBBAA)") },
                    { "double_tooth", SchemaBuilder.Prop("boolean", "Enable/disable cute fang (doubleTooth)") }
                }),
                Handler = args => ToolResult.Json(_host.InvokeOnMainThread(() => _hairFacePartService.SetFaceParts(args), 20000))
            });
        }
    }
}
