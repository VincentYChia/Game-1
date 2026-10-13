using System.Globalization;
using System.Reflection;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;

namespace Game1.Visual.Headless;

// The armor half of the headless probe's people mode (people spec 14.1.2.5, D180; split out of Program.cs by F1b with
// every line unchanged): the Planoman-look and role [peoplehash] lines (W2c) and the reflection calls into Core's
// internal look steps (fact 160: a signature change compiles cleanly and fails only when the probe runs). The armor
// track owns this file: AR1b keeps the reflection calls in step with LookOutfit.Finish and registers `armor-dump` and
// `--fit none` here, AR8 re-types the Planoman looks; Program.cs, the dispatch, never changes for them.
public static partial class Program
{
    /// <summary>The armor track's sub-modes and flags (none yet: AR1b adds <c>armor-dump</c> and <c>--fit none</c>,
    /// and the strangler's <c>--gear layered</c>, D157). Called by <see cref="BuildPeopleModes"/>.</summary>
    static partial void RegisterPeopleModesArmor(PeopleModes modes)
    {
    }

    /// <summary>
    /// The two look steps a race look is finished by, which Core keeps internal (<c>LookOutfit.Finish</c> on a race,
    /// <c>LookRace.WingYield</c>), reached by name. WHY reflection rather than a copy: spec 4.4's rule is ONE
    /// implementation of the race's replacements, hide rules, placement parameters and sort, so a look this probe hashes
    /// is exactly a look the game would compose; a second copy here could drift and still print a stable hash. The
    /// visual suite reaches the same two methods the same way (EnvelopeTests' CoreLooks); a renamed method is an
    /// exception naming it, never a silently different look. PeopleLab's races set does the same.
    /// </summary>
    private static class CoreLookSteps
    {
        private static readonly Assembly Core = typeof(LookContext).Assembly;
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        private static MethodInfo Method(string type, string name, int parameters)
            => Core.GetType(type, throwOnError: true)!.GetMethods(Any).SingleOrDefault(m => m.Name == name && m.GetParameters().Length == parameters)
               ?? throw new InvalidOperationException($"{type}.{name} with {parameters} parameters is gone; the race look steps have one implementation (spec 4.4)");

        private static readonly Lazy<MethodInfo> FinishM = new(() => Method("Game1.Core.Looks.LookOutfit", "Finish", 6));
        private static readonly Lazy<MethodInfo> WingYieldM = new(() => Method("Game1.Core.Looks.LookRace", "WingYield", 2));

        /// <summary>LookOutfit.Finish(candidates, race, build, ctx, head, slotMaterials: null).</summary>
        public static IReadOnlyList<LookPiece> Finish(IEnumerable<LookPiece> pieces, string race, string build, string head, LookContext ctx)
            => (IReadOnlyList<LookPiece>)FinishM.Value.Invoke(null, new object?[] { pieces.ToList(), race, build, ctx, head, null })!;

        /// <summary>LookRace.WingYield(block, finished): the wings' rest turn while a listed piece is worn.</summary>
        public static (float Out, float Back) WingYield(KitRace? block, IReadOnlyList<LookPiece> finished)
        {
            var t = (ValueTuple<float, float>)WingYieldM.Value.Invoke(null, new object?[] { block, finished })!;
            return (t.Item1, t.Item2);
        }
    }

    /// <summary>The shipped armor items (spec 3.1.9), one per row, in the table's order.</summary>
    private static readonly (string Slot, string Item)[] ShippedArmor =
    {
        ("chestplate", "leather_tunic"), ("chestplate", "iron_chestplate"), ("helmet", "steel_helm"),
        ("leggings", "steel_leggings"), ("boots", "iron_boots"), ("gauntlets", "iron_studded_gauntlets"),
    };

    /// <summary>
    /// W2c (spec 10.1): the Planoman looks of the fixed list, in this order, each a name and how to compose it:
    /// <c>look.item.&lt;itemId&gt;</c>, the six shipped armor items each worn alone; <c>look.shipped</c>, the full shipped set
    /// (one item per slot, the heavier chest of the two, so the iron chest plate, as the shipped gear is played);
    /// <c>look.&lt;slot&gt;.&lt;family&gt;.s&lt;step&gt;</c>, one look per Planoman family (a race-only family is the races'
    /// and W2e's) at every step, as a D66 preview item through PlayerLook.For, so the variant is the one the item's own
    /// id hashes to, exactly as ARMOR_LOADOUT would draw it; and <c>look.role.&lt;role&gt;.v&lt;v&gt;</c>, every role preset's
    /// variants 0 to 3 (fewer where the preset has fewer), each the first seed "&lt;role&gt;:&lt;i&gt;" whose variation index is
    /// v (BootLooks' rule), on a fixed nation so the guard's tabard and emblem are in the hash. WHY THE NAMES ARE BUILT
    /// HERE, from the catalog and npc-looks.json only: the count line comes first, so the list must be known before a
    /// single mesh exists, and a look that fails later prints an error in its place rather than shortening the list.
    /// Every composition is pure (spec 4): items from the equipment database as the game boots it, preview items as
    /// CombatWorld.Armor builds them, villagers through NpcLook.For.
    /// </summary>
    private static List<(string Name, Func<PeopleProbe, LookRecipe> Compose)> PlanomanLooks(string root, KitCatalog catalog)
    {
        var list = new List<(string, Func<PeopleProbe, LookRecipe>)>();
        // The game's own two equipment files (CombatWorld boots exactly these), loaded once, on first use.
        var equipment = new Lazy<EquipmentDatabase>(() =>
        {
            var db = new EquipmentDatabase();
            foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
            {
                var p = Path.Combine(root, "items.JSON", f);
                if (File.Exists(p)) db.LoadFromFile(p);
            }
            return db;
        });
        EquipmentItem Item(string id) => equipment.Value.CreateEquipmentFromId(id)
                                         ?? throw new InvalidOperationException($"'{id}' is not in the game's equipment files");
        LookRecipe Wear(PeopleProbe probe, params (string Slot, EquipmentItem Item)[] items)
        {
            var eq = new EquipmentManager();
            foreach (var (slot, item) in items) eq.Slots[slot] = item;
            return PlayerLook.For(eq, new PlayerLookState(null), probe.Ctx);
        }

        foreach (var (slot, id) in ShippedArmor)
            list.Add(($"look.item.{id}", p => Wear(p, (slot, Item(id)))));
        list.Add(("look.shipped", p => Wear(p, ShippedArmor.Where(a => a.Item != "leather_tunic").Select(a => (a.Slot, Item(a.Item))).ToArray())));

        foreach (var (slot, fams) in catalog.Families)
            foreach (var (family, f) in fams)
            {
                if (f.Races.Count > 0) continue;
                for (var step = 1; step <= 4; step++)
                {
                    var tier = step;
                    list.Add(($"look.{slot}.{family}.s{step}", p => Wear(p, (slot, Preview(p.Ctx, slot, family, tier)))));
                }
            }

        // The roles: npc-looks.json's presets in key order, aliases ("same") left out, as RoleLooks reads them.
        var npc = PeopleConfigs.Load(root).Npc;
        foreach (var (role, preset) in npc.Presets.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (preset.Variants <= 0) continue;
            for (var v = 0; v < Math.Min(4, preset.Variants); v++)
            {
                var variant = v;
                list.Add(($"look.role.{role}.v{v}", p => RoleLook(p.Ctx, role, variant)));
            }
        }
        return list;
    }

    /// <summary>A D66 preview item exactly as CombatWorld.Armor's loadout builds one: the family's weight word from
    /// gear-looks.json's familyFor, its base material (the preview default where the family is the item's own).</summary>
    private static EquipmentItem Preview(LookContext ctx, string slot, string family, int tier)
    {
        var f = ctx.Kit.Families[slot][family];
        var material = f.BaseMaterial == "item" ? ctx.Gear.PreviewDefaults.ItemMaterial : f.BaseMaterial;
        var weight = ctx.Gear.FamilyFor.TryGetValue(slot, out var byWeight)
            ? byWeight.Where(kv => kv.Value.Contains(family)).Select(kv => kv.Key).FirstOrDefault() : null;
        return new EquipmentItem
        {
            ItemId = string.Create(CultureInfo.InvariantCulture, $"preview:{slot}:{family}:{tier}:{material}"),
            Name = string.Create(CultureInfo.InvariantCulture, $"Preview {family} (T{tier} {material})"),
            Tier = tier, Rarity = "common", Slot = slot, Defense = 0, ItemType = "armor", Subtype = family,
            Tags = weight is null ? new List<string>() : new List<string> { weight },
        };
    }

    /// <summary>One villager of a role at variation index <paramref name="v"/> (the first seed that draws it), through
    /// the settlement-role word that names the role (else its template name), on the nation Korsheim, Planoman.</summary>
    private static LookRecipe RoleLook(LookContext ctx, string role, int v)
    {
        var npc = ctx.Npc;
        var preset = npc.Presets[role];
        string? WordFor(string source) => npc.RoleRules.FirstOrDefault(r => r.Source == source)?.Map.FirstOrDefault(kv => kv.Value == role).Key;
        var settlement = WordFor("settlementRole");
        var template = settlement is null ? WordFor("templateName") : null;
        var seed = Enumerable.Range(0, 400).Select(i => string.Create(CultureInfo.InvariantCulture, $"{role}:{i}"))
                       .First(s => LookHash.Pick(s + ":v", Math.Max(1, preset.Variants)) == v);
        var facts = new NpcFacts { Id = seed, LookSeed = seed, SettlementRole = settlement, TemplateName = template, Nation = "Korsheim" };
        var emblems = EmblemTable.Build(new[] { "Korsheim" }, Array.Empty<string>(), npc);
        return NpcLook.For(facts, ctx, emblems, devMarkersOn: false);
    }
}
