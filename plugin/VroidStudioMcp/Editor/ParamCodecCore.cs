using System;
using System.Globalization;

namespace VroidStudioMcp;

/// <summary>Pure-C# parsing/formatting helpers for numeric and RGB color values.</summary>
public static class ParamCodecCore
{
    public static int Channel(float v) =>
        Math.Clamp((int)Math.Round(v * 255, MidpointRounding.AwayFromZero), 0, 255);

    public static string FormatHex(float r, float g, float b) =>
        $"#{Channel(r):X2}{Channel(g):X2}{Channel(b):X2}";

    public static bool TryParseColorRgb(string text, out float r, out float g, out float b)
    {
        r = g = b = 0f;
        if (string.IsNullOrEmpty(text)) return false;
        if (text[0] == '#')
        {
            var hex = text.Substring(1);
            // Only #RRGGBB: an #RRGGBBAA value would be silently stripped of its alpha on read-back.
            if (hex.Length != 6 || !IsHex(hex)) return false;
            r = Convert.ToInt32(hex.Substring(0, 2), 16) / 255f;
            g = Convert.ToInt32(hex.Substring(2, 2), 16) / 255f;
            b = Convert.ToInt32(hex.Substring(4, 2), 16) / 255f;
            return true;
        }
        var parts = text.Split(',');
        if (parts.Length == 3 &&
            TryParseFinite(parts[0], out r) &&
            TryParseFinite(parts[1], out g) &&
            TryParseFinite(parts[2], out b))
        {
            if (r < 0f || r > 1f || g < 0f || g > 1f || b < 0f || b > 1f) return false;
            return true;
        }
        return false;
    }

    private static bool IsHex(string s)
    {
        foreach (var ch in s) if (!Uri.IsHexDigit(ch)) return false;
        return true;
    }

    // Reject NaN/Infinity: float.TryParse accepts "NaN"/"Infinity", and feeding such a value
    // to the engine's set_CombinedValue hangs the main thread (infinite rebuild).
    public static bool TryParseFinite(string s, out float f)
    {
        f = 0f;
        if (string.IsNullOrEmpty(s)) return false;
        if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) return false;
        return !float.IsNaN(f) && !float.IsInfinity(f);
    }

    public static bool TryDbl(object v, out double d)
    {
        d = 0;
        if (v == null) return false;
        try { d = Convert.ToDouble(v, CultureInfo.InvariantCulture); return !double.IsNaN(d) && !double.IsInfinity(d); }
        catch { return false; }
    }

    public static object SafeNum(object v)
    {
        try
        {
            if (v == null) return null;
            var d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
            if (double.IsNaN(d) || double.IsInfinity(d)) return null;
            return Math.Round(d, 3, MidpointRounding.AwayFromZero);
        }
        catch { return v?.ToString(); }
    }
}
