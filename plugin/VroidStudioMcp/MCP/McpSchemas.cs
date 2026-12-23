using System;
using System.Collections.Generic;
using System.Linq;

namespace VroidStudioMcp;

/// <summary>Pure-C# MCP tool definitions, annotations, instructions, and help topics.</summary>
public static class McpSchemas
{
    public sealed class ToolAnnotations
    {
        public bool ReadOnlyHint;
        public bool DestructiveHint;
        public bool IdempotentHint;
        public bool OpenWorldHint;

        public Dictionary<string, object> ToDictionary() => new()
        {
            ["readOnlyHint"] = ReadOnlyHint,
            ["destructiveHint"] = DestructiveHint,
            ["idempotentHint"] = IdempotentHint,
            ["openWorldHint"] = OpenWorldHint,
        };
    }

    public sealed class ToolDef
    {
        public string Name;
        public string Description;
        public string[] Order;                    // positional args for CLI-style translation
        public string[] Required;
        public string[] Aliases = Array.Empty<string>(); // accepted extra keys in strict/batch mode
        public Dictionary<string, object> Props;  // JSON-Schema per property
        public ToolAnnotations Annotations;

        public bool AllowsKey(string key) =>
            Props.ContainsKey(key) || Order.Contains(key) || Aliases.Contains(key);

        public IEnumerable<string> ExpectedKeys() =>
            Props.Keys.Union(Order).Distinct(StringComparer.Ordinal);
    }

    public static string BuildPathHint(bool hostIsUnix) => hostIsUnix
        ? "PATHS: this editor runs on a Unix host - use POSIX paths (e.g. /home/user/model.vroid). open/save/export_vrm return POSIX paths."
        : "PATHS: this editor runs on Windows - use Windows paths (e.g. C:\\Users\\user\\model.vroid). open/save/export_vrm return Windows paths.";

    public static string BuildHostPathExample(bool hostIsUnix) =>
        hostIsUnix ? "/home/user/model.vroid" : "C:\\Users\\user\\model.vroid";

    public const string Instructions =
        "vroid-studio-mcp drives a running VRoid Studio 2.14 editor through its own internal API. " +
        "The editor, plugin and this endpoint are already running; you do NOT launch anything.\n\n" +
        "WORKFLOW: open(path) or create(gender) -> sections() -> categories(section) -> enter(section, category) -> set_param/set_params/select_preset -> undo/redo -> bones/expressions -> capture_views/screenshot -> save/export_vrm.\n" +
        "Sections are stable UI labels: Face, Hairstyle, Body, Outfit. A category is a tab inside a section. " +
        "Section and category names are CASE-SENSITIVE: use them exactly as returned by sections()/categories(). " +
        "enter returns its parameters as one list (numeric and colors), each with a stable global 'path' (Section/Category/Name, " +
        "or Section/Name for global hair colours) and a short 'index' valid only for the category you just entered (re-enter to refresh). " +
        "Shared section colours are returned separately under 'globals'. Prefer the path; set_param also accepts the short name or the index. " +
        "Use set_params(section, category, values) to update several parameters in one engine rebuild. " +
        "By default enter also frames the camera on the category's subject (view='keep' to leave it; the applied view is reported as 'view').\n" +
        "Numeric/combined values are floats passed as strings or numbers (clamped to the parameter's [min,max]; the result carries " +
        "clamped:true when adjusted); colors take '#RRGGBB' or 'r,g,b' (0..1). Presets are addressed by index/id from presets(); " +
        "the clear entry is named '(clear)'.\n\n" +
        "SEMANTICS: every mutating call is BLOCKING for the client and runs on the editor's main thread; it resolves by waiting " +
        "for the engine rebuild signal, so it may take a few seconds. Do not poll screenshots while a change is applied (that starves " +
        "the rebuild); take one after it settles. Prefer chunking large batches instead of launching one huge batch. " +
        "If a batch call times out, call status to see whether it is still running rather than blindly retrying. " +
        "Errors come back as isError=true with a human-readable message (on the TCP channel: {ok:false,error}).\n\n" +
        "HELP: the tool descriptions are intentionally concise. If ANY semantics are unclear - outfit sliders, clear presets, " +
        "hair colours, tabs, values, camera, sessions, paths, vrm export, history, skeleton, expressions, views - call help(topic) " +
        "before guessing. help() with no topic lists the topics.\n\n" +
        "TOOLS: state, status, sections, open, create, categories, enter, presets, preset_preview_list, preset_preview_range, select_preset, " +
        "create_custom_preset, import_custom_preset, export_custom_preset, set_param, set_params, undo, redo, bones, " +
        "expressions, enter_expression, set_expression_param, set_expression_params, exit_expression, " +
        "look, set_look, accessories, add_accessory, enter_accessory, set_accessory, remove_accessory, " +
        "enter_photo_booth, photo_booth_state, set_photo_booth, photo_booth_capture, exit_photo_booth, " +
        "open_hair_design, hair_groups, enter_hair_group, set_hair_group_params, hair_group_action, close_hair_design, " +
        "textures, texture_layers, export_texture_layer, edit_texture_layer, " +
        "camera, screenshot, capture_views, save, export_vrm, main_menu, exit, batch, help. " +
        "Use batch for several ordered operations + captures in one call (named `arguments` matching each tool's inputSchema; optional stop_on_error). " +
        "status is answered without the main-thread queue, so it works while a command or batch runs. " +
        "(ui_screenshot is a dev-only tool, disabled when dev_tools=false in the servers config.)\n";

    public static Dictionary<string, string> BuildHelpTopics(bool hostIsUnix) =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["outfit"] =
                "OUTFIT\n" +
                "- A clothing category's parameters belong to the currently applied item, not to the tab. Every item exposes its " +
                "own slider set; sizes vary widely (a few to well over a hundred) and some items also carry body/bodysuit fit sliders, " +
                "so the list can change completely when you switch items. Re-read enter after changing the item.\n" +
                "- enter returns 'item' (the applied item's display name). With no item applied, parameters is empty and needs_preset=true. " +
                "Tip: select_preset(..., params=true) returns the fresh parameter list in the same call.\n" +
                "- Whole Sets is preset-only: choosing one applies items across Tops/Bottoms/Dresses/etc. Fit them in their slot tabs.\n" +
                "- Duplicate slider labels within one item are disambiguated with a '#N' suffix on the path (e.g. 'Volume #1').\n" +
                "- Slots: Tops and Bottoms coexist; Dresses is mutually exclusive with them.",
            ["presets"] =
                "PRESETS\n" +
                "- presets(section, category, [source]) -> [{id,index,name,kind,selected}] in display order, one continuous list. " +
                "id == index is the value for select_preset/preset_preview_*; kind is 'custom' | 'preset' | 'clear'. Custom " +
                "presets come first, then stock presets. source filters: 'all' (default), 'presets', or 'custom'.\n" +
                "- select_preset(section, category, index) (alias: id) blocks until applied and returns the applied preset's name or 'cleared'. " +
                "With params=true it returns the refreshed enter() payload.\n" +
                "- Custom presets (Hairstyle and Outfit): create_custom_preset(section, category, name), " +
                "import_custom_preset(section, category, path, name?, wear?), and export_custom_preset(section, category, index, path, save?, overwrite?).\n" +
                "- has_clear_preset: true means the tab has a Clear slot that removes the element entirely (when empty, needs_preset=true).\n" +
                "- Previews: preset_preview_list / preset_preview_range render thumbnails by id (custom items included).",
            ["hair"] =
                "HAIR\n" +
                "- Overall hair colour is two global dials (Main / Highlight) shared by every Hairstyle tab except Base Hair. " +
                "Stable paths: 'Hairstyle/Main' and 'Hairstyle/Emission' (returned under enter's 'globals'). " +
                "Enabled by the Level-0 'Hairstyle Sets' preset; only a fully empty Hairstyle section gives a 'needs a preset' error.\n" +
                "- Warning: setting global hair colors overrides shared template colors and may overwrite custom hair materials " +
                "(set_param/set_params attach a 'warnings' array when custom hair materials are detected).\n" +
                "- Base Hair has its own single colour: 'Hairstyle/Base Hair/Main Color'.",
            ["colors"] =
                "COLOURS\n" +
                "- Format: '#RRGGBB' or 'r,g,b' in 0..1. Colour parameters expose 'name' and 'group' in addition to path/label.\n" +
                "- Symmetric colours whose sides differ (e.g. Iris 'Both Eyes') report value=null (still settable).\n" +
                "- Shared colours flagged 'global':true live under enter's 'globals' field: 'Hairstyle/Main', 'Hairstyle/Emission', " +
                "'Skin/Color', 'Skin/Dark Color', 'Skin/Light Color'.",
            ["values"] =
                "VALUES\n" +
                "- Parameter 'kind' is 'float' | 'combined' | 'color'. Numeric values read back rounded to 3 decimals.\n" +
                "- set_param clamps to the union of [min,max] and the current value and adds clamped:true when adjusted.\n" +
                "- set_params(section, category, values) validates ALL entries up front (zero partial writes on error), applies all " +
                "setters in order, and waits for a single engine rebuild.",
            ["tabs"] =
                "TABS\n" +
                "- 'Face Sets' is an aggregate tab sharing underlying transferable 'key's with individual Face tabs (Eyeliner/Eyebrows/Eyelids/Skin/Irises). " +
                "Same key in two tabs = same parameter.\n" +
                "- Selecting a preset in a Face/Body tab replaces every key that preset owns, including keys shown in other tabs.\n" +
                "- Expression Editor is exposed through dedicated tools (expressions, enter_expression, set_expression_param, " +
                "set_expression_params, exit_expression) rather than categories()/enter().",
            ["camera"] =
                "CAMERA\n" +
                "- Actions: reset | frame | angles | zoom | pan | rotate | projection | view | probe.\n" +
                "- frame <region> [angle]: region is body|face|head|upper|legs|feet; angle is front|back|left|right|threequarter_left|threequarter_right.\n" +
                "- angles: x=yaw (180=front), y=pitch (0=level); orbits current center and keeps distance/pan.\n" +
                "- Every action blocks until applied and returns {angles:{yaw,pitch}, distance, position, rotation, projection, fov, orthographicSize}.\n" +
                "- Projection is sticky until 'projection' toggles it or 'reset' restores the initial projection.\n" +
                "- enter applies a category-appropriate view by default (view='keep' to leave it, 'reset', or <region>[:<angle>]).",
            ["sessions"] =
                "SESSIONS\n" +
                "- open(path) and create(gender) require the model select screen. Save/main_menu first if a model is open.\n" +
                "- state() returns {ready, updating, selectors, in_edit, screen, section, category, dirty, path, can_undo, can_redo, height_cm, recent_dialogs}.\n" +
                "- save: with path performs save-as; without path saves in place only if the model already has a file.\n" +
                "- main_menu discards unsaved changes and returns to model select. exit quits (mode save|discard; exit save refuses pathless models).",
            ["paths"] = "PATHS\n- " + BuildPathHint(hostIsUnix),
            ["vrm"] =
                "VRM EXPORT\n" +
                "- export_vrm(path, format='vrm1'|'vrm0', overwrite=false, ...) exports without dialogs and always pops back to the editor.\n" +
                "- Core metadata: title (alias name), author / authors, version, contact, reference / references, copyright, third_party_licenses.\n" +
                "- VRM 1.0 permissions: avatar_permission (onlyAuthor|onlySeparatelyLicensedPerson|everyone), commercial_usage (personalNonProfit|personalProfit|corporation), " +
                "violent_usage, sexual_usage, political_or_religious_usage, antisocial_or_hate_usage, credit_notation (required|unnecessary), " +
                "allow_redistribution, modification (prohibited|allowModification|allowModificationRedistribution), other_license_url.\n" +
                "- VRM 0.x permissions: allowed_user (OnlyAuthor|ExplicitlyLicensedPerson|Everyone), commercial_usage/violent_usage/sexual_usage (Allow|Disallow|bool), " +
                "license_type, other_license_url, other_permission_url.\n" +
                "- Optional optimization overrides: material_reduction (None|Low|Medium|High), hair_combination (bool), texture_compression (Original|Shrinked), " +
                "atlas_resolution (4K|2K|Resolution_4K|Resolution_2K), hair_smoothness_rate, hair_reduction_strength, face_reduction_strength, " +
                "body_reduction_strength, clothing_reduction_strength, hair_bone_reduction_strength (0..100), hair_cross_section, mesh_erasure, disable_spring_bones.\n" +
                "- Unset fields reuse VRoid Studio's stored defaults.",
            ["history"] =
                "HISTORY (UNDO/REDO)\n" +
                "- undo(steps=1) and redo(steps=1) step the editor history (steps in 1..50), waiting for each settle.\n" +
                "- Returns {applied, requested, can_undo, can_redo}. When nothing can be undone/redone, returns applied=0 without error.\n" +
                "- state() also exposes can_undo and can_redo.",
            ["skeleton"] =
                "SKELETON & HEIGHT\n" +
                "- bones(scope='core'|'all') reads the live humanoid Animator and SkinnedMeshRenderer bounds.\n" +
                "- Returns {scope, height_cm, floor_y, head_top_y, proportions, bones} where proportions includes head_height_cm, " +
                "head_to_body_ratio, shoulder_width_cm, hip_width_cm, torso_length_cm, upper_arm_cm, lower_arm_cm, arm_length_cm, " +
                "upper_leg_cm, lower_leg_cm, leg_length_cm, eye_height_cm, shoulder_height_cm, hip_height_cm.\n" +
                "- state() also exposes height_cm when the model is ready.",
            ["expressions"] =
                "EXPRESSION EDITOR\n" +
                "- Dedicated tools: expressions() lists all expression slots; enter_expression(expression, view?) enters Expression Editor " +
                "on that slot and returns its blendshape sliders; set_expression_param(expression, param, value) edits one slider; " +
                "set_expression_params(expression, values) validates all entries up front and settles once; exit_expression() resets and returns to normal Face editing.\n" +
                "- Entering any normal Face tab via enter()/categories() automatically exits expression preview mode.",
            ["views"] =
                "SCREENSHOT & CAPTURE_VIEWS\n" +
                "- screenshot(mode?, format?, quality?, max_dim?): default mode='inline', format='png' (backwards-compatible). " +
                "Pass format='jpeg', quality=1..100 (default 85), max_dim=64..4096 (0=no resize) for faster VLM loops.\n" +
                "- capture_views(views, format?, quality?, max_dim?, restore_camera=true): capture a named preset " +
                "(turnaround|cardinal|face_pack|head_pack) or explicit array of 1..12 <region>[:<angle>] views in one call and optionally restore the prior camera.",
            ["look"] =
                "LOOK (GeneralEditor)\n" +
                "- look() reads all 25 Look parameters (RimLight, Shading, Outline, EyeMovement, Bounce/SpringBone).\n" +
                "- set_look(values) accepts {path: value} using full 'Look/...' paths or short group-relative paths (e.g. 'Shading/Face/ShadingShift', 'Bounce/ErrorReduction').",
            ["accessories"] =
                "ACCESSORIES (AccessoryEditor)\n" +
                "- accessories() lists templates, active instances, and attachment bones.\n" +
                "- add_accessory(template), enter_accessory(accessory, view?), set_accessory(accessory, options), remove_accessory(accessory).\n" +
                "- set_accessory options: bone, position [x,y,z], rotation [rx,ry,rz], scale (number or [x,y,z]), visible, editable, values {param: value}.",
            ["photobooth"] =
                "PHOTO BOOTH\n" +
                "- enter_photo_booth() opens Photo Booth and returns current state plus pose, animation, hand, and expression catalogs.\n" +
                "- photo_booth_state() inspects state; set_photo_booth(options) sets pose_mode, pose, animation, left_hand/right_hand + weights, pose_file/save_pose_file, " +
                "expressions, auto_blink, look_at_camera, gaze, lighting, background, wind, bloom, color_grading, antialiasing, reset_*.\n" +
                "- photo_booth_capture(mode?, format?, quality?, max_dim?, path?) captures via PhotoBoothViewModel.CaptureImage; exit_photo_booth() returns to the editor.",
            ["hair_design"] =
                "HAIR DESIGN EDITOR\n" +
                "- open_hair_design(category) opens Hair Design Editor on a customizable non-base hair category (Front/Back/Side/Overall Hair/etc.).\n" +
                "- hair_groups(), enter_hair_group(group), set_hair_group_params(group, values) (validates all entries up front; warns on Arch of Hair Length=0.5).\n" +
                "- hair_group_action(action, options?) supports add_procedural, add_brush, clone, delete, smooth, flip, convert_to_brush, rename, visibility, select, deselect, duplicate_material, set_material_color, delete_unused_materials.\n" +
                "- close_hair_design(mode='save'|'save_as_new'|'discard') intercepts save/notice modals and returns to the editor.",
            ["textures"] =
                "TEXTURE LAYER EDITING\n" +
                "- Direct, dialog-free VRoidCore raster layer operations.\n" +
                "- textures(section?) lists editable images (texture_id = transferableId::imageId); texture_layers(texture) lists layers.\n" +
                "- export_texture_layer(texture, layer, mode?, path?, max_dim?, overwrite?) exports a layer PNG.\n" +
                "- edit_texture_layer(texture, action, options?) supports import_new, import_replace, set_props, add_empty, duplicate, delete, move_up, move_down, merge_down (all 27 CompositionMode blend modes supported).",
        };

    public static Dictionary<string, ToolDef> BuildTools(bool hostIsUnix)
    {
        var hostPathExample = BuildHostPathExample(hostIsUnix);
        static Dictionary<string, object> P(string type, string desc) =>
            new() { ["type"] = type, ["description"] = desc };
        static Dictionary<string, object> EnumSchema(string desc, params string[] vals) =>
            new() { ["type"] = "string", ["description"] = desc, ["enum"] = vals.ToList() };
        static Dictionary<string, object> IntSchema(string desc, int min, int max, int? def = null)
        {
            var d = new Dictionary<string, object> { ["type"] = "integer", ["description"] = desc, ["minimum"] = min, ["maximum"] = max };
            if (def.HasValue) d["default"] = def.Value;
            return d;
        }
        static Dictionary<string, object> ModeSchema(string desc = "inline (default, no file) | file | both.") =>
            new() { ["type"] = "string", ["description"] = desc, ["enum"] = new List<object> { "inline", "file", "both" }, ["default"] = "inline" };
        static Dictionary<string, object> FormatSchema() =>
            new() { ["type"] = "string", ["description"] = "Image format: png (default) | jpeg.", ["enum"] = new List<object> { "png", "jpeg" }, ["default"] = "png" };
        static Dictionary<string, object> ScalarValueSchema(string desc) => new()
        {
            ["description"] = desc,
            ["oneOf"] = new List<object>
            {
                new Dictionary<string, object> { ["type"] = "number" },
                new Dictionary<string, object> { ["type"] = "string" },
            },
        };

        var ro = new ToolAnnotations { ReadOnlyHint = true, DestructiveHint = false, IdempotentHint = true, OpenWorldHint = false };
        var nav = new ToolAnnotations { ReadOnlyHint = false, DestructiveHint = false, IdempotentHint = true, OpenWorldHint = false };
        var editIdemp = new ToolAnnotations { ReadOnlyHint = false, DestructiveHint = false, IdempotentHint = true, OpenWorldHint = false };
        var edit = new ToolAnnotations { ReadOnlyHint = false, DestructiveHint = false, IdempotentHint = false, OpenWorldHint = false };
        var destr = new ToolAnnotations { ReadOnlyHint = false, DestructiveHint = true, IdempotentHint = false, OpenWorldHint = false };

        var sections = new[] { "Face", "Hairstyle", "Body", "Outfit" };
        var customSections = new[] { "Hairstyle", "Outfit" };
        var camActions = new[] { "reset", "frame", "angles", "zoom", "pan", "rotate", "projection", "view", "probe" };
        var camRegions = new[] { "body", "face", "head", "upper", "legs", "feet" };
        var camAngles = new[] { "front", "back", "left", "right", "threequarter_left", "threequarter_right" };

        ToolDef T(string name, string desc, string[] order, string[] required, Dictionary<string, object> props, ToolAnnotations ann, string[] aliases = null) =>
            new() { Name = name, Description = desc, Order = order, Required = required, Props = props, Annotations = ann, Aliases = aliases ?? Array.Empty<string>() };

        var list = new List<ToolDef>
        {
            T("state",
              "Report editor readiness and session state. Returns {ready, updating, selectors, in_edit, screen, section, category, dirty, path, can_undo, can_redo, height_cm, recent_dialogs}. Read-only, no side effects.",
              Array.Empty<string>(), Array.Empty<string>(), new(), ro),

            T("sections",
              "List editable sections. Returns [{id,title}]: Face, Hairstyle, Body, Outfit. Read-only.",
              Array.Empty<string>(), Array.Empty<string>(), new(), ro),

            T("open",
              "Open a .vroid model file. BLOCKS until ready. Only valid from the model select screen (call save then main_menu, or main_menu to discard, first). Returns the resolved host path.",
              new[] { "path" }, new[] { "path" },
              new() { ["path"] = P("string", "Path to a .vroid file (e.g. " + hostPathExample + ").") }, edit),

            T("create",
              "Create a fresh model from the Male/Female template. BLOCKS until ready. Only valid from the model select screen. Returns {gender, variant}.",
              new[] { "gender" }, new[] { "gender" },
              new() { ["gender"] = EnumSchema("Template to create.", "female", "male") }, edit),

            T("categories",
              "List the category tabs of a section (switches editor to that section). Returns {section, categories:[{name,kind,params,colors,presets,has_clear_preset}]}. Section names are case-sensitive.",
              new[] { "section" }, new[] { "section" },
              new() { ["section"] = EnumSchema("Section label.", sections) }, nav),

            T("enter",
              "Open a category tab and return its parameters and shared globals. Returns {category, kind, has_clear_preset, parameters, globals?, item?, needs_preset?, view}. " +
              "view defaults to 'auto' (pass 'keep', 'reset', or <region>[:<angle>]). Exits Expression Editor automatically when entering a Face tab.",
              new[] { "section", "category", "view" }, new[] { "section", "category" },
              new()
              {
                  ["section"] = EnumSchema("Section label.", sections),
                  ["category"] = P("string", "Category/tab name from categories()."),
                  ["view"] = P("string", "Camera framing: auto (default), keep, reset, or <region>[:<angle>]."),
              }, nav),

            T("presets",
              "List presets of a category (custom items first, then stock presets and Clear). Returns [{id,index,name,kind,selected}]. Read-only.",
              new[] { "section", "category", "source" }, new[] { "section", "category" },
              new()
              {
                  ["section"] = EnumSchema("Section label.", sections),
                  ["category"] = P("string", "Category/tab name from categories()."),
                  ["source"] = EnumSchema("Filter (stateless): all (default) | presets | custom.", "all", "presets", "custom"),
              }, ro),

            T("preset_preview_list",
              "Return preview thumbnails for 1..12 explicit preset indexes from presets() as inline images. mode='inline' (default) | 'file' | 'both'.",
              new[] { "section", "category", "indexes", "mode" }, new[] { "section", "category", "indexes" },
              new()
              {
                  ["section"] = EnumSchema("Section label.", sections),
                  ["category"] = P("string", "Category/tab name from categories()."),
                  ["indexes"] = new Dictionary<string, object>
                  {
                      ["type"] = "array",
                      ["description"] = "Preset indexes from presets() to render (max 12; clear index has no preview).",
                      ["items"] = new Dictionary<string, object> { ["type"] = "integer" },
                  },
                  ["mode"] = ModeSchema(),
              }, ro),

            T("preset_preview_range",
              "Return preview thumbnails for a consecutive run (1..12) of presets from presets(). mode='inline' (default) | 'file' | 'both'.",
              new[] { "section", "category", "start", "count", "mode" }, new[] { "section", "category" },
              new()
              {
                  ["section"] = EnumSchema("Section label.", sections),
                  ["category"] = P("string", "Category/tab name from categories()."),
                  ["start"] = IntSchema("First preset index from presets() (default 0).", 0, int.MaxValue, 0),
                  ["count"] = IntSchema("How many consecutive previews (1..12, default 1).", 1, 12, 1),
                  ["mode"] = ModeSchema(),
              }, ro),

            T("select_preset",
              "Select a preset by index/id from presets() (alias: 'id'). Set params=true to return the refreshed enter() payload. Blocking.",
              new[] { "section", "category", "index", "params" }, new[] { "section", "category", "index" },
              new()
              {
                  ["section"] = EnumSchema("Section label.", sections),
                  ["category"] = P("string", "Category/tab name from categories()."),
                  ["index"] = P("integer", "Preset id/index from presets() (custom and stock share one list)."),
                  ["params"] = P("boolean", "When true, also return the refreshed parameter list (like enter()). Default false."),
              }, editIdemp, new[] { "id" }),

            T("create_custom_preset",
              "Create a named custom preset (Custom sub-tab item) in Hairstyle or Outfit. Does not apply it. Blocking.",
              new[] { "section", "category", "name" }, new[] { "section", "category", "name" },
              new()
              {
                  ["section"] = EnumSchema("Section label (Hairstyle or Outfit).", customSections),
                  ["category"] = P("string", "Category/tab name from categories()."),
                  ["name"] = P("string", "Meaningful identifier for the new custom preset."),
              }, edit),

            T("import_custom_preset",
              "Import a *.vroidcustomitem file into Hairstyle or Outfit (category taken from the file). wear='now' applies it; 'later' (default) only adds it. Blocking.",
              new[] { "section", "category", "path", "name", "wear" }, new[] { "section", "category", "path" },
              new()
              {
                  ["section"] = EnumSchema("Section label (Hairstyle or Outfit).", customSections),
                  ["category"] = P("string", "Category/tab name from categories()."),
                  ["path"] = P("string", "Host path to a *.vroidcustomitem file."),
                  ["name"] = P("string", "Optional name for the imported item."),
                  ["wear"] = EnumSchema("Apply now or add to library only (default 'later').", "now", "later"),
              }, edit),

            T("export_custom_preset",
              "Export a Custom-tab item (*.vroidcustomitem) from Hairstyle or Outfit by preset index/id (alias: 'id'). Blocking.",
              new[] { "section", "category", "index", "path", "save", "overwrite" },
              new[] { "section", "category", "index", "path" },
              new()
              {
                  ["section"] = EnumSchema("Section label (Hairstyle or Outfit).", customSections),
                  ["category"] = P("string", "Category/tab name from categories()."),
                  ["index"] = P("integer", "Preset id/index from presets() (kind 'custom')."),
                  ["path"] = P("string", "Host path for exported file ('.vroidcustomitem' appended if omitted)."),
                  ["save"] = P("boolean", "Include worn item's current design (default true)."),
                  ["overwrite"] = P("boolean", "Replace existing file at path (default true)."),
              }, edit, new[] { "id" }),

            T("set_param",
              "Set one parameter of a category by global 'path', short label/name, transferable key, or numeric index (alias: 'param'). " +
              "Returns {index,label,value,clamped?,warnings?}. Blocks until applied.",
              new[] { "section", "category", "index", "value" }, new[] { "section", "category", "index", "value" },
              new()
              {
                  ["section"] = EnumSchema("Section label.", sections),
                  ["category"] = P("string", "Category/tab name from categories()."),
                  ["index"] = P("string", "Global path from enter(), short label/name, key, or numeric index as a string."),
                  ["value"] = ScalarValueSchema("Float for numeric parameters, or '#RRGGBB' / 'r,g,b' (0..1) for color."),
              }, editIdemp, new[] { "param" }),

            T("set_params",
              "Set multiple parameters of one category in a single engine rebuild. 'values' is an order-preserving object {selector: value}. " +
              "Validates ALL selectors and values up front before mutating anything (zero partial writes on error). Returns {section,category,count,applied,warnings?}.",
              new[] { "section", "category", "values" }, new[] { "section", "category", "values" },
              new()
              {
                  ["section"] = EnumSchema("Section label.", sections),
                  ["category"] = P("string", "Category/tab name from categories()."),
                  ["values"] = new Dictionary<string, object>
                  {
                      ["type"] = "object",
                      ["additionalProperties"] = true,
                      ["description"] = "Map of {path|label|key|index: number|string} applied in order with one rebuild.",
                  },
              }, editIdemp),

            T("undo",
              "Undo 1..50 editor history steps (default 1). Returns {applied, requested, can_undo, can_redo}. Blocking.",
              new[] { "steps" }, Array.Empty<string>(),
              new() { ["steps"] = IntSchema("Number of undo steps (1..50, default 1).", 1, 50, 1) }, edit),

            T("redo",
              "Redo 1..50 editor history steps (default 1). Returns {applied, requested, can_undo, can_redo}. Blocking.",
              new[] { "steps" }, Array.Empty<string>(),
              new() { ["steps"] = IntSchema("Number of redo steps (1..50, default 1).", 1, 50, 1) }, edit),

            T("bones",
              "Read live humanoid skeleton measurements and bone positions from the avatar Animator. " +
              "Returns {scope, height_cm, floor_y, head_top_y, proportions, bones}. Read-only.",
              new[] { "scope" }, Array.Empty<string>(),
              new() { ["scope"] = EnumSchema("Bone subset: core (default, ~24 key bones) | all (all mapped humanoid bones).", "core", "all") }, ro),

            T("expressions",
              "List all Expression Editor slots and active expression state. Read-only.",
              Array.Empty<string>(), Array.Empty<string>(), new(), ro),

            T("enter_expression",
              "Enter the Expression Editor on a slot (name or 0-based index), frame the camera, and return its blendshape sliders. " +
              "Returns {expression, index, view, parameters}.",
              new[] { "expression", "view" }, new[] { "expression" },
              new()
              {
                  ["expression"] = P("string", "Expression slot name (case-insensitive) or 0-based index from expressions()."),
                  ["view"] = P("string", "Camera framing: auto (default 'face'), keep, reset, or <region>[:<angle>]."),
              }, nav),

            T("set_expression_param",
              "Set one blendshape slider of an Expression Editor slot by path, label, key, or index. Blocks until applied.",
              new[] { "expression", "param", "value" }, new[] { "expression", "param", "value" },
              new()
              {
                  ["expression"] = P("string", "Expression slot name or index."),
                  ["param"] = P("string", "Slider path, label, key, or index from enter_expression()."),
                  ["value"] = ScalarValueSchema("Finite float value for the expression slider."),
              }, editIdemp),

            T("set_expression_params",
              "Set multiple blendshape sliders of one Expression Editor slot in one settle pass. Validates all entries up front before mutating.",
              new[] { "expression", "values" }, new[] { "expression", "values" },
              new()
              {
                  ["expression"] = P("string", "Expression slot name or index."),
                  ["values"] = new Dictionary<string, object>
                  {
                      ["type"] = "object",
                      ["additionalProperties"] = true,
                      ["description"] = "Map of {path|label|key|index: number|string} applied together.",
                  },
              }, editIdemp),

            T("exit_expression",
              "Reset the expression preview and return from the Expression Editor to normal Face editing.",
              Array.Empty<string>(), Array.Empty<string>(), new(), nav),

            T("look",
              "Read all 25 Look (GeneralEditor) parameters across RimLight, Shading, Outline, EyeMovement, and Bounce/SpringBone. Read-only.",
              Array.Empty<string>(), Array.Empty<string>(), new(), ro),

            T("set_look",
              "Set one or more Look (GeneralEditor) parameters in one settle pass. Validates all keys and values up front (zero partial writes). " +
              "Accepts full 'Look/...' paths or group-relative short paths (e.g. 'Shading/Face/ShadingShift', 'Bounce/ErrorReduction').",
              new[] { "values" }, new[] { "values" },
              new()
              {
                  ["values"] = new Dictionary<string, object>
                  {
                      ["type"] = "object",
                      ["additionalProperties"] = true,
                      ["description"] = "Map of {path: number|boolean|string} from look().",
                  },
              }, editIdemp),

            T("accessories",
              "List AccessoryEditor templates, active accessory instances, and available attachment bones. Read-only.",
              Array.Empty<string>(), Array.Empty<string>(), new(), ro),

            T("add_accessory",
              "Add a new accessory instance from a template name or index returned by accessories(). Blocks until created.",
              new[] { "template" }, new[] { "template" },
              new() { ["template"] = P("string", "Template name or 0-based index from accessories().") }, edit),

            T("enter_accessory",
              "Select an accessory instance (index or name), frame the camera, and return its transform, bone, visibility, editability, and parameters.",
              new[] { "accessory", "view" }, new[] { "accessory" },
              new()
              {
                  ["accessory"] = P("string", "Accessory instance index or name from accessories()."),
                  ["view"] = P("string", "Camera framing: auto (default), keep, reset, or <region>[:<angle>]."),
              }, nav),

            T("set_accessory",
              "Update an accessory instance's attachment bone, transform (position/rotation/scale), visibility, editability, and/or parameters in one settle pass. Validates all fields up front.",
              Array.Empty<string>(), new[] { "accessory" },
              new()
              {
                  ["accessory"] = P("string", "Accessory instance index or name from accessories()."),
                  ["bone"] = P("string", "Attachment bone name or index from accessories()."),
                  ["position"] = new Dictionary<string, object>
                  {
                      ["type"] = "array",
                      ["description"] = "World position [x, y, z].",
                      ["items"] = new Dictionary<string, object> { ["type"] = "number" },
                      ["minItems"] = 3,
                      ["maxItems"] = 3,
                  },
                  ["rotation"] = new Dictionary<string, object>
                  {
                      ["type"] = "array",
                      ["description"] = "World Euler rotation [rx, ry, rz] in degrees.",
                      ["items"] = new Dictionary<string, object> { ["type"] = "number" },
                      ["minItems"] = 3,
                      ["maxItems"] = 3,
                  },
                  ["scale"] = new Dictionary<string, object>
                  {
                      ["description"] = "Positive uniform scale number or [sx, sy, sz] array.",
                      ["oneOf"] = new List<object>
                      {
                          new Dictionary<string, object> { ["type"] = "number" },
                          new Dictionary<string, object>
                          {
                              ["type"] = "array",
                              ["items"] = new Dictionary<string, object> { ["type"] = "number" },
                              ["minItems"] = 3,
                              ["maxItems"] = 3,
                          },
                      },
                  },
                  ["visible"] = P("boolean", "Set accessory visibility."),
                  ["editable"] = P("boolean", "Set accessory editability."),
                  ["values"] = new Dictionary<string, object>
                  {
                      ["type"] = "object",
                      ["additionalProperties"] = true,
                      ["description"] = "Map of {param: number|string} from enter_accessory().",
                  },
              }, editIdemp),

            T("remove_accessory",
              "Remove an accessory instance by index or name from accessories(). Blocks until removed.",
              new[] { "accessory" }, new[] { "accessory" },
              new() { ["accessory"] = P("string", "Accessory instance index or name from accessories().") }, destr),

            T("enter_photo_booth",
              "Open Photo Booth and return current state along with pose, animation, hand pose, and expression catalogs. Blocking.",
              Array.Empty<string>(), Array.Empty<string>(), new(), nav),

            T("photo_booth_state",
              "Read current Photo Booth state (returns {active:false} if not in Photo Booth). Read-only.",
              Array.Empty<string>(), Array.Empty<string>(), new(), ro),

            T("set_photo_booth",
              "Configure Photo Booth pose, animation, hands, pose files, expressions, gaze, lighting, background, wind, and post-processing effects. Call help('photobooth') for details.",
              Array.Empty<string>(), Array.Empty<string>(),
              new()
              {
                  ["pose_mode"] = EnumSchema("Pose mode.", "female_animation", "male_animation", "manual_pose", "animation", "pose"),
                  ["pose"] = P("string", "Pose name or index (manual_pose mode)."),
                  ["animation"] = P("string", "Animation name or index."),
                  ["animation_playing"] = P("boolean", "Play or pause animation."),
                  ["left_hand"] = P("string", "Left hand pose name or index."),
                  ["right_hand"] = P("string", "Right hand pose name or index."),
                  ["left_hand_weight"] = P("number", "Left hand pose weight in [0, 1]."),
                  ["right_hand_weight"] = P("number", "Right hand pose weight in [0, 1]."),
                  ["pose_file"] = P("string", "Host path to a .vroidpose file to load."),
                  ["save_pose_file"] = P("string", "Host path to save the current pose (.vroidpose appended if omitted)."),
                  ["overwrite"] = P("boolean", "Overwrite existing file when saving pose_file."),
                  ["expressions"] = new Dictionary<string, object>
                  {
                      ["type"] = "object",
                      ["additionalProperties"] = true,
                      ["description"] = "Map of {expression_key_or_name: number}.",
                  },
                  ["auto_blink"] = P("boolean", "Enable/disable auto blink."),
                  ["look_at_camera"] = P("boolean", "Enable/disable look-at-camera."),
                  ["gaze_sync"] = P("boolean", "Synchronize left and right gaze offsets."),
                  ["left_gaze"] = new Dictionary<string, object> { ["type"] = "array", ["description"] = "Left eye gaze offset [x, y].", ["items"] = new Dictionary<string, object> { ["type"] = "number" }, ["minItems"] = 2, ["maxItems"] = 2 },
                  ["right_gaze"] = new Dictionary<string, object> { ["type"] = "array", ["description"] = "Right eye gaze offset [x, y].", ["items"] = new Dictionary<string, object> { ["type"] = "number" }, ["minItems"] = 2, ["maxItems"] = 2 },
                  ["light_intensity"] = P("number", "Directional light intensity."),
                  ["light_altitude"] = P("number", "Light altitude in degrees."),
                  ["light_azimuth"] = P("number", "Light azimuth in degrees."),
                  ["light_color"] = P("string", "Light color (#RRGGBB or r,g,b in 0..1)."),
                  ["background_color"] = P("string", "Background color (#RRGGBB or r,g,b in 0..1)."),
                  ["background_alpha"] = P("number", "Background alpha in [0, 1]."),
                  ["wind"] = new Dictionary<string, object> { ["type"] = "array", ["description"] = "Wind vector [x, y, z].", ["items"] = new Dictionary<string, object> { ["type"] = "number" }, ["minItems"] = 3, ["maxItems"] = 3 },
                  ["bloom"] = new Dictionary<string, object>
                  {
                      ["type"] = "object",
                      ["description"] = "Bloom settings: {enable?, intensity?, soft_knee?, color?}.",
                      ["additionalProperties"] = false,
                      ["properties"] = new Dictionary<string, object>
                      {
                          ["enable"] = P("boolean", "Enable bloom."),
                          ["intensity"] = P("number", "Bloom intensity."),
                          ["soft_knee"] = P("number", "Bloom soft knee."),
                          ["color"] = P("string", "Bloom tint (#RRGGBB or r,g,b)."),
                      },
                  },
                  ["color_grading"] = new Dictionary<string, object>
                  {
                      ["type"] = "object",
                      ["description"] = "Color grading settings: {enable?, temperature?, tint?, hue_shift?, saturation?, contrast?, color_filter?}.",
                      ["additionalProperties"] = false,
                      ["properties"] = new Dictionary<string, object>
                      {
                          ["enable"] = P("boolean", "Enable color grading."),
                          ["temperature"] = P("number", "Color temperature."),
                          ["tint"] = P("number", "Color tint."),
                          ["hue_shift"] = P("number", "Hue shift."),
                          ["saturation"] = P("number", "Saturation."),
                          ["contrast"] = P("number", "Contrast."),
                          ["color_filter"] = P("string", "Color filter (#RRGGBB or r,g,b)."),
                      },
                  },
                  ["antialiasing"] = new Dictionary<string, object>
                  {
                      ["type"] = "object",
                      ["description"] = "Antialiasing settings: {enable?, quality?: 'low'|'high'}.",
                      ["additionalProperties"] = false,
                      ["properties"] = new Dictionary<string, object>
                      {
                          ["enable"] = P("boolean", "Enable antialiasing."),
                          ["quality"] = EnumSchema("AA quality.", "low", "high"),
                      },
                  },
                  ["reset_pose"] = P("boolean", "Reset pose to default."),
                  ["reset_lighting"] = P("boolean", "Reset lighting to default."),
                  ["reset_wind"] = P("boolean", "Reset wind to default."),
              }, edit),

            T("photo_booth_capture",
              "Capture the current Photo Booth image via PhotoBoothViewModel.CaptureImage. Returns metadata and optional inline image.",
              new[] { "mode", "format", "quality", "max_dim", "path" }, Array.Empty<string>(),
              new()
              {
                  ["mode"] = ModeSchema(),
                  ["format"] = FormatSchema(),
                  ["quality"] = IntSchema("JPEG quality (1..100, default 85; ignored for PNG).", 1, 100, 85),
                  ["max_dim"] = IntSchema("Optional max longest edge in pixels (0=no resize, or 64..4096).", 0, 4096, 0),
                  ["path"] = P("string", "Optional host path when mode is 'file' or 'both'."),
              }, ro),

            T("exit_photo_booth",
              "Exit Photo Booth and return to the model editor.",
              Array.Empty<string>(), Array.Empty<string>(), new(), nav),

            T("open_hair_design",
              "Open the Hair Design Editor on a customizable non-base hair category (e.g. 'Front Hair', 'Back Hair', 'Side Hair', 'Overall Hair').",
              new[] { "category" }, new[] { "category" },
              new() { ["category"] = P("string", "Hairstyle category tab name from categories('Hairstyle').") }, nav),

            T("hair_groups",
              "List hair groups currently in the open Hair Design Editor. Read-only.",
              Array.Empty<string>(), Array.Empty<string>(), new(), ro),

            T("enter_hair_group",
              "Select a hair group (index or name) inside the Hair Design Editor and return its parameters and materials.",
              new[] { "group" }, new[] { "group" },
              new() { ["group"] = P("string", "Hair group index or name from hair_groups().") }, nav),

            T("set_hair_group_params",
              "Set multiple parameters of a hair group in one settle pass. Validates all entries up front; warns if Arch of Hair Length is set to 0.5.",
              new[] { "group", "values" }, new[] { "group", "values" },
              new()
              {
                  ["group"] = P("string", "Hair group index or name from hair_groups()."),
                  ["values"] = new Dictionary<string, object>
                  {
                      ["type"] = "object",
                      ["additionalProperties"] = true,
                      ["description"] = "Map of {path|label|index: number|string} from enter_hair_group().",
                  },
              }, editIdemp),

            T("hair_group_action",
              "Run a Hair Design Editor group or material action (add_procedural, add_brush, clone, delete, smooth, flip, convert_to_brush, rename, visibility, select, deselect, duplicate_material, set_material_color, delete_unused_materials).",
              Array.Empty<string>(), new[] { "action" },
              new()
              {
                  ["action"] = EnumSchema("Action to perform.", "add_procedural", "add_brush", "clone", "delete", "smooth", "flip", "convert_to_brush", "rename", "visibility", "select", "deselect", "duplicate_material", "set_material_color", "delete_unused_materials"),
                  ["group"] = P("string", "Target hair group index or name (required for group-scoped actions)."),
                  ["name"] = P("string", "New name (required for rename; optional for clone)."),
                  ["value"] = P("string", "Color value '#RRGGBB' or 'r,g,b' (required for set_material_color)."),
                  ["visible"] = P("boolean", "Visibility flag (required for visibility)."),
              }, edit),

            T("close_hair_design",
              "Close the Hair Design Editor and return to the model editor, suppressing save/notice modals according to mode.",
              new[] { "mode" }, Array.Empty<string>(),
              new() { ["mode"] = EnumSchema("How to handle unsaved hair design changes (default 'save').", "save", "save_as_new", "discard") }, nav),

            T("textures",
              "List editable raster textures directly from VRoidCore (dialog-free). Optional section filter: Face|Hairstyle|Body|Outfit|Accessories. Read-only.",
              new[] { "section" }, Array.Empty<string>(),
              new() { ["section"] = EnumSchema("Optional section filter.", "Face", "Hairstyle", "Body", "Outfit", "Accessories") }, ro),

            T("texture_layers",
              "List raster layers for a texture_id (or index) returned by textures(). Read-only.",
              new[] { "texture" }, new[] { "texture" },
              new() { ["texture"] = P("string", "texture_id ('transferableId::imageId') or index from textures().") }, ro),

            T("export_texture_layer",
              "Export a raster texture layer as PNG directly from VRoidCore. Returns metadata and optional inline image.",
              new[] { "texture", "layer", "mode", "path", "max_dim", "overwrite" }, new[] { "texture", "layer" },
              new()
              {
                  ["texture"] = P("string", "texture_id or index from textures()."),
                  ["layer"] = P("string", "Layer index, node_id, or name from texture_layers()."),
                  ["mode"] = ModeSchema(),
                  ["path"] = P("string", "Optional host PNG path when mode is 'file' or 'both' ('.png' appended if omitted)."),
                  ["max_dim"] = IntSchema("Optional max longest edge in pixels (0=no resize, or 64..4096).", 0, 4096, 0),
                  ["overwrite"] = P("boolean", "Overwrite existing file at path (default false)."),
              }, ro),

            T("edit_texture_layer",
              "Edit raster texture layers directly in VRoidCore without dialogs (import_new, import_replace, set_props, add_empty, duplicate, delete, move_up, move_down, merge_down).",
              Array.Empty<string>(), new[] { "texture", "action" },
              new()
              {
                  ["texture"] = P("string", "texture_id or index from textures()."),
                  ["action"] = EnumSchema("Layer edit action.", "import_new", "import_replace", "set_props", "add_empty", "duplicate", "delete", "move_up", "move_down", "merge_down"),
                  ["layer"] = P("string", "Layer index, node_id, or name (required except for import_new/add_empty)."),
                  ["path"] = P("string", "Host image file path (required for import_new/import_replace)."),
                  ["name"] = P("string", "Layer display name (for set_props or optional naming)."),
                  ["opacity"] = P("number", "Layer opacity in [0, 1]."),
                  ["visible"] = P("boolean", "Layer visibility."),
                  ["alpha_locked"] = P("boolean", "Layer alpha-lock state."),
                  ["blend_mode"] = P("string", "CompositionMode blend mode (all 27 supported, e.g. Normal, Multiply, Screen, Overlay, Luminocity/Luminosity)."),
              }, edit),

            T("camera",
              "Control the editor camera. action: reset | frame | angles | zoom | pan | rotate | projection | view | probe. " +
              "Returns {angles:{yaw,pitch}, distance, position, rotation, projection, fov, orthographicSize}. Requires an open model.",
              Array.Empty<string>(), new[] { "action" },
              new()
              {
                  ["action"] = EnumSchema("Camera action.", camActions),
                  ["region"] = EnumSchema("Region for action=frame (orbit center and framing).", camRegions),
                  ["angle"] = EnumSchema("Optional angle for action=frame (default front).", camAngles),
                  ["x"] = P("number", "First value: yaw for angles (180=front), X for pan/view."),
                  ["y"] = P("number", "Second value: pitch for angles (0=level), Y for pan/view."),
                  ["value"] = P("number", "Value for zoom/rotate."),
              }, nav, new[] { "preset" }),

            T("screenshot",
              "Capture the 3D preview (no UI). Defaults to mode='inline', format='png'. Optional format='jpeg', quality (1..100), and max_dim (64..4096) shrink payloads for VLM loops. Requires an open model.",
              new[] { "mode", "format", "quality", "max_dim" }, Array.Empty<string>(),
              new()
              {
                  ["mode"] = ModeSchema(),
                  ["format"] = FormatSchema(),
                  ["quality"] = IntSchema("JPEG quality (1..100, default 85; ignored for PNG).", 1, 100, 85),
                  ["max_dim"] = IntSchema("Optional max longest edge in pixels (0=no resize, or 64..4096).", 0, 4096, 0),
              }, ro),

            T("capture_views",
              "Capture multiple camera views in one call and optionally restore the prior camera. " +
              "views accepts a preset ('turnaround'|'cardinal'|'face_pack'|'head_pack') or an array of 1..12 <region>[:<angle>] specs.",
              new[] { "views", "format", "quality", "max_dim", "restore_camera" }, new[] { "views" },
              new()
              {
                  ["views"] = new Dictionary<string, object>
                  {
                      ["description"] = "Preset name (turnaround|cardinal|face_pack|head_pack) or array of 1..12 <region>[:<angle>] strings.",
                      ["oneOf"] = new List<object>
                      {
                          new Dictionary<string, object> { ["type"] = "string" },
                          new Dictionary<string, object> { ["type"] = "array", ["items"] = new Dictionary<string, object> { ["type"] = "string" } },
                      },
                  },
                  ["format"] = FormatSchema(),
                  ["quality"] = IntSchema("JPEG quality (1..100, default 85; ignored for PNG).", 1, 100, 85),
                  ["max_dim"] = IntSchema("Optional max longest edge in pixels (0=no resize, or 64..4096).", 0, 4096, 0),
                  ["restore_camera"] = P("boolean", "Restore prior camera framing after capturing (default true)."),
              }, ro),

            T("ui_screenshot",
              "Capture the whole window INCLUDING UI (dialogs/panels). Dev-only (dev_tools=true). Works without an open model.",
              new[] { "mode" }, Array.Empty<string>(),
              new() { ["mode"] = ModeSchema() }, ro),

            T("save",
              "Save the model (blocking). With 'path' performs save-as (no dialog). Without 'path' saves in place only if the model already has a file.",
              new[] { "path" }, Array.Empty<string>(),
              new() { ["path"] = P("string", "Optional target .vroid path for save-as (e.g. " + hostPathExample + ").") }, editIdemp),

            T("export_vrm",
              "Export the open model to VRM 1.0 or VRM 0.x without dialogs, then return to the editor. " +
              "Unset metadata/license/optimization fields reuse VRoid's stored defaults. Call help('vrm') for full field details. Blocking.",
              new[] { "path" }, new[] { "path" },
              new()
              {
                  ["path"] = P("string", "Target .vrm path ('.vrm' appended if omitted)."),
                  ["format"] = EnumSchema("Export format: vrm1 (default) | vrm0.", "vrm1", "vrm0"),
                  ["overwrite"] = P("boolean", "Replace an existing file at path (default false)."),
                  ["title"] = P("string", "Avatar title/name (alias: 'name')."),
                  ["author"] = P("string", "Primary author name."),
                  ["authors"] = new Dictionary<string, object> { ["type"] = "array", ["items"] = new Dictionary<string, object> { ["type"] = "string" }, ["description"] = "Authors list (VRM 1.0)." },
                  ["version"] = P("string", "Avatar version string."),
                  ["contact"] = P("string", "Contact information."),
                  ["reference"] = P("string", "Reference URL/text."),
                  ["references"] = new Dictionary<string, object> { ["type"] = "array", ["items"] = new Dictionary<string, object> { ["type"] = "string" }, ["description"] = "References list (VRM 1.0)." },
                  ["copyright"] = P("string", "Copyright information (VRM 1.0)."),
                  ["third_party_licenses"] = P("string", "Third-party licenses text (VRM 1.0)."),
                  ["avatar_permission"] = P("string", "VRM1: onlyAuthor|onlySeparatelyLicensedPerson|everyone. VRM0 alias for allowed_user."),
                  ["allowed_user"] = P("string", "VRM0: OnlyAuthor|ExplicitlyLicensedPerson|Everyone."),
                  ["commercial_usage"] = P("string", "VRM1: personalNonProfit|personalProfit|corporation. VRM0: Allow|Disallow."),
                  ["violent_usage"] = P("boolean", "Allow excessively violent usage."),
                  ["sexual_usage"] = P("boolean", "Allow excessively sexual usage."),
                  ["political_or_religious_usage"] = P("boolean", "Allow political/religious usage (VRM 1.0)."),
                  ["antisocial_or_hate_usage"] = P("boolean", "Allow antisocial/hate usage (VRM 1.0)."),
                  ["credit_notation"] = EnumSchema("VRM 1.0 credit notation.", "required", "unnecessary"),
                  ["allow_redistribution"] = P("boolean", "Allow redistribution (VRM 1.0; alias: 'redistribution')."),
                  ["modification"] = EnumSchema("VRM 1.0 modification permission.", "prohibited", "allowModification", "allowModificationRedistribution"),
                  ["license_type"] = EnumSchema("VRM 0.x license type.", "Redistribution_Prohibited", "CC0", "CC_BY", "CC_BY_NC", "CC_BY_SA", "CC_BY_NC_SA", "CC_BY_ND", "CC_BY_NC_ND", "Other"),
                  ["other_license_url"] = P("string", "Other license URL."),
                  ["other_permission_url"] = P("string", "Other permission URL (VRM 0.x)."),
                  ["material_reduction"] = EnumSchema("Material reduction mode.", "None", "Low", "Medium", "High"),
                  ["hair_combination"] = P("boolean", "Enable hair combination."),
                  ["texture_compression"] = EnumSchema("Texture compression mode.", "Original", "Shrinked"),
                  ["atlas_resolution"] = EnumSchema("Atlas resolution.", "Resolution_4K", "Resolution_2K", "4K", "2K"),
                  ["hair_smoothness_rate"] = IntSchema("Hair smoothness rate (0..100).", 0, 100),
                  ["hair_reduction_strength"] = IntSchema("Hair polygon reduction strength (0..100).", 0, 100),
                  ["face_reduction_strength"] = IntSchema("Face polygon reduction strength (0..100).", 0, 100),
                  ["body_reduction_strength"] = IntSchema("Body polygon reduction strength (0..100).", 0, 100),
                  ["clothing_reduction_strength"] = IntSchema("Clothing polygon reduction strength (0..100).", 0, 100),
                  ["hair_bone_reduction_strength"] = IntSchema("Hair bone reduction strength (0..100).", 0, 100),
                  ["hair_cross_section"] = P("boolean", "Enable hair cross-section optimization."),
                  ["mesh_erasure"] = P("boolean", "Delete transparent meshes (alias: 'delete_transparent_meshes')."),
                  ["disable_spring_bones"] = P("boolean", "Disable spring bones on export."),
              }, edit, new[] { "name", "redistribution", "delete_transparent_meshes" }),

            T("main_menu",
              "Return to the main menu without quitting; clears the unsaved flag so no dialog is shown (unsaved edits are discarded).",
              Array.Empty<string>(), Array.Empty<string>(), new(), destr),

            T("help",
              "Detailed reference for a topic. help() with no topic lists available topics.",
              new[] { "topic" }, Array.Empty<string>(),
              new() { ["topic"] = P("string", "Topic (optional): outfit, presets, hair, colors, values, tabs, camera, sessions, paths, vrm, history, skeleton, expressions, views, look, accessories, photobooth, hair_design, textures.") }, ro),

            T("status",
              "Liveness/queue probe answered WITHOUT the main-thread queue (safe during a running mutation or batch). Read-only.",
              Array.Empty<string>(), Array.Empty<string>(), new(), ro),

            T("exit",
              "Quit the application. mode: 'save' or 'discard' (default 'discard'). 'save' refuses pathless models instead of popping a dialog.",
              new[] { "mode" }, Array.Empty<string>(),
              new() { ["mode"] = EnumSchema("Whether to save before quitting.", "save", "discard") }, destr),

            T("batch",
              "Run operations sequentially in one call: operations is an array of {method, arguments} using named arguments matching each tool's inputSchema " +
              "(e.g. {\"method\":\"set_params\",\"arguments\":{\"section\":\"Face\",\"category\":\"Irises\",\"values\":{\"Iris Size (X)\":\"0.8\"}}}, " +
              "{\"method\":\"camera\",\"arguments\":{\"action\":\"frame\",\"region\":\"face\"}}). " +
              "Strict validation rejects positional arrays, unknown keys, and missing required args. " +
              "Optional stop_on_error (default false) halts on the first failed op. Returns per-op {ok,result|error} plus inline images (up to 12 images / 8 MB, with truncation notice if exceeded).",
              Array.Empty<string>(), new[] { "operations" },
              new()
              {
                  ["operations"] = new Dictionary<string, object>
                  {
                      ["type"] = "array",
                      ["description"] = "Operations to run in order.",
                      ["items"] = new Dictionary<string, object>
                      {
                          ["type"] = "object",
                          ["properties"] = new Dictionary<string, object>
                          {
                              ["method"] = P("string", "Tool/command name."),
                              ["arguments"] = new Dictionary<string, object>
                              {
                                  ["type"] = "object",
                                  ["additionalProperties"] = true,
                                  ["description"] = "Named arguments matching the tool's inputSchema.",
                              },
                          },
                          ["required"] = new List<object> { "method" },
                      },
                  },
                  ["stop_on_error"] = P("boolean", "Stop executing remaining operations after the first error (default false)."),
              }, edit),
        };
        return list.ToDictionary(t => t.Name, t => t);
    }

    /// <summary>Build a fresh JSON Schema object for a tool without mutating the shared ToolDef.</summary>
    public static Dictionary<string, object> BuildToolSchema(ToolDef tool, string rotationModesText)
    {
        var props = new Dictionary<string, object>();
        foreach (var kv in tool.Props)
        {
            var src = kv.Value as Dictionary<string, object>;
            var clone = src != null ? new Dictionary<string, object>(src) : new Dictionary<string, object>();
            if (!clone.ContainsKey("type") && !clone.ContainsKey("oneOf")) clone["type"] = "string";
            if (tool.Name == "camera" && kv.Key == "value" && !string.IsNullOrEmpty(rotationModesText))
                clone["description"] = "Value for zoom, or the CameraRotationMode index for rotate (" + rotationModesText + ").";
            props[kv.Key] = clone;
        }
        return new Dictionary<string, object>
        {
            ["name"] = tool.Name,
            ["description"] = tool.Description,
            ["annotations"] = tool.Annotations.ToDictionary(),
            ["inputSchema"] = new Dictionary<string, object>
            {
                ["type"] = "object",
                ["properties"] = props,
                ["required"] = tool.Required,
            },
        };
    }
}
