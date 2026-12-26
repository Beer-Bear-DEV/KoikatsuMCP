using System;
using System.Collections.Generic;
using System.Diagnostics;
using KoikatsuMCP.Contracts;

namespace KoikatsuMCP.Core.Protocol
{
    public sealed class ToolResult
    {
        public bool IsError { get; set; }
        public List<Dictionary<string, object>> Content { get; set; }

        public ToolResult()
        {
            Content = new List<Dictionary<string, object>>();
        }

        public static ToolResult Json(object payload)
        {
            var r = new ToolResult();
            r.Content.Add(new Dictionary<string, object>
            {
                { "type", "text" },
                { "text", MiniJson.Serialize(payload) }
            });
            return r;
        }

        public static ToolResult ImageWithMetadata(string base64Png, object metadata)
        {
            var r = new ToolResult();
            if (metadata != null)
            {
                r.Content.Add(new Dictionary<string, object>
                {
                    { "type", "text" },
                    { "text", MiniJson.Serialize(metadata) }
                });
            }
            if (!string.IsNullOrEmpty(base64Png))
            {
                r.Content.Add(new Dictionary<string, object>
                {
                    { "type", "image" },
                    { "data", base64Png },
                    { "mimeType", "image/png" }
                });
            }
            return r;
        }

        public static ToolResult Error(string message)
        {
            var r = new ToolResult { IsError = true };
            r.Content.Add(new Dictionary<string, object>
            {
                { "type", "text" },
                { "text", MiniJson.Serialize(new Dictionary<string, object>
                {
                    { "ok", false },
                    { "error", message ?? "Unknown error" }
                }) }
            });
            return r;
        }
    }

    public sealed class ToolDefinition
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public Dictionary<string, object> InputSchema { get; set; }
        public Func<Dictionary<string, object>, ToolResult> Handler { get; set; }
    }

    public static class SchemaBuilder
    {
        public static Dictionary<string, object> Object(
            Dictionary<string, object> properties,
            params string[] required)
        {
            var schema = new Dictionary<string, object>
            {
                { "type", "object" },
                { "properties", properties ?? new Dictionary<string, object>() }
            };
            if (required != null && required.Length > 0)
            {
                var reqList = new List<object>();
                foreach (string r in required) reqList.Add(r);
                schema["required"] = reqList;
            }
            return schema;
        }

        public static Dictionary<string, object> Prop(string type, string description)
        {
            return new Dictionary<string, object>
            {
                { "type", type },
                { "description", description }
            };
        }

        public static Dictionary<string, object> PropEnum(string description, params string[] values)
        {
            var list = new List<object>();
            foreach (string v in values) list.Add(v);
            return new Dictionary<string, object>
            {
                { "type", "string" },
                { "description", description },
                { "enum", list }
            };
        }
    }

    public sealed class McpProtocolHandler
    {
        private const string ProtocolVersion = "2025-03-26";
        private readonly IMcpHost _host;
        private readonly string _coreVersion;
        private readonly string _instructions;
        private readonly Dictionary<string, ToolDefinition> _tools = new Dictionary<string, ToolDefinition>(StringComparer.Ordinal);
        private readonly List<ToolDefinition> _toolOrder = new List<ToolDefinition>();
        private readonly string _sessionId = Guid.NewGuid().ToString("N");

        public McpProtocolHandler(IMcpHost host, string coreVersion, string instructions)
        {
            _host = host;
            _coreVersion = coreVersion;
            _instructions = instructions;
        }

        public void Register(ToolDefinition def)
        {
            if (def == null || string.IsNullOrEmpty(def.Name)) return;
            if (!_tools.ContainsKey(def.Name))
            {
                _toolOrder.Add(def);
            }
            _tools[def.Name] = def;
        }

        public int ToolCount { get { return _toolOrder.Count; } }

        public McpHttpResponse HandleMcpPost(McpHttpRequest req)
        {
            if (string.IsNullOrEmpty(req.Body))
            {
                return BuildJsonRpcError(null, -32700, "Empty request body");
            }

            object parsed;
            try
            {
                parsed = MiniJson.Deserialize(req.Body);
            }
            catch (Exception ex)
            {
                return BuildJsonRpcError(null, -32700, "JSON parse error: " + ex.Message);
            }

            var rpc = parsed as Dictionary<string, object>;
            if (rpc == null)
            {
                return BuildJsonRpcError(null, -32600, "Invalid JSON-RPC request object");
            }

            object id;
            bool hasId = rpc.TryGetValue("id", out id);
            string method = JsonArgs.GetString(rpc, "method", string.Empty);
            var @params = JsonArgs.AsObject(rpc.ContainsKey("params") ? rpc["params"] : null)
                ?? new Dictionary<string, object>();

            var sw = Stopwatch.StartNew();

            // JSON-RPC Notification (no id) -> 202 Accepted with empty body per Streamable HTTP spec
            if (!hasId || method.StartsWith("notifications/", StringComparison.Ordinal))
            {
                var accepted = McpHttpResponse.Empty(202, "Accepted");
                accepted.ExtraHeaders["Mcp-Session-Id"] = _sessionId;
                return accepted;
            }

            McpHttpResponse response;
            try
            {
                switch (method)
                {
                    case "initialize":
                        response = HandleInitialize(id);
                        break;
                    case "ping":
                        response = BuildJsonRpcResult(id, new Dictionary<string, object>());
                        break;
                    case "tools/list":
                        response = HandleToolsList(id);
                        break;
                    case "tools/call":
                        response = HandleToolsCall(id, @params);
                        break;
                    default:
                        response = BuildJsonRpcError(id, -32601, "Method not found: " + method);
                        break;
                }
            }
            catch (Exception ex)
            {
                _host.LogError("MCP method '" + method + "' failed: " + ex);
                response = BuildJsonRpcError(id, -32603, ex.Message);
            }

            sw.Stop();
            response.ExtraHeaders["Mcp-Session-Id"] = _sessionId;

            if (method == "tools/call")
            {
                string toolName = JsonArgs.GetString(@params, "name", "?");
                _host.LogInfo("[MCP] tools/call:" + toolName + " (" + sw.ElapsedMilliseconds + "ms)");
            }
            else
            {
                _host.LogInfo("[MCP] " + method + " (" + sw.ElapsedMilliseconds + "ms)");
            }

            return response;
        }

        private McpHttpResponse HandleInitialize(object id)
        {
            var result = new Dictionary<string, object>
            {
                { "protocolVersion", ProtocolVersion },
                { "capabilities", new Dictionary<string, object>
                    {
                        { "tools", new Dictionary<string, object> { { "listChanged", false } } }
                    }
                },
                { "serverInfo", new Dictionary<string, object>
                    {
                        { "name", "KoikatsuMCP" },
                        { "version", _coreVersion }
                    }
                },
                { "instructions", _instructions }
            };
            return BuildJsonRpcResult(id, result);
        }

        private McpHttpResponse HandleToolsList(object id)
        {
            var list = new List<object>();
            foreach (ToolDefinition def in _toolOrder)
            {
                list.Add(new Dictionary<string, object>
                {
                    { "name", def.Name },
                    { "description", def.Description },
                    { "inputSchema", def.InputSchema ?? SchemaBuilder.Object(null) }
                });
            }
            return BuildJsonRpcResult(id, new Dictionary<string, object> { { "tools", list } });
        }

        private McpHttpResponse HandleToolsCall(object id, Dictionary<string, object> @params)
        {
            string name = JsonArgs.GetString(@params, "name", string.Empty);
            if (string.IsNullOrEmpty(name))
            {
                return BuildJsonRpcError(id, -32602, "Missing required parameter 'name'");
            }

            ToolDefinition def;
            if (!_tools.TryGetValue(name, out def))
            {
                return BuildJsonRpcError(id, -32602, "Unknown tool: " + name);
            }

            var toolArgs = JsonArgs.AsObject(@params.ContainsKey("arguments") ? @params["arguments"] : null)
                ?? new Dictionary<string, object>();

            ToolResult toolRes;
            try
            {
                toolRes = def.Handler(toolArgs) ?? ToolResult.Error("Tool returned null result");
            }
            catch (Exception ex)
            {
                Exception root = ex.InnerException ?? ex;
                if (root is ArgumentException || root is InvalidOperationException || root is System.IO.FileNotFoundException)
                {
                    _host.LogWarning("Tool '" + name + "' rejected: " + root.Message);
                }
                else
                {
                    _host.LogError("Tool '" + name + "' unexpected exception: " + ex);
                }
                toolRes = ToolResult.Error(root.Message);
            }

            var contentList = new List<object>();
            foreach (var item in toolRes.Content)
            {
                contentList.Add(item);
            }

            var result = new Dictionary<string, object>
            {
                { "content", contentList }
            };
            if (toolRes.IsError)
            {
                result["isError"] = true;
            }
            return BuildJsonRpcResult(id, result);
        }

        private static McpHttpResponse BuildJsonRpcResult(object id, object result)
        {
            var payload = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "result", result }
            };
            return McpHttpResponse.Json(200, MiniJson.Serialize(payload));
        }

        private static McpHttpResponse BuildJsonRpcError(object id, int code, string message)
        {
            var payload = new Dictionary<string, object>
            {
                { "jsonrpc", "2.0" },
                { "id", id },
                { "error", new Dictionary<string, object>
                    {
                        { "code", code },
                        { "message", message ?? "Error" }
                    }
                }
            };
            return McpHttpResponse.Json(200, MiniJson.Serialize(payload));
        }
    }
}
