using System;
using System.Collections.Generic;
using static VroidStudioMcp.Interop;
using static VroidStudioMcp.VroidState;

namespace VroidStudioMcp;

/// <summary>Wraps VRoid.Studio.GeneralEditor.ViewModel (Look: RimLight, Shading, Outline, EyeMovement, Bounce).</summary>
public static class Look
{
    public static object GeneralEditorVm() => _editRootVm != null ? Get(_editRootVm, "GeneralEditor") : null;

    private static object ResolveTarget(object generalEditor, LookSpec.ParamSpec spec)
    {
        var sub = Get(generalEditor, spec.SubEditorProp);
        if (sub == null) return null;
        return spec.ParameterSetProp == null ? sub : Get(sub, spec.ParameterSetProp);
    }

    public static List<object> ReadAll(out string error)
    {
        error = null;
        var vm = GeneralEditorVm();
        if (vm == null)
        {
            error = "look: GeneralEditor.ViewModel not captured";
            return null;
        }

        var result = new List<object>(LookSpec.All.Length);
        foreach (var spec in LookSpec.All)
        {
            var target = ResolveTarget(vm, spec);
            object raw = target != null ? Get(target, spec.PropName) : null;
            object val = spec.IsBool ? raw : ParamCodecCore.SafeNum(raw);
            var item = new Dictionary<string, object>
            {
                ["path"] = spec.Path,
                ["group"] = spec.Group,
                ["name"] = spec.Name,
                ["kind"] = spec.IsBool ? "bool" : "float",
                ["value"] = val,
            };
            if (spec.Target != null) item["target"] = spec.Target;
            result.Add(item);
        }
        return result;
    }

    public static bool ApplyWrite(object generalEditor, LookSpec.ParamSpec spec, float floatVal, bool boolVal, out object echo, out string error)
    {
        echo = null;
        error = null;
        var target = ResolveTarget(generalEditor, spec);
        if (target == null)
        {
            error = $"look target '{spec.SubEditorProp}.{spec.ParameterSetProp ?? ""}' not available";
            return false;
        }
        object val = spec.IsBool ? boolVal : floatVal;
        if (!Set(target, spec.PropName, val))
        {
            error = $"failed to set '{spec.Path}'";
            return false;
        }
        var readBack = Get(target, spec.PropName);
        echo = spec.IsBool ? readBack : (ParamCodecCore.SafeNum(readBack) ?? Math.Round((double)floatVal, 3, MidpointRounding.AwayFromZero));
        return true;
    }
}
