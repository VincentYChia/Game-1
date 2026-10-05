using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Data;

namespace Game1.Core.Looks;

/// <summary>
/// The facts an NPC's look is derived from (people spec 4.5). It carries NO name and NO sprite colour: no rule
/// reads either (D8, section 3.5), so no look can be authored per NPC by the back door of a name. <see cref="Id"/>
/// is used only to say which NPC a notice is about. <see cref="LookSeed"/> is the settlements plan's per-NPC seed
/// (SP:647-648); until it exists, a canonical NPC's is its npc_id and a village NPC's "{villageName}:{index}".
/// </summary>
public sealed class NpcFacts
{
    public required string Id;
    public string? SettlementRole;
    public string? TemplateName;
    public string Title = "";
    public IReadOnlyList<string> Tags = Array.Empty<string>();
    public IReadOnlyDictionary<string, bool> Services = new Dictionary<string, bool>();
    public string? FactionPrimary;
    public string? Nation;
    public required string LookSeed;
}

/// <summary>
/// A villager's look, by formula (people spec 4.5, D8, D20, D59, D60, D75, D87): the same kit as the player,
/// muted, without flair and without the mark. The role comes from the NPC's existing fields through npc-looks.json's
/// ordered rules; within a role, a variation index from the look seed picks among at most `variants` looks, so a
/// crowd of 45 is varied but bounded, and every look is a pure function of (facts, context, emblem table).
/// </summary>
public static class NpcLook
{
    public static LookRecipe For(NpcFacts facts, LookContext ctx, EmblemTable emblems, bool devMarkersOn)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var kit = ctx.Kit;
        var cfg = ctx.Npc;
        var notices = new List<string>();

        // 1. The role, by rule; a fallthrough is the fallback role, logged once per distinct set of source values.
        var (role, fallback) = RoleOf(facts, cfg);
        if (fallback) notices.Add(FallbackNotice(facts, role));
        if (!cfg.Presets.TryGetValue(role, out var preset))
        {
            notices.Add($"[looks] role '{role}' has no preset in npc-looks.json; drawn as '{cfg.FallbackRole}'");
            role = cfg.FallbackRole;
            fallback = true;
            preset = cfg.Presets.GetValueOrDefault(role)
                     ?? new RolePreset(null, 1, false, new Dictionary<string, PresetSlot>(), new Dictionary<string, PresetHeld>(),
                                       new Dictionary<string, string>());
        }

        // 2. The variation index (D59): v from the look seed, everything else from (role, v), so a role has at
        // most `variants` looks per tint and emblem.
        var v = LookHash.Pick(facts.LookSeed + ":v", Math.Max(1, preset.Variants));
        string Key(string field) => $"{role}:{v}:{field}";

        // 3. Identity.
        var build = DrawBuild(Key("build"), cfg.Variation.Build, kit);
        var head = Uniform(Key("head"), kit.Heads.Keys.ToArray(), kit.Player.Head);
        var hair = Uniform(Key("hair"), kit.Hair.Keys.ToArray(), "none");
        var beard = Weighted(Key("beard"), cfg.Variation.Beard, "none");
        var skin = Math.Max(0, LookHash.Pick(Key("skin"), kit.SkinTones.Count));
        var hairTone = Math.Max(0, LookHash.Pick(Key("hairTone"), kit.HairTones.Count));

        var pieces = new List<LookPiece>();
        pieces.AddRange(PlayerLook.IdentityPieces(kit.Hair, hair, "hair", ctx, notices));
        pieces.AddRange(PlayerLook.IdentityPieces(kit.Beards, beard, "beard", ctx, notices));

        // 4. Gear: per preset slot a weight from its pick list, a family, a step with the tag bonus, a variant and
        // the preset's material, expanded by the same function GearLook uses (spec 4.2 step 6).
        var bonus = facts.Tags.Sum(t => cfg.StepBonus.Tags.TryGetValue(t, out var b) ? b : 0);
        float? chestSplay = null;
        foreach (var slot in GearLook.ArmorSlots)
        {
            if (!preset.Slots.TryGetValue(slot, out var ps) || ps.Pick.Count == 0) continue;
            var weight = ps.Pick[LookHash.Pick(Key("pick:" + slot), ps.Pick.Count)];
            if (weight is null) continue;
            if (!ctx.Gear.FamilyFor.TryGetValue(slot, out var weights) || !weights.TryGetValue(weight, out var list) || list.Count == 0
                || !kit.Families.TryGetValue(slot, out var fams))
            {
                notices.Add($"[looks] role '{role}': no {slot} family has weight '{weight}'; drawn as the placeholder");
                pieces.Add(GearLook.PlaceholderPiece(slot));
                continue;
            }
            var name = GearLook.FamilyOf(list, null, Key("family:" + slot));
            if (!fams.TryGetValue(name, out var family) || family.InvalidReason is not null)
            {
                notices.Add($"[looks] role '{role}': the {slot} family '{name}' is missing or invalid; drawn as the placeholder");
                pieces.Add(GearLook.PlaceholderPiece(slot));
                continue;
            }
            var step = Math.Clamp(Math.Min(ps.Step + bonus, cfg.StepBonus.Max), 1, 4);
            var variant = LookHash.Pick(Key("variant:" + slot), family.VariantsAt(step).Count);
            pieces.AddRange(GearLook.Expand(family, step, variant, ps.Material, slot, ctx, notices));
            if (slot == "chestplate") chestSplay = (float)family.ArmSplayDeg;
        }

        // 5. Held items and props. A held class goes through WeaponModelLook's family, step and material rules
        // (there is no item, so the preset names them); a held prop names its own material (DAT-11).
        var held = new List<HeldLook>();
        foreach (var (hand, h) in preset.Held.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            held.Add(HeldClass(hand, h, role, v, ctx, notices));
        foreach (var (where, propId) in preset.Props.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (where is "main" or "off")
            {
                if (ctx.Weapons.Props.TryGetValue(propId, out var prop) && prop.InvalidReason is null)
                    held.Add(new HeldLook(where, propId, 1, 0, prop.Material, "", "one", where == "off", "prop"));
                else
                {
                    notices.Add($"[looks] role '{role}': held prop '{propId}' is not in weapon-models.json props; drawn as the placeholder");
                    held.Add(new HeldLook(where, "placeholder", 1, 0, "unknown", "", "one", where == "off", "unarmed"));
                }
                continue;
            }
            pieces.AddRange(WornProp(propId, role, ctx, notices));
        }

        // 7. The emblem (D60, D87): the nation's, or for a canonical NPC its faction's, by the world's table.
        if (preset.Emblem)
        {
            var name = !string.IsNullOrEmpty(facts.FactionPrimary) ? facts.FactionPrimary! : facts.Nation ?? "";
            var i = emblems.IndexOf(name);
            if (i >= 0) pieces.AddRange(EmblemPieces(i, ctx, notices));
        }

        // 6. The tint: the role's (one per role, D15), muted (D20).
        var tint = ctx.RoleTints.TryGetValue(role, out var t) ? t : cfg.DevMarker.Color;
        var muted = RoleTints.Mute(tint, cfg.Muted);

        // 8. Hide rules, placement parameters and the sort, shared with PlayerLook; muted, no flair, no mark.
        return new LookRecipe
        {
            KitVersion = kit.KitVersion,
            Build = build,
            Head = head,
            SkinTone = skin,
            HairTone = hairTone,
            UnderlayerTint = muted,
            Muted = true,
            ArmSplayDeg = chestSplay ?? PlayerLook.DefaultSplayDeg,
            Pieces = LookOutfit.Finish(pieces, build, ctx),
            Held = LookOutfit.SortHeld(held),
            Flair = Array.Empty<FlairItem>(),
            Mark = false,
            DevMarker = fallback && devMarkersOn,
            Notices = notices,
        };
    }

    /// <summary>
    /// Section 3.5's role rules, in order; the first rule that yields a role wins. settlementRole and templateName
    /// read one value; tag reads each metadata tag in order (a tag mapped to null has no opinion, and a tag the map
    /// does not list, such as a "NEW:" one, is read as null); titleWord reads the title split on non-letters and
    /// lower-cased, each word in order; service reads each service key that is true, in ordinal key order. No
    /// match: the fallback role, with Fallback true.
    /// </summary>
    public static (string Role, bool Fallback) RoleOf(NpcFacts facts, NpcLooksConfig cfg)
    {
        foreach (var rule in cfg.RoleRules)
            foreach (var value in Values(rule, facts))
                if (rule.Map.TryGetValue(value, out var role) && role is not null) return (role, false);
        return (cfg.FallbackRole, true);
    }

    /// <summary>The facts an NPC definition supplies (a canonical or generated NPC): its tags, title, services and
    /// faction.primary, and its npc_id as the look seed (section 3.5, until the settlements plan's seed exists). It
    /// reads no name and no sprite_color. Village NPCs, which have no definition, are built by their spawner.</summary>
    public static NpcFacts FactsOf(NpcDefinition def)
    {
        ArgumentNullException.ThrowIfNull(def);
        var tags = def.Tags is JsonArray ta
            ? ta.OfType<JsonValue>().Where(x => x.GetValueKind() == JsonValueKind.String).Select(x => x.GetValue<string>()).ToArray()
            : Array.Empty<string>();
        var services = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (def.Services is JsonObject so)
            foreach (var (k, n) in so)
                services[k] = n is JsonValue b && b.GetValueKind() == JsonValueKind.True;
        string? faction = def.Faction is JsonObject fo && fo.TryGetPropertyValue("primary", out var pn) && pn is JsonValue pv
                          && pv.GetValueKind() == JsonValueKind.String ? pv.GetValue<string>() : null;
        return new NpcFacts
        {
            Id = def.NpcId, Title = def.Title ?? "", Tags = tags, Services = services, FactionPrimary = faction,
            LookSeed = def.NpcId,
        };
    }

    private static IEnumerable<string> Values(RoleRule rule, NpcFacts f)
    {
        switch (rule.Source)
        {
            case "settlementRole":
                if (!string.IsNullOrEmpty(f.SettlementRole)) yield return f.SettlementRole!;
                break;
            case "templateName":
                if (!string.IsNullOrEmpty(f.TemplateName)) yield return f.TemplateName!;
                break;
            case "tag":
                foreach (var t in f.Tags) yield return t;
                break;
            case "titleWord":
                foreach (var w in TitleWords(f.Title)) yield return w;
                break;
            case "service":
                foreach (var (k, on) in f.Services.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                    if (on) yield return k;
                break;
        }
    }

    /// <summary>The title split on every non-letter and lower-cased (invariant), empty words dropped.</summary>
    public static IReadOnlyList<string> TitleWords(string? title)
    {
        var words = new List<string>();
        if (string.IsNullOrEmpty(title)) return words;
        var cur = new System.Text.StringBuilder();
        foreach (var ch in title)
        {
            if (char.IsLetter(ch)) cur.Append(char.ToLowerInvariant(ch));
            else if (cur.Length > 0) { words.Add(cur.ToString()); cur.Clear(); }
        }
        if (cur.Length > 0) words.Add(cur.ToString());
        return words;
    }

    /// <summary>One notice per DISTINCT set of source values, so the engine's log-once-per-text prints each
    /// fallthrough once however many NPCs share it; the id is deliberately not in the text.</summary>
    private static string FallbackNotice(NpcFacts f, string role)
        => $"[looks] no role rule matched (settlementRole={f.SettlementRole ?? "-"}, template={f.TemplateName ?? "-"}, " +
           $"tags=[{string.Join(" ", f.Tags)}], title='{f.Title}', services=[{string.Join(" ", f.Services.Where(kv => kv.Value).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal))}]); " +
           $"drawn as '{role}' with the dev marker";

    private static HeldLook HeldClass(string hand, PresetHeld h, string role, int v, LookContext ctx, List<string> notices)
    {
        var family = h.Class;
        if (!ctx.Weapons.Families.TryGetValue(family, out var hf) || hf.InvalidReason is not null)
        {
            notices.Add($"[looks] role '{role}': held class '{family}' has no model in weapon-models.json; drawn as the placeholder");
            return new HeldLook(hand, "placeholder", 1, 0, "unknown", "", "one", hand == "off", "unarmed");
        }
        var step = Math.Clamp(h.Step, 1, 4);
        var variant = LookHash.Pick($"{role}:{v}:held:{hand}", Math.Max(1, ctx.Weapons.VariantCount(family, step)));
        var material = ctx.Palette.Materials.ContainsKey(h.Material) ? h.Material : "unknown";
        if (material == "unknown" && h.Material != "unknown")
            notices.Add($"[looks] role '{role}': held material '{h.Material}' is not a palette key; drawn as 'unknown'");
        // No item: the grip follows the class's default hands (a villager holds a spear in both, a sword in one).
        var grip = WeaponModelLook.GripOf("default", family, hand != "off", ctx);
        return new HeldLook(hand, family, step, variant, material, "", grip, family == "bow" || hand == "off", family);
    }

    /// <summary>A worn prop (BACK, HEAD, TORSO): its kit piece plus the flaps authored as its companions
    /// ("&lt;prop&gt;.flap.X", the apron's, which section 3.1.6 lists in the prop's row), in its own fixed material.</summary>
    private static IEnumerable<LookPiece> WornProp(string propId, string role, LookContext ctx, List<string> notices)
    {
        if (!ctx.Kit.Pieces.TryGetValue(propId, out var kp))
        {
            notices.Add($"[looks] role '{role}': worn prop '{propId}' is not a humanoid-kit.json piece; not drawn");
            yield break;
        }
        foreach (var p in ctx.Kit.Pieces.Values.Where(p => p == kp || p.AuthoredId.StartsWith(propId + ".flap.", StringComparison.Ordinal)))
        {
            var material = p.Material ?? "unknown";
            if (p.Material is null) notices.Add($"[looks] worn prop piece '{p.Id}' names no material; drawn as 'unknown'");
            yield return new LookPiece(p.Id, material, p.Layer, p.Slot, p.Surface, "", "");
        }
    }

    /// <summary>Spec 4.5 step 7: the tabard (front and back), its two flaps and the emblem on its front and back,
    /// in the table index's tabard colour and emblem shape.</summary>
    private static IEnumerable<LookPiece> EmblemPieces(int i, LookContext ctx, List<string> notices)
    {
        var shapes = ctx.Npc.Emblems.Shapes;
        var shape = shapes[i % shapes.Count];
        var tabard = "tabard." + i.ToString(CultureInfo.InvariantCulture);
        var emblem = "emblem." + i.ToString(CultureInfo.InvariantCulture);
        foreach (var (id, material) in new[]
                 {
                     ("faction.tabard", tabard), ("faction.tabard.flap.R", tabard), ("faction.tabard.flap.L", tabard),
                     ($"faction.emblem.{shape}", emblem), ($"faction.emblem.{shape}.back", emblem),
                 })
        {
            if (!ctx.Kit.Pieces.TryGetValue(id, out var kp))
            {
                notices.Add($"[looks] faction piece '{id}' is not a humanoid-kit.json piece; not drawn");
                continue;
            }
            yield return new LookPiece(id, material, kp.Layer, kp.Slot, kp.Surface, "", "");
        }
    }

    /// <summary>A build drawn by the kit's builds.*.weight, cumulative in key order (slim, standard, broad), when
    /// the variation mode is "weighted"; uniform otherwise.</summary>
    private static string DrawBuild(string key, string mode, KitCatalog kit)
    {
        var names = kit.Builds.Keys.ToArray();
        if (names.Length == 0) return kit.Player.Build;
        if (mode != "weighted") return names[LookHash.Pick(key, names.Length)];
        var total = kit.Builds.Values.Sum(b => Math.Max(0, b.Weight));
        if (total <= 0) return names[LookHash.Pick(key, names.Length)];
        var u = LookHash.Hash01(key) * total;
        var acc = 0.0;
        foreach (var (name, b) in kit.Builds)
        {
            acc += Math.Max(0, b.Weight);
            if (u < acc) return name;
        }
        return names[^1];
    }

    private static string Uniform(string key, IReadOnlyList<string> options, string fallback)
        => options.Count == 0 ? fallback : options[LookHash.Pick(key, options.Count)];

    /// <summary>A choice by its weight table (the beard's), cumulative in table order.</summary>
    private static string Weighted(string key, IReadOnlyDictionary<string, double> table, string fallback)
    {
        var total = table.Values.Sum(w => Math.Max(0, w));
        if (total <= 0) return fallback;
        var u = LookHash.Hash01(key) * total;
        var acc = 0.0;
        string? last = null;
        foreach (var (name, w) in table)
        {
            acc += Math.Max(0, w);
            last = name;
            if (u < acc) return name;
        }
        return last ?? fallback;
    }
}
