using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// NpcLook, EmblemTable and RoleTints (people spec 4.5, 3.5; T28 and T9's structural half; W0e). Villager looks
/// are formulas over existing NPC fields: no per-NPC entry, a bounded variation, one tint per role, muted, no
/// flair, no mark (D8, D15, D20, D59, D87).
///
/// The mutation that turns each red:
/// - T28 roles: reorder the rules, or let a null-mapped tag stop the search: a canonical NPC or template row.
/// - T28 allow-list: delete a DESCRIPTIVE_TAGS word from npc-looks.json's tag map: EveryDescriptiveTagIsMapped.
/// - T28 emblem table: key the index on Fnv1a64 mod 8 instead of the sorted position: fact 82's five nations
///   collide (EmblemTableIsCollisionFree).
/// - T28 bounded variation: draw an identity field from the look seed instead of (role, v): more than `variants`
///   mesh keys per role (VariationIsBounded).
/// - T28 no per-NPC entry: put an npc_id into npc-looks.json (a key or a value): NoNpcIsNamed.
/// - T9: add any flair, the mark or an unmuted tint to a villager: VillagersAreMuted.
/// - Tints: read the NPC's sprite_color: OneTintPerRole.
/// - Revision 3 (S3, D93): T28's sixth source, race.source, is the word race and nothing else (NoNpcIsNamed: set it
///   to "npc_id" and the source row goes red); with NpcFacts.Race null every NPC is Planoman and its look names no
///   race (EveryNpcIsPlanomanWithoutARace: read the race from anything but the facts and the default, or write
///   "|race=planoman" into the canonical text, and it goes red).
/// </summary>
public class NpcLookTests
{
    private readonly ITestOutputHelper _out;

    public NpcLookTests(ITestOutputHelper output) => _out = output;

    private static LookContext Ctx => LookTestKit.Shipped.Value;

    /// <summary>Fact 82's bank names: under Fnv1a64 mod 8, Korsheim, Stonereach and Blackthorn share 1 and
    /// Grimwald and Ironmark share 6. The canonical factions of npcs-3.JSON.</summary>
    private static readonly string[] Nations = { "Korsheim", "Stonereach", "Blackthorn", "Grimwald", "Ironmark" };
    private static readonly string[] Factions = { "guild:elder_council", "guild:wanderers_guild", "guild:hubtown_militia" };

    private static EmblemTable Table => EmblemTable.Build(Nations, Factions, Ctx.Npc);

    private static readonly Lazy<NpcDatabase> Npcs = new(() =>
    {
        var db = new NpcDatabase();
        db.LoadFromFiles(LookTestKit.Root);
        return db;
    });

    private static NpcFacts Template(string name, string seed, string? nation = null)
        => new() { Id = seed, TemplateName = name, LookSeed = seed, Nation = nation };

    /// <summary>Facts that resolve to <paramref name="role"/> through the first rule that can name it: a settlement
    /// role, else a template name (scholar has no settlement role), so every preset is reachable.</summary>
    private static NpcFacts FactsFor(string role, string seed, string? nation = null, IReadOnlyList<string>? tags = null)
    {
        var rules = Ctx.Npc.RoleRules;
        var settlement = rules.Single(r => r.Source == "settlementRole").Map.FirstOrDefault(kv => kv.Value == role).Key;
        var template = rules.Single(r => r.Source == "templateName").Map.FirstOrDefault(kv => kv.Value == role).Key;
        return new NpcFacts
        {
            Id = seed, LookSeed = seed, SettlementRole = settlement, TemplateName = settlement is null ? template : null,
            Nation = nation, Tags = tags ?? Array.Empty<string>(),
        };
    }

    [Fact]
    public void CanonicalNpcsAndTemplatesResolveTheirRoles()
    {
        foreach (var (id, role) in new[] { ("tutorial_guide", "scholar"), ("mysterious_trader", "merchant"), ("combat_trainer", "guard") })
            Assert.Equal((role, false), NpcLook.RoleOf(NpcLook.FactsOf(Npcs.Value.Npcs[id]), Ctx.Npc));
        foreach (var (name, role) in new[] { ("Villager", "resident"), ("Farmer", "farmer"), ("Guard", "guard"), ("Merchant", "merchant"), ("Scholar", "scholar") })
            Assert.Equal((role, false), NpcLook.RoleOf(Template(name, "v:0"), Ctx.Npc));

        // Matching nothing: the fallback role, and the dev marker only when markers are on.
        var nobody = new NpcFacts { Id = "x", LookSeed = "x", Tags = new[] { "NEW:goblin", "starter" }, Title = "Quiet Person" };
        Assert.Equal(("resident", true), NpcLook.RoleOf(nobody, Ctx.Npc));
        var off = NpcLook.For(nobody, Ctx, Table, devMarkersOn: false);
        var on = NpcLook.For(nobody, Ctx, Table, devMarkersOn: true);
        Assert.False(off.DevMarker);
        Assert.True(on.DevMarker);
        Assert.Single(off.Notices.Where(n => n.Contains("no role rule matched")));
        Assert.DoesNotContain("x", off.Notices.Single(n => n.Contains("no role rule matched")).Split(' '));
        // A matched NPC never carries the marker.
        Assert.False(NpcLook.For(Template("Farmer", "v:1"), Ctx, Table, true).DevMarker);

        // The rule order: a settlement role beats a template, which beats tags, titles and services.
        var both = new NpcFacts { Id = "y", LookSeed = "y", SettlementRole = "Keeper", TemplateName = "Guard", Tags = new[] { "trader" } };
        Assert.Equal("keeper", NpcLook.RoleOf(both, Ctx.Npc).Role);
        var titled = new NpcFacts { Id = "z", LookSeed = "z", Title = "Village-Elder", Services = new Dictionary<string, bool> { ["canRepair"] = true } };
        Assert.Equal("scholar", NpcLook.RoleOf(titled, Ctx.Npc).Role);
        var serviced = new NpcFacts { Id = "w", LookSeed = "w", Services = new Dictionary<string, bool> { ["canTrade"] = false, ["canRepair"] = true } };
        Assert.Equal("keeper", NpcLook.RoleOf(serviced, Ctx.Npc).Role);
    }

    /// <summary>Every word of the WES DESCRIPTIVE_TAGS allow-list (fact 60) is a key of the tag map, so a generated
    /// NPC never falls through by omission. Parsed from the prompt itself, as T28 specifies; the count is typed.</summary>
    [Fact]
    public void EveryDescriptiveTagIsMapped()
    {
        var path = Path.Combine(LookTestKit.Root, "world_system", "config", "prompt_fragments_tool_npcs.json");
        var system = JsonNode.Parse(File.ReadAllText(path))!["_core"]!["system"]!.GetValue<string>();
        var at = system.IndexOf("DESCRIPTIVE_TAGS (pick", StringComparison.Ordinal);
        Assert.True(at >= 0);
        var start = system.IndexOf('\n', at) + 1;
        var end = system.IndexOf("\n\n", start, StringComparison.Ordinal);
        var words = system[start..end].Split(',').Select(w => w.Trim()).Where(w => w.Length > 0).ToArray();
        Assert.Equal(28, words.Length);
        var tagMap = Ctx.Npc.RoleRules.Single(r => r.Source == "tag").Map;
        Assert.Empty(words.Where(w => !tagMap.ContainsKey(w)));
    }

    /// <summary>D87: up to 8 distinct names get distinct indices; fact 82's five colliding nations get five emblems
    /// and, with the three canonical factions, eight; input order never matters; no tabard for none or frontier.</summary>
    [Fact]
    public void EmblemTableIsCollisionFree()
    {
        // The fixture is real: these names do collide under the hash alone.
        Assert.Equal(new ulong[] { 1, 1, 1, 6, 6 }, Nations.Select(n => LookHash.Fnv1a64(n) % 8));

        var nationsOnly = EmblemTable.Build(Nations, Array.Empty<string>(), Ctx.Npc);
        Assert.Equal(5, Nations.Select(nationsOnly.IndexOf).Distinct().Count());
        var table = Table;
        var all = Nations.Concat(Factions).Select(table.IndexOf).ToArray();
        Assert.Equal(Enumerable.Range(0, 8), all.OrderBy(i => i));
        var shuffled = EmblemTable.Build(Nations.Reverse().Append("Korsheim"), Factions.Reverse(), Ctx.Npc);
        Assert.Equal(all, Nations.Concat(Factions).Select(shuffled.IndexOf));
        // Nations first, then the factions not already listed.
        Assert.All(Nations, n => Assert.True(table.IndexOf(n) < 5));
        Assert.Equal(-1, table.IndexOf("frontier"));
        Assert.Equal(-1, table.IndexOf(""));
        Assert.Equal(-1, table.IndexOf("Nowhere"));
        Assert.Equal(-1, EmblemTable.Build(new[] { "frontier", "" }, Array.Empty<string>(), Ctx.Npc).IndexOf("frontier"));
        // A ninth name wraps (mod 8): the table promises distinct emblems only up to eight.
        var nine = EmblemTable.Build(Nations.Concat(new[] { "Ninth", "Tenth", "Eleventh", "Twelfth" }), Array.Empty<string>(), Ctx.Npc);
        Assert.Equal(8, Nations.Concat(new[] { "Ninth", "Tenth", "Eleventh", "Twelfth" }).Select(nine.IndexOf).Distinct().Count());
    }

    /// <summary>Over 1,000 look seeds, at most `variants` distinct mesh keys per role and emblem (D59).</summary>
    [Fact]
    public void VariationIsBounded()
    {
        var table = Table;
        foreach (var (role, preset) in Ctx.Npc.Presets)
        {
            var keys = new HashSet<ulong>();
            for (var i = 0; i < 1000; i++)
            {
                var facts = FactsFor(role, $"Ashford:{i}", "Korsheim");
                Assert.Equal(role, NpcLook.RoleOf(facts, Ctx.Npc).Role);
                keys.Add(NpcLook.For(facts, Ctx, table, false).MeshKey);
            }
            _out.WriteLine($"{role}: {keys.Count} looks of {preset.Variants}");
            Assert.InRange(keys.Count, 1, preset.Variants);
        }
    }

    /// <summary>D15: the tint is a function of the role alone. Two NPCs of one role with different sprite colours,
    /// seeds and ids wear one tint; NpcFacts has no field a name or a sprite colour could ride in.</summary>
    [Fact]
    public void OneTintPerRole()
    {
        var def = Npcs.Value.Npcs["mysterious_trader"];
        NpcDefinition Copy(string id, int r, int g, int b) => new()
        {
            NpcId = id, Name = id + " the Other", Title = def.Title, Tags = def.Tags.DeepClone(), Services = def.Services.DeepClone(),
            Faction = def.Faction.DeepClone(), SpriteColor = new JsonArray(r, g, b),
        };
        var a = NpcLook.For(NpcLook.FactsOf(Copy("trader_a", 255, 0, 0)), Ctx, Table, false);
        var b = NpcLook.For(NpcLook.FactsOf(Copy("trader_b", 0, 0, 255)), Ctx, Table, false);
        Assert.Equal(a.UnderlayerTint, b.UnderlayerTint);
        Assert.Equal(RoleTints.Mute(Ctx.RoleTints["merchant"], Ctx.Npc.Muted), a.UnderlayerTint);
        var fields = typeof(NpcFacts).GetFields().Select(f => f.Name).Concat(typeof(NpcFacts).GetProperties().Select(p => p.Name));
        Assert.DoesNotContain(fields, n => n.Contains("Name", StringComparison.OrdinalIgnoreCase) && n != "TemplateName");
        Assert.DoesNotContain(fields, n => n.Contains("Color", StringComparison.OrdinalIgnoreCase) || n.Contains("Sprite", StringComparison.OrdinalIgnoreCase));

        // The template roles take the template's colour at value 0.42, hue and saturation kept; the others their
        // fallback as written.
        var (h, s, v) = LookColor.FromHex(Ctx.RoleTints["farmer"]).ToHsv();
        var (h0, s0, _) = new LookColor(140 / 255.0, 170 / 255.0, 120 / 255.0).ToHsv();
        Assert.Equal((h0, s0, 0.42), (h, s, v), new HsvClose());
        Assert.Equal("#76604E", Ctx.RoleTints["keeper"]);
        Assert.Equal("#7A6E5E", Ctx.RoleTints["crowd"]);
    }

    /// <summary>T9's structural half: every villager look is muted, with no flair and no mark, and its tint's
    /// saturation is at most 0.45 (the muted cap).</summary>
    [Fact]
    public void VillagersAreMuted()
    {
        var table = Table;
        foreach (var role in Ctx.Npc.Presets.Keys)
            for (var i = 0; i < 40; i++)
            {
                var facts = FactsFor(role, $"Mere:{i}", Nations[i % 5], i % 3 == 0 ? new[] { "veteran" } : null);
                var look = NpcLook.For(facts, Ctx, table, true);
                Assert.True(look.Muted);
                Assert.False(look.Mark);
                Assert.Empty(look.Flair);
                Assert.True(LookColor.FromHex(look.UnderlayerTint).ToHsv().S <= Ctx.Npc.Muted.MaxSaturation + 1e-9, $"{role}: {look.UnderlayerTint}");
                Assert.Equal(RoleTints.Mute(Ctx.RoleTints[role], Ctx.Npc.Muted), look.UnderlayerTint);
                Assert.Contains("|muted=1|", look.MeshText());
            }
        // The transform does something: a saturated colour comes out capped.
        Assert.True(LookColor.FromHex(RoleTints.Mute("#FF0000", Ctx.Npc.Muted)).ToHsv().S <= 0.45 + 1e-9);
        Assert.Equal(0.55 * 0.40, LookColor.FromHex(RoleTints.Mute(LookColor.FromHsv(30, 0.40, 0.5).ToHex(), Ctx.Npc.Muted)).ToHsv().S, 2);
    }

    /// <summary>DAT-11: every held prop names a real material; every worn prop wears its own fixed material; every
    /// role shows its distinct prop (D75).</summary>
    [Fact]
    public void PropsHaveMaterials()
    {
        foreach (var (id, prop) in Ctx.Weapons.Props)
        {
            Assert.False(string.IsNullOrEmpty(prop.Material), id);
            Assert.NotEqual("unknown", prop.Material);
            Assert.True(Ctx.Palette.Materials.ContainsKey(prop.Material), $"{id}: {prop.Material}");
        }
        var table = Table;
        foreach (var (role, preset) in Ctx.Npc.Presets)
        {
            var look = NpcLook.For(FactsFor(role, "p"), Ctx, table, false);
            Assert.Empty(look.Notices);
            Assert.All(look.Held, h => Assert.True(Ctx.Palette.Materials.ContainsKey(h.Material) && h.Material != "unknown", $"{role} {h}"));
            foreach (var (where, propId) in preset.Props)
                if (where is "main" or "off") Assert.Contains(look.Held, h => h.Family == propId && h.Hand == where && h.PoseClass == "prop");
                else Assert.Contains(look.Pieces, p => p.PieceId == propId && p.Material != "unknown");
        }
        // The keeper's apron comes with its flaps.
        var keeper = NpcLook.For(new NpcFacts { Id = "k", LookSeed = "k", SettlementRole = "Keeper" }, Ctx, table, false);
        Assert.Contains(keeper.Pieces, p => p.PieceId == "prop.apron.flap.R");
        Assert.Contains(keeper.Pieces, p => p.PieceId == "prop.apron.flap.L");
        // The guard's spear: the preset's class, step and material, held in both hands at its default.
        var guard = NpcLook.For(new NpcFacts { Id = "g", LookSeed = "g", SettlementRole = "Guard" }, Ctx, table, false);
        Assert.Equal(new[] { new HeldLook("main", "spear", 1, 0, "iron", "", "spaced:-0.45", false, "spear") }, guard.Held);
    }

    /// <summary>The Battle Master (combat_trainer: guard, veteran, the guild:hubtown_militia emblem): a step-3 chest
    /// under the tabard, the tabard hiding the front hems and the chest-front pieces (D85), his emblem front and
    /// back, and a step-2 helm, leggings and boots, where the veteran bonus shows.</summary>
    [Fact]
    public void TheBattleMasterWearsHisEmblem()
    {
        var table = Table;
        var facts = NpcLook.FactsOf(Npcs.Value.Npcs["combat_trainer"]);
        var look = NpcLook.For(facts, Ctx, table, false);
        foreach (var p in look.Pieces) _out.WriteLine($"{p.Layer} {p.Slot,-10} {p.PieceId,-26} {p.Material,-14} '{p.Param}'");
        Assert.Empty(look.Notices);
        var i = table.IndexOf("guild:hubtown_militia");
        var shape = Ctx.Npc.Emblems.Shapes[i];
        Assert.Contains(look.Pieces, p => p.PieceId == "faction.tabard" && p.Material == $"tabard.{i}");
        Assert.Contains(look.Pieces, p => p.PieceId == "faction.tabard.flap.R" && p.Material == $"tabard.{i}");
        Assert.Contains(look.Pieces, p => p.PieceId == $"faction.emblem.{shape}" && p.Material == $"emblem.{i}");
        Assert.Contains(look.Pieces, p => p.PieceId == $"faction.emblem.{shape}.back" && p.Material == $"emblem.{i}");
        foreach (var hidden in new[] { "padded.lacing", "mail.breast", "padded.skirt.F.R", "mail.skirt.F.R", "mail.tier.30.R", "padded.skirt.D.R" })
            Assert.DoesNotContain(look.Pieces, p => p.PieceId == hidden);
        // Veteran: chest step 3 (2 + 1), helm, leggings and boots step 2 (1 + 1).
        Assert.Contains(look.Pieces, p => p.PieceId is "padded.puff.R" or "mail.tippet.R");
        Assert.Contains(look.Pieces, p => p.PieceId == "helm.open.rim");
        Assert.Contains(look.Pieces, p => p.PieceId == "trousers.kneeband.R");
        Assert.Contains(look.Pieces, p => p.PieceId == "boot.band.R");
        // The emblem sits on the tabard's chest, its seat reading the chest shell under it.
        Assert.NotEqual("", look.Pieces.Single(p => p.PieceId == $"faction.emblem.{shape}").Param);
        // A frontier village guard wears no tabard.
        var frontier = NpcLook.For(Template("Guard", "f:1", "frontier"), Ctx, table, false);
        Assert.DoesNotContain(frontier.Pieces, p => p.PieceId.StartsWith("faction.", StringComparison.Ordinal));
    }

    /// <summary>D8: npc-looks.json names no NPC: no key or value of it equals an npc_id of any NPC file the game
    /// can load, and every role rule reads one of the five sources.</summary>
    [Fact]
    public void NoNpcIsNamed()
    {
        var root = LookTestKit.Root;
        var files = Directory.GetFiles(Path.Combine(root, "progression"), "npcs-*.JSON")
            .Concat(Directory.GetDirectories(root, "Update-*").SelectMany(d => Directory.GetFiles(d, "npcs-*.JSON")))
            .ToArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        void Walk(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o:
                    foreach (var (k, v) in o)
                    {
                        if (k == "npc_id" && v is JsonValue iv && iv.TryGetValue<string>(out var id)) ids.Add(id);
                        Walk(v);
                    }
                    break;
                case JsonArray a:
                    foreach (var x in a) Walk(x);
                    break;
            }
        }
        foreach (var f in files) Walk(JsonNode.Parse(File.ReadAllText(f)));
        _out.WriteLine($"{ids.Count} npc ids from {files.Length} files: {string.Join(", ", ids.OrderBy(x => x, StringComparer.Ordinal))}");
        Assert.Contains("combat_trainer", ids);

        var words = new List<string>();
        void Collect(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o:
                    foreach (var (k, v) in o) { words.Add(k); Collect(v); }
                    break;
                case JsonArray a:
                    foreach (var x in a) Collect(x);
                    break;
                case JsonValue v when v.TryGetValue<string>(out var s):
                    words.Add(s);
                    break;
            }
        }
        var npcLooks = LookConfigTests.ShippedJson(NpcLooksConfig.FileName);
        Collect(npcLooks);
        Assert.Empty(words.Where(ids.Contains));
        Assert.All(Ctx.Npc.RoleRules, r => Assert.Contains(r.Source, NpcLooksConfig.RuleSources));
        // Revision 3: the race block is the sixth source, the word race and nothing else (D93; gap #22 keeps it
        // unread), and its default names a race, never an NPC (the word walk above already holds both values).
        Assert.Equal(NpcLooksConfig.RaceSource, Ctx.Npc.Race.Source);
        Assert.Equal("race", npcLooks["race"]!["source"]!.GetValue<string>());
        Assert.Equal(KitCatalog.Planoman, Ctx.Npc.Race.Default);
        var renamed = LookConfigTests.ShippedJson(NpcLooksConfig.FileName);
        renamed["race"]!["source"] = "npc_id";
        Assert.Contains(NpcLooksConfig.Parse(renamed.ToJsonString()).Notices, n => n.StartsWith("race.source:", StringComparison.Ordinal));

        // The lint can see a named NPC: the same file with one key set to an npc_id is caught.
        npcLooks["roleRules"]![1]!["map"]!["combat_trainer"] = "guard";
        words.Clear();
        Collect(npcLooks);
        Assert.Contains(words, ids.Contains);
    }

    /// <summary>
    /// D93, gap #22: no NPC JSON carries a race, so NpcFacts.Race is null on every game path and every villager is
    /// npc-looks.json's default, Planoman: every canonical NPC, every template and every preset's variants, whose
    /// looks name no race and no accent (spec 4.1: the race is written for the four other races only) and equal the
    /// look of the same facts with Race set to "planoman" outright. An unknown race is the default plus one notice.
    /// </summary>
    [Fact]
    public void EveryNpcIsPlanomanWithoutARace()
    {
        var table = Table;
        var facts = Npcs.Value.Npcs.Values.Select(NpcLook.FactsOf)
            .Concat(new[] { "Villager", "Farmer", "Guard", "Merchant", "Scholar" }.Select((n, i) => Template(n, $"Ashford:{i}", "Korsheim")))
            .Concat(Ctx.Npc.Presets.Keys.SelectMany(role => Enumerable.Range(0, 12).Select(i => FactsFor(role, $"Mere:{role}:{i}", "Grimwald"))))
            .ToArray();
        foreach (var f in facts)
        {
            Assert.Null(f.Race);
            Assert.Equal(KitCatalog.Planoman, NpcLook.RaceOf(f, Ctx.Kit, Ctx.Npc));
            var look = NpcLook.For(f, Ctx, table, false);
            Assert.Equal(KitCatalog.Planoman, look.Race);
            Assert.Equal(-1, look.AccentTone);
            Assert.DoesNotContain("|race=", look.MeshText());
            Assert.DoesNotContain("|accent=", look.MeshText());
            Assert.Equal((0f, 0f), (look.WingOutDeg, look.WingBackDeg));
            var named = NpcLook.For(new NpcFacts
            {
                Id = f.Id, SettlementRole = f.SettlementRole, TemplateName = f.TemplateName, Title = f.Title, Tags = f.Tags,
                Services = f.Services, FactionPrimary = f.FactionPrimary, Nation = f.Nation, LookSeed = f.LookSeed,
                Race = KitCatalog.Planoman,
            }, Ctx, table, false);
            Assert.Equal(look.FullText(), named.FullText());
        }
        // A word that names no race (never one of the five, so the row holds when S7b ships them) is unknown.
        var elf = FactsFor("guard", "elf:1");
        elf.Race = "elf";
        var notices = new List<string>();
        Assert.Equal(KitCatalog.Planoman, NpcLook.RaceOf(elf, Ctx.Kit, Ctx.Npc, notices));
        Assert.Contains("[looks] race 'elf' is not a loaded race of humanoid-kit.json; drawn as planoman", notices);
        var elfLook = NpcLook.For(elf, Ctx, table, false);
        Assert.Contains(elfLook.Notices, n => n.Contains("race 'elf'"));
        Assert.Equal(NpcLook.For(FactsFor("guard", "elf:1"), Ctx, table, false).MeshKey, elfLook.MeshKey);
    }

    private sealed class HsvClose : IEqualityComparer<(double, double, double)>
    {
        public bool Equals((double, double, double) a, (double, double, double) b)
            => Math.Abs(a.Item1 - b.Item1) < 1.0 && Math.Abs(a.Item2 - b.Item2) < 0.01 && Math.Abs(a.Item3 - b.Item3) < 0.003;
        public int GetHashCode((double, double, double) obj) => 0;
    }
}
