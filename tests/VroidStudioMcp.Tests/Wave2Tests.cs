using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Xunit;

namespace VroidStudioMcp.Tests;

public class Wave2Tests
{
    // ---------- LookSpec ----------

    [Fact]
    public void LookSpec_Has25ParamsAndResolvesFullAndShortPaths()
    {
        Assert.Equal(25, LookSpec.All.Length);
        Assert.Equal(6, LookSpec.All.Count(p => p.Group == "RimLight"));
        Assert.Equal(7, LookSpec.All.Count(p => p.Group == "Shading"));
        Assert.Equal(4, LookSpec.All.Count(p => p.Group == "Outline"));
        Assert.Equal(4, LookSpec.All.Count(p => p.Group == "EyeMovement"));
        Assert.Equal(4, LookSpec.All.Count(p => p.Group == "Bounce"));

        Assert.True(LookSpec.TryResolve("Look/Shading/Face/ShadingShift", out var full, out _));
        Assert.True(LookSpec.TryResolve("shading/face/shadingshift", out var shortP, out _));
        Assert.Same(full, shortP);

        Assert.True(LookSpec.TryResolve("Bounce/ErrorReduction", out var er, out _));
        Assert.True(er.IsBool);

        Assert.False(LookSpec.TryResolve("Look/Nope/Bar", out _, out var err));
        Assert.Contains("unknown Look parameter", err);
    }

    [Fact]
    public void LookSpec_TryParseWrites_ValidatesTypesAndRejectsInvalid()
    {
        Assert.True(LookSpec.TryParseWrites(
            "{\"Shading/Face/ShadingShift\":0.25,\"RimLight/Hair/Strength\":\"0.5\",\"Bounce/ErrorReduction\":true,\"EyeMovement/HorizontalInner\":1.2}",
            out var writes, out var err));
        Assert.Null(err);
        Assert.Equal(4, writes.Count);
        Assert.Equal(0.25f, writes[0].floatVal);
        Assert.Equal(0.5f, writes[1].floatVal);
        Assert.True(writes[2].boolVal);

        Assert.True(LookSpec.TryParseWrites("{\"Bounce/ErrorReduction\":\"false\"}", out var bw, out _));
        Assert.False(bw[0].boolVal);

        Assert.False(LookSpec.TryParseWrites("{}", out _, out _));
        Assert.False(LookSpec.TryParseWrites("{\"Bounce/ErrorReduction\":1}", out _, out _));
        Assert.False(LookSpec.TryParseWrites("{\"Shading/Face/ShadingShift\":\"NaN\"}", out _, out _));
        Assert.False(LookSpec.TryParseWrites("{\"Shading/Face/ShadingShift\":\"Infinity\"}", out _, out _));
        Assert.False(LookSpec.TryParseWrites("{\"Unknown/Param\":0.1}", out _, out _));
    }

    // ---------- AccessoryOptions ----------

    [Fact]
    public void AccessoryOptions_ParsesScalarAndVec3AndRejectsInvalid()
    {
        Assert.True(AccessoryOptions.TryParseFromJson(
            "{\"bone\":\"Head\",\"position\":[0,1.5,-0.2],\"rotation\":[10,20,30],\"scale\":1.25,\"visible\":true,\"editable\":\"false\",\"values\":{\"Width\":0.5}}",
            out var opts, out var err));
        Assert.Null(err);
        Assert.Equal("Head", opts.Bone);
        Assert.Equal(new[] { 0f, 1.5f, -0.2f }, opts.Position);
        Assert.Equal(new[] { 10f, 20f, 30f }, opts.Rotation);
        Assert.Equal(new[] { 1.25f, 1.25f, 1.25f }, opts.Scale);
        Assert.True(opts.Visible);
        Assert.False(opts.Editable);
        Assert.Single(opts.Values);

        Assert.True(AccessoryOptions.TryParseFromJson("{\"scale\":[1,2,3]}", out var vScale, out _));
        Assert.Equal(new[] { 1f, 2f, 3f }, vScale.Scale);

        Assert.False(AccessoryOptions.TryParseFromJson("{}", out _, out _));
        Assert.False(AccessoryOptions.TryParseFromJson("{\"scale\":0}", out _, out _));
        Assert.False(AccessoryOptions.TryParseFromJson("{\"scale\":-1}", out _, out _));
        Assert.False(AccessoryOptions.TryParseFromJson("{\"scale\":[1,0,1]}", out _, out _));
        Assert.False(AccessoryOptions.TryParseFromJson("{\"position\":[1,2]}", out _, out _));
        Assert.False(AccessoryOptions.TryParseFromJson("{\"accessory\":\"x\",\"visible\":true}", out _, out _));
        Assert.False(AccessoryOptions.TryParseFromJson("{\"bogus\":1}", out _, out _));
    }

    // ---------- PhotoBoothOptions ----------

    [Fact]
    public void PhotoBoothOptions_ParsesPoseNestedEffectsAndRejectsInvalid()
    {
        Assert.True(PhotoBoothOptions.TryParseFromJson(
            "{" +
            "\"pose_mode\":\"manual_pose\"," +
            "\"left_hand_weight\":0.5," +
            "\"background_alpha\":0.75," +
            "\"background_color\":\"#112233\"," +
            "\"light_color\":\"0.5,0.5,0.5\"," +
            "\"wind\":[1,0,0]," +
            "\"bloom\":{\"enable\":true,\"intensity\":0.8,\"soft_knee\":0.2,\"color\":\"#FFFFFF\"}," +
            "\"color_grading\":{\"enable\":true,\"temperature\":5,\"saturation\":10,\"contrast\":-3}," +
            "\"antialiasing\":{\"enable\":true,\"quality\":\"high\"}," +
            "\"save_pose_file\":\"/tmp/testpose\"," +
            "\"expressions\":{\"Joy\":0.9}" +
            "}",
            out var opts, out var err));
        Assert.Null(err);
        Assert.Equal(2, opts.PoseModeIndex);
        Assert.Equal("manual_pose", opts.PoseModeName);
        Assert.Equal(0.5f, opts.LeftHandWeight);
        Assert.Equal(0.75f, opts.BackgroundAlpha);
        Assert.Equal("/tmp/testpose.vroidpose", opts.SavePoseFile);
        Assert.True(opts.Bloom.Enable);
        Assert.Equal(0.8f, opts.Bloom.Intensity);
        Assert.Equal("high", opts.AntiAliasing.Quality);
        Assert.Single(opts.Expressions);

        Assert.True(PhotoBoothOptions.TryParseFromJson("{\"pose_mode\":\"animation\"}", out var pm0, out _));
        Assert.Equal(0, pm0.PoseModeIndex);
        Assert.True(PhotoBoothOptions.TryParseFromJson("{\"pose_mode\":\"male_animation\"}", out var pm1, out _));
        Assert.Equal(1, pm1.PoseModeIndex);

        Assert.False(PhotoBoothOptions.TryParseFromJson("{\"pose_mode\":\"invalid\"}", out _, out _));
        Assert.False(PhotoBoothOptions.TryParseFromJson("{\"left_hand_weight\":1.5}", out _, out _));
        Assert.False(PhotoBoothOptions.TryParseFromJson("{\"background_alpha\":-0.1}", out _, out _));
        Assert.False(PhotoBoothOptions.TryParseFromJson("{\"bloom\":{\"unknown\":1}}", out _, out _));
        Assert.False(PhotoBoothOptions.TryParseFromJson("{\"color_grading\":{\"bad\":1}}", out _, out _));
        Assert.False(PhotoBoothOptions.TryParseFromJson("{\"antialiasing\":{\"quality\":\"ultra\"}}", out _, out _));
        Assert.False(PhotoBoothOptions.TryParseFromJson("{\"unknown_key\":true}", out _, out _));
    }

    // ---------- HairDesignOptions ----------

    [Fact]
    public void HairDesignOptions_ValidatesCloseModesActionsAndDegenerateArch()
    {
        Assert.True(HairDesignOptions.TryParseCloseMode(null, out var defMode, out _));
        Assert.Equal("save", defMode);
        Assert.True(HairDesignOptions.TryParseCloseMode("save_as_new", out var newMode, out _));
        Assert.Equal("save_as_new", newMode);
        Assert.True(HairDesignOptions.TryParseCloseMode("discard", out var discMode, out _));
        Assert.Equal("discard", discMode);
        Assert.False(HairDesignOptions.TryParseCloseMode("nope", out _, out _));

        Assert.True(HairDesignOptions.TryParseAction("add_procedural", "{}", out var addP, out _));
        Assert.Equal("add_procedural", addP.Action);
        Assert.True(HairDesignOptions.TryParseAction("rename", "{\"group\":\"0\",\"name\":\"Bangs\"}", out var ren, out _));
        Assert.Equal("Bangs", ren.Name);
        Assert.True(HairDesignOptions.TryParseAction("visibility", "{\"group\":\"0\",\"visible\":false}", out var vis, out _));
        Assert.False(vis.Visible);
        Assert.True(HairDesignOptions.TryParseAction("set_material_color", "{\"group\":\"0\",\"value\":\"#AA5500\"}", out _, out _));

        Assert.False(HairDesignOptions.TryParseAction("rename", "{\"group\":\"0\"}", out _, out _));
        Assert.False(HairDesignOptions.TryParseAction("rename", "{\"name\":\"Bangs\"}", out _, out _));
        Assert.False(HairDesignOptions.TryParseAction("visibility", "{\"group\":\"0\"}", out _, out _));
        Assert.False(HairDesignOptions.TryParseAction("set_material_color", "{\"group\":\"0\",\"value\":\"notacolor\"}", out _, out _));
        Assert.False(HairDesignOptions.TryParseAction("clone", "{\"group\":\"0\",\"action\":\"dup\"}", out _, out _));
        Assert.False(HairDesignOptions.TryParseAction("bogus_action", "{}", out _, out _));

        Assert.True(HairDesignOptions.IsDegenerateArchValue("Arch of Hair Length", 0.5f));
        Assert.False(HairDesignOptions.IsDegenerateArchValue("Arch of Hair Length", 0.55f));
        Assert.False(HairDesignOptions.IsDegenerateArchValue("Thickness", 0.5f));
    }

    // ---------- TextureOptions ----------

    [Fact]
    public void TextureOptions_SupportsAll27BlendModesAliasSectionsAndActions()
    {
        var allModes = new[]
        {
            "Normal", "Dither", "Darken", "Multiply", "ColorBurn", "LinearBurn", "DarkerColor",
            "Lighten", "Screen", "ColorDodge", "LinearDodge", "LighterColor", "Overlay",
            "SoftLight", "HardLight", "VividLight", "LinearLight", "PinLight", "HardMix",
            "Difference", "Exclusion", "Subtract", "Divide", "Hue", "Saturation", "Color", "Luminocity",
        };
        Assert.Equal(27, allModes.Length);
        foreach (var mode in allModes)
        {
            Assert.True(TextureOptions.TryNormalizeBlendMode(mode, out var en, out var sn, out _), $"mode {mode}");
            Assert.Equal("Composition" + mode, en);
            Assert.Equal(mode, sn);
            Assert.True(TextureOptions.TryNormalizeBlendMode(en, out var en2, out _, out _));
            Assert.Equal(en, en2);
            Assert.Equal(mode, TextureOptions.ShortBlendMode(en));
        }

        Assert.True(TextureOptions.TryNormalizeBlendMode("Luminosity", out var lumEnum, out var lumShort, out _));
        Assert.Equal("CompositionLuminocity", lumEnum);
        Assert.Equal("Luminocity", lumShort);
        Assert.False(TextureOptions.TryNormalizeBlendMode("NotAMode", out _, out _, out _));

        foreach (var s in new[] { "Face", "Hairstyle", "Body", "Outfit", "Accessories" })
            Assert.True(TextureOptions.TryNormalizeSection(s, out var norm, out _) && norm == s);
        Assert.True(TextureOptions.TryNormalizeSection(null, out var nullSec, out _) && nullSec == null);
        Assert.False(TextureOptions.TryNormalizeSection("face", out _, out _));

        Assert.True(TextureOptions.TryParseEditAction("import_new", "{\"path\":\"/tmp/a.png\"}", out _, out _));
        Assert.True(TextureOptions.TryParseEditAction("add_empty", "{}", out _, out _));
        Assert.True(TextureOptions.TryParseEditAction("set_props", "{\"layer\":\"0\",\"opacity\":0.5,\"visible\":true,\"alpha_locked\":false,\"blend_mode\":\"Luminosity\"}", out var sp, out _));
        Assert.Equal("CompositionLuminocity", sp.BlendModeEnum);

        Assert.False(TextureOptions.TryParseEditAction("import_new", "{}", out _, out _));
        Assert.False(TextureOptions.TryParseEditAction("import_replace", "{\"layer\":\"0\"}", out _, out _));
        Assert.False(TextureOptions.TryParseEditAction("set_props", "{\"layer\":\"0\"}", out _, out _));
        Assert.False(TextureOptions.TryParseEditAction("set_props", "{\"layer\":\"0\",\"opacity\":1.2}", out _, out _));
        Assert.False(TextureOptions.TryParseEditAction("delete", "{\"layer\":\"0\",\"texture\":\"x\"}", out _, out _));
        Assert.False(TextureOptions.TryParseEditAction("unknown", "{}", out _, out _));
    }

    // ---------- McpProtocol Wave 2 wiring ----------

    [Fact]
    public void McpProtocol_RegistersWave2ToolsTopicsAndStripsWrapperKeys()
    {
        var tools = McpSchemas.BuildTools(true);
        var wave2Tools = new[]
        {
            "look", "set_look",
            "accessories", "add_accessory", "enter_accessory", "set_accessory", "remove_accessory",
            "enter_photo_booth", "photo_booth_state", "set_photo_booth", "photo_booth_capture", "exit_photo_booth",
            "open_hair_design", "hair_groups", "enter_hair_group", "set_hair_group_params", "hair_group_action", "close_hair_design",
            "textures", "texture_layers", "export_texture_layer", "edit_texture_layer",
        };
        Assert.Equal(22, wave2Tools.Length);
        foreach (var name in wave2Tools)
        {
            Assert.True(tools.ContainsKey(name), $"missing tool {name}");
            Assert.NotNull(tools[name].Annotations);
        }

        var topics = McpSchemas.BuildHelpTopics(true);
        foreach (var t in new[] { "look", "accessories", "photobooth", "hair_design", "textures" })
            Assert.True(topics.ContainsKey(t), $"missing help topic {t}");

        var captured = new List<(string method, string[] args)>();
        var proto = new McpProtocol(
            (m, a) =>
            {
                captured.Add((m, a));
                if (m == "photo_booth_capture" || m == "export_texture_layer")
                {
                    return new McpDispatchResult
                    {
                        Ok = true,
                        Result = new { width = 2, height = 2, bytes = 8 },
                        Image = new McpImageBlock { Bytes = new byte[8], MimeType = "image/png", Width = 2, Height = 2 },
                    };
                }
                return new McpDispatchResult { Ok = true, Result = new { ok = true } };
            },
            () => "",
            () => false,
            () => 200,
            () => new Dictionary<string, object> { ["queued"] = 0 },
            null,
            true);

        var init = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}", out _);
        using (var doc = JsonDocument.Parse(init))
            Assert.Equal("1.3.0", doc.RootElement.GetProperty("result").GetProperty("serverInfo").GetProperty("version").GetString());

        // Wrapper keys must be stripped before reaching option parsers.
        proto.Process("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"set_accessory\",\"arguments\":{\"accessory\":\"0\",\"visible\":true,\"scale\":[1,1,1]}}}", out _);
        proto.Process("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"hair_group_action\",\"arguments\":{\"action\":\"rename\",\"group\":\"0\",\"name\":\"Main\"}}}", out _);
        proto.Process("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"edit_texture_layer\",\"arguments\":{\"texture\":\"t::i\",\"action\":\"set_props\",\"layer\":\"0\",\"opacity\":0.5}}}", out _);
        proto.Process("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"set_look\",\"arguments\":{\"values\":{\"Bounce/ErrorReduction\":false}}}}", out _);
        proto.Process("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"set_hair_group_params\",\"arguments\":{\"group\":\"0\",\"values\":{\"Thickness\":0.4}}}}", out _);
        proto.Process("{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"tools/call\",\"params\":{\"name\":\"set_photo_booth\",\"arguments\":{\"pose_mode\":\"manual_pose\",\"light_intensity\":1.2}}}", out _);

        Assert.Equal("set_accessory", captured[0].method);
        Assert.Equal("0", captured[0].args[0]);
        Assert.True(AccessoryOptions.TryParseFromJson(captured[0].args[1], out _, out var accErr), accErr);

        Assert.Equal("hair_group_action", captured[1].method);
        Assert.True(HairDesignOptions.TryParseAction(captured[1].args[0], captured[1].args[1], out _, out var hdErr), hdErr);

        Assert.Equal("edit_texture_layer", captured[2].method);
        Assert.True(TextureOptions.TryParseEditAction(captured[2].args[1], captured[2].args[2], out _, out var txErr), txErr);

        Assert.Equal("set_look", captured[3].method);
        Assert.True(LookSpec.TryParseWrites(captured[3].args[0], out _, out var lkErr), lkErr);

        Assert.Equal("set_hair_group_params", captured[4].method);
        Assert.Equal("0", captured[4].args[0]);
        Assert.Contains("\"Thickness\":0.4", captured[4].args[1]);

        Assert.Equal("set_photo_booth", captured[5].method);
        Assert.True(PhotoBoothOptions.TryParseFromJson(captured[5].args[0], out _, out var pbErr), pbErr);

        // Single-call image responses for photo_booth_capture & export_texture_layer.
        var cap = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"photo_booth_capture\",\"arguments\":{\"mode\":\"inline\"}}}", out _);
        using (var doc = JsonDocument.Parse(cap))
        {
            var content = doc.RootElement.GetProperty("result").GetProperty("content");
            Assert.Equal("text", content[0].GetProperty("type").GetString());
            Assert.Equal("image", content[1].GetProperty("type").GetString());
        }

        var exp = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"tools/call\",\"params\":{\"name\":\"export_texture_layer\",\"arguments\":{\"texture\":\"t::i\",\"layer\":\"0\",\"mode\":\"inline\"}}}", out _);
        using (var doc = JsonDocument.Parse(exp))
        {
            var content = doc.RootElement.GetProperty("result").GetProperty("content");
            Assert.Equal("text", content[0].GetProperty("type").GetString());
            Assert.Equal("image", content[1].GetProperty("type").GetString());
        }

        // Batch strict validation and inline image collection for Wave 2 image tools.
        var batch = proto.Process("{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"tools/call\",\"params\":{\"name\":\"batch\",\"arguments\":{\"operations\":[" +
                                  "{\"method\":\"photo_booth_capture\",\"arguments\":{\"mode\":\"inline\"}}," +
                                  "{\"method\":\"photo_booth_capture\",\"arguments\":{\"mode\":\"file\"}}," +
                                  "{\"method\":\"export_texture_layer\",\"arguments\":{\"texture\":\"t::i\",\"layer\":\"0\",\"mode\":\"inline\"}}," +
                                  "{\"method\":\"export_texture_layer\",\"arguments\":{\"texture\":\"t::i\",\"layer\":\"0\",\"mode\":\"file\"}}," +
                                  "{\"method\":\"set_accessory\",\"arguments\":{\"accessory\":\"0\",\"bogus\":1}}" +
                                  "]}}}", out _);
        using (var doc = JsonDocument.Parse(batch))
        {
            var content = doc.RootElement.GetProperty("result").GetProperty("content");
            var arr = JsonDocument.Parse(content[0].GetProperty("text").GetString()).RootElement;
            Assert.True(arr[0].GetProperty("ok").GetBoolean());
            Assert.True(arr[1].GetProperty("ok").GetBoolean());
            Assert.True(arr[2].GetProperty("ok").GetBoolean());
            Assert.True(arr[3].GetProperty("ok").GetBoolean());
            Assert.False(arr[4].GetProperty("ok").GetBoolean());
            Assert.Contains("unknown argument", arr[4].GetProperty("error").GetString());

            var imgBlocks = content.EnumerateArray().Where(c => c.GetProperty("type").GetString() == "image").ToList();
            Assert.Equal(2, imgBlocks.Count);
        }
    }

    // ---------- TextureOptions.MapSection ----------

    [Fact]
    public void TextureOptions_MapSectionClassifiesAllFiveSections()
    {
        Assert.Equal("Accessories", TextureOptions.MapSection(null, null, "pixiv/VRoid/Attachment/GlassesHi/x.transferable"));
        Assert.Equal("Hairstyle", TextureOptions.MapSection(null, null, "pixiv/VRoid/Hair/N00/Base/x.transferable"));
        Assert.Equal("Body", TextureOptions.MapSection(null, null, "pixiv/VRoid/Skin/Body/N00/Preset_F/x.transferable"));
        Assert.Equal("Outfit", TextureOptions.MapSection(null, null, "pixiv/VRoid/Clothing/Tops/N00/Default/x.transferable"));
        Assert.Equal("Face", TextureOptions.MapSection(null, null, "pixiv/VRoid/Skin/Face/N00/Default/x.transferable"));
        Assert.Equal("Face", TextureOptions.MapSection(null, null, "pixiv/VRoid/Face/Iris/N00/Default/x.transferable"));

        Assert.Equal("Accessories", TextureOptions.MapSection("TransferableGroupType.N00.Level1.Glasses", "TransferableType.N00.GlassesHi"));
        Assert.Equal("Accessories", TextureOptions.MapSection("TransferableGroupType.N00.Level1.AnimalEar", null));
        Assert.Equal("Accessories", TextureOptions.MapSection("TransferableGroupType.N00.Level1.Tail", null));
        Assert.Equal("Accessories", TextureOptions.MapSection("TransferableGroupType.N00.Level1.Hat", null));
        Assert.Equal("Accessories", TextureOptions.MapSection("TransferableGroupType.N00.Level1.Horns", null));
        Assert.Equal("Hairstyle", TextureOptions.MapSection("TransferableGroupType.N00.Level1.BaseHair", null));
        Assert.Equal("Body", TextureOptions.MapSection("TransferableGroupType.N00.Level1.BodySkin", null));
        Assert.Equal("Outfit", TextureOptions.MapSection("TransferableGroupType.N00.Level1.Tops", null));
        Assert.Equal("Face", TextureOptions.MapSection("TransferableGroupType.N00.Level3.Iris", null));
    }

    // ---------- McpHttpFraming ----------

    [Fact]
    public void McpHttpFraming_ParsesContentLengthUtf8AndPreservesBytesPastHeaders()
    {
        var json = "{\"method\":\"привет\"}";
        var bodyBytes = Encoding.UTF8.GetBytes(json);
        var rawReq = $"POST /mcp/ HTTP/1.1\r\nHost: 127.0.0.1:17891\r\nContent-Type: application/json\r\nContent-Length: {bodyBytes.Length}\r\n\r\n";
        var reqBytes = Encoding.ASCII.GetBytes(rawReq).Concat(bodyBytes).ToArray();

        using var input = new MemoryStream(reqBytes);
        using var resp = new MemoryStream();
        var reader = new McpHttpFraming.BufferedByteReader(input);

        Assert.True(McpHttpFraming.TryReadHeaders(reader, out var req, out var hdrErr));
        Assert.Equal(0, hdrErr);
        Assert.Equal("POST", req.Method);
        Assert.Equal("/mcp/", req.Path);
        Assert.True(McpProtocol.IsMcpEndpointPath(req.Path));
        Assert.True(McpHttpFraming.TryReadBody(reader, resp, req, 1024, out var body, out var bodyErr));
        Assert.Equal(0, bodyErr);
        Assert.Equal(json, body);
        Assert.Equal(0, resp.Length);
    }

    [Fact]
    public void McpHttpFraming_ParsesChunkedAndExpect100Continue()
    {
        var part1 = Encoding.UTF8.GetBytes("{\"a\":");
        var part2 = Encoding.UTF8.GetBytes("123}");
        var raw =
            "POST /mcp?x=1 HTTP/1.1\r\n" +
            "Host: localhost\r\n" +
            "Transfer-Encoding: chunked\r\n" +
            "Expect: 100-continue\r\n\r\n" +
            $"{part1.Length:x};ext=1\r\n" + Encoding.UTF8.GetString(part1) + "\r\n" +
            $"{part2.Length:x}\r\n" + Encoding.UTF8.GetString(part2) + "\r\n" +
            "0\r\nX-Trailer: ok\r\n\r\n";

        using var input = new MemoryStream(Encoding.UTF8.GetBytes(raw));
        using var resp = new MemoryStream();
        var reader = new McpHttpFraming.BufferedByteReader(input);

        Assert.True(McpHttpFraming.TryReadHeaders(reader, out var req, out _));
        Assert.Equal("/mcp", req.Path);
        Assert.True(McpProtocol.IsMcpEndpointPath(req.Path));
        Assert.True(McpHttpFraming.TryReadBody(reader, resp, req, 1024, out var body, out var bodyErr));
        Assert.Equal(0, bodyErr);
        Assert.Equal("{\"a\":123}", body);
        Assert.Equal("HTTP/1.1 100 Continue\r\n\r\n", Encoding.ASCII.GetString(resp.ToArray()));
    }

    [Fact]
    public void McpHttpFraming_RejectsOversizedMalformedAndEof()
    {
        // Clean EOF before any bytes
        using (var empty = new MemoryStream())
        {
            var r = new McpHttpFraming.BufferedByteReader(empty);
            Assert.False(McpHttpFraming.TryReadHeaders(r, out _, out var err));
            Assert.Equal(0, err);
        }

        // Malformed request line -> 400
        using (var bad = new MemoryStream(Encoding.ASCII.GetBytes("GARBAGE\r\n\r\n")))
        {
            var r = new McpHttpFraming.BufferedByteReader(bad);
            Assert.False(McpHttpFraming.TryReadHeaders(r, out _, out var err));
            Assert.Equal(400, err);
        }

        // Oversized headers -> 431
        var hugeHdr = "POST /mcp HTTP/1.1\r\nX-Big: " + new string('a', McpHttpFraming.MaxHeaderBytes + 100) + "\r\n\r\n";
        using (var big = new MemoryStream(Encoding.ASCII.GetBytes(hugeHdr)))
        {
            var r = new McpHttpFraming.BufferedByteReader(big);
            Assert.False(McpHttpFraming.TryReadHeaders(r, out _, out var err));
            Assert.Equal(431, err);
        }

        // Content-Length > max -> 413
        var tooBigCl = "POST /mcp HTTP/1.1\r\nContent-Length: 500\r\n\r\n";
        using (var s = new MemoryStream(Encoding.ASCII.GetBytes(tooBigCl)))
        {
            var r = new McpHttpFraming.BufferedByteReader(s);
            Assert.True(McpHttpFraming.TryReadHeaders(r, out var req, out _));
            Assert.False(McpHttpFraming.TryReadBody(r, null, req, 100, out _, out var err));
            Assert.Equal(413, err);
        }

        // Chunked > max -> 413
        var tooBigChunk = "POST /mcp HTTP/1.1\r\nTransfer-Encoding: chunked\r\n\r\n10\r\n" + new string('x', 16) + "\r\n0\r\n\r\n";
        using (var s = new MemoryStream(Encoding.ASCII.GetBytes(tooBigChunk)))
        {
            var r = new McpHttpFraming.BufferedByteReader(s);
            Assert.True(McpHttpFraming.TryReadHeaders(r, out var req, out _));
            Assert.False(McpHttpFraming.TryReadBody(r, null, req, 8, out _, out var err));
            Assert.Equal(413, err);
        }
    }

    [Fact]
    public void McpHttpFraming_WritesExplicitContentLengthAndConnectionClose()
    {
        using var ms = new MemoryStream();
        var body = Encoding.UTF8.GetBytes("{\"ok\":true}");
        var headers = new Dictionary<string, string> { ["Mcp-Session-Id"] = "abc123" };
        McpHttpFraming.WriteResponse(ms, 200, "application/json", body, headers);

        var text = Encoding.UTF8.GetString(ms.ToArray());
        Assert.StartsWith("HTTP/1.1 200 OK\r\n", text);
        Assert.Contains("Content-Type: application/json\r\n", text);
        Assert.Contains($"Content-Length: {body.Length}\r\n", text);
        Assert.Contains("Connection: close\r\n", text);
        Assert.Contains("Mcp-Session-Id: abc123\r\n", text);
        Assert.EndsWith("\r\n\r\n{\"ok\":true}", text);
    }
}
