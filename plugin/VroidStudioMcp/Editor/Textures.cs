using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using static VroidStudioMcp.Interop;
using static VroidStudioMcp.VroidState;

namespace VroidStudioMcp;

/// <summary>
/// Direct, dialog-free VRoidCore texture layer API (discovery, export to PNG, import/replace,
/// empty/duplicate/delete/reorder/merge/property edits).
/// </summary>
public static class Textures
{
    public sealed class TextureEntry
    {
        public int Index;
        public string TextureId;
        public string TransferableId;
        public string ImageId;
        public string Section;
        public string Type;
        public string GroupType;
        public string ResourceName;
        public object Path;
        public int Width;
        public int Height;
        public int LayerCount;
    }

    public sealed class LayerEntry
    {
        public int Index;
        public string NodeId;
        public string Name;
        public float Opacity;
        public bool Visible;
        public bool AlphaLocked;
        public string BlendMode;
        public object Path;
    }

    private static object Context()
    {
        var engine = _engineModel ?? (_editRootVm != null ? Get(_editRootVm, "_engineModel") : null);
        return Get(engine, "Context");
    }

    private static object ActiveModel() => Get(Context(), "ActiveModel");

    private static void AddEditableImageEntry(
        List<TextureEntry> list, HashSet<string> seen, object model,
        Type qLayersType, string tid, string tType, string grpType, string resName,
        string section, string sectionFilter, object imgPath)
    {
        if (imgPath == null) return;
        var imgId = Get(imgPath, "ImageId") as string ?? SafeStr(imgPath);
        var textureId = $"{tid}::{imgId}";
        if (!seen.Add(textureId)) return;
        if (sectionFilter != null && !string.Equals(section, sectionFilter, StringComparison.Ordinal))
            return;

        int w = 0, h = 0;
        try
        {
            var editable = Invoke(model, "GetEditableImage", imgPath);
            var prop = Get(editable, "TiledBitmapProperty");
            var sizeObj = Get(prop, "bitmapSize");
            ReadBitmapSize(sizeObj, out w, out h);
        }
        catch { }
        int layerCount = 0;
        if (TryNewObj(qLayersType, out var qLayers, out _, imgPath))
            layerCount = Enumerate(Invoke(qLayers, "Execute", model)).Count();

        list.Add(new TextureEntry
        {
            Index = list.Count,
            TextureId = textureId,
            TransferableId = tid,
            ImageId = imgId,
            Section = section,
            Type = tType,
            GroupType = grpType,
            ResourceName = resName,
            Path = imgPath,
            Width = w,
            Height = h,
            LayerCount = layerCount,
        });
    }

    private static HashSet<string> CollectHairMaterialImageIds(object baseCol)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            var global = Get(baseCol, "Global");
            var hairMats = Get(global, "HairMaterials");
            foreach (var kv in Enumerate(hairMats))
            {
                var mat = Get(kv, "Value");
                if (mat == null) continue;
                foreach (var propName in new[] { "MainTexture", "EmissionMapTexture" })
                {
                    var texOverride = Get(mat, propName);
                    var imgId = Get(texOverride, "SpecificOverrideId") as string;
                    if (!string.IsNullOrEmpty(imgId)) ids.Add(imgId);
                }
            }
        }
        catch { }
        return ids;
    }

    public static List<TextureEntry> Discover(string sectionFilter, out string error)
    {
        error = null;
        var model = ActiveModel();
        if (model == null) { error = "textures: VRoidCore ActiveModel not available"; return null; }

        var qPathsType = FindType("VRoidCore.Editing.Query.GetEditableImagePathsForTransferableQuery");
        var qLayersType = FindType("VRoidCore.Editing.Query.GetEditableImageRasterLayersQuery");
        if (qPathsType == null || qLayersType == null)
        { error = "textures: VRoidCore editable image query types not found"; return null; }

        var list = new List<TextureEntry>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var visitedTids = new HashSet<string>(StringComparer.Ordinal);

        // Pass 1: active leaf transferables
        var leafDict = Invoke(model, "GetActiveLeafTransferables");
        foreach (var kv in Enumerate(leafDict))
        {
            var info = Get(kv, "Value");
            if (info == null) continue;
            var tid = Get(info, "Id") as string ?? Get(kv, "Key") as string;
            if (string.IsNullOrEmpty(tid)) continue;
            visitedTids.Add(tid);
            var tType = Get(info, "Type") as string;
            var grpType = Get(info, "GroupType") as string;
            var resName = Get(info, "ResourceName") as string;
            var section = TextureOptions.MapSection(grpType, tType, resName);
            if (sectionFilter != null && !string.Equals(section, sectionFilter, StringComparison.Ordinal))
                continue;

            if (!TryNewObj(qPathsType, out var qPaths, out _, tid)) continue;
            var imgPaths = Invoke(qPaths, "Execute", model);
            foreach (var imgPath in Enumerate(imgPaths))
                AddEditableImageEntry(list, seen, model, qLayersType, tid, tType, grpType, resName, section, sectionFilter, imgPath);
        }

        // Pass 2: non-leaf or remaining transferables in model.Transferables
        var allTransferables = Get(model, "Transferables");
        foreach (var kv in Enumerate(allTransferables))
        {
            var tid = Get(kv, "Key") as string;
            var transferable = Get(kv, "Value");
            if (string.IsNullOrEmpty(tid) || transferable == null || visitedTids.Contains(tid)) continue;
            visitedTids.Add(tid);

            var tType = Get(transferable, "TypeId") as string;
            var header = Get(transferable, "Header");
            var resName = Get(header, "ResourceName") as string;
            var section = TextureOptions.MapSection(null, tType, resName);
            if (sectionFilter != null && !string.Equals(section, sectionFilter, StringComparison.Ordinal))
                continue;

            if (!TryNewObj(qPathsType, out var qPaths, out _, tid)) continue;
            var imgPaths = Invoke(qPaths, "Execute", model);
            foreach (var imgPath in Enumerate(imgPaths))
                AddEditableImageEntry(list, seen, model, qLayersType, tid, tType, null, resName, section, sectionFilter, imgPath);
        }

        // Pass 3: BaseCollection.Common.Images (hair materials, base editable images)
        var baseCol = Get(model, "BaseCollection");
        var common = Get(baseCol, "Common");
        var images = Get(common, "Images");
        var imgPathType = FindType("VRoidCore.Common.SpecificTypes.EditableImagePath");
        if (images != null && imgPathType != null)
        {
            var hairImageIds = CollectHairMaterialImageIds(baseCol);
            foreach (var kv in Enumerate(images))
            {
                var imgId = Get(kv, "Key") as string;
                var img = Get(kv, "Value");
                if (string.IsNullOrEmpty(imgId) || img == null) continue;
                // Check Image.Type before calling EditableImage getter (throws when Type != EditableImage).
                if (!string.Equals(SafeStr(Get(img, "Type")), "EditableImage", StringComparison.Ordinal))
                    continue;
                if (!TryNewObj(imgPathType, out var imgPath, out _, "Base", imgId))
                    continue;
                var info = Get(img, "TransferElementInfo");
                var infoHint = SafeStr(Get(info, "Name")) ?? "";
                var section = hairImageIds.Contains(imgId)
                    ? "Hairstyle"
                    : TextureOptions.MapSection(null, null, infoHint);
                AddEditableImageEntry(list, seen, model, qLayersType, "Base", "BaseCollection", null, infoHint, section, sectionFilter, imgPath);
            }
        }

        return list;
    }

    public static bool ResolveTexture(string selector, out TextureEntry entry, out string error)
    {
        entry = null; error = null;
        var all = Discover(null, out error);
        if (all == null) return false;
        if (all.Count == 0) { error = "textures: no editable textures found on active model"; return false; }

        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
        {
            if (idx < 0 || idx >= all.Count) { error = $"textures: index {idx} out of range (0..{all.Count - 1})"; return false; }
            entry = all[idx]; return true;
        }
        var exact = all.FirstOrDefault(t => string.Equals(t.TextureId, selector, StringComparison.OrdinalIgnoreCase));
        if (exact != null) { entry = exact; return true; }

        var matches = all.Where(t =>
            (!string.IsNullOrEmpty(t.ImageId) && t.ImageId.Contains(selector, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrEmpty(t.ResourceName) && t.ResourceName.Contains(selector, StringComparison.OrdinalIgnoreCase))).ToList();
        if (matches.Count == 0) { error = $"textures: unknown texture '{selector}' (call textures() for valid ids)"; return false; }
        if (matches.Count > 1) { error = $"textures: ambiguous texture '{selector}' ({matches.Count} matches; use texture_id or index)"; return false; }
        entry = matches[0];
        return true;
    }

    public static List<LayerEntry> ListLayers(TextureEntry tex, out string error)
    {
        error = null;
        var model = ActiveModel();
        if (model == null) { error = "texture_layers: VRoidCore ActiveModel not available"; return null; }

        var qLayersType = FindType("VRoidCore.Editing.Query.GetEditableImageRasterLayersQuery");
        var qTreeType = FindType("VRoidCore.Editing.Query.GetEditableImageLayerTreeParameterSetQuery");
        var qRasterType = FindType("VRoidCore.Editing.Query.GetEditableImageRasterLayerParameterSetQuery");
        if (qLayersType == null || qTreeType == null || qRasterType == null)
        { error = "texture_layers: VRoidCore layer query types not found"; return null; }

        if (!TryNewObj(qLayersType, out var qLayers, out error, tex.Path)) return null;
        var layerPaths = Enumerate(Invoke(qLayers, "Execute", model)).ToList();

        var list = new List<LayerEntry>(layerPaths.Count);
        for (int i = 0; i < layerPaths.Count; i++)
        {
            var lp = layerPaths[i];
            var nodeId = Get(lp, "NodeId") as string ?? i.ToString(CultureInfo.InvariantCulture);
            string name = nodeId;
            float opacity = 1f;
            bool visible = true;
            bool alphaLocked = false;
            string blend = "Normal";

            if (TryNewObj(qTreeType, out var qTree, out _, lp))
            {
                var treeParams = Invoke(qTree, "Execute", model);
                if (treeParams != null)
                {
                    name = Get(treeParams, "Name") as string ?? nodeId;
                    if (ParamCodecCore.TryDbl(Get(treeParams, "Opacity"), out var od)) opacity = (float)od;
                    if (Get(treeParams, "Visibility") is bool vb) visible = vb;
                    blend = TextureOptions.ShortBlendMode(SafeStr(Get(treeParams, "CompositionMode"))) ?? "Normal";
                }
            }
            if (TryNewObj(qRasterType, out var qRaster, out _, lp))
            {
                var rParams = Invoke(qRaster, "Execute", model);
                if (rParams != null && Get(rParams, "AlphaLocked") is bool ab) alphaLocked = ab;
            }

            list.Add(new LayerEntry
            {
                Index = i,
                NodeId = nodeId,
                Name = name,
                Opacity = opacity,
                Visible = visible,
                AlphaLocked = alphaLocked,
                BlendMode = blend,
                Path = lp,
            });
        }
        return list;
    }

    public static bool ResolveLayer(List<LayerEntry> layers, string selector, out LayerEntry entry, out string error)
    {
        entry = null; error = null;
        if (layers == null || layers.Count == 0) { error = "texture has no raster layers"; return false; }
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
        {
            if (idx < 0 || idx >= layers.Count) { error = $"layer index {idx} out of range (0..{layers.Count - 1})"; return false; }
            entry = layers[idx]; return true;
        }
        var byId = layers.FirstOrDefault(l => string.Equals(l.NodeId, selector, StringComparison.Ordinal));
        if (byId != null) { entry = byId; return true; }

        var matches = layers.Where(l => string.Equals(l.Name, selector, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) { error = $"unknown layer '{selector}' (call texture_layers() for valid ids)"; return false; }
        if (matches.Count > 1) { error = $"ambiguous layer name '{selector}' ({matches.Count} matches; use index or node_id)"; return false; }
        entry = matches[0];
        return true;
    }

    public static List<object> SerializeLayers(List<LayerEntry> layers) =>
        layers.Select(l => (object)new Dictionary<string, object>
        {
            ["index"] = l.Index,
            ["node_id"] = l.NodeId,
            ["name"] = l.Name,
            ["opacity"] = Math.Round(l.Opacity, 3, MidpointRounding.AwayFromZero),
            ["visible"] = l.Visible,
            ["alpha_locked"] = l.AlphaLocked,
            ["blend_mode"] = l.BlendMode,
        }).ToList();

    public static bool ExportLayerPng(
        LayerEntry layer, int maxDim, string saveWinPath, bool overwrite,
        out CommandDispatcher.ImagePayload payload, out string error)
    {
        payload = null; error = null;
        if (!string.IsNullOrEmpty(saveWinPath) && !overwrite && File.Exists(saveWinPath))
        { error = $"export_texture_layer: file exists (pass overwrite=true to replace it): {WinePaths.ToHost(saveWinPath)}"; return false; }

        var model = ActiveModel();
        var qType = FindType("VRoidCore.Editing.Query.GetRasterLayerContentQuery");
        if (model == null || qType == null) { error = "export_texture_layer: GetRasterLayerContentQuery not available"; return false; }
        if (!TryNewObj(qType, out var q, out error, layer.Path)) return false;

        var res = Invoke(q, "Execute", model);
        if (res == null) { error = "export_texture_layer: query returned null"; return false; }
        ReadBitmapSize(Get(res, "size"), out int w, out int h);
        var raw = Get(res, "rgbaBytes") as Il2CppStructArray<byte>;
        if (w <= 0 || h <= 0 || raw == null) { error = "export_texture_layer: invalid layer bitmap"; return false; }

        Texture2D tex = null;
        Texture2D scaledTex = null;
        RenderTexture rt = null;
        var prevActive = RenderTexture.active;
        try
        {
            tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.LoadRawTextureData(raw);
            tex.Apply();

            if (!string.IsNullOrEmpty(saveWinPath))
            {
                var fullPng = ImageConversion.EncodeToPNG(tex);
                File.WriteAllBytes(saveWinPath, fullPng);
            }

            var (dw, dh) = CaptureViewsParser.ComputeResize(w, h, maxDim);
            Texture2D outTex = tex;
            if (dw != w || dh != h)
            {
                rt = RenderTexture.GetTemporary(dw, dh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                scaledTex = new Texture2D(dw, dh, TextureFormat.RGBA32, false);
                scaledTex.ReadPixels(new Rect(0, 0, dw, dh), 0, 0);
                scaledTex.Apply();
                outTex = scaledTex;
            }
            var png = ImageConversion.EncodeToPNG(outTex);
            if (png == null || png.Length == 0) { error = "export_texture_layer: PNG encode failed"; return false; }
            payload = new CommandDispatcher.ImagePayload
            {
                Bytes = png,
                MimeType = "image/png",
                Width = dw,
                Height = dh,
                Label = layer.Name,
            };
            return true;
        }
        catch (Exception e) { error = $"export_texture_layer: {e.Message}"; return false; }
        finally
        {
            try { RenderTexture.active = prevActive; } catch { }
            if (rt != null) try { RenderTexture.ReleaseTemporary(rt); } catch { }
            if (scaledTex != null) try { UnityEngine.Object.Destroy(scaledTex); } catch { }
            if (tex != null) try { UnityEngine.Object.Destroy(tex); } catch { }
        }
    }

    public static bool ExecuteEdit(TextureEntry tex, TextureOptions opts, out string error)
    {
        error = null;
        var ctx = Context();
        if (ctx == null) { error = "edit_texture_layer: VRoidCore Context not available"; return false; }

        var layers = ListLayers(tex, out error);
        if (layers == null) return false;

        LayerEntry target = null;
        if (opts.Action != "import_new" && opts.Action != "add_empty")
        {
            if (!ResolveLayer(layers, opts.Layer, out target, out error)) return false;
        }

        var ahType = FindType("VRoid.Studio.TextureEditor.ActionHandler");
        var rVmType = FindType("VRoid.Studio.TextureEditor.Layer.ViewModel.RasterLayerViewModel");

        switch (opts.Action)
        {
            case "import_new":
            {
                var beforeIds = new HashSet<string>(layers.Select(l => l.NodeId), StringComparer.Ordinal);
                if (!ImportImagePixels(opts.Path, tex.Width, tex.Height, out var bSize, out var pixels, out _, out _, out error))
                    return false;
                var cmdType = FindType("VRoidCore.Editing.History.Command.LoadImageAsNewRasterLayerCommand");
                if (!TryNewObj(cmdType, out var cmd, out error, tex.Path, bSize, pixels)) return false;
                if (!ExecuteSyncCommand(ctx, cmd, out error)) return false;
                if (!string.IsNullOrWhiteSpace(opts.Name))
                {
                    var after = ListLayers(tex, out _);
                    var added = after?.FirstOrDefault(l => !beforeIds.Contains(l.NodeId));
                    if (added != null && TryInvokeStatic(ahType, "CreateModifyNameCommand", out var renCmd, out _, added.Path, opts.Name))
                        ExecuteSyncCommand(ctx, renCmd, out _);
                }
                return true;
            }
            case "import_replace":
            {
                if (!ImportImagePixels(opts.Path, tex.Width, tex.Height, out var bSize, out var pixels, out _, out _, out error))
                    return false;
                var cmdType = FindType("VRoidCore.Editing.History.Command.LoadImageToEditableImageRasterLayerCommand");
                if (!TryNewObj(cmdType, out var cmd, out error, target.Path, bSize, pixels)) return false;
                return ExecuteSyncCommand(ctx, cmd, out error);
            }
            case "add_empty":
            {
                var beforeIds = new HashSet<string>(layers.Select(l => l.NodeId), StringComparer.Ordinal);
                int w = tex.Width > 0 ? tex.Width : 1024;
                int h = tex.Height > 0 ? tex.Height : 1024;
                var bsType = FindType("VRoidCore.Draw.TiledBitmap.BitmapSize");
                if (!TryNewObj(bsType, out var bSize, out error, w, h)) return false;
                var pixels = new Il2CppStructArray<Color>(w * h);
                var cmdType = FindType("VRoidCore.Editing.History.Command.LoadImageAsNewRasterLayerCommand");
                if (!TryNewObj(cmdType, out var cmd, out error, tex.Path, bSize, pixels)) return false;
                if (!ExecuteSyncCommand(ctx, cmd, out error)) return false;
                if (!string.IsNullOrWhiteSpace(opts.Name))
                {
                    var after = ListLayers(tex, out _);
                    var added = after?.FirstOrDefault(l => !beforeIds.Contains(l.NodeId));
                    if (added != null && TryInvokeStatic(ahType, "CreateModifyNameCommand", out var renCmd, out _, added.Path, opts.Name))
                        ExecuteSyncCommand(ctx, renCmd, out _);
                }
                return true;
            }
            case "set_props":
            {
                if (opts.Name != null)
                {
                    if (!TryInvokeStatic(ahType, "CreateModifyNameCommand", out var c, out error, target.Path, opts.Name) ||
                        !ExecuteSyncCommand(ctx, c, out error)) return false;
                }
                if (opts.Visible.HasValue)
                {
                    if (!TryInvokeStatic(ahType, "CreateModifyVisibilityCommand", out var c, out error, target.Path, opts.Visible.Value) ||
                        !ExecuteSyncCommand(ctx, c, out error)) return false;
                }
                if (opts.AlphaLocked.HasValue)
                {
                    if (!TryInvokeStatic(ahType, "CreateModifyAlphaLockedCommand", out var c, out error, target.Path, opts.AlphaLocked.Value) ||
                        !ExecuteSyncCommand(ctx, c, out error)) return false;
                }
                if (opts.Opacity.HasValue)
                {
                    if (!TryInvokeStatic(rVmType, "CreateModifyOpacityCommand", out var c, out error, target.Path, opts.Opacity.Value) ||
                        !ExecuteSyncCommand(ctx, c, out error)) return false;
                }
                if (opts.BlendModeEnum != null)
                {
                    var cmType = FindType("VRoidCore.Protobuf.Specifics.CompositionMode");
                    if (cmType == null) { error = "CompositionMode enum not found"; return false; }
                    var cmVal = Enum.Parse(cmType, opts.BlendModeEnum, ignoreCase: true);
                    if (!TryInvokeStatic(rVmType, "CreateModifyCompositionModeCommand", out var c, out error, target.Path, cmVal) ||
                        !ExecuteSyncCommand(ctx, c, out error)) return false;
                }
                return true;
            }
            case "duplicate":
            {
                var cmdType = FindType("VRoidCore.Editing.History.Command.DuplicateEditableImageRasterLayerCommand");
                if (!TryNewObj(cmdType, out var cmd, out error, target.Path, " Copy")) return false;
                return ExecuteSyncCommand(ctx, cmd, out error);
            }
            case "delete":
            {
                if (layers.Count <= 1) { error = "edit_texture_layer 'delete': cannot delete the last remaining layer"; return false; }
                var cmdType = FindType("VRoidCore.Editing.History.Command.DeleteEditableImageRasterLayerCommand");
                if (!TryNewObj(cmdType, out var cmd, out error, target.Path)) return false;
                return ExecuteSyncCommand(ctx, cmd, out error);
            }
            case "merge_down":
            {
                if (target.Index + 1 >= layers.Count) { error = "edit_texture_layer 'merge_down': layer is already at the bottom"; return false; }
                var below = layers[target.Index + 1];
                var cmdType = FindType("VRoidCore.Editing.History.Command.MergeLayerCommand");
                if (!TryNewObj(cmdType, out var cmd, out error, target.Path, below.Path)) return false;
                return ExecuteSyncCommand(ctx, cmd, out error);
            }
            case "move_up":
            case "move_down":
            {
                int swapWith = opts.Action == "move_up" ? target.Index - 1 : target.Index + 1;
                if (swapWith < 0 || swapWith >= layers.Count)
                {
                    error = opts.Action == "move_up" ? "edit_texture_layer: layer is already at the top" : "edit_texture_layer: layer is already at the bottom";
                    return false;
                }
                var reordered = layers.Select(l => l.Path).ToList();
                (reordered[target.Index], reordered[swapWith]) = (reordered[swapWith], reordered[target.Index]);

                var lpType = FindType("VRoidCore.Common.SpecificTypes.EditableImageRasterLayerPath");
                var listType = typeof(Il2CppSystem.Collections.Generic.List<>).MakeGenericType(lpType);
                var ilList = Activator.CreateInstance(listType);
                var addM = listType.GetMethod("Add", new[] { lpType });
                foreach (var p in reordered) addM?.Invoke(ilList, new[] { p });

                var cmdType = FindType("VRoidCore.Editing.History.Command.SetEditableImageRasterLayerOrderCommand");
                if (!TryNewObj(cmdType, out var cmd, out error, tex.Path, ilList)) return false;
                return ExecuteSyncCommand(ctx, cmd, out error);
            }
            default:
                error = $"edit_texture_layer: unsupported action '{opts.Action}'";
                return false;
        }
    }

    private static bool ImportImagePixels(
        string hostPath, int targetW, int targetH,
        out object bitmapSize, out Il2CppStructArray<Color> pixels, out int outW, out int outH, out string error)
    {
        bitmapSize = null; pixels = null; outW = 0; outH = 0; error = null;
        var win = WinePaths.ToDos(hostPath);
        if (!FileOps.IsRegularFile(win) && !FileOps.IsRegularFile(hostPath))
        { error = $"edit_texture_layer: image file not found: {hostPath}"; return false; }

        var actualPath = File.Exists(win) ? win : hostPath;
        byte[] bytes;
        try { bytes = File.ReadAllBytes(actualPath); }
        catch (Exception e) { error = $"edit_texture_layer: failed to read image: {e.Message}"; return false; }

        Texture2D tex = null;
        Texture2D resized = null;
        RenderTexture rt = null;
        var prevActive = RenderTexture.active;
        try
        {
            tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(tex, bytes, false))
            { error = $"edit_texture_layer: failed to decode image '{hostPath}' (PNG/JPG supported)"; return false; }

            Texture2D src = tex;
            outW = tex.width;
            outH = tex.height;
            if (targetW > 0 && targetH > 0 && (outW != targetW || outH != targetH))
            {
                rt = RenderTexture.GetTemporary(targetW, targetH, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                resized = new Texture2D(targetW, targetH, TextureFormat.RGBA32, false);
                resized.ReadPixels(new Rect(0, 0, targetW, targetH), 0, 0);
                resized.Apply();
                src = resized;
                outW = targetW;
                outH = targetH;
            }

            pixels = src.GetPixels();
            var bsType = FindType("VRoidCore.Draw.TiledBitmap.BitmapSize");
            if (!TryNewObj(bsType, out bitmapSize, out error, outW, outH)) return false;
            return true;
        }
        catch (Exception e) { error = $"edit_texture_layer: image import failed: {e.Message}"; return false; }
        finally
        {
            try { RenderTexture.active = prevActive; } catch { }
            if (rt != null) try { RenderTexture.ReleaseTemporary(rt); } catch { }
            if (resized != null) try { UnityEngine.Object.Destroy(resized); } catch { }
            if (tex != null) try { UnityEngine.Object.Destroy(tex); } catch { }
        }
    }

    private static void ReadBitmapSize(object sizeObj, out int x, out int y)
    {
        x = 0; y = 0;
        if (sizeObj == null) return;
        var t = sizeObj.GetType();
        var fx = t.GetField("x", BindingFlags.Public | BindingFlags.Instance);
        var fy = t.GetField("y", BindingFlags.Public | BindingFlags.Instance);
        if (fx != null && fy != null)
        {
            x = Convert.ToInt32(fx.GetValue(sizeObj), CultureInfo.InvariantCulture);
            y = Convert.ToInt32(fy.GetValue(sizeObj), CultureInfo.InvariantCulture);
            return;
        }
        if (Get(sizeObj, "x") is int xi) x = xi;
        if (Get(sizeObj, "y") is int yi) y = yi;
    }
}
