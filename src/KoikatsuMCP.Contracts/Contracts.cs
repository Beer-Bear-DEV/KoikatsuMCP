using System;
using System.Collections.Generic;

namespace KoikatsuMCP.Contracts
{
    public sealed class McpHttpRequest
    {
        public string Method { get; set; }
        public string Path { get; set; }
        public string QueryString { get; set; }
        public Dictionary<string, string> Headers { get; set; }
        public string Body { get; set; }
        public string RemoteEndPoint { get; set; }

        public McpHttpRequest()
        {
            Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Body = string.Empty;
        }

        public string GetHeader(string name)
        {
            if (string.IsNullOrEmpty(name) || Headers == null) return null;
            string value;
            return Headers.TryGetValue(name, out value) ? value : null;
        }
    }

    public sealed class McpHttpResponse
    {
        public int StatusCode { get; set; }
        public string StatusText { get; set; }
        public string ContentType { get; set; }
        public string Body { get; set; }
        public Dictionary<string, string> ExtraHeaders { get; set; }

        public McpHttpResponse()
        {
            StatusCode = 200;
            StatusText = "OK";
            ContentType = "application/json; charset=utf-8";
            Body = string.Empty;
            ExtraHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        public static McpHttpResponse Json(int statusCode, string body, string statusText = null)
        {
            return new McpHttpResponse
            {
                StatusCode = statusCode,
                StatusText = statusText ?? DefaultReason(statusCode),
                ContentType = "application/json; charset=utf-8",
                Body = body ?? string.Empty
            };
        }

        public static McpHttpResponse Empty(int statusCode, string statusText = null)
        {
            return new McpHttpResponse
            {
                StatusCode = statusCode,
                StatusText = statusText ?? DefaultReason(statusCode),
                ContentType = "text/plain; charset=utf-8",
                Body = string.Empty
            };
        }

        private static string DefaultReason(int code)
        {
            switch (code)
            {
                case 200: return "OK";
                case 202: return "Accepted";
                case 204: return "No Content";
                case 400: return "Bad Request";
                case 403: return "Forbidden";
                case 404: return "Not Found";
                case 405: return "Method Not Allowed";
                case 413: return "Payload Too Large";
                case 431: return "Request Header Fields Too Large";
                case 500: return "Internal Server Error";
                case 503: return "Service Unavailable";
                default: return "OK";
            }
        }
    }

    public interface IMcpHost
    {
        string PluginVersion { get; }
        string BindAddress { get; }
        int Port { get; }
        int CoreLoadCount { get; }
        string CoreDllPath { get; }
        string UserDataMcpDir { get; }
        string PluginDir { get; }
        string GameRootDir { get; }
        string BlenderToolsDir { get; }
        bool IsHotReloadEnabled { get; }
        string ConfiguredBlenderExe { get; }
        string ConfiguredPythonExe { get; }
        string AdditionalAllowedRoots { get; }
        bool AllowExternalReadPaths { get; }
        bool RunInBackground { get; set; }

        T InvokeOnMainThread<T>(Func<T> func, int timeoutMs);
        void InvokeOnMainThread(Action action, int timeoutMs);

        bool TryHotReload(out string message);

        void LogInfo(string message);
        void LogWarning(string message);
        void LogError(string message);
    }

    public interface IKoikatsuMcpCore
    {
        string CoreVersion { get; }
        void Initialize(IMcpHost host);
        McpHttpResponse HandleHttpRequest(McpHttpRequest request);
        void Shutdown();
    }
}
