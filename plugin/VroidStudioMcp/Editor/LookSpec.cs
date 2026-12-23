using System;
using System.Collections.Generic;
using System.Text.Json;

namespace VroidStudioMcp;

/// <summary>Pure-C# catalog and validator for Look (GeneralEditor) parameters (unit-testable offline).</summary>
public static class LookSpec
{
    public sealed class ParamSpec
    {
        public string Path;
        public string Group;
        public string SubEditorProp;
        public string ParameterSetProp;
        public string PropName;
        public string Target;
        public string Name;
        public bool IsBool;
    }

    public static readonly ParamSpec[] All = BuildSpecs();

    private static readonly Dictionary<string, ParamSpec> BySelector = BuildSelectorMap();

    private static ParamSpec[] BuildSpecs()
    {
        var list = new List<ParamSpec>();

        void Add(string group, string subEditor, string paramSet, string target, string prop, bool isBool = false)
        {
            var path = target == null ? $"Look/{group}/{prop}" : $"Look/{group}/{target}/{prop}";
            list.Add(new ParamSpec
            {
                Path = path,
                Group = group,
                SubEditorProp = subEditor,
                ParameterSetProp = paramSet,
                PropName = prop,
                Target = target,
                Name = prop,
                IsBool = isBool,
            });
        }

        // RimLight (6)
        foreach (var (target, ps) in new[] { ("Hair", "HairParameterSet"), ("Face", "FaceParameterSet"), ("Body", "BodyParameterSet") })
        {
            Add("RimLight", "RimLightEditor", ps, target, "Strength");
            Add("RimLight", "RimLightEditor", ps, target, "Compression");
        }

        // Shading (7)
        Add("Shading", "ShadingParameterEditor", "FaceParameterSet", "Face", "NormalSmoothing");
        Add("Shading", "ShadingParameterEditor", "FaceParameterSet", "Face", "ShadingShift");
        Add("Shading", "ShadingParameterEditor", "FaceParameterSet", "Face", "ShadingToony");
        Add("Shading", "ShadingParameterEditor", "HairParameterSet", "Hair", "ShadingShift");
        Add("Shading", "ShadingParameterEditor", "HairParameterSet", "Hair", "ShadingToony");
        Add("Shading", "ShadingParameterEditor", "BodyParameterSet", "Body", "ShadingShift");
        Add("Shading", "ShadingParameterEditor", "BodyParameterSet", "Body", "ShadingToony");

        // Outline (4)
        foreach (var (target, ps) in new[]
        {
            ("Hair", "HairParameterSet"), ("Face", "FaceParameterSet"),
            ("Body", "BodyParameterSet"), ("Accessory", "AccessoryParameterSet"),
        })
            Add("Outline", "OutlineParameterEditor", ps, target, "OutlineWidth");

        // EyeMovement (4)
        Add("EyeMovement", "EyeExcursionEditor", null, null, "HorizontalInner");
        Add("EyeMovement", "EyeExcursionEditor", null, null, "HorizontalOuter");
        Add("EyeMovement", "EyeExcursionEditor", null, null, "VerticalUpper");
        Add("EyeMovement", "EyeExcursionEditor", null, null, "VerticalLower");

        // Bounce / SpringBone (4)
        Add("Bounce", "SpringBonePropertyEditor", "ClothingParameterSet", "Clothing", "Amplitude");
        Add("Bounce", "SpringBonePropertyEditor", "AccessoryParameterSet", "Accessory", "Amplitude");
        Add("Bounce", "SpringBonePropertyEditor", "BodyParameterSet", "Body", "Amplitude");
        Add("Bounce", "SpringBonePropertyEditor", null, null, "ErrorReduction", isBool: true);

        return list.ToArray();
    }

    private static Dictionary<string, ParamSpec> BuildSelectorMap()
    {
        var map = new Dictionary<string, ParamSpec>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in All)
        {
            map[spec.Path] = spec;
            var shortPath = spec.Path.StartsWith("Look/", StringComparison.OrdinalIgnoreCase)
                ? spec.Path.Substring("Look/".Length)
                : spec.Path;
            map[shortPath] = spec;
        }
        return map;
    }

    public static bool TryResolve(string selector, out ParamSpec spec, out string error)
    {
        spec = null;
        error = null;
        if (string.IsNullOrWhiteSpace(selector))
        {
            error = "empty Look parameter selector";
            return false;
        }
        if (BySelector.TryGetValue(selector.Trim(), out spec)) return true;
        error = $"unknown Look parameter '{selector}' (call look() for valid paths)";
        return false;
    }

    public static bool TryParseWrites(
        string valuesJson,
        out List<(ParamSpec spec, float floatVal, bool boolVal)> writes,
        out string error)
    {
        writes = new List<(ParamSpec, float, bool)>();
        error = null;
        if (string.IsNullOrWhiteSpace(valuesJson))
        {
            error = "set_look: 'values' JSON object is required";
            return false;
        }

        JsonDocument doc;
        try { doc = JsonDocument.Parse(valuesJson); }
        catch (JsonException e) { error = $"set_look: invalid values JSON: {e.Message}"; return false; }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "set_look: 'values' must be a JSON object of {path: value}";
                return false;
            }
            int i = 0;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!TryResolve(prop.Name, out var spec, out var rErr))
                {
                    error = $"set_look: entry {i} ('{prop.Name}'): {rErr}";
                    return false;
                }
                var valEl = prop.Value;
                if (spec.IsBool)
                {
                    bool b;
                    if (valEl.ValueKind == JsonValueKind.True) b = true;
                    else if (valEl.ValueKind == JsonValueKind.False) b = false;
                    else if (valEl.ValueKind == JsonValueKind.String &&
                             ArgParse.Flag(valEl.GetString(), spec.Path, out b, out _, ("true", true), ("false", false)))
                    { }
                    else
                    {
                        error = $"set_look: entry {i} ('{prop.Name}'): expected boolean true|false";
                        return false;
                    }
                    writes.Add((spec, 0f, b));
                }
                else
                {
                    var raw = valEl.ValueKind == JsonValueKind.String ? valEl.GetString()
                        : valEl.ValueKind == JsonValueKind.Number ? valEl.GetRawText()
                        : null;
                    if (!ParamCodecCore.TryParseFinite(raw, out var f))
                    {
                        error = $"set_look: entry {i} ('{prop.Name}'): value must be a finite float";
                        return false;
                    }
                    writes.Add((spec, f, false));
                }
                i++;
            }
        }
        if (writes.Count == 0)
        {
            error = "set_look: 'values' must not be empty";
            return false;
        }
        return true;
    }
}
