using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using static VroidStudioMcp.Interop;

namespace VroidStudioMcp;

/// <summary>Hair Design Editor command handlers.</summary>
public static class HairDesignHandlers
{
    private sealed class PlannedWrite
    {
        public HairDesign.ParamEntry Param;
        public float FloatVal;
        public int IntVal;
        public bool Clamped;
        public object Echo;
    }

    public static IEnumerator Open(CommandDispatcher.Context ctx)
    {
        var tab = CommandUtil.Arg(ctx, 0);
        if (string.IsNullOrEmpty(tab)) { ctx.Error = "usage: open_hair_design <category>"; yield break; }

        if (HairDesign.IsActive())
        {
            var groupsNow = HairDesign.ListGroups(out _);
            ctx.Result = new Dictionary<string, object>
            {
                ["active"] = true,
                ["category"] = HairDesign.ActiveCategoryTab ?? tab,
                ["groups"] = groupsNow,
            };
            yield break;
        }

        yield return CommandUtil.EnterSection("HairEditor");
        if (!HairDesign.Enter(tab, out var err)) { ctx.Error = err; yield break; }
        yield return CommandUtil.WaitUntil(() => HairDesign.IsActive(), 15f);
        if (!HairDesign.IsActive()) { ctx.Error = "open_hair_design: Hair Design Editor did not activate"; yield break; }
        yield return CommandUtil.Settle(0.5f);

        ctx.Result = new Dictionary<string, object>
        {
            ["active"] = true,
            ["category"] = tab,
            ["groups"] = HairDesign.ListGroups(out _),
        };
    }

    public static IEnumerator Groups(CommandDispatcher.Context ctx)
    {
        if (!HairDesign.IsActive())
        { ctx.Error = "hair_groups: Hair Design Editor is not open; call open_hair_design first"; yield break; }

        var groups = HairDesign.ListGroups(out var hasSel);
        ctx.Result = new Dictionary<string, object>
        {
            ["active"] = true,
            ["category"] = HairDesign.ActiveCategoryTab,
            ["has_selection"] = hasSel,
            ["groups"] = groups,
        };
    }

    public static IEnumerator EnterGroup(CommandDispatcher.Context ctx)
    {
        var groupSel = CommandUtil.Arg(ctx, 0);
        if (string.IsNullOrEmpty(groupSel)) { ctx.Error = "usage: enter_hair_group <group>"; yield break; }
        if (!HairDesign.IsActive())
        { ctx.Error = "enter_hair_group: Hair Design Editor is not open; call open_hair_design first"; yield break; }

        if (!HairDesign.ResolveGroup(groupSel, out var node, out var idx, out var err))
        { ctx.Error = err; yield break; }

        HairDesign.SelectGroup(node);
        yield return CommandUtil.Pause(0.3f);

        var vm = HairDesign.DesignVm();
        var pars = HairDesign.BuildGroupParams(vm);
        var materials = pars.Where(p => p.Kind == "material").SelectMany(p => p.Options ?? new List<object>()).ToList();
        var tn = TypeName(node) ?? "";

        ctx.Result = new Dictionary<string, object>
        {
            ["group"] = Get(node, "TranslatedDisplayName") as string,
            ["index"] = idx,
            ["kind"] = tn.Contains("Brush", StringComparison.OrdinalIgnoreCase) ? "brush" : "procedural",
            ["visible"] = Get(node, "IsVisible") is bool v && v,
            ["parameters"] = HairDesign.SerializeParams(pars),
            ["materials"] = materials,
        };
    }

    public static IEnumerator SetGroupParams(CommandDispatcher.Context ctx)
    {
        var groupSel = CommandUtil.Arg(ctx, 0);
        var valuesJson = CommandUtil.Arg(ctx, 1);
        if (string.IsNullOrEmpty(groupSel) || string.IsNullOrEmpty(valuesJson))
        { ctx.Error = "usage: set_hair_group_params <group> <values_json>"; yield break; }
        if (!HairDesign.IsActive())
        { ctx.Error = "set_hair_group_params: Hair Design Editor is not open; call open_hair_design first"; yield break; }

        var entries = new List<(string sel, string rawVal)>();
        try
        {
            using var doc = JsonDocument.Parse(valuesJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            { ctx.Error = "set_hair_group_params: 'values' must be a JSON object of {param: value}"; yield break; }
            foreach (var p in doc.RootElement.EnumerateObject())
                entries.Add((p.Name, CommandServerParser.ArgValue(p.Value)));
        }
        catch (JsonException e) { ctx.Error = $"set_hair_group_params: invalid values JSON: {e.Message}"; yield break; }
        if (entries.Count == 0) { ctx.Error = "set_hair_group_params: 'values' must not be empty"; yield break; }

        if (!HairDesign.ResolveGroup(groupSel, out var node, out _, out var rErr))
        { ctx.Error = rErr; yield break; }

        HairDesign.SelectGroup(node);
        yield return CommandUtil.Pause(0.3f);

        var list = HairDesign.BuildGroupParams(HairDesign.DesignVm());
        var plan = new List<PlannedWrite>(entries.Count);
        var warnings = new List<object>();

        // Validate ALL entries up front (zero partial writes).
        for (int i = 0; i < entries.Count; i++)
        {
            var (sel, rawVal) = entries[i];
            if (!HairDesign.ResolveParam(list, sel, out var param, out var pErr))
            { ctx.Error = $"set_hair_group_params: entry {i} ('{sel}'): {pErr}"; yield break; }

            if (param.Kind == "float")
            {
                if (!ParamCodecCore.TryParseFinite(rawVal, out var f))
                { ctx.Error = $"set_hair_group_params: entry {i} ('{sel}'): value must be a finite float"; yield break; }
                bool clamped = false;
                if (ParamCodecCore.TryDbl(param.Min, out var min) && ParamCodecCore.TryDbl(param.Max, out var max) && max > min)
                {
                    if (f < (float)min) { f = (float)min; clamped = true; }
                    else if (f > (float)max) { f = (float)max; clamped = true; }
                }
                if (HairDesignOptions.IsDegenerateArchValue(param.Label, f))
                    warnings.Add("Arch of Hair Length = 0.5 exactly can degenerate hair geometry in VRoid Studio.");
                plan.Add(new PlannedWrite { Param = param, FloatVal = f, Clamped = clamped, Echo = Math.Round((double)f, 3, MidpointRounding.AwayFromZero) });
            }
            else if (param.Kind == "int")
            {
                if (!ArgParse.Int(rawVal, sel, out var iv, out var iErr))
                { ctx.Error = $"set_hair_group_params: entry {i}: {iErr}"; yield break; }
                bool clamped = false;
                if (ParamCodecCore.TryDbl(param.Min, out var min) && ParamCodecCore.TryDbl(param.Max, out var max) && max >= min)
                {
                    if (iv < (int)min) { iv = (int)min; clamped = true; }
                    else if (iv > (int)max) { iv = (int)max; clamped = true; }
                }
                plan.Add(new PlannedWrite { Param = param, IntVal = iv, Clamped = clamped, Echo = iv });
            }
            else if (param.Kind == "enum")
            {
                if (!TryResolveEnumIndex(param, rawVal, out var eIdx, out var eErr))
                { ctx.Error = $"set_hair_group_params: entry {i} ('{sel}'): {eErr}"; yield break; }
                plan.Add(new PlannedWrite { Param = param, IntVal = eIdx, Echo = eIdx });
            }
            else if (param.Kind == "material")
            {
                if (!TryResolveMaterialIndex(param, rawVal, out var mIdx, out var mErr))
                { ctx.Error = $"set_hair_group_params: entry {i} ('{sel}'): {mErr}"; yield break; }
                plan.Add(new PlannedWrite { Param = param, IntVal = mIdx, Echo = mIdx });
            }
        }

        Signals.Arm();
        var applied = new List<object>(plan.Count);
        foreach (var w in plan)
        {
            if (w.Param.Kind == "float") Set(w.Param.Target, "Value", w.FloatVal);
            else if (w.Param.Kind == "int") Set(w.Param.Target, "Value", w.IntVal);
            else if (w.Param.Kind == "enum") Set(w.Param.Target, "Index", w.IntVal);
            else if (w.Param.Kind == "material")
            {
                var mats = Enumerate(Get(w.Param.Target, "MaterialNodes")).ToList();
                if (w.IntVal >= 0 && w.IntVal < mats.Count) Set(w.Param.Target, "SelectedMaterial", mats[w.IntVal]);
            }
            var item = new Dictionary<string, object> { ["path"] = w.Param.Path, ["value"] = w.Echo };
            if (w.Clamped) item["clamped"] = true;
            applied.Add(item);
        }
        yield return CommandUtil.Settle(1.0f);

        var res = new Dictionary<string, object>
        {
            ["group"] = Get(node, "TranslatedDisplayName") as string,
            ["count"] = applied.Count,
            ["applied"] = applied,
        };
        if (warnings.Count > 0) res["warnings"] = warnings;
        ctx.Result = res;
    }

    public static IEnumerator Action(CommandDispatcher.Context ctx)
    {
        if (!HairDesign.IsActive())
        { ctx.Error = "hair_group_action: Hair Design Editor is not open; call open_hair_design first"; yield break; }

        var actionRaw = CommandUtil.Arg(ctx, 0);
        var optsJson = CommandUtil.Arg(ctx, 1);
        if (!HairDesignOptions.TryParseAction(actionRaw, optsJson, out var opts, out var optErr))
        { ctx.Error = optErr; yield break; }

        var vm = HairDesign.DesignVm();
        var ah = HairDesign.ActionHandlerVm();
        object node = null;
        if (opts.Action != "add_procedural" && opts.Action != "add_brush" && opts.Action != "deselect" && opts.Action != "delete_unused_materials")
        {
            if (!HairDesign.ResolveGroup(opts.Group, out node, out _, out var rErr))
            { ctx.Error = rErr; yield break; }
        }

        var path = node != null ? Get(node, "HairGroupPath") : null;
        bool isBrush = node != null && (TypeName(node) ?? "").Contains("Brush", StringComparison.OrdinalIgnoreCase);

        Signals.Arm();
        string err = null;
        switch (opts.Action)
        {
            case "add_procedural":
                if (!TryInvoke(vm, "AddProceduralGuide", out _, out err)) { ctx.Error = err; yield break; }
                break;
            case "add_brush":
                if (!TryInvoke(vm, "AddBrushGuide", out _, out err)) { ctx.Error = err; yield break; }
                break;
            case "select":
                HairDesign.SelectGroup(node);
                break;
            case "deselect":
                HairDesign.SelectGroup(null);
                break;
            case "rename":
                if (!HairDesign.RenameGroup(node, opts.Name, out err)) { ctx.Error = err; yield break; }
                break;
            case "visibility":
            {
                bool cur = Get(node, "IsVisible") is bool v && v;
                if (cur != opts.Visible.Value)
                    if (!TryInvoke(ah, "ToggleHairGroupVisibility", out _, out err, path)) { ctx.Error = err; yield break; }
                break;
            }
            case "clone":
            {
                var before = Enumerate(Get(vm, "HairGroups")).ToList();
                var cloneMethod = isBrush ? "CloneBrushHairGroup" : "CloneProceduralHairGroup";
                if (!TryInvoke(ah, cloneMethod, out _, out err, path)) { ctx.Error = err; yield break; }
                yield return CommandUtil.Settle(0.8f);
                if (!string.IsNullOrWhiteSpace(opts.Name))
                {
                    var after = Enumerate(Get(vm, "HairGroups")).ToList();
                    var added = after.FirstOrDefault(g => !before.Any(b => SameNative(b, g))) ?? after.LastOrDefault();
                    if (added != null) HairDesign.RenameGroup(added, opts.Name, out _);
                }
                break;
            }
            case "delete":
                if (!TryInvoke(ah, isBrush ? "DeleteBrushHairGroup" : "DeleteProceduralHairGroup", out _, out err, path))
                { ctx.Error = err; yield break; }
                break;
            case "smooth":
                if (!isBrush) { ctx.Error = "hair_group_action 'smooth': supported for brush groups only"; yield break; }
                if (!TryInvoke(ah, "SmoothBrushHairGroup", out _, out err, path)) { ctx.Error = err; yield break; }
                break;
            case "flip":
                if (!isBrush) { ctx.Error = "hair_group_action 'flip': supported for brush groups only"; yield break; }
                if (!TryInvoke(ah, "FlipBrushHairGroup", out _, out err, path)) { ctx.Error = err; yield break; }
                break;
            case "convert_to_brush":
                if (isBrush) { ctx.Error = "hair_group_action 'convert_to_brush': group is already a brush group"; yield break; }
                if (!TryInvoke(ah, "ConvertToBrushHair", out _, out err, path)) { ctx.Error = err; yield break; }
                break;
            case "duplicate_material":
            {
                HairDesign.SelectGroup(node);
                yield return CommandUtil.Pause(0.3f);
                var mp = HairDesign.FindMaterialParam(vm);
                if (mp == null) { ctx.Error = "hair_group_action: MaterialParameterViewModel not found"; yield break; }
                if (!TryInvoke(mp, "DuplicateSharedHairMaterial", out _, out err)) { ctx.Error = err; yield break; }
                break;
            }
            case "set_material_color":
            {
                HairDesign.SelectGroup(node);
                yield return CommandUtil.Pause(0.3f);
                var mp = HairDesign.FindMaterialParam(vm);
                if (mp == null) { ctx.Error = "hair_group_action: MaterialParameterViewModel not found"; yield break; }
                if (!ParamCodec.TryParseColor(opts.Value, out var col)) { ctx.Error = "color must be #RRGGBB or r,g,b (0-1)"; yield break; }
                if (HairDesign.SetMaterialColor(mp, col, out err) == 0) { ctx.Error = err; yield break; }
                break;
            }
            case "delete_unused_materials":
                if (!TryInvoke(ah, "DeleteUnusedMaterials", out _, out err)) { ctx.Error = err; yield break; }
                break;
        }

        yield return CommandUtil.Settle(0.8f);
        ctx.Result = new Dictionary<string, object>
        {
            ["action"] = opts.Action,
            ["ok"] = true,
            ["groups"] = HairDesign.ListGroups(out var hasSel),
            ["has_selection"] = hasSel,
        };
    }

    public static IEnumerator Close(CommandDispatcher.Context ctx)
    {
        if (!HairDesignOptions.TryParseCloseMode(CommandUtil.Arg(ctx, 0), out var mode, out var err))
        { ctx.Error = err; yield break; }

        if (!HairDesign.IsActive())
        {
            ctx.Result = new Dictionary<string, object> { ["closed"] = false, ["mode"] = mode, ["save_notices"] = new List<string>() };
            yield break;
        }

        HairDesign.BeginCloseArm(mode);
        bool triggered;
        string trigErr = null;
        try
        {
            triggered = HairDesign.TriggerClose(out trigErr);
            if (triggered)
                yield return CommandUtil.WaitUntil(() => !HairDesign.IsActive(), 15f);
        }
        finally
        {
            HairDesign.EndCloseArm();
        }

        if (!triggered) { ctx.Error = trigErr ?? "close_hair_design: failed to trigger close"; yield break; }
        yield return CommandUtil.Settle(0.4f);

        ctx.Result = new Dictionary<string, object>
        {
            ["closed"] = !HairDesign.IsActive(),
            ["mode"] = mode,
            ["save_notices"] = HairDesign.TakeSaveNotices(),
        };
    }

    private static bool TryResolveEnumIndex(HairDesign.ParamEntry p, string raw, out int idx, out string error)
    {
        idx = -1; error = null;
        var opts = p.Options ?? new List<object>();
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            if (parsed < 0 || parsed >= opts.Count) { error = $"enum index {parsed} out of range (0..{opts.Count - 1})"; return false; }
            idx = parsed; return true;
        }
        for (int i = 0; i < opts.Count; i++)
        {
            if (opts[i] is Dictionary<string, object> d && d.TryGetValue("name", out var n) &&
                string.Equals(n as string, raw, StringComparison.OrdinalIgnoreCase))
            { idx = i; return true; }
        }
        error = $"unknown enum option '{raw}'";
        return false;
    }

    private static bool TryResolveMaterialIndex(HairDesign.ParamEntry p, string raw, out int idx, out string error)
    {
        idx = -1; error = null;
        var opts = p.Options ?? new List<object>();
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            if (parsed < 0 || parsed >= opts.Count) { error = $"material index {parsed} out of range (0..{opts.Count - 1})"; return false; }
            idx = parsed; return true;
        }
        for (int i = 0; i < opts.Count; i++)
        {
            if (opts[i] is Dictionary<string, object> d && d.TryGetValue("name", out var n) &&
                string.Equals(n as string, raw, StringComparison.OrdinalIgnoreCase))
            { idx = i; return true; }
        }
        error = $"unknown material '{raw}'";
        return false;
    }
}
