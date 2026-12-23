using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace VroidStudioMcp;

/// <summary>Dialog-free VRM 1.0 / 0.x export command handler.</summary>
public static class ExportHandlers
{
    public static IEnumerator ExportVrm(CommandDispatcher.Context ctx)
    {
        const string usage = "usage: export_vrm <path> [options_json | format [name] [author] [version]]";
        var rawPath = CommandUtil.Arg(ctx, 0);
        if (string.IsNullOrWhiteSpace(rawPath)) { ctx.Error = usage; yield break; }

        var arg1 = CommandUtil.Arg(ctx, 1);
        string optionsJson = null;
        if (!string.IsNullOrWhiteSpace(arg1) && arg1.TrimStart().StartsWith("{", StringComparison.Ordinal))
        {
            optionsJson = arg1;
        }
        else if (!string.IsNullOrWhiteSpace(arg1))
        {
            // CLI convenience: export_vrm <path> [vrm1|vrm0] [name] [author] [version]
            var dict = new Dictionary<string, object> { ["format"] = arg1 };
            var name = CommandUtil.Arg(ctx, 2);
            var author = CommandUtil.Arg(ctx, 3);
            var version = CommandUtil.Arg(ctx, 4);
            if (!string.IsNullOrEmpty(name)) dict["title"] = name;
            if (!string.IsNullOrEmpty(author)) dict["author"] = author;
            if (!string.IsNullOrEmpty(version)) dict["version"] = version;
            optionsJson = JsonSerializer.Serialize(dict);
        }

        if (!VrmExportOptions.TryParseFromJson(rawPath, optionsJson, out var opts, out var optErr))
        { ctx.Error = optErr; yield break; }

        var winPath = WinePaths.ToDos(opts.Path);
        var dir = Path.GetDirectoryName(winPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        { ctx.Error = $"export_vrm: directory does not exist: {WinePaths.ToHost(dir)}"; yield break; }
        if (Directory.Exists(winPath) || Directory.Exists(opts.Path))
        { ctx.Error = $"export_vrm: not a file path: {opts.Path}"; yield break; }
        if (!opts.Overwrite && (File.Exists(winPath) || File.Exists(opts.Path)))
        { ctx.Error = $"export_vrm: file exists (pass overwrite=true to replace it): {opts.Path}"; yield break; }

        if (!VrmExport.EnterExportScreen())
        { ctx.Error = VrmExport.LastError ?? "export_vrm: failed to enter export screen"; yield break; }

        bool ok = false;
        object metaSummary = null;
        object settingsSummary = null;
        string exportError = null;
        try
        {
            object pb = null;
            yield return CommandUtil.WaitUntil(() =>
            {
                pb = VrmExport.PhotoBooth();
                return VrmExport.PreviewReady(pb);
            }, 30f);

            if (pb == null || !VrmExport.PreviewReady(pb))
                exportError = $"export_vrm: export preview not ready ({VrmExport.DescribePreview(pb)})";

            if (exportError == null)
            {
                if (VrmExport.ApplySettings(pb, opts, out var settingsErr))
                {
                    yield return CommandUtil.Pause(0.4f);
                    yield return CommandUtil.WaitUntil(() => VrmExport.PreviewReady(pb), 20f);
                }
                if (settingsErr != null)
                    exportError = settingsErr;
            }

            object meta = null;
            if (exportError == null)
            {
                meta = VrmExport.BuildMeta(pb, opts);
                if (meta == null)
                    exportError = VrmExport.LastError ?? "export_vrm: failed to build VRM meta";
            }

            object tcs = null;
            if (exportError == null)
            {
                metaSummary = VrmExport.MetaSummary(meta, opts.IsVrm1);
                settingsSummary = VrmExport.SettingsSummary(pb);
                tcs = VrmExport.Start(pb, opts.IsVrm1, meta, winPath);
                if (tcs == null)
                    exportError = VrmExport.LastError ?? "export_vrm: failed to start export";
            }

            if (exportError == null)
            {
                bool? done = null;
                yield return CommandUtil.WaitUntil(() =>
                {
                    done = VrmExport.Poll(tcs);
                    return done.HasValue;
                }, 120f);

                if (!done.HasValue) exportError = "export_vrm: timed out waiting for exporter";
                else if (!done.Value) exportError = "export_vrm: exporter reported failure";
                else ok = true;
            }
        }
        finally
        {
            VrmExport.LeaveExportScreen();
        }

        // Wait briefly for the edit root to become active again so the caller sees a ready editor.
        yield return CommandUtil.WaitUntil(() => VroidState._vrmExportVm == null && VroidState._editRootVm != null, 10f);
        yield return CommandUtil.Pause(0.2f);

        if (!ok)
        {
            ctx.Error = exportError ?? "export_vrm: failed";
            yield break;
        }

        long bytes = VrmExport.FileSize(winPath);
        if (bytes < 0)
        {
            ctx.Error = $"export_vrm: exporter reported success but file is missing: {opts.Path}";
            yield break;
        }

        ctx.Result = new Dictionary<string, object>
        {
            ["exported"] = true,
            ["path"] = WinePaths.ToHost(winPath),
            ["format"] = opts.Format,
            ["bytes"] = bytes,
            ["metadata"] = metaSummary,
            ["settings"] = settingsSummary,
        };
    }
}
