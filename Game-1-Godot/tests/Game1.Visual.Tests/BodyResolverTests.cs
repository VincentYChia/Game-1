using System.Globalization;
using Game1.Core.Combat;
using Game1.Core.Data;
using Game1.Godot;
using Godot;
using Xunit;
using static Game1.Godot.BodyConfig;

namespace Game1.Visual.Tests;

/// <summary>
/// Spec 9.1 BodyResolverTests. Every non-[LIB] case runs on an in-memory config this file builds (the W1a
/// loader is not linked into the W1e sandbox, and D20 forbids a built-in copy of the shipped data anyway), so
/// each expectation below is a number or a string the SPEC states, or one computed here by hand from the
/// in-memory data - never one recomputed by the resolver's own code. The [LIB] cases pin the same behaviour on
/// the shipped data at the wave-5 gate; the [GATE] case needs W1b's generator expansion.
/// </summary>
public class BodyResolverTests
{
    // ================================================================================================
    // the in-memory world
    // ================================================================================================

    private static Color Hex(string h)
    {
        var s = h.TrimStart('#');
        return new Color(int.Parse(s[..2], NumberStyles.HexNumber) / 255f,
                         int.Parse(s[2..4], NumberStyles.HexNumber) / 255f,
                         int.Parse(s[4..6], NumberStyles.HexNumber) / 255f, 1f);
    }

    private static PaletteEntry Lit(string hex, MatClass mat, float? emit = null) => new() { Hex = Hex(hex), Mat = mat, Emit = emit };
    private static PaletteEntry Alias(string role, float? value = null) => new() { Alias = role, Value = value };
    private static PaletteEntry Elem(MatClass? mat = null, string? fallback = null) => new() { Element = true, Mat = mat, Fallback = fallback is null ? null : Hex(fallback) };

    private static BoneSpec Bone(string id, BoneRole role, Vector3[] ctrl, int[] joints, string? parent = null, int pj = 0,
                                 bool mirror = false, Vector3? foot = null, string? module = null)
        => new() { Def = new BoneDef(id, role, parent, pj, ctrl, joints, FrameMode.Sagittal, new Vector3(1, 0, 0), foot, module, null), Mirror = mirror };

    private static BlobSpec Blob(string id, Vector3 c, Vector3 r, string? rides, string swatch, bool mirror = false, string? module = null)
        => new() { Id = id, Center = c, Radii = r, Rides = rides, Swatch = swatch, Mirror = mirror, Module = module };

    private static Vector3 V3(float x, float y, float z) => new(x, y, z);

    private static Dictionary<string, PaletteEntry> Palette(string light = "#A89484", PaletteEntry? glow = null) => new(StringComparer.Ordinal)
    {
        ["body"] = Lit("#7A6452", MatClass.Vinyl),
        ["belly"] = Lit("#CDBFA8", MatClass.Matte),
        ["dark"] = Lit("#4A3A30", MatClass.Vinyl),
        ["light"] = Lit(light, MatClass.Matte),
        ["accent"] = Lit("#A0785A", MatClass.Vinyl),
        ["bone"] = Lit("#D8CCB0", MatClass.Matte),
        ["eye"] = Lit("#C9A24A", MatClass.Gloss),
        ["glow"] = glow ?? Elem(),
        ["flame"] = Elem(),
        ["mane"] = Alias("belly"),
        ["horn"] = Alias("bone"),
        ["nose"] = Lit("#221A1D", MatClass.Gloss),
    };

    private static readonly Dictionary<BodySocket, SocketSpec> BasicSockets = new()
    {
        [BodySocket.Maw] = new SocketSpec { Joint = "head.0", At = new Vector3(0.45f, 0.6f, 0f) },
        [BodySocket.Core] = new SocketSpec { Joint = "spine.0", At = new Vector3(0f, 0.5f, 0f) },
        [BodySocket.Base] = new SocketSpec { Joint = "root", At = Vector3.Zero },
    };

    /// <summary>The plain two-bone body every in-memory plan defaults to: a spine, a head on it, two midline
    /// blobs. Swatches are role names, as plan-authored parts are (spec 2.4, D38).</summary>
    private static PlanDef Plan(string units, float fit, IdleVerb idle, DeathVerb death, params string[] stances)
    {
        var p = new PlanDef { Units = units, Fit = fit, Gait = GaitKind.None, Idle = idle, Death = death };
        p.Default.Bones.Add(Bone("spine", BoneRole.Spine, new Vector3[] { V3(-0.3f, 0.5f, 0), V3(0.3f, 0.5f, 0) }, new[] { 0 }));
        p.Default.Bones.Add(Bone("head", BoneRole.Head, new Vector3[] { V3(0.3f, 0.5f, 0), V3(0.45f, 0.6f, 0) }, new[] { 0 }, "spine", 0));
        p.Default.Parts.Add(Blob("torso", V3(0, 0.5f, 0), V3(0.3f, 0.2f, 0.2f), "spine.0", "body"));
        p.Default.Parts.Add(Blob("skull", V3(0.4f, 0.6f, 0), V3(0.1f, 0.1f, 0.1f), "head.0", "body"));
        foreach (var (s, spec) in BasicSockets) p.Sockets[s] = spec;
        p.Required.Sockets.AddRange(new[] { BodySocket.Maw, BodySocket.Core, BodySocket.Base });
        foreach (var st in stances) p.Stances[st] = new StanceDef();
        return p;
    }

    private static ModuleDef Mod(string[] plans, BoneRole[]? requires = null, string swatch = "accent")
    {
        var m = new ModuleDef { Anchor = new ModuleAnchor { Ground = true, Off = V3(0, 0.5f, 0) } };
        m.Plans.AddRange(plans);
        if (requires is not null) m.Requires.AddRange(requires);
        m.Parts.Add(Blob("", Vector3.Zero, V3(0.05f, 0.05f, 0.05f), null, swatch));
        return m;
    }

    private static readonly string[] AllPlans = { "quadruped", "dragon", "multipod6", "multipod8", "blob", "biped", "serpent", "floater" };

    private static SpeciesRow Row(string plan, string bodySwatch, Dictionary<string, PaletteEntry> palette, float? rim = null, string? stance = null)
        => new() { Plan = plan, Stance = stance, BodySwatch = bodySwatch, Palette = palette, Rim = rim, Bones = new(), Parts = new(),
                   Review = new ReviewSpec(), SourceFile = "in-memory" };

    private static void AddSockets(SpeciesRow r)
    {
        foreach (var (s, spec) in BasicSockets) r.Sockets[s] = spec;
    }

    /// <summary>A wolf-shaped species row: spine, head, one mirrored fore leg with a foot, a loft on it.</summary>
    private static SpeciesRow WolfRow(string fur, float rim)
    {
        var r = Row("quadruped", "fur", new(StringComparer.Ordinal) { ["fur"] = Lit(fur, MatClass.Vinyl) }, rim);
        r.Bones!.Add(Bone("spine", BoneRole.Spine, new Vector3[] { V3(-0.3f, 0.5f, 0), V3(0.3f, 0.5f, 0) }, new[] { 0 }));
        r.Bones.Add(Bone("head", BoneRole.Head, new Vector3[] { V3(0.3f, 0.5f, 0), V3(0.45f, 0.6f, 0) }, new[] { 0 }, "spine", 0));
        r.Bones.Add(Bone("legF.R", BoneRole.LegFore,
            new Vector3[] { V3(0.2f, 0.45f, 0.2f), V3(0.22f, 0.3f, 0.2f), V3(0.2f, 0.12f, 0.2f), V3(0.24f, 0.02f, 0.2f) },
            new[] { 0, 1, 2 }, "spine", 0, mirror: true, foot: V3(0.28f, 0, 0.2f)));
        r.Parts!.Add(Blob("torso", V3(0, 0.5f, 0), V3(0.3f, 0.2f, 0.2f), "spine.0", "fur"));
        r.Parts.Add(Blob("skull", V3(0.4f, 0.6f, 0), V3(0.1f, 0.1f, 0.1f), "head.0", "fur"));
        r.Parts.Add(new LoftSpec { Id = "legF.R", Bone = "legF.R", Mirror = true, Swatch = "fur",
                                   Prof = new[] { new ProfileKey(0, 0.1f, 0.1f), new ProfileKey(1, 0.08f, 0.08f) } });
        AddSockets(r);
        r.Sockets[BodySocket.LimbF] = new SocketSpec { Joint = "legF.R.2", Foot = true };
        return r;
    }

    /// <summary>A drake-shaped row: its wings carry the wings.membrane tag, and wingarm rides the wing bone
    /// without the tag, so negation must reach it through the bone (spec 2.10 step 5).</summary>
    private static SpeciesRow DrakeRow()
    {
        var r = Row("dragon", "scale", new(StringComparer.Ordinal) { ["scale"] = Lit("#A2463A", MatClass.Vinyl) }, 0.35f);
        r.Bones!.Add(Bone("spine", BoneRole.Spine, new Vector3[] { V3(-0.3f, 0.5f, 0), V3(0.3f, 0.5f, 0) }, new[] { 0 }));
        r.Bones.Add(Bone("head", BoneRole.Head, new Vector3[] { V3(0.3f, 0.5f, 0), V3(0.45f, 0.6f, 0) }, new[] { 0 }, "spine", 0));
        r.Bones.Add(Bone("wing.R", BoneRole.Wing, new Vector3[] { V3(0, 0.6f, 0.1f), V3(0, 0.8f, 0.5f) }, new[] { 0 }, "spine", 0, mirror: true, module: "wings.membrane"));
        r.Parts!.Add(Blob("torso", V3(0, 0.5f, 0), V3(0.3f, 0.2f, 0.2f), "spine.0", "scale"));
        r.Parts.Add(Blob("skull", V3(0.4f, 0.6f, 0), V3(0.1f, 0.1f, 0.1f), "head.0", "scale"));
        r.Parts.Add(Blob("wing.R", V3(0, 0.7f, 0.3f), V3(0.05f, 0.1f, 0.2f), "wing.R.0", "scale", mirror: true, module: "wings.membrane"));
        r.Parts.Add(new LoftSpec { Id = "wingarm.R", Ctrl = new Vector3[] { V3(0, 0.6f, 0.1f), V3(0, 0.8f, 0.5f) }, Rides = "wing.R.0",
                                   Mirror = true, Swatch = "scale", Prof = new[] { new ProfileKey(0, 0.02f, 0.02f), new ProfileKey(1, 0.01f, 0.01f) } });
        r.Parts.Add(Blob("horn.R", V3(0.42f, 0.7f, 0.05f), V3(0.02f, 0.06f, 0.02f), "head.0", "scale", mirror: true, module: "horns.swept"));
        AddSockets(r);
        return r;
    }

    private static SpeciesRow GolemRow()
    {
        var r = Row("biped", "stone", new(StringComparer.Ordinal)
        {
            ["stone"] = Lit("#6E5E62", MatClass.Matte),
            ["light"] = Lit("#8E7D80", MatClass.Matte),     // App. A: the template's OWN light
        }, 0.30f, stance: "heavy");
        r.Bones!.Add(Bone("spine", BoneRole.Spine, new Vector3[] { V3(0, 0.4f, 0), V3(0, 0.68f, 0) }, new[] { 0, 1 }));
        r.Bones.Add(Bone("head", BoneRole.Head, new Vector3[] { V3(0.1f, 0.68f, 0), V3(0.2f, 0.7f, 0) }, new[] { 0 }, "spine", 1));
        r.Parts!.Add(Blob("core", V3(0, 0.68f, 0), V3(0.225f, 0.225f, 0.225f), "spine.1", "stone"));
        r.Parts.Add(Blob("cap", V3(0, 0.9f, 0), V3(0.1f, 0.03f, 0.1f), "spine.1", "light"));
        r.Sockets[BodySocket.Maw] = new SocketSpec { Joint = "spine.1", At = V3(0.26f, 0.655f, 0) };
        r.Sockets[BodySocket.Core] = new SocketSpec { Joint = "spine.1", At = V3(0.12f, 0.66f, 0) };
        r.Sockets[BodySocket.Base] = new SocketSpec { Joint = "root", At = Vector3.Zero };
        return r;
    }

    /// <summary>
    /// The in-memory config. Its numbers are spec 2.4's shipped values where a test reads them (tierGlow,
    /// leanMinSaturation, tierModulation, caps.skirtHurtbox, planVotes, planPrecedence, negation), so an
    /// expectation written from the spec and one written from this config are the same number.
    /// </summary>
    private static BodyConfig Cfg()
    {
        var c = new BodyConfig();
        foreach (var m in Enum.GetValues<MatClass>())
            c.Shading.Materials[m] = new MaterialParams { Rough = 0.5f, Spec = 0.3f, Metal = m == MatClass.Metal ? 0.8f : 0f, Back = 0f };
        c.Shading.TierGlow = new[] { 0.0f, 0.15f, 0.35f, 0.60f };
        c.Shading.LeanMinSaturation = 0.15f;
        c.TierModulation.LimbThicknessPerTier = 0.12f;
        c.TierModulation.HeadRatioPerTier = -0.05f;
        c.TierModulation.StanceWidthPerTier = 0.08f;
        c.TierModulation.CountPerTier = 0.35f;
        foreach (var a in new[] { "structure", "deliberate", "pressure", "volatile" })
            c.TierModulation.Archetype[a] = new ArchetypeParams { RotJitterDeg = (8f, 12f) };
        c.Caps.SkirtHurtbox = 1.1f;

        c.Plans["quadruped"] = Plan("BL", 0.70f, IdleVerb.Breathe, DeathVerb.ToppleSide);
        c.Plans["dragon"] = Plan("BL", 0.70f, IdleVerb.Breathe, DeathVerb.ToppleSide);
        c.Plans["dragon"].Modules.Add(new ModuleRef("horns.swept"));
        c.Plans["multipod6"] = Plan("BL", 0.75f, IdleVerb.Twitch, DeathVerb.Curl);
        c.Plans["multipod8"] = Plan("BL", 0.75f, IdleVerb.Twitch, DeathVerb.Curl);
        c.Plans["blob"] = Plan("D", 0.85f, IdleVerb.Pulse, DeathVerb.Melt);
        c.Plans["biped"] = Plan("H", 0.85f, IdleVerb.WeightShift, DeathVerb.ToppleBack, "upright", "heavy", "hunched", "sumo", "giant");
        c.Plans["serpent"] = Plan("L", 1.00f, IdleVerb.Breathe, DeathVerb.Curl);
        c.Plans["floater"] = Plan("H", 0.85f, IdleVerb.HoverBob, DeathVerb.Disperse);

        c.Modules["ruff.chest"] = Mod(new[] { "quadruped", "dragon" }, swatch: "belly");
        c.Modules["crest.dorsal"] = Mod(new[] { "quadruped", "dragon", "biped" });
        c.Modules["horns.swept"] = Mod(AllPlans, new[] { BoneRole.Head }, "horn");
        c.Modules["crystal.studs"] = Mod(AllPlans, swatch: "glow");
        c.Modules["embers"] = Mod(AllPlans, swatch: "glow");
        c.Modules["bubbles"] = Mod(new[] { "blob" });
        c.Modules["plates.rock"] = Mod(new[] { "biped", "quadruped" }, swatch: "light");
        c.Modules["beak"] = Mod(new[] { "quadruped", "dragon", "biped" }, swatch: "horn");
        c.Modules["stinger"] = Mod(new[] { "multipod6", "multipod8" }, swatch: "dark");
        c.Modules["wings.membrane"] = Mod(new[] { "dragon", "quadruped", "serpent" });
        c.Modules["wings.feather"] = Mod(new[] { "biped", "floater" });
        c.Modules["wings.fan"] = Mod(new[] { "multipod6", "multipod8" }, swatch: "bone");
        c.Modules["cloud.base"] = Mod(new[] { "biped", "floater" }, swatch: "light");
        c.Modules["mane.radial"] = Mod(new[] { "quadruped" }, swatch: "mane");
        c.Modules["horns.ram"] = Mod(new[] { "quadruped" }, swatch: "horn");
        c.Modules["core.gem"] = Mod(new[] { "biped", "floater" }, swatch: "glow");
        c.Modules["aura.flame"] = Mod(new[] { "biped", "floater", "quadruped" }, swatch: "flame");
        // Distinct part ids per module, so two applied modules never collide.
        foreach (var (id, m) in c.Modules) m.Parts[0].Id = id + ".p";

        CategoryDef Cat(string plan, string stance, string archetype, IdleVerb idle, DeathVerb death, Dictionary<string, PaletteEntry>? pal = null)
            => new() { Plan = plan, Stance = stance, Archetype = new CategoryArchetype { Name = archetype }, Idle = idle, Death = death, Palette = pal ?? Palette() };
        c.Categories["beast"] = Cat("quadruped", "", "pressure", IdleVerb.Breathe, DeathVerb.ToppleSide);
        c.Categories["beast"].Ladder[2] = new List<string> { "ruff.chest" };
        c.Categories["beast"].Ladder[3] = new List<string> { "crest.dorsal" };
        c.Categories["ooze"] = Cat("blob", "", "volatile", IdleVerb.Pulse, DeathVerb.Melt);
        c.Categories["insect"] = Cat("multipod6", "", "deliberate", IdleVerb.Twitch, DeathVerb.Curl);
        c.Categories["construct"] = Cat("biped", "heavy", "structure", IdleVerb.CorePulse, DeathVerb.Crumble, Palette(light: "#A8969A"));
        c.Categories["undead"] = Cat("biped", "hunched", "volatile", IdleVerb.Sway, DeathVerb.Collapse);
        c.Categories["elemental"] = Cat("biped", "giant", "", IdleVerb.HoverBob, DeathVerb.Disperse);
        c.Categories["elemental"].Archetype = new CategoryArchetype { Element = true, Fallback = "volatile" };
        c.Categories["elemental"].Ladder[2] = new List<string> { "core.gem" };
        c.Categories["aberration"] = Cat("biped", "sumo", "volatile", IdleVerb.Writhe, DeathVerb.Unravel);
        c.Categories["dragon"] = Cat("dragon", "", "pressure", IdleVerb.Breathe, DeathVerb.ToppleSide);
        c.Categories["dragon"].Ladder[2] = new List<string> { "horns.swept" };
        c.Categories["humanoid"] = Cat("biped", "upright", "deliberate", IdleVerb.WeightShift, DeathVerb.ToppleBack);

        FamilyDef Fam(string[] cats, string[] nouns, params (string Row, long Tier)[] members)
        {
            var f = new FamilyDef();
            f.Categories.AddRange(cats);
            f.Nouns.AddRange(nouns);
            f.Members.AddRange(members.Select(m => new FamilyMember(m.Row, m.Tier)));
            return f;
        }
        c.Families["wolf"] = Fam(new[] { "beast" }, new[] { "wolf", "hound" }, ("wolf_grey", 1), ("wolf_dire", 2));
        c.Families["titan"] = Fam(new[] { "elemental" }, new[] { "titan", "giant" }, ("golem_stone", 3));
        c.Families["drake"] = Fam(new[] { "beast", "dragon" }, new[] { "drake" }, ("inferno_drake", 3));
        c.Families["golem"] = Fam(new[] { "construct" }, new[] { "golem" }, ("golem_stone", 3));
        // Only here so an id carrying "ooze" WOULD reroute (FixturesAreTheEighteenOfTheTable): the member is
        // any row, since no test resolves through it.
        c.Families["slime"] = Fam(new[] { "ooze" }, new[] { "slime", "ooze" }, ("wolf_grey", 1));

        c.Species["wolf_grey"] = WolfRow("#837E86", 0.30f);
        c.Species["wolf_dire"] = WolfRow("#8F8788", 0.30f);
        c.Species["inferno_drake"] = DrakeRow();
        c.Species["golem_stone"] = GolemRow();

        var lex = c.Lexicon;
        lex.PlanVotes = new PlanVotesParams { Name = 1.0f, Id = 1.0f, Tag = 0.75f };
        lex.PlanPrecedence.AddRange(new[] { "dragon", "serpent", "multipod8", "multipod6", "floater", "blob", "quadruped", "biped" });
        PlanNoun N(string noun, string? module = null, string? note = null)
        {
            var n = new PlanNoun { Noun = noun, Note = note };
            if (module is not null) n.Modules.Add(module);
            return n;
        }
        lex.PlanNouns["quadruped"] = new List<PlanNoun> { N("bear"), N("tiger") };
        lex.PlanNouns["serpent"] = new List<PlanNoun> { N("serpent"), N("eel"), N("wyrm") };
        lex.PlanNouns["multipod8"] = new List<PlanNoun> { N("spider"), N("scorpion", module: "stinger") };
        lex.PlanNouns["biped"] = new List<PlanNoun> { N("knight"), N("warden"), N("sentinel"), N("rider", note: "mounted plan deferred") };
        lex.PlanNouns["floater"] = new List<PlanNoun> { N("wisp") };
        lex.PlanNouns["dragon"] = new List<PlanNoun> { N("dragon") };
        Dictionary<string, string> Any(string m) => new(StringComparer.Ordinal) { ["*"] = m };
        lex.ModuleNouns["wing"] = Any("wings");
        lex.ModuleNouns["horn"] = Any("horns.swept");
        lex.ModuleNouns["beak"] = Any("beak");
        lex.ModuleNouns["stone"] = Any("plates.rock");
        lex.ModuleNouns["storm"] = Any("cloud.base");
        lex.ModuleNouns["ember"] = Any("embers");
        lex.ModuleNouns["cinder"] = Any("embers");
        lex.ModuleNouns["fire"] = Any("embers");
        lex.VirtualModules["wings"] = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["quadruped"] = "wings.membrane", ["dragon"] = "wings.membrane", ["serpent"] = "wings.membrane",
            ["biped"] = "wings.feather", ["floater"] = "wings.feather", ["multipod6"] = "wings.fan", ["multipod8"] = "wings.fan",
            ["blob"] = null,
        };
        lex.ElementShapes["faceted"] = "crystal.studs";
        lex.ElementShapes["jagged"] = "embers";
        lex.ElementShapes["bubbled"] = "bubbles";
        lex.ColourWords["copper"] = Hex("#B87333");
        lex.ColourWords["moss"] = Hex("#5D7A3A");
        lex.ColourWords["ember"] = Hex("#E0612F");
        lex.ColourWords["frost"] = Hex("#A8D8F0");
        lex.ColourWords["ash"] = Hex("#6E6A66");
        lex.Negation = new NegationParams { Suffix = "less" };
        lex.Negation.Phrases.AddRange(new[] { "no", "without" });

        c.Abilities["howl_buff"] = "mane.radial";
        c.Abilities["rampage"] = null;
        c.Abilities["wing_buffet"] = "wings";
        return c;
    }

    private static EnemyDefinition Def(string id, string name, string category, long tier, string[]? tags = null,
                                       string narrative = "", string[]? abilities = null, List<SpecialAbility>? resolved = null)
        => new()
        {
            EnemyId = id, Name = name, Tier = tier, Category = category, Behavior = "passive_patrol",
            Ai = new AiPattern("patrol", true, true, 0, 0, false, (abilities ?? Array.Empty<string>()).ToList()),
            Tags = (tags ?? Array.Empty<string>()).ToList(), Narrative = narrative,
            SpecialAbilities = resolved ?? new List<SpecialAbility>(),
        };

    private static SpecialAbility Ability(string id, params string[] tags)
        => new(id, id, 1, tags.ToList(), new System.Text.Json.Nodes.JsonObject(), 0, 0, 0, 0, 0, false, 0, 0);

    private static BodyRecipe Resolve(EnemyDefinition d, BodyConfig? c = null) => BodyResolver.Resolve(d, c ?? Cfg(), Env.Rows);

    private static BodyRecipe Ok(EnemyDefinition d, BodyConfig? c = null)
    {
        var r = Resolve(d, c);
        Assert.False(r.IsMiss, $"{d.EnemyId} resolved to MISS: {r.MissReason}");
        return r;
    }

    private static (float H, float S, float V) Hsv(Color c)
    {
        // An independent HSV (the Godot Color accessors), not the resolver's own helper.
        return (c.H, c.S, c.V);
    }

    // ================================================================================================
    // gate and MISS (spec 2.10 step 0, 3.8, D19)
    // ================================================================================================

    [Fact]
    public void MissingConfigIsTheFirstMiss()
    {
        var r = BodyResolver.Resolve(BodyFixtures.Synthetic("beast", 1), null, Env.Rows);
        Assert.True(r.IsMiss);
        Assert.Equal("body config unavailable", r.MissReason);
        Assert.Equal("MISS body config unavailable", r.Sentence);
    }

    [Theory]
    [InlineData(11, "unknown category 'critter'")]                                 // F12
    [InlineData(12, "category key missing (parsed default 'beast')")]              // F13
    [InlineData(16, "tier 5 outside 1..4 (VisualSize silently used \u00d71.0)")]   // F17
    [InlineData(17, "tier 0 outside 1..4 (VisualSize silently used \u00d71.0)")]   // F18
    public void GateFixturesAreMisses(int index, string reason)
    {
        var d = BodyFixtures.Fixtures[index];
        var r = Resolve(d);
        Assert.True(r.IsMiss);
        Assert.Equal(reason, r.MissReason);
        Assert.Equal("MISS " + reason, r.Sentence);
        Assert.Equal("miss", r.Route);
    }

    [Fact]
    public void JsonMissingIsRefusedEvenThoughBeastIsAKnownCategory()
    {
        var f13 = BodyFixtures.Fixtures[12];
        Assert.Equal("beast", f13.Category);
        Assert.Equal(CategorySource.JsonMissing, f13.CategorySource);
        // The same definition with the category set explicitly passes the gate.
        var explicitBeast = BodyFixtures.Synthetic("beast", 1, f13.EnemyId);
        Assert.False(Resolve(explicitBeast).IsMiss);
    }

    [Fact]
    public void MissRecipeIsTheSpecMarker()
    {
        var d = BodyFixtures.Synthetic("construct", 3, "odd_thing");       // VS = 1.2 x 2.0 = 2.4
        var r = BodyResolver.Miss("because", d);
        Assert.True(r.IsMiss);
        Assert.Equal("because", r.MissReason);
        Assert.Empty(r.Bones);
        Assert.Empty(r.Parts);
        Assert.Equal(IdleVerb.Wobble, r.Idle);
        Assert.Equal(DeathVerb.Shrink, r.Death);
        Assert.Equal("VS", r.Units);
        Assert.Equal(2.4f, r.VisualSize, 5);
        Assert.Equal(2.4f, r.Unit, 5);                                     // RefFrac 1.00 x VS (spec 2.1)
        Assert.True(float.IsNaN(r.Rim));                                   // decision 4
        var maw = r.Sockets.Single(s => s.Socket == BodySocket.Maw);
        var core = r.Sockets.Single(s => s.Socket == BodySocket.Core);
        var bas = r.Sockets.Single(s => s.Socket == BodySocket.Base);
        Assert.Equal(new Vector3(0, 0.55f, 0), maw.RestPoint);             // (0, 0.55 VS, 0) in VS units
        Assert.Equal(new Vector3(0, 0.55f, 0), core.RestPoint);
        Assert.Equal(Vector3.Zero, bas.RestPoint);
        Assert.All(r.Sockets, s => Assert.Equal("root", s.Joint));
        Assert.Equal("MISS because", r.Sentence);
        Assert.Equal(r.ComputeHash(), r.Hash);
    }

    [Fact]
    public void RowNamingAnUnknownPlanIsAMiss()
    {
        var c = Cfg();
        var row = WolfRow("#837E86", 0.3f);
        row.Plan = "hexapod";
        c.Species["odd_wolf"] = row;
        var r = Resolve(Def("odd_wolf", "Odd", "beast", 1), c);
        Assert.True(r.IsMiss);
        Assert.Equal("unknown plan 'hexapod'", r.MissReason);
    }

    [Fact]
    public void RowNamingAnUnknownPartJointOrSwatchIsAMiss()
    {
        var c = Cfg();
        var a = WolfRow("#837E86", 0.3f);
        a.Remove.Add("tail");
        c.Species["a_row"] = a;
        var b = WolfRow("#837E86", 0.3f);
        b.Parts!.Add(Blob("knob", V3(0, 0.6f, 0), V3(0.05f, 0.05f, 0.05f), "spine.7", "fur"));
        c.Species["b_row"] = b;
        var s = WolfRow("#837E86", 0.3f);
        s.Parts!.Add(Blob("knob", V3(0, 0.6f, 0), V3(0.05f, 0.05f, 0.05f), "spine.0", "velvet"));
        c.Species["s_row"] = s;
        var j = WolfRow("#837E86", 0.3f);
        j.Parts!.Add(Blob("knob", V3(0, 0.6f, 0), V3(0.05f, 0.05f, 0.05f), "spine.0", "fur"));
        j.Parts[^1].JoinPart = "nothing";
        c.Species["j_row"] = j;

        Assert.Equal("species a_row.remove names unknown part 'tail'", Resolve(Def("a_row", "A", "beast", 1), c).MissReason);
        Assert.Equal("part 'knob' rides unknown joint 'spine.7'", Resolve(Def("b_row", "B", "beast", 1), c).MissReason);
        Assert.Equal("part 'knob' names unknown swatch 'velvet'", Resolve(Def("s_row", "S", "beast", 1), c).MissReason);
        Assert.Equal("part 'knob' joins unknown part 'nothing'", Resolve(Def("j_row", "J", "beast", 1), c).MissReason);
    }

    [Fact]
    public void InvalidEntryMakesItsDependantAMissWithItsReason()
    {
        var c = Cfg();
        c.Plans["quadruped"].InvalidReason = "plan quadruped: roleMap misses 'pink'";
        var r = Resolve(BodyFixtures.Synthetic("beast", 1), c);
        Assert.True(r.IsMiss);
        Assert.Equal("plan quadruped: roleMap misses 'pink'", r.MissReason);
    }

    [Fact]
    public void RequiredSocketMissingIsAMiss()
    {
        var c = Cfg();
        var row = WolfRow("#837E86", 0.3f);
        row.Sockets.Remove(BodySocket.Maw);
        c.Species["mouthless"] = row;
        Assert.Equal("required socket MAW missing", Resolve(Def("mouthless", "M", "beast", 1), c).MissReason);
    }

    /// <summary>Spec 9.1: an injected exception in each layer is a MISS whose reason names the layer (D19).
    /// Each case breaks exactly the config member that layer reads first.</summary>
    [Fact]
    public void AnExceptionInEachLayerIsAMissNamingTheLayer()
    {
        (string Layer, BodyRecipe R) Case(string layer, Action<BodyConfig> breakIt, EnemyDefinition d)
        {
            var c = Cfg();
            breakIt(c);
            return (layer, BodyResolver.Resolve(d, c, Env.Rows));
        }
        var cases = new[]
        {
            Case("species row", c => c.Species["wolf_grey"].Set = null!, Def("wolf_grey", "Grey", "beast", 1)),
            Case("family template", c => c.Families["wolf"].Nouns = null!, Def("plain_beast", "Plain", "beast", 1)),
            Case("plan noun", c => c.Lexicon.PlanNouns["serpent"] = null!, Def("plain_beast", "Plain", "beast", 1)),
            Case("category default", c => c.Plans["quadruped"].Default = null!, Def("plain_beast", "Plain", "beast", 1)),
            Case("additive layers", c => c.Abilities = null!, Def("plain_beast", "Plain", "beast", 1, abilities: new[] { "rampage" })),
            Case("finishing", c => c.Shading.TierGlow = null!, Def("plain_beast", "Plain", "beast", 1)),
        };
        foreach (var (layer, r) in cases)
        {
            Assert.True(r.IsMiss, $"{layer}: not a MISS");
            Assert.StartsWith(layer + ": ", r.MissReason, StringComparison.Ordinal);
            Assert.StartsWith("MISS " + layer + ": ", r.Sentence, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CodeBuiltDefinitionIsNotMiss()
    {
        var d = BodyFixtures.Synthetic("beast", 1);
        Assert.Equal(CategorySource.Code, d.CategorySource);
        var r = Ok(d);
        Assert.Equal("category", r.Route);
        Assert.Equal("route=category(beast)->quadruped", r.Sentence);
        Assert.Equal("quadruped", r.Plan);
        Assert.Equal(0.7f * 1.0f, r.Unit);                                 // fit 0.70 x VS 1.0 (spec 2.1)
    }

    [Fact]
    public void ResolveIsDeterministic()
    {
        var a = Ok(BodyFixtures.Synthetic("humanoid", 3, "same_one"));
        var b = Ok(BodyFixtures.Synthetic("humanoid", 3, "same_one"));
        Assert.Equal(a.CanonicalText(), b.CanonicalText());
        Assert.Equal(a.Hash, b.Hash);
        Assert.Equal(a.ComputeHash(), a.Hash);
    }

    // ================================================================================================
    // routes: species, template, noun, category
    // ================================================================================================

    [Fact]
    public void InjectedRowChangesTheBodyWithZeroCodeChanges()
    {
        var c = Cfg();
        var d = BodyFixtures.Synthetic("beast", 1, "made_up_beast");
        var derived = Ok(d, c);
        Assert.Equal("category", derived.Route);

        c.Species["made_up_beast"] = WolfRow("#123456", 0.25f);
        var injected = Ok(d, c);
        Assert.Equal("species", injected.Route);
        Assert.Equal("route=species", injected.Sentence);
        Assert.NotEqual(derived.Hash, injected.Hash);
        Assert.Contains(injected.Bones, b => b.Id == "legF.L");            // the row's own anatomy, mirrored
        Assert.Equal(0.25f, injected.Rim, 6);                              // route 1: row rim + TierGlow 0
    }

    [Fact]
    public void SpeciesRowIsAuthoritative()
    {
        // Nothing in layers 2 to 5 runs on a species row: no ladder, no nouns, no element, no colour.
        var c = Cfg();
        c.Species["frost_ember_wolf"] = WolfRow("#837E86", 0.3f);
        var r = Ok(Def("frost_ember_wolf", "Frost Ember Wolf Beak", "beast", 3, tags: new[] { "fire" }), c);
        Assert.Equal("route=species", r.Sentence);
        Assert.Empty(r.Derivation.Added);
        Assert.Null(r.Derivation.Element);
        Assert.Null(r.Derivation.Colour);
        Assert.Equal(0f, r.TierGlow);
        Assert.Equal(Hex("#837E86"), r.Palette["fur"].Srgb);              // no lean, no hue jitter on route 1
    }

    [Fact]
    public void SpeciesRowNeedsNoCategoryRowUnlessItUsesOne()
    {
        // Spec 10 ships categories.construct alone until W5a, yet spec 11's wolf_grey probe and Gate 2 (wave 4, a
        // JSON-only diff) resolve a beast species row. A species row is authoritative (2.10 step 1); its category
        // row supplies only the role swatches and archetype of step 6 and the plan or stance the row leaves out.
        var c = Cfg();
        Assert.True(c.Categories.Remove("beast"));
        c.Species["grey_probe"] = WolfRow("#6B7682", 0.3f);
        var r = Ok(Def("grey_probe", "Grey Probe", "beast", 1), c);
        Assert.Equal("species", r.Route);
        Assert.Equal("route=species", r.Sentence);
        Assert.Empty(r.Notices);
        Assert.DoesNotContain(r.Palette.Keys, k => k.StartsWith("role:", StringComparison.Ordinal));
        Assert.Equal("", r.Archetype);
        Assert.Contains(r.Provenance, p => p.StartsWith("roles none (category 'beast' has no body row", StringComparison.Ordinal));
        Assert.Contains(r.Provenance, p => p.StartsWith("archetype none (category 'beast' has no body row", StringComparison.Ordinal));

        // Every derived route is built from the category, so it is still the MISS it was.
        Assert.Equal("category 'beast' has no body row", Resolve(Def("tidal_eel", "Tidal Eel", "beast", 1), c).MissReason);
        Assert.Equal("category 'beast' has no body row", Resolve(Def("grey_hound", "Grey Hound", "beast", 1), c).MissReason);

        // A species row that DOES reach for its category is a MISS naming what it lacked, never a guess:
        // a module part binds to role:<name> of the definition's own category (D38) ...
        var withModule = WolfRow("#6B7682", 0.3f);
        withModule.Modules.Add(new ModuleRef("ruff.chest"));
        c.Species["ruffed_probe"] = withModule;
        Assert.Matches(@"^part 'ruff\.chest[^']*' names unknown swatch 'role:belly'$",
                       Resolve(Def("ruffed_probe", "Ruffed Probe", "beast", 1), c).MissReason);
        // ... a row with no plan takes the category's ...
        var planless = WolfRow("#6B7682", 0.3f);
        planless.Plan = null;
        c.Species["planless_probe"] = planless;
        Assert.Equal("category 'beast' has no body row", Resolve(Def("planless_probe", "Planless Probe", "beast", 1), c).MissReason);
        // ... and a biped row with no stance of its own takes the category's among five.
        var biped = GolemRow();
        biped.Stance = null;
        c.Species["stanceless_probe"] = biped;
        Assert.Equal("category 'beast' has no body row", Resolve(Def("stanceless_probe", "Stanceless Probe", "beast", 1), c).MissReason);
    }

    [Fact]
    public void TemplateRouteIsAlwaysPrinted()
    {
        var r = Ok(Def("grey_hound", "Grey Hound", "beast", 1));
        Assert.Equal("template:wolf_grey", r.Route);
        Assert.StartsWith("route=template:wolf_grey (family 'wolf' via 'hound' in name)", r.Sentence, StringComparison.Ordinal);
    }

    [Fact]
    public void NarrativeNeverChoosesAPlan()
    {
        // F14 on the in-memory world (spec 2.10): the narrative's plan noun prints a note and votes nothing.
        var r = Ok(Def("moss_hound", "Moss Hound", "beast", 1, narrative: "It coils like a serpent in the reeds."));
        Assert.Equal("route=template:wolf_grey (family 'wolf' via 'hound' in name) \u00b7 colour moss (name) \u00b7 narrative 'serpent' never chooses a plan", r.Sentence);
        Assert.Equal("quadruped", r.Plan);

        // With no family noun, a narrative serpent still cannot outvote the category.
        var plain = Ok(Def("reed_lurker", "Reed Lurker", "beast", 1, narrative: "A serpent, a serpent, a serpent."));
        Assert.Equal("category", plain.Route);
        Assert.Equal("quadruped", plain.Plan);
        Assert.Contains("narrative 'serpent' never chooses a plan", plain.Derivation.Notes);
    }

    [Fact]
    public void FamilyRequiresItsCategory()
    {
        // F15: 'giant' is a titan noun, titan accepts only elemental, so an insect's 'giant' is rejected and
        // printed, and the scan continues to the plan noun.
        var r = Ok(Def("giant_spider", "Giant Spider", "insect", 1));
        Assert.Equal("route=noun:multipod8 ('spider' in name) \u00b7 family 'titan' via 'giant' rejected (category insect not in [elemental])", r.Sentence);
        Assert.Equal(new[] { "family 'titan' via 'giant' rejected (category insect not in [elemental])" }, r.Derivation.RejectedFamilies);

        // The same noun on an elemental is accepted.
        var titan = Ok(Def("giant_spark", "Giant Spark", "elemental", 3));
        Assert.Equal("template:golem_stone", titan.Route);
        Assert.Equal("family 'titan' via 'giant' in name", titan.Derivation.RouteReason);
    }

    [Fact]
    public void TemplateMemberIsTheNearestTierLowerOnTies()
    {
        var c = Cfg();
        c.Families["wolf"].Members.Add(new FamilyMember("wolf_grey", 3));  // members at T1, T2 and T3
        Assert.Equal("template:wolf_dire", Ok(Def("a_wolf", "A Wolf", "beast", 2), c).Route);
        var c2 = Cfg();
        c2.Families["wolf"].Members.Clear();
        c2.Families["wolf"].Members.Add(new FamilyMember("wolf_dire", 3));
        c2.Families["wolf"].Members.Add(new FamilyMember("wolf_grey", 1));
        // T2 is one away from both T1 and T3: the lower tier wins (spec 2.10 step 2).
        Assert.Equal("template:wolf_grey", Ok(Def("a_wolf", "A Wolf", "beast", 2), c2).Route);
    }

    [Fact]
    public void TiesGoToCategoryThenPrecedence()
    {
        // "Knight Spider": biped and multipod8 each get name 1.0 + id 1.0.
        var humanoid = Ok(Def("knight_spider", "Knight Spider", "humanoid", 1));
        Assert.Equal("biped", humanoid.Plan);                               // the category's plan is among the tied
        Assert.Equal("noun:biped", humanoid.Route);

        var insect = Ok(Def("knight_spider", "Knight Spider", "insect", 1));
        Assert.Equal("multipod8", insect.Plan);                             // multipod6 not tied: precedence puts multipod8 before biped
        Assert.Equal("route=noun:multipod8 ('spider' in name)", insect.Sentence);

        var beast = Ok(Def("spider_wyrm", "Spider Wyrm", "beast", 1));
        Assert.Equal("serpent", beast.Plan);                                // precedence: serpent before multipod8

        // Weights, not ties: a name noun (1.0) plus an id noun (1.0) beat a tag noun (0.75).
        var weighted = Ok(Def("tiger_x", "Tiger", "insect", 1, tags: new[] { "spider" }));
        Assert.Equal("quadruped", weighted.Plan);
    }

    [Fact]
    public void SuffixMatchIsRightHeaded()
    {
        // stormhound -> hound (suffix, noun of 4+ letters), printed with 'via'.
        var hound = Ok(Def("stormhound_x", "Stormhound", "beast", 1));
        Assert.Equal("template:wolf_grey", hound.Route);
        Assert.Equal("family 'wolf' via 'stormhound' in name", hound.Derivation.RouteReason);

        // wolfsbane: wolf is a PREFIX, which never matches.
        var bane = Ok(Def("wolfsbane_x", "Wolfsbane", "beast", 1));
        Assert.Equal("category", bane.Route);

        // eel has 3 letters: "steel" must not suffix-match it.
        var steel = Ok(Def("steel_x", "Steel", "beast", 1));
        Assert.Equal("category", steel.Route);

        // F2: a module noun by suffix prints 'via'.
        var beak = Ok(Def("fogbound_terrorbeak", "Fogbound Terrorbeak", "beast", 2));
        Assert.Equal("route=category(beast)->quadruped \u00b7 +ruff.chest (ladder T2) \u00b7 +beak (noun 'beak' via 'terrorbeak' in name)", beak.Sentence);
        Assert.Contains(beak.Parts, p => p.Id == "beak.p" && p.Module == "beak");
    }

    [Fact]
    public void NounRoutePrintsCategoryStanceAndNotes()
    {
        var rider = Ok(Def("copperlash_rider", "Copperlash Rider", "humanoid", 2,
                           tags: new[] { "humanoid", "aggressive", "mid-game", "physical" }, narrative: "A rider in boiled-copper mail."));
        // F3's route piece and colour; the in-memory humanoid has no T2 ladder, so no +armor.plates here.
        Assert.Equal("route=noun:biped/upright ('rider' in name; stance from category humanoid; mounted plan deferred) \u00b7 colour copper (narrative)", rider.Sentence);
        Assert.Equal("upright", rider.Stance);
        Assert.Null(rider.Derivation.Element);                              // physical never leans

        // A biped noun on a non-biped category takes upright and prints no "stance from category".
        var knight = Ok(Def("bone_knight", "Bone Knight", "beast", 1));
        Assert.Equal("route=noun:biped/upright ('knight' in name)", knight.Sentence);
        Assert.Equal(IdleVerb.WeightShift, knight.Idle);                    // the plan's own verbs (spec 2.6)
        Assert.Equal(DeathVerb.ToppleBack, knight.Death);
    }

    // ================================================================================================
    // additive layers
    // ================================================================================================

    [Fact]
    public void LadderIsCumulativeAndDedupedAndHostChecked()
    {
        var c = Cfg();
        c.Categories["dragon"].Ladder[3] = new List<string> { "crest.dorsal", "ruff.chest" };
        c.Categories["dragon"].Ladder[4] = new List<string> { "bubbles" };
        // F4-shaped: serpent from 'wyrm', embers from two nouns and the fire element, deduplicated; bubbles
        // cannot live on a serpent; horns.swept already rides the dragon plan's default but not the serpent's.
        var r = Ok(Def("cinder_wyrm", "Cinder Wyrm", "dragon", 4, tags: new[] { "fire" }), c);
        Assert.Equal("route=noun:serpent ('wyrm' in name) \u00b7 +horns.swept (ladder T2) \u00b7 +embers (noun 'cinder' in name; noun 'fire' in tags; element fire: jagged; deduplicated) \u00b7 -crest.dorsal dropped (ladder T3; plan serpent cannot host) \u00b7 -ruff.chest dropped (ladder T3; plan serpent cannot host) \u00b7 -bubbles dropped (ladder T4; plan serpent cannot host) \u00b7 element fire (tags)", r.Sentence);
        Assert.Contains("[body] module 'bubbles' dropped: plan serpent cannot host", r.Notices);
        Assert.Single(r.Parts, p => p.Module == "embers");
    }

    [Fact]
    public void AlreadyPresentOnThePlanDefaultInMemory()
    {
        // hoard_keeper's case on the in-memory world: the dragon plan default applies horns.swept itself.
        var r = Ok(BodyFixtures.HoardKeeper);
        Assert.Equal("route=category(dragon)->dragon \u00b7 horns.swept already present (ladder T2)", r.Sentence);
        Assert.Single(r.Parts, p => p.Module == "horns.swept");
    }

    [Fact]
    public void NegationRemovesTaggedTemplateParts()
    {
        // F10: the negated module's tagged bones and parts go, and so does every part riding a removed bone.
        var r = Ok(Def("wingless_drake", "Wingless Drake", "beast", 3));
        Assert.Equal("route=template:inferno_drake (family 'drake' in name) \u00b7 -wings.membrane (negation 'wingless' in name): bones wing.R, wing.L; parts wing.R, wing.L, wingarm.R, wingarm.L removed", r.Sentence);
        var removed = Assert.Single(r.Derivation.Removed);
        Assert.Equal("wings.membrane", removed.Module);
        Assert.Equal("negation 'wingless' in name", removed.Source);
        Assert.Equal(new[] { "wing.R", "wing.L" }, removed.Bones);
        Assert.Equal(new[] { "wing.R", "wing.L", "wingarm.R", "wingarm.L" }, removed.Parts);
        Assert.DoesNotContain(r.Bones, b => b.Role == BoneRole.Wing);
        Assert.DoesNotContain(r.Parts, p => p.Id.StartsWith("wing", StringComparison.Ordinal));
        Assert.Contains(r.Parts, p => p.Id == "horn.L");                  // untagged-by-wings parts stay
    }

    [Fact]
    public void NegationPhraseInTheNarrativeAndACollectedModule()
    {
        var r = Ok(Def("plain_drake", "Plain Drake", "beast", 3, narrative: "Born with no horn at all."));
        var removed = Assert.Single(r.Derivation.Removed);
        Assert.Equal("horns.swept", removed.Module);
        Assert.Equal("negation 'no horn' in narrative", removed.Source);
        Assert.Equal(new[] { "horn.R", "horn.L" }, removed.Parts);
        // The narrative's own 'horn' was also collected (step 5c) - negation removes it again, so it is
        // neither added nor already present.
        Assert.DoesNotContain(r.Derivation.Added, a => a.Module == "horns.swept");
        Assert.DoesNotContain(r.Derivation.AlreadyPresent, a => a.Module == "horns.swept");
        Assert.DoesNotContain(r.Parts, p => p.Module == "horns.swept");
    }

    [Fact]
    public void VirtualWingsResolvePerPlanAndDropOnBlob()
    {
        var quad = Ok(Def("winged_x", "Wing Beast", "beast", 1));
        Assert.Contains(quad.Derivation.Added, a => a.Module == "wings.membrane" && a.Source == "noun 'wing' in name");
        var blob = Ok(Def("winged_y", "Wing Glob", "ooze", 1));
        Assert.Contains(blob.Derivation.Dropped, x => x.Module == "wings" && x.Reason == "plan blob cannot host");
        Assert.Contains(blob.Notices, n => n.Contains("virtual module 'wings'", StringComparison.Ordinal));
        // An ability can name the virtual module too.
        var buffet = Ok(Def("buffet_x", "Plain", "beast", 1, abilities: new[] { "wing_buffet" }));
        Assert.Contains(buffet.Derivation.Added, a => a.Module == "wings.membrane" && a.Source == "ability wing_buffet");
    }

    [Fact]
    public void VirtualWingsDropMergesItsSourcesInCollectionOrder()
    {
        // Spec 2.10 step 5: a duplicate merges into its first occurrence with every source listed, and the
        // virtual module is no exception. The ladder (5a) is collected before the name noun (5c) and the
        // ability (5d), so its drop is listed first.
        var c = Cfg();
        c.Categories["ooze"].Ladder[1] = new List<string> { "ruff.chest" };      // quadruped/dragon only: blob cannot host it
        var r = Ok(Def("wing_glob", "Wing Glob", "ooze", 1, abilities: new[] { "wing_buffet" }), c);
        Assert.Equal(new[]
        {
            ("ruff.chest", "ladder T1", "plan blob cannot host"),
            ("wings", "noun 'wing' in name; ability wing_buffet; deduplicated", "plan blob cannot host"),
        }, r.Derivation.Dropped);
        Assert.EndsWith("-ruff.chest dropped (ladder T1; plan blob cannot host) \u00b7 -wings dropped (noun 'wing' in name; ability wing_buffet; deduplicated; plan blob cannot host)", r.Sentence, StringComparison.Ordinal);
    }

    [Fact]
    public void UnmappedAbilityIsACountedNotice()
    {
        var r = Ok(Def("odd_beast", "Plain", "beast", 1, abilities: new[] { "mystery_move", "rampage", "howl_buff" }));
        Assert.Contains("[body] unmapped ability 'mystery_move'", r.Notices);
        Assert.DoesNotContain(r.Notices, n => n.Contains("rampage", StringComparison.Ordinal));   // null is "none": silent
        Assert.Equal(new[] { ("mane.radial", "ability howl_buff") }, r.Derivation.Added);
    }

    [Fact]
    public void OneWordOneLean()
    {
        // F1: 'frost' has a visual row, so it leans as an element and never as a colour word.
        var r = Ok(Def("frost_wolf", "Frost Wolf", "beast", 2, tags: new[] { "wolf", "aggressive", "mid-game" }));
        Assert.Equal("route=template:wolf_dire (family 'wolf' in name) \u00b7 +crystal.studs (element frost: faceted) \u00b7 element frost (name)", r.Sentence);
        Assert.Null(r.Derivation.Colour);
        Assert.Empty(r.Derivation.IgnoredColours);
    }

    [Fact]
    public void ColourWordFeedsElementRoles()
    {
        // F6: nothing leans, so =element roles take the colour word's hex (spec 4.3 order), and glow is
        // emissive, so the hue jitter leaves it exactly #E0612F.
        var r = Ok(Def("ember_wisp", "Ember Wisp", "elemental", 2));
        Assert.Equal("route=noun:floater ('wisp' in name) \u00b7 +core.gem (ladder T2) \u00b7 +embers (noun 'ember' in name) \u00b7 colour ember (name)", r.Sentence);
        var glow = r.Palette["role:glow"];
        Assert.Equal(MatClass.Gloss, glow.Mat);
        Assert.Equal(0.9f, glow.Emit);
        Assert.Equal(Hex("#E0612F"), glow.Srgb);
        Assert.Equal(Hex("#E0612F"), r.Palette["role:flame"].Srgb);
        Assert.Equal(MatClass.Flame, r.Palette["role:flame"].Mat);
        Assert.Equal("volatile", r.Archetype);                              // element form, nothing leans: the fallback
    }

    [Fact]
    public void ElementWinsOverFallbackAndArchetypeFollowsIt()
    {
        var r = Ok(Def("fire_spark", "Spark", "elemental", 1, tags: new[] { "fire" }));
        var fire = Env.Rows.Resolve(new[] { "fire" });
        // The emissive glow takes the element hue at its own value (spec 4.3) - here the element colour itself,
        // through one HSV round trip, so within float noise.
        var glow = r.Palette["role:glow"].Srgb;
        Assert.Equal(fire.Hue.R / 255f, glow.R, 4);
        Assert.Equal(fire.Hue.G / 255f, glow.G, 4);
        Assert.Equal(fire.Hue.B / 255f, glow.B, 4);
        Assert.Equal(fire.Archetype, r.Archetype);
        Assert.Equal("pressure", r.Archetype);                              // visual-rows.json: fire is pressure
    }

    [Fact]
    public void ElementInputOrderIsFixed()
    {
        // tags come first: poison (tags) outweighs frost (name) at equal rank.
        var a = Ok(Def("frost_slime", "Frost Slime", "ooze", 1, tags: new[] { "poison" }));
        Assert.Equal(("poison", "tags"), a.Derivation.Element);
        // ability tags come before name words: fire (ability) outweighs frost (name).
        var b = Ok(Def("frost_thing", "Frost Thing", "beast", 1, abilities: new[] { "flare" },
                       resolved: new List<SpecialAbility> { Ability("flare", "fire") }));
        Assert.Equal(("fire", "ability flare"), b.Derivation.Element);
        // name words last, but they count.
        var c = Ok(Def("frost_thing", "Frost Thing", "beast", 1));
        Assert.Equal(("frost", "name"), c.Derivation.Element);
    }

    [Fact]
    public void OnlyTheFirstColourWordApplies()
    {
        var r = Ok(Def("copper_scav", "Copper Scav", "humanoid", 1,
                       narrative: "Ash-caked skin and copper fingers, moss in the hair, ash again."));
        Assert.Equal(("copper", "name"), r.Derivation.Colour);
        Assert.Equal(new[] { ("ash", "narrative"), ("moss", "narrative") }, r.Derivation.IgnoredColours);
        Assert.EndsWith("colour copper (name) \u00b7 colour 'ash' (narrative) ignored: one colour word per body \u00b7 colour 'moss' (narrative) ignored: one colour word per body", r.Sentence, StringComparison.Ordinal);
        // The body role is lerped 0.5 toward copper in sRGB, and the hue jitter keeps value: by hand,
        // (#7A6452 + #B87333) / 2 = (153, 107.5, 66.5) / 255, whose HSV value is 153 / 255 = 0.6.
        Assert.Equal(0.6f, Hsv(r.Palette["role:body"].Srgb).V, 4);
    }

    // ================================================================================================
    // palette roles (D38)
    // ================================================================================================

    [Fact]
    public void TemplateRoleKeysDoNotCollide()
    {
        // An in-memory golem_stone copy with cloud.base added: the cloud reads role:light (the construct
        // row's #A8969A) while the template's own cap keeps light (#8E7D80). The hue jitter rotates hue only,
        // so saturation and value pin each swatch's source.
        var r = Ok(Def("storm_golem", "Storm Golem", "construct", 3));
        Assert.Equal("template:golem_stone", r.Route);
        var cloud = Assert.Single(r.Parts, p => p.Module == "cloud.base");
        Assert.Equal("role:light", cloud.Swatch);
        Assert.Equal("light", r.Parts.Single(p => p.Id == "cap").Swatch);
        var role = Hsv(r.Palette["role:light"].Srgb);
        var own = Hsv(r.Palette["light"].Srgb);
        var roleWant = Hsv(Hex("#A8969A"));
        var ownWant = Hsv(Hex("#8E7D80"));
        Assert.Equal(roleWant.V, role.V, 4);
        Assert.Equal(roleWant.S, role.S, 4);
        Assert.Equal(ownWant.V, own.V, 4);
        Assert.Equal(ownWant.S, own.S, 4);
    }

    [Fact]
    public void EveryRecipeCarriesTheTwelveRoles()
    {
        var r = Ok(BodyFixtures.Synthetic("undead", 2));
        foreach (var role in PaletteRoles) Assert.True(r.Palette.ContainsKey("role:" + role), role);
        Assert.All(r.Parts, p => Assert.StartsWith("role:", p.Swatch, StringComparison.Ordinal));
        // Aliases: mane = belly, horn = bone (the in-memory palette), before the per-body hue jitter.
        Assert.Equal(Hsv(r.Palette["role:belly"].Srgb).V, Hsv(r.Palette["role:mane"].Srgb).V, 5);
    }

    [Fact]
    public void AliasValueScalesAndCyclesAreMisses()
    {
        var c = Cfg();
        c.Categories["ooze"].Palette["belly"] = Alias("body", 0.5f);
        var r = Ok(BodyFixtures.Synthetic("ooze", 1), c);
        Assert.Equal(Hsv(Hex("#7A6452")).V * 0.5f, Hsv(r.Palette["role:belly"].Srgb).V, 4);

        var cyc = Cfg();
        cyc.Categories["ooze"].Palette["belly"] = Alias("mane");        // mane = belly = mane
        var m = Resolve(BodyFixtures.Synthetic("ooze", 1), cyc);
        Assert.True(m.IsMiss);
        Assert.Contains("alias cycle", m.MissReason, StringComparison.Ordinal);
    }

    // ================================================================================================
    // the lean predicate (spec 2.4 leanMinSaturation, 2.10 5e, 4.3)
    // ================================================================================================

    [Fact]
    public void LeanRuleIsOnePredicate()
    {
        var cfg = Cfg();
        var rows = Env.Rows;
        // Spec 2.4: on the shipped rows the predicate fails for exactly these, and for MISS.
        var expectedNoLean = new SortedSet<string>(StringComparer.Ordinal) { "physical", "slashing", "piercing", "crushing", "air", "invisible" };
        var got = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var key in rows.Keys)
        {
            Assert.True(rows.TryGet(key, out var row));
            var leans = BodyResolver.Leans(row, cfg);
            if (!leans) got.Add(row.Key);

            // Step 5e reads the same predicate: a tag on that row leans the derived body iff Leans says so...
            var r = Ok(Def("lean_probe", "", "beast", 1, tags: new[] { row.Key }), cfg);
            Assert.Equal(leans, r.Derivation.Element is not null);
            // ...and so does the palette of 4.3.
            Assert.Equal(leans, r.Provenance.Contains($"palette leans toward element {row.Key}"));
        }
        Assert.Equal(expectedNoLean, got);
        Assert.False(BodyResolver.Leans(rows.Miss, cfg));                  // magenta is saturated, and still never leans

        // The threshold is data: raised above frost's saturation (0.608), frost stops leaning.
        Assert.True(rows.TryGet("frost", out var frost));
        cfg.Shading.LeanMinSaturation = 0.61f;
        Assert.False(BodyResolver.Leans(frost, cfg));
        cfg.Shading.LeanMinSaturation = 0.60f;
        Assert.True(BodyResolver.Leans(frost, cfg));

        // "at least" (spec 2.4): a row exactly at the threshold leans, one float step above it does not. The
        // threshold is frost's HSV saturation by its definition, (max - min) / max over the 0..255 channels.
        var (hr, hg, hb) = frost.Hue;
        var max = Math.Max(hr, Math.Max(hg, hb));
        var min = Math.Min(hr, Math.Min(hg, hb));
        var exact = (max - min) / (float)max;
        cfg.Shading.LeanMinSaturation = exact;
        Assert.True(BodyResolver.Leans(frost, cfg));
        cfg.Shading.LeanMinSaturation = MathF.BitIncrement(exact);
        Assert.False(BodyResolver.Leans(frost, cfg));
    }

    // ================================================================================================
    // tier (spec 4.1) and caps (spec 2.4 caps)
    // ================================================================================================

    [Fact]
    public void TemplateAppliesOnlyTheTierDelta()
    {
        // A T3 wolf takes wolf_dire (T2): dT = +1. Spec 4.1: thickness x 1.12, leg z x 1.08,
        // TierGlow = tierGlow[2] - tierGlow[1] = 0.35 - 0.15 = 0.20, rim 0.30 + 0.20; no ladder.
        var r = Ok(Def("old_wolf", "Old Wolf", "beast", 3));
        Assert.Equal("template:wolf_dire", r.Route);
        Assert.Equal(0.20f, r.TierGlow, 5);
        Assert.Equal(0.50f, r.Rim, 5);
        Assert.Empty(r.Derivation.Added);                                  // beast's T2/T3 ladder never runs on a template
        var leg = (LoftDef)r.Parts.Single(p => p.Id == "legF.R");
        Assert.Equal(0.112f, leg.Prof[0].A, 5);
        Assert.Equal(0.0896f, leg.Prof[1].B, 5);
        var bone = r.Bones.Single(b => b.Id == "legF.R");
        Assert.Equal(0.216f, bone.Ctrl[0].Z, 5);
        Assert.Equal(0.216f, bone.Foot!.Value.Z, 5);
        Assert.Equal(-0.216f, r.Bones.Single(b => b.Id == "legF.L").Ctrl[0].Z, 5);
        // The LIMB.F foot socket moves with the widened foot.
        Assert.Equal(0.216f, r.Sockets.Single(s => s.Socket == BodySocket.LimbF).RestPoint.Z, 5);
        // Head x (1 - 0.05): the skull blob, 0.1 about the head joint (0.3, 0.5, 0).
        var skull = (BlobDef)r.Parts.Single(p => p.Id == "skull");
        Assert.Equal(0.095f, skull.Radii.X, 5);
        Assert.Equal(0.3f + 0.1f * 0.95f, skull.Center.X, 5);

        // The same wolf at its member's own tier changes nothing.
        var same = Ok(Def("young_wolf", "Young Wolf", "beast", 2));
        Assert.Equal(0f, same.TierGlow, 6);
        Assert.Equal(0.1f, ((LoftDef)same.Parts.Single(p => p.Id == "legF.R")).Prof[0].A, 6);
    }

    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void TemplateAppliesOnlyTheTierDeltaToCounts()
    {
        // [GATE] needs W1b's BodyGeometry.Expand. Spec 4.1: a template scales generator counts by
        // (1 + 0.35 dT), clamped to 1.5 x the declared upper bound (spec 2.4). By hand, for a clump declared
        // (4, 4): dT 0 -> 4; dT +1 -> 4 x 1.35 = 5.4 -> 5; dT +2 -> 4 x 1.70 = 6.8, capped at floor(4 x 1.5) = 6.
        var c = Cfg();
        c.Species["wolf_dire"].Parts!.Add(new ClumpSpec
        {
            Id = "ruff", Count = (4, 4), Anchor = new Vector3[] { V3(0.2f, 0.6f, 0), V3(0f, 0.6f, 0) },
            Dir = V3(0.4f, -0.85f, 0), Len = (0.17f, 0.17f), Radius = 0.1f, Rides = "spine.0", Swatch = "fur",
        });
        int Copies(BodyRecipe r) => r.Parts.Count(p => p.Group == "ruff");
        Assert.Equal(4, Copies(Ok(Def("a_wolf", "A Wolf", "beast", 2), c)));       // wolf_dire T2: dT 0
        Assert.Equal(5, Copies(Ok(Def("a_wolf", "A Wolf", "beast", 3), c)));       // dT +1
        Assert.Equal(6, Copies(Ok(Def("a_wolf", "A Wolf", "beast", 4), c)));       // dT +2, capped
        // The species row itself is authored per tier and never scales (spec 4.1).
        Assert.Equal(4, Copies(Ok(Def("wolf_dire", "Dire Wolf", "beast", 4), c)));
    }

    [Fact]
    public void StanceThicknessAndDerivedLimbThicknessScaleTheLimbProfiles()
    {
        // Spec 2.6: the chosen stance's per-role thickness (heavy {Leg 1.4}) multiplies the plan default's limb
        // profiles; spec 4.1: a derived route multiplies leg and arm thickness again by (1 + 0.12 (T - 1)).
        // By hand from the loft's 0.10 / 0.08 key: construct T1 (heavy) 0.14 / 0.112; T2 0.14 x 1.12 = 0.1568;
        // humanoid T1 (upright, no multiplier) 0.10.
        var c = Cfg();
        var biped = c.Plans["biped"];
        biped.Default.Bones.Add(Bone("leg.R", BoneRole.Leg,
            new Vector3[] { V3(0, 0.40f, 0.13f), V3(0.02f, 0.24f, 0.16f), V3(0, 0.08f, 0.17f), V3(0.09f, 0.03f, 0.17f) },
            new[] { 0, 1, 2 }, "spine", 0, mirror: true, foot: V3(0.05f, 0, 0.17f)));
        biped.Default.Parts.Add(new LoftSpec { Id = "leg.R", Bone = "leg.R", Mirror = true, Swatch = "body",
                                               Prof = new[] { new ProfileKey(0, 0.10f, 0.08f), new ProfileKey(1, 0.05f, 0.05f) } });
        biped.Stances["heavy"].Thickness[BoneRole.Leg] = 1.4f;

        LoftDef Leg(BodyRecipe r, string id) => (LoftDef)r.Parts.Single(p => p.Id == id);
        var t1 = Ok(BodyFixtures.Synthetic("construct", 1), c);
        Assert.Equal("heavy", t1.Stance);
        Assert.Equal(0.14f, Leg(t1, "leg.R").Prof[0].A, 5);
        Assert.Equal(0.112f, Leg(t1, "leg.R").Prof[0].B, 5);
        Assert.Equal(0.14f, Leg(t1, "leg.L").Prof[0].A, 5);                // the mirror twin too
        var t2 = Ok(BodyFixtures.Synthetic("construct", 2), c);
        Assert.Equal(0.1568f, Leg(t2, "leg.R").Prof[0].A, 5);
        Assert.Equal(0.10f, Leg(Ok(BodyFixtures.Synthetic("humanoid", 1), c), "leg.R").Prof[0].A, 6);
    }

    [Fact]
    public void EmptyStanceOnASingleStancePlanTakesThatStance()
    {
        // Spec 2.4 categories.stance: "" is written "for a plan with one stance", and spec 2.10 step 3 gives
        // every non-biped plan "the plan's single stance". A blob plan with one named stance must use it.
        var c = Cfg();
        var only = new StanceDef();
        only.Bones.Add(Bone("spine", BoneRole.Spine, new Vector3[] { V3(-0.2f, 0.3f, 0), V3(0.3f, 0.3f, 0) }, new[] { 0 }));
        c.Plans["blob"].Stances["only"] = only;
        var r = Ok(BodyFixtures.Synthetic("ooze", 1), c);
        Assert.Equal("only", r.Stance);
        Assert.Equal(V3(-0.2f, 0.3f, 0), r.Bones.Single(b => b.Id == "spine").Ctrl[0]);
        Assert.Equal("route=category(ooze)->blob", r.Sentence);            // a stance prints only for biped
    }

    [Fact]
    public void DerivedRoutesTakeTheWholeTierGlow()
    {
        Assert.Equal(0.60f, Ok(BodyFixtures.Synthetic("humanoid", 4)).TierGlow, 6);
        Assert.Equal(0.15f, Ok(BodyFixtures.Synthetic("humanoid", 2)).TierGlow, 6);
        Assert.True(float.IsNaN(Ok(BodyFixtures.Synthetic("humanoid", 2)).Rim));   // decision 4: the mesher's rule
    }

    [Fact]
    public void SkirtClampsAreListed()
    {
        // beast T1: VS 1.0, hurtbox 0.4, Unit 0.70. Cap = 1.1 x 0.4 = 0.44 tiles = 0.44 / 0.7 plan units.
        // A skirt blob at the origin with horizontal radii 1.0 is scaled by that cap; its height is kept.
        var c = Cfg();
        var row = WolfRow("#837E86", 0.3f);
        var skirt = Blob("hem", V3(0, 0.1f, 0), V3(1.0f, 0.1f, 1.0f), "spine.0", "fur");
        skirt.Skirt = true;
        row.Parts!.Add(skirt);
        row.Parts.Add(new SlabSpec { Id = "apron", Center = V3(0.1f, 0.2f, 0), Half = V3(0.1f, 0.1f, 0.1f), Bevel = 0f, Rides = "spine.0", Swatch = "fur", Skirt = true });
        c.Species["hem_wolf"] = row;
        var r = Ok(Def("hem_wolf", "Hem", "beast", 1), c);
        var hem = (BlobDef)r.Parts.Single(p => p.Id == "hem");
        var want = 0.44f / 0.7f;
        Assert.Equal(want, hem.Radii.X, 5);
        Assert.Equal(want, hem.Radii.Z, 5);
        Assert.Equal(0.1f, hem.Radii.Y, 6);
        var clamp = Assert.Single(r.Clamps);                               // the apron (reach 0.2) is inside the cap
        Assert.StartsWith("skirt hem: horizontal extent 0.7 > 0.44 tiles", clamp, StringComparison.Ordinal);
    }

    // ================================================================================================
    // symmetry (spec 2.10 step 6)
    // ================================================================================================

    private static BodyRecipe WithParts(Action<SpeciesRow> edit)
    {
        var c = Cfg();
        var row = WolfRow("#837E86", 0.3f);
        edit(row);
        c.Species["sym_probe"] = row;
        return Ok(Def("sym_probe", "Probe", "beast", 1), c);
    }

    [Fact]
    public void SymmetryIsDerived()
    {
        // Mirrored pairs plus midline parts: symmetric.
        Assert.True(WithParts(_ => { }).Symmetric);
        // A midline facet with no jitter is still symmetric; with jitter it is not.
        Assert.True(WithParts(r => r.Parts!.Add(new FacetSpec { Id = "gem", Center = V3(0.1f, 0.7f, 0), Radius = 0.05f, Rides = "spine.0", Swatch = "fur" })).Symmetric);
        Assert.False(WithParts(r => r.Parts!.Add(new FacetSpec { Id = "gem", Center = V3(0.1f, 0.7f, 0), Radius = 0.05f, Jitter = 0.2f, Rides = "spine.0", Swatch = "fur" })).Symmetric);
        // Two jittered midline facets at one spot are each other's point-mirror, and still asymmetric: facet
        // jitter is hashed by id, so their surfaces differ (spec 2.10 step 6: "no facet jitter").
        Assert.False(WithParts(r =>
        {
            r.Parts!.Add(new FacetSpec { Id = "gem0", Center = V3(0.1f, 0.7f, 0), Radius = 0.05f, Jitter = 0.2f, Rides = "spine.0", Swatch = "fur" });
            r.Parts.Add(new FacetSpec { Id = "gem1", Center = V3(0.1f, 0.7f, 0), Radius = 0.05f, Jitter = 0.2f, Rides = "spine.0", Swatch = "fur" });
        }).Symmetric);
        // An unmirrored off-midline part (what a clump with lat or a scatter emits) has no twin.
        Assert.False(WithParts(r => r.Parts!.Add(Blob("tuft", V3(0, 0.7f, 0.1f), V3(0.02f, 0.02f, 0.02f), "spine.0", "fur"))).Symmetric);
        // A rotation about X on the midline breaks it; a mirrored rotated pair does not.
        Assert.False(WithParts(r => r.Parts!.Add(new BlobSpec { Id = "tilt", Center = V3(0, 0.7f, 0), Radii = V3(0.1f, 0.02f, 0.05f), Rot = V3(20, 0, 0), Rides = "spine.0", Swatch = "fur" })).Symmetric);
        Assert.True(WithParts(r => r.Parts!.Add(new BlobSpec { Id = "fin.R", Center = V3(0, 0.7f, 0.1f), Radii = V3(0.1f, 0.02f, 0.05f), Rot = V3(20, 10, 5), Mirror = true, Rides = "spine.0", Swatch = "fur" })).Symmetric);
        // A hand-built "twin" that is not the mirror (wrong z) does not count.
        Assert.False(WithParts(r =>
        {
            r.Parts!.Add(Blob("ear.R", V3(0.3f, 0.8f, 0.1f), V3(0.02f, 0.05f, 0.02f), "head.0", "fur"));
            r.Parts.Add(Blob("ear.L", V3(0.3f, 0.8f, -0.12f), V3(0.02f, 0.05f, 0.02f), "head.0", "fur"));
        }).Symmetric);
    }

    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void MidlineClumpWithLateralSpreadIsAsymmetric()
    {
        // [GATE] needs W1b's BodyGeometry.Expand: a clump on the midline with lat scatters its tufts off it.
        var r = WithParts(row => row.Parts!.Add(new ClumpSpec
        {
            Id = "ruff", Count = (6, 6), Anchor = new Vector3[] { V3(0.2f, 0.6f, 0), V3(0f, 0.6f, 0) }, Lateral = 0.18f,
            Dir = V3(0.4f, -0.85f, 0), Len = (0.17f, 0.17f), Radius = 0.1f, Rides = "spine.0", Swatch = "fur",
        }));
        Assert.False(r.Symmetric);
        Assert.Equal(BodyGenKind.Clump, r.GeneratorKinds["ruff"]);
        Assert.All(r.Parts.Where(p => p.Group == "ruff"), p => Assert.Equal(StableSeedHash($"sym_probe:{p.Id}"), p.PieceHash));
    }

    private static float StableSeedHash(string key) => StableSeed.Hash01(key);

    [Fact]
    public void PieceHashIsTheFinalIdsSeed()
    {
        var r = Ok(Def("grey_hound", "Grey Hound", "beast", 1));
        var left = r.Parts.Single(p => p.Id == "legF.L");
        var right = r.Parts.Single(p => p.Id == "legF.R");
        Assert.Equal(StableSeed.Hash01("grey_hound:legF.L"), left.PieceHash);
        Assert.Equal(StableSeed.Hash01("grey_hound:legF.R"), right.PieceHash);
        Assert.NotEqual(left.PieceHash, right.PieceHash);
    }

    [Fact]
    public void BonesAreParentsFirstWithTwinsAfterTheirSide()
    {
        var r = Ok(Def("grey_hound", "Grey Hound", "beast", 1));
        Assert.Equal(new[] { "spine", "head", "legF.R", "legF.L" }, r.Bones.Select(b => b.Id));
        Assert.Equal(new[] { "root", "spine.0", "head.0", "legF.R.0", "legF.R.1", "legF.R.2", "legF.L.0", "legF.L.1", "legF.L.2" },
                     BodyRules.JointOrder(r));

        // Two mirrored pairs, and a child authored BEFORE its parent: each twin follows its own side (F10's
        // "wing.R, wing.L" order), and the child moves behind the parent it hangs from (spec 5.1).
        var c = Cfg();
        var row = WolfRow("#837E86", 0.3f);
        row.Bones!.Insert(0, Bone("tail", BoneRole.Tail, new Vector3[] { V3(-0.3f, 0.5f, 0), V3(-0.6f, 0.4f, 0) }, new[] { 0 }, "spine", 0));
        row.Bones.Add(Bone("legH.R", BoneRole.LegHind,
            new Vector3[] { V3(-0.2f, 0.45f, 0.2f), V3(-0.22f, 0.3f, 0.2f), V3(-0.2f, 0.12f, 0.2f), V3(-0.24f, 0.02f, 0.2f) },
            new[] { 0, 1, 2 }, "spine", 0, mirror: true, foot: V3(-0.2f, 0, 0.2f)));
        c.Species["two_pairs"] = row;
        var two = Ok(Def("two_pairs", "Two", "beast", 1), c);
        Assert.Equal(new[] { "spine", "tail", "head", "legF.R", "legF.L", "legH.R", "legH.L" }, two.Bones.Select(b => b.Id));
    }

    // ================================================================================================
    // the sentence formatter, pinned on spec 2.10's own text (F2, F4, F11)
    // ================================================================================================

    [Fact]
    public void FormatterPrintsF2()
    {
        var d = new BodyDerivation { Route = "category", RouteReason = "beast", Plan = "quadruped" };
        d.Added.Add(("ruff.chest", "ladder T2"));
        d.Added.Add(("beak", "noun 'beak' via 'terrorbeak' in name"));
        d.Collected.AddRange(new[] { "ruff.chest", "beak" });
        Assert.Equal("route=category(beast)->quadruped \u00b7 +ruff.chest (ladder T2) \u00b7 +beak (noun 'beak' via 'terrorbeak' in name)", d.ToSentence());
    }

    [Fact]
    public void FormatterPrintsF4()
    {
        var d = new BodyDerivation { Route = "noun:serpent", RouteReason = "'wyrm' in name", Plan = "serpent" };
        foreach (var (m, s) in new[] { ("horns.swept", "ladder T2"), ("eyes.glow", "ladder T3"), ("spines.back", "ladder T4"),
                                       ("embers", "noun 'cinder' in name; noun 'fire' in tags; element fire: jagged; deduplicated") })
        {
            d.Added.Add((m, s));
            d.Collected.Add(m);
        }
        d.Dropped.Add(("crest.dorsal", "ladder T3", "plan serpent cannot host"));
        d.Dropped.Add(("tail.fin", "ladder T4", "plan serpent cannot host"));
        d.Element = ("fire", "tags");
        Assert.Equal("route=noun:serpent ('wyrm' in name) \u00b7 +horns.swept (ladder T2) \u00b7 +eyes.glow (ladder T3) \u00b7 +spines.back (ladder T4) \u00b7 +embers (noun 'cinder' in name; noun 'fire' in tags; element fire: jagged; deduplicated) \u00b7 -crest.dorsal dropped (ladder T3; plan serpent cannot host) \u00b7 -tail.fin dropped (ladder T4; plan serpent cannot host) \u00b7 element fire (tags)", d.ToSentence());
    }

    [Fact]
    public void FormatterPrintsF11()
    {
        var d = new BodyDerivation { Route = "category", RouteReason = "humanoid", Plan = "biped", Stance = "upright" };
        foreach (var (m, s) in new[] { ("armor.plates", "ladder T2"), ("hood.cowl", "ladder T3"), ("aura.flame", "ladder T4") })
        {
            d.Added.Add((m, s));
            d.Collected.Add(m);
        }
        d.Dropped.Add(("mane.radial", "ability howl_buff", "plan biped cannot host"));
        d.Dropped.Add(("horns.ram", "ability charge_attack", "plan biped cannot host"));
        d.Colour = ("copper", "name");
        d.IgnoredColours.Add(("ash", "narrative"));
        Assert.Equal("route=category(humanoid)->biped/upright \u00b7 +armor.plates (ladder T2) \u00b7 +hood.cowl (ladder T3) \u00b7 +aura.flame (ladder T4) \u00b7 -mane.radial dropped (ability howl_buff; plan biped cannot host) \u00b7 -horns.ram dropped (ability charge_attack; plan biped cannot host) \u00b7 colour copper (name) \u00b7 colour 'ash' (narrative) ignored: one colour word per body", d.ToSentence());
    }

    [Fact]
    public void FormatterGroupsConsecutiveModulesOfOneSource()
    {
        // Spec 2.10 piece 4, on F5's and F8's own sentences: consecutive modules with the same single source
        // share one "(ladder T3)"; the [LIB] pins print the same text from the shipped data.
        var f5 = new BodyDerivation { Route = "noun:biped", RouteReason = "'warden' in name; stance from category undead", Plan = "biped", Stance = "hunched" };
        foreach (var (m, s) in new[] { ("spines.back", "ladder T2"), ("hood.cowl", "ladder T3"), ("eyes.glow", "ladder T3") })
        {
            f5.Added.Add((m, s));
            f5.Collected.Add(m);
        }
        Assert.Equal("route=noun:biped/hunched ('warden' in name; stance from category undead) \u00b7 +spines.back (ladder T2) \u00b7 +hood.cowl, +eyes.glow (ladder T3)", f5.ToSentence());

        var f8 = new BodyDerivation { Route = "noun:biped", RouteReason = "'sentinel' in name; stance from category construct", Plan = "biped", Stance = "heavy" };
        foreach (var (m, s) in new[] { ("core.eye", "ladder T1"), ("plates.rock", "ladder T2; noun 'stone' in name; deduplicated"),
                                       ("pauldrons.slab", "ladder T3"), ("bracers.slab", "ladder T3") })
        {
            f8.Added.Add((m, s));
            f8.Collected.Add(m);
        }
        Assert.Equal("route=noun:biped/heavy ('sentinel' in name; stance from category construct) \u00b7 +core.eye (ladder T1) \u00b7 +plates.rock (ladder T2; noun 'stone' in name; deduplicated) \u00b7 +pauldrons.slab, +bracers.slab (ladder T3)", f8.ToSentence());
    }

    [Fact]
    public void FormatterGroupsOnlyConsecutiveSingleSourcesAndInterleavesPresent()
    {
        // F8 and F9's shapes: a merged source never groups; "already present" sits in collection order.
        var d = new BodyDerivation { Route = "noun:biped", RouteReason = "'sentinel' in name; stance from category construct", Plan = "biped", Stance = "heavy" };
        d.Added.Add(("core.eye", "ladder T1"));
        d.Added.Add(("plates.rock", "ladder T2; noun 'stone' in name; deduplicated"));
        d.Added.Add(("pauldrons.slab", "ladder T3"));
        d.AlreadyPresent.Add(("bubbles", "element poison: bubbled"));
        d.Added.Add(("bracers.slab", "ladder T3"));
        d.Collected.AddRange(new[] { "core.eye", "plates.rock", "pauldrons.slab", "bubbles", "bracers.slab" });
        Assert.Equal("route=noun:biped/heavy ('sentinel' in name; stance from category construct) \u00b7 +core.eye (ladder T1) \u00b7 +plates.rock (ladder T2; noun 'stone' in name; deduplicated) \u00b7 +pauldrons.slab (ladder T3) \u00b7 bubbles already present (element poison: bubbled) \u00b7 +bracers.slab (ladder T3)", d.ToSentence());
    }

    [Fact]
    public void FormatterPrintsRejectedNegationNotesAndMiss()
    {
        var d = new BodyDerivation { Route = "template:wolf_grey", RouteReason = "family 'wolf' via 'hound' in name", Plan = "quadruped" };
        d.RejectedFamilies.Add("family 'titan' via 'giant' rejected (category beast not in [elemental])");
        d.Removed.Add(("tail.long", "negation 'tailless' in name", Array.Empty<string>(), new[] { "tail" }));
        d.Notes.Add("narrative 'serpent' never chooses a plan");
        Assert.Equal("route=template:wolf_grey (family 'wolf' via 'hound' in name) \u00b7 family 'titan' via 'giant' rejected (category beast not in [elemental]) \u00b7 -tail.long (negation 'tailless' in name): parts tail removed \u00b7 narrative 'serpent' never chooses a plan", d.ToSentence());

        var m = new BodyDerivation { Route = "miss", RouteReason = "unknown category 'critter'" };
        m.Notes.Add("never printed");
        Assert.Equal("MISS unknown category 'critter'", m.ToSentence());
        Assert.Equal("route=species", new BodyDerivation { Route = "species", Plan = "biped", Stance = "heavy" }.ToSentence());
    }

    // ================================================================================================
    // fixtures (spec 2.10)
    // ================================================================================================

    [Fact]
    public void FixturesAreTheEighteenOfTheTable()
    {
        var f = BodyFixtures.Fixtures;
        Assert.Equal(18, f.Count);
        Assert.Equal(new[] { "frost_wolf", "fogbound_terrorbeak", "copperlash_rider", "cinder_wyrm", "hollow_warden", "ember_wisp",
                             "tidal_eel", "stone_sentinel", "bog_pudding", "wingless_drake", "ashfall_copper_scavenger", "critter_x" },
                     f.Take(12).Select(d => d.EnemyId));
        Assert.Equal(new[] { "moss_hound", "giant_spider", "dune_scorpion", "abyss_colossus", "sunken_idol" }, f.Skip(13).Select(d => d.EnemyId));
        Assert.Equal(new long[] { 2, 2, 2, 4, 3, 2, 1, 3, 2, 3, 4, 1, 1, 1, 1, 1, 5, 0 }, f.Select(d => d.Tier));
        Assert.All(f.Where((_, i) => i != 12), d => Assert.Equal(CategorySource.Code, d.CategorySource));
        Assert.Equal(new[] { "howl_buff", "charge_attack", "rampage" }, f[10].Ai.SpecialAbilities);
        Assert.Equal("dragon", BodyFixtures.HoardKeeper.Category);
        Assert.Equal(2, BodyFixtures.HoardKeeper.Tier);
        Assert.Same(BodyFixtures.Fixtures, BodyFixtures.Fixtures);
        var s = BodyFixtures.Synthetic("ooze", 2);
        Assert.Equal(("ooze", 2L, CategorySource.Code), (s.Category, s.Tier, s.CategorySource));
        Assert.Empty(s.Tags);
        Assert.Empty(s.Ai.SpecialAbilities);
        Assert.Equal("", s.Narrative);
        Assert.Equal("category", Ok(s).Route);                            // an id with "ooze" in it would route as a slime
    }

    // ================================================================================================
    // [LIB]: the same behaviour on the shipped data (spec 9.1), run at the wave-5 gate
    // ================================================================================================

    private static BodyConfig Shipped()
    {
        var (cfg, warning, _) = BodyConfig.Load(Env.Root);
        Assert.True(cfg is not null, warning);
        return cfg!;
    }

    private static IEnumerable<EnemyDefinition> ShippedDefinitions()
    {
        var db = new EnemyDatabase();
        db.LoadFromFiles(Env.Root);
        UpdateLoader.LoadEnemyUpdates(Env.Root, db);
        return db.EnemiesByTier.Values.SelectMany(x => x);
    }

    private static readonly string[] ShippedIds =
    {
        "wolf_grey", "wolf_dire", "wolf_elder", "slime_green", "slime_acid", "slime_crystal", "beetle_brown", "beetle_armored",
        "beetle_titan", "golem_stone", "golem_crystal", "void_wraith", "void_archon", "entity_primordial", "storm_titan", "inferno_drake",
    };

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void ShippedRowsResolveAsSpeciesWithNoNotices()
    {
        var cfg = Shipped();
        foreach (var d in ShippedDefinitions().Where(d => ShippedIds.Contains(d.EnemyId)))
        {
            var r = BodyResolver.Resolve(d, cfg, Env.Rows);
            Assert.False(r.IsMiss, $"{d.EnemyId}: {r.MissReason}");
            Assert.Equal("species", r.Route);
            Assert.Empty(r.Notices);
        }
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void ShippedIdsAndRowsMatchBothDirections()
    {
        var cfg = Shipped();
        var shipped = ShippedDefinitions().Where(d => !d.SourceFile.StartsWith("hostiles-generated", StringComparison.Ordinal))
                                          .Select(d => d.EnemyId).ToHashSet(StringComparer.Ordinal);
        var rows = cfg.Species.Keys.ToHashSet(StringComparer.Ordinal);
        var unauthored = shipped.Except(rows).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.True(unauthored.Count == 0, "UNAUTHORED: " + string.Join(", ", unauthored));
        Assert.Empty(rows.Except(shipped));
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void DuplicateUpdateDefinitionsResolveIdentically()
    {
        var cfg = Shipped();
        foreach (var id in new[] { "void_archon", "storm_titan", "inferno_drake" })
        {
            var both = ShippedDefinitions().Where(d => d.EnemyId == id).ToList();
            Assert.Equal(2, both.Count);
            Assert.Equal(BodyResolver.Resolve(both[0], cfg, Env.Rows).Hash, BodyResolver.Resolve(both[1], cfg, Env.Rows).Hash);
        }
    }

    /// <summary>One fixture's pinned Derivation (spec 2.10 table), every field. Added / present entries are
    /// "module|source"; dropped "module|source|reason"; removed "module|source|bones|parts".</summary>
    private sealed record Pin(string Route, string Reason, string Plan, string Stance, string[] Added, string[] Present,
                              string[] Dropped, string[] Removed, string? Element, string? Colour, string[] Ignored,
                              string[] Notes, string[] Rejected, string Sentence);

    private static readonly string[] None = Array.Empty<string>();

    private static Pin P(string route, string reason, string plan, string stance, string sentence, string[]? added = null,
                         string[]? present = null, string[]? dropped = null, string[]? removed = null, string? element = null,
                         string? colour = null, string[]? ignored = null, string[]? notes = null, string[]? rejected = null)
        => new(route, reason, plan, stance, added ?? None, present ?? None, dropped ?? None, removed ?? None, element, colour,
               ignored ?? None, notes ?? None, rejected ?? None, sentence);

    private static Pin MissPin(string reason) => P("miss", reason, "MISS", "", "MISS " + reason);

    private static readonly Pin[] Pins =
    {
        P("template:wolf_dire", "family 'wolf' in name", "quadruped", "",
          "route=template:wolf_dire (family 'wolf' in name) \u00b7 +crystal.studs (element frost: faceted) \u00b7 element frost (name)",
          added: new[] { "crystal.studs|element frost: faceted" }, element: "frost|name"),
        P("category", "beast", "quadruped", "",
          "route=category(beast)->quadruped \u00b7 +ruff.chest (ladder T2) \u00b7 +beak (noun 'beak' via 'terrorbeak' in name)",
          added: new[] { "ruff.chest|ladder T2", "beak|noun 'beak' via 'terrorbeak' in name" }),
        P("noun:biped", "'rider' in name; stance from category humanoid; mounted plan deferred", "biped", "upright",
          "route=noun:biped/upright ('rider' in name; stance from category humanoid; mounted plan deferred) \u00b7 +armor.plates (ladder T2) \u00b7 colour copper (narrative)",
          added: new[] { "armor.plates|ladder T2" }, colour: "copper|narrative"),
        P("noun:serpent", "'wyrm' in name", "serpent", "",
          "route=noun:serpent ('wyrm' in name) \u00b7 +horns.swept (ladder T2) \u00b7 +eyes.glow (ladder T3) \u00b7 +spines.back (ladder T4) \u00b7 +embers (noun 'cinder' in name; noun 'fire' in tags; element fire: jagged; deduplicated) \u00b7 -crest.dorsal dropped (ladder T3; plan serpent cannot host) \u00b7 -tail.fin dropped (ladder T4; plan serpent cannot host) \u00b7 element fire (tags)",
          added: new[] { "horns.swept|ladder T2", "eyes.glow|ladder T3", "spines.back|ladder T4", "embers|noun 'cinder' in name; noun 'fire' in tags; element fire: jagged; deduplicated" },
          dropped: new[] { "crest.dorsal|ladder T3|plan serpent cannot host", "tail.fin|ladder T4|plan serpent cannot host" }, element: "fire|tags"),
        P("noun:biped", "'warden' in name; stance from category undead", "biped", "hunched",
          "route=noun:biped/hunched ('warden' in name; stance from category undead) \u00b7 +spines.back (ladder T2) \u00b7 +hood.cowl, +eyes.glow (ladder T3)",
          added: new[] { "spines.back|ladder T2", "hood.cowl|ladder T3", "eyes.glow|ladder T3" }),
        P("noun:floater", "'wisp' in name", "floater", "",
          "route=noun:floater ('wisp' in name) \u00b7 +aura.flame (ladder T1) \u00b7 +core.gem (ladder T2) \u00b7 +embers (noun 'ember' in name) \u00b7 colour ember (name)",
          added: new[] { "aura.flame|ladder T1", "core.gem|ladder T2", "embers|noun 'ember' in name" }, colour: "ember|name"),
        P("noun:serpent", "'eel' in name", "serpent", "", "route=noun:serpent ('eel' in name)"),
        P("noun:biped", "'sentinel' in name; stance from category construct", "biped", "heavy",
          "route=noun:biped/heavy ('sentinel' in name; stance from category construct) \u00b7 +core.eye (ladder T1) \u00b7 +plates.rock (ladder T2; noun 'stone' in name; deduplicated) \u00b7 +pauldrons.slab, +bracers.slab (ladder T3)",
          added: new[] { "core.eye|ladder T1", "plates.rock|ladder T2; noun 'stone' in name; deduplicated", "pauldrons.slab|ladder T3", "bracers.slab|ladder T3" }),
        P("template:slime_acid", "family 'slime' via 'pudding' in name", "blob", "",
          "route=template:slime_acid (family 'slime' via 'pudding' in name) \u00b7 bubbles already present (element poison: bubbled) \u00b7 element poison (tags)",
          present: new[] { "bubbles|element poison: bubbled" }, element: "poison|tags"),
        P("template:inferno_drake", "family 'drake' in name", "dragon", "",
          "route=template:inferno_drake (family 'drake' in name) \u00b7 -wings.membrane (negation 'wingless' in name): bones wing.R, wing.L; parts wing.R, wing.L, wingarm.R, wingarm.L removed",
          removed: new[] { "wings.membrane|negation 'wingless' in name|wing.R,wing.L|wing.R,wing.L,wingarm.R,wingarm.L" }),
        P("category", "humanoid", "biped", "upright",
          "route=category(humanoid)->biped/upright \u00b7 +armor.plates (ladder T2) \u00b7 +hood.cowl (ladder T3) \u00b7 +aura.flame (ladder T4) \u00b7 -mane.radial dropped (ability howl_buff; plan biped cannot host) \u00b7 -horns.ram dropped (ability charge_attack; plan biped cannot host) \u00b7 colour copper (name) \u00b7 colour 'ash' (narrative) ignored: one colour word per body",
          added: new[] { "armor.plates|ladder T2", "hood.cowl|ladder T3", "aura.flame|ladder T4" },
          dropped: new[] { "mane.radial|ability howl_buff|plan biped cannot host", "horns.ram|ability charge_attack|plan biped cannot host" },
          colour: "copper|name", ignored: new[] { "ash|narrative" }),
        MissPin("unknown category 'critter'"),
        MissPin("category key missing (parsed default 'beast')"),
        P("template:wolf_grey", "family 'wolf' via 'hound' in name", "quadruped", "",
          "route=template:wolf_grey (family 'wolf' via 'hound' in name) \u00b7 colour moss (name) \u00b7 narrative 'serpent' never chooses a plan",
          colour: "moss|name", notes: new[] { "narrative 'serpent' never chooses a plan" }),
        P("noun:multipod8", "'spider' in name", "multipod8", "",
          "route=noun:multipod8 ('spider' in name) \u00b7 family 'titan' via 'giant' rejected (category insect not in [elemental])",
          rejected: new[] { "family 'titan' via 'giant' rejected (category insect not in [elemental])" }),
        P("noun:multipod8", "'scorpion' in name", "multipod8", "",
          "route=noun:multipod8 ('scorpion' in name) \u00b7 +stinger (plan noun 'scorpion')",
          added: new[] { "stinger|plan noun 'scorpion'" }),
        MissPin("tier 5 outside 1..4 (VisualSize silently used \u00d71.0)"),
        MissPin("tier 0 outside 1..4 (VisualSize silently used \u00d71.0)"),
    };

    private static void AssertPin(string name, Pin want, BodyRecipe r)
    {
        var d = r.Derivation;
        Assert.True(want.Route == d.Route, $"{name} route: {d.Route}");
        Assert.True(want.Reason == d.RouteReason, $"{name} reason: {d.RouteReason}");
        Assert.True(want.Plan == d.Plan, $"{name} plan: {d.Plan}");
        Assert.True(want.Stance == d.Stance, $"{name} stance: {d.Stance}");
        Assert.Equal(want.Added, d.Added.Select(a => a.Module + "|" + a.Source));
        Assert.Equal(want.Present, d.AlreadyPresent.Select(a => a.Module + "|" + a.Source));
        Assert.Equal(want.Dropped, d.Dropped.Select(a => a.Module + "|" + a.Source + "|" + a.Reason));
        Assert.Equal(want.Removed, d.Removed.Select(a => a.Module + "|" + a.Source + "|" + string.Join(",", a.Bones) + "|" + string.Join(",", a.Parts)));
        Assert.Equal(want.Element, d.Element is { } e ? e.Element + "|" + e.Source : null);
        Assert.Equal(want.Colour, d.Colour is { } c ? c.Word + "|" + c.Source : null);
        Assert.Equal(want.Ignored, d.IgnoredColours.Select(x => x.Word + "|" + x.Source));
        Assert.Equal(want.Notes, d.Notes);
        Assert.Equal(want.Rejected, d.RejectedFamilies);
        Assert.Equal(want.Sentence, r.Sentence);
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void TheEighteenFixturesArePinned()
    {
        var cfg = Shipped();
        Assert.Equal(18, Pins.Length);
        for (var i = 0; i < 18; i++)
            AssertPin("F" + (i + 1), Pins[i], BodyResolver.Resolve(BodyFixtures.Fixtures[i], cfg, Env.Rows));
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void AlreadyPresentOnThePlanDefault()
    {
        var r = BodyResolver.Resolve(BodyFixtures.HoardKeeper, Shipped(), Env.Rows);
        AssertPin("hoard_keeper", P("category", "dragon", "dragon", "", "route=category(dragon)->dragon \u00b7 horns.swept already present (ladder T2)",
                                    present: new[] { "horns.swept|ladder T2" }), r);
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void ShippedSymmetryIsPinned()
    {
        var cfg = Shipped();
        var defs = ShippedDefinitions().GroupBy(d => d.EnemyId).ToDictionary(g => g.Key, g => g.First());
        Assert.True(BodyResolver.Resolve(defs["beetle_brown"], cfg, Env.Rows).Symmetric);
        foreach (var id in new[] { "inferno_drake", "slime_acid", "slime_crystal", "golem_crystal", "golem_stone", "wolf_grey" })
            Assert.False(BodyResolver.Resolve(defs[id], cfg, Env.Rows).Symmetric, id);
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void PlanDefaultsCopyOnlyWhatTheyUse()
    {
        var cfg = Shipped();
        var six = BodyResolver.Resolve(BodyFixtures.Synthetic("insect", 1), cfg, Env.Rows);
        Assert.Equal("multipod6", six.Plan);
        Assert.Single(six.Bones, b => b.Id == "antenna.R");
        Assert.Equal("antennae", six.Bones.Single(b => b.Id == "antenna.R").Module);
        Assert.DoesNotContain(six.Bones, b => b.Module == "antlers.tined");
        Assert.DoesNotContain(six.Parts, p => p.Module == "antlers.tined");
        var eight = BodyResolver.Resolve(BodyFixtures.Fixtures[14], cfg, Env.Rows);                  // giant_spider
        Assert.Equal("multipod8", eight.Plan);
        Assert.Equal(8, eight.Bones.Count(b => BodyRules.IsLegRole(b.Role)));
        Assert.Equal("legF.R.2", eight.Sockets.Single(s => s.Socket == BodySocket.LimbF).Joint);
        Assert.Equal("legH.R.2", eight.Sockets.Single(s => s.Socket == BodySocket.LimbR).Joint);
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void DerivedRouteResolvesWithZeroNotices()
    {
        // The blob case's id is "plain_goo", not "plain_ooze": "ooze" is a slime family noun (spec 2.10 step 2) and the
        // resolver scans the id for family nouns, so that id resolved as template:slime_green, the family route this
        // test does not cover (BodyFixtures.Synthetic's summary warns of exactly this).
        var cfg = Shipped();
        var cases = new[]
        {
            Def("plain_beast", "Plain", "beast", 1), Def("plain_dragon", "Plain", "dragon", 1), Def("plain_insect", "Plain", "insect", 1),
            Def("plain_spider", "Spider", "insect", 1), Def("plain_goo", "Plain", "ooze", 1), Def("plain_construct", "Plain", "construct", 1),
            Def("plain_undead", "Plain", "undead", 1), Def("plain_elemental", "Plain", "elemental", 1), Def("plain_aberration", "Plain", "aberration", 1),
            Def("plain_humanoid", "Plain", "humanoid", 1), Def("plain_serpent", "Serpent", "beast", 1), Def("plain_ghost", "Ghost", "undead", 1),
        };
        foreach (var d in cases)
        {
            var r = BodyResolver.Resolve(d, cfg, Env.Rows);
            Assert.False(r.IsMiss, $"{d.EnemyId}: {r.MissReason}");
            Assert.True(r.Route is "category" || r.Route.StartsWith("noun:", StringComparison.Ordinal), $"{d.EnemyId}: {r.Route}");
            Assert.True(r.Notices.Count == 0, $"{d.EnemyId}: {string.Join(" | ", r.Notices)}");
        }
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void StructureKeysAreDistinct()
    {
        var cfg = Shipped();
        var defs = ShippedDefinitions().GroupBy(d => d.EnemyId).ToDictionary(g => g.Key, g => g.First());
        var shipped = ShippedIds.Select(id => BodyResolver.Resolve(defs[id], cfg, Env.Rows).StructureKey).ToList();
        var fixtures = BodyFixtures.Fixtures.Select(d => BodyResolver.Resolve(d, cfg, Env.Rows)).Where(r => !r.IsMiss).Select(r => r.StructureKey).ToList();
        var report = $"shipped distinct {shipped.Distinct().Count()}/16, fixtures distinct {fixtures.Distinct().Count()}/{fixtures.Count}";
        Console.WriteLine("[distinctness] " + report);
        Assert.True(shipped.Distinct().Count() == 16, report);
        var trio = new[] { "void_wraith", "void_archon", "entity_primordial" }.Select(id => BodyResolver.Resolve(defs[id], cfg, Env.Rows).StructureKey).ToList();
        Assert.Equal(3, trio.Distinct().Count());
        Assert.Equal(14, fixtures.Count);
        Assert.True(fixtures.Distinct().Count() >= 12, report);
    }
}
