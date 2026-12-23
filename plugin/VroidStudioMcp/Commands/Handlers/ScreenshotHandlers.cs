using System;
using System.Collections;
using System.Collections.Generic;

namespace VroidStudioMcp;

/// <summary>Preview screenshots, full-window screenshots, and multi-angle capture_views.</summary>
public static class ScreenshotHandlers
{
    public static IEnumerator Screenshot(CommandDispatcher.Context ctx)
    {
        var modeRaw = CommandUtil.Arg(ctx, 0) ?? "file";
        if (!ArgParse.Choice(modeRaw, "mode", out var modeIdx, out var modeErr, "file", "inline", "both"))
        { ctx.Error = $"screenshot: {modeErr}"; yield break; }
        var mode = modeIdx == 0 ? "file" : modeIdx == 1 ? "inline" : "both";

        if (!CaptureViewsParser.TryParseImageOptions(
                CommandUtil.Arg(ctx, 1),
                CommandUtil.Arg(ctx, 2),
                CommandUtil.Arg(ctx, 3),
                out var format, out var quality, out var maxDim, out var optErr))
        { ctx.Error = $"screenshot: {optErr}"; yield break; }

        bool write = mode == "file" || mode == "both";
        var shot = VroidStudioMcp.Screenshot.CapturePreview(write, format, quality, maxDim);
        if (shot == null) { ctx.Error = "screenshot capture failed"; yield break; }
        ctx.Image = shot;
        ctx.Result = write ? (format == "jpeg" ? "screenshot.jpg" : "screenshot.png") : "inline";
    }

    public static IEnumerator UiScreenshot(CommandDispatcher.Context ctx)
    {
        var modeRaw = CommandUtil.Arg(ctx, 0) ?? "inline";
        if (!ArgParse.Choice(modeRaw, "mode", out var modeIdx, out var modeErr, "file", "inline", "both"))
        { ctx.Error = $"uiscreenshot: {modeErr}"; yield break; }
        var mode = modeIdx == 0 ? "file" : modeIdx == 1 ? "inline" : "both";

        var png = VroidStudioMcp.Screenshot.FullWindowPng(mode == "file" || mode == "both");
        if (png == null) { ctx.Error = "ui screenshot failed"; yield break; }
        ctx.Image = new CommandDispatcher.ImagePayload
        {
            Bytes = png,
            MimeType = "image/png",
        };
        if (mode == "file") { ctx.Result = "ui_screenshot.png"; yield break; }
        ctx.Result = new Dictionary<string, object> { ["bytes"] = png.Length, ["data"] = Convert.ToBase64String(png) };
    }

    public static IEnumerator CaptureViews(CommandDispatcher.Context ctx)
    {
        var viewsRaw = CommandUtil.Arg(ctx, 0);
        if (!CaptureViewsParser.TryParseViews(viewsRaw, out var views, out var viewErr))
        { ctx.Error = $"capture_views: {viewErr}"; yield break; }

        if (!CaptureViewsParser.TryParseImageOptions(
                CommandUtil.Arg(ctx, 1),
                CommandUtil.Arg(ctx, 2),
                CommandUtil.Arg(ctx, 3),
                out var format, out var quality, out var maxDim, out var optErr))
        { ctx.Error = $"capture_views: {optErr}"; yield break; }

        bool restoreCamera = true;
        var restoreArg = CommandUtil.Arg(ctx, 4);
        if (restoreArg != null
            && !ArgParse.Flag(restoreArg, "restore_camera", out restoreCamera, out var rErr, ("true", true), ("false", false)))
        { ctx.Error = $"capture_views: {rErr}"; yield break; }

        var snapshot = restoreCamera ? CameraApi.CaptureSnapshot() : null;
        var meta = new List<object>();
        var images = new List<CommandDispatcher.ImagePayload>();
        try
        {
            foreach (var (label, region, yaw) in views)
            {
                CameraApi.ApplyCameraView(region, yaw);
                yield return CameraApi.WaitCameraIdle();
                var shot = VroidStudioMcp.Screenshot.CapturePreview(false, format, quality, maxDim);
                if (shot == null)
                {
                    ctx.Error = $"capture_views: failed to capture view '{label}'";
                    yield break;
                }
                shot.Label = label;
                images.Add(shot);
                meta.Add(new Dictionary<string, object>
                {
                    ["view"] = label,
                    ["width"] = shot.Width,
                    ["height"] = shot.Height,
                    ["bytes"] = shot.Bytes.Length,
                    ["mime_type"] = shot.MimeType,
                });
            }
        }
        finally
        {
            if (restoreCamera && snapshot != null && snapshot.Valid)
                CameraApi.RestoreSnapshot(snapshot);
        }
        if (restoreCamera && snapshot != null && snapshot.Valid)
            yield return CameraApi.WaitCameraIdle();

        ctx.Images = images;
        ctx.Result = meta;
    }
}
