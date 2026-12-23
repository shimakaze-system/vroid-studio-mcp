using System;
using System.Collections.Generic;
using System.Text.Json;

namespace VroidStudioMcp;

/// <summary>Pure-C# parser/validator for texture layer actions and all 27 CompositionMode blend modes.</summary>
public sealed class TextureOptions
{
    public string Action { get; set; }
    public string Layer { get; set; }
    public string Path { get; set; }
    public string Name { get; set; }
    public float? Opacity { get; set; }
    public bool? Visible { get; set; }
    public bool? AlphaLocked { get; set; }
    public string BlendModeEnum { get; set; }  // e.g. "CompositionMultiply"
    public string BlendModeShort { get; set; } // e.g. "Multiply"

    private static readonly string[] BlendShortNames =
    {
        "Normal", "Dither", "Darken", "Multiply", "ColorBurn", "LinearBurn", "DarkerColor",
        "Lighten", "Screen", "ColorDodge", "LinearDodge", "LighterColor", "Overlay",
        "SoftLight", "HardLight", "VividLight", "LinearLight", "PinLight", "HardMix",
        "Difference", "Exclusion", "Subtract", "Divide", "Hue", "Saturation", "Color", "Luminocity",
    };

    private static readonly Dictionary<string, (string enumName, string shortName)> BlendMap = BuildBlendMap();

    private static readonly HashSet<string> ValidActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "import_new", "import_replace", "set_props", "add_empty",
        "duplicate", "delete", "move_up", "move_down", "merge_down",
    };

    private static readonly HashSet<string> ValidSections = new(StringComparer.OrdinalIgnoreCase)
    {
        "Face", "Hairstyle", "Body", "Outfit", "Accessories",
    };

    private static Dictionary<string, (string enumName, string shortName)> BuildBlendMap()
    {
        var map = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in BlendShortNames)
        {
            var e = "Composition" + s;
            map[s] = (e, s);
            map[e] = (e, s);
        }
        // Friendly alias for Luminocity spelling
        map["Luminosity"] = ("CompositionLuminocity", "Luminocity");
        return map;
    }

    public static bool TryNormalizeBlendMode(string raw, out string enumName, out string shortName, out string error)
    {
        enumName = null; shortName = null; error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "blend_mode must not be empty";
            return false;
        }
        if (BlendMap.TryGetValue(raw.Trim(), out var pair))
        {
            enumName = pair.enumName;
            shortName = pair.shortName;
            return true;
        }
        error = $"unknown blend_mode '{raw}' (expected one of: {string.Join(", ", BlendShortNames)})";
        return false;
    }

    public static string ShortBlendMode(string enumName)
    {
        if (string.IsNullOrEmpty(enumName)) return null;
        if (BlendMap.TryGetValue(enumName, out var pair)) return pair.shortName;
        return enumName.StartsWith("Composition", StringComparison.OrdinalIgnoreCase)
            ? enumName.Substring("Composition".Length)
            : enumName;
    }

    public static bool TryNormalizeSection(string raw, out string section, out string error)
    {
        section = null; error = null;
        if (string.IsNullOrWhiteSpace(raw)) return true;
        foreach (var s in ValidSections)
        {
            if (string.Equals(raw.Trim(), s, StringComparison.Ordinal))
            {
                section = s;
                return true;
            }
        }
        error = $"textures: unknown section '{raw}' (expected one of: Face, Hairstyle, Body, Outfit, Accessories)";
        return false;
    }

    public static string MapSection(string groupType, string type, string resourceName = null)
    {
        if (!string.IsNullOrEmpty(resourceName))
        {
            if (resourceName.Contains("/Attachment/", StringComparison.OrdinalIgnoreCase)) return "Accessories";
            if (resourceName.Contains("/Hair/", StringComparison.OrdinalIgnoreCase)) return "Hairstyle";
            if (resourceName.Contains("/Skin/Body/", StringComparison.OrdinalIgnoreCase)) return "Body";
            if (resourceName.Contains("/Clothing/", StringComparison.OrdinalIgnoreCase)) return "Outfit";
            if (resourceName.Contains("/Face/", StringComparison.OrdinalIgnoreCase) ||
                resourceName.Contains("/Skin/Face/", StringComparison.OrdinalIgnoreCase)) return "Face";
        }
        var s = (groupType ?? "") + "|" + (type ?? "") + "|" + (resourceName ?? "");
        if (s.Contains("Hair", StringComparison.OrdinalIgnoreCase)) return "Hairstyle";
        if (s.Contains("Accessory", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Glasses", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("AnimalEar", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Tail", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Hat", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Horns", StringComparison.OrdinalIgnoreCase)) return "Accessories";
        if (s.Contains("Body", StringComparison.OrdinalIgnoreCase)) return "Body";
        if (s.Contains("Cloth", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Tops", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Bottoms", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Onepiece", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Dress", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Shoes", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Socks", StringComparison.OrdinalIgnoreCase) ||
            s.Contains("Inner", StringComparison.OrdinalIgnoreCase)) return "Outfit";
        return "Face";
    }

    public static bool TryParseEditAction(string actionRaw, string optionsJson, out TextureOptions opts, out string error)
    {
        opts = new TextureOptions();
        error = null;
        if (string.IsNullOrWhiteSpace(actionRaw))
        {
            error = "edit_texture_layer: 'action' is required";
            return false;
        }
        var action = actionRaw.Trim().ToLowerInvariant();
        if (!ValidActions.Contains(action))
        {
            error = $"edit_texture_layer: unknown action '{actionRaw}' (expected: {string.Join(", ", ValidActions)})";
            return false;
        }
        opts.Action = action;

        if (!string.IsNullOrWhiteSpace(optionsJson))
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(optionsJson); }
            catch (JsonException e) { error = $"edit_texture_layer: invalid options JSON: {e.Message}"; return false; }

            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    error = "edit_texture_layer: options must be a JSON object";
                    return false;
                }
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    var k = prop.Name;
                    var v = prop.Value;
                    if (v.ValueKind == JsonValueKind.Null) continue;
                    switch (k)
                    {
                        case "layer":
                            opts.Layer = CommandServerParser.ArgValue(v);
                            break;
                        case "path":
                            opts.Path = CommandServerParser.ArgValue(v);
                            break;
                        case "name":
                            opts.Name = CommandServerParser.ArgValue(v);
                            break;
                        case "opacity":
                            var raw = v.ValueKind == JsonValueKind.Number ? v.GetRawText()
                                : v.ValueKind == JsonValueKind.String ? v.GetString()
                                : null;
                            if (!ParamCodecCore.TryParseFinite(raw, out var op) || op < 0f || op > 1f)
                            { error = "edit_texture_layer: 'opacity' must be a number in [0, 1]"; return false; }
                            opts.Opacity = op;
                            break;
                        case "visible":
                            if (!AccessoryOptions.TryParseBool(v, "edit_texture_layer", "visible", out var vis, out error))
                                return false;
                            opts.Visible = vis;
                            break;
                        case "alpha_locked":
                            if (!AccessoryOptions.TryParseBool(v, "edit_texture_layer", "alpha_locked", out var al, out error))
                                return false;
                            opts.AlphaLocked = al;
                            break;
                        case "blend_mode":
                            if (!TryNormalizeBlendMode(CommandServerParser.ArgValue(v), out var en, out var sn, out var bErr))
                            { error = $"edit_texture_layer: {bErr}"; return false; }
                            opts.BlendModeEnum = en;
                            opts.BlendModeShort = sn;
                            break;
                        default:
                            error = $"edit_texture_layer: unknown option '{k}' (expected: layer, path, name, opacity, visible, alpha_locked, blend_mode)";
                            return false;
                    }
                }
            }
        }

        if (action != "import_new" && action != "add_empty" && string.IsNullOrWhiteSpace(opts.Layer))
        {
            error = $"edit_texture_layer '{action}': 'layer' (index, node id, or name) is required";
            return false;
        }
        if ((action == "import_new" || action == "import_replace") && string.IsNullOrWhiteSpace(opts.Path))
        {
            error = $"edit_texture_layer '{action}': 'path' to an image file is required";
            return false;
        }
        if (action == "set_props" &&
            opts.Name == null && !opts.Opacity.HasValue && !opts.Visible.HasValue &&
            !opts.AlphaLocked.HasValue && opts.BlendModeEnum == null)
        {
            error = "edit_texture_layer 'set_props': provide at least one of name, opacity, visible, alpha_locked, blend_mode";
            return false;
        }
        return true;
    }
}
