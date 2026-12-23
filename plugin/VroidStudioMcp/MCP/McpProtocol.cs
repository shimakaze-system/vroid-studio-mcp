using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace VroidStudioMcp;

public sealed class McpImageBlock
{
    public byte[] Bytes;
    public string MimeType = "image/png";
    public int Width;
    public int Height;
    public string Label;
}

public sealed class McpDispatchResult
{
    public bool Ok;
    public object Result;
    public string Error;
    public McpImageBlock Image;
    public List<McpImageBlock> Images;
}

/// <summary>Pure-C# MCP Streamable HTTP JSON-RPC protocol core (unit-testable offline).</summary>
public sealed class McpProtocol
{
    public const string LatestProtocolVersion = "2025-06-18";
    private static readonly HashSet<string> KnownProtocols = new(StringComparer.Ordinal)
        { "2024-11-05", "2025-03-26", "2025-06-18" };

    public const int MaxBatchImages = 12;
    public const long MaxBatchImageBytes = 8L * 1024 * 1024;

    private readonly Func<string, string[], McpDispatchResult> _execute;
    private readonly Func<string> _getRotationModes;
    private readonly Func<bool> _devToolsEnabled;
    private readonly Func<int> _maxBatchOps;
    private readonly Func<Dictionary<string, object>> _getInFlight;
    private readonly string _serverVersion;
    private readonly bool _hostIsUnix;
    private readonly string _pathHint;
    private readonly Dictionary<string, McpSchemas.ToolDef> _tools;
    private readonly Dictionary<string, string> _helpTopics;

    private readonly object _batchLock = new();
    private volatile int _batchIndex;
    private volatile int _batchTotal;
    private volatile string _batchMethod;

    public McpProtocol(
        Func<string, string[], McpDispatchResult> execute,
        Func<string> getRotationModes,
        Func<bool> devToolsEnabled,
        Func<int> maxBatchOps,
        Func<Dictionary<string, object>> getInFlight,
        string serverVersion,
        bool hostIsUnix)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _getRotationModes = getRotationModes;
        _devToolsEnabled = devToolsEnabled ?? (() => false);
        _maxBatchOps = maxBatchOps ?? (() => 200);
        _getInFlight = getInFlight ?? (() => new Dictionary<string, object>());
        _serverVersion = serverVersion ?? "1.3.0";
        _hostIsUnix = hostIsUnix;
        _pathHint = McpSchemas.BuildPathHint(hostIsUnix);
        _tools = McpSchemas.BuildTools(hostIsUnix);
        _helpTopics = McpSchemas.BuildHelpTopics(hostIsUnix);
    }

    /// <summary>Validate an HTTP Origin header against CSRF/DNS-rebinding attacks on loopback servers.
    /// Absent Origin is permitted (CLI/desktop MCP clients). When loopbackOnly is true, a present
    /// Origin must use http/https and target localhost, 127.0.0.1, or ::1.</summary>
    public static bool IsAllowedOrigin(string origin, bool loopbackOnly)
    {
        if (string.IsNullOrEmpty(origin)) return true;
        if (!loopbackOnly) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != "http" && uri.Scheme != "https") return false;
        var host = uri.Host;
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
               || host == "127.0.0.1"
               || host == "::1"
               || host == "[::1]";
    }

    /// <summary>Return true only for the Streamable HTTP MCP endpoint path (/mcp or /mcp/).</summary>
    public static bool IsMcpEndpointPath(string path) =>
        string.Equals(path, "/mcp", StringComparison.Ordinal)
        || string.Equals(path, "/mcp/", StringComparison.Ordinal);

    public string Process(string body, out string newSessionId)
    {
        newSessionId = null;
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return Error(null, -32600, root.ValueKind == JsonValueKind.Array
                ? "JSON-RPC batch requests are not supported; use the MCP 'batch' tool"
                : "invalid request: expected a JSON-RPC object");

        bool hasId = root.TryGetProperty("id", out var idEl);
        if (!hasId) return null;
        if (idEl.ValueKind != JsonValueKind.String && idEl.ValueKind != JsonValueKind.Number && idEl.ValueKind != JsonValueKind.Null)
            return Error(null, -32600, "invalid request: 'id' must be a string, number or null");
        object id = CommandServerParser.ReadId(idEl);

        if (!root.TryGetProperty("method", out var methodEl) || methodEl.ValueKind != JsonValueKind.String)
            return Error(id, -32600, "invalid request: 'method' must be a string");
        var method = methodEl.GetString();
        var parameters = root.TryGetProperty("params", out var p) ? p : default;

        if (method == "initialize")
        {
            newSessionId = Guid.NewGuid().ToString("N");
            var requested = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("protocolVersion", out var pv) && pv.ValueKind == JsonValueKind.String ? pv.GetString() : null;
            return Result(id, new Dictionary<string, object>
            {
                ["protocolVersion"] = requested != null && KnownProtocols.Contains(requested) ? requested : LatestProtocolVersion,
                ["capabilities"] = new Dictionary<string, object> { ["tools"] = new Dictionary<string, object>() },
                ["serverInfo"] = new Dictionary<string, object> { ["name"] = "vroid-studio-mcp", ["version"] = _serverVersion },
                ["instructions"] = McpSchemas.Instructions + "\n" + _pathHint + "\n",
            });
        }

        if (method == "notifications/initialized" || method == "notifications/cancelled")
            return Result(id, new Dictionary<string, object>());

        if (method == "ping")
            return Result(id, _getInFlight());

        if (method == "tools/list")
        {
            bool dev = _devToolsEnabled();
            string modes = null;
            try { modes = _getRotationModes?.Invoke(); } catch { }
            var tools = _tools.Values
                .Where(t => dev || t.Name != "ui_screenshot")
                .Select(t => (object)McpSchemas.BuildToolSchema(t, modes))
                .ToList();
            return Result(id, new Dictionary<string, object> { ["tools"] = tools });
        }

        if (method == "tools/call")
            return Result(id, CallTool(parameters));

        return Error(id, -32601, $"method not found: {method}");
    }

    private object CallTool(JsonElement parameters)
    {
        bool isObj = parameters.ValueKind == JsonValueKind.Object;
        if (!isObj && parameters.ValueKind != JsonValueKind.Undefined && parameters.ValueKind != JsonValueKind.Null)
            return Content("'params' must be an object", true);
        string name = null;
        if (isObj && parameters.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String) name = n.GetString();

        JsonElement args = default;
        if (isObj && parameters.TryGetProperty("arguments", out var rawArgs))
        {
            if (rawArgs.ValueKind != JsonValueKind.Object && rawArgs.ValueKind != JsonValueKind.Null)
                return Content("'arguments' must be an object", true);
            if (rawArgs.ValueKind == JsonValueKind.Object) args = rawArgs;
        }
        if (name == null || !_tools.ContainsKey(name))
            return Content($"unknown tool '{name}'", true);

        if (name == "batch") return CallBatch(args);
        if (name == "help") return Content(HelpText(Val(args, "topic")), false);
        if (name == "status") return Content(MiniJson.Serialize(StatusDictionary(), false), false);

        if (!TryBuildCall(name, args, false, out var method, out var list, out var error))
            return Content(error, true);

        var result = _execute(method, list.ToArray());
        if (!result.Ok) return Content(result.Error, true);

        if (name == "screenshot") return SingleImageContent(result.Image, ArgAt(list, 0) ?? "inline", "screenshot");
        if (name == "ui_screenshot") return UiScreenshotContent(result, ArgAt(list, 0) ?? "inline");
        if (name == "photo_booth_capture") return PhotoBoothCaptureContent(result, ArgAt(list, 0) ?? "inline");
        if (name == "export_texture_layer") return LayerExportContent(result, ArgAt(list, 2) ?? "inline");
        if (name == "preset_preview_list" || name == "preset_preview_range")
            return MultiImageContent(result, ArgAt(list, name == "preset_preview_list" ? 3 : 4) ?? "inline");
        if (name == "capture_views")
            return MultiImageContent(result, "inline");
        return Content(result.Result == null ? "ok" : MiniJson.Serialize(result.Result, false), false);
    }

    private object CallBatch(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("operations", out var ops) || ops.ValueKind != JsonValueKind.Array)
            return Content("batch: 'operations' must be an array of {method, arguments}", true);

        bool stopOnError = false;
        if (args.TryGetProperty("stop_on_error", out var soe) && soe.ValueKind != JsonValueKind.Null)
        {
            if (soe.ValueKind == JsonValueKind.True) stopOnError = true;
            else if (soe.ValueKind == JsonValueKind.False) stopOnError = false;
            else return Content("batch: 'stop_on_error' must be a boolean", true);
        }

        int total = ops.GetArrayLength();
        int maxOps = _maxBatchOps();
        if (maxOps > 0 && total > maxOps)
            return Content($"batch: {total} operations exceeds the configured limit of {maxOps} " +
                           "(raise max_batch_ops in the servers config, or split into smaller batches)", true);

        var results = new List<object>();
        var images = new List<(int op, string label, byte[] bytes, string mime)>();
        long imageBytes = 0;
        int droppedImages = 0;
        int stoppedAt = -1;
        int skipped = 0;

        lock (_batchLock)
        {
            int index = -1;
            _batchTotal = total;
            try
            {
                foreach (var op in ops.EnumerateArray())
                {
                    index++;
                    string method = op.ValueKind == JsonValueKind.Object && op.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                    _batchIndex = index + 1;
                    _batchMethod = method;

                    if (method == null)
                    {
                        results.Add(OpError("batch: each operation needs a string 'method'"));
                        if (stopOnError) { stoppedAt = index; skipped = total - index - 1; break; }
                        continue;
                    }

                    JsonElement a = default;
                    bool hasArgs = false;
                    if (op.TryGetProperty("arguments", out var ag) && ag.ValueKind != JsonValueKind.Null) { a = ag; hasArgs = true; }
                    else if (op.TryGetProperty("args", out var ag2) && ag2.ValueKind != JsonValueKind.Null) { a = ag2; hasArgs = true; }
                    if (hasArgs && a.ValueKind != JsonValueKind.Object)
                    {
                        results.Add(OpError($"batch: '{method}' arguments must be an object of named arguments; positional args are not supported"));
                        if (stopOnError) { stoppedAt = index; skipped = total - index - 1; break; }
                        continue;
                    }

                    if (method == "batch")
                    {
                        results.Add(OpError("batch: cannot nest batch"));
                        if (stopOnError) { stoppedAt = index; skipped = total - index - 1; break; }
                        continue;
                    }
                    if (method == "ping") { results.Add(OkResult("pong")); continue; }
                    if (method == "help") { results.Add(OkResult(HelpText(Val(a, "topic")))); continue; }
                    if (method == "status") { results.Add(OkResult(StatusDictionary())); continue; }
                    if (!_tools.ContainsKey(method))
                    {
                        results.Add(OpError($"unknown method '{method}'"));
                        if (stopOnError) { stoppedAt = index; skipped = total - index - 1; break; }
                        continue;
                    }

                    if (!TryBuildCall(method, a, true, out var buildMethod, out var list, out var berr))
                    {
                        results.Add(OpError(berr));
                        if (stopOnError) { stoppedAt = index; skipped = total - index - 1; break; }
                        continue;
                    }

                    var result = _execute(buildMethod, list.ToArray());
                    results.Add(result.Ok ? OkResult(result.Result) : OpError(result.Error));
                    if (!result.Ok && stopOnError) { stoppedAt = index; skipped = total - index - 1; break; }
                    if (result.Ok) CollectBatchImages(method, list, result, index, images, ref imageBytes, ref droppedImages);
                }
            }
            finally { _batchTotal = 0; _batchIndex = 0; _batchMethod = null; }
        }

        var content = new List<object>
        {
            new Dictionary<string, object> { ["type"] = "text", ["text"] = MiniJson.Serialize(results, false) },
        };
        if (stoppedAt >= 0)
            content.Add(new Dictionary<string, object> { ["type"] = "text", ["text"] = $"[stopped] batch stopped at op {stoppedAt} ({skipped} remaining skipped)" });
        foreach (var im in images)
        {
            content.Add(new Dictionary<string, object> { ["type"] = "text", ["text"] = $"[op {im.op}] {im.label}" });
            content.Add(new Dictionary<string, object> { ["type"] = "image", ["data"] = Convert.ToBase64String(im.bytes), ["mimeType"] = im.mime });
        }
        if (droppedImages > 0)
            content.Add(new Dictionary<string, object> { ["type"] = "text", ["text"] = $"[truncated] {droppedImages} image(s) omitted (batch cap: {MaxBatchImages} images / {MaxBatchImageBytes / (1024 * 1024)} MB)" });
        return new Dictionary<string, object> { ["content"] = content, ["isError"] = false };
    }

    public Dictionary<string, object> StatusDictionary()
    {
        var d = new Dictionary<string, object>(_getInFlight());
        var total = _batchTotal;
        if (total > 0)
            d["batch"] = new Dictionary<string, object> { ["index"] = _batchIndex, ["total"] = total, ["method"] = _batchMethod };
        return d;
    }

    public string HelpText(string topic)
    {
        if (string.IsNullOrEmpty(topic))
            return "help topics: " + string.Join(", ", _helpTopics.Keys) + ". Call help('<topic>') for the detailed reference.";
        if (_helpTopics.TryGetValue(topic.Trim(), out var text))
        {
            if (string.Equals(topic.Trim(), "camera", StringComparison.OrdinalIgnoreCase))
            {
                string modes = null;
                try { modes = _getRotationModes?.Invoke(); } catch { }
                if (!string.IsNullOrEmpty(modes)) text += "\n- rotate mode indices: " + modes + ".";
            }
            return text;
        }
        return $"unknown help topic '{topic}'. topics: " + string.Join(", ", _helpTopics.Keys);
    }

    public bool TryBuildCall(string name, JsonElement args, bool strict, out string method, out List<string> list, out string error)
    {
        method = null; list = null; error = null;
        if (!_tools.TryGetValue(name, out var tool)) { error = $"unknown tool '{name}'"; return false; }
        if (name == "ui_screenshot" && !_devToolsEnabled())
        { error = "ui_screenshot is disabled (dev_tools=false in the servers config)"; return false; }

        if (args.ValueKind != JsonValueKind.Undefined && args.ValueKind != JsonValueKind.Null && args.ValueKind != JsonValueKind.Object)
        { error = $"{tool.Name}: arguments must be an object of named arguments"; return false; }

        if (strict && args.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in args.EnumerateObject())
                if (!tool.AllowsKey(prop.Name))
                { error = $"{tool.Name}: unknown argument '{prop.Name}' (expected: {string.Join(", ", tool.ExpectedKeys())})"; return false; }
        }

        switch (name)
        {
            case "camera": return BuildCamera(args, out method, out list, out error);
            case "screenshot": return BuildScreenshot(args, out method, out list, out error);
            case "ui_screenshot": return BuildUiScreenshot(args, out method, out list, out error);
            case "preset_preview_list": return BuildPreviewList(args, out method, out list, out error);
            case "preset_preview_range": return BuildPreviewRange(args, out method, out list, out error);
            case "select_preset": return BuildSelectPreset(tool, args, out method, out list, out error);
            case "export_custom_preset": return BuildExportCustomPreset(tool, args, out method, out list, out error);
            case "set_param": return BuildSetParam(tool, args, out method, out list, out error);
            case "set_params": return BuildSetParams(args, out method, out list, out error);
            case "set_expression_params": return BuildSetExpressionParams(args, out method, out list, out error);
            case "set_look": return BuildSetLook(args, out method, out list, out error);
            case "set_accessory": return BuildSetAccessory(args, out method, out list, out error);
            case "set_photo_booth": return BuildSetPhotoBooth(args, out method, out list, out error);
            case "photo_booth_capture": return BuildPhotoBoothCapture(args, out method, out list, out error);
            case "set_hair_group_params": return BuildSetHairGroupParams(args, out method, out list, out error);
            case "hair_group_action": return BuildHairGroupAction(args, out method, out list, out error);
            case "export_texture_layer": return BuildExportTextureLayer(args, out method, out list, out error);
            case "edit_texture_layer": return BuildEditTextureLayer(args, out method, out list, out error);
            case "capture_views": return BuildCaptureViews(args, out method, out list, out error);
            case "export_vrm": return BuildExportVrm(args, out method, out list, out error);
            default:
                list = PositionalArgs(tool, args, out error);
                if (list == null) return false;
                method = name;
                return true;
        }
    }

    private static List<string> PositionalArgs(McpSchemas.ToolDef tool, JsonElement args, out string error)
    {
        error = null;
        foreach (var req in tool.Required)
            if (!HasNonNull(args, req))
            { error = $"{tool.Name}: missing required argument '{req}' (expected: {string.Join(", ", tool.ExpectedKeys())})"; return null; }
        var list = new List<string>();
        foreach (var key in tool.Order) list.Add(Val(args, key));
        return list;
    }

    private static bool BuildCamera(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "camera"; list = null; error = null;
        var action = Val(args, "action");
        if (string.IsNullOrEmpty(action))
        { error = "camera: 'action' is required (reset|frame|angles|zoom|pan|rotate|projection|view|probe)"; return false; }
        list = new List<string> { action };
        switch (action)
        {
            case "frame":
                list.Add(Val(args, "region") ?? Val(args, "preset") ?? "body");
                var angle = Val(args, "angle");
                if (!string.IsNullOrEmpty(angle)) list.Add(angle);
                break;
            case "angles":
            case "pan":
            case "view": list.Add(Val(args, "x")); list.Add(Val(args, "y")); break;
            case "zoom":
            case "rotate": list.Add(Val(args, "value")); break;
        }
        return true;
    }

    private static bool BuildScreenshot(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "screenshot"; error = null;
        list = new List<string> { Val(args, "mode") ?? "inline", Val(args, "format"), Val(args, "quality"), Val(args, "max_dim") };
        return true;
    }

    private static bool BuildUiScreenshot(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "uiscreenshot"; error = null;
        list = new List<string> { Val(args, "mode") ?? "inline" };
        return true;
    }

    private static bool BuildSelectPreset(McpSchemas.ToolDef tool, JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "select_preset"; list = null; error = null;
        var section = Val(args, "section");
        var category = Val(args, "category");
        var id = Val(args, "index") ?? Val(args, "id");
        if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(category) || string.IsNullOrEmpty(id))
        { error = "select_preset: 'section', 'category' and 'index' (or 'id') are required"; return false; }
        list = new List<string> { section, category, id, Val(args, "params") };
        return true;
    }

    private static bool BuildExportCustomPreset(McpSchemas.ToolDef tool, JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "export_custom_preset"; list = null; error = null;
        var section = Val(args, "section");
        var category = Val(args, "category");
        var id = Val(args, "index") ?? Val(args, "id");
        var path = Val(args, "path");
        if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(category) || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(path))
        { error = "export_custom_preset: 'section', 'category', 'index' (or 'id') and 'path' are required"; return false; }
        list = new List<string> { section, category, id, path, Val(args, "save"), Val(args, "overwrite") };
        return true;
    }

    private static bool BuildSetParam(McpSchemas.ToolDef tool, JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "set_param"; list = null; error = null;
        var section = Val(args, "section");
        var category = Val(args, "category");
        var sel = Val(args, "index") ?? Val(args, "param");
        var value = Val(args, "value");
        if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(category) || string.IsNullOrEmpty(sel) || value == null)
        { error = "set_param: 'section', 'category', 'index' (or 'param') and 'value' are required"; return false; }
        list = new List<string> { section, category, sel, value };
        return true;
    }

    private static bool BuildSetParams(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "set_params"; list = null; error = null;
        var section = Val(args, "section");
        var category = Val(args, "category");
        if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(category))
        { error = "set_params: 'section' and 'category' are required"; return false; }
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("values", out var vals) || vals.ValueKind != JsonValueKind.Object)
        { error = "set_params: 'values' must be a JSON object of {param: value}"; return false; }
        list = new List<string> { section, category, vals.GetRawText() };
        return true;
    }

    private static bool BuildSetExpressionParams(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "set_expression_params"; list = null; error = null;
        var expr = Val(args, "expression");
        if (string.IsNullOrEmpty(expr))
        { error = "set_expression_params: 'expression' is required"; return false; }
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("values", out var vals) || vals.ValueKind != JsonValueKind.Object)
        { error = "set_expression_params: 'values' must be a JSON object of {param: value}"; return false; }
        list = new List<string> { expr, vals.GetRawText() };
        return true;
    }

    private static bool BuildSetLook(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "set_look"; list = null; error = null;
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("values", out var vals) || vals.ValueKind != JsonValueKind.Object)
        { error = "set_look: 'values' must be a JSON object of {path: value}"; return false; }
        list = new List<string> { vals.GetRawText() };
        return true;
    }

    private static bool BuildSetAccessory(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "set_accessory"; list = null; error = null;
        var accessory = Val(args, "accessory");
        if (string.IsNullOrEmpty(accessory))
        { error = "set_accessory: 'accessory' is required"; return false; }
        var optsJson = args.ValueKind == JsonValueKind.Object ? ObjectWithoutKeys(args, "accessory") : "{}";
        list = new List<string> { accessory, optsJson };
        return true;
    }

    private static bool BuildSetPhotoBooth(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "set_photo_booth"; error = null;
        var optsJson = args.ValueKind == JsonValueKind.Object ? args.GetRawText() : "{}";
        list = new List<string> { optsJson };
        return true;
    }

    private static bool BuildPhotoBoothCapture(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "photo_booth_capture"; error = null;
        list = new List<string>
        {
            Val(args, "mode") ?? "inline",
            Val(args, "format"),
            Val(args, "quality"),
            Val(args, "max_dim"),
            Val(args, "path"),
        };
        return true;
    }

    private static bool BuildSetHairGroupParams(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "set_hair_group_params"; list = null; error = null;
        var group = Val(args, "group");
        if (string.IsNullOrEmpty(group))
        { error = "set_hair_group_params: 'group' is required"; return false; }
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("values", out var vals) || vals.ValueKind != JsonValueKind.Object)
        { error = "set_hair_group_params: 'values' must be a JSON object of {param: value}"; return false; }
        list = new List<string> { group, vals.GetRawText() };
        return true;
    }

    private static bool BuildHairGroupAction(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "hair_group_action"; list = null; error = null;
        var action = Val(args, "action");
        if (string.IsNullOrEmpty(action))
        { error = "hair_group_action: 'action' is required"; return false; }
        var optsJson = args.ValueKind == JsonValueKind.Object ? ObjectWithoutKeys(args, "action") : "{}";
        list = new List<string> { action, optsJson };
        return true;
    }

    private static bool BuildExportTextureLayer(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "export_texture_layer"; list = null; error = null;
        var texture = Val(args, "texture");
        var layer = Val(args, "layer");
        if (string.IsNullOrEmpty(texture) || string.IsNullOrEmpty(layer))
        { error = "export_texture_layer: 'texture' and 'layer' are required"; return false; }
        list = new List<string>
        {
            texture,
            layer,
            Val(args, "mode") ?? "inline",
            Val(args, "path"),
            Val(args, "max_dim"),
            Val(args, "overwrite"),
        };
        return true;
    }

    private static bool BuildEditTextureLayer(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "edit_texture_layer"; list = null; error = null;
        var texture = Val(args, "texture");
        var action = Val(args, "action");
        if (string.IsNullOrEmpty(texture) || string.IsNullOrEmpty(action))
        { error = "edit_texture_layer: 'texture' and 'action' are required"; return false; }
        var optsJson = args.ValueKind == JsonValueKind.Object ? ObjectWithoutKeys(args, "texture", "action") : "{}";
        list = new List<string> { texture, action, optsJson };
        return true;
    }

    private static string ObjectWithoutKeys(JsonElement obj, params string[] exclude)
    {
        using var ms = new System.IO.MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            foreach (var prop in obj.EnumerateObject())
            {
                bool skip = false;
                for (int i = 0; i < exclude.Length; i++)
                    if (string.Equals(prop.Name, exclude[i], StringComparison.Ordinal)) { skip = true; break; }
                if (skip) continue;
                prop.WriteTo(w);
            }
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    private static bool BuildCaptureViews(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "capture_views"; list = null; error = null;
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("views", out var v) || v.ValueKind == JsonValueKind.Null)
        { error = $"capture_views: 'views' is required (preset {CaptureViewsParser.PresetNamesText()}, or array of <region>[:<angle>])"; return false; }
        string viewsStr;
        if (v.ValueKind == JsonValueKind.String) viewsStr = v.GetString();
        else if (v.ValueKind == JsonValueKind.Array)
        {
            var parts = new List<string>();
            foreach (var e in v.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.String)
                { error = "capture_views: 'views' array entries must be strings"; return false; }
                parts.Add(e.GetString());
            }
            viewsStr = string.Join(",", parts);
        }
        else { error = "capture_views: 'views' must be a preset string or array of view strings"; return false; }
        list = new List<string> { viewsStr, Val(args, "format"), Val(args, "quality"), Val(args, "max_dim"), Val(args, "restore_camera") };
        return true;
    }

    private static bool BuildExportVrm(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "export_vrm"; list = null; error = null;
        var path = Val(args, "path");
        if (string.IsNullOrEmpty(path))
        { error = "export_vrm: 'path' is required"; return false; }
        var optsJson = args.ValueKind == JsonValueKind.Object ? args.GetRawText() : "{}";
        list = new List<string> { path, optsJson };
        return true;
    }

    private static bool BuildPreviewList(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "preset_preview_list"; list = null; error = null;
        var section = Val(args, "section");
        var category = Val(args, "category");
        if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(category))
        { error = "preset_preview_list: 'section' and 'category' are required"; return false; }
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("indexes", out var idx) || idx.ValueKind == JsonValueKind.Null)
        { error = "preset_preview_list: 'indexes' (array of preset indexes) is required"; return false; }

        var parts = new List<string>();
        if (idx.ValueKind == JsonValueKind.Array)
            foreach (var e in idx.EnumerateArray()) parts.Add(CommandServerParser.ArgValue(e));
        else if (idx.ValueKind == JsonValueKind.String)
            parts.Add(idx.GetString());
        else { error = "preset_preview_list: 'indexes' must be an array of integers"; return false; }
        if (parts.Count == 0) { error = "preset_preview_list: 'indexes' is empty"; return false; }

        list = new List<string> { section, category, string.Join(",", parts), Val(args, "mode") ?? "inline" };
        return true;
    }

    private static bool BuildPreviewRange(JsonElement args, out string method, out List<string> list, out string error)
    {
        method = "preset_preview_range"; list = null; error = null;
        var section = Val(args, "section");
        var category = Val(args, "category");
        if (string.IsNullOrEmpty(section) || string.IsNullOrEmpty(category))
        { error = "preset_preview_range: 'section' and 'category' are required"; return false; }
        list = new List<string> { section, category, Val(args, "start") ?? "0", Val(args, "count") ?? "1", Val(args, "mode") ?? "inline" };
        return true;
    }

    private static object SingleImageContent(McpImageBlock img, string mode, string label)
    {
        bool wantImage = mode == "inline" || mode == "both";
        var content = new List<object>();
        if (wantImage && img?.Bytes != null && img.Bytes.Length > 0)
        {
            var dims = img.Width > 0 && img.Height > 0 ? $"{img.Width}x{img.Height}, " : "";
            var fileNote = mode == "both" ? (img.MimeType == "image/jpeg" ? " (screenshot.jpg)" : " (screenshot.png)") : "";
            content.Add(new Dictionary<string, object> { ["type"] = "text", ["text"] = $"{dims}{img.Bytes.Length} bytes ({img.MimeType}){fileNote}" });
            content.Add(new Dictionary<string, object> { ["type"] = "image", ["data"] = Convert.ToBase64String(img.Bytes), ["mimeType"] = img.MimeType });
        }
        else
        {
            var fallback = mode == "file" ? (img?.MimeType == "image/jpeg" ? "screenshot.jpg written" : $"{label}.png written") : $"{label} captured but no image data";
            content.Add(new Dictionary<string, object> { ["type"] = "text", ["text"] = fallback });
        }
        return new Dictionary<string, object> { ["content"] = content, ["isError"] = false };
    }

    private static object UiScreenshotContent(McpDispatchResult result, string mode)
    {
        var img = result.Image;
        if (img?.Bytes == null || img.Bytes.Length == 0) return Content("ui_screenshot captured but no image data", true);
        var content = new List<object>
        {
            new Dictionary<string, object> { ["type"] = "text", ["text"] = $"{PngWidth(img.Bytes)}x{PngHeight(img.Bytes)}, {img.Bytes.Length} bytes" + (mode == "file" || mode == "both" ? " (ui_screenshot.png)" : "") },
        };
        if (mode != "file")
            content.Add(new Dictionary<string, object> { ["type"] = "image", ["data"] = Convert.ToBase64String(img.Bytes), ["mimeType"] = img.MimeType ?? "image/png" });
        return new Dictionary<string, object> { ["content"] = content, ["isError"] = false };
    }

    private static object PhotoBoothCaptureContent(McpDispatchResult result, string mode) =>
        MetadataImageContent(result, mode, "image/png");

    private static object LayerExportContent(McpDispatchResult result, string mode) =>
        MetadataImageContent(result, mode, "image/png");

    private static object MetadataImageContent(McpDispatchResult result, string mode, string defaultMime)
    {
        var content = new List<object>
        {
            new Dictionary<string, object> { ["type"] = "text", ["text"] = MiniJson.Serialize(result.Result, false) },
        };
        bool wantImage = mode == "inline" || mode == "both";
        var img = result.Image;
        if (wantImage && img?.Bytes != null && img.Bytes.Length > 0)
            content.Add(new Dictionary<string, object> { ["type"] = "image", ["data"] = Convert.ToBase64String(img.Bytes), ["mimeType"] = img.MimeType ?? defaultMime });
        return new Dictionary<string, object> { ["content"] = content, ["isError"] = false };
    }

    private static object MultiImageContent(McpDispatchResult result, string mode)
    {
        var content = new List<object>
        {
            new Dictionary<string, object> { ["type"] = "text", ["text"] = MiniJson.Serialize(result.Result, false) },
        };
        if ((mode == "inline" || mode == "both") && result.Images != null)
        {
            foreach (var img in result.Images)
            {
                if (img?.Bytes == null || img.Bytes.Length == 0) continue;
                content.Add(new Dictionary<string, object> { ["type"] = "text", ["text"] = img.Label ?? "image" });
                content.Add(new Dictionary<string, object> { ["type"] = "image", ["data"] = Convert.ToBase64String(img.Bytes), ["mimeType"] = img.MimeType ?? "image/png" });
            }
        }
        return new Dictionary<string, object> { ["content"] = content, ["isError"] = false };
    }

    private static void CollectBatchImages(string method, List<string> args, McpDispatchResult result, int opIndex,
                                           List<(int op, string label, byte[] bytes, string mime)> images,
                                           ref long bytes, ref int dropped)
    {
        switch (method)
        {
            case "screenshot":
            case "ui_screenshot":
            case "photo_booth_capture":
            {
                var mode = args.Count > 0 && !string.IsNullOrEmpty(args[0]) ? args[0] : "inline";
                if (mode == "file") return;
                AddBatchImage(images, ref bytes, ref dropped, opIndex, method, result.Image);
                break;
            }
            case "export_texture_layer":
            {
                var mode = args.Count > 2 && !string.IsNullOrEmpty(args[2]) ? args[2] : "inline";
                if (mode == "file") return;
                AddBatchImage(images, ref bytes, ref dropped, opIndex, method, result.Image);
                break;
            }
            case "preset_preview_list":
            case "preset_preview_range":
            {
                int mi = method == "preset_preview_list" ? 3 : 4;
                var mode = args.Count > mi && !string.IsNullOrEmpty(args[mi]) ? args[mi] : "inline";
                if (mode != "inline" && mode != "both") return;
                if (result.Images != null)
                    foreach (var img in result.Images)
                        AddBatchImage(images, ref bytes, ref dropped, opIndex, $"preview{img.Label}", img);
                break;
            }
            case "capture_views":
            {
                if (result.Images != null)
                    foreach (var img in result.Images)
                        AddBatchImage(images, ref bytes, ref dropped, opIndex, $"view {img.Label}", img);
                break;
            }
        }
    }

    private static void AddBatchImage(List<(int op, string label, byte[] bytes, string mime)> images,
                                      ref long bytes, ref int dropped, int op, string label, McpImageBlock img)
    {
        if (img?.Bytes == null || img.Bytes.Length == 0) return;
        if (images.Count >= MaxBatchImages || bytes + img.Bytes.Length > MaxBatchImageBytes)
        {
            dropped++;
            return;
        }
        images.Add((op, label, img.Bytes, img.MimeType ?? "image/png"));
        bytes += img.Bytes.Length;
    }

    private static int PngWidth(byte[] b) => b.Length > 24 ? (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19] : 0;
    private static int PngHeight(byte[] b) => b.Length > 24 ? (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23] : 0;

    private static bool HasNonNull(JsonElement args, string key) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var v) && v.ValueKind != JsonValueKind.Null;

    private static string Val(JsonElement args, string key) =>
        HasNonNull(args, key) && args.TryGetProperty(key, out var v) ? CommandServerParser.ArgValue(v) : null;

    private static string ArgAt(List<string> list, int i) =>
        list != null && i >= 0 && i < list.Count && !string.IsNullOrEmpty(list[i]) ? list[i] : null;

    private static Dictionary<string, object> OkResult(object result) => new() { ["ok"] = true, ["result"] = result };
    private static Dictionary<string, object> OpError(string message) => new() { ["ok"] = false, ["error"] = message };
    private static object Content(string text, bool isError) => new Dictionary<string, object>
    {
        ["content"] = new List<object> { new Dictionary<string, object> { ["type"] = "text", ["text"] = text } },
        ["isError"] = isError,
    };

    private static string Result(object id, object result) =>
        MiniJson.Serialize(new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }, false);

    private static string Error(object id, int code, string message) =>
        MiniJson.Serialize(new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new Dictionary<string, object> { ["code"] = code, ["message"] = message } }, false);
}
