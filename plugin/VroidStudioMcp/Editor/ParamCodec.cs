using System;

namespace VroidStudioMcp;

/// <summary>Parsing/formatting of parameter values (colours and finite floats) shared by the
/// command surface and the parameter model.</summary>
public static class ParamCodec
{
    public static string Hex(object color)
    {
        if (color is not UnityEngine.Color c) return null;
        return ParamCodecCore.FormatHex(c.r, c.g, c.b);
    }

    public static int Channel(float v) => ParamCodecCore.Channel(v);

    public static bool TryParseColor(string text, out UnityEngine.Color color)
    {
        color = default;
        if (!ParamCodecCore.TryParseColorRgb(text, out var r, out var g, out var b)) return false;
        color = new UnityEngine.Color(r, g, b, 1f);
        return true;
    }

    public static bool TryParseFinite(string s, out float f) => ParamCodecCore.TryParseFinite(s, out f);
    public static bool TryDbl(object v, out double d) => ParamCodecCore.TryDbl(v, out d);
    public static object SafeNum(object v) => ParamCodecCore.SafeNum(v);
}
