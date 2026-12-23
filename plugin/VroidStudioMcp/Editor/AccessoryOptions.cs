using System;
using System.Collections.Generic;
using System.Text.Json;

namespace VroidStudioMcp;

/// <summary>Pure-C# parser/validator for <c>set_accessory</c> options JSON (unit-testable offline).</summary>
public sealed class AccessoryOptions
{
    public string Bone { get; set; }
    public float[] Position { get; set; }
    public float[] Rotation { get; set; }
    public float[] Scale { get; set; }
    public bool? Visible { get; set; }
    public bool? Editable { get; set; }
    public List<(string key, string rawVal)> Values { get; set; } = new();

    public bool HasAnyChange =>
        Bone != null || Position != null || Rotation != null || Scale != null ||
        Visible.HasValue || Editable.HasValue || Values.Count > 0;

    public static bool TryParseFromJson(string json, out AccessoryOptions opts, out string error)
    {
        opts = new AccessoryOptions();
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "set_accessory: options JSON object is required";
            return false;
        }

        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException e) { error = $"set_accessory: invalid options JSON: {e.Message}"; return false; }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "set_accessory: options must be a JSON object";
                return false;
            }

            foreach (var prop in root.EnumerateObject())
            {
                var k = prop.Name;
                var v = prop.Value;
                if (v.ValueKind == JsonValueKind.Null) continue;
                switch (k)
                {
                    case "bone":
                        var bone = CommandServerParser.ArgValue(v);
                        if (string.IsNullOrWhiteSpace(bone))
                        { error = "set_accessory: 'bone' must be a non-empty name or index"; return false; }
                        opts.Bone = bone.Trim();
                        break;
                    case "position":
                        if (!TryParseVec3(v, "set_accessory", "position", out var pos, out error)) return false;
                        opts.Position = pos;
                        break;
                    case "rotation":
                        if (!TryParseVec3(v, "set_accessory", "rotation", out var rot, out error)) return false;
                        opts.Rotation = rot;
                        break;
                    case "scale":
                        if (v.ValueKind == JsonValueKind.Number || v.ValueKind == JsonValueKind.String)
                        {
                            var raw = v.ValueKind == JsonValueKind.Number ? v.GetRawText() : v.GetString();
                            if (!ParamCodecCore.TryParseFinite(raw, out var s) || s <= 0f)
                            { error = "set_accessory: 'scale' must be a positive finite number or 3-element array"; return false; }
                            opts.Scale = new[] { s, s, s };
                        }
                        else if (TryParseVec3(v, "set_accessory", "scale", out var sv, out error))
                        {
                            if (sv[0] <= 0f || sv[1] <= 0f || sv[2] <= 0f)
                            { error = "set_accessory: 'scale' components must be > 0"; return false; }
                            opts.Scale = sv;
                        }
                        else return false;
                        break;
                    case "visible":
                        if (!TryParseBool(v, "set_accessory", "visible", out var vis, out error)) return false;
                        opts.Visible = vis;
                        break;
                    case "editable":
                        if (!TryParseBool(v, "set_accessory", "editable", out var ed, out error)) return false;
                        opts.Editable = ed;
                        break;
                    case "values":
                        if (v.ValueKind != JsonValueKind.Object)
                        { error = "set_accessory: 'values' must be a JSON object of {param: value}"; return false; }
                        foreach (var vp in v.EnumerateObject())
                        {
                            if (vp.Value.ValueKind == JsonValueKind.Null)
                            { error = $"set_accessory: value for '{vp.Name}' must not be null"; return false; }
                            opts.Values.Add((vp.Name, CommandServerParser.ArgValue(vp.Value)));
                        }
                        break;
                    default:
                        error = $"set_accessory: unknown option '{k}' (expected: bone, position, rotation, scale, visible, editable, values)";
                        return false;
                }
            }
        }

        if (!opts.HasAnyChange)
        {
            error = "set_accessory: provide at least one option (bone, position, rotation, scale, visible, editable, values)";
            return false;
        }
        return true;
    }

    internal static bool TryParseVec3(JsonElement el, string cmd, string field, out float[] vec, out string error)
    {
        vec = null;
        error = null;
        if (el.ValueKind != JsonValueKind.Array || el.GetArrayLength() != 3)
        {
            error = $"{cmd}: '{field}' must be an array of 3 finite numbers [x, y, z]";
            return false;
        }
        var arr = new float[3];
        int i = 0;
        foreach (var e in el.EnumerateArray())
        {
            var raw = e.ValueKind == JsonValueKind.Number ? e.GetRawText()
                : e.ValueKind == JsonValueKind.String ? e.GetString()
                : null;
            if (!ParamCodecCore.TryParseFinite(raw, out arr[i]))
            {
                error = $"{cmd}: '{field}[{i}]' must be a finite number";
                return false;
            }
            i++;
        }
        vec = arr;
        return true;
    }

    internal static bool TryParseBool(JsonElement el, string cmd, string field, out bool val, out string error)
    {
        val = false;
        error = null;
        if (el.ValueKind == JsonValueKind.True) { val = true; return true; }
        if (el.ValueKind == JsonValueKind.False) { val = false; return true; }
        if (el.ValueKind == JsonValueKind.String &&
            ArgParse.Flag(el.GetString(), field, out val, out _, ("true", true), ("false", false)))
            return true;
        error = $"{cmd}: '{field}' must be a boolean";
        return false;
    }
}
