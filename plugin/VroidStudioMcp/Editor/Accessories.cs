using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using static VroidStudioMcp.Interop;
using static VroidStudioMcp.VroidState;

namespace VroidStudioMcp;

/// <summary>Wraps VRoid.Studio.AccessoryEditor.ViewModel (templates, instances, bones, gizmo transforms, params, colors).</summary>
public static class Accessories
{
    public static object EditorVm() => _editRootVm != null ? Get(_editRootVm, "AccessoryEditor") : null;

    public static List<object> ListTemplates(object vm)
    {
        var list = new List<object>();
        int i = 0;
        foreach (var t in Enumerate(Get(vm, "Templates")))
        {
            var tpl = Get(t, "transferableGroupTemplate");
            list.Add(new Dictionary<string, object>
            {
                ["index"] = i++,
                ["name"] = Get(t, "TranslatedDisplayName") as string ?? Get(tpl, "id") as string,
                ["type"] = Get(tpl, "type") as string,
                ["resource_name"] = Get(tpl, "resourceName") as string,
            });
        }
        return list;
    }

    public static List<object> ListBones(object vm)
    {
        var list = new List<object>();
        int i = 0;
        foreach (var b in Enumerate(Get(vm, "Bones")))
        {
            list.Add(new Dictionary<string, object>
            {
                ["index"] = i++,
                ["name"] = Get(b, "TranslatedDisplayName") as string,
                ["human_bone"] = SafeStr(Get(b, "humanBodyBone")),
            });
        }
        return list;
    }

    public static List<object> ListInstances(object vm)
    {
        var list = new List<object>();
        var items = Enumerate(Get(vm, "Instances")).ToList();
        for (int i = 0; i < items.Count; i++)
            list.Add(DescribeInstance(vm, items[i], i, includeParams: false));
        return list;
    }

    public static int InstanceCount(object vm) => Enumerate(Get(vm, "Instances")).Count();

    public static bool ResolveTemplate(object vm, string selector, out object template, out int index, out string error)
    {
        template = null; index = -1; error = null;
        var items = Enumerate(Get(vm, "Templates")).ToList();
        if (items.Count == 0) { error = "accessories: no templates available"; return false; }
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
        {
            if (idx < 0 || idx >= items.Count) { error = $"accessories: template index {idx} out of range (0..{items.Count - 1})"; return false; }
            template = items[idx]; index = idx; return true;
        }
        var matches = new List<(object obj, int idx)>();
        for (int i = 0; i < items.Count; i++)
        {
            var t = items[i];
            var tpl = Get(t, "transferableGroupTemplate");
            var name = Get(t, "TranslatedDisplayName") as string;
            var res = Get(tpl, "resourceName") as string;
            var id = Get(tpl, "id") as string;
            if (string.Equals(name, selector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(res, selector, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(id, selector, StringComparison.OrdinalIgnoreCase))
                matches.Add((t, i));
        }
        if (matches.Count == 0) { error = $"accessories: unknown template '{selector}' (call accessories() for templates)"; return false; }
        if (matches.Count > 1) { error = $"accessories: ambiguous template '{selector}' ({matches.Count} matches)"; return false; }
        template = matches[0].obj; index = matches[0].idx; return true;
    }

    public static bool ResolveInstance(object vm, string selector, out object instance, out int index, out string error)
    {
        instance = null; index = -1; error = null;
        var items = Enumerate(Get(vm, "Instances")).ToList();
        if (items.Count == 0) { error = "accessories: no accessory instances on model"; return false; }
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
        {
            if (idx < 0 || idx >= items.Count) { error = $"accessories: instance index {idx} out of range (0..{items.Count - 1})"; return false; }
            instance = items[idx]; index = idx; return true;
        }
        var matches = new List<(object obj, int idx)>();
        for (int i = 0; i < items.Count; i++)
        {
            var name = Get(items[i], "TranslatedDisplayName") as string;
            if (string.Equals(name, selector, StringComparison.OrdinalIgnoreCase))
                matches.Add((items[i], i));
        }
        if (matches.Count == 0) { error = $"accessories: unknown accessory instance '{selector}' (call accessories() for instances)"; return false; }
        if (matches.Count > 1) { error = $"accessories: ambiguous accessory instance '{selector}' ({matches.Count} matches)"; return false; }
        instance = matches[0].obj; index = matches[0].idx; return true;
    }

    public static bool ResolveBoneIndex(object vm, string boneSel, out int boneIndex, out string boneName, out string error)
    {
        boneIndex = -1; boneName = null; error = null;
        var bones = Enumerate(Get(vm, "Bones")).ToList();
        if (bones.Count == 0) { error = "accessories: no attachment bones available"; return false; }
        if (int.TryParse(boneSel, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
        {
            if (idx < 0 || idx >= bones.Count) { error = $"accessories: bone index {idx} out of range (0..{bones.Count - 1})"; return false; }
            boneIndex = idx;
            boneName = Get(bones[idx], "TranslatedDisplayName") as string ?? SafeStr(Get(bones[idx], "humanBodyBone"));
            return true;
        }
        var matches = new List<(int idx, string name)>();
        for (int i = 0; i < bones.Count; i++)
        {
            var name = Get(bones[i], "TranslatedDisplayName") as string;
            var hb = SafeStr(Get(bones[i], "humanBodyBone"));
            if (string.Equals(name, boneSel, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(hb, boneSel, StringComparison.OrdinalIgnoreCase))
                matches.Add((i, name ?? hb));
        }
        if (matches.Count == 0) { error = $"accessories: unknown bone '{boneSel}'"; return false; }
        if (matches.Count > 1) { error = $"accessories: ambiguous bone '{boneSel}' ({matches.Count} matches)"; return false; }
        boneIndex = matches[0].idx;
        boneName = matches[0].name;
        return true;
    }

    public static List<Parameters.ParamRef> BuildInstanceParams(object vm, object instance)
    {
        var list = new List<Parameters.ParamRef>();
        if (instance == null) return list;
        var instName = Get(instance, "TranslatedDisplayName") as string ?? "Accessory";

        // 1. Instance IParameterViewModel sliders
        foreach (var p in Enumerate(Get(instance, "Parameters")))
        {
            if (p == null) continue;
            bool combined = Get(p, "CombinedValue") != null;
            var label = TryGetLabel(p) ?? "";
            list.Add(new Parameters.ParamRef
            {
                Index = list.Count,
                Kind = combined ? "combined" : "float",
                Label = label,
                Path = $"Accessories/{instName}/{label}",
                Target = p,
                Value = combined ? Get(p, "CombinedValue") : Get(p, "Value"),
                Min = Get(p, "MinValue"),
                Max = Get(p, "MaxValue"),
            });
        }

        // 2. ShapeParameterCategories matching this instance's TransferableGroupType / TransferableType
        var ti = Get(instance, "transferableInfo");
        var grpType = Get(ti, "GroupType") as string;
        var tType = Get(ti, "Type") as string;
        foreach (var cat in Enumerate(Get(vm, "ShapeParameterCategories")))
        {
            var cGrp = Get(cat, "TransferableGroupType") as string;
            var cType = Get(cat, "TransferableType") as string;
            bool matches = (!string.IsNullOrEmpty(grpType) && string.Equals(cGrp, grpType, StringComparison.OrdinalIgnoreCase))
                        || (!string.IsNullOrEmpty(tType) && string.Equals(cType, tType, StringComparison.OrdinalIgnoreCase));
            if (!matches) continue;
            foreach (var sp in Enumerate(Get(cat, "Parameters")))
            {
                if (sp == null) continue;
                var label = Get(sp, "TranslatedDisplayName") as string ?? TryGetLabel(sp) ?? "";
                list.Add(new Parameters.ParamRef
                {
                    Index = list.Count,
                    Kind = "float",
                    Label = label,
                    Path = $"Accessories/{instName}/{label}",
                    Target = sp,
                    Value = Get(sp, "Value"),
                    Min = Get(sp, "MinValue"),
                    Max = Get(sp, "MaxValue"),
                });
            }
        }

        // 3. Instance CategoryColorSelection -> ColorSelections -> SubColorSelection leaves
        var ccs = Get(instance, "CategoryColorSelection");
        foreach (var cs in Enumerate(Get(ccs, "ColorSelections")))
        {
            var subList = Enumerate(Get(cs, "SubColorSelections")).ToList();
            if (subList.Count == 0)
            {
                var c = Get(cs, "Color");
                if (c is Color uc)
                {
                    var label = Get(cs, "TranslatedDisplayName") as string ?? TryGetLabel(cs) ?? "Color";
                    list.Add(new Parameters.ParamRef
                    {
                        Index = list.Count,
                        Kind = "color",
                        Label = label,
                        Name = label,
                        Path = $"Accessories/{instName}/{label}",
                        Target = cs,
                        Setter = "set_Color",
                        Value = ParamCodec.Hex(uc),
                        Color = uc,
                    });
                }
                continue;
            }
            foreach (var sub in subList)
            {
                if (sub == null) continue;
                var label = Get(sub, "TranslatedDisplayName") as string ?? TryGetLabel(sub) ?? "Color";
                var c = Get(sub, "Color");
                list.Add(new Parameters.ParamRef
                {
                    Index = list.Count,
                    Kind = "color",
                    Label = label,
                    Name = label,
                    Path = $"Accessories/{instName}/{label}",
                    Target = sub,
                    Setter = "set_Color",
                    Value = ParamCodec.Hex(c),
                    Color = c is Color uc ? uc : null,
                });
            }
        }

        // Disambiguate duplicate paths with #N
        var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in list)
            totals[p.Path] = totals.TryGetValue(p.Path, out var c) ? c + 1 : 1;
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in list)
        {
            if (totals[p.Path] > 1)
            {
                int n = seen.TryGetValue(p.Path, out var c0) ? c0 + 1 : 1;
                seen[p.Path] = n;
                p.Path = $"{p.Path} #{n}";
            }
        }
        return list;
    }

    public static Dictionary<string, object> DescribeInstance(object vm, object instance, int index, bool includeParams)
    {
        var name = Get(instance, "TranslatedDisplayName") as string ?? $"Accessory_{index}";
        var bones = Enumerate(Get(instance, "Bones")).ToList();
        int boneIdx = Get(instance, "SelectedBoneIndex") is int bi ? bi : -1;
        string boneName = boneIdx >= 0 && boneIdx < bones.Count
            ? Get(bones[boneIdx], "TranslatedDisplayName") as string ?? SafeStr(Get(bones[boneIdx], "humanBodyBone"))
            : null;
        string humanBone = boneIdx >= 0 && boneIdx < bones.Count ? SafeStr(Get(bones[boneIdx], "humanBodyBone")) : null;

        var pos = Get(instance, "PartOriginGlobalPosition") is Vector3 vp ? Vec3(vp) : new object[] { 0.0, 0.0, 0.0 };
        var rot = Get(instance, "PartOriginGlobalRotation") is Quaternion qr ? Vec3(qr.eulerAngles) : new object[] { 0.0, 0.0, 0.0 };
        var localRot = Get(instance, "PartOriginLocalRotation") is Quaternion qlr ? Vec3(qlr.eulerAngles) : new object[] { 0.0, 0.0, 0.0 };
        var scl = Get(instance, "PartOriginLocalScale") is Vector3 vs ? Vec3(vs) : new object[] { 1.0, 1.0, 1.0 };

        var pars = BuildInstanceParams(vm, instance);
        int colorCount = pars.Count(p => p.Kind == "color");
        int paramCount = pars.Count - colorCount;

        var d = new Dictionary<string, object>
        {
            ["index"] = index,
            ["name"] = name,
            ["visible"] = Get(instance, "IsVisible") is bool v && v,
            ["editable"] = Get(instance, "IsEditable") is bool e && e,
            ["bone"] = boneName,
            ["human_bone"] = humanBone,
            ["bone_index"] = boneIdx,
            ["position"] = pos,
            ["rotation"] = rot,
            ["local_rotation"] = localRot,
            ["scale"] = scl,
            ["param_count"] = paramCount,
            ["color_count"] = colorCount,
        };
        if (includeParams)
        {
            d["parameters"] = pars.Select(p =>
            {
                var pd = new Dictionary<string, object>
                {
                    ["index"] = p.Index,
                    ["path"] = p.Path,
                    ["kind"] = p.Kind,
                    ["label"] = p.Label,
                    ["value"] = p.Kind == "color" ? p.Value : ParamCodecCore.SafeNum(p.Value),
                };
                if (p.Kind != "color")
                {
                    if (p.Min != null) pd["min"] = ParamCodecCore.SafeNum(p.Min);
                    if (p.Max != null) pd["max"] = ParamCodecCore.SafeNum(p.Max);
                }
                return (object)pd;
            }).ToList();
        }
        return d;
    }

    public static bool SetBone(object instance, int boneIndex, out string error)
    {
        error = null;
        if (!Set(instance, "SelectedBoneIndex", boneIndex))
        {
            error = "accessories: failed to set SelectedBoneIndex";
            return false;
        }
        TryInvoke(instance, "UpdateParentBone", out _, out _);
        return true;
    }

    public static bool ApplyTransform(object instance, float[] pos, float[] rotEuler, float[] scale, out string error)
    {
        error = null;
        bool touched = false;
        if (pos != null)
        {
            var tType = FindType("VRoid.UI.View.GizmoTranslateTransform+TranslationUpdatedEventArgs");
            if (!TryNewObj(tType, out var args, out error, new Vector3(pos[0], pos[1], pos[2])))
                return false;
            if (!TryInvoke(instance, "OnTranslationUpdate", out _, out error, args)) return false;
            touched = true;
        }
        if (rotEuler != null)
        {
            var tType = FindType("VRoid.UI.View.GizmoRotateTransform+RotationUpdatedEventArgs");
            if (!TryNewObj(tType, out var args, out error, Quaternion.Euler(rotEuler[0], rotEuler[1], rotEuler[2])))
                return false;
            if (!TryInvoke(instance, "OnRotationUpdate", out _, out error, args)) return false;
            touched = true;
        }
        if (scale != null)
        {
            var tType = FindType("VRoid.UI.View.GizmoScaleTransform+ScaleUpdatedEventArgs");
            if (!TryNewObj(tType, out var args, out error, new Vector3(scale[0], scale[1], scale[2])))
                return false;
            if (!TryInvoke(instance, "OnScaleUpdate", out _, out error, args)) return false;
            touched = true;
        }
        if (touched)
        {
            var endType = FindType("VRoid.UI.View.GizmoTransformBase+UpdateEndedEventArgs");
            if (endType != null && TryNewObj(endType, out var endArgs, out _))
                TryInvoke(instance, "OnGizmoUpdateEnded", out _, out _, endArgs);
            TryInvoke(instance, "UpdatePartOriginGizmo", out _, out _);
        }
        return true;
    }

    public static bool TryResolveParam(List<Parameters.ParamRef> list, string selector, out Parameters.ParamRef param, out string error)
    {
        param = null; error = null;
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
        {
            if (i < 0 || i >= list.Count) { error = $"index {i} out of range (0..{list.Count - 1})"; return false; }
            param = list[i];
            return true;
        }
        var matches = list.Where(p =>
            string.Equals(p.Path, selector, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Label, selector, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Name, selector, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) { error = $"no accessory parameter '{selector}'"; return false; }
        if (matches.Count > 1) { error = $"ambiguous accessory parameter '{selector}' ({matches.Count} matches)"; return false; }
        param = matches[0];
        return true;
    }

    private static object[] Vec3(Vector3 v) => new object[]
    {
        Math.Round(v.x, 4, MidpointRounding.AwayFromZero),
        Math.Round(v.y, 4, MidpointRounding.AwayFromZero),
        Math.Round(v.z, 4, MidpointRounding.AwayFromZero),
    };
}
