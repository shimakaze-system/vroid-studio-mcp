using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using static VroidStudioMcp.Interop;
using static VroidStudioMcp.VroidState;

namespace VroidStudioMcp;

/// <summary>set_param / set_params: address category parameters by index/path/name and apply atomically.</summary>
public static class ParamHandlers
{
    private const string HairMaterialWarning =
        "Custom hair materials detected: setting global hair colors overrides shared template colors and may overwrite custom material styling.";

    private sealed class PlannedWrite
    {
        public Parameters.ParamRef Param;
        public int Index;
        public bool IsColor;
        public UnityEngine.Color Color;
        public float FloatValue;
        public bool Clamped;
        public string Echo;
    }

    // Address a parameter by index or name. section/category are REQUIRED on purpose: a shorter form
    // that reuses the "last entered category" was deliberately removed - hidden state makes correctness
    // depend on call history and can silently write to the wrong category after a rebuild/re-enter.
    public static IEnumerator Set(CommandDispatcher.Context ctx)
    {
        var section = CommandUtil.ResolveSectionArg(ctx, 0, "usage: set_param <section> <category> <index|name> <value>");
        var tab = CommandUtil.Arg(ctx, 1);
        var sel = CommandUtil.Arg(ctx, 2);
        var value = CommandUtil.Arg(ctx, 3);
        if (section == null) yield break;
        if (tab == null || sel == null || value == null)
        { ctx.Error = "usage: set_param <section> <category> <index|name> <value>"; yield break; }

        yield return CommandUtil.EnterSection(section);
        if (section == "FaceEditor" && Expressions.IsActive())
        {
            Expressions.ExitMode();
            yield return CommandUtil.Settle(0.4f);
        }
        var category = CommandUtil.EnterCategory(section, tab);
        if (category == null) { ctx.Error = $"no tab '{tab}'{CommandUtil.TabHint(section)}"; yield break; }
        yield return CommandUtil.Pause(0.6f);
        var list = Parameters.Build(section, tab, category);

        if (!TryResolveParam(list, section, tab, sel, out var param, out var resolveErr))
        { ctx.Error = resolveErr; yield break; }

        if (!TryPrepareWrite(param, value, out var write, out var valErr))
        { ctx.Error = valErr; yield break; }

        Signals.Arm();
        ApplyWrite(write);
        yield return CommandUtil.Settle(1.5f);

        var result = new Dictionary<string, object> { ["index"] = write.Index, ["label"] = write.Param.Label, ["value"] = write.Echo };
        if (write.Clamped) result["clamped"] = true;
        if (IsGlobalHairColor(param) && HasCustomHairMaterials())
            result["warnings"] = new List<object> { HairMaterialWarning };
        ctx.Result = result;
    }

    /// <summary>set_params: apply multiple parameter updates to one category in a single engine rebuild.
    /// Validates ALL selectors and values up front before performing any mutation.</summary>
    public static IEnumerator SetMany(CommandDispatcher.Context ctx)
    {
        const string usage = "usage: set_params <section> <category> <values_json>";
        var section = CommandUtil.ResolveSectionArg(ctx, 0, usage);
        var tab = CommandUtil.Arg(ctx, 1);
        var valuesJson = CommandUtil.Arg(ctx, 2);
        if (section == null) yield break;
        if (tab == null || string.IsNullOrEmpty(valuesJson)) { ctx.Error = usage; yield break; }

        var entries = new List<(string sel, string rawVal)>();
        try
        {
            using var doc = JsonDocument.Parse(valuesJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            { ctx.Error = "set_params: 'values' must be a JSON object of {selector: value}"; yield break; }
            foreach (var prop in doc.RootElement.EnumerateObject())
                entries.Add((prop.Name, CommandServerParser.ArgValue(prop.Value)));
        }
        catch (JsonException e)
        { ctx.Error = $"set_params: invalid values JSON: {e.Message}"; yield break; }
        if (entries.Count == 0) { ctx.Error = "set_params: 'values' must not be empty"; yield break; }

        yield return CommandUtil.EnterSection(section);
        if (section == "FaceEditor" && Expressions.IsActive())
        {
            Expressions.ExitMode();
            yield return CommandUtil.Settle(0.4f);
        }
        var category = CommandUtil.EnterCategory(section, tab);
        if (category == null) { ctx.Error = $"no tab '{tab}'{CommandUtil.TabHint(section)}"; yield break; }
        yield return CommandUtil.Pause(0.6f);
        var list = Parameters.Build(section, tab, category);

        // Validate ALL selectors and values before writing anything (zero partial writes).
        var plan = new List<PlannedWrite>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var (sel, rawVal) = entries[i];
            if (!TryResolveParam(list, section, tab, sel, out var param, out var resolveErr))
            { ctx.Error = $"set_params: entry {i} ('{sel}'): {resolveErr}"; yield break; }
            if (!TryPrepareWrite(param, rawVal, out var write, out var valErr))
            { ctx.Error = $"set_params: entry {i} ('{sel}'): {valErr}"; yield break; }
            plan.Add(write);
        }

        Signals.Arm();
        bool touchesGlobalHair = false;
        var applied = new List<object>(plan.Count);
        foreach (var w in plan)
        {
            ApplyWrite(w);
            if (IsGlobalHairColor(w.Param)) touchesGlobalHair = true;
            var item = new Dictionary<string, object>
            {
                ["index"] = w.Index,
                ["label"] = w.Param.Label,
                ["path"] = w.Param.Path,
                ["value"] = w.Echo,
            };
            if (w.Clamped) item["clamped"] = true;
            applied.Add(item);
        }
        yield return CommandUtil.Settle(1.5f);

        var result = new Dictionary<string, object>
        {
            ["section"] = Sections.SectionLabel(section),
            ["category"] = tab,
            ["count"] = applied.Count,
            ["applied"] = applied,
        };
        if (touchesGlobalHair && HasCustomHairMaterials())
            result["warnings"] = new List<object> { HairMaterialWarning };
        ctx.Result = result;
    }

    private static bool TryResolveParam(
        List<Parameters.ParamRef> list, string section, string tab, string sel,
        out Parameters.ParamRef param, out string error)
    {
        param = null;
        error = null;
        if (int.TryParse(sel, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
        {
            if (i < 0 || i >= list.Count) { error = "index out of range"; return false; }
            param = list[i];
            return true;
        }
        var matches = list.Where(p =>
            string.Equals(p.Path, sel, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Label, sel, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Name, sel, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Id, sel, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Key, sel, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
        {
            if (section == "HairEditor" && tab != "Base Hair" && IsHairGlobalSelector(sel))
                error = list.Count == 0
                    ? $"no parameter '{sel}' in '{tab}': select a preset first; global hair colours are shared across non-Base tabs"
                    : $"no parameter '{sel}' in '{tab}'; global hair colours are addressed as 'Hairstyle/Main' / 'Hairstyle/Emission'";
            else error = $"no parameter '{sel}' in '{tab}'";
            return false;
        }
        if (matches.Count > 1) { error = $"ambiguous parameter '{sel}' ({matches.Count} matches)"; return false; }
        param = matches[0];
        return true;
    }

    private static bool TryPrepareWrite(Parameters.ParamRef param, string rawValue, out PlannedWrite write, out string error)
    {
        write = null;
        error = null;
        if (param.Kind == "color")
        {
            if (!ParamCodec.TryParseColor(rawValue, out var color))
            { error = "color must be #RRGGBB or r,g,b (0-1)"; return false; }
            write = new PlannedWrite
            {
                Param = param,
                Index = param.Index,
                IsColor = true,
                Color = color,
                Echo = ParamCodec.Hex(color),
            };
            return true;
        }

        if (!ParamCodec.TryParseFinite(rawValue, out var f))
        { error = "value must be a finite float"; return false; }
        bool clamped = false;
        if (ParamCodec.TryDbl(param.Min, out var min) && ParamCodec.TryDbl(param.Max, out var max) && max > min)
        {
            double lo = min, hi = max;
            if (ParamCodec.TryDbl(param.Value, out var cur)) { lo = Math.Min(lo, cur); hi = Math.Max(hi, cur); }
            if (f < lo) { f = (float)lo; clamped = true; }
            else if (f > hi) { f = (float)hi; clamped = true; }
        }
        write = new PlannedWrite
        {
            Param = param,
            Index = param.Index,
            IsColor = false,
            FloatValue = f,
            Clamped = clamped,
            Echo = Math.Round((double)f, 3, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture),
        };
        return true;
    }

    private static void ApplyWrite(PlannedWrite w)
    {
        if (w.IsColor) Invoke(w.Param.Target, w.Param.Setter ?? "set_Color", w.Color);
        else Invoke(w.Param.Target, w.Param.Kind == "combined" ? "set_CombinedValue" : "set_Value", w.FloatValue);
    }

    private static bool IsGlobalHairColor(Parameters.ParamRef param) =>
        param != null && param.Kind == "color" &&
        (string.Equals(param.ColorId, "Hair|Main", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(param.ColorId, "Hair|Emission", StringComparison.OrdinalIgnoreCase));

    // Check VRoidCore's GetAllMaterialsQuery + GetIsMaterialDeletableQuery across worn non-base hair
    // categories. Deletable materials are user-duplicated/custom materials rather than built-in templates.
    private static bool HasCustomHairMaterials()
    {
        try
        {
            if (_editRootVm == null) return false;
            var hairEditor = Get(_editRootVm, "HairEditor");
            if (hairEditor == null) return false;
            var engine = Get(hairEditor, "_engine") ?? Get(_editRootVm, "_engineModel");
            var activeModel = Get(Get(engine, "Context"), "ActiveModel");
            if (activeModel == null) return false;

            var qAllType = FindType("VRoidCore.Editing.Query.GetAllMaterialsQuery");
            var qDelType = FindType("VRoidCore.Editing.Query.GetIsMaterialDeletableQuery");
            if (qAllType == null || qDelType == null) return false;

            var idsObj = Invoke(hairEditor, "GetTransferableIds");
            if (idsObj == null) return false;

            foreach (var idObj in Enumerate(idsObj))
            {
                var tid = idObj as string;
                if (string.IsNullOrEmpty(tid)) continue;
                var qAll = Activator.CreateInstance(qAllType, tid);
                var mats = Invoke(qAll, "Execute", activeModel);
                if (mats == null) continue;
                foreach (var mat in Enumerate(mats))
                {
                    if (mat == null) continue;
                    var qDel = Activator.CreateInstance(qDelType, mat);
                    if (Invoke(qDel, "Execute", activeModel) is bool deletable && deletable)
                        return true;
                }
            }
        }
        catch { }
        return false;
    }

    // True when a selector clearly refers to one of the two global hair colours (stable path, label
    // or id). Used to produce a targeted hint instead of a bare "no parameter".
    private static bool IsHairGlobalSelector(string sel)
    {
        if (string.IsNullOrEmpty(sel)) return false;
        return sel.Equals("Main", StringComparison.OrdinalIgnoreCase)
            || sel.Equals("Emission", StringComparison.OrdinalIgnoreCase)
            || sel.Equals("Hair|Main", StringComparison.OrdinalIgnoreCase)
            || sel.Equals("Hair|Emission", StringComparison.OrdinalIgnoreCase)
            || sel.EndsWith("/Main", StringComparison.OrdinalIgnoreCase)
            || sel.EndsWith("/Emission", StringComparison.OrdinalIgnoreCase);
    }
}
