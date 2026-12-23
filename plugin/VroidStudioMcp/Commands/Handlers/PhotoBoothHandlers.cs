using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;

namespace VroidStudioMcp;

/// <summary>Photo Booth command handlers: enter_photo_booth, photo_booth_state, set_photo_booth, photo_booth_capture, exit_photo_booth.</summary>
public static class PhotoBoothHandlers
{
    public static IEnumerator Enter(CommandDispatcher.Context ctx)
    {
        if (!PhotoBooth.IsActive())
        {
            if (!PhotoBooth.Enter(out var err)) { ctx.Error = err; yield break; }
            yield return CommandUtil.WaitUntil(() =>
            {
                var pb0 = PhotoBooth.ViewModel();
                return PhotoBooth.IsActive() && VrmExport.PreviewReady(pb0);
            }, 30f);
            yield return CommandUtil.Pause(0.4f);
        }

        var pb = PhotoBooth.ViewModel();
        if (!PhotoBooth.IsActive() || pb == null)
        {
            ctx.Error = "enter_photo_booth: Photo Booth screen did not activate";
            yield break;
        }
        ctx.Result = PhotoBooth.ReadState(pb, includeCatalogs: true);
    }

    public static IEnumerator State(CommandDispatcher.Context ctx)
    {
        if (!PhotoBooth.IsActive())
        {
            ctx.Result = new Dictionary<string, object> { ["active"] = false };
            yield break;
        }
        var pb = PhotoBooth.ViewModel();
        if (pb == null)
        {
            ctx.Result = new Dictionary<string, object> { ["active"] = false };
            yield break;
        }
        ctx.Result = PhotoBooth.ReadState(pb, includeCatalogs: false);
    }

    public static IEnumerator Set(CommandDispatcher.Context ctx)
    {
        var optsJson = CommandUtil.Arg(ctx, 0);
        if (!PhotoBoothOptions.TryParseFromJson(optsJson, out var opts, out var optErr))
        { ctx.Error = optErr; yield break; }

        if (!PhotoBooth.IsActive())
        { ctx.Error = "set_photo_booth: Photo Booth is not active; call enter_photo_booth first"; yield break; }
        var pb = PhotoBooth.ViewModel();
        if (pb == null) { ctx.Error = "set_photo_booth: PhotoBoothViewModel not available"; yield break; }

        if (!PhotoBooth.Apply(pb, opts, out var applyErr))
        { ctx.Error = applyErr; yield break; }
        yield return CommandUtil.Pause(0.4f);
        ctx.Result = PhotoBooth.ReadState(pb, includeCatalogs: false);
    }

    public static IEnumerator Capture(CommandDispatcher.Context ctx)
    {
        if (!PhotoBooth.IsActive())
        { ctx.Error = "photo_booth_capture: Photo Booth is not active; call enter_photo_booth first"; yield break; }
        var pb = PhotoBooth.ViewModel();
        if (pb == null) { ctx.Error = "photo_booth_capture: PhotoBoothViewModel not available"; yield break; }

        var modeRaw = CommandUtil.Arg(ctx, 0) ?? "inline";
        if (!ArgParse.Choice(modeRaw, "mode", out var modeIdx, out var modeErr, "inline", "file", "both"))
        { ctx.Error = $"photo_booth_capture: {modeErr}"; yield break; }
        var mode = modeIdx == 0 ? "inline" : modeIdx == 1 ? "file" : "both";

        if (!CaptureViewsParser.TryParseImageOptions(
                CommandUtil.Arg(ctx, 1),
                CommandUtil.Arg(ctx, 2),
                CommandUtil.Arg(ctx, 3),
                out var format, out var quality, out var maxDim, out var optErr))
        { ctx.Error = $"photo_booth_capture: {optErr}"; yield break; }

        string saveWinPath = null;
        var pathArg = CommandUtil.Arg(ctx, 4);
        if (!string.IsNullOrWhiteSpace(pathArg))
        {
            saveWinPath = WinePaths.ToDos(pathArg.Trim());
            var dir = Path.GetDirectoryName(saveWinPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            { ctx.Error = $"photo_booth_capture: directory does not exist: {WinePaths.ToHost(dir)}"; yield break; }
        }
        else if (mode == "file" || mode == "both")
        {
            saveWinPath = Path.Combine(BepInEx.Paths.GameRootPath, format == "jpeg" ? "photo_booth.jpg" : "photo_booth.png");
        }

        var img = PhotoBooth.Capture(pb, format, quality, maxDim, mode == "inline" ? null : saveWinPath, out var capErr);
        if (img == null) { ctx.Error = capErr ?? "photo_booth_capture: failed"; yield break; }
        ctx.Image = img;
        ctx.Result = new Dictionary<string, object>
        {
            ["width"] = img.Width,
            ["height"] = img.Height,
            ["bytes"] = img.Bytes.Length,
            ["mime_type"] = img.MimeType,
            ["path"] = mode == "inline" || saveWinPath == null ? null : WinePaths.ToHost(saveWinPath),
        };
    }

    public static IEnumerator Exit(CommandDispatcher.Context ctx)
    {
        bool wasActive = PhotoBooth.IsActive();
        if (wasActive)
        {
            PhotoBooth.Exit();
            yield return CommandUtil.WaitUntil(() => VroidState._photoBoothScreenVm == null && VroidState._editRootVm != null, 10f);
            yield return CommandUtil.Pause(0.2f);
        }
        ctx.Result = new Dictionary<string, object>
        {
            ["exited"] = wasActive,
            ["in_edit"] = VroidState._inEdit,
        };
    }
}
