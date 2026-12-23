using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace VroidStudioMcp;

/// <summary>Pure-C# parser/validator for <c>set_photo_booth</c> options JSON (unit-testable offline).</summary>
public sealed class PhotoBoothOptions
{
    public sealed class BloomOpts
    {
        public bool? Enable { get; set; }
        public float? Intensity { get; set; }
        public float? SoftKnee { get; set; }
        public float[] Color { get; set; }
    }

    public sealed class ColorGradingOpts
    {
        public bool? Enable { get; set; }
        public float? Temperature { get; set; }
        public float? Tint { get; set; }
        public float? HueShift { get; set; }
        public float? Saturation { get; set; }
        public float? Contrast { get; set; }
        public float[] ColorFilter { get; set; }
    }

    public sealed class AaOpts
    {
        public bool? Enable { get; set; }
        public string Quality { get; set; } // low | high
    }

    public int? PoseModeIndex { get; set; } // 0=FemaleAnimation, 1=MaleAnimation, 2=ManualPose
    public string PoseModeName { get; set; }
    public string Pose { get; set; }
    public string Animation { get; set; }
    public bool? AnimationPlaying { get; set; }
    public string LeftHand { get; set; }
    public string RightHand { get; set; }
    public float? LeftHandWeight { get; set; }
    public float? RightHandWeight { get; set; }
    public string PoseFile { get; set; }
    public string SavePoseFile { get; set; }
    public bool Overwrite { get; set; }
    public List<(string key, float value)> Expressions { get; set; } = new();
    public bool? AutoBlink { get; set; }
    public bool? LookAtCamera { get; set; }
    public bool? GazeSync { get; set; }
    public float[] LeftGaze { get; set; }
    public float[] RightGaze { get; set; }
    public float? LightIntensity { get; set; }
    public float? LightAltitude { get; set; }
    public float? LightAzimuth { get; set; }
    public float[] LightColor { get; set; }
    public float[] BackgroundColor { get; set; }
    public float? BackgroundAlpha { get; set; }
    public float[] Wind { get; set; }
    public BloomOpts Bloom { get; set; }
    public ColorGradingOpts ColorGrading { get; set; }
    public AaOpts AntiAliasing { get; set; }
    public bool ResetPose { get; set; }
    public bool ResetLighting { get; set; }
    public bool ResetWind { get; set; }

    public static bool TryParseFromJson(string json, out PhotoBoothOptions opts, out string error)
    {
        opts = new PhotoBoothOptions();
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "set_photo_booth: options JSON object is required";
            return false;
        }

        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException e) { error = $"set_photo_booth: invalid options JSON: {e.Message}"; return false; }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "set_photo_booth: options must be a JSON object";
                return false;
            }

            foreach (var prop in root.EnumerateObject())
            {
                var k = prop.Name;
                var v = prop.Value;
                if (v.ValueKind == JsonValueKind.Null) continue;
                switch (k)
                {
                    case "pose_mode":
                        if (!TryParsePoseMode(v, out var idx, out var name, out error)) return false;
                        opts.PoseModeIndex = idx;
                        opts.PoseModeName = name;
                        break;
                    case "pose":
                        opts.Pose = CommandServerParser.ArgValue(v);
                        if (string.IsNullOrWhiteSpace(opts.Pose))
                        { error = "set_photo_booth: 'pose' must be non-empty"; return false; }
                        break;
                    case "animation":
                        opts.Animation = CommandServerParser.ArgValue(v);
                        if (string.IsNullOrWhiteSpace(opts.Animation))
                        { error = "set_photo_booth: 'animation' must be non-empty"; return false; }
                        break;
                    case "animation_playing":
                        if (!AccessoryOptions.TryParseBool(v, "set_photo_booth", k, out var ap, out error)) return false;
                        opts.AnimationPlaying = ap;
                        break;
                    case "left_hand":
                        opts.LeftHand = CommandServerParser.ArgValue(v);
                        if (string.IsNullOrWhiteSpace(opts.LeftHand))
                        { error = "set_photo_booth: 'left_hand' must be non-empty"; return false; }
                        break;
                    case "right_hand":
                        opts.RightHand = CommandServerParser.ArgValue(v);
                        if (string.IsNullOrWhiteSpace(opts.RightHand))
                        { error = "set_photo_booth: 'right_hand' must be non-empty"; return false; }
                        break;
                    case "left_hand_weight":
                        if (!TryParseUnitFloat(v, k, out var lw, out error)) return false;
                        opts.LeftHandWeight = lw;
                        break;
                    case "right_hand_weight":
                        if (!TryParseUnitFloat(v, k, out var rw, out error)) return false;
                        opts.RightHandWeight = rw;
                        break;
                    case "pose_file":
                        opts.PoseFile = CommandServerParser.ArgValue(v);
                        if (string.IsNullOrWhiteSpace(opts.PoseFile))
                        { error = "set_photo_booth: 'pose_file' must be a non-empty path"; return false; }
                        break;
                    case "save_pose_file":
                        var sp = CommandServerParser.ArgValue(v)?.Trim();
                        if (string.IsNullOrWhiteSpace(sp))
                        { error = "set_photo_booth: 'save_pose_file' must be a non-empty path"; return false; }
                        opts.SavePoseFile = Path.HasExtension(sp) ? sp : sp + ".vroidpose";
                        break;
                    case "overwrite":
                        if (!AccessoryOptions.TryParseBool(v, "set_photo_booth", k, out var ow, out error)) return false;
                        opts.Overwrite = ow;
                        break;
                    case "expressions":
                        if (v.ValueKind != JsonValueKind.Object)
                        { error = "set_photo_booth: 'expressions' must be a JSON object of {key: float}"; return false; }
                        foreach (var ep in v.EnumerateObject())
                        {
                            if (!TryParseFloat(ep.Value, $"expressions.{ep.Name}", out var ev, out error)) return false;
                            opts.Expressions.Add((ep.Name, ev));
                        }
                        break;
                    case "auto_blink":
                        if (!AccessoryOptions.TryParseBool(v, "set_photo_booth", k, out var ab, out error)) return false;
                        opts.AutoBlink = ab;
                        break;
                    case "look_at_camera":
                        if (!AccessoryOptions.TryParseBool(v, "set_photo_booth", k, out var lac, out error)) return false;
                        opts.LookAtCamera = lac;
                        break;
                    case "gaze_sync":
                        if (!AccessoryOptions.TryParseBool(v, "set_photo_booth", k, out var gs, out error)) return false;
                        opts.GazeSync = gs;
                        break;
                    case "left_gaze":
                        if (!TryParseVec2(v, k, out var lg, out error)) return false;
                        opts.LeftGaze = lg;
                        break;
                    case "right_gaze":
                        if (!TryParseVec2(v, k, out var rg, out error)) return false;
                        opts.RightGaze = rg;
                        break;
                    case "light_intensity":
                        if (!TryParseFloat(v, k, out var li, out error)) return false;
                        opts.LightIntensity = li;
                        break;
                    case "light_altitude":
                        if (!TryParseFloat(v, k, out var la, out error)) return false;
                        opts.LightAltitude = la;
                        break;
                    case "light_azimuth":
                        if (!TryParseFloat(v, k, out var laz, out error)) return false;
                        opts.LightAzimuth = laz;
                        break;
                    case "light_color":
                        if (!TryParseColor(v, k, out var lc, out error)) return false;
                        opts.LightColor = lc;
                        break;
                    case "background_color":
                        if (!TryParseColor(v, k, out var bc, out error)) return false;
                        opts.BackgroundColor = bc;
                        break;
                    case "background_alpha":
                        if (!TryParseUnitFloat(v, k, out var ba, out error)) return false;
                        opts.BackgroundAlpha = ba;
                        break;
                    case "wind":
                        if (!AccessoryOptions.TryParseVec3(v, "set_photo_booth", k, out var wv, out error)) return false;
                        opts.Wind = wv;
                        break;
                    case "bloom":
                        if (!TryParseBloom(v, out var bo, out error)) return false;
                        opts.Bloom = bo;
                        break;
                    case "color_grading":
                        if (!TryParseColorGrading(v, out var cg, out error)) return false;
                        opts.ColorGrading = cg;
                        break;
                    case "antialiasing":
                        if (!TryParseAa(v, out var aa, out error)) return false;
                        opts.AntiAliasing = aa;
                        break;
                    case "reset_pose":
                        if (!AccessoryOptions.TryParseBool(v, "set_photo_booth", k, out var rp, out error)) return false;
                        opts.ResetPose = rp;
                        break;
                    case "reset_lighting":
                        if (!AccessoryOptions.TryParseBool(v, "set_photo_booth", k, out var rl, out error)) return false;
                        opts.ResetLighting = rl;
                        break;
                    case "reset_wind":
                        if (!AccessoryOptions.TryParseBool(v, "set_photo_booth", k, out var rw2, out error)) return false;
                        opts.ResetWind = rw2;
                        break;
                    default:
                        error = $"set_photo_booth: unknown option '{k}'";
                        return false;
                }
            }
        }
        return true;
    }

    private static bool TryParsePoseMode(JsonElement v, out int index, out string name, out string error)
    {
        index = 0; name = null; error = null;
        var raw = (CommandServerParser.ArgValue(v) ?? "").Trim().ToLowerInvariant();
        switch (raw)
        {
            case "female_animation":
            case "animation":
                index = 0; name = "female_animation"; return true;
            case "male_animation":
                index = 1; name = "male_animation"; return true;
            case "manual_pose":
            case "pose":
                index = 2; name = "manual_pose"; return true;
            default:
                error = $"set_photo_booth: unknown pose_mode '{raw}' (expected: female_animation|male_animation|manual_pose|animation|pose)";
                return false;
        }
    }

    private static bool TryParseFloat(JsonElement v, string field, out float val, out string error)
    {
        val = 0f; error = null;
        var raw = v.ValueKind == JsonValueKind.Number ? v.GetRawText()
            : v.ValueKind == JsonValueKind.String ? v.GetString()
            : null;
        if (!ParamCodecCore.TryParseFinite(raw, out val))
        {
            error = $"set_photo_booth: '{field}' must be a finite number";
            return false;
        }
        return true;
    }

    private static bool TryParseUnitFloat(JsonElement v, string field, out float val, out string error)
    {
        if (!TryParseFloat(v, field, out val, out error)) return false;
        if (val < 0f || val > 1f)
        {
            error = $"set_photo_booth: '{field}' must be in [0, 1]";
            return false;
        }
        return true;
    }

    private static bool TryParseVec2(JsonElement el, string field, out float[] vec, out string error)
    {
        vec = null; error = null;
        if (el.ValueKind != JsonValueKind.Array || el.GetArrayLength() != 2)
        {
            error = $"set_photo_booth: '{field}' must be a 2-element array [x, y]";
            return false;
        }
        var arr = new float[2];
        int i = 0;
        foreach (var e in el.EnumerateArray())
        {
            if (!TryParseFloat(e, $"{field}[{i}]", out arr[i], out error)) return false;
            i++;
        }
        vec = arr;
        return true;
    }

    private static bool TryParseColor(JsonElement v, string field, out float[] rgb, out string error)
    {
        rgb = null; error = null;
        var raw = CommandServerParser.ArgValue(v);
        if (!ParamCodecCore.TryParseColorRgb(raw, out var r, out var g, out var b))
        {
            error = $"set_photo_booth: '{field}' must be #RRGGBB or r,g,b (0-1)";
            return false;
        }
        rgb = new[] { r, g, b };
        return true;
    }

    private static bool TryParseBloom(JsonElement el, out BloomOpts opts, out string error)
    {
        opts = new BloomOpts(); error = null;
        if (el.ValueKind != JsonValueKind.Object)
        { error = "set_photo_booth: 'bloom' must be an object"; return false; }
        foreach (var p in el.EnumerateObject())
        {
            if (p.Value.ValueKind == JsonValueKind.Null) continue;
            switch (p.Name)
            {
                case "enable":
                    if (!AccessoryOptions.TryParseBool(p.Value, "set_photo_booth", "bloom.enable", out var e, out error)) return false;
                    opts.Enable = e; break;
                case "intensity":
                    if (!TryParseFloat(p.Value, "bloom.intensity", out var i, out error)) return false;
                    opts.Intensity = i; break;
                case "soft_knee":
                    if (!TryParseFloat(p.Value, "bloom.soft_knee", out var s, out error)) return false;
                    opts.SoftKnee = s; break;
                case "color":
                    if (!TryParseColor(p.Value, "bloom.color", out var c, out error)) return false;
                    opts.Color = c; break;
                default:
                    error = $"set_photo_booth: unknown bloom option '{p.Name}'";
                    return false;
            }
        }
        return true;
    }

    private static bool TryParseColorGrading(JsonElement el, out ColorGradingOpts opts, out string error)
    {
        opts = new ColorGradingOpts(); error = null;
        if (el.ValueKind != JsonValueKind.Object)
        { error = "set_photo_booth: 'color_grading' must be an object"; return false; }
        foreach (var p in el.EnumerateObject())
        {
            if (p.Value.ValueKind == JsonValueKind.Null) continue;
            switch (p.Name)
            {
                case "enable":
                    if (!AccessoryOptions.TryParseBool(p.Value, "set_photo_booth", "color_grading.enable", out var e, out error)) return false;
                    opts.Enable = e; break;
                case "temperature":
                    if (!TryParseFloat(p.Value, "color_grading.temperature", out var t, out error)) return false;
                    opts.Temperature = t; break;
                case "tint":
                    if (!TryParseFloat(p.Value, "color_grading.tint", out var ti, out error)) return false;
                    opts.Tint = ti; break;
                case "hue_shift":
                    if (!TryParseFloat(p.Value, "color_grading.hue_shift", out var h, out error)) return false;
                    opts.HueShift = h; break;
                case "saturation":
                    if (!TryParseFloat(p.Value, "color_grading.saturation", out var s, out error)) return false;
                    opts.Saturation = s; break;
                case "contrast":
                    if (!TryParseFloat(p.Value, "color_grading.contrast", out var c, out error)) return false;
                    opts.Contrast = c; break;
                case "color_filter":
                    if (!TryParseColor(p.Value, "color_grading.color_filter", out var cf, out error)) return false;
                    opts.ColorFilter = cf; break;
                default:
                    error = $"set_photo_booth: unknown color_grading option '{p.Name}'";
                    return false;
            }
        }
        return true;
    }

    private static bool TryParseAa(JsonElement el, out AaOpts opts, out string error)
    {
        opts = new AaOpts(); error = null;
        if (el.ValueKind != JsonValueKind.Object)
        { error = "set_photo_booth: 'antialiasing' must be an object"; return false; }
        foreach (var p in el.EnumerateObject())
        {
            if (p.Value.ValueKind == JsonValueKind.Null) continue;
            switch (p.Name)
            {
                case "enable":
                    if (!AccessoryOptions.TryParseBool(p.Value, "set_photo_booth", "antialiasing.enable", out var e, out error)) return false;
                    opts.Enable = e; break;
                case "quality":
                    var q = (CommandServerParser.ArgValue(p.Value) ?? "").Trim().ToLowerInvariant();
                    if (q != "low" && q != "high")
                    { error = "set_photo_booth: 'antialiasing.quality' must be low|high"; return false; }
                    opts.Quality = q; break;
                default:
                    error = $"set_photo_booth: unknown antialiasing option '{p.Name}'";
                    return false;
            }
        }
        return true;
    }
}
