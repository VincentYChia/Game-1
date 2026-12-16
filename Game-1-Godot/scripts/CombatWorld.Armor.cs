using System.Globalization;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

/// <summary>
/// The people build's armor loadout (people spec D66, task W0g; docs/PEOPLE_AND_GEAR_BUILD_SPEC.md): the sibling of
/// WEAPON_LOADOUT (CombatWorld.Weapons.cs) for what is WORN. CombatWorld.cs is edited at one anchor only, the call
/// after ApplyLoadoutFromEnv at the end of Build.
///
/// WHY AN ARMOR LOADOUT EXISTS AT ALL. The owner asked for all four armor weights in every armor slot (Q5, D5), but
/// only six armor items ship, all light or heavy (spec fact 30): robes, padded, mail, every T3-T4 step and the kite and
/// tower shields have no item, so no play session and no review capture could ever put them on a body. A PREVIEW ITEM
/// fills that hole: a code-built EquipmentItem whose id, "preview:&lt;slot&gt;:&lt;family&gt;:&lt;tier&gt;:&lt;material&gt;", names its family, tier
/// and material outright, so GearLook and WeaponModelLook read those three directly before every other rule (spec 4.2
/// step 0, 4.3 step 2). Revision 0's preview id carried no family hook, so every preview resolved through tags and
/// subtype to `unknown` magenta, and "@mail" could draw padded, the other medium family (COR-12): the id is the hook.
///
/// WHY A PREVIEW CARRIES WHAT IT CARRIES (D66, field by field). Tier is set, so the item's own tier agrees with the id's;
/// Tags hold the family's weight word, so a reader of armor_type sees the weight the family is drawn as; Subtype is the
/// family word; ItemType is "shield" for a shield family (the off-hand matrix and the held look both key on it) and
/// "armor" otherwise, as the database parses a shipped armor piece; Defense is 0, so a preview never changes the damage
/// the player takes (real armor does, which is why the trace refuses this loadout, below). It is written straight into
/// the equipment slot and never into the inventory, and the save skips any "preview:" id (W0f, fact 83), so a save
/// taken under ARMOR_LOADOUT reloads with that slot empty, as if it had never been worn.
///
/// WHY THE TRACE REFUSES IT. The parity trace hashes the player's health (weapon spec fact 33), and real armor changes
/// every enemy hit on the player, so an ARMOR_LOADOUT left exported in a shell would silently move FINAL and make an
/// arm's baseline worthless. It is refused under COMBAT_TRACE=1 with one error, before anything is loaded or written,
/// so the trace runs on exactly the outfit it always had (spec 10.2: "refused under the trace").
///
/// WHY IT REFUSES WHAT IT REFUSES. A slot the grammar does not name (the hands are WEAPON_LOADOUT's) and a family the
/// configs do not define are refused naming the entry, never drawn as a guess: a loadout that quietly dropped or
/// remapped an entry would put a different outfit on the body than the one the caller is reviewing, and nothing on
/// screen would say so. The same holds for a tier outside 1-4, a material the palette does not define, an item worn
/// in a slot that is not its own (Equip puts an item only in its own slot, fact 52), and a slot named twice.
/// </summary>
public partial class CombatWorld
{
    /// <summary>The slots D66's grammar names, in the order the printed loadout lists them. The two hands belong to
    /// WEAPON_LOADOUT, except offHand, where the shields D5 previews are worn.</summary>
    private static readonly string[] ArmorLoadoutSlots =
        { "helmet", "chestplate", "leggings", "boots", "gauntlets", "accessory", "offHand" };

    /// <summary>The armor tiers a family has steps for (spec 3.1.7: four cumulative steps). A preview outside them would
    /// be clamped by GearLook with a notice, so the body would show a different tier than the id names.</summary>
    private const int ArmorPreviewMinTier = 1;
    private const int ArmorPreviewMaxTier = 4;

    /// <summary>
    /// ARMOR_LOADOUT=&lt;spec&gt; (D66), applied once, at the end of Build, right after WEAPON_LOADOUT, so an offHand
    /// entry here is what the off hand holds when both are set. Unset or blank (after Trim) is unset: nothing is loaded
    /// and no slot is touched, so a normal session starts with the outfit Build gave it. A refused spec pushes exactly
    /// one error, naming the entry, and writes no slot.
    /// </summary>
    private void ApplyArmorLoadoutFromEnv()
    {
        var spec = (global::System.Environment.GetEnvironmentVariable("ARMOR_LOADOUT") ?? "").Trim();
        if (spec.Length == 0) return;
        if (!ApplyArmorLoadout(spec, out var error))
            GD.PushError($"[armor] ARMOR_LOADOUT refused: {error}");
    }

    /// <summary>
    /// Apply an armor loadout: <c>&lt;entry&gt;[;&lt;entry&gt;]</c>, each entry <c>&lt;slot&gt;:&lt;itemId&gt;[+&lt;enchId&gt;...]</c> for a
    /// shipped item or <c>&lt;slot&gt;:@&lt;family&gt;[/&lt;tier&gt;][/&lt;material&gt;]</c> for a preview item.
    ///
    /// Every entry is built and checked before any slot is written, so a spec whose second entry is refused cannot leave
    /// its first entry worn. Only the slots the spec names are written. WHY NOT CLEAR ALL SEVEN FIRST, as WEAPON_LOADOUT
    /// clears both hands: offHand is shared with WEAPON_LOADOUT, which runs first, and clearing it here would wipe that
    /// loadout's off: entry whenever the armor spec did not mention the off hand. A spec that names a slot states it
    /// completely; a slot it does not name is left as Build and WEAPON_LOADOUT left it.
    ///
    /// The slots are written directly, never through EquipmentManager.Equip, for the reason WEAPON_LOADOUT gives: Equip
    /// enforces level and stat requirements a fresh character fails (steel_helm needs level 8), and a preview item has no
    /// requirements worth checking. EquipmentManager.Changed has no subscriber, so the direct write skips nothing.
    /// </summary>
    /// <returns>True when the outfit is in place; false with <paramref name="error"/> naming the entry.</returns>
    private bool ApplyArmorLoadout(string spec, out string error)
    {
        error = "";
        if (TraceRequested)
        {
            error = "the parity trace is running (COMBAT_TRACE=1): armor changes the damage the player takes, which the " +
                    "trace hashes, so the trace keeps its own outfit";
            return false;
        }
        if (_pc is null || EquipDb is null || _recipeDb is null)
        {
            error = "the combat world is not built yet (no character, equipment or recipe database)";
            return false;
        }

        var configs = new ArmorPreviewConfigs();
        var built = new Dictionary<string, EquipmentItem>(StringComparer.Ordinal);
        var enchantments = 0;
        foreach (var raw in spec.Split(';'))
        {
            var entry = raw.Trim();
            if (!BuildArmorEntry(entry, configs, out var slot, out var item, out var applied, out error)) return false;
            if (built.ContainsKey(slot))
            {
                // The second entry would silently replace the first, and the printed outfit would not be the one the
                // caller wrote.
                error = $"entry '{entry}': the {slot} slot is already named by an earlier entry";
                return false;
            }
            built[slot] = item;
            enchantments += applied;
        }

        var slots = _pc.Equipment.Slots;
        foreach (var (slot, item) in built) slots[slot] = item;

        // One line, in the grammar's slot order (not the spec's), each worn item with the subtype and tier it carries:
        // the line is how a reviewer or a harness confirms that "@mail/3/steel" became a mail tier-3 item, not only
        // that some id was written.
        var worn = ArmorLoadoutSlots.Where(built.ContainsKey)
            .Select(s => $"{s}={built[s].ItemId}[{built[s].Subtype} T{built[s].Tier.ToString("0.##", CultureInfo.InvariantCulture)}]");
        GD.Print($"[armor] loadout {spec} -> {string.Join(" ", worn)} enchantments={enchantments}");
        return true;
    }

    /// <summary>
    /// One entry: its slot, the item it wears there and the enchantments applied to that item. A shipped item goes
    /// through WEAPON_LOADOUT's own entry builder (BuildLoadoutEntry), so an armor enchantment is checked by the very same
    /// rules - a loaded enchantment recipe, applicable by its applicableTo, accepted by ApplyEnchantment - and never by a
    /// second copy of them that could drift. A preview item is built by <see cref="BuildArmorPreview"/>.
    /// </summary>
    private bool BuildArmorEntry(string entry, ArmorPreviewConfigs configs, out string slot, out EquipmentItem item,
                                 out int applied, out string error)
    {
        slot = "";
        item = null!;
        applied = 0;
        error = "";

        var cut = entry.IndexOf(':');
        if (cut <= 0)
        {
            error = $"entry '{entry}': no slot (write <slot>:<itemId> or <slot>:@<family>[/<tier>][/<material>])";
            return false;
        }
        slot = entry[..cut].Trim();
        var body = entry[(cut + 1)..].Trim();
        if (Array.IndexOf(ArmorLoadoutSlots, slot) < 0)
        {
            error = $"entry '{entry}': unknown slot '{slot}' (the armor loadout names {string.Join(", ", ArmorLoadoutSlots)}; " +
                    "the main hand is WEAPON_LOADOUT's)";
            return false;
        }

        if (body.StartsWith('@')) return BuildArmorPreview(entry, slot, body[1..], configs, out item, out error);

        // A second ':' would reach BuildLoadoutEntry as its own main:/off: hand prefix and put the item in a hand.
        if (body.Length == 0 || body.Contains(':'))
        {
            error = $"entry '{entry}': no item id after '{slot}:'";
            return false;
        }
        if (!BuildLoadoutEntry(body, out _, out var created, out applied, out var inner))
        {
            // BuildLoadoutEntry names the text it was given; the caller wrote the whole entry, slot included.
            var prefix = $"entry '{body}': ";
            error = $"entry '{entry}': " + (inner.StartsWith(prefix, StringComparison.Ordinal) ? inner[prefix.Length..] : inner);
            return false;
        }
        if (created.Slot != slot)
        {
            error = $"entry '{entry}': {created.ItemId} is worn in {created.Slot}, not {slot}";
            return false;
        }
        item = created;
        return true;
    }

    /// <summary>
    /// D66's preview item for <c>@&lt;family&gt;[/&lt;tier&gt;][/&lt;material&gt;]</c>. The family must be one the configs define
    /// for that slot: for an armor slot, a member of gear-looks.json familyFor[slot] under some weight (the same lookup
    /// GearLook's step 0 makes, in the same order, so the weight written into the tags is the weight the look draws);
    /// for offHand, a shield family (gear-looks.json shieldSubtypes' values). The accessory slot has no families (its
    /// subtypes name pieces, not families), so a preview there is an unknown family.
    ///
    /// The fields after the family: one field is the tier when it is a whole number and the material otherwise; two
    /// fields are tier then material. Omitted, the tier is previewDefaults.tier and the material is the family's
    /// baseMaterial (humanoid-kit.json), or previewDefaults.itemMaterial when that is "item". A shield family has no
    /// baseMaterial in any config (weapon-models.json carries none), so a shield preview's default is
    /// previewDefaults.itemMaterial, the same "the item's material, which a preview does not have" reading.
    /// </summary>
    private static bool BuildArmorPreview(string entry, string slot, string spec, ArmorPreviewConfigs configs,
                                          out EquipmentItem item, out string error)
    {
        item = null!;
        error = "";
        var gear = configs.Gear;

        var fields = spec.Split('/').Select(f => f.Trim()).ToArray();
        var family = fields[0];
        if (family.Length == 0)
        {
            error = $"entry '{entry}': no family after '@'";
            return false;
        }
        if (fields.Length > 3)
        {
            error = $"entry '{entry}': too many fields (write @<family>[/<tier>][/<material>])";
            return false;
        }

        var tier = gear.PreviewDefaults.Tier;
        string? material = null;
        if (fields.Length == 2)
        {
            if (int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var t)) tier = t;
            else material = fields[1];
        }
        else if (fields.Length == 3)
        {
            if (!int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out tier))
            {
                error = $"entry '{entry}': tier '{fields[1]}' is not a whole number";
                return false;
            }
            material = fields[2];
        }
        if (tier < ArmorPreviewMinTier || tier > ArmorPreviewMaxTier)
        {
            error = $"entry '{entry}': tier {tier} is outside {ArmorPreviewMinTier}-{ArmorPreviewMaxTier}";
            return false;
        }
        if (material is { Length: 0 })
        {
            error = $"entry '{entry}': an empty material after '/'";
            return false;
        }

        string? weight = null;
        var shield = slot == "offHand";
        if (shield)
        {
            var shields = gear.ShieldSubtypes.Values.Distinct(StringComparer.Ordinal).ToArray();
            if (Array.IndexOf(shields, family) < 0)
            {
                error = $"entry '{entry}': unknown offHand family '{family}' (the shield families are {string.Join(", ", shields)})";
                return false;
            }
            material ??= gear.PreviewDefaults.ItemMaterial;
        }
        else
        {
            var known = gear.FamilyFor.TryGetValue(slot, out var byWeight)
                ? byWeight.SelectMany(kv => kv.Value).Distinct(StringComparer.Ordinal).ToArray()
                : Array.Empty<string>();
            weight = byWeight?.Where(kv => kv.Value.Contains(family)).Select(kv => kv.Key).FirstOrDefault();
            if (weight is null)
            {
                error = known.Length == 0
                    ? $"entry '{entry}': unknown {slot} family '{family}' (the {slot} slot has no families; name an item)"
                    : $"entry '{entry}': unknown {slot} family '{family}' (the {slot} families are {string.Join(", ", known)})";
                return false;
            }
            if (material is null)
            {
                // The base material lives with the family's geometry, in the strict kit (D54): no built-in copy exists,
                // so a kit that did not load cannot answer, and the entry must name its material rather than be guessed.
                var kit = configs.Kit;
                if (kit is null || !kit.Families.TryGetValue(slot, out var fams) || !fams.TryGetValue(family, out var kf))
                {
                    var why = kit is null ? $"humanoid-kit.json did not load ({configs.KitWarning})"
                                          : $"humanoid-kit.json defines no {slot} family '{family}'";
                    error = $"entry '{entry}': {why}, so its base material is unknown (write @{family}/<tier>/<material>)";
                    return false;
                }
                material = GearLook.BaseMaterialOf(slot, family, kit) switch { null or "item" => gear.PreviewDefaults.ItemMaterial, var bm => bm };
            }
        }

        // A material the palette does not define would draw `unknown` magenta (D21) on a piece the caller asked for by
        // name: a typo, refused here where it can be named, never shown as if it were the family's look.
        if (!configs.Palette.Materials.ContainsKey(material))
        {
            error = $"entry '{entry}': material '{material}' is not a material-palette.json key";
            return false;
        }

        item = new EquipmentItem
        {
            ItemId = $"preview:{slot}:{family}:{tier.ToString(CultureInfo.InvariantCulture)}:{material}",
            Name = $"Preview {family} (T{tier.ToString(CultureInfo.InvariantCulture)} {material})",
            Tier = tier,
            Rarity = "common",
            Slot = slot,
            Defense = 0,
            ItemType = shield ? "shield" : "armor",
            Subtype = family,
            Tags = weight is null ? new List<string>() : new List<string> { weight },
        };
        return true;
    }

    /// <summary>
    /// The three configs a preview reads, each loaded at most once per loadout and only when an entry needs it: a spec
    /// of shipped items alone loads nothing. They are read here, not through PeopleConfigs (W2b, a later wave), and
    /// none is kept: a loadout runs once per Build. gear-looks.json and material-palette.json follow WIS D26 (the
    /// built-in defaults equal the shipped file, so a load failure still answers, with one warning); humanoid-kit.json
    /// is strict (D54) and may be null. Load notices are left to PeopleConfigs, which reports them once per session.
    /// </summary>
    private sealed class ArmorPreviewConfigs
    {
        private GearLooksConfig? _gear;
        private MaterialPaletteConfig? _palette;
        private KitCatalog? _kit;
        private bool _kitTried;

        public string? KitWarning { get; private set; }

        public GearLooksConfig Gear
        {
            get
            {
                if (_gear is null)
                {
                    var (cfg, warning, _) = GearLooksConfig.Load(ContentPaths.TryGetContentRoot());
                    if (warning is not null) GD.PushWarning($"[armor] {warning}");
                    _gear = cfg;
                }
                return _gear;
            }
        }

        public MaterialPaletteConfig Palette
        {
            get
            {
                if (_palette is null)
                {
                    var (cfg, warning, _) = MaterialPaletteConfig.Load(ContentPaths.TryGetContentRoot());
                    if (warning is not null) GD.PushWarning($"[armor] {warning}");
                    _palette = cfg;
                }
                return _palette;
            }
        }

        public KitCatalog? Kit
        {
            get
            {
                if (!_kitTried)
                {
                    _kitTried = true;
                    var (cfg, warning, _) = KitCatalog.Load(ContentPaths.TryGetContentRoot());
                    _kit = cfg;
                    KitWarning = warning ?? (cfg is null ? "no reason given" : null);
                }
                return _kit;
            }
        }
    }
}
