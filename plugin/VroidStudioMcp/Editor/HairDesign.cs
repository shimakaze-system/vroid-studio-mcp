using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;
using static VroidStudioMcp.Interop;
using static VroidStudioMcp.VroidState;

namespace VroidStudioMcp;

/// <summary>
/// Wraps VRoid Studio 2.14.0's Hair Design Editor (<c>HairDesignEditorScreen.ViewModel</c> /
/// <c>HairEditor.DesignEditor.ViewModel</c>) and intercepts its blocking save/notice dialogs.
/// Never Harmony-patch <c>DesignEditor.ViewModel.set_SelectedItem</c> (see docs/quirks.md).
/// </summary>
public static class HairDesign
{
    public sealed class ParamEntry
    {
        public int Index;
        public string Group;
        public string Label;
        public string Path;
        public string Kind; // float | int | enum | material
        public object Target;
        public object Value;
        public object Min;
        public object Max;
        public bool IsOverriding;
        public List<object> Options;
    }

    private static string _activeCategoryTab;
    private static string _activeCategoryTgType;
    private static volatile int _armedCloseSaveType = -1; // -1=disarmed; CustomItemSaveType: 0=NewItem, 1=Overwrite, 2=NoSave
    private static volatile bool _armedCloseNotice;
    private static readonly List<string> _lastSaveNotices = new();

    public static string ActiveCategoryTab => _activeCategoryTab;
    public static List<string> TakeSaveNotices()
    {
        var copy = new List<string>(_lastSaveNotices);
        _lastSaveNotices.Clear();
        return copy;
    }

    internal static void ResetSession()
    {
        _activeCategoryTab = null;
        _activeCategoryTgType = null;
        _armedCloseSaveType = -1;
        _armedCloseNotice = false;
        _lastSaveNotices.Clear();
    }

    // ---- Harmony prefix dialog guards ----

    public static bool OnCheckStashedConfirm(ref object __result)
    {
        try
        {
            if (!CommandDispatcher.TryGetInFlight(out _, out _)) return true;
            var task = MakeCompletedBoolTask(true);
            if (task == null) return true;
            __result = task;
            return false;
        }
        catch { return true; }
    }

    public static bool OnCheckStashedWornConfirm(ref object __result)
    {
        try
        {
            if (!CommandDispatcher.TryGetInFlight(out _, out _)) return true;
            var task = MakeCompletedBoolTask(true);
            if (task == null) return true;
            __result = task;
            return false;
        }
        catch { return true; }
    }

    public static bool OnConfirmSaveCustomItem(object multiCustomItemSaving, ref object __result)
    {
        try
        {
            var saveTypeVal = _armedCloseSaveType;
            if (saveTypeVal < 0 || multiCustomItemSaving == null) return true;

            var catType = FindType("VRoid.Studio.ModelPresetsSelector.CustomItemCategoryModel");
            var saveEnumType = FindType("VRoid.Studio.ModelPresetsSelector.CustomItemSaveType");
            if (catType == null || saveEnumType == null) return true;

            var dictType = typeof(Il2CppSystem.Collections.Generic.Dictionary<,>).MakeGenericType(catType, saveEnumType);
            var dict = Activator.CreateInstance(dictType);
            var addMethod = dictType.GetMethod("Add", new[] { catType, saveEnumType });
            var saveEnum = Enum.ToObject(saveEnumType, saveTypeVal);
            var noSaveEnum = Enum.ToObject(saveEnumType, 2); // CustomItemSaveType.NoSave

            foreach (var cat in Enumerate(Get(multiCustomItemSaving, "CustomItemSavingCategories")))
            {
                if (cat == null) continue;
                var tg = Get(cat, "TransferableGroupType") as string;
                bool match = !string.IsNullOrEmpty(_activeCategoryTgType) &&
                             string.Equals(tg, _activeCategoryTgType, StringComparison.OrdinalIgnoreCase);
                addMethod?.Invoke(dict, new[] { cat, match ? saveEnum : noSaveEnum });
            }

            var roDictType = typeof(Il2CppSystem.Collections.Generic.IReadOnlyDictionary<,>).MakeGenericType(catType, saveEnumType);
            var roDict = RewrapTo(dict, roDictType) ?? dict;
            var task = MakeFromResultTask(roDictType, roDict);
            if (task == null) return true;
            __result = task;
            return false;
        }
        catch (Exception e)
        {
            PluginLog.LogError($"OnConfirmSaveCustomItem failed: {e.Message}");
            return true;
        }
    }

    public static bool OnNotifyNewlySaved(object customItemSaveResults, ref object __result)
    {
        try
        {
            if (!_armedCloseNotice) return true;
            try
            {
                foreach (var kv in Enumerate(customItemSaveResults))
                {
                    var cat = Get(kv, "Key");
                    var res = Get(kv, "Value");
                    var label = Get(cat, "TranslatedLabel") as string ?? Get(cat, "TransferableGroupType") as string ?? "?";
                    _lastSaveNotices.Add($"{label}: {SafeStr(res)}");
                }
            }
            catch { }
            var completed = typeof(Il2CppSystem.Threading.Tasks.Task).GetProperty("CompletedTask", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (completed == null) return true;
            __result = completed;
            return false;
        }
        catch { return true; }
    }

    private static object MakeCompletedBoolTask(bool value)
    {
        try
        {
            return MakeFromResultTask(typeof(bool), value);
        }
        catch { return null; }
    }

    private static object MakeFromResultTask(Type tArg, object value)
    {
        var m = typeof(Il2CppSystem.Threading.Tasks.Task)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .FirstOrDefault(x => x.Name == "FromResult" && x.IsGenericMethodDefinition && x.GetParameters().Length == 1);
        if (m == null) return null;
        return m.MakeGenericMethod(tArg).Invoke(null, new[] { value });
    }

    // ---- Session & navigation ----

    public static bool IsActive()
    {
        if (_hairDesignScreenVm == null) return false;
        return Get(_hairDesignScreenVm, "IsActive") is bool b && b;
    }

    public static object DesignVm()
    {
        var vm = _hairDesignScreenVm != null ? Get(_hairDesignScreenVm, "DesignEditor") : null;
        if (vm != null) return vm;
        var hair = _editRootVm != null ? Get(_editRootVm, "HairEditor") : null;
        return hair != null ? Get(hair, "DesignEditor") : null;
    }

    public static object ActionHandlerVm() => Get(DesignVm(), "actionHandler");

    public static object ActiveModel()
    {
        var engine = _engineModel ?? (_editRootVm != null ? Get(_editRootVm, "_engineModel") : null);
        return Get(Get(engine, "Context"), "ActiveModel");
    }

    public static object Context()
    {
        var engine = _engineModel ?? (_editRootVm != null ? Get(_editRootVm, "_engineModel") : null);
        return Get(engine, "Context");
    }

    public static bool Enter(string tab, out string error)
    {
        error = null;
        var hair = _editRootVm != null ? Get(_editRootVm, "HairEditor") : null;
        if (hair == null) { error = "open_hair_design: HairEditor.ViewModel not captured"; return false; }

        var cat = CommandUtil.EnterCategory("HairEditor", tab);
        if (cat == null) { error = $"no tab '{tab}'{CommandUtil.TabHint("HairEditor")}"; return false; }

        if (!(Get(hair, "IsCustomizableNonBaseHair") is bool custom && custom))
        {
            error = $"open_hair_design: '{tab}' is not a customizable non-base hair category (select a preset or pick Front/Back/Side/Overall Hair/etc.)";
            return false;
        }

        _activeCategoryTab = tab;
        _activeCategoryTgType = Get(cat, "TransferableGroupType") as string;
        var multi = Get(hair, "MultiCustomItemSavingModelNonBaseHair");
        if (!TryInvoke(_editRootVm, "MoveToHairDesignEditor", out _, out var err, multi, _activeCategoryTgType))
        {
            error = $"open_hair_design: failed to open Hair Design Editor: {err}";
            return false;
        }
        return true;
    }

    public static void BeginCloseArm(string mode)
    {
        _lastSaveNotices.Clear();
        _armedCloseSaveType = mode switch
        {
            "save" => 1,        // Overwrite
            "save_as_new" => 0, // NewItem
            _ => 2,             // NoSave
        };
        _armedCloseNotice = true;
    }

    public static void EndCloseArm()
    {
        _armedCloseSaveType = -1;
        _armedCloseNotice = false;
    }

    public static bool TriggerClose(out string error)
    {
        error = null;
        var screen = _hairDesignScreenVm;
        if (screen == null) { error = "close_hair_design: screen VM not captured"; return false; }
        if (TryInvoke(screen, "Exit", out _, out _, true, null)) return true;
        if (TryInvoke(screen, "PopScreen", out _, out error)) return true;
        return false;
    }

    // ---- Groups & parameters ----

    public static List<object> ListGroups(out bool hasSelection)
    {
        var list = new List<object>();
        var vm = DesignVm();
        var sel = vm != null ? Get(vm, "SelectedItem") : null;
        hasSelection = sel != null;
        if (vm == null) return list;

        int i = 0;
        foreach (var g in Enumerate(Get(vm, "HairGroups")))
        {
            var tn = TypeName(g) ?? "";
            bool isBrush = tn.Contains("Brush", StringComparison.OrdinalIgnoreCase);
            var children = Enumerate(Get(g, "Children")).ToList();
            list.Add(new Dictionary<string, object>
            {
                ["index"] = i++,
                ["name"] = Get(g, "TranslatedDisplayName") as string,
                ["kind"] = isBrush ? "brush" : "procedural",
                ["visible"] = Get(g, "IsVisible") is bool v && v,
                ["editable"] = Get(g, "IsEditable") is bool e && e,
                ["strand_count"] = children.Count,
                ["selected"] = sel != null && SameNative(g, sel),
            });
        }
        return list;
    }

    public static bool ResolveGroup(string selector, out object node, out int index, out string error)
    {
        node = null; index = -1; error = null;
        var vm = DesignVm();
        var groups = Enumerate(Get(vm, "HairGroups")).ToList();
        if (groups.Count == 0) { error = "hair design: no hair groups in current category"; return false; }
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
        {
            if (idx < 0 || idx >= groups.Count) { error = $"hair design: group index {idx} out of range (0..{groups.Count - 1})"; return false; }
            node = groups[idx]; index = idx; return true;
        }
        var matches = new List<(object g, int i)>();
        for (int i = 0; i < groups.Count; i++)
        {
            var name = Get(groups[i], "TranslatedDisplayName") as string;
            if (string.Equals(name, selector, StringComparison.OrdinalIgnoreCase))
                matches.Add((groups[i], i));
        }
        if (matches.Count == 0) { error = $"hair design: unknown group '{selector}' (call hair_groups() for valid names)"; return false; }
        if (matches.Count > 1) { error = $"hair design: ambiguous group name '{selector}' ({matches.Count} matches; use index)"; return false; }
        node = matches[0].g; index = matches[0].i; return true;
    }

    public static void SelectGroup(object groupNode)
    {
        var vm = DesignVm();
        if (vm != null) Set(vm, "SelectedItem", groupNode);
    }

    public static List<ParamEntry> BuildGroupParams(object designVm)
    {
        var list = new List<ParamEntry>();
        var prop = Get(designVm, "Property");
        if (prop == null) return list;

        var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var raw = new List<ParamEntry>();

        foreach (var grp in Enumerate(Get(prop, "Groups")))
        {
            var header = Get(grp, "TranslatedHeader") as string ?? "Parameters";
            foreach (var p in Enumerate(Get(grp, "ParameterItems")))
            {
                if (p == null) continue;
                var tn = TypeName(p) ?? "";
                var label = Get(p, "TranslatedDisplayName") as string ?? TryGetLabel(p) ?? "";
                bool isOverriding = tn.Contains("Overriding", StringComparison.Ordinal);

                ParamEntry entry = null;
                if (tn.Contains("MaterialParameterViewModel", StringComparison.Ordinal))
                {
                    var mats = new List<object>();
                    int mi = 0;
                    foreach (var mn in Enumerate(Get(p, "MaterialNodes")))
                        mats.Add(new Dictionary<string, object>
                        {
                            ["index"] = mi++,
                            ["name"] = Get(mn, "TranslatedDisplayName") as string,
                            ["colors"] = ReadMaterialColors(mn),
                        });
                    var selMat = Get(p, "SelectedMaterial");
                    entry = new ParamEntry
                    {
                        Group = header,
                        Label = label,
                        Kind = "material",
                        Target = p,
                        Value = selMat != null ? Get(selMat, "TranslatedDisplayName") as string : null,
                        IsOverriding = isOverriding,
                        Options = mats,
                    };
                }
                else if (tn.Contains("EnumParameterViewModel", StringComparison.Ordinal) ||
                         tn.Contains("CrossSectionParameterViewModel", StringComparison.Ordinal))
                {
                    var opts = new List<object>();
                    int oi = 0;
                    foreach (var it in Enumerate(Get(p, "Items")))
                        opts.Add(new Dictionary<string, object>
                        {
                            ["index"] = oi++,
                            ["name"] = Get(it, "TranslatedDisplayName") as string ?? SafeStr(Get(it, "enumValue")),
                        });
                    entry = new ParamEntry
                    {
                        Group = header,
                        Label = label,
                        Kind = "enum",
                        Target = p,
                        Value = Get(p, "Index"),
                        IsOverriding = isOverriding,
                        Options = opts,
                    };
                }
                else if (tn.Contains("IntParameterViewModel", StringComparison.Ordinal))
                {
                    entry = new ParamEntry
                    {
                        Group = header,
                        Label = label,
                        Kind = "int",
                        Target = p,
                        Value = Get(p, "Value"),
                        Min = Get(p, "MinValue"),
                        Max = Get(p, "MaxValue"),
                        IsOverriding = isOverriding,
                    };
                }
                else if (tn.Contains("FloatParameterViewModel", StringComparison.Ordinal))
                {
                    entry = new ParamEntry
                    {
                        Group = header,
                        Label = label,
                        Kind = "float",
                        Target = p,
                        Value = Get(p, "Value"),
                        Min = Get(p, "MinValue"),
                        Max = Get(p, "MaxValue"),
                        IsOverriding = isOverriding,
                    };
                }

                if (entry == null) continue;
                var basePath = $"{header}/{label}";
                entry.Path = basePath;
                totals[basePath] = totals.TryGetValue(basePath, out var c) ? c + 1 : 1;
                raw.Add(entry);
            }
        }

        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < raw.Count; i++)
        {
            var e = raw[i];
            e.Index = i;
            if (totals[e.Path] > 1)
            {
                int n = seen.TryGetValue(e.Path, out var c0) ? c0 + 1 : 1;
                seen[e.Path] = n;
                e.Path = $"{e.Path} #{n}";
            }
            list.Add(e);
        }
        return list;
    }

    public static List<object> SerializeParams(List<ParamEntry> list)
    {
        var outList = new List<object>(list.Count);
        foreach (var p in list)
        {
            var d = new Dictionary<string, object>
            {
                ["index"] = p.Index,
                ["group"] = p.Group,
                ["label"] = p.Label,
                ["path"] = p.Path,
                ["kind"] = p.Kind,
                ["value"] = p.Kind == "float" ? ParamCodecCore.SafeNum(p.Value) : p.Value,
            };
            if (p.Min != null) d["min"] = ParamCodecCore.SafeNum(p.Min);
            if (p.Max != null) d["max"] = ParamCodecCore.SafeNum(p.Max);
            if (p.IsOverriding) d["overriding"] = true;
            if (p.Options != null) d["options"] = p.Options;
            outList.Add(d);
        }
        return outList;
    }

    public static bool ResolveParam(List<ParamEntry> list, string sel, out ParamEntry entry, out string error)
    {
        entry = null; error = null;
        if (int.TryParse(sel, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
        {
            if (idx < 0 || idx >= list.Count) { error = $"index {idx} out of range (0..{list.Count - 1})"; return false; }
            entry = list[idx];
            return true;
        }
        var matches = list.Where(p =>
            string.Equals(p.Path, sel, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Label, sel, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) { error = $"no hair group parameter '{sel}'"; return false; }
        if (matches.Count > 1) { error = $"ambiguous hair group parameter '{sel}' ({matches.Count} matches; use path or index)"; return false; }
        entry = matches[0];
        return true;
    }

    public static object FindMaterialParam(object designVm)
    {
        var prop = Get(designVm, "Property");
        foreach (var grp in Enumerate(Get(prop, "Groups")))
            foreach (var p in Enumerate(Get(grp, "ParameterItems")))
                if ((TypeName(p) ?? "").Contains("MaterialParameterViewModel", StringComparison.Ordinal))
                    return p;
        return null;
    }

    private static List<object> ReadMaterialColors(object node)
    {
        var colors = new List<object>();
        WalkMaterialColors(node, colors, write: false, default);
        return colors;
    }

    public static int SetMaterialColor(object matParamVm, Color color, out string error)
    {
        error = null;
        var selMat = Get(matParamVm, "SelectedMaterial");
        if (selMat == null) { error = "hair_group_action: no SelectedMaterial on group"; return 0; }
        var dummy = new List<object>();
        int changed = WalkMaterialColors(selMat, dummy, write: true, color);
        if (changed == 0) error = "hair_group_action: no own MaterialColorNodeViewModel found on selected material";
        return changed;
    }

    private static int WalkMaterialColors(object node, List<object> outList, bool write, Color color)
    {
        if (node == null) return 0;
        int changed = 0;
        var tn = TypeName(node) ?? "";
        if (tn.EndsWith("MaterialColorNodeViewModel", StringComparison.Ordinal))
        {
            if (write)
            {
                if (Set(node, "MaterialColor", color)) changed++;
            }
            else
            {
                outList.Add(new Dictionary<string, object>
                {
                    ["name"] = Get(node, "TranslatedDisplayName") as string,
                    ["color"] = ParamCodec.Hex(Get(node, "MaterialColor")),
                });
            }
        }
        foreach (var ch in Enumerate(Get(node, "Children")))
            changed += WalkMaterialColors(ch, outList, write, color);
        return changed;
    }

    public static bool RenameGroup(object groupNode, string newName, out string error)
    {
        error = null;
        var path = Get(groupNode, "HairGroupPath");
        var ctx = Context();
        if (path == null || ctx == null) { error = "hair design: cannot rename group (path or context missing)"; return false; }
        var cmdType = FindType("VRoidCore.Editing.History.Command.SetHairGroupNameCommand");
        if (!TryNewObj(cmdType, out var cmd, out error, path, newName)) return false;
        return ExecuteSyncCommand(ctx, cmd, out error);
    }
}
