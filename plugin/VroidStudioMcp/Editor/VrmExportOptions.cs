using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace VroidStudioMcp;

/// <summary>Pure-C# options parser and validator for <c>export_vrm</c> (unit-testable offline).
/// Unset metadata/optimization fields remain null so VRoid Studio's stored defaults are preserved.</summary>
public sealed class VrmExportOptions
{
    public const string Extension = ".vrm";

    public string Path { get; set; }
    public string Format { get; set; } = "vrm1"; // vrm1 | vrm0
    public bool IsVrm1 => Format == "vrm1";
    public bool Overwrite { get; set; }

    // Core metadata
    public string Title { get; set; }
    public List<string> Authors { get; set; }
    public string Version { get; set; }
    public string Contact { get; set; }
    public List<string> References { get; set; }
    public string Copyright { get; set; }
    public string ThirdPartyLicenses { get; set; }

    // License / permission metadata
    public string AvatarPermission { get; set; }          // VRM1: onlyAuthor|onlySeparatelyLicensedPerson|everyone; VRM0: OnlyAuthor|ExplicitlyLicensedPerson|Everyone
    public string CommercialUsage { get; set; }           // VRM1: personalNonProfit|personalProfit|corporation; VRM0: Disallow|Allow
    public bool? ViolentUsage { get; set; }
    public bool? SexualUsage { get; set; }
    public bool? PoliticalOrReligiousUsage { get; set; }  // VRM1 only
    public bool? AntisocialOrHateUsage { get; set; }      // VRM1 only
    public string CreditNotation { get; set; }            // VRM1: required|unnecessary
    public bool? Redistribution { get; set; }             // VRM1 only
    public string Modification { get; set; }              // VRM1: prohibited|allowModification|allowModificationRedistribution
    public string LicenseType { get; set; }               // VRM0 only
    public string OtherLicenseUrl { get; set; }
    public string OtherPermissionUrl { get; set; }        // VRM0 only

    // ExportSettings / MeshReduction / HairBoneReduction overrides
    public string MaterialReduction { get; set; }         // None|Low|Medium|High
    public bool? HairCombination { get; set; }
    public string TextureCompression { get; set; }        // Original|Shrinked
    public string AtlasResolution { get; set; }           // Resolution_4K|Resolution_2K (also accepts 4K|2K)
    public int? HairSmoothnessRate { get; set; }
    public int? HairReductionStrength { get; set; }
    public int? FaceReductionStrength { get; set; }
    public int? BodyReductionStrength { get; set; }
    public int? ClothingReductionStrength { get; set; }
    public int? HairBoneReductionStrength { get; set; }
    public bool? HairCrossSection { get; set; }
    public bool? MeshErasure { get; set; }
    public bool? DisableSpringBones { get; set; }

    public bool HasOptimizationOverrides =>
        MaterialReduction != null || HairCombination != null || TextureCompression != null ||
        AtlasResolution != null || HairSmoothnessRate != null || HairReductionStrength != null ||
        FaceReductionStrength != null || BodyReductionStrength != null || ClothingReductionStrength != null ||
        HairBoneReductionStrength != null || HairCrossSection != null || MeshErasure != null ||
        DisableSpringBones != null;

    private static readonly string[] Vrm1Permissions = { "onlyAuthor", "onlySeparatelyLicensedPerson", "everyone" };
    private static readonly string[] Vrm0Permissions = { "OnlyAuthor", "ExplicitlyLicensedPerson", "Everyone" };
    private static readonly string[] Vrm1Commercial = { "personalNonProfit", "personalProfit", "corporation" };
    private static readonly string[] Vrm1Credit = { "required", "unnecessary" };
    private static readonly string[] Vrm1Modification = { "prohibited", "allowModification", "allowModificationRedistribution" };
    private static readonly string[] Vrm0Licenses =
    {
        "Redistribution_Prohibited", "CC0", "CC_BY", "CC_BY_NC", "CC_BY_SA",
        "CC_BY_NC_SA", "CC_BY_ND", "CC_BY_NC_ND", "Other",
    };
    private static readonly string[] MaterialReductionModes = { "None", "Low", "Medium", "High" };
    private static readonly string[] TextureCompressionModes = { "Original", "Shrinked" };

    public static string NormalizeExportPath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return rawPath;
        var p = rawPath.Trim();
        return System.IO.Path.HasExtension(p) ? p : p + Extension;
    }

    public static bool TryParseFromJson(string rawPath, string optionsJson, out VrmExportOptions opts, out string error)
    {
        opts = new VrmExportOptions();
        error = null;

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            error = "export_vrm: 'path' is required";
            return false;
        }
        opts.Path = NormalizeExportPath(rawPath);
        if (!string.Equals(System.IO.Path.GetExtension(opts.Path), Extension, StringComparison.OrdinalIgnoreCase))
        {
            error = $"export_vrm: path must end with {Extension} (got '{opts.Path}')";
            return false;
        }

        if (string.IsNullOrWhiteSpace(optionsJson)) return true;

        JsonDocument doc;
        try { doc = JsonDocument.Parse(optionsJson); }
        catch (JsonException e) { error = $"export_vrm: invalid options JSON: {e.Message}"; return false; }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "export_vrm: options must be a JSON object";
                return false;
            }

            foreach (var prop in root.EnumerateObject())
            {
                var k = prop.Name;
                var v = prop.Value;
                if (v.ValueKind == JsonValueKind.Null) continue;

                switch (k)
                {
                    case "path":
                        break;
                    case "format":
                        if (!TryChoice(v, k, out var fmt, out error, "vrm1", "vrm0", "1.0", "0.x", "0.0")) return false;
                        opts.Format = fmt is "vrm0" or "0.x" or "0.0" ? "vrm0" : "vrm1";
                        break;
                    case "overwrite":
                        if (!TryBool(v, k, out var ow, out error)) return false;
                        opts.Overwrite = ow;
                        break;
                    case "title":
                    case "name":
                        if (!TryString(v, k, out var title, out error)) return false;
                        opts.Title = title;
                        break;
                    case "author":
                        if (!TryString(v, k, out var author, out error)) return false;
                        if (!string.IsNullOrWhiteSpace(author)) opts.Authors = new List<string> { author.Trim() };
                        break;
                    case "authors":
                        if (!TryStringList(v, k, out var authors, out error)) return false;
                        opts.Authors = authors;
                        break;
                    case "version":
                        if (!TryString(v, k, out var ver, out error)) return false;
                        opts.Version = ver;
                        break;
                    case "contact":
                        if (!TryString(v, k, out var contact, out error)) return false;
                        opts.Contact = contact;
                        break;
                    case "reference":
                        if (!TryString(v, k, out var reference, out error)) return false;
                        if (!string.IsNullOrWhiteSpace(reference)) opts.References = new List<string> { reference.Trim() };
                        break;
                    case "references":
                        if (!TryStringList(v, k, out var refs, out error)) return false;
                        opts.References = refs;
                        break;
                    case "copyright":
                        if (!TryString(v, k, out var copy, out error)) return false;
                        opts.Copyright = copy;
                        break;
                    case "third_party_licenses":
                        if (!TryString(v, k, out var tpl, out error)) return false;
                        opts.ThirdPartyLicenses = tpl;
                        break;
                    case "avatar_permission":
                    case "allowed_user":
                        if (!TryString(v, k, out var perm, out error)) return false;
                        opts.AvatarPermission = perm;
                        break;
                    case "commercial_usage":
                        if (!TryScalarString(v, k, out var comm, out error)) return false;
                        opts.CommercialUsage = comm;
                        break;
                    case "violent_usage":
                        if (!TryAllowBool(v, k, out var vu, out error)) return false;
                        opts.ViolentUsage = vu;
                        break;
                    case "sexual_usage":
                        if (!TryAllowBool(v, k, out var su, out error)) return false;
                        opts.SexualUsage = su;
                        break;
                    case "political_or_religious_usage":
                        if (!TryBool(v, k, out var pru, out error)) return false;
                        opts.PoliticalOrReligiousUsage = pru;
                        break;
                    case "antisocial_or_hate_usage":
                        if (!TryBool(v, k, out var ahu, out error)) return false;
                        opts.AntisocialOrHateUsage = ahu;
                        break;
                    case "credit_notation":
                        if (!TryChoice(v, k, out var cn, out error, Vrm1Credit)) return false;
                        opts.CreditNotation = cn;
                        break;
                    case "allow_redistribution":
                    case "redistribution":
                        if (!TryBool(v, k, out var redir, out error)) return false;
                        opts.Redistribution = redir;
                        break;
                    case "modification":
                        if (!TryChoice(v, k, out var mod, out error, Vrm1Modification)) return false;
                        opts.Modification = mod;
                        break;
                    case "license_type":
                        if (!TryChoice(v, k, out var lt, out error, Vrm0Licenses)) return false;
                        opts.LicenseType = lt;
                        break;
                    case "other_license_url":
                        if (!TryString(v, k, out var olu, out error)) return false;
                        opts.OtherLicenseUrl = olu;
                        break;
                    case "other_permission_url":
                        if (!TryString(v, k, out var opu, out error)) return false;
                        opts.OtherPermissionUrl = opu;
                        break;
                    case "material_reduction":
                        if (!TryChoice(v, k, out var mr, out error, MaterialReductionModes)) return false;
                        opts.MaterialReduction = mr;
                        break;
                    case "hair_combination":
                        if (!TryBool(v, k, out var hc, out error)) return false;
                        opts.HairCombination = hc;
                        break;
                    case "texture_compression":
                        if (!TryChoice(v, k, out var tc, out error, TextureCompressionModes)) return false;
                        opts.TextureCompression = tc;
                        break;
                    case "atlas_resolution":
                        if (!TryChoice(v, k, out var ar, out error, "Resolution_4K", "Resolution_2K", "4K", "2K")) return false;
                        opts.AtlasResolution = ar is "4K" or "Resolution_4K" ? "Resolution_4K" : "Resolution_2K";
                        break;
                    case "hair_smoothness_rate":
                        if (!TryInt(v, k, out var hsr, out error, 0, 100)) return false;
                        opts.HairSmoothnessRate = hsr;
                        break;
                    case "hair_reduction_strength":
                        if (!TryInt(v, k, out var hrs, out error, 0, 100)) return false;
                        opts.HairReductionStrength = hrs;
                        break;
                    case "face_reduction_strength":
                        if (!TryInt(v, k, out var frs, out error, 0, 100)) return false;
                        opts.FaceReductionStrength = frs;
                        break;
                    case "body_reduction_strength":
                        if (!TryInt(v, k, out var brs, out error, 0, 100)) return false;
                        opts.BodyReductionStrength = brs;
                        break;
                    case "clothing_reduction_strength":
                        if (!TryInt(v, k, out var crs, out error, 0, 100)) return false;
                        opts.ClothingReductionStrength = crs;
                        break;
                    case "hair_bone_reduction_strength":
                        if (!TryInt(v, k, out var hbrs, out error, 0, 100)) return false;
                        opts.HairBoneReductionStrength = hbrs;
                        break;
                    case "hair_cross_section":
                        if (!TryBool(v, k, out var hcs, out error)) return false;
                        opts.HairCrossSection = hcs;
                        break;
                    case "mesh_erasure":
                    case "delete_transparent_meshes":
                        if (!TryBool(v, k, out var me, out error)) return false;
                        opts.MeshErasure = me;
                        break;
                    case "disable_spring_bones":
                        if (!TryBool(v, k, out var dsb, out error)) return false;
                        opts.DisableSpringBones = dsb;
                        break;
                    default:
                        error = $"export_vrm: unknown option '{k}'";
                        return false;
                }
            }
        }

        // Cross-field format validation for permission enums.
        if (opts.AvatarPermission != null)
        {
            if (opts.IsVrm1)
            {
                if (!ArgParse.Choice(opts.AvatarPermission, "avatar_permission", out var idx, out error, Vrm1Permissions))
                {
                    // Accept VRM0 synonym ExplicitlyLicensedPerson cleanly for convenience
                    if (string.Equals(opts.AvatarPermission, "ExplicitlyLicensedPerson", StringComparison.OrdinalIgnoreCase))
                    {
                        opts.AvatarPermission = "onlySeparatelyLicensedPerson";
                        error = null;
                    }
                    else { error = $"export_vrm: {error}"; return false; }
                }
                else opts.AvatarPermission = Vrm1Permissions[idx];
            }
            else
            {
                if (!ArgParse.Choice(opts.AvatarPermission, "allowed_user", out var idx, out error, Vrm0Permissions))
                {
                    if (string.Equals(opts.AvatarPermission, "onlySeparatelyLicensedPerson", StringComparison.OrdinalIgnoreCase))
                    {
                        opts.AvatarPermission = "ExplicitlyLicensedPerson";
                        error = null;
                    }
                    else { error = $"export_vrm: {error}"; return false; }
                }
                else opts.AvatarPermission = Vrm0Permissions[idx];
            }
        }

        if (opts.CommercialUsage != null)
        {
            if (opts.IsVrm1)
            {
                if (!ArgParse.Choice(opts.CommercialUsage, "commercial_usage", out var idx, out error, Vrm1Commercial))
                { error = $"export_vrm: {error}"; return false; }
                opts.CommercialUsage = Vrm1Commercial[idx];
            }
            else
            {
                if (ArgParse.Flag(opts.CommercialUsage, "commercial_usage", out var allow, out _,
                        ("allow", true), ("disallow", false), ("true", true), ("false", false)))
                {
                    opts.CommercialUsage = allow ? "Allow" : "Disallow";
                }
                else
                {
                    error = $"export_vrm: 'commercial_usage' for vrm0 must be Allow|Disallow|true|false (got '{opts.CommercialUsage}')";
                    return false;
                }
            }
        }

        return true;
    }

    private static bool TryString(JsonElement v, string name, out string val, out string error)
    {
        error = null;
        if (v.ValueKind == JsonValueKind.String) { val = v.GetString(); return true; }
        val = null;
        error = $"export_vrm: '{name}' must be a string";
        return false;
    }

    private static bool TryScalarString(JsonElement v, string name, out string val, out string error)
    {
        error = null;
        switch (v.ValueKind)
        {
            case JsonValueKind.String: val = v.GetString(); return true;
            case JsonValueKind.True: val = "true"; return true;
            case JsonValueKind.False: val = "false"; return true;
            default: val = null; error = $"export_vrm: '{name}' must be a string or boolean"; return false;
        }
    }

    private static bool TryStringList(JsonElement v, string name, out List<string> list, out string error)
    {
        error = null;
        list = new List<string>();
        if (v.ValueKind == JsonValueKind.String)
        {
            var s = v.GetString();
            if (!string.IsNullOrWhiteSpace(s)) list.Add(s.Trim());
            return true;
        }
        if (v.ValueKind != JsonValueKind.Array)
        {
            error = $"export_vrm: '{name}' must be a string or array of strings";
            return false;
        }
        foreach (var el in v.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.String)
            {
                error = $"export_vrm: '{name}' elements must be strings";
                return false;
            }
            var s = el.GetString();
            if (!string.IsNullOrWhiteSpace(s)) list.Add(s.Trim());
        }
        return true;
    }

    private static bool TryBool(JsonElement v, string name, out bool val, out string error)
    {
        error = null;
        if (v.ValueKind == JsonValueKind.True) { val = true; return true; }
        if (v.ValueKind == JsonValueKind.False) { val = false; return true; }
        if (v.ValueKind == JsonValueKind.String && ArgParse.Flag(v.GetString(), name, out val, out error, ("true", true), ("false", false)))
            return true;
        val = false;
        error = $"export_vrm: '{name}' must be a boolean (true|false)";
        return false;
    }

    private static bool TryAllowBool(JsonElement v, string name, out bool val, out string error)
    {
        error = null;
        if (v.ValueKind == JsonValueKind.True) { val = true; return true; }
        if (v.ValueKind == JsonValueKind.False) { val = false; return true; }
        if (v.ValueKind == JsonValueKind.String && ArgParse.Flag(v.GetString(), name, out val, out error,
                ("allow", true), ("disallow", false), ("true", true), ("false", false)))
            return true;
        val = false;
        error = $"export_vrm: '{name}' must be true|false|Allow|Disallow";
        return false;
    }

    private static bool TryInt(JsonElement v, string name, out int val, out string error, int min, int max)
    {
        error = null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out val) && val >= min && val <= max)
            return true;
        if (v.ValueKind == JsonValueKind.String && ArgParse.Int(v.GetString(), name, out val, out error, min, max))
            return true;
        val = 0;
        error = $"export_vrm: '{name}' must be an integer in [{min},{max}]";
        return false;
    }

    private static bool TryChoice(JsonElement v, string name, out string canonical, out string error, params string[] choices)
    {
        canonical = null;
        if (v.ValueKind != JsonValueKind.String)
        {
            error = $"export_vrm: '{name}' must be one of {string.Join("|", choices)}";
            return false;
        }
        if (!ArgParse.Choice(v.GetString(), name, out var idx, out error, choices))
        {
            error = $"export_vrm: {error}";
            return false;
        }
        canonical = choices[idx];
        return true;
    }
}
