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
///
/// Revision 3 (S3; D93, D102): <see cref="Race"/> (a races key, or null: no NPC JSON has a race field, gap #22, so
/// it is null on every game path and the villager composes as npc-looks.json's race default, Planoman; only the
/// engine's PEOPLE_RACE preview writes it), <see cref="Climate"/> (cold, damp, mild or null) and
/// <see cref="Place"/> (the settlement's name, the key a place-drawn detail layer uses; null reads as "world"). A
/// settlement's name is world data, as a nation is, never the NPC's own name.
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
    public string? Race;
    public string? Climate;
    public string? Place;
}

/// <summary>
/// A villager's look, by formula (people spec 4.5, D8, D20, D59, D60, D75, D87): the same kit as the player,
/// muted, without flair and without the mark. The role comes from the NPC's existing fields through npc-looks.json's
/// ordered rules; within a role, a variation index from the look seed picks among at most `variants` looks, so a
/// crowd of 45 is varied but bounded, and every look is a pure function of (facts, context, emblem table).
///
/// Revision 3 (S3; D93, D102): the race first (step 0), then identity from that race's tables, its detail layers
/// and its always-worn pieces, its gear through its fit, and the outfit finished on its body. For a race other than
/// Planoman every variation key gains the race in front ("{race}:{role}:{v}:{field}"), so a guard of one seed is a
/// different look on each race; Planoman's keys, tables and steps are exactly revision 2's, so every Planoman
/// villager's look is byte-equal to before (S3's inertness proof).
///
/// Revision 4 (review 2, RV4R2-11; fact 178; F2a): a STATIC PARTIAL class in two files, so the two tracks that each
/// re-route half of a villager's look never write one file. This file is the armor track's (the race, the role, the
/// identity, the worn gear, the worn props and the emblem; AR1b composes a preset's slots through GearLayers.Compose
/// behind GearPath, AR8 retires the legacy branch); <c>NpcLook.Held.cs</c> is the weapons track's (step 5's held
/// half: the preset's held classes and its held props; WE1 composes them through the held grammar behind HeldPath,
/// WE9 retires the legacy branch). The split moved code only: every call, its order and every notice's order are as
/// before, so every villager's look is byte-equal (NpcLookTests unedited, [peoplehash] unchanged).
/// </summary>
public static partial class NpcLook
{
    /// <summary>The place a place-drawn detail layer keys on when the NPC is in no settlement (D102, spec 4.5).</summary>
    public const string NoPlace = "world";

    public static LookRecipe For(NpcFacts facts, LookContext ctx, EmblemTable emblems, bool devMarkersOn)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var kit = ctx.Kit;
        var cfg = ctx.Npc;
        var notices = new List<string>();

        // 0. The race (D93): the NPC's, else npc-looks.json's default. An unknown race is the default plus a notice
        // (spec 4.5), and a default the kit does not hold is Planoman plus a notice: a villager is never undrawn.
        var race = RaceOf(facts, kit, cfg, notices);
        var block = LookRace.Block(kit, race);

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
        // most `variants` looks per tint and emblem (per race, revision 3: the race enters every key but v's).
        var v = LookHash.Pick(facts.LookSeed + ":v", Math.Max(1, preset.Variants));
        var prefix = block is null ? "" : race + ":";
        string Key(string field) => $"{prefix}{role}:{v}:{field}";

        // 3. Identity, from the race's tables (Planoman's are the root's, read as before).
        string build, head, hair, beard;
        int skin, accent;
        var hairs = block?.Hair ?? kit.Hair;
        var beards = block?.Beards ?? kit.Beards;
        if (block is null)
        {
            build = DrawBuild(Key("build"), cfg.Variation.Build, kit.Builds, kit.Player.Build);
            head = Uniform(Key("head"), kit.Heads.Keys.ToArray(), kit.Player.Head);
            hair = Uniform(Key("hair"), kit.Hair.Keys.ToArray(), "none");
            beard = Weighted(Key("beard"), cfg.Variation.Beard, "none");
            skin = Math.Max(0, LookHash.Pick(Key("skin"), kit.SkinTones.Count));
            accent = -1;
        }
        else
        {
            var builds = RaceTree.BuildsOf(kit, race);
            build = DrawBuild(Key("build"), cfg.Variation.Build, builds, builds.Keys.First());
            head = DrawHead(Key("head"), block, RaceTree.HeadsOf(kit, race));
            hair = Uniform(Key("hair"), hairs.Keys.ToArray(), "none");
            // Hair and beards only where the race has them (spec 4.5): the beard table's words this race's table
            // does not hold are not drawn, so a race whose beards are { none } is always beardless.
            beard = Weighted(Key("beard"), cfg.Variation.Beard.Where(kv => beards.ContainsKey(kv.Key))
                                                         .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal), "none");
            var tones = block.Tones;
            var ramp = tones?.Skin ?? kit.SkinTones;
            skin = Math.Max(0, LookHash.Pick(Key("skin"), ramp.Count));
            accent = AccentOf(tones, skin, Key("accent"));
        }
        var hairTone = Math.Max(0, LookHash.Pick(Key("hairTone"), kit.HairTones.Count));

        var pieces = new List<LookPiece>();
        pieces.AddRange(PlayerLook.IdentityPieces(hairs, hair, "hair", ctx, notices));
        pieces.AddRange(PlayerLook.IdentityPieces(beards, beard, "beard", ctx, notices));
        if (block is not null)
        {
            // The detail layers (D102): each layer's option by its weights under the villager's key, except a layer
            // with a climate map, which is a property of the PLACE (the lore's adaptation, world:134): the climate's
            // option when the settlement's climate is known, else one draw per place, so every Versyn of one village
            // shares a trailer form whoever they are.
            foreach (var (name, layer) in block.Features)
            {
                var option = FeatureOption(layer, facts, Key("feature:" + name));
                if (layer.Options.TryGetValue(option, out var ids))
                    pieces.AddRange(LookRace.Pieces(ids, $"races.{race}.features.{name}.{option}", ctx, notices));
            }
            pieces.AddRange(LookRace.Pieces(block.Always, $"races.{race}.always", ctx, notices));
        }

        // 4. Gear: per preset slot a weight from its pick list, a family, a step with the tag bonus, a variant and
        // the preset's material, expanded by the same function GearLook uses (spec 4.2 step 6). Revision 3: the
        // family passes through the race's fit.family map, the one reading GearLook uses (spec 3.5: "a race's preset
        // slots pass through its fit"), and each slot's two materials are kept for the race's replacements.
        var fit = block?.Fit;
        var slotMaterials = new Dictionary<string, SlotMaterials>(StringComparer.Ordinal);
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
            // Revision 4 (review 2, RV4R2-11; spec 3.5, 4.8): with GearPath Layered, a preset slot whose family (after the
            // people's layered family map) has an outfit is composed through GearLayers.Compose at the step WITH the role's
            // step bonus, its variant drawn by the same preset key, exactly as GearLook composes an item's; every other
            // slot, and every slot on Legacy, runs the revision-3 lines below unchanged.
            if (ctx.GearPath == GearPathMode.Layered && ctx.Layers is GearLayersCatalog layers
                && GearLook.LayeredOutfitId(slot, family.Name, race, layers) is { } outfitId)
            {
                var layered = GearLook.LayeredResult(GearLook.PresetItem(slot, family.Name, step, ps.Material), slot, outfitId,
                                                     weight, step, Key("variant:" + slot), ps.Material, race, layers, ctx, notices);
                pieces.AddRange(layered.Pieces);
                slotMaterials[slot] = new SlotMaterials(ps.Material, GearLook.BaseMaterialOf(slot, outfitId, ctx) ?? ps.Material);
                if (slot == "chestplate") chestSplay = layered.ArmSplayDeg;
                continue;
            }
            if (fit is not null)
            {
                if (GearLook.MapFamily(fit, slot, family, step, variant, race, ctx, notices, $"role '{role}'") is not { } drawn)
                {
                    pieces.Add(GearLook.PlaceholderPiece(slot));
                    continue;
                }
                (family, variant) = drawn;
            }
            pieces.AddRange(GearLook.Expand(family, step, variant, ps.Material, slot, ctx, notices));
            slotMaterials[slot] = new SlotMaterials(ps.Material, family.BaseMaterial);
            if (slot == "chestplate") chestSplay = (float)family.ArmSplayDeg;
        }

        // 5. Held items and props. A held class goes through WeaponModelLook's family, step and material rules
        // (there is no item, so the preset names them); a held prop names its own material (DAT-11). A worn prop is
        // listed as built; the race's fit replaces it in LookOutfit.Finish, in the prop's own material (spec 3.1.12).
        // The held half lives in NpcLook.Held.cs (the weapons track's file); the props stay ONE loop here, in key
        // order, so a held prop's notice and a worn prop's notice keep the order they always had (byte-equal looks).
        var held = HeldClasses(preset, Key, role, ctx, notices);
        foreach (var (where, propId) in preset.Props.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (IsHeldProp(where))
            {
                held.Add(HeldProp(where, propId, role, ctx, notices));
                continue;
            }
            pieces.AddRange(LayeredProps(ctx) is { } wl && wl.Config.Props.TryGetValue(propId, out var archetype)
                ? LayeredWorn(propId, archetype, WornMaterial(propId, ctx), PropTier(bonus, cfg), race, role, wl, ctx, notices)
                : WornProp(propId, role, ctx, notices));
        }

        // 7. The emblem (D60, D87): the nation's, or for a canonical NPC its faction's, by the world's table.
        if (preset.Emblem)
        {
            var name = !string.IsNullOrEmpty(facts.FactionPrimary) ? facts.FactionPrimary! : facts.Nation ?? "";
            var i = emblems.IndexOf(name);
            if (i >= 0)
            {
                // D183: on the layered path the tabard and its flaps are the over.tabard archetype (props), grown over
                // whatever the chest wears; the emblems stay kit pieces, seated on the outermost layered surface.
                var tabard = "tabard." + i.ToString(CultureInfo.InvariantCulture);
                var layeredTabard = LayeredProps(ctx) is { } wl && wl.Config.Props.TryGetValue("faction.tabard", out var tabardArch)
                    ? LayeredWorn("faction.tabard", tabardArch, tabard, PropTier(bonus, cfg), race, role, wl, ctx, notices).ToList()
                    : null;
                if (layeredTabard is not null) pieces.AddRange(layeredTabard);
                pieces.AddRange(EmblemPieces(i, ctx, notices, withTabard: layeredTabard is null));
            }
        }

        // 6. The tint: the role's (one per role, D15), muted (D20).
        var tint = ctx.RoleTints.TryGetValue(role, out var t) ? t : cfg.DevMarker.Color;
        var muted = RoleTints.Mute(tint, cfg.Muted);

        // 8. The race's replacements, the hide rules and placement parameters on the race's body, and the sort,
        // shared with PlayerLook; muted, no flair, no mark. The race's splay addition and wing yield as for a player
        // (both zero for Planoman). A villager never unfurls (spec 5.10): the yield is a rest turn.
        var finished = LookOutfit.Finish(pieces, race, build, ctx, head, slotMaterials);
        var (wingOut, wingBack) = LookRace.WingYield(block, finished);
        return new LookRecipe
        {
            KitVersion = kit.KitVersion,
            Race = race,
            Build = build,
            Head = head,
            SkinTone = skin,
            AccentTone = accent,
            HairTone = hairTone,
            UnderlayerTint = muted,
            Muted = true,
            ArmSplayDeg = (chestSplay ?? PlayerLook.DefaultSplayDeg) + (float)(block?.RestSplayAddDeg ?? 0),
            WingOutDeg = wingOut,
            WingBackDeg = wingBack,
            Pieces = finished,
            Held = LookOutfit.SortHeld(held),
            Flair = Array.Empty<FlairItem>(),
            Mark = false,
            DevMarker = fallback && devMarkersOn,
            Notices = notices,
        };
    }

    /// <summary>
    /// Step 0 (D93): <c>facts.Race ?? race.default</c>. A race the kit does not hold (or refused) is the default
    /// plus one notice; a default the kit does not hold is Planoman plus one notice. Planoman is valid on every kit
    /// (G is the Planoman, D90), so the chain always ends on a body that composes.
    /// </summary>
    public static string RaceOf(NpcFacts facts, KitCatalog kit, NpcLooksConfig cfg, ICollection<string>? notices = null)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var fallbackRace = cfg.Race.Default;
        if (!LookRace.IsValid(kit, fallbackRace))
        {
            notices?.Add($"[looks] npc-looks.json race.default '{fallbackRace}' is not a loaded race of humanoid-kit.json; villagers are drawn as {KitCatalog.Planoman}");
            fallbackRace = KitCatalog.Planoman;
        }
        if (facts.Race is not { } race) return fallbackRace;
        if (LookRace.IsValid(kit, race)) return race;
        notices?.Add($"[looks] race '{race}' is not a loaded race of humanoid-kit.json; drawn as {fallbackRace}");
        return fallbackRace;
    }

    /// <summary>
    /// D102: one detail layer's option. A layer with a climate map is drawn per PLACE: the climate's option when
    /// <c>facts.Climate</c> is one the map names, else <c>Hash01(place + ":climate")</c> over the layer's weights,
    /// with <c>place = facts.Place ?? "world"</c>. Any other layer is drawn per villager under its key. An option the
    /// weights do not reach (an all-zero table) is the layer's default.
    /// </summary>
    public static string FeatureOption(KitFeatureLayer layer, NpcFacts facts, string villagerKey)
    {
        if (layer.Climate is { } climate)
        {
            if (facts.Climate is { } c && climate.TryGetValue(c, out var byClimate)) return byClimate;
            return LookRace.Weighted(LookHash.Hash01((facts.Place ?? NoPlace) + ":climate"), layer.Weights, layer.Default);
        }
        return LookRace.Weighted(LookHash.Hash01(villagerKey), layer.Weights, layer.Default);
    }

    /// <summary>D103 accentFrom: "seed", one accent per look drawn under its key; "skin", the accent at the skin
    /// tone's index (the Arval and Nerrus pair them), held to the ramp's last; "none" or an empty ramp, -1.</summary>
    private static int AccentOf(KitRaceTones? tones, int skin, string key)
    {
        if (tones is null || tones.Accent.Count == 0) return -1;
        return tones.AccentFrom switch
        {
            "seed" => Math.Max(0, LookHash.Pick(key, tones.Accent.Count)),
            "skin" => Math.Min(skin, tones.Accent.Count - 1),
            _ => -1,
        };
    }

    /// <summary>A race's head shape: by its heads' weights when any head writes one (the Versyn muzzle, blunt 0.6
    /// and long 0.4), cumulative in file order, a head without a weight counting 0; else uniformly.</summary>
    private static string DrawHead(string key, KitRace race, IReadOnlyList<string> heads)
    {
        if (heads.Count == 0) return "";
        if (race.Heads is { } table && table.Values.Any(h => h.Weight is not null))
            return LookRace.Weighted(LookHash.Hash01(key), heads.ToDictionary(h => h, h => table[h].Weight ?? 0.0, StringComparer.Ordinal), heads[0]);
        return heads[LookHash.Pick(key, heads.Count)];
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

    /// <summary>The layered config a villager's worn props are composed from (D183): the context's, on the layered path
    /// only; null on Legacy, where every worn prop is the kit piece it always was.</summary>
    private static GearLayersCatalog? LayeredProps(LookContext ctx)
        => ctx.GearPath == GearPathMode.Layered ? ctx.Layers as GearLayersCatalog : null;

    /// <summary>A worn prop's tier: a villager's props are dressed at the role's step bonus over step 1, capped as its
    /// gear is (spec 3.5, 3.8.14: the same outfits, muted, at steps 1-3 with the step bonus).</summary>
    private static int PropTier(int bonus, NpcLooksConfig cfg) => Math.Clamp(Math.Min(1 + bonus, cfg.StepBonus.Max), 1, 4);

    /// <summary>A worn prop's material: the revision-3 kit piece's fixed material when it has one (the pack's cloth),
    /// else "unknown" (marked, D21). The layered archetype's own material rule then decides (spec 3.8.19.2).</summary>
    private static string WornMaterial(string propId, LookContext ctx)
        => ctx.Kit.Pieces.TryGetValue(propId, out var kp) && kp.Material is { } m ? m : "unknown";

    /// <summary>
    /// A worn prop as layered assets (D183, RA fix 8): its <c>props</c> archetype and every archetype named
    /// <c>&lt;archetype&gt;.flap.&lt;x&gt;</c> (the tabard's and the apron's flaps, both sides of a <c>.X</c> one; the
    /// revision-3 rule that wore a prop with its <c>.flap.</c> pieces, kept), each through GearLayers.ComposeWorn (the ONE
    /// builder of props and straps), together as one worn outfit so LookOutfit resolves them with the gear: a tabard then
    /// lies on a cuirass, never inside it. A miss in any of them is one notice and the prop is drawn as the revision-3 kit
    /// piece it was (D21: never half a prop).
    /// </summary>
    private static IEnumerable<LookPiece> LayeredWorn(string propId, string archetype, string material, int tier, string race, string role,
                                                      GearLayersCatalog layers, LookContext ctx, List<string> notices)
    {
        var ids = new List<string> { archetype };
        foreach (var flap in layers.Config.Assets.Keys.Where(k => k.StartsWith(archetype + ".flap.", StringComparison.Ordinal))
                                                     .OrderBy(k => k, StringComparer.Ordinal))
            ids.AddRange(flap.EndsWith(".X", StringComparison.Ordinal) ? new[] { flap[..^1] + "R", flap[..^1] + "L" } : new[] { flap });
        var instances = ids.Select(id => GearLayers.ComposeWorn(id, "prop", material, tier, race, null, ctx)).ToList();
        if (instances.Any(l => l.Kind == GearLayers.PlaceholderKind))
        {
            notices.Add($"[layers] role '{role}': worn prop '{propId}' maps to '{archetype}', which does not compose as a weightless worn asset; drawn as the kit piece");
            return WornProp(propId, role, ctx, notices).ToList();
        }
        // C-3: the flaps hang from the prop's hem, so the one hanger check runs over the worn outfit as it does over gear
        // (a flap whose prop failed to compose is already the kit fallback above; this keeps a renamed hanger loud).
        LayeredComposer.DanglingHangers(instances, $"worn.{propId}", notices);
        var outfit = new LayeredOutfit("worn", propId, "", tier, -1, material, race,
                                       instances.OrderBy(l => l.Ord).ThenBy(l => l.Ply).ThenBy(l => l.PieceId, StringComparer.Ordinal).ToList(),
                                       "", Array.Empty<string>());
        outfit = outfit with { StructureKey = ArmorSentence.Key(outfit) };
        return outfit.Layers.Select(l => new LookPiece(l.PieceId, l.Material, l.Ord,
                                                      l.Params["slot"] is JsonValue sv && sv.TryGetValue<string>(out var vs) ? vs : "TORSO",
                                                      l.Surface, "", "")
        {
            Tier = l.Tier, Stratum = l.Stratum, Ply = l.Ply, Source = new LayerSource(outfit, l, null),
        }).ToList();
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
    private static IEnumerable<LookPiece> EmblemPieces(int i, LookContext ctx, List<string> notices, bool withTabard = true)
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
            if (!withTabard && id.StartsWith("faction.tabard", StringComparison.Ordinal)) continue;
            if (!ctx.Kit.Pieces.TryGetValue(id, out var kp))
            {
                notices.Add($"[looks] faction piece '{id}' is not a humanoid-kit.json piece; not drawn");
                continue;
            }
            yield return new LookPiece(id, material, kp.Layer, kp.Slot, kp.Surface, "", "");
        }
    }

    /// <summary>A build drawn by the race's builds.*.weight (the root's for Planoman), cumulative in key order
    /// (slim, standard, broad), when the variation mode is "weighted"; uniform otherwise; <paramref name="fallback"/>
    /// for a race with no builds.</summary>
    private static string DrawBuild(string key, string mode, IReadOnlyDictionary<string, KitBuild> builds, string fallback)
    {
        var names = builds.Keys.ToArray();
        if (names.Length == 0) return fallback;
        if (mode != "weighted") return names[LookHash.Pick(key, names.Length)];
        var total = builds.Values.Sum(b => Math.Max(0, b.Weight));
        if (total <= 0) return names[LookHash.Pick(key, names.Length)];
        var u = LookHash.Hash01(key) * total;
        var acc = 0.0;
        foreach (var (name, b) in builds)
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
