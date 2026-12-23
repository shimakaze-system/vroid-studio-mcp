using System;
using System.Collections.Generic;
using UnityEngine;
using static VroidStudioMcp.Interop;
using static VroidStudioMcp.VroidState;

namespace VroidStudioMcp;

/// <summary>Live humanoid skeleton, height, and proportion reader backed by VRoidCoreModelUpdater.ModelOrigin / Animator.</summary>
public static class Skeleton
{
    private static readonly HumanBodyBones[] CoreBones =
    {
        HumanBodyBones.Hips,
        HumanBodyBones.Spine,
        HumanBodyBones.Chest,
        HumanBodyBones.UpperChest,
        HumanBodyBones.Neck,
        HumanBodyBones.Head,
        HumanBodyBones.LeftEye,
        HumanBodyBones.RightEye,
        HumanBodyBones.Jaw,
        HumanBodyBones.LeftShoulder,
        HumanBodyBones.LeftUpperArm,
        HumanBodyBones.LeftLowerArm,
        HumanBodyBones.LeftHand,
        HumanBodyBones.RightShoulder,
        HumanBodyBones.RightUpperArm,
        HumanBodyBones.RightLowerArm,
        HumanBodyBones.RightHand,
        HumanBodyBones.LeftUpperLeg,
        HumanBodyBones.LeftLowerLeg,
        HumanBodyBones.LeftFoot,
        HumanBodyBones.LeftToes,
        HumanBodyBones.RightUpperLeg,
        HumanBodyBones.RightLowerLeg,
        HumanBodyBones.RightFoot,
        HumanBodyBones.RightToes,
    };

    public static Transform ModelOrigin()
    {
        try
        {
            if (_modelUpdater != null)
            {
                var origin = Get(_modelUpdater, "ModelOrigin") as Transform;
                if (origin != null) return origin;
                var obj = RealObj(_modelUpdater);
                if (obj is Component c && c.transform != null) return c.transform;
            }
        }
        catch { }
        return null;
    }

    public static Animator FindAnimator(out Transform root, out string source)
    {
        root = null;
        source = null;
        try
        {
            var origin = ModelOrigin();
            if (origin != null)
            {
                var anim = origin.GetComponentInChildren<Animator>(false);
                if (anim != null && anim.isHuman && anim.avatar != null && anim.gameObject.activeInHierarchy)
                {
                    root = origin;
                    source = "ModelOrigin";
                    return anim;
                }
            }
        }
        catch { }

        try
        {
            var animators = UnityEngine.Object.FindObjectsOfType<Animator>();
            if (animators != null)
            {
                foreach (var a in animators)
                {
                    if (a == null || !a.isHuman || a.avatar == null || !a.gameObject.activeInHierarchy) continue;
                    root = a.transform;
                    source = "FindObjectsOfType";
                    return a;
                }
            }
        }
        catch { }
        return null;
    }

    public static bool TryComputeBounds(Transform root, out float floorY, out float headTopY, out int meshCount)
    {
        floorY = 0f;
        headTopY = 0f;
        meshCount = 0;
        if (root == null) return false;
        try
        {
            var renderers = root.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            bool any = false;
            float minY = float.MaxValue;
            float maxY = float.MinValue;
            if (renderers != null)
            {
                foreach (var r in renderers)
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    var b = r.bounds;
                    if (b.size.sqrMagnitude <= 1e-8f) continue;
                    if (b.min.y < minY) minY = b.min.y;
                    if (b.max.y > maxY) maxY = b.max.y;
                    meshCount++;
                    any = true;
                }
            }
            if (!any) return false;
            floorY = minY;
            headTopY = maxY;
            return headTopY > floorY;
        }
        catch { return false; }
    }

    public static bool TryReadHeightCm(out double heightCm)
    {
        heightCm = 0;
        try
        {
            var anim = FindAnimator(out var root, out _);
            if (root != null && TryComputeBounds(root, out var floorY, out var headTopY, out _))
            {
                heightCm = Round2((headTopY - floorY) * 100.0);
                return heightCm > 0;
            }
            if (_modelUpdater != null && TryInvoke(_modelUpdater, "CalculateBodyHeight", out var val, out _) && val != null)
            {
                double h = Convert.ToDouble(val, System.Globalization.CultureInfo.InvariantCulture);
                if (double.IsFinite(h) && h > 0)
                {
                    // VRoidCoreModelUpdater.CalculateBodyHeight returns meters when < 10.
                    heightCm = Round2(h < 10.0 ? h * 100.0 : h);
                    return true;
                }
            }
            if (anim != null)
            {
                var head = anim.GetBoneTransform(HumanBodyBones.Head);
                var lf = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                var rf = anim.GetBoneTransform(HumanBodyBones.RightFoot);
                if (head != null && (lf != null || rf != null))
                {
                    float fy = lf != null && rf != null ? Math.Min(lf.position.y, rf.position.y) : (lf ?? rf).position.y;
                    heightCm = Round2((head.position.y - fy) * 100.0);
                    return heightCm > 0;
                }
            }
        }
        catch { }
        return false;
    }

    public static Dictionary<string, object> Read(string scope, out string error)
    {
        error = null;
        var anim = FindAnimator(out var root, out _);
        if (anim == null)
        {
            error = "bones: active humanoid Animator not found";
            return null;
        }

        bool includeAll = string.Equals(scope, "all", StringComparison.OrdinalIgnoreCase);
        var boneEnum = includeAll
            ? (HumanBodyBones[])Enum.GetValues(typeof(HumanBodyBones))
            : CoreBones;

        var bones = new Dictionary<string, object>();
        var worldPos = new Dictionary<HumanBodyBones, Vector3>();

        foreach (var b in boneEnum)
        {
            if (b == HumanBodyBones.LastBone) continue;
            Transform t = null;
            try { t = anim.GetBoneTransform(b); } catch { }
            if (t == null) continue;
            var p = t.position;
            worldPos[b] = p;
            bones[b.ToString()] = new Dictionary<string, object>
            {
                ["x"] = Round4(p.x),
                ["y"] = Round4(p.y),
                ["z"] = Round4(p.z),
            };
        }

        // Ensure key bones needed for proportions are read even when not duplicated.
        foreach (var b in CoreBones)
        {
            if (worldPos.ContainsKey(b)) continue;
            try
            {
                var t = anim.GetBoneTransform(b);
                if (t != null) worldPos[b] = t.position;
            }
            catch { }
        }

        bool hasBounds = TryComputeBounds(root, out var floorY, out var headTopY, out _);
        if (!hasBounds)
        {
            float fy = 0f;
            if (worldPos.TryGetValue(HumanBodyBones.LeftToes, out var lt) && worldPos.TryGetValue(HumanBodyBones.RightToes, out var rt))
                fy = Math.Min(lt.y, rt.y);
            else if (worldPos.TryGetValue(HumanBodyBones.LeftFoot, out var lf) && worldPos.TryGetValue(HumanBodyBones.RightFoot, out var rf))
                fy = Math.Min(lf.y, rf.y);
            else if (worldPos.TryGetValue(HumanBodyBones.LeftFoot, out var lf1)) fy = lf1.y;
            else if (worldPos.TryGetValue(HumanBodyBones.RightFoot, out var rf1)) fy = rf1.y;
            floorY = fy;
            headTopY = worldPos.TryGetValue(HumanBodyBones.Head, out var hp) ? hp.y : fy;
        }

        double heightCm = Round2((headTopY - floorY) * 100.0);
        if (heightCm <= 0 && TryReadHeightCm(out var fallbackCm))
            heightCm = fallbackCm;

        var proportions = ComputeProportions(worldPos, floorY, headTopY, heightCm);

        return new Dictionary<string, object>
        {
            ["scope"] = includeAll ? "all" : "core",
            ["height_cm"] = heightCm,
            ["floor_y"] = Round4(floorY),
            ["head_top_y"] = Round4(headTopY),
            ["proportions"] = proportions,
            ["bones"] = bones,
        };
    }

    public static Dictionary<string, object> Probe()
    {
        var anim = FindAnimator(out var root, out var source);
        bool hasBounds = TryComputeBounds(root, out var floorY, out var headTopY, out var meshCount);
        object engineHeight = null;
        try
        {
            if (_modelUpdater != null && TryInvoke(_modelUpdater, "CalculateBodyHeight", out var val, out _))
                engineHeight = val;
        }
        catch { }

        int mappedCount = 0;
        if (anim != null)
        {
            foreach (HumanBodyBones b in Enum.GetValues(typeof(HumanBodyBones)))
            {
                if (b == HumanBodyBones.LastBone) continue;
                try { if (anim.GetBoneTransform(b) != null) mappedCount++; } catch { }
            }
        }

        return new Dictionary<string, object>
        {
            ["has_model_updater"] = _modelUpdater != null,
            ["has_model_origin"] = ModelOrigin() != null,
            ["animator_source"] = source,
            ["animator_object"] = anim != null ? anim.gameObject.name : null,
            ["mapped_humanoid_bones"] = mappedCount,
            ["skinned_mesh_renderers"] = meshCount,
            ["has_bounds"] = hasBounds,
            ["floor_y"] = hasBounds ? Round4(floorY) : null,
            ["head_top_y"] = hasBounds ? Round4(headTopY) : null,
            ["engine_body_height"] = engineHeight,
            ["height_cm"] = TryReadHeightCm(out var h) ? h : null,
        };
    }

    private static Dictionary<string, object> ComputeProportions(
        Dictionary<HumanBodyBones, Vector3> pos, float floorY, float headTopY, double heightCm)
    {
        object DistCm(HumanBodyBones a, HumanBodyBones b) =>
            pos.TryGetValue(a, out var pa) && pos.TryGetValue(b, out var pb)
                ? Round2(Vector3.Distance(pa, pb) * 100.0)
                : null;

        object AvgHeightCm(HumanBodyBones a, HumanBodyBones b)
        {
            bool ha = pos.TryGetValue(a, out var pa);
            bool hb = pos.TryGetValue(b, out var pb);
            if (ha && hb) return Round2((((pa.y + pb.y) * 0.5) - floorY) * 100.0);
            if (ha) return Round2((pa.y - floorY) * 100.0);
            if (hb) return Round2((pb.y - floorY) * 100.0);
            return null;
        }

        double? headHeightCm = null;
        if (pos.TryGetValue(HumanBodyBones.Neck, out var neck))
            headHeightCm = Round2((headTopY - neck.y) * 100.0);
        else if (pos.TryGetValue(HumanBodyBones.Head, out var head))
            headHeightCm = Round2((headTopY - head.y) * 100.0);

        double? headToBodyRatio = headHeightCm.HasValue && headHeightCm.Value > 0.01 && heightCm > 0.01
            ? Round2(heightCm / headHeightCm.Value)
            : null;

        double? upperArmCm = AvgPairDistCm(pos,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm);
        double? lowerArmCm = AvgPairDistCm(pos,
            HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
        double? armLengthCm = upperArmCm.HasValue && lowerArmCm.HasValue
            ? Round2(upperArmCm.Value + lowerArmCm.Value)
            : null;

        double? upperLegCm = AvgPairDistCm(pos,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg);
        double? lowerLegCm = AvgPairDistCm(pos,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot);
        double? legLengthCm = upperLegCm.HasValue && lowerLegCm.HasValue
            ? Round2(upperLegCm.Value + lowerLegCm.Value)
            : null;

        return new Dictionary<string, object>
        {
            ["head_height_cm"] = headHeightCm,
            ["head_to_body_ratio"] = headToBodyRatio,
            ["shoulder_width_cm"] = DistCm(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm),
            ["hip_width_cm"] = DistCm(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg),
            ["torso_length_cm"] = DistCm(HumanBodyBones.Hips, HumanBodyBones.Neck),
            ["upper_arm_cm"] = upperArmCm,
            ["lower_arm_cm"] = lowerArmCm,
            ["arm_length_cm"] = armLengthCm,
            ["upper_leg_cm"] = upperLegCm,
            ["lower_leg_cm"] = lowerLegCm,
            ["leg_length_cm"] = legLengthCm,
            ["eye_height_cm"] = AvgHeightCm(HumanBodyBones.LeftEye, HumanBodyBones.RightEye),
            ["shoulder_height_cm"] = AvgHeightCm(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm),
            ["hip_height_cm"] = pos.TryGetValue(HumanBodyBones.Hips, out var hips) ? Round2((hips.y - floorY) * 100.0) : null,
        };
    }

    private static double? AvgPairDistCm(
        Dictionary<HumanBodyBones, Vector3> pos,
        HumanBodyBones l1, HumanBodyBones l2,
        HumanBodyBones r1, HumanBodyBones r2)
    {
        Vector3 pl2 = default, pr2 = default;
        bool hl = pos.TryGetValue(l1, out var pl1) && pos.TryGetValue(l2, out pl2);
        bool hr = pos.TryGetValue(r1, out var pr1) && pos.TryGetValue(r2, out pr2);
        if (hl && hr) return Round2(((Vector3.Distance(pl1, pl2) + Vector3.Distance(pr1, pr2)) * 0.5) * 100.0);
        if (hl) return Round2(Vector3.Distance(pl1, pl2) * 100.0);
        if (hr) return Round2(Vector3.Distance(pr1, pr2) * 100.0);
        return null;
    }

    private static double Round2(double v) => double.IsFinite(v) ? Math.Round(v, 2, MidpointRounding.AwayFromZero) : 0;
    private static double Round4(double v) => double.IsFinite(v) ? Math.Round(v, 4, MidpointRounding.AwayFromZero) : 0;
}
