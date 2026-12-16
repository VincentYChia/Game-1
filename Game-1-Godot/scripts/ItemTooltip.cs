using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Data;

namespace Game1.Godot;

/// <summary>
/// Builds the hover TOOLTIP text for any item — a basic card by default (name, kind, the
/// headline stat, crafted QUALITY, durability) and a full breakdown when advanced tooltips
/// are on (all stats, requirements, tags, enchantments, narrative). Used everywhere items
/// appear: the backpack, the paper-doll, the crafting recipe cards and material menu.
///
/// Crafted quality is read from the certified item's mutable Bonuses bag
/// (Bonuses["craft_quality"]), which the crafting screen stamps when a minigame craft
/// finishes — so a Masterwork blade reads "Masterwork" wherever you hover it.
/// </summary>
public static class ItemTooltip
{
    /// <summary>The quality a crafted equipment instance was made at (or null).</summary>
    public static string? Quality(EquipmentItem eq)
        => eq.Bonuses is JsonObject b && b["craft_quality"] is { } q ? q.GetValue<string>() : null;

    public static string ForEquipment(EquipmentItem eq)
    {
        var adv = UiPrefs.AdvancedTooltips;
        var sb = new StringBuilder();
        sb.Append(eq.Name);
        var q = Quality(eq);
        if (q is not null) sb.Append($"   ·   {q}");
        sb.Append('\n');
        sb.Append(Cap(eq.Rarity)).Append("  ").Append(Cap(eq.ResolveItemType())).Append($"  ·  T{(int)eq.Tier}");

        if (eq.Damage != (0, 0)) sb.Append($"\nDamage {eq.Damage.Min}–{eq.Damage.Max}");
        if (eq.Defense > 0) sb.Append($"\nDefense {eq.Defense}");
        sb.Append($"\nDurability {eq.DurabilityCurrent:0}/{eq.DurabilityMax}");
        if (eq.Enchantments.Count > 0)
            sb.Append($"\nEnchanted: {string.Join(", ", eq.Enchantments.ConvertAll(e => e["name"]?.GetValue<string>() ?? ""))}");

        if (adv)
        {
            sb.Append("\n\n").Append(SwingLine(eq));
            if (eq.ItemType == "tool") sb.Append($"\nEfficiency {eq.Efficiency:0.##}");
            var req = ReqLine(eq.Requirements);
            if (req.Length > 0) sb.Append($"\nRequires: {req}");
            if (eq.Tags.Count > 0) sb.Append($"\nTags: {string.Join(", ", eq.Tags)}");
        }
        else sb.Append("\n\n[detailed tooltips: off]");
        return sb.ToString();
    }

    /// <summary>
    /// The tooltip's own loader, only ever asked for class attacks. Why a private one and not the
    /// CombatWorld's: the tooltip is a static helper with no world to reach (it is built for the backpack,
    /// the paper-doll and the crafting cards alike), and CombatDataLoader is a pure cache over the
    /// engine-free WeaponProfiles table, so a second instance answers every class with numbers identical
    /// to the ones play swings. It reads no content files, so creating it costs nothing at boot.
    /// </summary>
    private static readonly CombatDataLoader Loader = new();

    /// <summary>
    /// The advanced card's line about how the item is used (spec D21, 4.8 item 3).
    ///
    /// For a mainHand item it describes THE SWING PLAY ACTUALLY MAKES, read through PlayerStrikes - the
    /// one place a strike is resolved - so the tooltip can never hold a second copy of reach, arc or
    /// timing. Content "Range" is gone from the line because, since the weapon-profile swap, it drives no
    /// swing at all (fact 31, D1): a fire_crystal_staff authored at range 8 swings 3.0 tiles, and
    /// printing 8 would be the exact lie the swap removed from the sim.
    ///
    /// It honours WEAPON_PROFILES=0 the same way play does (D31): with the flag off every item swings
    /// PlayerStrikes.Unswapped, the whole unarmed row, so the bow reads as the bare-hand arc it then
    /// really swings - 2.6 tiles, 35 deg, 660 ms - not as an arrow the build is not firing.
    ///
    /// Attack speed is not printed for a mainHand item: it is 1.0 for every shipped weapon and is not
    /// wired into any swing (D11), so the cycle is the number that means something to the player.
    /// Rendered text is ASCII ("|", "deg") under the build's ASCII-only rule for new rendered strings,
    /// so the line cannot depend on a glyph the UI font may lack.
    /// </summary>
    private static string SwingLine(EquipmentItem eq)
    {
        // Every other slot (tools, armour, the offHand shield, accessories) is never swung, so it keeps
        // today's line with content Range dropped: that number describes nothing the game does with the
        // item either.
        if (eq.Slot != "mainHand")
            return $"Attack speed {eq.AttackSpeed:0.##}   |   Weight {eq.Weight:0.##}";

        var r = PlayerStrikes.Resolve(eq, Loader);
        var s = CombatWorld.WeaponProfilesEnabled ? r : PlayerStrikes.Unswapped(r, Loader);

        // Cycle is W + A + R + CD of the attack that runs (AttackDefinition.TotalDurationMs is exactly
        // that sum): the time from one accepted click to the next possible one, before the per-click
        // re-split, which only shortens the windup toward a target that is already close (spec 2.1).
        var cycle = $"Cycle {s.Attack.TotalDurationMs:0} ms";
        var weight = $"Weight {eq.Weight:0.##}";

        string line;
        if (s.Projectile is not null)
        {
            // A bow fires an arrow (D6): its reach is the arrow's contact limit, travel plus its own
            // radius, and it has no arc - it flies straight, so printing the release stub's arc would
            // describe a carrier play never spawns.
            line = $"Arrow {s.OuterReach:0.0} tiles   |   {cycle}   |   {weight}";
        }
        else
        {
            // The arc as the attacker sees it: the sector sits SwingOffsetForward ahead of the body, so the
            // angle it subtends from the player is what SweepCompiler compiles into the carrier
            // (SubtendedArcDegrees), not the profile's raw arc about the sector's apex.
            var sub = SweepCompiler.SubtendedArcDegrees(
                PlayerStrikes.SwingOffsetForward, s.Reach, s.Attack.HitboxArcDegrees);
            line = $"Reach {s.OuterReach:0.0} tiles   |   Arc {sub:0} deg   |   {cycle}   |   {weight}";
        }

        // A whip, a sickle or a fishing rod claims to be a weapon but has no class row (D5): it swings
        // the whole unarmed row and draws the magenta miss rig. Saying so stops the numbers above from
        // reading as that item's own design.
        if (s.Claimed && !s.Resolved) line += " (no weapon class: swings as bare hands)";
        return line;
    }

    public static string ForMaterial(MaterialDefinition m)
    {
        var adv = UiPrefs.AdvancedTooltips;
        var sb = new StringBuilder();
        sb.Append(m.Name).Append('\n');
        sb.Append(Cap(m.Rarity)).Append("  ").Append(Cap(m.Category)).Append($"  ·  T{(int)m.Tier}");
        if (adv)
        {
            if (!string.IsNullOrWhiteSpace(m.Narrative)) sb.Append($"\n\n{m.Narrative}");
            if (m.Tags is JsonArray ta && ta.Count > 0)
                sb.Append($"\nTags: {string.Join(", ", ta.OfType<JsonValue>().Select(v => v.ToString()))}");
        }
        return sb.ToString();
    }

    public static string ForStack(ItemStack stack, MaterialDatabase? matDb)
    {
        if (stack.EquipmentData is { } eq) return ForEquipment(eq);
        if (matDb?.GetMaterial(stack.ItemId) is { } m) return ForMaterial(m);
        return stack.ItemId;
    }

    private static string ReqLine(JsonObject req)
    {
        var parts = new List<string>();
        if (req["level"] is { } lvl) parts.Add($"Lv {lvl}");
        if (req["stats"] is JsonObject stats)
            foreach (var kv in stats) parts.Add($"{kv.Key.ToUpperInvariant()} {kv.Value}");
        return string.Join(", ", parts);
    }

    private static string Cap(string s)
        => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
