using System;
using System.Collections.Generic;
using System.Linq;

namespace VroidStudioMcp;

/// <summary>Pure-C# parsing and preset resolution for <c>capture_views</c> and <c>screenshot</c>
/// encoding options (unit-testable without Unity/BepInEx).</summary>
public static class CaptureViewsParser
{
    public const int MaxViews = 12;
    public const int DefaultQuality = 85;
    public const int MinMaxDim = 64;
    public const int MaxMaxDim = 4096;

    private static readonly HashSet<string> Regions = new(StringComparer.OrdinalIgnoreCase)
        { "body", "face", "head", "upper", "legs", "feet" };

    private static readonly Dictionary<string, float> Angles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["front"] = 0f,
        ["back"] = 180f,
        ["left"] = -90f,
        ["right"] = 90f,
        ["threequarter_left"] = -45f,
        ["threequarter_right"] = 45f,
        ["3q_left"] = -45f,
        ["3q_right"] = 45f,
    };

    public static readonly Dictionary<string, string[]> Presets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["turnaround"] = new[]
        {
            "body:front", "body:threequarter_right", "body:right",
            "body:back", "body:left", "body:threequarter_left",
        },
        ["cardinal"] = new[] { "body:front", "body:right", "body:back", "body:left" },
        ["face_pack"] = new[] { "face:front", "face:threequarter_right", "face:right", "face:threequarter_left" },
        ["head_pack"] = new[] { "head:front", "head:right", "head:back", "head:left" },
    };

    public static string PresetNamesText() => string.Join("|", Presets.Keys);

    public static bool IsRegion(string name) => name != null && Regions.Contains(name);

    public static bool TryAngle(string token, out float deg)
    {
        deg = 0f;
        return token != null && Angles.TryGetValue(token.Trim(), out deg);
    }

    public static bool TryParseView(string view, out string region, out float yaw)
    {
        region = null;
        yaw = 0f;
        if (string.IsNullOrEmpty(view)) return false;
        var v = view.Trim();
        int colon = v.IndexOf(':');
        if (colon < 0)
        {
            if (!IsRegion(v)) return false;
            region = v.ToLowerInvariant();
            return true;
        }
        var r = v.Substring(0, colon).Trim();
        if (!IsRegion(r) || !TryAngle(v.Substring(colon + 1), out yaw)) return false;
        region = r.ToLowerInvariant();
        return true;
    }

    /// <summary>Resolve a preset name or comma-separated view list into validated view specs.</summary>
    public static bool TryParseViews(string raw, out List<(string label, string region, float yaw)> views, out string error)
    {
        views = new List<(string, string, float)>();
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = $"'views' is required (preset {PresetNamesText()}, or 1..{MaxViews} <region>[:<angle>] entries)";
            return false;
        }
        var trimmed = raw.Trim();
        string[] tokens;
        if (Presets.TryGetValue(trimmed, out var preset))
            tokens = preset;
        else
            tokens = trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (tokens.Length == 0)
        {
            error = $"'views' is empty (preset {PresetNamesText()}, or 1..{MaxViews} <region>[:<angle>] entries)";
            return false;
        }
        if (tokens.Length > MaxViews)
        {
            error = $"'views' allows at most {MaxViews} entries (got {tokens.Length})";
            return false;
        }
        foreach (var t in tokens)
        {
            if (!TryParseView(t, out var region, out var yaw))
            {
                error = $"unknown view '{t}' (expected preset {PresetNamesText()}, or <region>[:<angle>])";
                return false;
            }
            views.Add((t.ToLowerInvariant(), region, yaw));
        }
        return true;
    }

    public static bool TryParseImageOptions(string formatRaw, string qualityRaw, string maxDimRaw,
                                            out string format, out int quality, out int maxDim, out string error)
    {
        format = "png";
        quality = DefaultQuality;
        maxDim = 0;
        error = null;

        if (!string.IsNullOrEmpty(formatRaw))
        {
            var f = formatRaw.Trim().ToLowerInvariant();
            if (f == "jpg") f = "jpeg";
            if (f != "png" && f != "jpeg")
            {
                error = $"'format' must be png|jpeg (got '{formatRaw}')";
                return false;
            }
            format = f;
        }
        if (!string.IsNullOrEmpty(qualityRaw))
        {
            if (!ArgParse.Int(qualityRaw, "quality", out quality, out error, 1, 100)) return false;
        }
        if (!string.IsNullOrEmpty(maxDimRaw))
        {
            if (!ArgParse.Int(maxDimRaw, "max_dim", out maxDim, out error, 0, MaxMaxDim)) return false;
            if (maxDim > 0 && maxDim < MinMaxDim)
            {
                error = $"'max_dim' must be 0 (no resize) or in [{MinMaxDim},{MaxMaxDim}] (got '{maxDimRaw}')";
                return false;
            }
        }
        return true;
    }

    /// <summary>Compute target dimensions when downscaling so max(w, h) &lt;= maxDim (never upscales).</summary>
    public static (int width, int height) ComputeResize(int srcWidth, int srcHeight, int maxDim)
    {
        if (srcWidth <= 0 || srcHeight <= 0 || maxDim <= 0) return (srcWidth, srcHeight);
        int longest = Math.Max(srcWidth, srcHeight);
        if (longest <= maxDim) return (srcWidth, srcHeight);
        double scale = (double)maxDim / longest;
        int w = Math.Max(1, (int)Math.Round(srcWidth * scale));
        int h = Math.Max(1, (int)Math.Round(srcHeight * scale));
        return (w, h);
    }

    public static string MimeType(string format) => format == "jpeg" ? "image/jpeg" : "image/png";
    public static string Extension(string format) => format == "jpeg" ? ".jpg" : ".png";
}
