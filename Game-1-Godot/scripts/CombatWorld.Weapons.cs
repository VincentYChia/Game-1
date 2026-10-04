using System.Text.Json.Nodes;
using Game1.Core;
using Game1.Core.Combat;
using Game1.Core.Data;
using Godot;

namespace Game1.Godot;

/// <summary>
/// The weapon integration's half of CombatWorld (weapon integration spec, docs/WEAPON_INTEGRATION_SPEC.md).
/// Wave 0 put the debug loadout here (spec 4.7 items 1-2); W2a-i adds the click's last step and the input
/// buffer (4.5 item 7); the swing swap and the weapon self-test join it in later waves, so CombatWorld.cs is
/// edited only at the anchors the spec names.
///
/// WHY A DEBUG LOADOUT EXISTS AT ALL. Two facts make the weapon work unverifiable through play: most shipped
/// weapons need levels 8-20 and stats a fresh character lacks (EquipmentItem.CanEquip, spec fact 32), and
/// no enchantment can reach a weapon in normal play, because enchanting is not ported yet (fact 22). Without
/// a path that puts a named item, with named enchantments, in a named hand, every weapon arm of the parity
/// trace and every effect check would ship unexercised. WEAPON_LOADOUT (a play session) and
/// COMBAT_TRACE_WEAPON (a trace arm, CombatWorld.Trace.cs) share the one grammar and the one function below.
///
/// WHY IT REFUSES WHAT IT REFUSES (D9, D23). This is the only production caller of ApplyEnchantment, and
/// ApplyEnchantment checks nothing about the item (fact 10). Left unguarded, a debug spec could build a
/// state play can never produce - a burning shield in the offhand, a protection enchantment on a sword - and
/// the effects would then be "verified" against a world no player can reach. So an enchantment on an off:
/// entry is refused (only a shield fits offHand, and the look reads mainHand only), and so is any
/// enchantment whose recipe's applicableTo excludes the item. Each refusal names the entry it came from.
/// </summary>
public partial class CombatWorld
{
    /// <summary>The two hands a loadout owns. Every other slot (the gathering axe and pickaxe that Build
    /// equips, armour) is left exactly as it was: a loadout describes what is swung, nothing else.</summary>
    private const string LoadoutMainSlot = "mainHand";
    private const string LoadoutOffSlot = "offHand";

    /// <summary>
    /// Apply a loadout spec (spec 4.7 item 1): <c>&lt;entry&gt;[;&lt;entry&gt;]</c>, where each entry is
    /// <c>[main:|off:]&lt;itemId&gt;[+&lt;enchantmentId&gt;...]</c> and the slot defaults to main. The empty
    /// spec, and its alias <c>none</c>, mean bare hands.
    ///
    /// Both hands are cleared FIRST, whatever happens next. WHY: a loadout is a whole statement of what is
    /// held, not a delta. The weapon self-test's bare arm relies on that (COMBAT_SELFTEST leaves
    /// iron_shortsword in mainHand, and a bare arm that kept it would measure a sword against bare-hand
    /// expectations), and a refused spec must leave nothing half-applied, so the hands stay empty on failure.
    ///
    /// Every entry is built and checked before any hand is assigned, for the same reason: a spec whose
    /// second entry is refused must not leave its first entry equipped.
    ///
    /// The slots are written directly, never through EquipmentManager.Equip, because Equip enforces the
    /// level and stat requirements a fresh character fails (fact 32). EquipmentManager.Changed has no
    /// subscriber, so the direct write skips nothing.
    /// </summary>
    /// <returns>True when the loadout is in place; false with <paramref name="error"/> naming the entry.</returns>
    private bool ApplyLoadout(string spec, out string error)
    {
        error = "";
        if (_pc is null || EquipDb is null || _recipeDb is null)
        {
            error = "the combat world is not built yet (no character, equipment or recipe database)";
            return false;
        }

        var slots = _pc.Equipment.Slots;
        slots[LoadoutMainSlot] = null;
        slots[LoadoutOffSlot] = null;

        var text = (spec ?? "").Trim();
        if (text.Length == 0 || text == "none") return true;

        // Built in full before anything is assigned (see the summary). Keyed by slot so a hand named twice
        // is caught: the second entry would otherwise silently replace the first, and the printed loadout
        // would not be the one the caller wrote.
        var built = new Dictionary<string, EquipmentItem>();
        var enchantments = 0;
        foreach (var raw in text.Split(';'))
        {
            var entry = raw.Trim();
            if (!BuildLoadoutEntry(entry, out var slot, out var item, out var applied, out error)) return false;
            if (built.ContainsKey(slot))
            {
                error = $"entry '{entry}': the {(slot == LoadoutOffSlot ? "off" : "main")} hand is already named by an earlier entry";
                return false;
            }
            built[slot] = item;
            enchantments += applied;
        }

        foreach (var (slot, item) in built) slots[slot] = item;
        GD.Print($"[weapon] loadout {text} -> main={HeldId(LoadoutMainSlot)} off={HeldId(LoadoutOffSlot)} " +
                 $"enchantments={enchantments}");
        return true;

        string HeldId(string slot) => slots.TryGetValue(slot, out var held) && held is not null ? held.ItemId : "empty";
    }

    /// <summary>
    /// One entry: its hand, the created item and the enchantments applied to it, in the order written.
    /// The checks run in the spec's order (4.7 item 1): the item must exist; an off: entry may carry no
    /// enchantment; each enchantment must be a loaded enchantment recipe, applicable to this item by its
    /// recipe's applicableTo, and accepted by ApplyEnchantment itself (which refuses a duplicate or a lower
    /// tier of one already applied).
    ///
    /// The recipe lookup goes through RecipeDatabase.Recipes, which holds the base adornment recipes AND every
    /// installed update's (UpdateLoader.LoadAll, fact 44), so an update's enchantment is equippable by the same
    /// spec with no change here. An enchanting recipe's OutputId is its enchantmentId (RecipeDatabase.LoadFile).
    /// </summary>
    private bool BuildLoadoutEntry(string entry, out string slot, out EquipmentItem item, out int applied,
                                   out string error)
    {
        slot = LoadoutMainSlot;
        item = null!;
        applied = 0;
        error = "";

        var body = entry;
        if (body.StartsWith("main:", StringComparison.Ordinal)) body = body["main:".Length..];
        else if (body.StartsWith("off:", StringComparison.Ordinal))
        {
            slot = LoadoutOffSlot;
            body = body["off:".Length..];
        }

        var parts = body.Split('+');
        var itemId = parts[0].Trim();
        if (itemId.Length == 0)
        {
            error = $"entry '{entry}': no item id";
            return false;
        }
        var created = EquipDb!.CreateEquipmentFromId(itemId);
        if (created is null)
        {
            error = $"entry '{entry}': no equipment item '{itemId}' is loaded";
            return false;
        }

        if (slot == LoadoutOffSlot && parts.Length > 1)
        {
            error = $"entry '{entry}': enchantments on the offhand are not drawn by the look and cannot happen in play";
            return false;
        }

        for (var i = 1; i < parts.Length; i++)
        {
            var enchId = parts[i].Trim();
            if (enchId.Length == 0)
            {
                error = $"entry '{entry}': an empty enchantment id after '+'";
                return false;
            }
            Recipe? recipe = null;
            foreach (var r in _recipeDb!.Recipes.Values)
                if (r.IsEnchantment && r.OutputId == enchId) { recipe = r; break; }
            if (recipe is null)
            {
                error = $"entry '{entry}': no enchantment recipe '{enchId}' is loaded";
                return false;
            }

            var (applicable, why) = created.CanApplyEnchantment(null, recipe.ApplicableTo as JsonArray);
            if (!applicable)
            {
                error = $"entry '{entry}': enchantment '{enchId}' does not apply to {itemId}: {why}";
                return false;
            }

            // A clone, so the recipe database's own effect object is never shared with an item (the item
            // clones it again inside ApplyEnchantment; cloning here keeps this call honest on its own).
            var (ok, reason) = created.ApplyEnchantment(enchId, recipe.EnchantmentName,
                                                        (JsonObject)recipe.Effect.DeepClone());
            if (!ok)
            {
                error = $"entry '{entry}': enchantment '{enchId}' was refused: {reason}";
                return false;
            }
            applied++;
        }

        item = created;
        return true;
    }

    /// <summary>
    /// WEAPON_LOADOUT=&lt;spec&gt; (spec 4.7 item 2), applied once, at the end of Build. Unset or blank (after
    /// Trim) is unset: nothing is applied and no slot is touched, so a normal session starts with the hands
    /// Build gave it. A refused spec pushes exactly one error, naming the entry, and leaves both hands empty.
    /// </summary>
    private void ApplyLoadoutFromEnv()
    {
        var spec = (global::System.Environment.GetEnvironmentVariable("WEAPON_LOADOUT") ?? "").Trim();
        if (spec.Length == 0) return;
        if (!ApplyLoadout(spec, out var error))
            GD.PushError($"[weapon] WEAPON_LOADOUT refused: {error}");
    }

    // ------------------------------------------------------------------------------------------------
    // The click's last step and the input buffer (weapon spec 4.5 item 7, D10).
    //
    // WHY A BUFFER. AttackStateMachine.StartAttack accepts only from Idle (weapon attacks have no combo
    // window), so before this every click made during a swing was silently dropped. With bare hands' ~660 ms
    // cycle that went unnoticed; the per-class timings W2a-ii brings stretch a cycle up to 1,560 ms (hammer),
    // and a game that eats clicks for a second and a half reads as unresponsive. Python remembered a refused
    // attack click for 200 ms (Combat/player_actions.py:57, fact 13); this keeps its window.
    //
    // WHERE IT DIFFERS FROM PYTHON (stated, spec 11 item 12). Python's per-hand cooldown floor dropped most
    // clicks before they could be buffered, and it consumed the buffer at the cooldown phase too, so in
    // practice only a click in the last ~100 ms fired. Godot has no floor (O16), so here any click within
    // 200 ms of the machine going Idle fires, on that first Idle tick.
    //
    // WHY IT CANNOT MOVE THE PARITY TRACE. It lives on the click path only: TryClickAction and the weapon
    // self-test reach it through ClickAt/QueueOrSwing, while the trace scripts StartMeleeSwing directly and
    // ignores input, and TraceReset clears the field anyway (CombatWorld.Trace.cs).
    // ------------------------------------------------------------------------------------------------

    /// Python's InputBuffer.BUFFER_WINDOW_MS (Combat/player_actions.py:57). 0 disables the buffer (O6).
    private const double BufferWindowMs = 200.0;

    /// The one remembered click: its target (null = air), the facing the click wrote, and the _now (seconds)
    /// after which it is stale. A newer refused click replaces it - the latest intent wins, as in Python.
    private (LiveEnemy? Target, double FacingDeg, double ExpiresAt)? _bufferedClick;

    /// Remember a click the state machine refused. The facing is captured now because an air click has no
    /// target to re-aim at later; a targeted click re-aims at its target's position when it fires instead.
    private void BufferClick(LiveEnemy? target)
    {
        // The guard is the documented off switch (O6: set BufferWindowMs to 0). With the shipped 200 the
        // compiler folds the constant and calls the return unreachable (CS0162); the warning is silenced
        // here only, so the build stays at its one pre-existing warning and the switch keeps working.
#pragma warning disable CS0162
        if (BufferWindowMs <= 0) return;
#pragma warning restore CS0162
        _bufferedClick = (target, _playerFacingDeg, _now + BufferWindowMs / 1000.0);
    }

    /// Called once per physics tick, right after the player attack-phase loop. Fires the remembered click
    /// on the first tick the machine is Idle, while it is fresh. A targeted click re-checks its target at
    /// that moment, behind the same reach guard a fresh click would face: a target that died or walked out
    /// of reach in the meantime fires NOTHING - swinging at the spot where it stood would spend a full cycle
    /// on empty air the player never aimed at.
    private void PumpBufferedClick((double X, double Y) playerSim)
    {
        if (_bufferedClick is not { } b) return;
        if (_now > b.ExpiresAt) { _bufferedClick = null; return; }
        if (_playerAttack.Phase != AttackPhase.Idle) return;
        _bufferedClick = null;
        if (b.Target is { } t)
        {
            if (!t.Runtime.IsAlive || OutOfSwingReach(t, playerSim)) return;   // gone or out of reach: no swing at where it stood
            _playerFacingDeg = PyMath.Degrees(Math.Atan2(t.Runtime.Position[1] - playerSim.Y,
                                                         t.Runtime.Position[0] - playerSim.X));
        }
        else _playerFacingDeg = b.FacingDeg;
        StartMeleeSwing(b.Target, playerSim);
    }

    /// The click's last step: swing now, or remember the click for BufferWindowMs. True when a swing started now.
    private bool QueueOrSwing(LiveEnemy? hitEnemy, (double X, double Y) playerSim)
    {
        if (StartMeleeSwing(hitEnemy, playerSim)) return true;
        BufferClick(hitEnemy);
        return false;
    }

    /// Everything a click does after the pick: face the target (or the air aim), refuse out-of-reach
    /// targets, then swing or buffer. TryClickAction calls it, and so does WEAPON_SELFTEST, so the self-test
    /// exercises exactly what a click does (the gate included). True when a swing started now.
    ///
    /// The facing is written BEFORE the reach refusal, as it always was: a refused click still turns the
    /// player toward what was clicked. A refused out-of-reach click is not buffered - it was never a swing
    /// the machine turned down, it was a swing the gate turned down, and it would be turned down again.
    private bool ClickAt(LiveEnemy? hitEnemy, Vector3 airAim, (double X, double Y) playerSim)
    {
        var aim = hitEnemy is not null ? hitEnemy.Node.GlobalPosition - _player!.GlobalPosition : airAim;
        _playerFacingDeg = PyMath.Degrees(Math.Atan2(aim.Z, aim.X));
        if (hitEnemy is not null && OutOfSwingReach(hitEnemy, playerSim))
        {
            _lastEvent = $"{hitEnemy.Runtime.Definition.Name}: out of reach";
            return false;
        }
        return QueueOrSwing(hitEnemy, playerSim);
    }
}
