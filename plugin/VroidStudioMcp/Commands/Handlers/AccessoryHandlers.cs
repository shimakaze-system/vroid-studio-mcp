using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using static VroidStudioMcp.Interop;

namespace VroidStudioMcp;

/// <summary>Accessories (AccessoryEditor) command handlers.</summary>
public static class AccessoryHandlers
{
    private sealed class PlannedParamWrite
    {
        public Parameters.ParamRef Param;
        public bool IsColor;
        public UnityEngine.Color Color;
        public float FloatVal;
        public bool Clamped;
        public object Echo;
    }

    public static IEnumerator List(CommandDispatcher.Context ctx)
    {
        Sections.SwitchSectionForCat("AccessoryEditor");
        yield return CommandUtil.Pause(0.3f);
        var vm = Accessories.EditorVm();
        if (vm == null) { ctx.Error = "accessories: AccessoryEditor.ViewModel not captured"; yield break; }
        Accessories.EnsureBones(vm);
        TryInvoke(vm, "UpdateInstances", out _, out _);
        foreach (var inst in Enumerate(Get(vm, "Instances")))
        {
            if (Get(inst, "SelectedBoneIndex") is int bi && bi == 0)
                TryInvoke(inst, "UpdateSelectedBoneIndex", out _, out _);
        }
        ctx.Result = new Dictionary<string, object>
        {
            ["section"] = "Accessories",
            ["templates"] = Accessories.ListTemplates(vm),
            ["instances"] = Accessories.ListInstances(vm),
            ["bones"] = Accessories.ListBones(vm),
        };
    }

    public static IEnumerator Add(CommandDispatcher.Context ctx)
    {
        var tplSel = CommandUtil.Arg(ctx, 0);
        if (string.IsNullOrEmpty(tplSel)) { ctx.Error = "usage: add_accessory <template>"; yield break; }

        Sections.SwitchSectionForCat("AccessoryEditor");
        yield return CommandUtil.Pause(0.3f);
        var vm = Accessories.EditorVm();
        if (vm == null) { ctx.Error = "add_accessory: AccessoryEditor.ViewModel not captured"; yield break; }
        Accessories.EnsureBones(vm);
        yield return CommandUtil.WaitUntil(() => !Accessories.IsModelModifying(), 10f);

        if (!Accessories.ResolveTemplate(vm, tplSel, out var tpl, out _, out var err))
        { ctx.Error = err; yield break; }

        int before = Accessories.InstanceCount(vm);
        Signals.Arm();
        var curTpl = Get(vm, "SelectedTemplate");
        bool ok;
        string addErr;
        if (SameNative(curTpl, tpl))
            ok = TryInvoke(vm, "AddSelectedTemplate", out _, out addErr);
        else
            ok = TryInvoke(vm, "set_SelectedTemplate", out _, out addErr, tpl);
        if (!ok)
        { ctx.Error = $"add_accessory: failed to add template: {addErr}"; yield break; }
        yield return CommandUtil.WaitUntil(() => !Accessories.IsModelModifying() && Accessories.InstanceCount(vm) > before, 15f);
        yield return CommandUtil.Settle(0.8f);

        TryInvoke(vm, "UpdateInstances", out _, out _);
        Accessories.EnsureBones(vm);
        var items = Enumerate(Get(vm, "Instances")).ToList();
        if (items.Count <= before)
        { ctx.Error = "add_accessory: template did not produce a new accessory instance"; yield break; }

        int newIdx = items.Count - 1;
        TryInvoke(items[newIdx], "UpdateSelectedBoneIndex", out _, out _);
        ctx.Result = Accessories.DescribeInstance(vm, items[newIdx], newIdx, includeParams: false);
    }

    public static IEnumerator Enter(CommandDispatcher.Context ctx)
    {
        var instSel = CommandUtil.Arg(ctx, 0);
        if (string.IsNullOrEmpty(instSel)) { ctx.Error = "usage: enter_accessory <index|name> [view]"; yield break; }

        var viewRaw = CommandUtil.Arg(ctx, 1) ?? "auto";
        var viewArg = viewRaw.ToLowerInvariant();
        bool viewSpecial = viewArg == "auto" || viewArg == "keep" || viewArg == "reset";
        string viewRegion = null; float viewYaw = 0f;
        if (!viewSpecial && !CameraApi.TryParseView(viewRaw, out viewRegion, out viewYaw))
        { ctx.Error = $"enter_accessory: unknown view '{viewRaw}' (auto|keep|reset|<region>[:<angle>])"; yield break; }

        Sections.SwitchSectionForCat("AccessoryEditor");
        yield return CommandUtil.Pause(0.3f);
        var vm = Accessories.EditorVm();
        if (vm == null) { ctx.Error = "enter_accessory: AccessoryEditor.ViewModel not captured"; yield break; }
        Accessories.EnsureBones(vm);

        if (!Accessories.ResolveInstance(vm, instSel, out var inst, out var idx, out var err))
        { ctx.Error = err; yield break; }

        Interop.Set(vm, "SelectedIndex", idx);
        yield return CommandUtil.Pause(0.3f);

        var result = Accessories.DescribeInstance(vm, inst, idx, includeParams: true);
        result["bones"] = Accessories.ListBones(vm);

        if (viewArg == "keep") result["view"] = "keep";
        else
        {
            if (viewArg == "reset") { CameraApi.ApplyCamera("reset"); result["view"] = "reset"; }
            else if (viewArg == "auto")
            {
                var hb = result["human_bone"] as string ?? "";
                var autoRegion = hb.Contains("Head", StringComparison.OrdinalIgnoreCase) || hb.Contains("Neck", StringComparison.OrdinalIgnoreCase)
                    ? "head" : "body";
                CameraApi.ApplyCameraView(autoRegion, 0f);
                result["view"] = autoRegion;
            }
            else { CameraApi.ApplyCameraView(viewRegion, viewYaw); result["view"] = viewArg; }
            yield return CameraApi.WaitCameraIdle();
        }
        ctx.Result = result;
    }

    public static IEnumerator Set(CommandDispatcher.Context ctx)
    {
        var instSel = CommandUtil.Arg(ctx, 0);
        var optsJson = CommandUtil.Arg(ctx, 1);
        if (string.IsNullOrEmpty(instSel) || string.IsNullOrEmpty(optsJson))
        { ctx.Error = "usage: set_accessory <index|name> <options_json>"; yield break; }

        if (!AccessoryOptions.TryParseFromJson(optsJson, out var opts, out var optErr))
        { ctx.Error = optErr; yield break; }

        Sections.SwitchSectionForCat("AccessoryEditor");
        yield return CommandUtil.Pause(0.3f);
        var vm = Accessories.EditorVm();
        if (vm == null) { ctx.Error = "set_accessory: AccessoryEditor.ViewModel not captured"; yield break; }
        Accessories.EnsureBones(vm);

        if (!Accessories.ResolveInstance(vm, instSel, out var inst, out var idx, out var rErr))
        { ctx.Error = rErr; yield break; }

        Interop.Set(vm, "SelectedIndex", idx);
        yield return CommandUtil.Pause(0.2f);

        // Validate bone and ALL parameter writes up front (zero partial writes).
        int boneIdx = -1;
        if (opts.Bone != null && !Accessories.ResolveBoneIndex(vm, opts.Bone, out boneIdx, out _, out var bErr))
        { ctx.Error = bErr; yield break; }

        var paramList = opts.Values.Count > 0 ? Accessories.BuildInstanceParams(vm, inst) : null;
        var plan = new List<PlannedParamWrite>(opts.Values.Count);
        for (int i = 0; i < opts.Values.Count; i++)
        {
            var (sel, rawVal) = opts.Values[i];
            if (!Accessories.TryResolveParam(paramList, sel, out var p, out var pErr))
            { ctx.Error = $"set_accessory: value {i} ('{sel}'): {pErr}"; yield break; }
            if (p.Kind == "color")
            {
                if (!ParamCodec.TryParseColor(rawVal, out var col))
                { ctx.Error = $"set_accessory: value {i} ('{sel}'): color must be #RRGGBB or r,g,b (0-1)"; yield break; }
                plan.Add(new PlannedParamWrite { Param = p, IsColor = true, Color = col, Echo = ParamCodec.Hex(col) });
            }
            else
            {
                if (!ParamCodecCore.TryParseFinite(rawVal, out var f))
                { ctx.Error = $"set_accessory: value {i} ('{sel}'): value must be a finite float"; yield break; }
                bool clamped = false;
                if (ParamCodecCore.TryDbl(p.Min, out var min) && ParamCodecCore.TryDbl(p.Max, out var max) && max > min)
                {
                    double lo = min, hi = max;
                    if (ParamCodecCore.TryDbl(p.Value, out var cur)) { lo = Math.Min(lo, cur); hi = Math.Max(hi, cur); }
                    if (f < lo) { f = (float)lo; clamped = true; }
                    else if (f > hi) { f = (float)hi; clamped = true; }
                }
                plan.Add(new PlannedParamWrite
                {
                    Param = p,
                    IsColor = false,
                    FloatVal = f,
                    Clamped = clamped,
                    Echo = Math.Round((double)f, 3, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture),
                });
            }
        }

        Signals.Arm();
        if (opts.Editable == true) TryInvoke(inst, "SetEditability", out _, out _, true);
        if (opts.Bone != null && !Accessories.SetBone(inst, boneIdx, out var sbErr))
        { ctx.Error = sbErr; yield break; }
        if (opts.Visible.HasValue) TryInvoke(inst, "SetVisibility", out _, out _, opts.Visible.Value);
        if (opts.Position != null || opts.Rotation != null || opts.Scale != null)
        {
            if (!Accessories.ApplyTransform(inst, opts.Position, opts.Rotation, opts.Scale, out var trErr))
            { ctx.Error = $"set_accessory: transform failed: {trErr}"; yield break; }
        }

        var applied = new List<object>(plan.Count);
        foreach (var w in plan)
        {
            if (w.IsColor) Invoke(w.Param.Target, w.Param.Setter ?? "set_Color", w.Color);
            else Invoke(w.Param.Target, w.Param.Kind == "combined" ? "set_CombinedValue" : "set_Value", w.FloatVal);
            var item = new Dictionary<string, object>
            {
                ["path"] = w.Param.Path,
                ["value"] = w.Echo,
            };
            if (w.Clamped) item["clamped"] = true;
            applied.Add(item);
        }
        if (opts.Editable == false) TryInvoke(inst, "SetEditability", out _, out _, false);
        yield return CommandUtil.Settle(1.0f);

        var res = Accessories.DescribeInstance(vm, inst, idx, includeParams: false);
        if (applied.Count > 0) res["applied"] = applied;
        ctx.Result = res;
    }

    public static IEnumerator Remove(CommandDispatcher.Context ctx)
    {
        var instSel = CommandUtil.Arg(ctx, 0);
        if (string.IsNullOrEmpty(instSel)) { ctx.Error = "usage: remove_accessory <index|name>"; yield break; }

        Sections.SwitchSectionForCat("AccessoryEditor");
        yield return CommandUtil.Pause(0.3f);
        var vm = Accessories.EditorVm();
        if (vm == null) { ctx.Error = "remove_accessory: AccessoryEditor.ViewModel not captured"; yield break; }
        Accessories.EnsureBones(vm);
        yield return CommandUtil.WaitUntil(() => !Accessories.IsModelModifying(), 10f);

        if (!Accessories.ResolveInstance(vm, instSel, out var inst, out var idx, out var rErr))
        { ctx.Error = rErr; yield break; }

        var name = Get(inst, "TranslatedDisplayName") as string ?? $"Accessory_{idx}";
        int before = Accessories.InstanceCount(vm);
        Interop.Set(vm, "SelectedIndex", idx);
        if (Get(inst, "IsEditable") is bool ed && !ed)
            TryInvoke(inst, "SetEditability", out _, out _, true);
        Signals.Arm();
        if (!TryInvoke(vm, "RemoveSelectedInstance", out _, out var remErr))
        { ctx.Error = $"remove_accessory: failed: {remErr}"; yield break; }
        yield return CommandUtil.WaitUntil(() => !Accessories.IsModelModifying() && Accessories.InstanceCount(vm) < before, 10f);
        yield return CommandUtil.Settle(0.5f);

        int remaining = Accessories.InstanceCount(vm);
        if (remaining >= before)
        { ctx.Error = $"remove_accessory: failed to remove '{name}'"; yield break; }

        ctx.Result = new Dictionary<string, object>
        {
            ["removed"] = true,
            ["name"] = name,
            ["remaining"] = remaining,
        };
    }
}
