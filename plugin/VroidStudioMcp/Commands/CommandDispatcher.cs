using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace VroidStudioMcp;

public sealed class CommandResult
{
    public bool Ok;
    public object Result;
    public string Error;
    public CommandDispatcher.ImagePayload Image;
    public List<CommandDispatcher.ImagePayload> Images;
}

/// <summary>Transport-agnostic command core: named method + positional args → result (main thread).
/// Thin scheduler/registry; the actual work lives in per-domain <c>Commands/Handlers</c> classes.</summary>
public static class CommandDispatcher
{
    public sealed class ImagePayload
    {
        public byte[] Bytes;
        public string MimeType;
        public int Width;
        public int Height;
        public string Label;
    }

    public sealed class Context
    {
        public string Method;
        public string[] Args;
        public object Result;
        public string Error;
        public ImagePayload Image;
        public List<ImagePayload> Images;
    }

    private sealed class Pending { public Context Ctx; public IEnumerator Routine; public TaskCompletionSource<CommandResult> Tcs; }
    private sealed class InFlightState { public string Method; public DateTime Started; }

    private static readonly ConcurrentQueue<Pending> Queue = new();
    // Number of commands waiting behind the in-flight one (read by MCP `status`, out of queue).
    public static int QueueDepth => Queue.Count;
    private static readonly Dictionary<string, Func<Context, IEnumerator>> Handlers = BuildHandlers();
    private static Pending _current;
    private static CoroutineDriver _driver;
    // Immutable snapshot avoids torn reads between method and timestamp on watchdog/status threads.
    private static volatile InFlightState _inFlight;

    public static bool TryGetInFlight(out string method, out double seconds)
    {
        var state = _inFlight;
        if (state == null)
        {
            method = null;
            seconds = 0;
            return false;
        }
        method = state.Method;
        seconds = (DateTime.UtcNow - state.Started).TotalSeconds;
        return true;
    }

    /// <summary>Background thread: logs when a command has been in flight too long, so a wedged
    /// main thread is attributable to a specific command in LogOutput.log.</summary>
    public static void WatchdogLoop()
    {
        while (true)
        {
            System.Threading.Thread.Sleep(5000);
            try
            {
                if (TryGetInFlight(out var m, out var s) && s >= 15)
                    PluginLog.LogError($"[watchdog] command '{m}' in flight for {s:F0}s (main thread may be stuck)");
            }
            catch { }
        }
    }

    // Commands that operate on the currently edited model. Rejected up front when no model is open
    // (`_inEdit` false) so a stale edit-root/VM from a previous session is never touched - e.g. a
    // pathless `save` at the model select used to invoke the engine's Save on a stale VM.
    private static readonly HashSet<string> EditRequired = new()
    {
        "save", "categories", "enter", "presets", "presets_full", "select_preset",
        "set_param", "set_params", "label_set", "preset_preview_list", "preset_preview_range",
        "camera", "screenshot", "capture_views",
        "haircustom", "create_custom_preset",
        "import_custom_preset", "export_custom_preset",
        "export_vrm", "undo", "redo", "bones",
        "expressions", "enter_expression", "set_expression_param", "set_expression_params", "exit_expression",
        "look", "set_look",
        "accessories", "add_accessory", "enter_accessory", "set_accessory", "remove_accessory",
        "enter_photo_booth", "photo_booth_state", "set_photo_booth", "photo_booth_capture", "exit_photo_booth",
        "open_hair_design", "hair_groups", "enter_hair_group", "set_hair_group_params", "hair_group_action", "close_hair_design",
        "textures", "texture_layers", "export_texture_layer", "edit_texture_layer",
    };

    public static Task<CommandResult> Submit(string method, string[] args)
    {
        var tcs = new TaskCompletionSource<CommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue.Enqueue(new Pending { Ctx = new Context { Method = (method ?? "").ToLowerInvariant(), Args = args ?? Array.Empty<string>() }, Tcs = tcs });
        return tcs.Task;
    }

    public static void Tick()
    {
        if (_current == null)
        {
            if (!Queue.TryDequeue(out _current)) return;
            _inFlight = new InFlightState { Method = _current.Ctx.Method, Started = DateTime.UtcNow };
            if (_current.Ctx.Method.Length == 0) _current.Ctx.Error = "empty method";
            else if (EditRequired.Contains(_current.Ctx.Method) && !VroidState._inEdit)
                _current.Ctx.Error = $"{_current.Ctx.Method}: no model open; call open or create first";
            else if (Handlers.TryGetValue(_current.Ctx.Method, out var handler))
            {
                try { _current.Routine = handler(_current.Ctx); } catch (Exception e) { _current.Ctx.Error = e.Message; }
            }
            else _current.Ctx.Error = $"unknown method '{_current.Ctx.Method}'";
            _driver = new CoroutineDriver();
            _driver.Start(Wrap(_current));
        }
        _driver.Tick();
        if (!_driver.Running)
        {
            if (_current.Ctx.Error == null && _driver.LastError != null) _current.Ctx.Error = _driver.LastError.Message;
            _current.Tcs.SetResult(new CommandResult
            {
                Ok = _current.Ctx.Error == null,
                Result = _current.Ctx.Result,
                Error = _current.Ctx.Error,
                Image = _current.Ctx.Image,
                Images = _current.Ctx.Images,
            });
            _current = null;
            _inFlight = null;
        }
    }

    private static IEnumerator Wrap(Pending pending) => pending.Routine ?? CommandUtil.Done();

    // Coroutine primitives re-exposed for the scheduler's own tests (see TimeScaleFuzzTest).
    internal static IEnumerator WaitUntil(Func<bool> condition, float timeoutSeconds) => CommandUtil.WaitUntil(condition, timeoutSeconds);
    internal static IEnumerator Pause(float seconds) => CommandUtil.Pause(seconds);

    // ---------------- handler registry ----------------
    private static Dictionary<string, Func<Context, IEnumerator>> BuildHandlers() => new()
    {
        ["ping"] = ctx => { ctx.Result = "pong"; return CommandUtil.Done(); },
        ["state"] = SessionHandlers.State,
        ["sections"] = ctx => { ctx.Result = Sections.SectionList(); return CommandUtil.Done(); },
        ["open"] = SessionHandlers.Open,
        ["create"] = SessionHandlers.Create,
        ["test"] = SessionHandlers.Test,
        ["camera"] = CameraHandlers.Camera,
        ["screenshot"] = ScreenshotHandlers.Screenshot,
        ["capture_views"] = ScreenshotHandlers.CaptureViews,
        ["save"] = SessionHandlers.Save,
        ["export_vrm"] = ExportHandlers.ExportVrm,
        ["undo"] = HistoryHandlers.Undo,
        ["redo"] = HistoryHandlers.Redo,
        ["bones"] = SkeletonHandlers.Bones,
        ["expressions"] = ExpressionHandlers.List,
        ["enter_expression"] = ExpressionHandlers.Enter,
        ["set_expression_param"] = ExpressionHandlers.SetParam,
        ["set_expression_params"] = ExpressionHandlers.SetParams,
        ["exit_expression"] = ExpressionHandlers.Exit,
        ["look"] = LookHandlers.List,
        ["set_look"] = LookHandlers.Set,
        ["accessories"] = AccessoryHandlers.List,
        ["add_accessory"] = AccessoryHandlers.Add,
        ["enter_accessory"] = AccessoryHandlers.Enter,
        ["set_accessory"] = AccessoryHandlers.Set,
        ["remove_accessory"] = AccessoryHandlers.Remove,
        ["enter_photo_booth"] = PhotoBoothHandlers.Enter,
        ["photo_booth_state"] = PhotoBoothHandlers.State,
        ["set_photo_booth"] = PhotoBoothHandlers.Set,
        ["photo_booth_capture"] = PhotoBoothHandlers.Capture,
        ["exit_photo_booth"] = PhotoBoothHandlers.Exit,
        ["open_hair_design"] = HairDesignHandlers.Open,
        ["hair_groups"] = HairDesignHandlers.Groups,
        ["enter_hair_group"] = HairDesignHandlers.EnterGroup,
        ["set_hair_group_params"] = HairDesignHandlers.SetGroupParams,
        ["hair_group_action"] = HairDesignHandlers.Action,
        ["close_hair_design"] = HairDesignHandlers.Close,
        ["textures"] = TextureHandlers.List,
        ["texture_layers"] = TextureHandlers.Layers,
        ["export_texture_layer"] = TextureHandlers.ExportLayer,
        ["edit_texture_layer"] = TextureHandlers.EditLayer,
        ["exit"] = SessionHandlers.Exit,
        ["main_menu"] = SessionHandlers.MainMenu,
        ["categories"] = CategoryHandlers.List,
        ["enter"] = CategoryHandlers.Enter,
        ["presets"] = PresetHandlers.List,
        ["presets_full"] = PresetHandlers.ListFull,
        ["preset_preview_list"] = PresetHandlers.PreviewList,
        ["preset_preview_range"] = PresetHandlers.PreviewRange,
        ["select_preset"] = PresetHandlers.Select,
        ["set_param"] = ParamHandlers.Set,
        ["set_params"] = ParamHandlers.SetMany,
        ["labels"] = LabelHandlers.Labels,
        ["label_set"] = LabelHandlers.LabelSet,
        ["settingsprobe"] = SettingsHandlers.Probe,
        ["settingsdump"] = SettingsHandlers.Dump,
        ["settingsstate"] = SettingsHandlers.State,
        ["settingstoggle"] = SettingsHandlers.Toggle,
        ["settingsedit"] = SettingsHandlers.Edit,
        ["uiscreenshot"] = ScreenshotHandlers.UiScreenshot,
        ["i18ndump"] = I18nHandlers.Dump,
        ["i18nreload"] = I18nHandlers.Reload,
        ["i18nlang"] = I18nHandlers.Lang,
        ["renderprobe"] = RenderHandlers.Probe,
        ["rendermaasa"] = RenderHandlers.Msaa,
        ["renderscale"] = RenderHandlers.Scale,
        ["haircustom"] = PresetHandlers.Custom,
        ["create_custom_preset"] = PresetHandlers.CreateCustom,
        ["import_custom_preset"] = CustomItemHandlers.Import,
        ["export_custom_preset"] = CustomItemHandlers.Export,
        ["hook"] = DebugHandlers.Hook,
        ["unhook"] = DebugHandlers.Unhook,
        ["hooks"] = DebugHandlers.HooksList,
        ["memstat"] = DebugHandlers.MemStat,
        ["memclear"] = DebugHandlers.MemClear,
        ["memgc"] = DebugHandlers.MemGc,
    };

    // Test hooks: run a core handler directly on the calling coroutine (no dispatcher queue).
    public static IEnumerator TestCreate(Context ctx) => SessionHandlers.Create(ctx);
    public static IEnumerator TestPreviewList(Context ctx) => PresetHandlers.PreviewList(ctx);
    public static IEnumerator TestPreviewRange(Context ctx) => PresetHandlers.PreviewRange(ctx);
    public static IEnumerator TestSetParam(Context ctx) => ParamHandlers.Set(ctx);
    public static IEnumerator TestEnter(Context ctx) => CategoryHandlers.Enter(ctx);
    public static IEnumerator TestSelectPreset(Context ctx) => PresetHandlers.Select(ctx);

    /// <summary>Test context for <see cref="TestRun"/>.</summary>
    public static Context TestContext(string method, params string[] args)
        => new() { Method = method, Args = args ?? Array.Empty<string>() };

    /// <summary>Test hook: run ANY registered handler directly on the calling coroutine (no dispatcher
    /// queue, no EditRequired guard), so an in-plugin test can drive the public command surface.</summary>
    public static IEnumerator TestRun(Context ctx)
    {
        ctx.Method = (ctx.Method ?? "").ToLowerInvariant();
        return Handlers.TryGetValue(ctx.Method, out var handler) ? handler(ctx) : CommandUtil.Done();
    }
}
