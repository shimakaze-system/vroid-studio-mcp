using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using static VroidStudioMcp.Interop;
using static VroidStudioMcp.VroidState;

namespace VroidStudioMcp;

/// <summary>Wraps VRoid.Studio.PhotoBoothScreen.ViewModel and VRoidStudio.GUI.AvatarEditor.PhotoBooth.PhotoBoothViewModel.</summary>
public static class PhotoBooth
{
    public static bool IsActive() => _photoBoothScreenVm != null;

    public static object ViewModel()
    {
        var pb = _photoBoothScreenVm != null ? Get(_photoBoothScreenVm, "ObsoleteLegacyPhotoBoothViewModel") : null;
        pb ??= _editRootVm != null ? Get(_editRootVm, "obsoleteLegacyPhotoBoothViewModel") : null;
        return pb == null ? null : RealObj(pb);
    }

    public static bool Enter(out string error)
    {
        error = null;
        if (_editRootVm == null) { error = "enter_photo_booth: edit root not captured"; return false; }
        _photoBoothScreenVm = null;
        if (!TryInvoke(_editRootVm, "EnterToPhotoBooth", out _, out var err))
        {
            error = $"enter_photo_booth: failed: {err}";
            return false;
        }
        return true;
    }

    public static void Exit()
    {
        var vm = _photoBoothScreenVm;
        _photoBoothScreenVm = null;
        if (vm != null) Invoke(vm, "PopScreen");
    }

    private static object MakeScreenColor(float[] rgb)
    {
        var t = FindType("VRoid.UI.ScreenColor");
        if (t == null) return null;
        if (TryInvokeStatic(t, "FromUnityColor", out var res, out _, new Color(rgb[0], rgb[1], rgb[2], 1f)))
            return res;
        if (TryInvokeStatic(t, "FromRgb", out res, out _, rgb[0] * 255f, rgb[1] * 255f, rgb[2] * 255f))
            return res;
        return null;
    }

    private static string ScreenColorHex(object sc)
    {
        if (sc == null) return null;
        var hex = Get(sc, "HexColor") as string;
        if (!string.IsNullOrEmpty(hex)) return hex.StartsWith("#") ? hex : "#" + hex;
        if (Get(sc, "Color") is Color c) return ParamCodec.Hex(c);
        return null;
    }

    private static string PoseModeLabel(int idx) => idx switch
    {
        0 => "female_animation",
        1 => "male_animation",
        2 => "manual_pose",
        _ => idx.ToString(CultureInfo.InvariantCulture),
    };

    public static Dictionary<string, object> ReadState(object pb, bool includeCatalogs)
    {
        int poseModeIdx = Get(pb, "PoseModeIndex") is int pm ? pm : 0;
        var posesVm = Get(pb, "PosesViewModel");
        var animsVm = Get(pb, "AnimationsViewModel");
        var handsVm = Get(pb, "HandPosesViewModel");
        var windVm = Get(pb, "WindViewModel");
        var pe = Get(pb, "PostEffectSettings");

        var state = new Dictionary<string, object>
        {
            ["active"] = IsActive(),
            ["pose_mode"] = PoseModeLabel(poseModeIdx),
            ["pose_mode_index"] = poseModeIdx,
            ["pose_index"] = posesVm != null ? Get(posesVm, "SelectedIndex") : null,
            ["animation_playing"] = animsVm != null && Get(animsVm, "IsAnimationPlaying") is bool pl && pl,
            ["animation_selected"] = animsVm != null ? Get(Get(animsVm, "SelectedAnimation"), "AnimationName") : null,
            ["left_hand_index"] = handsVm != null ? Get(handsVm, "LeftHandAnimationIndex") : null,
            ["left_hand_name"] = handsVm != null ? Get(handsVm, "LeftHandAnimationName") : null,
            ["left_hand_weight"] = handsVm != null ? ParamCodecCore.SafeNum(Get(handsVm, "LeftHandAnimationWeight")) : null,
            ["right_hand_index"] = handsVm != null ? Get(handsVm, "RightHandAnimationIndex") : null,
            ["right_hand_name"] = handsVm != null ? Get(handsVm, "RightHandAnimationName") : null,
            ["right_hand_weight"] = handsVm != null ? ParamCodecCore.SafeNum(Get(handsVm, "RightHandAnimationWeight")) : null,
            ["auto_blink"] = Get(pb, "IsAutoBlink"),
            ["look_at_camera"] = Get(pb, "IsLookAtCameraOn"),
            ["gaze_sync"] = Get(pb, "IsGazeOffsetSyncOn"),
            ["left_gaze"] = Vec2(Get(pb, "LeftEyeGazeOffset")),
            ["right_gaze"] = Vec2(Get(pb, "RightEyeGazeOffset")),
            ["light_intensity"] = ParamCodecCore.SafeNum(Get(pb, "LightIntencity")),
            ["light_altitude"] = ParamCodecCore.SafeNum(Get(pb, "LightDegreeAltitude")),
            ["light_azimuth"] = ParamCodecCore.SafeNum(Get(pb, "LightDegreeAzimuth")),
            ["light_color"] = ScreenColorHex(Get(pb, "LightColor")),
            ["background_color"] = ScreenColorHex(Get(pb, "CurrentColor")),
            ["background_alpha"] = ParamCodecCore.SafeNum(Get(pb, "ColorAlpha")),
            ["wind"] = windVm != null
                ? new object[]
                {
                    ParamCodecCore.SafeNum(Get(windVm, "DirectionX")),
                    ParamCodecCore.SafeNum(Get(windVm, "DirectionY")),
                    ParamCodecCore.SafeNum(Get(windVm, "DirectionZ")),
                }
                : null,
        };

        if (pe != null)
        {
            var bloom = Get(pe, "bloomParam");
            if (bloom != null)
                state["bloom"] = new Dictionary<string, object>
                {
                    ["enable"] = Get(bloom, "Enable"),
                    ["intensity"] = ParamCodecCore.SafeNum(Get(bloom, "Intensity")),
                    ["soft_knee"] = ParamCodecCore.SafeNum(Get(bloom, "SoftKnee")),
                    ["color"] = ScreenColorHex(Get(bloom, "Color")),
                };
            var cg = Get(pe, "colorGradingParam");
            if (cg != null)
                state["color_grading"] = new Dictionary<string, object>
                {
                    ["enable"] = Get(cg, "Enable"),
                    ["temperature"] = ParamCodecCore.SafeNum(Get(cg, "Temperature")),
                    ["tint"] = ParamCodecCore.SafeNum(Get(cg, "Tint")),
                    ["hue_shift"] = ParamCodecCore.SafeNum(Get(cg, "HueShift")),
                    ["saturation"] = ParamCodecCore.SafeNum(Get(cg, "Saturation")),
                    ["contrast"] = ParamCodecCore.SafeNum(Get(cg, "Contrast")),
                    ["color_filter"] = ScreenColorHex(Get(cg, "ColorFilter")),
                };
            var aa = Get(pe, "antiAliasingParam");
            if (aa != null)
                state["antialiasing"] = new Dictionary<string, object>
                {
                    ["enable"] = Get(aa, "Enable"),
                    ["high"] = Get(aa, "High"),
                    ["low"] = Get(aa, "Low"),
                };
        }

        if (includeCatalogs)
        {
            state["poses"] = ReadModelAnimList(Get(posesVm, "PoseAnimationList"));
            state["female_animations"] = ReadModelAnimList(Get(animsVm, "FemaleAnimationList"));
            state["male_animations"] = ReadModelAnimList(Get(animsVm, "MaleAnimationList"));
            state["left_hands"] = ReadHandAnimList(Get(handsVm, "LeftHandAnimationSource"));
            state["right_hands"] = ReadHandAnimList(Get(handsVm, "RightHandAnimationSource"));
            state["expressions"] = ReadExpressions(pb);
        }
        return state;
    }

    public static bool Apply(object pb, PhotoBoothOptions opts, out string error)
    {
        error = null;
        var posesVm = Get(pb, "PosesViewModel");
        var animsVm = Get(pb, "AnimationsViewModel");
        var handsVm = Get(pb, "HandPosesViewModel");
        var windVm = Get(pb, "WindViewModel");
        var pe = Get(pb, "PostEffectSettings");

        // Resolve all selectors BEFORE mutating.
        int? poseIdx = null;
        if (opts.Pose != null)
        {
            if (!ResolveAnimIndex(Get(posesVm, "PoseAnimationList"), "AnimationName", opts.Pose, out var pi, out error))
                return false;
            poseIdx = pi;
        }
        int targetMode = opts.PoseModeIndex ?? (Get(pb, "PoseModeIndex") is int cur ? cur : 0);
        object animItem = null;
        if (opts.Animation != null)
        {
            var srcProp = targetMode == 1 ? "MaleAnimationList" : "FemaleAnimationList";
            var animList = Enumerate(Get(animsVm, srcProp)).ToList();
            if (!ResolveAnimIndex(Get(animsVm, srcProp), "AnimationName", opts.Animation, out var ai, out error))
                return false;
            animItem = animList[ai];
        }
        int? leftHandIdx = null;
        if (opts.LeftHand != null)
        {
            if (!ResolveAnimIndex(Get(handsVm, "LeftHandAnimationSource"), "TriggerName", opts.LeftHand, out var lhi, out error))
                return false;
            leftHandIdx = lhi;
        }
        int? rightHandIdx = null;
        if (opts.RightHand != null)
        {
            if (!ResolveAnimIndex(Get(handsVm, "RightHandAnimationSource"), "TriggerName", opts.RightHand, out var rhi, out error))
                return false;
            rightHandIdx = rhi;
        }

        var exprWrites = new List<(object setter, float val)>();
        if (opts.Expressions.Count > 0)
        {
            var allExpr = CollectExpressionSetters(pb);
            foreach (var (key, val) in opts.Expressions)
            {
                var found = allExpr.FirstOrDefault(e =>
                    string.Equals(e.key, key, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(e.name, key, StringComparison.OrdinalIgnoreCase));
                if (found.setter == null)
                {
                    error = $"set_photo_booth: unknown expression '{key}'";
                    return false;
                }
                exprWrites.Add((found.setter, val));
            }
        }

        object loadedPose = null;
        if (opts.PoseFile != null)
        {
            var win = WinePaths.ToDos(opts.PoseFile);
            if (!FileOps.IsRegularFile(win) && !FileOps.IsRegularFile(opts.PoseFile))
            { error = $"set_photo_booth: pose_file not found: {opts.PoseFile}"; return false; }
            var pfType = FindType("VRoidStudio.PhotoBooth.PoseFile");
            if (!TryInvokeStatic(pfType, "LoadPoseFile", out loadedPose, out var loadErr, win) || loadedPose == null)
            { error = $"set_photo_booth: failed to load pose_file: {loadErr ?? "null"}"; return false; }
        }

        string savePoseWin = null;
        if (opts.SavePoseFile != null)
        {
            savePoseWin = WinePaths.ToDos(opts.SavePoseFile);
            var dir = Path.GetDirectoryName(savePoseWin);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            { error = $"set_photo_booth: directory does not exist: {WinePaths.ToHost(dir)}"; return false; }
            if (!opts.Overwrite && File.Exists(savePoseWin))
            { error = $"set_photo_booth: file exists (pass overwrite=true to replace it): {opts.SavePoseFile}"; return false; }
        }

        // Apply mutations
        if (opts.ResetPose) TryInvoke(pb, "ResetPose", out _, out _);
        if (opts.ResetLighting) TryInvoke(pb, "ResetLightSetting", out _, out _);
        if (opts.ResetWind && windVm != null) TryInvoke(windVm, "Reset", out _, out _);

        if (opts.PoseModeIndex.HasValue)
        {
            Set(pb, "PoseModeIndex", opts.PoseModeIndex.Value);
            var pmType = FindType("VRoidStudio.GUI.AvatarEditor.PhotoBooth.PoseMode");
            if (pmType != null)
                TryInvoke(pb, "OnPoseModeIndexChanged", out _, out _, Enum.ToObject(pmType, opts.PoseModeIndex.Value));
        }
        if (poseIdx.HasValue && posesVm != null) Set(posesVm, "SelectedIndex", poseIdx.Value);
        if (animItem != null && animsVm != null) Set(animsVm, "SelectedAnimation", animItem);
        if (opts.AnimationPlaying.HasValue && animsVm != null)
        {
            bool playing = Get(animsVm, "IsAnimationPlaying") is bool p && p;
            if (playing != opts.AnimationPlaying.Value) TryInvoke(animsVm, "TogglePlayAnimation", out _, out _);
        }
        if (leftHandIdx.HasValue && handsVm != null) Set(handsVm, "LeftHandAnimationIndex", leftHandIdx.Value);
        if (opts.LeftHandWeight.HasValue && handsVm != null) Set(handsVm, "LeftHandAnimationWeight", opts.LeftHandWeight.Value);
        if (rightHandIdx.HasValue && handsVm != null) Set(handsVm, "RightHandAnimationIndex", rightHandIdx.Value);
        if (opts.RightHandWeight.HasValue && handsVm != null) Set(handsVm, "RightHandAnimationWeight", opts.RightHandWeight.Value);
        if (loadedPose != null) TryInvoke(pb, "ApplyPoseFile", out _, out _, loadedPose);

        foreach (var (setter, val) in exprWrites)
            Set(setter, "Value", val);

        if (opts.AutoBlink.HasValue) Set(pb, "IsAutoBlink", opts.AutoBlink.Value);
        if (opts.LookAtCamera.HasValue) Set(pb, "IsLookAtCameraOn", opts.LookAtCamera.Value);
        if (opts.GazeSync.HasValue) Set(pb, "IsGazeOffsetSyncOn", opts.GazeSync.Value);
        if (opts.LeftGaze != null) Set(pb, "LeftEyeGazeOffset", new Vector2(opts.LeftGaze[0], opts.LeftGaze[1]));
        if (opts.RightGaze != null) Set(pb, "RightEyeGazeOffset", new Vector2(opts.RightGaze[0], opts.RightGaze[1]));

        bool lightTouched = false;
        if (opts.LightIntensity.HasValue) { Set(pb, "LightIntencity", opts.LightIntensity.Value); lightTouched = true; }
        if (opts.LightAltitude.HasValue) { Set(pb, "LightDegreeAltitude", opts.LightAltitude.Value); lightTouched = true; }
        if (opts.LightAzimuth.HasValue) { Set(pb, "LightDegreeAzimuth", opts.LightAzimuth.Value); lightTouched = true; }
        if (opts.LightColor != null)
        {
            var sc = MakeScreenColor(opts.LightColor);
            if (sc != null) { Set(pb, "LightColor", sc); lightTouched = true; }
        }
        if (lightTouched) TryInvoke(pb, "LightControllerPropertyChanged", out _, out _);

        bool bgTouched = false;
        if (opts.BackgroundColor != null)
        {
            var sc = MakeScreenColor(opts.BackgroundColor);
            if (sc != null) { Set(pb, "CurrentColor", sc); bgTouched = true; }
        }
        if (opts.BackgroundAlpha.HasValue) { Set(pb, "ColorAlpha", opts.BackgroundAlpha.Value); bgTouched = true; }
        if (bgTouched)
            TryInvoke(pb, "BackgroundColorChanged", out _, out _);

        if (opts.Wind != null && windVm != null)
        {
            Set(windVm, "DirectionX", opts.Wind[0]);
            Set(windVm, "DirectionY", opts.Wind[1]);
            Set(windVm, "DirectionZ", opts.Wind[2]);
        }

        if (pe != null)
        {
            if (opts.Bloom != null)
            {
                var b = Get(pe, "bloomParam");
                if (b != null)
                {
                    if (opts.Bloom.Enable.HasValue) Set(b, "Enable", opts.Bloom.Enable.Value);
                    if (opts.Bloom.Intensity.HasValue) Set(b, "Intensity", opts.Bloom.Intensity.Value);
                    if (opts.Bloom.SoftKnee.HasValue) Set(b, "SoftKnee", opts.Bloom.SoftKnee.Value);
                    if (opts.Bloom.Color != null) { var sc = MakeScreenColor(opts.Bloom.Color); if (sc != null) Set(b, "Color", sc); }
                }
            }
            if (opts.ColorGrading != null)
            {
                var cg = Get(pe, "colorGradingParam");
                if (cg != null)
                {
                    if (opts.ColorGrading.Enable.HasValue) Set(cg, "Enable", opts.ColorGrading.Enable.Value);
                    if (opts.ColorGrading.Temperature.HasValue) Set(cg, "Temperature", opts.ColorGrading.Temperature.Value);
                    if (opts.ColorGrading.Tint.HasValue) Set(cg, "Tint", opts.ColorGrading.Tint.Value);
                    if (opts.ColorGrading.HueShift.HasValue) Set(cg, "HueShift", opts.ColorGrading.HueShift.Value);
                    if (opts.ColorGrading.Saturation.HasValue) Set(cg, "Saturation", opts.ColorGrading.Saturation.Value);
                    if (opts.ColorGrading.Contrast.HasValue) Set(cg, "Contrast", opts.ColorGrading.Contrast.Value);
                    if (opts.ColorGrading.ColorFilter != null) { var sc = MakeScreenColor(opts.ColorGrading.ColorFilter); if (sc != null) Set(cg, "ColorFilter", sc); }
                }
            }
            if (opts.AntiAliasing != null)
            {
                var aa = Get(pe, "antiAliasingParam");
                if (aa != null)
                {
                    if (opts.AntiAliasing.Enable.HasValue) Set(aa, "Enable", opts.AntiAliasing.Enable.Value);
                    if (opts.AntiAliasing.Quality == "high") { Set(aa, "High", true); Set(aa, "Low", false); }
                    else if (opts.AntiAliasing.Quality == "low") { Set(aa, "Low", true); Set(aa, "High", false); }
                }
            }
        }

        if (savePoseWin != null)
        {
            if (!TryInvoke(pb, "GeneratePoseFile", out var rawBytes, out var genErr) || rawBytes is not Il2CppStructArray<byte> arr)
            { error = $"set_photo_booth: GeneratePoseFile failed: {genErr ?? "no bytes"}"; return false; }
            File.WriteAllBytes(savePoseWin, arr.ToArray());
        }
        return true;
    }

    public static CommandDispatcher.ImagePayload Capture(object pb, string format, int quality, int maxDim, string saveWinPath, out string error)
    {
        error = null;
        Texture2D tex = null;
        Texture2D scaledTex = null;
        RenderTexture scaleTmp = null;
        var prevActive = RenderTexture.active;
        try
        {
            if (TryInvoke(pb, "CaptureImage", out var res, out _) && res is Texture2D captured && captured != null)
            {
                tex = captured;
            }
            else
            {
                var fallback = Screenshot.CapturePreview(writeFiles: false, format, quality, maxDim);
                if (fallback == null) { error = "photo_booth_capture: capture failed"; return null; }
                if (!string.IsNullOrEmpty(saveWinPath)) File.WriteAllBytes(saveWinPath, fallback.Bytes);
                return fallback;
            }

            int w = tex.width, h = tex.height;
            var (dw, dh) = CaptureViewsParser.ComputeResize(w, h, maxDim);
            Texture2D outTex = tex;
            if (dw != w || dh != h)
            {
                scaleTmp = RenderTexture.GetTemporary(dw, dh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
                Graphics.Blit(tex, scaleTmp);
                RenderTexture.active = scaleTmp;
                var fmt = format == "png" ? TextureFormat.RGBA32 : TextureFormat.RGB24;
                scaledTex = new Texture2D(dw, dh, fmt, false);
                scaledTex.ReadPixels(new Rect(0, 0, dw, dh), 0, 0);
                scaledTex.Apply();
                outTex = scaledTex;
            }

            byte[] bytes = format == "jpeg"
                ? ImageConversion.EncodeToJPG(outTex, quality)
                : ImageConversion.EncodeToPNG(outTex);
            if (bytes == null || bytes.Length == 0) { error = "photo_booth_capture: encode failed"; return null; }
            if (!string.IsNullOrEmpty(saveWinPath)) File.WriteAllBytes(saveWinPath, bytes);
            return new CommandDispatcher.ImagePayload
            {
                Bytes = bytes,
                MimeType = CaptureViewsParser.MimeType(format),
                Width = dw,
                Height = dh,
                Label = "photo_booth",
            };
        }
        catch (Exception e)
        {
            error = $"photo_booth_capture: {e.Message}";
            return null;
        }
        finally
        {
            try { RenderTexture.active = prevActive; } catch { }
            if (scaleTmp != null) try { RenderTexture.ReleaseTemporary(scaleTmp); } catch { }
            if (scaledTex != null) try { UnityEngine.Object.Destroy(scaledTex); } catch { }
            if (tex != null) try { UnityEngine.Object.Destroy(tex); } catch { }
        }
    }

    private static object Vec2(object o) => o is Vector2 v
        ? new object[] { Math.Round(v.x, 3, MidpointRounding.AwayFromZero), Math.Round(v.y, 3, MidpointRounding.AwayFromZero) }
        : null;

    private static List<object> ReadModelAnimList(object src)
    {
        var list = new List<object>();
        int i = 0;
        foreach (var item in Enumerate(src))
            list.Add(new Dictionary<string, object>
            {
                ["index"] = i++,
                ["name"] = Get(item, "TranslatedDisplayName") as string,
                ["id"] = Get(item, "AnimationName") as string,
            });
        return list;
    }

    private static List<object> ReadHandAnimList(object src)
    {
        var list = new List<object>();
        int i = 0;
        foreach (var item in Enumerate(src))
            list.Add(new Dictionary<string, object>
            {
                ["index"] = i++,
                ["name"] = Get(item, "TranslatedDisplayName") as string,
                ["id"] = Get(item, "TriggerName") as string,
            });
        return list;
    }

    private static List<(object setter, string key, string name, string category)> CollectExpressionSetters(object pb)
    {
        var list = new List<(object, string, string, string)>();
        foreach (var cat in Enumerate(Get(pb, "BlendShapeCategories")))
        {
            var catName = Get(cat, "TranslatedDisplayName") as string ?? Get(cat, "displayName") as string;
            foreach (var s in Enumerate(Get(cat, "BlendShapeSet")))
            {
                if (s == null) continue;
                var key = Get(s, "Key") as string ?? Get(s, "blendShapeKey") as string;
                var name = Get(s, "TranslatedName") as string ?? Get(s, "name") as string;
                list.Add((s, key, name, catName));
            }
        }
        return list;
    }

    private static List<object> ReadExpressions(object pb)
    {
        return CollectExpressionSetters(pb).Select(e => (object)new Dictionary<string, object>
        {
            ["category"] = e.category,
            ["key"] = e.key,
            ["name"] = e.name,
            ["value"] = ParamCodecCore.SafeNum(Get(e.setter, "Value")),
        }).ToList();
    }

    private static bool ResolveAnimIndex(object src, string idProp, string selector, out int index, out string error)
    {
        index = -1; error = null;
        var items = Enumerate(src).ToList();
        if (items.Count == 0) { error = "set_photo_booth: target list is empty"; return false; }
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
        {
            if (idx < 0 || idx >= items.Count) { error = $"set_photo_booth: index {idx} out of range (0..{items.Count - 1})"; return false; }
            index = idx; return true;
        }
        for (int i = 0; i < items.Count; i++)
        {
            var name = Get(items[i], "TranslatedDisplayName") as string;
            var id = Get(items[i], idProp) as string;
            if (string.Equals(name, selector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(id, selector, StringComparison.OrdinalIgnoreCase))
            { index = i; return true; }
        }
        error = $"set_photo_booth: unknown entry '{selector}'";
        return false;
    }
}
