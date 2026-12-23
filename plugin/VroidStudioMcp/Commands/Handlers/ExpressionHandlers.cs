using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace VroidStudioMcp;

/// <summary>Expression Editor command handlers: expressions, enter_expression, set_expression_param(s), exit_expression.</summary>
public static class ExpressionHandlers
{
    public static IEnumerator List(CommandDispatcher.Context ctx)
    {
        yield return CommandUtil.EnterSection("FaceEditor");
        var slots = Expressions.Slots(out var selectedName);
        var list = new List<object>(slots.Count);
        foreach (var s in slots)
        {
            list.Add(new Dictionary<string, object>
            {
                ["index"] = s.Index,
                ["name"] = s.Name,
                ["key"] = s.Key,
                ["selected"] = string.Equals(s.Name, selectedName, StringComparison.OrdinalIgnoreCase),
            });
        }
        ctx.Result = new Dictionary<string, object>
        {
            ["active"] = Expressions.IsActive(),
            ["selected"] = selectedName,
            ["expressions"] = list,
        };
    }

    public static IEnumerator Enter(CommandDispatcher.Context ctx)
    {
        var exprArg = CommandUtil.Arg(ctx, 0);
        if (string.IsNullOrEmpty(exprArg)) { ctx.Error = "usage: enter_expression <expression> [view]"; yield break; }

        var viewRaw = CommandUtil.Arg(ctx, 1) ?? "auto";
        var viewArg = viewRaw.ToLowerInvariant();
        bool viewSpecial = viewArg == "auto" || viewArg == "keep" || viewArg == "reset";
        string viewRegion = null;
        float viewYaw = 0f;
        if (!viewSpecial && !CameraApi.TryParseView(viewRaw, out viewRegion, out viewYaw))
        {
            ctx.Error = $"enter_expression: unknown view '{viewRaw}' (auto|keep|reset|<region>[:<angle>])";
            yield break;
        }

        yield return CommandUtil.EnterSection("FaceEditor");
        if (!Expressions.IsActive())
        {
            if (!Expressions.EnterMode(out var enterErr)) { ctx.Error = enterErr; yield break; }
            yield return CommandUtil.Settle(0.6f);
        }

        var slot = Expressions.ResolveSlot(exprArg, out var slotErr);
        if (slot == null) { ctx.Error = slotErr; yield break; }

        if (!Expressions.SelectSlot(slot, out var selErr)) { ctx.Error = selErr; yield break; }
        yield return CommandUtil.Settle(0.6f);

        string appliedView;
        if (viewArg == "keep") appliedView = "keep";
        else
        {
            if (viewArg == "reset") { CameraApi.ApplyCamera("reset"); appliedView = "reset"; }
            else if (viewArg == "auto") { CameraApi.ApplyCameraView("face", 0f); appliedView = "face"; }
            else { CameraApi.ApplyCameraView(viewRegion, viewYaw); appliedView = viewArg; }
            yield return CameraApi.WaitCameraIdle();
        }

        var parameters = Expressions.BuildParams(slot);
        ctx.Result = new Dictionary<string, object>
        {
            ["expression"] = slot.Name,
            ["index"] = slot.Index,
            ["view"] = appliedView,
            ["parameters"] = Expressions.SerializeParams(parameters),
        };
    }

    public static IEnumerator SetParam(CommandDispatcher.Context ctx)
    {
        var exprArg = CommandUtil.Arg(ctx, 0);
        var paramArg = CommandUtil.Arg(ctx, 1);
        var valArg = CommandUtil.Arg(ctx, 2);
        if (string.IsNullOrEmpty(exprArg) || string.IsNullOrEmpty(paramArg) || valArg == null)
        {
            ctx.Error = "usage: set_expression_param <expression> <param> <value>";
            yield break;
        }
        if (!ParamCodecCore.TryParseFinite(valArg, out var parsedVal))
        {
            ctx.Error = "set_expression_param: value must be a finite float";
            yield break;
        }

        yield return CommandUtil.EnterSection("FaceEditor");
        if (!Expressions.IsActive())
        {
            if (!Expressions.EnterMode(out var enterErr)) { ctx.Error = enterErr; yield break; }
            yield return CommandUtil.Settle(0.5f);
        }

        var slot = Expressions.ResolveSlot(exprArg, out var slotErr);
        if (slot == null) { ctx.Error = slotErr; yield break; }
        if (!Expressions.SelectSlot(slot, out var selErr)) { ctx.Error = selErr; yield break; }
        yield return CommandUtil.Settle(0.4f);

        var list = Expressions.BuildParams(slot);
        if (!Expressions.ResolveParam(list, paramArg, out var param, out var pErr))
        {
            ctx.Error = $"set_expression_param: {pErr}";
            yield break;
        }

        Signals.Arm();
        if (!Expressions.SetParamValue(param, parsedVal, out var applied, out var clamped, out var setErr))
        {
            ctx.Error = $"set_expression_param: {setErr}";
            yield break;
        }
        Expressions.UpdatePreview();
        yield return CommandUtil.Settle(1.0f);

        var result = new Dictionary<string, object>
        {
            ["expression"] = slot.Name,
            ["index"] = param.Index,
            ["label"] = param.Label,
            ["path"] = param.Path,
            ["value"] = Math.Round((double)applied, 3, MidpointRounding.AwayFromZero),
        };
        if (clamped) result["clamped"] = true;
        ctx.Result = result;
    }

    public static IEnumerator SetParams(CommandDispatcher.Context ctx)
    {
        var exprArg = CommandUtil.Arg(ctx, 0);
        var valuesJson = CommandUtil.Arg(ctx, 1);
        if (string.IsNullOrEmpty(exprArg) || string.IsNullOrEmpty(valuesJson))
        {
            ctx.Error = "usage: set_expression_params <expression> <values_json>";
            yield break;
        }

        var entries = new List<(string sel, string rawVal)>();
        try
        {
            using var doc = JsonDocument.Parse(valuesJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                ctx.Error = "set_expression_params: 'values' must be a JSON object of {param: value}";
                yield break;
            }
            foreach (var prop in doc.RootElement.EnumerateObject())
                entries.Add((prop.Name, CommandServerParser.ArgValue(prop.Value)));
        }
        catch (JsonException e)
        {
            ctx.Error = $"set_expression_params: invalid values JSON: {e.Message}";
            yield break;
        }
        if (entries.Count == 0)
        {
            ctx.Error = "set_expression_params: 'values' must not be empty";
            yield break;
        }

        yield return CommandUtil.EnterSection("FaceEditor");
        if (!Expressions.IsActive())
        {
            if (!Expressions.EnterMode(out var enterErr)) { ctx.Error = enterErr; yield break; }
            yield return CommandUtil.Settle(0.5f);
        }

        var slot = Expressions.ResolveSlot(exprArg, out var slotErr);
        if (slot == null) { ctx.Error = slotErr; yield break; }
        if (!Expressions.SelectSlot(slot, out var selErr)) { ctx.Error = selErr; yield break; }
        yield return CommandUtil.Settle(0.4f);

        var list = Expressions.BuildParams(slot);

        // Validate ALL entries up front so a bad selector/value causes zero mutations.
        var plan = new List<(Expressions.ParamRef param, float val)>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var (sel, rawVal) = entries[i];
            if (!Expressions.ResolveParam(list, sel, out var param, out var pErr))
            {
                ctx.Error = $"set_expression_params: entry {i} ('{sel}'): {pErr}";
                yield break;
            }
            if (!ParamCodecCore.TryParseFinite(rawVal, out var parsedVal))
            {
                ctx.Error = $"set_expression_params: entry {i} ('{sel}'): value must be a finite float";
                yield break;
            }
            plan.Add((param, parsedVal));
        }

        var appliedList = new List<object>(plan.Count);
        Signals.Arm();
        foreach (var (param, val) in plan)
        {
            if (!Expressions.SetParamValue(param, val, out var applied, out var clamped, out var setErr))
            {
                ctx.Error = $"set_expression_params: '{param.Path}' failed: {setErr}";
                yield break;
            }
            var item = new Dictionary<string, object>
            {
                ["index"] = param.Index,
                ["label"] = param.Label,
                ["path"] = param.Path,
                ["value"] = Math.Round((double)applied, 3, MidpointRounding.AwayFromZero),
            };
            if (clamped) item["clamped"] = true;
            appliedList.Add(item);
        }
        Expressions.UpdatePreview();
        yield return CommandUtil.Settle(1.0f);

        ctx.Result = new Dictionary<string, object>
        {
            ["expression"] = slot.Name,
            ["count"] = appliedList.Count,
            ["applied"] = appliedList,
        };
    }

    public static IEnumerator Exit(CommandDispatcher.Context ctx)
    {
        yield return CommandUtil.EnterSection("FaceEditor");
        bool wasActive = Expressions.IsActive();
        if (wasActive)
        {
            Expressions.ExitMode();
            yield return CommandUtil.Settle(0.5f);
        }
        ctx.Result = new Dictionary<string, object>
        {
            ["exited"] = wasActive,
            ["active"] = Expressions.IsActive(),
        };
    }
}
