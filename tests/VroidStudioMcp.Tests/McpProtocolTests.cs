using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace VroidStudioMcp.Tests;

public class McpProtocolTests
{
    private static McpProtocol CreateProtocol(
        Func<string, string[], McpDispatchResult> execute = null,
        bool devTools = false,
        int maxBatchOps = 200,
        bool hostIsUnix = true)
    {
        return new McpProtocol(
            execute ?? ((m, a) => new McpDispatchResult { Ok = true, Result = new { method = m, args = a } }),
            () => "0=Vertical, 1=Horizontal",
            () => devTools,
            () => maxBatchOps,
            () => new Dictionary<string, object> { ["queued"] = 0 },
            "1.3.0",
            hostIsUnix);
    }

    [Fact]
    public void Schemas_ContainWave1ToolsAnnotationsAndNoSharedMutation()
    {
        var tools = McpSchemas.BuildTools(true);
        foreach (var expected in new[]
        {
            "state", "sections", "set_params", "undo", "redo", "bones",
            "expressions", "enter_expression", "set_expression_param", "set_expression_params", "exit_expression",
            "screenshot", "capture_views", "export_vrm", "batch", "help", "status"
        })
        {
            Assert.True(tools.ContainsKey(expected), $"missing tool {expected}");
            Assert.NotNull(tools[expected].Annotations);
        }
        Assert.False(tools.ContainsKey("hair_group_add"));

        foreach (var name in new[] { "import_custom_preset", "export_custom_preset" })
        {
            var sec = (Dictionary<string, object>)tools[name].Props["section"];
            var enums = ((IEnumerable<string>)sec["enum"]).ToArray();
            Assert.Equal(new[] { "Hairstyle", "Outfit" }, enums);
        }

        // Building schemas concurrently with different rotation mode text must not mutate ToolDef.
        var cam = tools["camera"];
        var s1 = McpSchemas.BuildToolSchema(cam, "MODE_A");
        var s2 = McpSchemas.BuildToolSchema(cam, "MODE_B");
        var props1 = (Dictionary<string, object>)((Dictionary<string, object>)s1["inputSchema"])["properties"];
        var props2 = (Dictionary<string, object>)((Dictionary<string, object>)s2["inputSchema"])["properties"];
        var d1 = (string)((Dictionary<string, object>)props1["value"])["description"];
        var d2 = (string)((Dictionary<string, object>)props2["value"])["description"];
        Assert.Contains("MODE_A", d1);
        Assert.Contains("MODE_B", d2);
        Assert.DoesNotContain("MODE_A", (string)((Dictionary<string, object>)cam.Props["value"])["description"]);

        var topics = McpSchemas.BuildHelpTopics(true);
        foreach (var t in new[] { "outfit", "presets", "hair", "colors", "values", "tabs", "camera", "sessions", "paths", "vrm", "history", "skeleton", "expressions", "views" })
            Assert.True(topics.ContainsKey(t), $"missing help topic {t}");
    }

    [Fact]
    public void IsAllowedOrigin_PermitsAbsentAndLoopbackOnly()
    {
        Assert.True(McpProtocol.IsAllowedOrigin(null, true));
        Assert.True(McpProtocol.IsAllowedOrigin("", true));
        Assert.True(McpProtocol.IsAllowedOrigin("http://localhost:3000", true));
        Assert.True(McpProtocol.IsAllowedOrigin("http://127.0.0.1:8080", true));
        Assert.True(McpProtocol.IsAllowedOrigin("https://[::1]:9000", true));
        Assert.False(McpProtocol.IsAllowedOrigin("https://evil.example", true));
        Assert.False(McpProtocol.IsAllowedOrigin("chrome-extension://abc", true));
        Assert.False(McpProtocol.IsAllowedOrigin("not-a-url", true));
        Assert.True(McpProtocol.IsAllowedOrigin("https://evil.example", false));
    }

    [Fact]
    public void IsMcpEndpointPath_MatchesOnlyMcpRoute()
    {
        Assert.True(McpProtocol.IsMcpEndpointPath("/mcp"));
        Assert.True(McpProtocol.IsMcpEndpointPath("/mcp/"));
        Assert.False(McpProtocol.IsMcpEndpointPath(null));
        Assert.False(McpProtocol.IsMcpEndpointPath(""));
        Assert.False(McpProtocol.IsMcpEndpointPath("/"));
        Assert.False(McpProtocol.IsMcpEndpointPath("/.well-known/oauth-protected-resource"));
        Assert.False(McpProtocol.IsMcpEndpointPath("/.well-known/oauth-authorization-server"));
        Assert.False(McpProtocol.IsMcpEndpointPath("/mcp/extra"));
        Assert.False(McpProtocol.IsMcpEndpointPath("/MCP"));
    }

    [Fact]
    public void Initialize_Notifications_AndInvalidRequests()
    {
        var proto = CreateProtocol();
        var initJson = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}", out var sid);
        Assert.False(string.IsNullOrEmpty(sid));
        using (var doc = JsonDocument.Parse(initJson))
            Assert.Equal("1.3.0", doc.RootElement.GetProperty("result").GetProperty("serverInfo").GetProperty("version").GetString());

        Assert.Null(proto.Process("{\"jsonrpc\":\"2.0\",\"method\":\"ping\"}", out _));

        var missingMethod = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":9}", out _);
        using (var doc = JsonDocument.Parse(missingMethod))
        {
            Assert.Equal(9L, doc.RootElement.GetProperty("id").GetInt64());
            Assert.Equal(-32600, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
        }
    }

    [Fact]
    public void ZeroArgTools_AcceptOmittedOrNullArguments()
    {
        var seen = new List<string>();
        var proto = CreateProtocol((m, a) => { seen.Add(m); return new McpDispatchResult { Ok = true, Result = "ok" }; });

        var r1 = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"state\"}}", out _);
        var r2 = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"sections\",\"arguments\":null}}", out _);
        Assert.Contains("\"isError\":false", r1);
        Assert.Contains("\"isError\":false", r2);
        Assert.Equal(new[] { "state", "sections" }, seen);

        var batch = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"batch\",\"arguments\":{\"operations\":[{\"method\":\"state\"},{\"method\":\"sections\",\"arguments\":null}]}}}", out _);
        using var doc = JsonDocument.Parse(batch);
        var arr = JsonDocument.Parse(doc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()).RootElement;
        Assert.True(arr[0].GetProperty("ok").GetBoolean());
        Assert.True(arr[1].GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void Batch_StrictValidation_StopOnError_AndTruncationNotice()
    {
        var proto = CreateProtocol((m, a) =>
        {
            if (m == "screenshot")
            {
                return new McpDispatchResult
                {
                    Ok = true,
                    Result = "inline",
                    Image = new McpImageBlock { Bytes = new byte[16], MimeType = "image/png", Width = 2, Height = 2 },
                };
            }
            if (m == "open") return new McpDispatchResult { Ok = false, Error = "boom" };
            return new McpDispatchResult { Ok = true, Result = "ok" };
        });

        // Unknown key on camera (strict across all tools)
        var strict = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"batch\",\"arguments\":{\"operations\":[{\"method\":\"camera\",\"arguments\":{\"action\":\"reset\",\"bogus\":1}}]}}}", out _);
        Assert.Contains("unknown argument", strict);

        // stop_on_error halts on first error and emits [stopped]
        var stop = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"batch\",\"arguments\":{\"stop_on_error\":true,\"operations\":[{\"method\":\"open\",\"arguments\":{\"path\":\"/a.vroid\"}},{\"method\":\"state\"}]}}}", out _);
        using (var doc = JsonDocument.Parse(stop))
        {
            var content = doc.RootElement.GetProperty("result").GetProperty("content");
            var arr = JsonDocument.Parse(content[0].GetProperty("text").GetString()).RootElement;
            Assert.Equal(1, arr.GetArrayLength());
            Assert.Contains("[stopped]", content[1].GetProperty("text").GetString());
        }

        // Image cap truncation notice (> 12 images)
        var ops = string.Join(",", Enumerable.Repeat("{\"method\":\"screenshot\"}", 14));
        var trunc = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"batch\",\"arguments\":{\"operations\":[" + ops + "]}}}", out _);
        using (var doc = JsonDocument.Parse(trunc))
        {
            var texts = doc.RootElement.GetProperty("result").GetProperty("content").EnumerateArray()
                .Where(e => e.GetProperty("type").GetString() == "text")
                .Select(e => e.GetProperty("text").GetString()).ToList();
            Assert.Contains(texts, t => t.Contains("[truncated] 2 image(s) omitted"));
        }
    }

    [Fact]
    public async Task Batch_SerializesConcurrentCallsAndPassesRawJsonArgs()
    {
        var captured = new List<(string method, string[] args)>();
        var proto = CreateProtocol((m, a) =>
        {
            captured.Add((m, a));
            return new McpDispatchResult { Ok = true, Result = "ok" };
        });

        proto.Process("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"set_params\",\"arguments\":{\"section\":\"Face\",\"category\":\"Irises\",\"values\":{\"A\":\"1\",\"B\":2}}}}", out _);
        proto.Process("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"set_expression_params\",\"arguments\":{\"expression\":\"Joy\",\"values\":{\"X\":0.5}}}}", out _);
        proto.Process("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"export_vrm\",\"arguments\":{\"path\":\"/tmp/a.vrm\",\"format\":\"vrm0\",\"overwrite\":true}}}", out _);

        Assert.Equal("set_params", captured[0].method);
        Assert.Equal("{\"A\":\"1\",\"B\":2}", captured[0].args[2]);
        Assert.Equal("set_expression_params", captured[1].method);
        Assert.Equal("{\"X\":0.5}", captured[1].args[1]);
        Assert.Equal("export_vrm", captured[2].method);
        Assert.Equal("/tmp/a.vrm", captured[2].args[0]);
        Assert.Contains("\"format\":\"vrm0\"", captured[2].args[1]);

        // Concurrent batches must not interleave.
        int inBatch = 0;
        bool overlapped = false;
        var syncProto = CreateProtocol((m, a) =>
        {
            if (System.Threading.Interlocked.Increment(ref inBatch) > 1) overlapped = true;
            System.Threading.Thread.Sleep(10);
            System.Threading.Interlocked.Decrement(ref inBatch);
            return new McpDispatchResult { Ok = true, Result = "ok" };
        });
        var t1 = Task.Run(() => syncProto.Process("{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/call\",\"params\":{\"name\":\"batch\",\"arguments\":{\"operations\":[{\"method\":\"state\"},{\"method\":\"sections\"}]}}}", out _));
        var t2 = Task.Run(() => syncProto.Process("{\"jsonrpc\":\"2.0\",\"id\":11,\"method\":\"tools/call\",\"params\":{\"name\":\"batch\",\"arguments\":{\"operations\":[{\"method\":\"state\"},{\"method\":\"sections\"}]}}}", out _));
        await Task.WhenAll(t1, t2);
        Assert.False(overlapped);
    }
}
