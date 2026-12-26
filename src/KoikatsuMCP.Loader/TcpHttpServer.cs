using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using KoikatsuMCP.Contracts;

namespace KoikatsuMCP.Loader
{
    internal sealed class TcpHttpServer
    {
        private sealed class HttpProtocolException : Exception
        {
            public readonly int StatusCode;
            public readonly string StatusText;

            public HttpProtocolException(int statusCode, string statusText, string message)
                : base(message)
            {
                StatusCode = statusCode;
                StatusText = statusText;
            }
        }

        private readonly string _configuredBindAddress;
        private readonly int _port;
        private readonly bool _allowNonLoopbackBind;
        private readonly HashSet<string> _allowedOrigins;
        private readonly Func<McpHttpRequest, McpHttpResponse> _handler;
        private readonly Action<string> _logInfo;
        private readonly Action<string> _logWarning;
        private readonly Action<string> _logError;

        private readonly object _clientsLock = new object();
        private readonly HashSet<TcpClient> _activeClients = new HashSet<TcpClient>();

        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;
        private string _effectiveBindAddress;

        private const int MaxHeaderBytes = 64 * 1024;
        private const int MaxBodyBytes = 32 * 1024 * 1024;
        private const int MaxConcurrentClients = 16;

        public TcpHttpServer(
            string bindAddress,
            int port,
            string allowedOriginsCsv,
            bool allowNonLoopbackBind,
            Func<McpHttpRequest, McpHttpResponse> handler,
            Action<string> logInfo,
            Action<string> logWarning,
            Action<string> logError)
        {
            _configuredBindAddress = string.IsNullOrEmpty(bindAddress) ? "127.0.0.1" : bindAddress.Trim();
            _effectiveBindAddress = "127.0.0.1";
            _port = port;
            _allowNonLoopbackBind = allowNonLoopbackBind;
            _allowedOrigins = ParseAllowedOrigins(allowedOriginsCsv);
            _handler = handler;
            _logInfo = logInfo;
            _logWarning = logWarning;
            _logError = logError;
        }

        public bool IsRunning { get { return _running; } }
        public string EffectiveBindAddress { get { return _effectiveBindAddress; } }

        public void Start()
        {
            if (_running) return;
            IPAddress ip;
            if (!IPAddress.TryParse(_configuredBindAddress, out ip))
            {
                if (_logWarning != null)
                {
                    _logWarning("[Security] Invalid BindAddress '" + _configuredBindAddress + "'. Falling back to 127.0.0.1.");
                }
                ip = IPAddress.Loopback;
            }

            if (!IPAddress.IsLoopback(ip))
            {
                if (!_allowNonLoopbackBind)
                {
                    if (_logWarning != null)
                    {
                        _logWarning("[Security] BindAddress '" + ip + "' is non-loopback while [Security] AllowNonLoopbackBind=false. Forcing loopback fallback to 127.0.0.1.");
                    }
                    ip = IPAddress.Loopback;
                }
                else if (_logWarning != null)
                {
                    _logWarning("[Security] WARNING: Binding MCP HTTP server to non-loopback address " + ip + ":" + _port
                        + " (AllowNonLoopbackBind=true). Any host on the reachable network can issue unauthenticated MCP requests.");
                }
            }

            _effectiveBindAddress = ip.ToString();

            var listener = new TcpListener(ip, _port);
            listener.ExclusiveAddressUse = true;
            try
            {
                listener.Start();
            }
            catch (SocketException sex)
            {
                try { listener.Stop(); } catch { }
                if (sex.SocketErrorCode == SocketError.AddressAlreadyInUse)
                {
                    if (_logError != null)
                    {
                        _logError("Port " + _port + " on " + ip + " is already in use. Close the conflicting process or change [Server] Port in BepInEx/config/com.koikatsu.mcp.cfg and restart Koikatsu.");
                    }
                }
                throw;
            }

            _listener = listener;
            _running = true;

            _acceptThread = new Thread(AcceptLoop);
            _acceptThread.IsBackground = true;
            _acceptThread.Name = "KoikatsuMCP-HttpAccept";
            _acceptThread.Start();

            if (_logInfo != null)
            {
                _logInfo("MCP HTTP Server listening on http://" + ip + ":" + _port + "/mcp");
            }
        }

        public void Stop()
        {
            if (!_running && _listener == null) return;
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }

            List<TcpClient> clientsToClose;
            lock (_clientsLock)
            {
                clientsToClose = new List<TcpClient>(_activeClients);
                _activeClients.Clear();
            }
            for (int i = 0; i < clientsToClose.Count; i++)
            {
                try { clientsToClose[i].Close(); } catch { }
            }

            try
            {
                if (_acceptThread != null && _acceptThread.IsAlive)
                {
                    _acceptThread.Join(1000);
                }
            }
            catch { }
            _listener = null;
            _acceptThread = null;
            if (_logInfo != null)
            {
                _logInfo("MCP HTTP Server stopped.");
            }
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    bool accepted = false;
                    lock (_clientsLock)
                    {
                        if (_running && _activeClients.Count < MaxConcurrentClients)
                        {
                            _activeClients.Add(client);
                            accepted = true;
                        }
                    }

                    if (!accepted)
                    {
                        RejectBusyClient(client);
                        continue;
                    }

                    ThreadPool.QueueUserWorkItem(HandleClient, client);
                }
                catch (SocketException)
                {
                    if (!_running) break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (_running && _logError != null)
                    {
                        _logError("HTTP accept error: " + ex.Message);
                    }
                    Thread.Sleep(50);
                }
            }
        }

        private static void RejectBusyClient(TcpClient client)
        {
            try
            {
                client.SendTimeout = 1000;
                using (NetworkStream stream = client.GetStream())
                {
                    var resp = McpHttpResponse.Json(503, "{\"error\":\"Too many concurrent HTTP connections\"}", "Service Unavailable");
                    WriteHttpResponse(stream, resp, null);
                }
            }
            catch { }
            finally
            {
                try { client.Close(); } catch { }
            }
        }

        private void HandleClient(object state)
        {
            var client = (TcpClient)state;
            try
            {
                client.ReceiveTimeout = 30000;
                client.SendTimeout = 30000;
                using (NetworkStream stream = client.GetStream())
                {
                    McpHttpRequest req;
                    try
                    {
                        req = ReadHttpRequest(stream, client);
                    }
                    catch (HttpProtocolException hpe)
                    {
                        var errResp = McpHttpResponse.Json(hpe.StatusCode, "{\"error\":" + QuoteJson(hpe.Message) + "}", hpe.StatusText);
                        WriteHttpResponse(stream, errResp, null);
                        return;
                    }

                    if (req == null)
                    {
                        return;
                    }

                    string hostHeader = req.GetHeader("Host");
                    if (!IsAllowedHost(hostHeader))
                    {
                        if (_logWarning != null)
                        {
                            _logWarning("[Security] Rejected request with disallowed Host header: '" + (hostHeader ?? string.Empty) + "' from " + req.RemoteEndPoint);
                        }
                        WriteHttpResponse(stream, McpHttpResponse.Json(403, "{\"error\":\"Forbidden Host header\"}", "Forbidden"), null);
                        return;
                    }

                    string originHeader = req.GetHeader("Origin");
                    string echoedOrigin = null;
                    if (!string.IsNullOrEmpty(originHeader))
                    {
                        if (!IsAllowedOrigin(originHeader))
                        {
                            if (_logWarning != null)
                            {
                                _logWarning("[Security] Rejected request with disallowed Origin header: '" + originHeader + "' from " + req.RemoteEndPoint);
                            }
                            WriteHttpResponse(stream, McpHttpResponse.Json(403, "{\"error\":\"Forbidden Origin header\"}", "Forbidden"), null);
                            return;
                        }
                        echoedOrigin = originHeader.Trim();
                    }

                    McpHttpResponse resp;
                    if (string.Equals(req.Method, "OPTIONS", StringComparison.OrdinalIgnoreCase))
                    {
                        resp = McpHttpResponse.Empty(204, "No Content");
                    }
                    else
                    {
                        try
                        {
                            resp = _handler(req) ?? McpHttpResponse.Json(500, "{\"error\":\"Null handler response\"}");
                        }
                        catch (Exception ex)
                        {
                            if (_logError != null) _logError("Request handler error: " + ex);
                            resp = McpHttpResponse.Json(500, "{\"error\":" + QuoteJson(ex.Message) + "}");
                        }
                    }

                    WriteHttpResponse(stream, resp, echoedOrigin);
                }
            }
            catch (IOException)
            {
                // Client disconnected early
            }
            catch (ObjectDisposedException)
            {
                // Socket closed during server shutdown
            }
            catch (Exception ex)
            {
                if (_running && _logError != null)
                {
                    _logError("HTTP client error: " + ex.Message);
                }
            }
            finally
            {
                lock (_clientsLock)
                {
                    _activeClients.Remove(client);
                }
                try { client.Close(); } catch { }
            }
        }

        private bool IsAllowedHost(string hostHeader)
        {
            if (string.IsNullOrEmpty(hostHeader)) return true;
            string trimmed = hostHeader.Trim();
            if (trimmed.Length == 0) return true;
            if (trimmed.IndexOf('\r') >= 0 || trimmed.IndexOf('\n') >= 0 || trimmed.IndexOf('/') >= 0 || trimmed.IndexOf('@') >= 0)
            {
                return false;
            }

            string hostPart;
            string portPart = null;
            bool bracketedIpv6 = false;

            if (trimmed[0] == '[')
            {
                int closeIdx = trimmed.IndexOf(']');
                if (closeIdx <= 1) return false;
                hostPart = trimmed.Substring(1, closeIdx - 1);
                bracketedIpv6 = true;
                if (closeIdx + 1 < trimmed.Length)
                {
                    if (trimmed[closeIdx + 1] != ':') return false;
                    portPart = trimmed.Substring(closeIdx + 2);
                }
            }
            else
            {
                int firstColon = trimmed.IndexOf(':');
                if (firstColon >= 0)
                {
                    if (trimmed.IndexOf(':', firstColon + 1) >= 0) return false;
                    hostPart = trimmed.Substring(0, firstColon);
                    portPart = trimmed.Substring(firstColon + 1);
                }
                else
                {
                    hostPart = trimmed;
                }
            }

            if (portPart != null)
            {
                int parsedPort;
                if (!int.TryParse(portPart, NumberStyles.None, CultureInfo.InvariantCulture, out parsedPort) || parsedPort != _port)
                {
                    return false;
                }
            }

            if (bracketedIpv6)
            {
                if (string.Equals(hostPart, "::1", StringComparison.OrdinalIgnoreCase)) return true;
                if (_allowNonLoopbackBind && string.Equals(hostPart, _effectiveBindAddress, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }

            if (string.Equals(hostPart, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(hostPart, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (_allowNonLoopbackBind)
            {
                if (string.Equals(hostPart, _effectiveBindAddress, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                // When explicitly bound to wildcard 0.0.0.0 / ::, permit numeric IP literals while still blocking external DNS names
                if (string.Equals(_effectiveBindAddress, "0.0.0.0", StringComparison.Ordinal) ||
                    string.Equals(_effectiveBindAddress, "::", StringComparison.Ordinal))
                {
                    IPAddress parsedIp;
                    if (IPAddress.TryParse(hostPart, out parsedIp)) return true;
                }
            }

            return false;
        }

        private bool IsAllowedOrigin(string originHeader)
        {
            if (string.IsNullOrEmpty(originHeader)) return true;
            string trimmed = originHeader.Trim();
            if (trimmed.Length == 0) return false;
            if (trimmed.IndexOf('\r') >= 0 || trimmed.IndexOf('\n') >= 0) return false;
            if (string.Equals(trimmed, "*", StringComparison.Ordinal)) return false;

            string normalized = trimmed.TrimEnd('/');
            if (_allowedOrigins.Contains(normalized))
            {
                return true;
            }

            Uri uri;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out uri))
            {
                return false;
            }

            if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            {
                return false;
            }
            if (!string.IsNullOrEmpty(uri.AbsolutePath) && uri.AbsolutePath != "/")
            {
                return false;
            }

            string host = uri.Host ?? string.Empty;
            return string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
        }

        private static HashSet<string> ParseAllowedOrigins(string csv)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(csv)) return set;
            string[] parts = csv.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string item = parts[i].Trim().TrimEnd('/');
                if (item.Length == 0 || item == "*" || item.IndexOf('\r') >= 0 || item.IndexOf('\n') >= 0)
                {
                    continue;
                }
                set.Add(item);
            }
            return set;
        }

        private static McpHttpRequest ReadHttpRequest(NetworkStream stream, TcpClient client)
        {
            // Read raw bytes until \r\n\r\n
            var headerBuf = new MemoryStream();
            var single = new byte[1];
            int matchState = 0;
            bool foundHeaderEnd = false;
            while (headerBuf.Length < MaxHeaderBytes)
            {
                int r = stream.Read(single, 0, 1);
                if (r <= 0)
                {
                    return null;
                }
                byte b = single[0];
                headerBuf.WriteByte(b);
                if (matchState == 0 && b == '\r') matchState = 1;
                else if (matchState == 1 && b == '\n') matchState = 2;
                else if (matchState == 2 && b == '\r') matchState = 3;
                else if (matchState == 3 && b == '\n')
                {
                    foundHeaderEnd = true;
                    break;
                }
                else matchState = (b == '\r') ? 1 : 0;
            }

            if (!foundHeaderEnd)
            {
                throw new HttpProtocolException(431, "Request Header Fields Too Large",
                    "HTTP request headers exceed maximum allowed size (" + MaxHeaderBytes + " bytes).");
            }

            string headerText = Encoding.ASCII.GetString(headerBuf.ToArray());
            string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0 || string.IsNullOrEmpty(lines[0])) return null;

            string[] reqLine = lines[0].Split(' ');
            if (reqLine.Length < 2)
            {
                throw new HttpProtocolException(400, "Bad Request", "Malformed HTTP request line.");
            }

            string rawTarget = reqLine[1];
            string path = rawTarget;
            string query = string.Empty;
            int qIdx = rawTarget.IndexOf('?');
            if (qIdx >= 0)
            {
                path = rawTarget.Substring(0, qIdx);
                query = rawTarget.Substring(qIdx + 1);
            }

            var req = new McpHttpRequest
            {
                Method = reqLine[0].Trim().ToUpperInvariant(),
                Path = path,
                QueryString = query,
                RemoteEndPoint = client.Client != null && client.Client.RemoteEndPoint != null
                    ? client.Client.RemoteEndPoint.ToString()
                    : "unknown"
            };

            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line)) continue;
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string key = line.Substring(0, colon).Trim();
                string val = line.Substring(colon + 1).Trim();
                req.Headers[key] = val;
            }

            string te = req.GetHeader("Transfer-Encoding");
            bool isChunked = !string.IsNullOrEmpty(te) && te.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0;

            long contentLength = 0;
            if (!isChunked)
            {
                string clHeader = req.GetHeader("Content-Length");
                if (clHeader != null)
                {
                    string clTrimmed = clHeader.Trim();
                    if (!long.TryParse(clTrimmed, NumberStyles.None, CultureInfo.InvariantCulture, out contentLength))
                    {
                        throw new HttpProtocolException(400, "Bad Request", "Invalid Content-Length header.");
                    }
                    if (contentLength > MaxBodyBytes)
                    {
                        throw new HttpProtocolException(413, "Payload Too Large",
                            "Request body exceeds maximum allowed size (" + MaxBodyBytes + " bytes).");
                    }
                }
            }

            string expect = req.GetHeader("Expect");
            if (!string.IsNullOrEmpty(expect) && expect.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                byte[] cont = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                stream.Write(cont, 0, cont.Length);
                stream.Flush();
            }

            if (isChunked)
            {
                byte[] bodyBytes = ReadChunkedBody(stream);
                req.Body = Encoding.UTF8.GetString(bodyBytes);
            }
            else if (contentLength > 0)
            {
                byte[] bodyBytes = ReadExactBytes(stream, (int)contentLength);
                req.Body = Encoding.UTF8.GetString(bodyBytes);
            }

            return req;
        }

        private static byte[] ReadExactBytes(Stream stream, int count)
        {
            byte[] buffer = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buffer, offset, count - offset);
                if (read <= 0) throw new EndOfStreamException("Unexpected EOF while reading HTTP body.");
                offset += read;
            }
            return buffer;
        }

        private static string ReadAsciiLine(Stream stream)
        {
            var sb = new StringBuilder();
            int prev = -1;
            while (sb.Length < 4096)
            {
                int b = stream.ReadByte();
                if (b < 0) break;
                if (prev == '\r' && b == '\n')
                {
                    if (sb.Length > 0) sb.Length -= 1;
                    break;
                }
                sb.Append((char)b);
                prev = b;
            }
            return sb.ToString();
        }

        private static byte[] ReadChunkedBody(Stream stream)
        {
            var ms = new MemoryStream();
            while (true)
            {
                string sizeLine = ReadAsciiLine(stream).Trim();
                int semi = sizeLine.IndexOf(';');
                if (semi >= 0) sizeLine = sizeLine.Substring(0, semi).Trim();
                int chunkSize;
                if (!int.TryParse(sizeLine, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out chunkSize) || chunkSize < 0)
                {
                    throw new HttpProtocolException(400, "Bad Request", "Malformed chunked transfer encoding.");
                }
                if (chunkSize == 0)
                {
                    // Consume trailing CRLF / trailer headers
                    while (!string.IsNullOrEmpty(ReadAsciiLine(stream))) { }
                    break;
                }
                if (ms.Length + chunkSize > MaxBodyBytes)
                {
                    throw new HttpProtocolException(413, "Payload Too Large",
                        "Chunked request body exceeds maximum allowed size (" + MaxBodyBytes + " bytes).");
                }
                byte[] chunk = ReadExactBytes(stream, chunkSize);
                ms.Write(chunk, 0, chunk.Length);
                ReadAsciiLine(stream); // trailing CRLF
            }
            return ms.ToArray();
        }

        private static void WriteHttpResponse(NetworkStream stream, McpHttpResponse resp, string allowedOriginToEcho)
        {
            byte[] bodyBytes = string.IsNullOrEmpty(resp.Body)
                ? new byte[0]
                : Encoding.UTF8.GetBytes(resp.Body);

            var sb = new StringBuilder();
            sb.Append("HTTP/1.1 ").Append(resp.StatusCode).Append(' ')
              .Append(string.IsNullOrEmpty(resp.StatusText) ? "OK" : resp.StatusText).Append("\r\n");
            sb.Append("Content-Type: ").Append(string.IsNullOrEmpty(resp.ContentType) ? "application/json; charset=utf-8" : resp.ContentType).Append("\r\n");
            sb.Append("Content-Length: ").Append(bodyBytes.Length).Append("\r\n");
            if (!string.IsNullOrEmpty(allowedOriginToEcho))
            {
                sb.Append("Access-Control-Allow-Origin: ").Append(allowedOriginToEcho).Append("\r\n");
                sb.Append("Vary: Origin\r\n");
                sb.Append("Access-Control-Allow-Methods: GET, POST, DELETE, OPTIONS\r\n");
                sb.Append("Access-Control-Allow-Headers: Content-Type, Accept, Mcp-Session-Id, MCP-Protocol-Version\r\n");
                sb.Append("Access-Control-Expose-Headers: Mcp-Session-Id\r\n");
            }
            sb.Append("Connection: close\r\n");

            if (resp.ExtraHeaders != null)
            {
                foreach (var kv in resp.ExtraHeaders)
                {
                    sb.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
                }
            }
            sb.Append("\r\n");

            byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (bodyBytes.Length > 0)
            {
                stream.Write(bodyBytes, 0, bodyBytes.Length);
            }
            stream.Flush();
        }

        private static string QuoteJson(string s)
        {
            if (s == null) return "null";
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n") + "\"";
        }
    }
}
