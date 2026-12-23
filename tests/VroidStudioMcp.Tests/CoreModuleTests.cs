using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.Json;
using Xunit;

namespace VroidStudioMcp.Tests;

public class CoreModuleTests
{
    [Fact]
    public void MiniJson_HandlesNaNInfinityAndChar()
    {
        var json = MiniJson.Serialize(new Dictionary<string, object>
        {
            ["nan"] = double.NaN,
            ["inf"] = double.PositiveInfinity,
            ["ninf"] = double.NegativeInfinity,
            ["fnan"] = float.NaN,
            ["ch"] = 'Z',
            ["esc"] = "a\"b\\c\n",
        }, false);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(JsonValueKind.Null, root.GetProperty("nan").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("inf").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("ninf").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("fnan").ValueKind);
        Assert.Equal("Z", root.GetProperty("ch").GetString());
        Assert.Equal("a\"b\\c\n", root.GetProperty("esc").GetString());
    }

    [Fact]
    public void ArgParse_ValidatesChoiceFlagAndInt()
    {
        Assert.True(ArgParse.Choice("JPEG", "format", out var ci, out _, "png", "jpeg"));
        Assert.Equal(1, ci);
        Assert.False(ArgParse.Choice("webp", "format", out _, out var cerr, "png", "jpeg"));
        Assert.Contains("format", cerr);

        Assert.True(ArgParse.Flag("true", "overwrite", out var bv, out _, ("true", true), ("false", false)));
        Assert.True(bv);
        Assert.False(ArgParse.Flag("maybe", "overwrite", out _, out _, ("true", true), ("false", false)));

        Assert.True(ArgParse.Int("50", "steps", out var iv, out _, 1, 50));
        Assert.Equal(50, iv);
        Assert.False(ArgParse.Int("0", "steps", out _, out _, 1, 50));
        Assert.False(ArgParse.Int("51", "steps", out _, out _, 1, 50));
        Assert.False(ArgParse.Int("1.5", "steps", out _, out _, 1, 50));
    }

    [Fact]
    public void CoroutineDriver_DisposesOnNormalExceptionAndRestart()
    {
        var disposed = new List<string>();
        IEnumerator Inner(string name, bool fail)
        {
            try
            {
                yield return null;
                if (fail) throw new InvalidOperationException("boom");
                yield return null;
            }
            finally { disposed.Add(name); }
        }
        IEnumerator Outer(string name, bool fail)
        {
            try { yield return Inner(name + ".inner", fail); }
            finally { disposed.Add(name + ".outer"); }
        }

        // Normal completion
        var d = new CoroutineDriver();
        d.Start(Outer("ok", false));
        while (d.Running) d.Tick();
        Assert.Null(d.LastError);
        Assert.Equal(new[] { "ok.inner", "ok.outer" }, disposed);

        // Exception inside nested iterator disposes full stack
        disposed.Clear();
        string logged = null;
        CoroutineDriver.ErrorLogger = msg => logged = msg;
        try
        {
            d.Start(Outer("err", true));
            while (d.Running) d.Tick();
        }
        finally { CoroutineDriver.ErrorLogger = null; }
        Assert.NotNull(d.LastError);
        Assert.Contains("boom", d.LastError.Message);
        Assert.Contains("boom", logged);
        Assert.Equal(new[] { "err.inner", "err.outer" }, disposed);

        // Restart disposes in-flight stack
        disposed.Clear();
        d.Start(Outer("old", false));
        d.Tick(); // pushes inner
        d.Tick(); // enters inner try/finally
        d.Start(Outer("new", false));
        Assert.Equal(new[] { "old.inner", "old.outer" }, disposed);
        while (d.Running) d.Tick();
        Assert.Equal(new[] { "old.inner", "old.outer", "new.inner", "new.outer" }, disposed);
    }

    [Fact]
    public void CommandServerParser_HandlesTabsEmptyQuotesEscapesAndIds()
    {
        Assert.Equal("set_param Face Irises \"a\"", CommandServerParser.Clean("\tset_param\tFace\tIrises \"a\"\r\n"));
        var tokens = CommandServerParser.Tokenize("cmd \"\" \"a\\\"b\\\\c\" plain");
        Assert.Equal(new[] { "cmd", "", "a\"b\\c", "plain" }, tokens);

        using var doc = JsonDocument.Parse("{\"i\":42,\"f\":3.5,\"s\":\"abc\",\"n\":null,\"o\":{}}");
        var r = doc.RootElement;
        Assert.Equal(42L, CommandServerParser.ReadId(r.GetProperty("i")));
        Assert.Equal(3.5d, CommandServerParser.ReadId(r.GetProperty("f")));
        Assert.Equal("abc", CommandServerParser.ReadId(r.GetProperty("s")));
        Assert.Null(CommandServerParser.ReadId(r.GetProperty("n")));
        Assert.Null(CommandServerParser.ReadId(r.GetProperty("o")));
        Assert.False(CommandServerParser.TryReadId(r.GetProperty("o"), out _));
        Assert.Empty(CommandServerParser.ReadParams(JsonDocument.Parse("42").RootElement));
    }

    [Fact]
    public void ParamCodecCore_RejectsNonFiniteAndInvalidColors()
    {
        Assert.True(ParamCodecCore.TryParseFinite("-1.25", out var f));
        Assert.Equal(-1.25f, f);
        Assert.False(ParamCodecCore.TryParseFinite("NaN", out _));
        Assert.False(ParamCodecCore.TryParseFinite("Infinity", out _));
        Assert.False(ParamCodecCore.TryParseFinite("-Infinity", out _));

        Assert.True(ParamCodecCore.TryParseColorRgb("#FF8000", out var r, out var g, out var b));
        Assert.Equal("#FF8000", ParamCodecCore.FormatHex(r, g, b));
        Assert.True(ParamCodecCore.TryParseColorRgb("0,0.5,1", out r, out g, out b));
        Assert.Equal("#0080FF", ParamCodecCore.FormatHex(r, g, b));
        Assert.False(ParamCodecCore.TryParseColorRgb("#11223344", out _, out _, out _));
        Assert.False(ParamCodecCore.TryParseColorRgb("1.2,0,0", out _, out _, out _));
        Assert.Null(ParamCodecCore.SafeNum(double.NaN));
    }

    [Fact]
    public void CaptureViewsParser_ResolvesPresetsOptionsAndResize()
    {
        Assert.True(CaptureViewsParser.TryParseViews("turnaround", out var turn, out _));
        Assert.Equal(6, turn.Count);
        Assert.True(CaptureViewsParser.TryParseViews("cardinal", out var card, out _));
        Assert.Equal(4, card.Count);
        Assert.True(CaptureViewsParser.TryParseViews("face_pack", out var face, out _));
        Assert.Equal(4, face.Count);
        Assert.True(CaptureViewsParser.TryParseViews("head_pack", out var head, out _));
        Assert.Equal(4, head.Count);
        Assert.False(CaptureViewsParser.TryParseViews("face:up", out _, out _));
        Assert.False(CaptureViewsParser.TryParseViews(string.Join(",", System.Linq.Enumerable.Repeat("body:front", 13)), out _, out _));

        Assert.True(CaptureViewsParser.TryParseImageOptions("jpg", "75", "512", out var fmt, out var q, out var md, out _));
        Assert.Equal("jpeg", fmt);
        Assert.Equal(75, q);
        Assert.Equal(512, md);
        Assert.Equal("image/jpeg", CaptureViewsParser.MimeType(fmt));
        Assert.Equal(".jpg", CaptureViewsParser.Extension(fmt));
        Assert.False(CaptureViewsParser.TryParseImageOptions("gif", null, null, out _, out _, out _, out _));
        Assert.False(CaptureViewsParser.TryParseImageOptions("png", "101", null, out _, out _, out _, out _));
        Assert.False(CaptureViewsParser.TryParseImageOptions("png", null, "32", out _, out _, out _, out _));

        Assert.Equal((512, 256), CaptureViewsParser.ComputeResize(1024, 512, 512));
        Assert.Equal((400, 300), CaptureViewsParser.ComputeResize(400, 300, 512));
    }

    [Fact]
    public void VrmExportOptions_ParsesDefaultsAliasesAndRejectsInvalid()
    {
        Assert.True(VrmExportOptions.TryParseFromJson("/tmp/avatar", null, out var def, out _));
        Assert.Equal("/tmp/avatar.vrm", def.Path);
        Assert.Equal("vrm1", def.Format);
        Assert.False(def.Overwrite);
        Assert.False(def.HasOptimizationOverrides);

        var json = "{\"format\":\"vrm1\",\"overwrite\":true,\"name\":\"Miko\",\"author\":\"Ada\",\"allow_redistribution\":true," +
                   "\"atlas_resolution\":\"2K\",\"material_reduction\":\"Low\",\"hair_reduction_strength\":40,\"delete_transparent_meshes\":true}";
        Assert.True(VrmExportOptions.TryParseFromJson("/tmp/miko.vrm", json, out var opts, out var err), err);
        Assert.True(opts.Overwrite);
        Assert.Equal("Miko", opts.Title);
        Assert.Equal(new[] { "Ada" }, opts.Authors);
        Assert.True(opts.Redistribution);
        Assert.Equal("Resolution_2K", opts.AtlasResolution);
        Assert.Equal("Low", opts.MaterialReduction);
        Assert.Equal(40, opts.HairReductionStrength);
        Assert.True(opts.MeshErasure);
        Assert.True(opts.HasOptimizationOverrides);

        Assert.False(VrmExportOptions.TryParseFromJson("/tmp/bad.glb", null, out _, out _));
        Assert.False(VrmExportOptions.TryParseFromJson("/tmp/bad.vrm", "{\"hair_reduction_strength\":150}", out _, out _));
        Assert.False(VrmExportOptions.TryParseFromJson("/tmp/bad.vrm", "{\"format\":\"vrm2\"}", out _, out _));
        Assert.False(VrmExportOptions.TryParseFromJson("/tmp/bad.vrm", "{\"unknown_field\":1}", out _, out _));
    }
}
