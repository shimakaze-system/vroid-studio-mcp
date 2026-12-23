using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace VroidStudioMcp;

/// <summary>
/// Thin Streamable HTTP listener wrapping <see cref="McpProtocol"/> on 127.0.0.1:17891 via HttpListener.
/// Enforces loopback access, Origin CSRF validation, body size cap, ThreadPool dispatch, and session revocation.
/// </summary>
public static class McpHost
{
    public const int Port = 17891;
    private const int MaxRequestBytes = 16 * 1024 * 1024;

    private static HttpListener _listener;
    private static volatile bool _running;
    private static bool _loopbackOnly = true;
    private static readonly ConcurrentDictionary<string, byte> ActiveSessions = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> ClosedSessions = new(StringComparer.Ordinal);

    private static readonly McpProtocol Protocol = new(
        execute: Dispatch,
        getRotationModes: CameraApi.RotationModesText,
        devToolsEnabled: () => ServerSettings.DevTools,
        maxBatchOps: () => ServerSettings.MaxBatchOps,
        getInFlight: GetInFlightInfo,
        serverVersion: Plugin.Version,
        hostIsUnix: WinePaths.IsWine);

    public static void Start()
    {
        if (!ServerSettings.Enabled) { PluginLog.LogInfo("mcp: disabled"); return; }
        if (!ServerSettings.TryParse(ServerSettings.McpAddress, out var host, out var port))
        { PluginLog.LogError($"mcp: bad address '{ServerSettings.McpAddress}'"); return; }
        try
        {
            var prefixHost = (host == "0.0.0.0" || host == "*" || host == "+") ? "+" : host;
            _loopbackOnly = IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
            // Bind root prefix so Wine's http.sys delivers non-/mcp probes (e.g. /.well-known/*)
            // into Handle() for an immediate 404 instead of hanging with 0 bytes received.
            var prefix = $"http://{prefixHost}:{port}/";
            _listener = new HttpListener();
            _listener.Prefixes.Add(prefix);
            _listener.IgnoreWriteExceptions = true;
            _listener.Start();
            _running = true;
            new Thread(() => AcceptLoop(_listener)) { IsBackground = true, Name = "vroid-studio-mcp-http" }.Start();
            PluginLog.LogInfo($"mcp: http://{prefixHost}:{port}/mcp");
        }
        catch (Exception e) { PluginLog.LogError($"mcp start failed: {e.Message}"); }
    }

    public static void Stop()
    {
        _running = false;
        try { _listener?.Stop(); } catch { }
        _listener = null;
    }

    public static void Restart() { Stop(); Start(); }

    private static McpDispatchResult Dispatch(string method, string[] args)
    {
        var r = CommandDispatcher.Submit(method, args).GetAwaiter().GetResult();
        return new McpDispatchResult
        {
            Ok = r.Ok,
            Result = r.Result,
            Error = r.Error,
            Image = ToBlock(r.Image),
            Images = r.Images?.Select(ToBlock).ToList(),
        };
    }

    private static McpImageBlock ToBlock(CommandDispatcher.ImagePayload p) =>
        p == null ? null : new McpImageBlock
        {
            Bytes = p.Bytes,
            MimeType = p.MimeType ?? "image/png",
            Width = p.Width,
            Height = p.Height,
            Label = p.Label,
        };

    private static Dictionary<string, object> GetInFlightInfo()
    {
        var d = new Dictionary<string, object>();
        if (CommandDispatcher.TryGetInFlight(out var inflight, out var secs) && secs > 3)
        {
            d["inflight"] = inflight;
            d["inflight_seconds"] = Math.Round(secs, 1);
        }
        d["queued"] = CommandDispatcher.QueueDepth;
        return d;
    }

    private static void AcceptLoop(HttpListener listener)
    {
        while (_running)
        {
            HttpListenerContext context;
            try { context = listener.GetContext(); }
            catch (Exception e) { if (_running) PluginLog.LogError($"mcp accept: {e.Message}"); else break; continue; }
            ThreadPool.QueueUserWorkItem(_ => Handle(context));
        }
    }

    private static void Handle(HttpListenerContext context)
    {
        var response = context.Response;
        try
        {
            // Force connection close: keep-alive under Wine's HttpListener leaks accepted connections.
            response.KeepAlive = false;
            var request = context.Request;

            var remote = request.RemoteEndPoint?.Address;
            if (_loopbackOnly && remote != null && !IPAddress.IsLoopback(remote))
            {
                WriteEmpty(response, 403);
                return;
            }

            var origin = request.Headers["Origin"];
            if (!McpProtocol.IsAllowedOrigin(origin, _loopbackOnly))
            {
                WriteEmpty(response, 403);
                return;
            }
            if (!string.IsNullOrEmpty(origin))
            {
                response.Headers["Access-Control-Allow-Origin"] = origin;
                response.Headers["Vary"] = "Origin";
            }
            else if (!_loopbackOnly)
            {
                response.Headers["Access-Control-Allow-Origin"] = "*";
            }
            response.Headers["Access-Control-Expose-Headers"] = "Mcp-Session-Id";

            if (!McpProtocol.IsMcpEndpointPath(request.Url?.AbsolutePath))
            {
                WriteEmpty(response, 404);
                return;
            }

            if (request.HttpMethod == "OPTIONS")
            {
                response.Headers["Access-Control-Allow-Methods"] = "POST, DELETE, OPTIONS";
                response.Headers["Access-Control-Allow-Headers"] = "Content-Type, Mcp-Session-Id, MCP-Protocol-Version";
                WriteEmpty(response, 204);
                return;
            }

            var reqSession = request.Headers["Mcp-Session-Id"];
            if (request.HttpMethod == "DELETE")
            {
                if (!string.IsNullOrEmpty(reqSession))
                {
                    ActiveSessions.TryRemove(reqSession, out _);
                    ClosedSessions[reqSession] = 0;
                }
                WriteEmpty(response, 200);
                return;
            }

            if (request.HttpMethod != "POST")
            {
                response.Headers["Allow"] = "POST, DELETE, OPTIONS";
                WriteEmpty(response, 405);
                return;
            }

            if (!string.IsNullOrEmpty(reqSession) && ClosedSessions.ContainsKey(reqSession))
            {
                WriteEmpty(response, 404);
                return;
            }

            if (!TryReadBody(request, out var body))
            {
                WriteEmpty(response, 413);
                return;
            }

            string reply;
            string sessionId;
            try { reply = Protocol.Process(body, out sessionId); }
            catch (JsonException e)
            {
                sessionId = null;
                reply = MiniJson.Serialize(new Dictionary<string, object>
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = null,
                    ["error"] = new Dictionary<string, object> { ["code"] = -32700, ["message"] = "Parse error: " + e.Message },
                }, false);
            }

            response.ContentType = "application/json";
            if (sessionId != null)
            {
                ActiveSessions[sessionId] = 0;
                response.Headers["Mcp-Session-Id"] = sessionId;
            }
            if (reply == null)
            {
                WriteEmpty(response, 202);
                return;
            }

            var bytes = Encoding.UTF8.GetBytes(reply);
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
            response.Close();
        }
        catch (Exception e)
        {
            PluginLog.LogError($"mcp handler: {e.Message}");
            try { WriteEmpty(response, 500); } catch { }
        }
    }

    private static bool TryReadBody(HttpListenerRequest request, out string body)
    {
        body = null;
        if (request.ContentLength64 > MaxRequestBytes) return false;
        using var ms = new MemoryStream();
        var buf = new byte[16 * 1024];
        int read;
        long total = 0;
        while ((read = request.InputStream.Read(buf, 0, buf.Length)) > 0)
        {
            total += read;
            if (total > MaxRequestBytes) return false;
            ms.Write(buf, 0, read);
        }
        body = Encoding.UTF8.GetString(ms.ToArray());
        return true;
    }

    private static void WriteEmpty(HttpListenerResponse response, int statusCode)
    {
        response.StatusCode = statusCode;
        response.ContentLength64 = 0;
        response.Close();
    }
}
