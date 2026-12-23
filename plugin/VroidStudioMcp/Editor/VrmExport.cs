using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using static VroidStudioMcp.Interop;
using static VroidStudioMcp.VroidState;

namespace VroidStudioMcp;

/// <summary>
/// Dialog-free VRM 1.0 / 0.x export through VRoid Studio 2.14.0's own export pipeline.
/// Uses <c>EditRootScreen.ViewModel.EnterToVRMExport()</c>, waits for
/// <c>obsoleteLegacyPhotoBoothViewModel</c>'s preview avatar (<c>UmaGameObject</c>), applies any
/// requested <c>ExportSettings</c> and meta overrides, calls the 3-argument path overload
/// <c>OnVRM1SettingChanged</c>/<c>OnVRMSettingChanged</c>, polls the returned completion source, and
/// pops back to the editor via <c>VRMExportScreen.ViewModel.PopScreen()</c>.
/// </summary>
public static class VrmExport
{
    private const BindingFlags BF = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

    public static string LastError { get; private set; }

    public static object PhotoBooth()
    {
        if (_editRootVm == null) return null;
        var pb = Get(_editRootVm, "obsoleteLegacyPhotoBoothViewModel");
        return pb == null ? null : RealObj(pb);
    }

    public static bool PreviewReady(object pb)
    {
        if (pb == null) return false;
        var uma = Get(pb, "UmaGameObject") ?? Get(pb, "_umaGameObject");
        bool blocking = Get(pb, "_isBlockingUpdateExportPreview") is bool b && b;
        return uma != null && !blocking;
    }

    public static string DescribePreview(object pb)
    {
        if (pb == null) return "photobooth=null";
        var uma = Get(pb, "UmaGameObject") ?? Get(pb, "_umaGameObject");
        return $"type={TypeName(pb)} uma={(uma == null ? "null" : SafeStr(Get(uma, "name")))} " +
               $"blocking={Get(pb, "_isBlockingUpdateExportPreview")} active={Get(pb, "IsActive")} " +
               $"selectedMode={Get(pb, "IsSelectedMode")}";
    }

    public static bool EnterExportScreen()
    {
        if (_editRootVm == null) { LastError = "export_vrm: edit root not captured"; return false; }
        _vrmExportVm = null;
        if (!TryInvoke(_editRootVm, "EnterToVRMExport", out _, out var err))
        {
            LastError = $"export_vrm: failed to enter export screen: {err}";
            return false;
        }
        return true;
    }

    public static void LeaveExportScreen()
    {
        var vm = _vrmExportVm;
        _vrmExportVm = null;
        if (vm != null) Invoke(vm, "PopScreen");
    }

    /// <summary>Apply any explicitly requested ExportSettings / MeshReduction / HairBoneReduction
    /// overrides. Returns true if at least one setting was mutated.</summary>
    public static bool ApplySettings(object pb, VrmExportOptions opts, out string error)
    {
        error = null;
        if (!opts.HasOptimizationOverrides) return false;
        var settings = Get(pb, "ExportSettings");
        if (settings == null) { error = "export_vrm: PhotoBooth ExportSettings not available"; return false; }

        bool changed = false;
        if (opts.MaterialReduction != null)
        {
            if (!TrySetEnum(settings, "SetMaterialReductionMode", "VRoidStudio.PhotoBooth.MaterialReductionMode", opts.MaterialReduction, out error))
                return false;
            changed = true;
        }
        if (opts.HairCombination.HasValue)
        {
            if (!Set(settings, "IsEnableHairCombination", opts.HairCombination.Value))
            { error = "export_vrm: failed to set IsEnableHairCombination"; return false; }
            changed = true;
        }
        if (opts.TextureCompression != null)
        {
            if (!TrySelectDropdownItem(settings, "TextureCompressionModeItems", "TextureCompressionMode",
                    "TextureCompressionModeIndex", opts.TextureCompression, out error))
                return false;
            changed = true;
        }
        if (opts.AtlasResolution != null)
        {
            if (!TrySelectDropdownItem(settings, "AtlasResolutionItems", "AtlasResolution",
                    "AtlasResolutionIndex", opts.AtlasResolution, out error))
                return false;
            changed = true;
        }

        var meshRed = Get(settings, "MeshReduction");
        if (opts.HairSmoothnessRate.HasValue || opts.HairReductionStrength.HasValue ||
            opts.FaceReductionStrength.HasValue || opts.BodyReductionStrength.HasValue ||
            opts.ClothingReductionStrength.HasValue || opts.HairCrossSection.HasValue ||
            opts.MeshErasure.HasValue || opts.DisableSpringBones.HasValue)
        {
            if (meshRed == null) { error = "export_vrm: ExportSettings.MeshReduction not available"; return false; }
            if (opts.HairSmoothnessRate.HasValue) { Set(meshRed, "HairSmoothnessRate", opts.HairSmoothnessRate.Value); changed = true; }
            if (opts.HairReductionStrength.HasValue) { Set(meshRed, "HairReductionStrength", opts.HairReductionStrength.Value); changed = true; }
            if (opts.FaceReductionStrength.HasValue) { Set(meshRed, "FaceReductionStrength", opts.FaceReductionStrength.Value); changed = true; }
            if (opts.BodyReductionStrength.HasValue) { Set(meshRed, "BodyReductionStrength", opts.BodyReductionStrength.Value); changed = true; }
            if (opts.ClothingReductionStrength.HasValue) { Set(meshRed, "ClothingReductionStrength", opts.ClothingReductionStrength.Value); changed = true; }
            if (opts.HairCrossSection.HasValue) { Set(meshRed, "HairCrossSection", opts.HairCrossSection.Value); changed = true; }
            if (opts.MeshErasure.HasValue) { Set(meshRed, "MeshErasure", opts.MeshErasure.Value); changed = true; }
            if (opts.DisableSpringBones.HasValue) { Set(meshRed, "DisableSpringBones", opts.DisableSpringBones.Value); changed = true; }
        }

        if (opts.HairBoneReductionStrength.HasValue)
        {
            var hbr = Get(settings, "hairBoneReduction");
            if (hbr == null) { error = "export_vrm: ExportSettings.hairBoneReduction not available"; return false; }
            Set(hbr, "HairReductionStrength", opts.HairBoneReductionStrength.Value);
            changed = true;
        }
        return changed;
    }

    private static bool TrySetEnum(object target, string method, string enumTypeName, string valueName, out string error)
    {
        error = null;
        var enumType = FindType(enumTypeName);
        if (enumType == null) { error = $"export_vrm: enum '{enumTypeName}' not found"; return false; }
        object enumVal;
        try { enumVal = Enum.Parse(enumType, valueName, ignoreCase: true); }
        catch { error = $"export_vrm: invalid {enumType.Name} value '{valueName}'"; return false; }
        if (!TryInvoke(target, method, out _, out var invErr, enumVal))
        { error = $"export_vrm: {method} failed: {invErr}"; return false; }
        return true;
    }

    private static bool TrySelectDropdownItem(object settings, string itemsProp, string itemValueProp,
                                              string indexProp, string targetName, out string error)
    {
        error = null;
        var items = Enumerate(Get(settings, itemsProp)).ToList();
        for (int i = 0; i < items.Count; i++)
        {
            var val = SafeStr(Get(items[i], itemValueProp));
            if (string.Equals(val, targetName, StringComparison.OrdinalIgnoreCase))
            {
                if (!Set(settings, indexProp, i))
                { error = $"export_vrm: failed to set {indexProp}={i}"; return false; }
                return true;
            }
        }
        error = $"export_vrm: value '{targetName}' not found in {itemsProp}";
        return false;
    }

    public static object BuildMeta(object pb, VrmExportOptions opts)
    {
        LastError = null;
        var settings = Get(pb, "ExportSettings");
        bool vrm1 = opts.IsVrm1;
        object meta = vrm1 ? Get(settings, "VRM10MetaData") : Get(settings, "VRM0MetaData");
        meta ??= NewIl2Cpp(vrm1 ? "UniVRM10.VRM10ObjectMeta" : "VRM.glTF_VRM_Meta");
        if (meta == null) { LastError = "export_vrm: cannot create VRM meta object"; return null; }
        meta = RealObj(meta);

        if (vrm1)
        {
            if (opts.Title != null || IsBlank(Get(meta, "Name")))
                Set(meta, "Name", string.IsNullOrWhiteSpace(opts.Title) ? "VRoid" : opts.Title);
            if (opts.Version != null || IsBlank(Get(meta, "Version")))
                Set(meta, "Version", string.IsNullOrWhiteSpace(opts.Version) ? "1.0" : opts.Version);

            var existingAuthors = Get(meta, "Authors");
            bool noAuthor = true;
            foreach (var a in Enumerate(existingAuthors))
                if (a is string s && !string.IsNullOrWhiteSpace(s)) { noAuthor = false; break; }
            if ((opts.Authors != null && opts.Authors.Count > 0) || noAuthor)
            {
                var list = new Il2CppSystem.Collections.Generic.List<string>();
                if (opts.Authors != null && opts.Authors.Count > 0)
                    foreach (var a in opts.Authors) list.Add(a);
                else
                    list.Add("vroid-studio-mcp");
                Set(meta, "Authors", list);
            }

            if (opts.Copyright != null) Set(meta, "CopyrightInformation", opts.Copyright);
            if (opts.Contact != null) Set(meta, "ContactInformation", opts.Contact);
            if (opts.ThirdPartyLicenses != null) Set(meta, "ThirdPartyLicenses", opts.ThirdPartyLicenses);
            if (opts.References != null)
            {
                var refs = new Il2CppSystem.Collections.Generic.List<string>();
                foreach (var r in opts.References) refs.Add(r);
                Set(meta, "References", refs);
            }
            if (opts.AvatarPermission != null)
                SetEnumProp(meta, "AvatarPermission", "UniGLTF.Extensions.VRMC_vrm.AvatarPermissionType", opts.AvatarPermission);
            if (opts.CommercialUsage != null)
                SetEnumProp(meta, "CommercialUsage", "UniGLTF.Extensions.VRMC_vrm.CommercialUsageType", opts.CommercialUsage);
            if (opts.ViolentUsage.HasValue) Set(meta, "ViolentUsage", opts.ViolentUsage.Value);
            if (opts.SexualUsage.HasValue) Set(meta, "SexualUsage", opts.SexualUsage.Value);
            if (opts.PoliticalOrReligiousUsage.HasValue) Set(meta, "PoliticalOrReligiousUsage", opts.PoliticalOrReligiousUsage.Value);
            if (opts.AntisocialOrHateUsage.HasValue) Set(meta, "AntisocialOrHateUsage", opts.AntisocialOrHateUsage.Value);
            if (opts.CreditNotation != null)
                SetEnumProp(meta, "CreditNotation", "UniGLTF.Extensions.VRMC_vrm.CreditNotationType", opts.CreditNotation);
            if (opts.Redistribution.HasValue) Set(meta, "Redistribution", opts.Redistribution.Value);
            if (opts.Modification != null)
                SetEnumProp(meta, "Modification", "UniGLTF.Extensions.VRMC_vrm.ModificationType", opts.Modification);
            if (opts.OtherLicenseUrl != null) Set(meta, "OtherLicenseUrl", opts.OtherLicenseUrl);
        }
        else
        {
            if (opts.Title != null || IsBlank(Get(meta, "title")))
                Set(meta, "title", string.IsNullOrWhiteSpace(opts.Title) ? "VRoid" : opts.Title);
            if (opts.Version != null || IsBlank(Get(meta, "version")))
                Set(meta, "version", string.IsNullOrWhiteSpace(opts.Version) ? "1.0" : opts.Version);
            if ((opts.Authors != null && opts.Authors.Count > 0) || IsBlank(Get(meta, "author")))
                Set(meta, "author", opts.Authors != null && opts.Authors.Count > 0 ? string.Join(", ", opts.Authors) : "vroid-studio-mcp");
            if (opts.Contact != null) Set(meta, "contactInformation", opts.Contact);
            if (opts.References != null && opts.References.Count > 0) Set(meta, "reference", opts.References[0]);
            if (opts.AvatarPermission != null)
                SetEnumProp(meta, "allowedUser", "VRM.AllowedUser", opts.AvatarPermission);
            if (opts.CommercialUsage != null)
                SetEnumProp(meta, "commercialUssage", "VRM.UssageLicense", opts.CommercialUsage);
            if (opts.ViolentUsage.HasValue)
                SetEnumProp(meta, "violentUssage", "VRM.UssageLicense", opts.ViolentUsage.Value ? "Allow" : "Disallow");
            if (opts.SexualUsage.HasValue)
                SetEnumProp(meta, "sexualUssage", "VRM.UssageLicense", opts.SexualUsage.Value ? "Allow" : "Disallow");
            if (opts.LicenseType != null)
                SetEnumProp(meta, "licenseType", "VRM.LicenseType", opts.LicenseType);
            if (opts.OtherLicenseUrl != null) Set(meta, "otherLicenseUrl", opts.OtherLicenseUrl);
            if (opts.OtherPermissionUrl != null) Set(meta, "otherPermissionUrl", opts.OtherPermissionUrl);
        }
        return meta;
    }

    private static void SetEnumProp(object target, string prop, string enumTypeName, string valueName)
    {
        var enumType = FindType(enumTypeName);
        if (enumType == null) return;
        try { Set(target, prop, Enum.Parse(enumType, valueName, ignoreCase: true)); }
        catch { }
    }

    private static object NewIl2Cpp(string typeName)
    {
        var t = FindType(typeName);
        return t == null ? null : Activator.CreateInstance(t);
    }

    private static bool IsBlank(object s) => s is not string str || string.IsNullOrWhiteSpace(str);

    public static object Start(object pb, bool vrm1, object meta, string winPath)
    {
        LastError = null;
        var method = vrm1 ? "OnVRM1SettingChanged" : "OnVRMSettingChanged";
        var m = pb.GetType().GetMethods(BF).FirstOrDefault(x => x.Name == method && x.GetParameters().Length == 3);
        if (m == null) { LastError = $"export_vrm: {method}(meta, path, tcs) not found"; return null; }
        object tcs;
        try { tcs = Activator.CreateInstance(m.GetParameters()[2].ParameterType); }
        catch (Exception e) { LastError = $"export_vrm: cannot create completion source: {e.Message}"; return null; }
        try { m.Invoke(pb, new[] { meta, winPath, tcs }); }
        catch (Exception e) { LastError = $"export_vrm: failed to start: {(e.InnerException ?? e).Message}"; return null; }
        return tcs;
    }

    /// <summary>null while running, otherwise the exporter's success flag.</summary>
    public static bool? Poll(object tcs)
    {
        var task = Get(tcs, "Task");
        if (task == null) return null;
        if (!(Get(task, "IsCompleted") is bool done && done)) return null;
        if (Get(task, "IsCanceled") is bool c && c) return false;
        if (Get(task, "IsFaulted") is bool f && f) return false;
        return Get(task, "Result") is bool ok && ok;
    }

    public static Dictionary<string, object> SettingsSummary(object pb)
    {
        var s = Get(pb, "ExportSettings");
        if (s == null) return null;
        var d = new Dictionary<string, object>
        {
            ["material_reduction"] = SafeStr(Get(s, "CurrentMaterialReductionMode")),
            ["hair_combination"] = Get(s, "IsEnableHairCombination") is bool h && h,
            ["texture_compression"] = SafeStr(Get(s, "CurrentTextureCompressionMode")),
            ["atlas_resolution"] = SafeStr(Get(s, "CurrentAtlasResolution")),
        };
        var mr = Get(s, "MeshReduction");
        if (mr != null)
        {
            d["hair_smoothness_rate"] = Get(mr, "HairSmoothnessRate");
            d["hair_reduction_strength"] = Get(mr, "HairReductionStrength");
            d["face_reduction_strength"] = Get(mr, "FaceReductionStrength");
            d["body_reduction_strength"] = Get(mr, "BodyReductionStrength");
            d["clothing_reduction_strength"] = Get(mr, "ClothingReductionStrength");
            d["hair_cross_section"] = Get(mr, "HairCrossSection");
            d["mesh_erasure"] = Get(mr, "MeshErasure");
            d["disable_spring_bones"] = Get(mr, "DisableSpringBones");
        }
        var hbr = Get(s, "hairBoneReduction");
        if (hbr != null) d["hair_bone_reduction_strength"] = Get(hbr, "HairReductionStrength");
        return d;
    }

    public static Dictionary<string, object> MetaSummary(object meta, bool vrm1)
    {
        if (meta == null) return null;
        if (vrm1)
        {
            var authors = Enumerate(Get(meta, "Authors")).OfType<string>().ToList();
            var refs = Enumerate(Get(meta, "References")).OfType<string>().ToList();
            return new Dictionary<string, object>
            {
                ["title"] = Get(meta, "Name"),
                ["version"] = Get(meta, "Version"),
                ["authors"] = authors,
                ["copyright"] = Get(meta, "CopyrightInformation"),
                ["contact"] = Get(meta, "ContactInformation"),
                ["references"] = refs,
                ["avatar_permission"] = SafeStr(Get(meta, "AvatarPermission")),
                ["commercial_usage"] = SafeStr(Get(meta, "CommercialUsage")),
                ["violent_usage"] = Get(meta, "ViolentUsage"),
                ["sexual_usage"] = Get(meta, "SexualUsage"),
                ["political_or_religious_usage"] = Get(meta, "PoliticalOrReligiousUsage"),
                ["antisocial_or_hate_usage"] = Get(meta, "AntisocialOrHateUsage"),
                ["credit_notation"] = SafeStr(Get(meta, "CreditNotation")),
                ["allow_redistribution"] = Get(meta, "Redistribution"),
                ["modification"] = SafeStr(Get(meta, "Modification")),
                ["other_license_url"] = Get(meta, "OtherLicenseUrl"),
            };
        }
        return new Dictionary<string, object>
        {
            ["title"] = Get(meta, "title"),
            ["version"] = Get(meta, "version"),
            ["author"] = Get(meta, "author"),
            ["contact"] = Get(meta, "contactInformation"),
            ["reference"] = Get(meta, "reference"),
            ["allowed_user"] = SafeStr(Get(meta, "allowedUser")),
            ["commercial_usage"] = SafeStr(Get(meta, "commercialUssage")),
            ["violent_usage"] = SafeStr(Get(meta, "violentUssage")),
            ["sexual_usage"] = SafeStr(Get(meta, "sexualUssage")),
            ["license_type"] = SafeStr(Get(meta, "licenseType")),
            ["other_license_url"] = Get(meta, "otherLicenseUrl"),
            ["other_permission_url"] = Get(meta, "otherPermissionUrl"),
        };
    }

    public static long FileSize(string winPath)
    {
        try { return File.Exists(winPath) ? new FileInfo(winPath).Length : -1; }
        catch { return -1; }
    }
}
