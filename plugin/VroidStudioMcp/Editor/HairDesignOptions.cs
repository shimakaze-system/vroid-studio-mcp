using System;
using System.Collections.Generic;
using System.Text.Json;

namespace VroidStudioMcp;

/// <summary>Pure-C# parsers and validators for Hair Design Editor commands (unit-testable offline).</summary>
public sealed class HairDesignOptions
{
    public string Action { get; set; }
    public string Group { get; set; }
    public string Name { get; set; }
    public string Value { get; set; }
    public bool? Visible { get; set; }

    private static readonly HashSet<string> ValidActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "add_procedural", "add_brush", "clone", "delete", "smooth", "flip",
        "convert_to_brush", "rename", "visibility", "select", "deselect",
        "duplicate_material", "set_material_color", "delete_unused_materials",
    };

    private static readonly HashSet<string> ActionsRequiringGroup = new(StringComparer.OrdinalIgnoreCase)
    {
        "clone", "delete", "smooth", "flip", "convert_to_brush",
        "rename", "visibility", "select", "duplicate_material", "set_material_color",
    };

    public static bool TryParseCloseMode(string raw, out string mode, out string error)
    {
        mode = "save";
        error = null;
        if (string.IsNullOrWhiteSpace(raw)) return true;
        if (!ArgParse.Choice(raw, "mode", out var idx, out var err, "save", "save_as_new", "discard"))
        {
            error = $"close_hair_design: {err}";
            return false;
        }
        mode = idx == 0 ? "save" : idx == 1 ? "save_as_new" : "discard";
        return true;
    }

    public static bool IsDegenerateArchValue(string label, float v) =>
        !string.IsNullOrEmpty(label) &&
        label.Contains("Arch of Hair Length", StringComparison.OrdinalIgnoreCase) &&
        Math.Abs(v - 0.5f) < 1e-4f;

    public static bool TryParseAction(string actionRaw, string optionsJson, out HairDesignOptions opts, out string error)
    {
        opts = new HairDesignOptions();
        error = null;
        if (string.IsNullOrWhiteSpace(actionRaw))
        {
            error = "hair_group_action: 'action' is required";
            return false;
        }
        var action = actionRaw.Trim().ToLowerInvariant();
        if (!ValidActions.Contains(action))
        {
            error = $"hair_group_action: unknown action '{actionRaw}' (expected: {string.Join(", ", ValidActions)})";
            return false;
        }
        opts.Action = action;

        if (!string.IsNullOrWhiteSpace(optionsJson))
        {
            JsonDocument doc;
            try { doc = JsonDocument.Parse(optionsJson); }
            catch (JsonException e) { error = $"hair_group_action: invalid options JSON: {e.Message}"; return false; }

            using (doc)
            {
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    error = "hair_group_action: options must be a JSON object";
                    return false;
                }
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Null) continue;
                    switch (prop.Name)
                    {
                        case "group":
                            opts.Group = CommandServerParser.ArgValue(prop.Value);
                            break;
                        case "name":
                            opts.Name = CommandServerParser.ArgValue(prop.Value);
                            break;
                        case "value":
                            opts.Value = CommandServerParser.ArgValue(prop.Value);
                            break;
                        case "visible":
                            if (!AccessoryOptions.TryParseBool(prop.Value, "hair_group_action", "visible", out var vis, out error))
                                return false;
                            opts.Visible = vis;
                            break;
                        default:
                            error = $"hair_group_action: unknown option '{prop.Name}' (expected: group, name, value, visible)";
                            return false;
                    }
                }
            }
        }

        if (ActionsRequiringGroup.Contains(action) && string.IsNullOrWhiteSpace(opts.Group))
        {
            error = $"hair_group_action '{action}': 'group' (name or index) is required";
            return false;
        }
        if (action == "rename" && string.IsNullOrWhiteSpace(opts.Name))
        {
            error = "hair_group_action 'rename': 'name' is required";
            return false;
        }
        if (action == "visibility" && !opts.Visible.HasValue)
        {
            error = "hair_group_action 'visibility': boolean 'visible' is required";
            return false;
        }
        if (action == "set_material_color")
        {
            if (string.IsNullOrWhiteSpace(opts.Value) || !ParamCodecCore.TryParseColorRgb(opts.Value, out _, out _, out _))
            {
                error = "hair_group_action 'set_material_color': 'value' must be #RRGGBB or r,g,b (0-1)";
                return false;
            }
        }
        return true;
    }
}
