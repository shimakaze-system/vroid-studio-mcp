using System.Collections;
using System.Collections.Generic;

namespace VroidStudioMcp;

/// <summary>Undo and Redo command handlers (1..50 steps, settled per step).</summary>
public static class HistoryHandlers
{
    public static IEnumerator Undo(CommandDispatcher.Context ctx) => Step(ctx, isUndo: true);
    public static IEnumerator Redo(CommandDispatcher.Context ctx) => Step(ctx, isUndo: false);

    private static IEnumerator Step(CommandDispatcher.Context ctx, bool isUndo)
    {
        var name = isUndo ? "undo" : "redo";
        int steps = 1;
        var stepsArg = CommandUtil.Arg(ctx, 0);
        if (stepsArg != null && !ArgParse.Int(stepsArg, "steps", out steps, out var err, 1, 50))
        {
            ctx.Error = $"{name}: {err}";
            yield break;
        }

        int applied = 0;
        for (int i = 0; i < steps; i++)
        {
            bool can = isUndo ? History.CanUndo() : History.CanRedo();
            if (!can) break;
            Signals.Arm();
            string opErr = null;
            bool ok = isUndo ? History.UndoOnce(out opErr) : History.RedoOnce(out opErr);
            if (!ok)
            {
                ctx.Error = $"{name}: {opErr}";
                yield break;
            }
            yield return CommandUtil.Settle(0.5f);
            applied++;
        }

        ctx.Result = new Dictionary<string, object>
        {
            ["applied"] = applied,
            ["requested"] = steps,
            ["can_undo"] = History.CanUndo(),
            ["can_redo"] = History.CanRedo(),
        };
    }
}
