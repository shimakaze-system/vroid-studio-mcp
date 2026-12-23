using System;
using System.Collections.Generic;
using System.Globalization;
using static VroidStudioMcp.Interop;
using static VroidStudioMcp.VroidState;

namespace VroidStudioMcp;

/// <summary>
/// Wraps VRoid Studio 2.14.0's Expression Editor inside <c>FaceEditor.ViewModel</c>
/// (<c>ExpressionCategoryViewModel</c>, <c>ExpressionParameterCategories</c>,
/// <c>SelectedExpressionParameterCategory</c>, <c>ResetExpression</c>, <c>UpdateExpression</c>).
/// </summary>
public static class Expressions
{
    public sealed class SlotRef
    {
        public int Index;
        public string Name;
        public string Key;
        public object Category;
    }

    public sealed class ParamRef
    {
        public int Index;
        public string Part;
        public string Label;
        public string Path;
        public string Key;
        public string PhysicalKey;
        public object Target;
        public float Min;
        public float Max;
        public float Value;
    }

    public static object FaceEditorVm() => _editRootVm != null ? Get(_editRootVm, "FaceEditor") : null;

    public static object FaceSelector() => Categories.FindSelectorByShort("FaceEditor.PresetsSelectorViewModel");

    public static bool IsActive()
    {
        var vm = FaceEditorVm();
        if (vm == null) return false;
        return Get(vm, "IsExpression") is bool b && b;
    }

    public static object FindExpressionNode(object selector)
    {
        if (selector == null) return null;
        foreach (var ch in Enumerate(Get(Get(selector, "Categories"), "Children")))
        {
            var tn = TypeName(ch) ?? "";
            var name = Get(ch, "Name") as string;
            if (tn.EndsWith("ExpressionCategoryViewModel", StringComparison.Ordinal) ||
                string.Equals(name, "Expression Editor", StringComparison.Ordinal))
                return ch;
        }
        return null;
    }

    public static bool EnterMode(out string error)
    {
        error = null;
        var selector = FaceSelector();
        var exprNode = FindExpressionNode(selector);
        if (selector == null || exprNode == null)
        {
            error = "expressions: Expression Editor node not found in FaceEditor";
            return false;
        }
        Signals.Arm();
        if (!TryInvoke(selector, "set_SelectedCategory", out _, out var err, exprNode))
        {
            error = $"expressions: failed to enter Expression Editor: {err}";
            return false;
        }
        return true;
    }

    public static void ExitMode()
    {
        var vm = FaceEditorVm();
        if (vm != null)
        {
            try { Invoke(vm, "ResetExpression"); } catch { }
            try { Invoke(vm, "UpdateExpression"); } catch { }
        }
        var selector = FaceSelector();
        if (selector != null)
        {
            var fallback = Categories.FindTab(selector, "Face Sets");
            if (fallback != null)
            {
                Signals.Arm();
                try { Invoke(selector, "set_SelectedCategory", fallback); } catch { }
            }
        }
    }

    public static List<SlotRef> Slots(out string selectedName)
    {
        selectedName = null;
        var list = new List<SlotRef>();
        var vm = FaceEditorVm();
        if (vm == null) return list;

        var selectedObj = Get(vm, "SelectedExpressionParameterCategory");
        if (selectedObj != null)
            selectedName = Get(selectedObj, "TranslatedDisplayName") as string ?? Get(selectedObj, "SynthesizedCompatKey") as string;

        int i = 0;
        foreach (var cat in Enumerate(Get(vm, "ExpressionParameterCategories")))
        {
            var name = Get(cat, "TranslatedDisplayName") as string;
            var key = Get(cat, "SynthesizedCompatKey") as string;
            if (string.IsNullOrEmpty(name)) name = key ?? $"Expression_{i}";
            list.Add(new SlotRef
            {
                Index = i++,
                Name = name,
                Key = key,
                Category = cat,
            });
        }
        return list;
    }

    public static SlotRef ResolveSlot(string selector, out string error)
    {
        error = null;
        var slots = Slots(out _);
        if (slots.Count == 0)
        {
            error = "expressions: no expression slots available";
            return null;
        }
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
        {
            if (idx < 0 || idx >= slots.Count)
            {
                error = $"expressions: index {idx} out of range (0..{slots.Count - 1})";
                return null;
            }
            return slots[idx];
        }

        foreach (var s in slots)
        {
            if (string.Equals(s.Name, selector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s.Key, selector, StringComparison.OrdinalIgnoreCase))
                return s;
        }
        var names = string.Join(", ", slots.ConvertAll(s => s.Name));
        error = $"expressions: unknown expression '{selector}' (available: {names})";
        return null;
    }

    public static bool SelectSlot(SlotRef slot, out string error)
    {
        error = null;
        var vm = FaceEditorVm();
        if (vm == null) { error = "expressions: FaceEditor.ViewModel not captured"; return false; }
        Signals.Arm();
        if (!TryInvoke(vm, "set_SelectedExpressionParameterCategory", out _, out var err, slot.Category))
        {
            error = $"expressions: failed to select '{slot.Name}': {err}";
            return false;
        }
        try { Invoke(vm, "UpdateExpression"); } catch { }
        return true;
    }

    public static List<ParamRef> BuildParams(SlotRef slot)
    {
        var list = new List<ParamRef>();
        if (slot?.Category == null) return list;

        var raw = new List<(string part, string label, object target, string key, string physKey, float min, float max, float val)>();
        var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var partObj in Enumerate(Get(slot.Category, "ParameterParts")))
        {
            var partName = Get(partObj, "TranslatedDisplayName") as string ?? "";
            foreach (var p in Enumerate(Get(partObj, "Parameters")))
            {
                var label = Get(p, "TranslatedDisplayName") as string ?? TryGetLabel(p) ?? "";
                var model = Get(p, "_model");
                var key = Get(model, "SynthesizedCompatKey") as string;
                var physKey = Get(model, "PhysicalKey") as string;
                float min = ToFloat(Get(p, "MinValue"), 0f);
                float max = ToFloat(Get(p, "MaxValue"), 1f);
                float val = ToFloat(Get(p, "Value"), 0f);
                var baseKey = string.IsNullOrEmpty(partName) ? label : $"{partName}/{label}";
                totals[baseKey] = totals.TryGetValue(baseKey, out var c) ? c + 1 : 1;
                raw.Add((partName, label, p, key, physKey, min, max, val));
            }
        }

        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < raw.Count; i++)
        {
            var r = raw[i];
            var baseKey = string.IsNullOrEmpty(r.part) ? r.label : $"{r.part}/{r.label}";
            int n = seen.TryGetValue(baseKey, out var c0) ? c0 + 1 : 1;
            seen[baseKey] = n;
            var suffix = totals[baseKey] > 1 ? $" #{n}" : "";
            var path = $"Expression/{slot.Name}/{baseKey}{suffix}";
            list.Add(new ParamRef
            {
                Index = i,
                Part = r.part,
                Label = r.label,
                Path = path,
                Key = r.key,
                PhysicalKey = r.physKey,
                Target = r.target,
                Min = r.min,
                Max = r.max,
                Value = r.val,
            });
        }
        return list;
    }

    public static List<object> SerializeParams(List<ParamRef> list)
    {
        var outList = new List<object>(list.Count);
        foreach (var p in list)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = p.Index,
                ["part"] = p.Part,
                ["label"] = p.Label,
                ["path"] = p.Path,
                ["value"] = Math.Round(p.Value, 3, MidpointRounding.AwayFromZero),
                ["min"] = Math.Round(p.Min, 3, MidpointRounding.AwayFromZero),
                ["max"] = Math.Round(p.Max, 3, MidpointRounding.AwayFromZero),
            };
            if (!string.IsNullOrEmpty(p.Key)) d["key"] = p.Key;
            if (!string.IsNullOrEmpty(p.PhysicalKey)) d["physical_key"] = p.PhysicalKey;
            outList.Add(d);
        }
        return outList;
    }

    public static bool ResolveParam(List<ParamRef> list, string selector, out ParamRef param, out string error)
    {
        param = null;
        error = null;
        if (string.IsNullOrEmpty(selector))
        {
            error = "empty parameter selector";
            return false;
        }
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
        {
            if (idx < 0 || idx >= list.Count)
            {
                error = $"index {idx} out of range (0..{list.Count - 1})";
                return false;
            }
            param = list[idx];
            return true;
        }

        var matches = new List<ParamRef>();
        foreach (var p in list)
        {
            var partLabel = string.IsNullOrEmpty(p.Part) ? p.Label : $"{p.Part}/{p.Label}";
            if (string.Equals(p.Path, selector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(partLabel, selector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.Label, selector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.Key, selector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(p.PhysicalKey, selector, StringComparison.OrdinalIgnoreCase))
                matches.Add(p);
        }
        if (matches.Count == 0) { error = $"no expression parameter '{selector}'"; return false; }
        if (matches.Count > 1) { error = $"ambiguous expression parameter '{selector}' ({matches.Count} matches)"; return false; }
        param = matches[0];
        return true;
    }

    public static bool SetParamValue(ParamRef param, float value, out float applied, out bool clamped, out string error)
    {
        applied = value;
        clamped = false;
        error = null;
        if (!float.IsFinite(value)) { error = "value must be a finite float"; return false; }
        if (param.Max > param.Min)
        {
            float lo = Math.Min(param.Min, param.Value);
            float hi = Math.Max(param.Max, param.Value);
            if (applied < lo) { applied = lo; clamped = true; }
            else if (applied > hi) { applied = hi; clamped = true; }
        }
        if (!TryInvoke(param.Target, "set_Value", out _, out error, applied))
            return false;
        return true;
    }

    public static void UpdatePreview()
    {
        var vm = FaceEditorVm();
        if (vm != null)
        {
            try { Invoke(vm, "UpdateExpression"); } catch { }
        }
    }

    private static float ToFloat(object o, float fallback)
    {
        if (o == null) return fallback;
        try
        {
            var f = Convert.ToSingle(o, CultureInfo.InvariantCulture);
            return float.IsFinite(f) ? f : fallback;
        }
        catch { return fallback; }
    }
}
