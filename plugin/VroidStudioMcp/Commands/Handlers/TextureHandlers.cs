using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VroidStudioMcp;

/// <summary>Texture layer editing command handlers (direct VRoidCore, dialog-free).</summary>
public static class TextureHandlers
{
    public static IEnumerator List(CommandDispatcher.Context ctx)
    {
        var filterRaw = CommandUtil.Arg(ctx, 0);
        if (!TextureOptions.TryNormalizeSection(filterRaw, out var filter, out var err))
        { ctx.Error = err; yield break; }

        var list = Textures.Discover(filter, out var discErr);
        if (list == null) { ctx.Error = discErr; yield break; }

        ctx.Result = new Dictionary<string, object>
        {
            ["count"] = list.Count,
            ["textures"] = list.Select(t => (object)new Dictionary<string, object>
            {
                ["index"] = t.Index,
                ["texture_id"] = t.TextureId,
                ["section"] = t.Section,
                ["image_id"] = t.ImageId,
                ["type"] = t.Type,
                ["group_type"] = t.GroupType,
                ["resource_name"] = t.ResourceName,
                ["width"] = t.Width,
                ["height"] = t.Height,
                ["layers"] = t.LayerCount,
            }).ToList(),
        };
    }

    public static IEnumerator Layers(CommandDispatcher.Context ctx)
    {
        var texSel = CommandUtil.Arg(ctx, 0);
        if (string.IsNullOrEmpty(texSel)) { ctx.Error = "usage: texture_layers <texture>"; yield break; }

        if (!Textures.ResolveTexture(texSel, out var tex, out var err)) { ctx.Error = err; yield break; }
        var layers = Textures.ListLayers(tex, out var lErr);
        if (layers == null) { ctx.Error = lErr; yield break; }

        ctx.Result = new Dictionary<string, object>
        {
            ["texture_id"] = tex.TextureId,
            ["section"] = tex.Section,
            ["width"] = tex.Width,
            ["height"] = tex.Height,
            ["layers"] = Textures.SerializeLayers(layers),
        };
    }

    public static IEnumerator ExportLayer(CommandDispatcher.Context ctx)
    {
        const string usage = "usage: export_texture_layer <texture> <layer> [mode] [path] [max_dim] [overwrite]";
        var texSel = CommandUtil.Arg(ctx, 0);
        var layerSel = CommandUtil.Arg(ctx, 1);
        if (string.IsNullOrEmpty(texSel) || string.IsNullOrEmpty(layerSel)) { ctx.Error = usage; yield break; }

        var modeRaw = CommandUtil.Arg(ctx, 2) ?? "inline";
        if (!ArgParse.Choice(modeRaw, "mode", out var modeIdx, out var modeErr, "inline", "file", "both"))
        { ctx.Error = $"export_texture_layer: {modeErr}"; yield break; }
        var mode = modeIdx == 0 ? "inline" : modeIdx == 1 ? "file" : "both";

        var pathArg = CommandUtil.Arg(ctx, 3);
        int maxDim = 0;
        var maxDimArg = CommandUtil.Arg(ctx, 4);
        if (!string.IsNullOrEmpty(maxDimArg) && !ArgParse.Int(maxDimArg, "max_dim", out maxDim, out var mdErr, 0, CaptureViewsParser.MaxMaxDim))
        { ctx.Error = $"export_texture_layer: {mdErr}"; yield break; }
        if (maxDim > 0 && maxDim < CaptureViewsParser.MinMaxDim)
        { ctx.Error = $"export_texture_layer: 'max_dim' must be 0 or in [{CaptureViewsParser.MinMaxDim},{CaptureViewsParser.MaxMaxDim}]"; yield break; }

        bool overwrite = false;
        var owArg = CommandUtil.Arg(ctx, 5);
        if (!string.IsNullOrEmpty(owArg) && !ArgParse.Flag(owArg, "overwrite", out overwrite, out var owErr, ("true", true), ("false", false)))
        { ctx.Error = $"export_texture_layer: {owErr}"; yield break; }

        string saveWinPath = null;
        if (mode == "file" || mode == "both")
        {
            if (string.IsNullOrWhiteSpace(pathArg))
            {
                saveWinPath = Path.Combine(BepInEx.Paths.GameRootPath, "texture_layer.png");
            }
            else
            {
                var p = pathArg.Trim();
                if (!Path.HasExtension(p)) p += ".png";
                saveWinPath = WinePaths.ToDos(p);
                var dir = Path.GetDirectoryName(saveWinPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                { ctx.Error = $"export_texture_layer: directory does not exist: {WinePaths.ToHost(dir)}"; yield break; }
            }
        }

        if (!Textures.ResolveTexture(texSel, out var tex, out var tErr)) { ctx.Error = tErr; yield break; }
        var layers = Textures.ListLayers(tex, out var lErr);
        if (layers == null) { ctx.Error = lErr; yield break; }
        if (!Textures.ResolveLayer(layers, layerSel, out var layer, out var rlErr)) { ctx.Error = rlErr; yield break; }

        if (!Textures.ExportLayerPng(layer, maxDim, saveWinPath, overwrite, out var payload, out var exErr))
        { ctx.Error = exErr; yield break; }

        ctx.Image = payload;
        ctx.Result = new Dictionary<string, object>
        {
            ["texture_id"] = tex.TextureId,
            ["layer"] = layer.Name,
            ["node_id"] = layer.NodeId,
            ["width"] = payload.Width,
            ["height"] = payload.Height,
            ["bytes"] = payload.Bytes.Length,
            ["path"] = saveWinPath == null ? null : WinePaths.ToHost(saveWinPath),
        };
    }

    public static IEnumerator EditLayer(CommandDispatcher.Context ctx)
    {
        const string usage = "usage: edit_texture_layer <texture> <action> [options_json]";
        var texSel = CommandUtil.Arg(ctx, 0);
        var actionRaw = CommandUtil.Arg(ctx, 1);
        var optsJson = CommandUtil.Arg(ctx, 2);
        if (string.IsNullOrEmpty(texSel) || string.IsNullOrEmpty(actionRaw)) { ctx.Error = usage; yield break; }

        if (!TextureOptions.TryParseEditAction(actionRaw, optsJson, out var opts, out var optErr))
        { ctx.Error = optErr; yield break; }

        if (!Textures.ResolveTexture(texSel, out var tex, out var tErr)) { ctx.Error = tErr; yield break; }

        Signals.Arm();
        if (!Textures.ExecuteEdit(tex, opts, out var editErr)) { ctx.Error = editErr; yield break; }
        yield return CommandUtil.Settle(0.8f);

        var updated = Textures.ListLayers(tex, out _);
        ctx.Result = new Dictionary<string, object>
        {
            ["texture_id"] = tex.TextureId,
            ["action"] = opts.Action,
            ["ok"] = true,
            ["layers"] = updated != null ? Textures.SerializeLayers(updated) : new List<object>(),
        };
    }
}
