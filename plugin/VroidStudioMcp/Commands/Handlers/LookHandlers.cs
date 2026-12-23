using System.Collections;
using System.Collections.Generic;

namespace VroidStudioMcp;

/// <summary>Look (GeneralEditor) command handlers: look, set_look.</summary>
public static class LookHandlers
{
    public static IEnumerator List(CommandDispatcher.Context ctx)
    {
        Sections.SwitchSectionForCat("GeneralEditor");
        yield return CommandUtil.Pause(0.25f);
        var list = Look.ReadAll(out var err);
        if (err != null) { ctx.Error = err; yield break; }
        ctx.Result = new Dictionary<string, object>
        {
            ["section"] = "Look",
            ["parameters"] = list,
        };
    }

    public static IEnumerator Set(CommandDispatcher.Context ctx)
    {
        var valuesJson = CommandUtil.Arg(ctx, 0);
        if (!LookSpec.TryParseWrites(valuesJson, out var writes, out var parseErr))
        {
            ctx.Error = parseErr;
            yield break;
        }

        Sections.SwitchSectionForCat("GeneralEditor");
        yield return CommandUtil.Pause(0.25f);
        var vm = Look.GeneralEditorVm();
        if (vm == null) { ctx.Error = "set_look: GeneralEditor.ViewModel not captured"; yield break; }

        Signals.Arm();
        var applied = new List<object>(writes.Count);
        foreach (var (spec, fVal, bVal) in writes)
        {
            if (!Look.ApplyWrite(vm, spec, fVal, bVal, out var echo, out var setErr))
            {
                ctx.Error = $"set_look: {setErr}";
                yield break;
            }
            applied.Add(new Dictionary<string, object>
            {
                ["path"] = spec.Path,
                ["kind"] = spec.IsBool ? "bool" : "float",
                ["value"] = echo,
            });
        }
        yield return CommandUtil.Settle(0.8f);

        ctx.Result = new Dictionary<string, object>
        {
            ["section"] = "Look",
            ["count"] = applied.Count,
            ["applied"] = applied,
        };
    }
}
