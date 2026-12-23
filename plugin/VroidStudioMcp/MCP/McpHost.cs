using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace VroidStudioMcp;

/// <summary>
/// Thin Streamable HTTP listener wrapping <see cref="McpProtocol"/> on 127.0.0.1:17891 via TcpListener.
/// Bypasses Wine's HttpListener/httpapi.dll stall while enforcing loopback access, Origin CSRF validation,
/// body size cap, ThreadPool dispatch, explicit Content-Length, Connection: close, and session revocation.
/// </summary>
public static class McpHost
{
    public const int Port = 17891;
    private const int MaxRequestBytes = 16 * 1024 * 1024;
    private const int SocketTimeoutMs = 30_000;

    private static TcpListener _listener;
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
            var ip = ResolveHost(host);
            _loopbackOnly = IPAddress.IsLoopback(ip);
            _listener = new TcpListener(ip, port);
            _listener.Start(128);
            _running = true;
            new Thread(() => AcceptLoop(_listener)) { IsBackground = true, Name = "vroid-studio-mcp-http" }.Start();
            PluginLog.LogInfo($"mcp: http://{ip}:{port}/mcp");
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

    private static IPAddress ResolveHost(string host)
    {
        if (host == "0.0.0.0" || host == "*" || host == "+") return IPAddress.Any;
        if (IPAddress.TryParse(host, out var ip)) return ip;
        var addrs = Dns.GetHostAddresses(host);
        return addrs.Length > 0 ? addrs[0] : IPAddress.Loopback;
    }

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

    private static void AcceptLoop(TcpListener listener)
    {
        while (_running)
        {
            TcpClient client;
            try { client = listener.AcceptTcpClient(); }
            catch (Exception e) { if (_running) PluginLog.LogError($"mcp accept: {e.Message}"); else break; continue; }
            ThreadPool.QueueUserWorkItem(_ => Handle(client));
        }
    }

    private static void Handle(TcpClient client)
    {
        NetworkStream stream = null;
        try
        {
            using (client)
            {
                client.NoDelay = true;
                client.ReceiveTimeout = SocketTimeoutMs;
                client.SendTimeout = SocketTimeoutMs;
                stream = client.GetStream();

                var remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
                if (_loopbackOnly && remote != null && !IPAddress.IsLoopback(remote))
                {
                    WriteEmpty(stream, 403);
                    return;
                }

                var reader = new McpHttpFraming.BufferedByteReader(stream);
                if (!McpHttpFraming.TryReadHeaders(reader, out var request, out var hdrErr))
                {
                    if (hdrErr != 0) WriteEmpty(stream, hdrErr);
                    return;
                }

                var origin = request.GetHeader("Origin");
                if (!McpProtocol.IsAllowedOrigin(origin, _loopbackOnly))
                {
                    WriteEmpty(stream, 403);
                    return;
                }

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(origin))
                {
                    headers["Access-Control-Allow-Origin"] = origin;
                    headers["Vary"] = "Origin";
                }
                else if (!_loopbackOnly)
                {
                    headers["Access-Control-Allow-Origin"] = "*";
                }
                headers["Access-Control-Expose-Headers"] = "Mcp-Session-Id";

                if (!McpProtocol.IsMcpEndpointPath(request.Path))
                {
                    WriteEmpty(stream, 404, headers);
                    return;
                }

                if (request.Method == "OPTIONS")
                {
                    headers["Access-Control-Allow-Methods"] = "POST, DELETE, OPTIONS";
                    headers["Access-Control-Allow-Headers"] = "Content-Type, Mcp-Session-Id, MCP-Protocol-Version";
                    WriteEmpty(stream, 204, headers);
                    return;
                }

                var reqSession = request.GetHeader("Mcp-Session-Id");
                if (request.Method == "DELETE")
                {
                    if (!string.IsNullOrEmpty(reqSession))
                    {
                        ActiveSessions.TryRemove(reqSession, out _);
                        ClosedSessions[reqSession] = 0;
                    }
                    WriteEmpty(stream, 200, headers);
                    return;
                }

                if (request.Method != "POST")
                {
                    headers["Allow"] = "POST, DELETE, OPTIONS";
                    WriteEmpty(stream, 405, headers);
                    return;
                }

                if (!string.IsNullOrEmpty(reqSession) && ClosedSessions.ContainsKey(reqSession))
                {
                    WriteEmpty(stream, 404, headers);
                    return;
                }

                if (!McpHttpFraming.TryReadBody(reader, stream, request, MaxRequestBytes, out var body, out var bodyErr))
                {
                    WriteEmpty(stream, bodyErr, headers);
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

                if (sessionId != null)
                {
                    ActiveSessions[sessionId] = 0;
                    headers["Mcp-Session-Id"] = sessionId;
                }
                if (reply == null)
                {
                    WriteEmpty(stream, 202, headers);
                    return;
                }

                var bytes = Encoding.UTF8.GetBytes(reply);
                McpHttpFraming.WriteResponse(stream, 200, "application/json", bytes, headers);
            }
        }
        catch (Exception e)
        {
            PluginLog.LogError($"mcp handler: {e.Message}");
            if (stream != null) try { WriteEmpty(stream, 500); } catch { }
        }
    }

    private static void WriteEmpty(Stream stream, int statusCode, IDictionary<string, string> headers = null) =>
        McpHttpFraming.WriteResponse(stream, statusCode, null, Array.Empty<byte>(), headers);
}
