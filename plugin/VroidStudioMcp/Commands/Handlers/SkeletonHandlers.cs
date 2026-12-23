using System.Collections;

namespace VroidStudioMcp;

/// <summary>bones [core|all|probe]: read live humanoid skeleton measurements and proportions.</summary>
public static class SkeletonHandlers
{
    public static IEnumerator Bones(CommandDispatcher.Context ctx)
    {
        var arg = CommandUtil.Arg(ctx, 0) ?? "core";
        if (!ArgParse.Choice(arg, "scope", out var idx, out var err, "core", "all", "probe"))
        {
            ctx.Error = $"bones: {err}";
            yield break;
        }
        if (idx == 2)
        {
            ctx.Result = Skeleton.Probe();
            yield break;
        }
        var res = Skeleton.Read(idx == 1 ? "all" : "core", out var readErr);
        if (readErr != null) { ctx.Error = readErr; yield break; }
        ctx.Result = res;
    }
}
