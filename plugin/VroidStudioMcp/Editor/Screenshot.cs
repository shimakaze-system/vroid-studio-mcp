using System;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using static VroidStudioMcp.Interop;
using static VroidStudioMcp.CameraApi;

namespace VroidStudioMcp;

public static class Screenshot
{
    private const float CropX = 0.153f, CropY = 0.030f, CropW = 0.692f, CropH = 0.940f;

    private static byte[] _lastCanonicalPng;
    private static byte[] _lastUiPng;
    internal static byte[] LastCanonicalPng => _lastCanonicalPng;
    internal static byte[] LastUiPng => _lastUiPng;

    public static string ShotHash()
    {
        var rt = ResolvePreviewRT();
        if (rt == null) return "no-rt";
        var shot = CapturePreview(writeFiles: false, format: "png", quality: CaptureViewsParser.DefaultQuality, maxDim: 0);
        if (shot?.Bytes == null) return "null";
        uint hsh = 2166136261;
        foreach (var b in shot.Bytes) { hsh ^= b; hsh *= 16777619; }
        return hsh.ToString("x8");
    }

    private static void FlipVertical(UnityEngine.Texture2D tex)
    {
        var px = tex.GetPixels32();
        int w = tex.width, h = tex.height;
        var v = new Il2CppStructArray<UnityEngine.Color32>(px.Length);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                v[(h - 1 - y) * w + x] = px[y * w + x];
        tex.SetPixels32(v);
        tex.Apply();
    }

    private static byte[] Encode(UnityEngine.Texture2D tex, string format, int quality) =>
        format == "jpeg"
            ? UnityEngine.ImageConversion.EncodeToJPG(tex, quality)
            : UnityEngine.ImageConversion.EncodeToPNG(tex);

    public static void WritePng(UnityEngine.Texture2D tex, string name)
    {
        try
        {
            var png = UnityEngine.ImageConversion.EncodeToPNG(tex);
            if (png != null)
            {
                File.WriteAllBytes(Path.Combine(BepInEx.Paths.GameRootPath, name), png);
                if (name == "screenshot.png") _lastCanonicalPng = png;
            }
        }
        catch (Exception e) { PluginLog.LogError($"write {name} failed: {e.Message}"); }
    }

    public static void SaveVariants(UnityEngine.Texture2D tex, bool flipCanonical)
    {
        var px = tex.GetPixels32();
        int w = tex.width, h = tex.height;
        WritePng(tex, "screenshot_raw.png");

        var v = new Il2CppStructArray<UnityEngine.Color32>(px.Length);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                v[(h - 1 - y) * w + x] = px[y * w + x];
        tex.SetPixels32(v);
        tex.Apply();
        WritePng(tex, "screenshot_vflip.png");
        if (flipCanonical)
            WritePng(tex, "screenshot.png");

        tex.SetPixels32(px);
        tex.Apply();
        if (!flipCanonical)
            WritePng(tex, "screenshot.png");
    }

    /// <summary>Backwards-compatible PNG preview capture wrapper (used by in-plugin tests).</summary>
    public static void CaptureScreenshot(bool writeFiles = true)
    {
        CapturePreview(writeFiles, "png", CaptureViewsParser.DefaultQuality, 0);
    }

    /// <summary>Capture the 3D preview (no UI) with optional format (png|jpeg), quality, and max_dim
    /// GPU downscaling. Returns null on failure after clearing _lastCanonicalPng so callers never
    /// serve a stale image from an earlier capture.</summary>
    public static CommandDispatcher.ImagePayload CapturePreview(bool writeFiles, string format, int quality, int maxDim)
    {
        _lastCanonicalPng = null;
        UnityEngine.RenderTexture rt = null;
        UnityEngine.RenderTexture resolveTmp = null;
        UnityEngine.RenderTexture scaleTmp = null;
        UnityEngine.Texture2D tex = null;
        UnityEngine.Texture2D scaledTex = null;
        bool temporary = false;
        bool cameraRender = false;
        var prevActive = UnityEngine.RenderTexture.active;
        try
        {
            rt = ResolvePreviewRT();
            if (rt == null)
            {
                var ucam = AvatarCamera();
                if (ucam != null)
                {
                    int cw = ucam.pixelWidth > 0 ? ucam.pixelWidth : 1080;
                    int ch = ucam.pixelHeight > 0 ? ucam.pixelHeight : 1920;
                    rt = UnityEngine.RenderTexture.GetTemporary(cw, ch, 24);
                    var prevT = ucam.targetTexture;
                    try
                    {
                        ucam.targetTexture = rt;
                        ucam.Render();
                    }
                    finally { ucam.targetTexture = prevT; }
                    temporary = true;
                    cameraRender = true;
                }
                else
                {
                    int sw = UnityEngine.Screen.width, sh = UnityEngine.Screen.height;
                    if (sw <= 0 || sh <= 0) { PluginLog.LogError("screenshot failed: no render target or screen size"); return null; }
                    rt = UnityEngine.RenderTexture.GetTemporary(sw, sh, 24);
                    UnityEngine.ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
                    temporary = true;
                }
            }

            bool fullViewport = _previewIsViewport || cameraRender;
            bool needsFlip = temporary && !cameraRender;
            var cr = fullViewport ? new UnityEngine.Rect(0, 0, rt.width, rt.height) : PreviewCrop(rt.width, rt.height);
            int w = Math.Max(1, (int)cr.width);
            int h = Math.Max(1, (int)cr.height);

            var readRt = ResolveForRead(rt, out resolveTmp);
            UnityEngine.RenderTexture.active = readRt;
            tex = new UnityEngine.Texture2D(w, h, UnityEngine.TextureFormat.RGB24, false);
            tex.ReadPixels(cr, 0, 0);
            tex.Apply();

            var (dw, dh) = CaptureViewsParser.ComputeResize(w, h, maxDim);
            UnityEngine.Texture2D outTex = tex;
            if (dw != w || dh != h)
            {
                scaleTmp = UnityEngine.RenderTexture.GetTemporary(dw, dh, 0, UnityEngine.RenderTextureFormat.ARGB32, UnityEngine.RenderTextureReadWrite.Default);
                UnityEngine.Graphics.Blit(tex, scaleTmp);
                UnityEngine.RenderTexture.active = scaleTmp;
                scaledTex = new UnityEngine.Texture2D(dw, dh, UnityEngine.TextureFormat.RGB24, false);
                scaledTex.ReadPixels(new UnityEngine.Rect(0, 0, dw, dh), 0, 0);
                scaledTex.Apply();
                outTex = scaledTex;
            }

            byte[] bytes;
            if (writeFiles && format == "png" && ServerSettings.DumpArtifacts)
            {
                // Save diagnostic orientation variants when dump_artifacts is enabled.
                if (needsFlip)
                {
                    SaveVariants(outTex, true);
                    bytes = _lastCanonicalPng;
                }
                else
                {
                    SaveVariants(outTex, false);
                    bytes = _lastCanonicalPng;
                }
            }
            else
            {
                if (needsFlip) FlipVertical(outTex);
                bytes = Encode(outTex, format, quality);
                if (bytes != null)
                {
                    if (format == "png") _lastCanonicalPng = bytes;
                    if (writeFiles)
                    {
                        var fileName = format == "jpeg" ? "screenshot.jpg" : "screenshot.png";
                        File.WriteAllBytes(Path.Combine(BepInEx.Paths.GameRootPath, fileName), bytes);
                    }
                }
            }

            if (bytes == null || bytes.Length == 0) return null;
            var kind = !temporary ? "preview-rt" : (cameraRender ? "camera-rt" : "temp-rt");
            PluginLog.LogDebug($"screenshot captured ({dw}x{dh}, {format}) [{kind}] write={writeFiles} bytes={bytes.Length}");
            return new CommandDispatcher.ImagePayload
            {
                Bytes = bytes,
                MimeType = CaptureViewsParser.MimeType(format),
                Width = dw,
                Height = dh,
            };
        }
        catch (Exception e)
        {
            PluginLog.LogError($"screenshot failed: {e}");
            return null;
        }
        finally
        {
            try { UnityEngine.RenderTexture.active = prevActive; } catch { }
            if (scaleTmp != null) try { UnityEngine.RenderTexture.ReleaseTemporary(scaleTmp); } catch { }
            if (resolveTmp != null) try { UnityEngine.RenderTexture.ReleaseTemporary(resolveTmp); } catch { }
            if (temporary && rt != null) try { UnityEngine.RenderTexture.ReleaseTemporary(rt); } catch { }
            if (scaledTex != null) try { UnityEngine.Object.Destroy(scaledTex); } catch { }
            if (tex != null) try { UnityEngine.Object.Destroy(tex); } catch { }
        }
    }

    /// <summary>Capture the whole window (including UI) via the engine. Under Wine/DXVK the
    /// ScreenCapture result is Y-flipped, so it is flipped back here.</summary>
    public static byte[] FullWindowPng(bool writeFile)
    {
        _lastUiPng = null;
        UnityEngine.RenderTexture rt = null;
        UnityEngine.Texture2D tex = null;
        var prev = UnityEngine.RenderTexture.active;
        try
        {
            int w = UnityEngine.Screen.width, h = UnityEngine.Screen.height;
            if (w <= 0 || h <= 0) { PluginLog.LogError("full window capture: no screen size"); return null; }
            rt = UnityEngine.RenderTexture.GetTemporary(w, h, 24);
            UnityEngine.ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            UnityEngine.RenderTexture.active = rt;
            tex = new UnityEngine.Texture2D(w, h, UnityEngine.TextureFormat.RGB24, false);
            tex.ReadPixels(new UnityEngine.Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            FlipVertical(tex);

            var png = UnityEngine.ImageConversion.EncodeToPNG(tex);
            if (writeFile && png != null)
                File.WriteAllBytes(Path.Combine(BepInEx.Paths.GameRootPath, "ui_screenshot.png"), png);
            _lastUiPng = png;
            PluginLog.LogDebug($"ui screenshot captured ({w}x{h}) write={writeFile} bytes={(png != null ? png.Length : 0)}");
            return png;
        }
        catch (Exception e) { PluginLog.LogError($"full window capture failed: {e}"); return null; }
        finally
        {
            try { UnityEngine.RenderTexture.active = prev; } catch { }
            if (rt != null) try { UnityEngine.RenderTexture.ReleaseTemporary(rt); } catch { }
            if (tex != null) try { UnityEngine.Object.Destroy(tex); } catch { }
        }
    }

    /// <summary>Hash of a fixed fractional region of the window (UI included), e.g. the section
    /// switcher. Coordinates are fractions with a top-left origin (x, y, w, h).</summary>
    public static string WindowRegionHash(float fx, float fy, float fw, float fh)
    {
        UnityEngine.RenderTexture rt = null;
        UnityEngine.Texture2D tex = null;
        var prev = UnityEngine.RenderTexture.active;
        try
        {
            int w = UnityEngine.Screen.width, h = UnityEngine.Screen.height;
            if (w <= 0 || h <= 0) return null;
            rt = UnityEngine.RenderTexture.GetTemporary(w, h, 24);
            UnityEngine.ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            UnityEngine.RenderTexture.active = rt;
            tex = new UnityEngine.Texture2D(w, h, UnityEngine.TextureFormat.RGB24, false);
            tex.ReadPixels(new UnityEngine.Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            var px = tex.GetPixels32();

            int x0 = Math.Clamp((int)(fx * w), 0, w - 1);
            int x1 = Math.Clamp((int)((fx + fw) * w), x0 + 1, w);
            int y0 = Math.Clamp((int)(fy * h), 0, h - 1);
            int y1 = Math.Clamp((int)((fy + fh) * h), y0 + 1, h);
            uint hsh = 2166136261;
            // ScreenCapture is Y-flipped, so screen row y is texture row (h-1-y).
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    var c = px[(h - 1 - y) * w + x];
                    hsh = (hsh ^ c.r) * 16777619u;
                    hsh = (hsh ^ c.g) * 16777619u;
                    hsh = (hsh ^ c.b) * 16777619u;
                }
            return hsh.ToString("x8");
        }
        catch (Exception e) { PluginLog.LogError($"region hash failed: {e.Message}"); return null; }
        finally
        {
            try { UnityEngine.RenderTexture.active = prev; } catch { }
            if (rt != null) try { UnityEngine.RenderTexture.ReleaseTemporary(rt); } catch { }
            if (tex != null) try { UnityEngine.Object.Destroy(tex); } catch { }
        }
    }

    private static bool _previewIsViewport;

    public static UnityEngine.RenderTexture ResolvePreviewRT()
    {
        _previewIsViewport = false;
        try
        {
            foreach (var c in AllCameras())
                if ((Get(c, "name") as string) == "NormalLayerCamera" && c.targetTexture != null)
                { _previewIsViewport = true; return c.targetTexture; }

            UnityEngine.Camera fallbackCam = null;
            foreach (var c in AllCameras())
            {
                var tt = c.targetTexture;
                if (tt == null) continue;
                var n = Get(c, "name") as string ?? "";
                if (n == "MainCamera") return tt;
                fallbackCam ??= c;
            }
            if (fallbackCam != null) return fallbackCam.targetTexture;

            if (VroidState._cameraController != null)
            {
                var rt = Get(VroidState._cameraController, "TargetTexture") as UnityEngine.RenderTexture;
                if (rt != null) return rt;
                var cg = Get(VroidState._cameraController, "InstantiatedCamera");
                rt = cg != null ? Get(cg, "targetTexture") as UnityEngine.RenderTexture : null;
                if (rt != null) return rt;
                var cam0 = Get(VroidState._cameraController, "sourceUnityCamera") as UnityEngine.Camera;
                if (cam0 != null && cam0.targetTexture != null) return cam0.targetTexture;
            }
            if (VroidState._cameraPosition != null)
            {
                var ucam = Get(VroidState._cameraPosition, "_unityCamera") as UnityEngine.Camera;
                if (ucam != null && ucam.targetTexture != null) return ucam.targetTexture;
            }
        }
        catch { }
        return null;
    }

    public static UnityEngine.Rect PreviewCrop(int w, int h)
    {
        if (_previewIsViewport) return new UnityEngine.Rect(0, 0, w, h);
        int x = (int)(w * CropX);
        int cw = (int)(w * CropW);
        int ch = (int)(h * CropH);
        int y = (int)(h * (1f - CropY - CropH));
        return new UnityEngine.Rect(x, y, cw, ch);
    }

    private static UnityEngine.RenderTexture ResolveForRead(UnityEngine.RenderTexture rt, out UnityEngine.RenderTexture tmp)
    {
        tmp = null;
        try
        {
            if (rt != null && rt.antiAliasing > 1)
            {
                tmp = UnityEngine.RenderTexture.GetTemporary(rt.width, rt.height, 0, rt.format, UnityEngine.RenderTextureReadWrite.Default);
                UnityEngine.Graphics.Blit(rt, tmp);
                return tmp;
            }
        }
        catch (Exception e) { PluginLog.LogWarning($"msaa resolve failed: {e.Message}"); }
        return rt;
    }

    public static bool PreviewHasContent(UnityEngine.RenderTexture rt)
    {
        if (rt == null) return false;
        UnityEngine.RenderTexture resolveTmp = null;
        UnityEngine.Texture2D t = null;
        var prev = UnityEngine.RenderTexture.active;
        try
        {
            int s = 48;
            var cr = PreviewCrop(rt.width, rt.height);
            int x = Math.Max(0, (int)(cr.x + cr.width / 2 - s / 2));
            int y = Math.Max(0, (int)(cr.y + cr.height / 2 - s / 2));
            var readRt = ResolveForRead(rt, out resolveTmp);
            UnityEngine.RenderTexture.active = readRt;
            t = new UnityEngine.Texture2D(s, s, UnityEngine.TextureFormat.RGB24, false);
            t.ReadPixels(new UnityEngine.Rect(x, y, s, s), 0, 0);
            t.Apply();
            var px = t.GetPixels32();
            var first = px[0];
            for (int i = 1; i < px.Length; i++)
                if (px[i].r != first.r || px[i].g != first.g || px[i].b != first.b) return true;
            return false;
        }
        catch { return false; }
        finally
        {
            try { UnityEngine.RenderTexture.active = prev; } catch { }
            if (resolveTmp != null) try { UnityEngine.RenderTexture.ReleaseTemporary(resolveTmp); } catch { }
            if (t != null) try { UnityEngine.Object.Destroy(t); } catch { }
        }
    }
}
