using System.Text.Json.Nodes;
using Game1.Core;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Vfx;
using Godot;

namespace Game1.Godot;

/// <summary>
/// The weapon integration's half of CombatWorld (weapon integration spec, docs/WEAPON_INTEGRATION_SPEC.md).
/// Wave 0 put the debug loadout here (spec 4.7 items 1-2); W2a-i added the click's last step and the input
/// buffer (4.5 item 7); W2a-ii adds the swap's switch and the strike play swings (4.5 item 9), the bow's
/// air-click aim (item 13) and WEAPON_SELFTEST (4.7 item 4); W3a adds the effects layer's switch, config,
/// anchors and proc tally (4.6) and the self-test's proc probe, so CombatWorld.cs is edited only at the
/// anchors the spec names.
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

    // ------------------------------------------------------------------------------------------------
    // The swap's switch and the strike play swings (weapon spec 4.5 item 9, D31).
    // ------------------------------------------------------------------------------------------------

    /// <summary>Every text WarnOnce has already pushed this session.</summary>
    private static readonly HashSet<string> WarnedOnce = new(StringComparer.Ordinal);

    /// <summary>
    /// Push <paramref name="text"/> as a warning the first time it is seen, and never again (the
    /// SweptAttack.SayOnce posture). A strike's notice is computed on every click and every trace swing;
    /// a warning that repeated at that rate would bury itself, and a channel that floods teaches everyone
    /// to stop reading it.
    /// </summary>
    private static void WarnOnce(string text)
    {
        if (WarnedOnce.Add(text)) GD.PushWarning(text);
    }

    /// <summary>
    /// The ONE place the WEAPON_PROFILES flag is read on the play path (D31): on, the item's own class
    /// strike; off, PlayerStrikes.Unswapped - the whole unarmed row (its cached attack, reach 1.8, its gate,
    /// no projectile) carrying the resolved strike's Claimed and Resolved. Every play consumer (the swing,
    /// the gate, the bow's air aim) goes through here, so the flag cannot revert one of them and miss another.
    /// The rig key is never taken from this (see StartMeleeSwing): the flag reverts the sim, not the look.
    /// </summary>
    private PlayerStrike PlayStrike(PlayerStrike resolved)
        => WeaponProfilesEnabled ? resolved : PlayerStrikes.Unswapped(resolved, _combatData);

    /// <summary>
    /// The strike the held item swings right now, as play swings it (PlayStrike). Resolved per call
    /// rather than cached: a loadout, a trace arm or a future equip screen can change the hand between
    /// any two clicks, and a cached strike is how a gate ends up measuring the previous weapon. It costs
    /// a WeaponClass lookup and a loader cache hit (spec 8). A notice (a bow's homing or gravity that the
    /// arrow does not compile) is warned once.
    /// </summary>
    private PlayerStrike CurrentStrike()
    {
        var s = PlayStrike(PlayerStrikes.Resolve(MainHandWeapon(), _combatData));
        if (s.Notice is { } n) WarnOnce("[weapon] " + n);
        return s;
    }

    /// <summary>
    /// D27: with a bow, an air click aims at the ground point under the cursor (the ray meets the
    /// horizontal plane at the player's feet), not along the camera's heading. Arc classes, and any ray
    /// that cannot meet that plane ahead of the camera, keep the ray's own heading.
    ///
    /// WHY ONLY THE BOW. From a third-person camera six tiles back, a point eight tiles ahead and three to
    /// the side is mis-aimed by about 8.6 degrees along the camera's heading (fact 37): harmless for a
    /// 2.6-tile swing, decisive for a 10-tile arrow whose lateral tolerance at 8 tiles is about 5 degrees.
    /// The plane at the archer's feet is the arrow's own flight plane (it flies level from the release
    /// point, D6), so it needs no terrain march. Within 0.5 tiles of the player the intersection is too
    /// close to give a stable heading, so the ray's own heading stands. Input mapping only: the trace
    /// scripts StartMeleeSwing and ignores input, so no FINAL can see this.
    /// </summary>
    private Vector3 AirAim(Vector3 rayOrigin, Vector3 rayDir)
    {
        if (CurrentStrike().Projectile is null || rayDir.Y > -1e-3f) return rayDir;
        var t = (_player!.GlobalPosition.Y - rayOrigin.Y) / rayDir.Y;
        if (t <= 0f) return rayDir;
        var flat = rayOrigin + rayDir * t - _player.GlobalPosition;
        flat.Y = 0f;
        return flat.Length() < 0.5f ? rayDir : flat;
    }

    // ------------------------------------------------------------------------------------------------
    // The weapon effects layer (weapon spec 4.6, D15-D18, D22, D28): the look a weapon lends its swing,
    // its grade as amplitude, and the on-hit procs drawn from what a hit was OBSERVED to do.
    //
    // WHY IT IS ALL PRESENTATION. Every value below is read by a renderer and by nothing the sim reads:
    // the look goes only to SweepSpec.VisualTags, the spawn's tags and the F10 wedge's colour (damage and
    // the ease keep MeleeTags(), D15); the grade scales a burst and adds ornament instances the rig's
    // structure key excludes (D18); the procs are bursts placed from reads taken around the certified call,
    // never a second copy of its rules (D17). So no FINAL can move, which the trace proves per arm, and
    // WEAPON_FX=0 switching it off leaves A11 - the enchanted arm - bit-identical (spec 5.2, wave 3).
    // ------------------------------------------------------------------------------------------------

    /// <summary>
    /// D22: WEAPON_FX=0 switches off the whole presentation layer - look lending, procs and grade - while
    /// the gameplay swap keeps its own, separate switch (WEAPON_PROFILES, D31). Two switches, so a
    /// playtester can compare the old and new swings with or without the effects, and so the wave-3 trace
    /// pair can prove the layer is presentation only. Read once: the hit path reads it on every contact.
    /// </summary>
    private static readonly bool WeaponFxOn =
        global::System.Environment.GetEnvironmentVariable("WEAPON_FX") != "0";

    /// <summary>
    /// Spec 4.6 item 2, called once from Build after UpdateLoader.LoadAll: settle weapon-fx.json for the
    /// session and say what went wrong with it ONCE - the load warning when the file was missing or
    /// unreadable (the built-in defaults, which equal the shipped file, then draw everything), and each
    /// notice (an unknown key, a clamped value). Prose keys ("metadata", "why") never produce a notice
    /// (D26), so a clean boot says nothing. Read whatever WEAPON_FX says: the arrow's trail and draw
    /// height come from the same config and are not part of the switchable layer.
    /// </summary>
    private static void InitWeaponFx()
    {
        var cfg = WeaponFxConfig.Current;
        if (WeaponFxConfig.LoadWarning is { } warning) WarnOnce(warning);
        foreach (var n in cfg.Notices) WarnOnce(n);
    }

    /// The equipped weapon's impact scale for THIS hit (spec D18; read at hit time, spec 11 item 9). 1.0 with
    /// nothing in hand or with WEAPON_FX=0.
    private double GradeScaleNow()
    {
        var w = MainHandWeapon();
        if (!WeaponFxOn || w is null) return 1.0;
        return WeaponGrade.For(w.Tier, w.Rarity, ItemTooltip.Quality(w), WeaponFxConfig.Current).ImpactScale;
    }

    /// Where target-anchored procs stack from (D17): the drawn top - a body's apex, else the sprite top
    /// FloatText already lifts its number to. One rule with the damage number's.
    private static Vector3 DrawnTop(LiveEnemy target) => target.Node.GlobalPosition + Vector3.Up *
        (target.BodyActive ? target.Body!.Apex : FxManager.SpriteTopLift);

    /// Where attacker-anchored procs play (D17): at the player's hands, 0.6 tiles along the facing, so a
    /// heal is in view in first person and at the chest in third person.
    private Vector3 HandsAnchor()
    {
        var r = Mathf.DegToRad((float)_playerFacingDeg);
        var fwd = new Vector3(Mathf.Cos(r), 0f, Mathf.Sin(r)) * 0.6f;
        return (_hands?.PivotWorld ?? _player!.GlobalPosition + Vector3.Up * 0.85f) + fwd;
    }

    // ---- the proc tally (acceptance J, spec 4.6 item 7) --------------------------------------------

    /// <summary>VFX_VERBOSE, read once, by the arbiter's own rule (set and not "0"): the tally rides the
    /// same switch as the [vfx] line it is read beside.</summary>
    private static readonly bool WeaponFxTallyOn =
        !string.IsNullOrEmpty(global::System.Environment.GetEnvironmentVariable("VFX_VERBOSE"))
        && global::System.Environment.GetEnvironmentVariable("VFX_VERBOSE") != "0";

    /// <summary>
    /// The tally's cadence: vfx-limits.json diagnostics.windowSeconds, the window the arbiter prints its
    /// [vfx] line on, so the two lines arrive in step and a reader compares one window's procs with that
    /// window's budget. VfxBudget keeps its copy private, so it is read here from the same key of the same
    /// file, with the arbiter's own fallback (2.0) for a missing file, key or a non-positive value.
    /// Read once, and only when the tally is on.
    /// </summary>
    private static double WeaponFxTallyWindow()
    {
        const double fallback = 2.0;
        try
        {
            var path = ContentPaths.TryGetResource("Definitions.JSON/vfx-limits.json");
            if (path is null) return fallback;
            var root = JsonNode.Parse(global::System.IO.File.ReadAllText(path)) as JsonObject;
            if (root?["diagnostics"] is JsonObject diag && diag["windowSeconds"] is JsonValue v
                && v.TryGetValue<double>(out var seconds) && seconds > 0)
                return seconds;
        }
        catch (Exception)
        {
            // The arbiter already warns once about an unreadable vfx-limits.json; a second warning for
            // the same file would be noise, and the cadence of a diagnostic line is not worth failing over.
        }
        return fallback;
    }

    private double _weaponFxTallyWindow = -1.0;   // seconds; resolved on the first tick the tally runs
    private double _weaponFxTallyTimer;

    /// <summary>
    /// Acceptance J's readout: with VFX_VERBOSE=1, print the running proc totals once per diagnostic
    /// window - bursts that were actually granted and drew, and bursts declined for headroom or refused
    /// by the arbiter. Totals since boot rather than per window, so the LAST line of a fight is its whole
    /// count. Reads WeaponProcFx's counters only; nothing in the sim reads them.
    /// </summary>
    private void StepWeaponFxTally(double delta)
    {
        if (!WeaponFxTallyOn) return;
        if (_weaponFxTallyWindow <= 0) _weaponFxTallyWindow = WeaponFxTallyWindow();
        _weaponFxTallyTimer += delta;
        if (_weaponFxTallyTimer < _weaponFxTallyWindow) return;
        _weaponFxTallyTimer = 0;
        GD.Print($"[weaponfx] procs drawn={WeaponProcFx.DrawnTotal} refused={WeaponProcFx.RefusedTotal}");
    }

    // ------------------------------------------------------------------------------------------------
    // WEAPON_SELFTEST=1 (weapon spec 4.7 item 4, D29): the swap, proven in the running game.
    //
    // WHAT IT PROVES THAT THE CORE TESTS CANNOT. PlayerStrikeTests and the sweep tests prove the numbers
    // and the kernel; nothing there runs the glue - ClickAt's gate, StartMeleeSwing's branch, the release
    // re-seat, the hold, the arrow's spawn and flight, the buffer pump - against a live hurtbox on a real
    // tick. This drives exactly what a click drives (ClickAt, QueueOrSwing), so a wrong GateReach, a lost
    // hold, an arrow cut short or a buffer that never fires each turns an arm red. The proc probe (W3a)
    // runs the real hit path with an enchanted sword and checks what the hit was OBSERVED to do - exactly
    // [status:burn, heal, knockback] with the effects layer on, and no observation at all with WEAPON_FX=0.
    //
    // WHY AN ISOLATED ARENA (D29, fact 42). The live sandbox restocks, roams and pins health, so a roaming
    // enemy could intercept an arrow, and a health read after the pin could never see a blow. So, once:
    // every carrier, static hitbox and streamed enemy is dropped, the restock is held for the rest of the
    // run, a heading flat to +-0.25 tiles out to 12 tiles is chosen, and only this test's own targets
    // (wolf_elder, hurtbox 0.8) are spawned, pinned on that heading every tick. Every target stands more
    // than 1.5 tiles out, beyond every enemy's hard-coded attack range (fact 36), so none can swing back;
    // "damaged" is the health delta recorded inside ApplyPlayerHit per target id, never health read after
    // the pin. A target that dies or arms an attack makes its probe INVALID, which fails the arm.
    //
    // DETERMINISTIC. Every step is counted in physics ticks from the hook; no clock beyond the sim's own
    // _now, no RNG of its own. The arena heading depends only on the terrain where the sandbox put the
    // player.
    // ------------------------------------------------------------------------------------------------

    /// <summary>WEAPON_SELFTEST=1, read once (the hook runs every tick).</summary>
    private static readonly bool AskedWeaponSelfTest =
        global::System.Environment.GetEnvironmentVariable("WEAPON_SELFTEST") == "1";

    /// <summary>Set once the test has printed its RESULT line (or refused); QuitWhenDiagnosticsSettle waits for it.</summary>
    private bool _weaponSelfTestDone;

    /// <summary>The verdict the exit code carries: true only for RESULT PASS. A refusal is a FAIL.</summary>
    private bool _weaponSelfTestPassed;

    /// <summary>Damage dealt to each probe target by the player, recorded inside ApplyPlayerHit (4.5 item
    /// 15) and cleared before each probe. The ONLY measure of "damaged" the test uses (D29).</summary>
    private readonly Dictionary<string, double> _weaponProbeDealt = new(StringComparer.Ordinal);

    /// <summary>What each probe target's last weapon hit was observed to do (HitOutcome.Between, spec 4.6
    /// item 5), recorded inside ApplyPlayerHit and cleared before each probe. Keyed by target id, so no
    /// other hit - another target's, an enemy's - can overwrite the proc probe's (the old static "last
    /// outcomes" could). No entry at all means nothing was observed: that is what WEAPON_FX=0 must give.</summary>
    private readonly Dictionary<string, List<ProcOutcome>> _weaponProbeOutcomes = new(StringComparer.Ordinal);

    /// <summary>
    /// The proc probe's loadout and its exact expected observation (spec 4.7 item 4, W3a): fire_aspect
    /// burns a survivor, lifesteal heals a wounded attacker, knockback starts a shove, in HitOutcome's
    /// fixed order (statuses, then heal, then knockback). Typed from the spec, not derived from the
    /// orchestrator, so a future orchestrator rule the observation misses turns this red instead of
    /// moving the expectation with it (WeaponFxTests.OutcomesMatchTheOrchestrator is its Core twin).
    /// </summary>
    private const string ProcProbeLoadout = "iron_shortsword+fire_aspect+knockback+lifesteal";
    private static readonly string[] ProcProbeExpected = { "status:burn", "heal", "knockback" };

    /// <summary>The proc probe stands its target 2.0 tiles dead ahead: inside sword_1h's 2.80 + 0.8 contact
    /// limit and its 3.3-tile gate at hurtbox 0.8, and outside every enemy's hard-coded 1.5 attack range.</summary>
    private const double ProcProbeDistance = 2.0;

    /// <summary>
    /// While set, the hook holds the player at half health (fact 26): the sandbox pins the player's health
    /// to full every tick, and a full-health attacker has nothing for lifesteal to restore, so the heal
    /// outcome could never be observed. Set for the proc probe only; every other probe leaves it full.
    /// </summary>
    private bool _wtHalfHealth;

    /// <summary>The probe target every arm swings at: 600 HP, hurtbox 0.8 (spec 4.7 item 4).</summary>
    private const string ProbeEnemyId = "wolf_elder";

    /// <summary>
    /// The probe target's health pool, raised from wolf_elder's own 600. WHY: the spec chose wolf_elder
    /// because "every arm's largest hit, inferno_blade 155 x 2 on a crit before STR and titles, is under
    /// its health" - but the test enters the sandbox the way the trace does, and the sandbox grants STR and
    /// INT 30, so inferno_blade's fire swing lands 155 x 2.5 (STR) x 2.5 (INT elemental) before defence and
    /// a crit, and killed the target on the first measured run, which D29 counts as an invalid probe. A dead
    /// target is never what this test measures (it measures WHETHER and WHEN a blow lands, recorded as the
    /// health delta inside ApplyPlayerHit), so the pool is made large enough that no blow can empty it,
    /// rather than reaching into the player's sandbox stats. Reach, timing and the hurtbox (0.8) are the
    /// definition's own; only the pool changes, and only on this test's own targets.
    /// </summary>
    private const double ProbeTargetHealth = 1_000_000.0;

    /// <summary>The arena's flatness rule (D29): +-0.25 tiles of the player's ground height at every
    /// 0.25-tile sample out to 12 tiles, which covers the bow's farthest probe (11.15 tiles).</summary>
    private const double ProbeFlatTolerance = 0.25, ProbeFlatStep = 0.25, ProbeFlatReach = 12.0;

    /// <summary>Distances the probes stand at either side of a limit: 0.05 inside and outside (spec 4.7).</summary>
    private const double ProbeEdge = 0.05;

    /// <summary>
    /// The bow's contact prediction, typed from the spec (2.1 and 4.7 item 4), NOT read from the strike:
    /// a prediction derived from the strike's own numbers would move with a wrong speed, windup or travel
    /// and could never catch one. predicted = windup + 1000 x (d - radius - h) / speed.
    /// </summary>
    private const double SpecBowWindupMs = 600.0, SpecArrowRadius = 0.3, SpecArrowSpeed = 12.0;

    /// <summary>Two ticks at 60 Hz: the release tick's quantisation and the kernel stepping the arrow on
    /// its spawn tick each move contact by up to one (spec 4.7 item 4, Appendix D G2).</summary>
    private const double BowContactToleranceMs = 33.4;

    /// <summary>The arms, in the spec's order; "" is bare hands (it clears both hands, R2-C5).</summary>
    private static readonly string[] WeaponTestArms =
    {
        "", "iron_shortsword", "inferno_blade", "copper_dagger", "steel_battleaxe", "iron_warhammer",
        "copper_spear", "fire_crystal_staff", "pine_shortbow", "steel_sickle",
    };

    /// <summary>The test, as one iterator advanced once per physics tick by the hook: every yield is one
    /// tick, so the whole sequence is a straight-line script rather than a hand-kept state machine.</summary>
    private IEnumerator<int>? _weaponTest;

    /// <summary>This tick's player sim position, handed in by the hook for the iterator to read.</summary>
    private (double X, double Y) _wtPlayerSim;

    /// <summary>This tick's length in ms, exactly as _PhysicsProcess hands it to the attack machine
    /// (delta * 1000), so the buffer probe's tick arithmetic is the machine's own, bit for bit.</summary>
    private double _wtDtMs;

    /// <summary>The probe targets currently standing, with the sim point each is pinned to.</summary>
    private readonly List<(LiveEnemy Enemy, double X, double Y)> _wtTargets = new();

    /// <summary>Why the current probe became invalid (a target died or armed an attack), or null.</summary>
    private string? _wtInvalid;

    /// <summary>The probe heading in degrees (sim frame, as _playerFacingDeg), chosen once.</summary>
    private double _wtHeading;

    /// <summary>
    /// The per-tick hook (called right after SandboxUpkeep, before the pose pass). In order: judge the
    /// standing targets (a dead or armed target invalidates the probe), pin them, advance the script one
    /// tick, then pin again so a target the script spawned this tick is pinned before the pose pass.
    /// </summary>
    private void WeaponSelfTestHook(double delta, (double X, double Y) playerSim)
    {
        if (_weaponSelfTestDone) return;
        _wtPlayerSim = playerSim;
        _wtDtMs = delta * 1000.0;
        JudgeProbeTargets();
        PinProbeTargets();
        _weaponTest ??= WeaponSelfTestScript();
        if (!_weaponTest.MoveNext()) _weaponTest = null;
        PinProbeTargets();
    }

    /// <summary>
    /// A probe target that died, or that armed an attack - an attack phase other than idle, a pending
    /// enemy sweep, or a live carrier it owns - makes the probe invalid (D29). The AI state is not part of
    /// the rule: a hit legitimately sets Chase (aggroOnDamage), and distance plus the held cooldown are
    /// what keep the target from swinging.
    /// </summary>
    private void JudgeProbeTargets()
    {
        foreach (var (e, _, _) in _wtTargets)
        {
            string? why = null;
            if (!e.Runtime.IsAlive) why = $"{e.EntityId} died";
            else if (e.Runtime.AttackPhase != "idle") why = $"{e.EntityId} is in attack phase {e.Runtime.AttackPhase}";
            else if (e.PendingSweep is not null) why = $"{e.EntityId} has a pending sweep";
            else
                foreach (var inst in _sweeps.Active)
                    if (inst.Spec.OwnerId == e.EntityId) { why = $"{e.EntityId} owns a live carrier"; break; }
            if (why is not null && _wtInvalid is null) _wtInvalid = why;
        }
    }

    /// <summary>
    /// Hold every probe target where the probe put it: its sim position, full health, AI Idle and an
    /// attack cooldown no fight outlasts (so CanAttack is false whatever the state). The node is moved too,
    /// because ClickAt aims a targeted click at the node; the enemy loop rewrites the node from the sim
    /// position anyway, so this only removes the AI's sub-tick drift from the aim. During the proc probe
    /// the player is held at half health, after SandboxUpkeep's full-health pin (see _wtHalfHealth).
    /// </summary>
    private void PinProbeTargets()
    {
        if (_wtHalfHealth && _pc is not null) _pc.Health = _pc.MaxHealthValue * 0.5;
        foreach (var (e, x, y) in _wtTargets)
        {
            if (!e.Runtime.IsAlive) continue;
            e.Runtime.Position[0] = x;
            e.Runtime.Position[1] = y;
            e.Runtime.CurrentHealth = e.Runtime.MaxHealth;
            e.Runtime.State = AiState.Idle;
            e.Runtime.AttackCooldown = 3600.0;
            var p = e.Node.Position;
            e.Node.Position = new Vector3((float)x, p.Y, (float)y);
        }
    }

    /// <summary>Print the RESULT and settle the verdict the exit code carries.</summary>
    private void FinishWeaponSelfTest(bool passed, string result)
    {
        GD.Print("[weapontest] RESULT " + result);
        _weaponSelfTestPassed = passed;
        _weaponSelfTestDone = true;
    }

    /// <summary>The whole test, one physics tick per yield.</summary>
    private IEnumerator<int> WeaponSelfTestScript()
    {
        // Refusals first (D29): the trace owns the player's hands and input for its whole run, and with
        // WEAPON_PROFILES=0 every expectation below (the class rows) is the wrong one.
        if (TraceRequested)
        {
            GD.PushError("[weapontest] WEAPON_SELFTEST refuses to run with COMBAT_TRACE=1: both drive the player's swing");
            FinishWeaponSelfTest(false, "FAIL trace-conflict");
            yield break;
        }
        if (!WeaponProfilesEnabled)
        {
            GD.PushError("[weapontest] WEAPON_SELFTEST refuses to run with WEAPON_PROFILES=0: its expectations are the class rows");
            FinishWeaponSelfTest(false, "FAIL profiles-off");
            yield break;
        }

        // COMBAT_SELFTEST first, when both are asked: it fights in the open world and leaves
        // iron_shortsword in mainHand, which every arm below replaces through ApplyLoadout.
        while ((AskedCombatSelfTest && !_selfTestDone) || _now < TraceSandboxAtSeconds) yield return 0;

        // Enter the sandbox the way the trace does, and wait for the same still world: the player on the
        // floor for TraceSettleTicks and streaming idle.
        if (!_sandbox) ToggleCombatSandbox();
        var floorRun = 0;
        while (true)
        {
            if (!_sandbox)
            {
                FinishWeaponSelfTest(false, "FAIL no-sandbox");
                yield break;
            }
            floorRun = _player is not null && _player.IsOnFloor() ? floorRun + 1 : 0;
            if (floorRun >= TraceSettleTicks && TraceStreamingIdle() && _playerAttack.Phase == AttackPhase.Idle) break;
            yield return 0;
        }

        // The arena, once (D29).
        ClearSweeps();
        _hitboxes.Clear();
        ClearStreamedEnemies();
        _wtTargets.Clear();
        _sandboxRestockIn = double.PositiveInfinity;   // SandboxUpkeep returns while it is positive
        _bufferedClick = null;
        SweptAttacksEnabled = true;                    // the swept path is what is under test
        _player!.Velocity = Vector3.Zero;

        var origin = _wtPlayerSim;
        var groundH = TerrainHeightField.H(origin.X, origin.Y);
        double? heading = null;
        for (var k = 0; k < 8 && heading is null; k++)
        {
            var deg = 45.0 * k;
            var rad = PyMath.Radians(deg);
            var flat = true;
            for (var i = 1; flat && i * ProbeFlatStep <= ProbeFlatReach + 1e-9; i++)
            {
                var s = i * ProbeFlatStep;
                var h = TerrainHeightField.H(origin.X + Math.Cos(rad) * s, origin.Y + Math.Sin(rad) * s);
                flat = Math.Abs(h - groundH) <= ProbeFlatTolerance;
            }
            if (flat) heading = deg;
        }
        if (heading is null)
        {
            GD.PushError("[weapontest] no heading is flat to +-0.25 tiles out to 12 tiles from the arena centre");
            FinishWeaponSelfTest(false, "FAIL no-flat-heading");
            yield break;
        }
        _wtHeading = heading.Value;
        if (_enemyDb is null || !_enemyDb.Enemies.TryGetValue(ProbeEnemyId, out var probeDef))
        {
            GD.PushError($"[weapontest] the probe enemy '{ProbeEnemyId}' is not loaded");
            FinishWeaponSelfTest(false, "FAIL no-probe-enemy");
            yield break;
        }
        GD.Print($"[weapontest] arena at ({origin.X:0.00}, {origin.Y:0.00}) ground {groundH:0.00}, " +
                 $"heading {_wtHeading:0} deg, probe target {ProbeEnemyId}");

        var failures = new List<string>();
        var checks = 0;
        foreach (var arm in WeaponTestArms)
        {
            var armName = arm.Length == 0 ? "none" : arm;
            if (!ApplyLoadout(arm, out var loadoutError))
            {
                GD.PushError($"[weapontest] {armName}: loadout refused: {loadoutError}");
                failures.Add(armName + ":loadout");
                checks++;
                continue;
            }
            var strike = CurrentStrike();
            var arc = strike.Projectile is null;
            var h = probeDef.HurtboxRadius;

            // gate: a gated click just inside the gate starts a swing AND lands; just outside it starts
            // nothing and buffers nothing. The first half is what lets this fail on a wrong GateReach.
            var g = strike.GateReach + h + 0.5;
            var gateIn = new WtProbe(new[] { g - ProbeEdge }, Targeted: true);
            foreach (var _ in RunProbe(gateIn, probeDef)) yield return 0;
            var gateOut = new WtProbe(new[] { g + ProbeEdge }, Targeted: true) { ExpectNoStart = true };
            foreach (var _ in RunProbe(gateOut, probeDef)) yield return 0;
            var gateOk = gateIn.Valid && gateIn.Started && gateIn.Damaged(0)
                         && gateOut.Valid && !gateOut.Started && gateOut.NoStartHeld && !gateOut.Damaged(0);

            // in / out: an AIR swing at a target just inside and just outside the contact limit. The hold
            // is checked during the in swing (arc classes only).
            var limit = strike.OuterReach + h;
            var inP = new WtProbe(new[] { limit - ProbeEdge }, Targeted: false) { TrackHold = arc };
            foreach (var _ in RunProbe(inP, probeDef)) yield return 0;
            var outP = new WtProbe(new[] { limit + ProbeEdge }, Targeted: false);
            foreach (var _ in RunProbe(outP, probeDef)) yield return 0;
            var inOk = inP.Valid && inP.Started && inP.Damaged(0);
            var outOk = outP.Valid && outP.Started && !outP.Damaged(0);
            var holdOk = !arc || (inP.HoldTicks > 0 && inP.HoldHeld);

            var contactMs = inP.HitAt >= 0 ? (inP.HitAt - inP.ClickedAt) * 1000.0 : double.NaN;
            var fromReleaseMs = inP.HitAt >= 0 && inP.ReleasedAt >= 0 ? (inP.HitAt - inP.ReleasedAt) * 1000.0 : double.NaN;
            var line = $"[weapontest] {armName} class={strike.Class} gate={PF(gateOk)} in={PF(inOk)} out={PF(outOk)} " +
                       $"hold={(arc ? PF(holdOk) : "-")}";

            var bowOk = true;
            var contactOk = true;
            if (!arc)
            {
                // bow: a non-piercing arrow hits the NEARER of two targets and stops (D7a, D7b).
                var bowP = new WtProbe(new[] { 4.0, 6.0 }, Targeted: false);
                foreach (var _ in RunProbe(bowP, probeDef)) yield return 0;
                bowOk = bowP.Valid && bowP.Started && bowP.Damaged(0) && !bowP.Damaged(1) && bowP.PointGoneAfterHit;
                line += $" bow={PF(bowOk)}";

                // contact, asserted for the bow: |contact - predicted| <= 2 ticks.
                var predicted = SpecBowWindupMs + 1000.0 * (inP.Distances[0] - SpecArrowRadius - h) / SpecArrowSpeed;
                contactOk = !double.IsNaN(contactMs) && Math.Abs(contactMs - predicted) <= BowContactToleranceMs;
                line += $" contact={Ms(contactMs)} predicted={predicted:0.0} ({PF(contactOk)}) fromRelease={Ms(fromReleaseMs)}";
            }
            else line += $" contact={Ms(contactMs)} fromRelease={Ms(fromReleaseMs)}";

            foreach (var p in new[] { gateIn, gateOut, inP, outP })
                if (!p.Valid) line += $" INVALID({p.InvalidWhy})";
            GD.Print(line);
            checks++;
            if (!(gateOk && inOk && outOk && holdOk && bowOk && contactOk))
                failures.Add(armName);

            if (arm == "iron_shortsword")
            {
                // buffer: a refused click 150 ms before the cycle ends fires on the first Idle tick; one
                // made 400 ms before has expired by then and fires nothing (D10's 200 ms window).
                var early = new WtBuffer(150.0);
                foreach (var _ in RunBufferProbe(early)) yield return 0;
                var late = new WtBuffer(400.0);
                foreach (var _ in RunBufferProbe(late)) yield return 0;
                var bufferOk = early.Ok && early.Fired && late.Ok && !late.Fired;
                var bufferWhy = early.Why ?? late.Why;
                GD.Print($"[weapontest] buffer early(150ms)={PF(early.Ok && early.Fired)} fired={early.Fired} " +
                         $"late(400ms)={PF(late.Ok && !late.Fired)} fired={late.Fired}" +
                         (bufferWhy is not null ? $" ({bufferWhy})" : ""));
                checks++;
                if (!bufferOk) failures.Add("buffer");
            }
        }

        // procs (W3a; spec 4.7 item 4, D17, D22): one gated click with the enchanted sword at a target 2.0
        // tiles dead ahead, the player held at half health. With the effects layer on, what the hit was
        // OBSERVED to do must be exactly [status:burn, heal, knockback]; with WEAPON_FX=0 nothing may be
        // observed at all (no entry), and an entry is a FAIL - that is the switch's proof on the hit path.
        {
            checks++;
            if (!ApplyLoadout(ProcProbeLoadout, out var procLoadoutError))
            {
                GD.PushError($"[weapontest] procs: loadout refused: {procLoadoutError}");
                failures.Add("procs:loadout");
            }
            else
            {
                var procP = new WtProbe(new[] { ProcProbeDistance }, Targeted: true);
                _wtHalfHealth = true;
                foreach (var _ in RunProbe(procP, probeDef)) yield return 0;
                _wtHalfHealth = false;

                var landed = procP.Valid && procP.Started && procP.Damaged(0);
                var observed = procP.Outcomes?.Select(ProcWord).ToList();
                bool procsOk;
                string verdict;
                if (WeaponFxOn)
                {
                    procsOk = landed && observed is not null && observed.SequenceEqual(ProcProbeExpected);
                    verdict = PF(procsOk);
                }
                else
                {
                    procsOk = landed && observed is null;
                    verdict = procsOk ? "off" : "F";
                }
                GD.Print($"[weapontest] procs={verdict} loadout={ProcProbeLoadout} landed={PF(landed)} " +
                         $"observed={(observed is null ? "none" : "[" + string.Join(", ", observed) + "]")} " +
                         $"expected={(WeaponFxOn ? "[" + string.Join(", ", ProcProbeExpected) + "]" : "none (WEAPON_FX=0)")}" +
                         (procP.Valid ? "" : $" INVALID({procP.InvalidWhy})"));
                if (!procsOk) failures.Add("procs");
            }
        }

        // Leave the arena empty: nothing this test spawned should outlive it.
        ClearStreamedEnemies();
        _wtTargets.Clear();
        if (failures.Count == 0)
            FinishWeaponSelfTest(true, $"PASS {checks}/{checks} ({WeaponTestArms.Length} arms + buffer + procs)");
        else FinishWeaponSelfTest(false, $"FAIL {string.Join(" ", failures)}");

        static string PF(bool ok) => ok ? "P" : "F";
        static string Ms(double ms) => double.IsNaN(ms) ? "none" : ms.ToString("0.0");
        static string ProcWord(ProcOutcome o) => o.Word.Length > 0 ? o.Kind + ":" + o.Word : o.Kind;
    }

    /// <summary>One probe's setup and what it observed.</summary>
    private sealed class WtProbe
    {
        public WtProbe(double[] distances, bool Targeted) { Distances = distances; this.Targeted = Targeted; }
        public readonly double[] Distances;   // targets pinned dead ahead, nearest first
        public readonly bool Targeted;         // ClickAt(first target) rather than ClickAt(null, heading)
        public bool ExpectNoStart;             // the gate-out probe: judged on the click itself
        public bool TrackHold;                 // the hold check rides this probe's swing
        public bool Started, NoStartHeld = true, Valid = true, PointGoneAfterHit = true, HoldHeld = true;
        public string? InvalidWhy;
        public int HoldTicks;
        public double ClickedAt = -1, ReleasedAt = -1, HitAt = -1;
        public double[] Dealt = Array.Empty<double>();
        public List<ProcOutcome>? Outcomes;    // the nearest target's observed outcomes; null = no entry
        public bool Damaged(int i) => i < Dealt.Length && Dealt[i] > 0;
    }

    /// <summary>One buffer probe: a refused click made LeadMs before the cycle ends.</summary>
    private sealed class WtBuffer
    {
        public WtBuffer(double leadMs) { LeadMs = leadMs; }
        public readonly double LeadMs;
        public bool Ok = true, Fired;
        public string? Why;
    }

    /// <summary>Wait until the player is Idle with no carrier, pending sweep or remembered click of its
    /// own, so a probe never starts on top of the previous one's tail (an arrow outlives its swing).</summary>
    private IEnumerable<int> WaitForQuietPlayer()
    {
        while (_playerAttack.Phase != AttackPhase.Idle || _pendingPlayerSweep is not null
               || _bufferedClick is not null || PlayerCarrierLive(pointOnly: false))
            yield return 0;
    }

    private bool PlayerCarrierLive(bool pointOnly)
    {
        foreach (var inst in _sweeps.Active)
            if (!inst.Finished && inst.Spec.OwnerId == "player" && (!pointOnly || inst.Spec.Kind == SweepKind.Point))
                return true;
        return false;
    }

    /// <summary>The unit vector along the probe heading, in the world frame ClickAt reads (x, 0, z = sim y).</summary>
    private Vector3 HeadingAim()
    {
        var r = PyMath.Radians(_wtHeading);
        return new Vector3((float)Math.Cos(r), 0f, (float)Math.Sin(r));
    }

    /// <summary>
    /// Run one probe: clear the previous targets, stand the new ones dead ahead, click exactly as a click
    /// does, and watch the window - for an arc class until the attack machine is Idle again, for the bow
    /// until no player-owned Point carrier is live, plus one tick (the arrow outlives the swing).
    /// </summary>
    private IEnumerable<int> RunProbe(WtProbe p, EnemyDefinition def)
    {
        foreach (var _ in WaitForQuietPlayer()) yield return 0;

        // Fresh targets for every probe, so no damage, status or knockback carries from one to the next.
        ClearStreamedEnemies();
        _wtTargets.Clear();
        _weaponProbeDealt.Clear();
        _weaponProbeOutcomes.Clear();   // "cleared before the swing" (4.7 item 4): an entry is THIS probe's
        _wtInvalid = null;
        var ps = _wtPlayerSim;
        var rad = PyMath.Radians(_wtHeading);
        foreach (var d in p.Distances)
        {
            var x = ps.X + Math.Cos(rad) * d;
            var y = ps.Y + Math.Sin(rad) * d;
            SpawnEnemy(def, (x, y), ((long)Math.Floor(x / 16.0), (long)Math.Floor(y / 16.0)), SpawnReason.Sandbox);
            var target = _enemies[^1];
            // A health pool no single hit can empty (see ProbeTargetHealth); the pin restores it every tick.
            target.Runtime.MaxHealth = ProbeTargetHealth;
            target.Runtime.CurrentHealth = ProbeTargetHealth;
            _wtTargets.Add((target, x, y));
        }
        // Two ticks for the targets to take their pose (hurtbox, node) before anything is swung at them.
        yield return 0;
        yield return 0;

        _playerFacingDeg = _wtHeading;
        var first = _wtTargets[0].Enemy;
        p.Started = ClickAt(p.Targeted ? first : null, HeadingAim(), _wtPlayerSim);
        p.ClickedAt = _now;
        if (p.ExpectNoStart || !p.Started)
        {
            // Judged on the click: no swing started and nothing remembered for the buffer. One tick later
            // the machine must still be Idle (a buffered click would have fired on that tick's pump).
            p.NoStartHeld = _playerAttack.Phase == AttackPhase.Idle && _bufferedClick is null;
            yield return 0;
            p.NoStartHeld &= _playerAttack.Phase == AttackPhase.Idle && _bufferedClick is null;
            Collect(p);
            yield break;
        }

        var swingDef = _playerAttack.CurrentAttack;
        var prevPhase = _playerAttack.Phase;
        var prevNow = _now;
        double holdRelease = double.NaN;
        var pointSeen = false;
        var afterPoint = 0;
        const int guardTicks = 6 * 60;   // no probe window is longer than about 1.6 s; 6 s means it hung
        for (var tick = 0; tick < guardTicks; tick++)
        {
            yield return 0;

            // The release happened in the previous tick's phase loop if the machine left Windup since.
            if (p.ReleasedAt < 0 && prevPhase == AttackPhase.Windup && _playerAttack.Phase != AttackPhase.Windup)
                p.ReleasedAt = prevNow;
            // First damage on the nearest target: dealt inside the previous tick's kernel step.
            if (p.HitAt < 0 && _weaponProbeDealt.GetValueOrDefault(first.EntityId) > 0)
            {
                p.HitAt = prevNow;
                // The tick after the hit: an arrow that has spent its one target is gone (D7b).
                if (!p.Targeted && PlayerCarrierLive(pointOnly: true)) p.PointGoneAfterHit = false;
            }

            // hold (D8), read at the hook on every Active tick of this swing: record the release value
            // from the live carrier, compare, THEN turn the player 90 degrees. The release tick itself is
            // excluded because the hook runs before the phase loop that re-seats the facing, so the first
            // Active tick the hook sees already has a carrier holding the unrotated aim.
            if (p.TrackHold && ReferenceEquals(_playerAttack.CurrentAttack, swingDef)
                && _playerAttack.Phase == AttackPhase.Active)
            {
                SweepInstance? carrier = null;
                foreach (var inst in _sweeps.Active)
                    if (!inst.Finished && inst.Spec.OwnerId == "player" && inst.Spec.Kind == SweepKind.Arc)
                    { carrier = inst; break; }
                // The machine's last Active tick can outlive the carrier by one tick (each phase lasts whole
                // ticks; the carrier expires on the tick its elapsed time reaches its duration), so a tick
                // with no live carrier has nothing to steer and is skipped, not failed. HoldTicks > 0
                // makes sure the check saw the carrier at all.
                if (carrier is not null)
                {
                    if (double.IsNaN(holdRelease)) holdRelease = carrier.Spec.FacingDeg;
                    if (carrier.Spec.FacingDeg != holdRelease) p.HoldHeld = false;
                    p.HoldTicks++;
                    _playerFacingDeg += 90.0;
                }
            }

            prevPhase = _playerAttack.Phase;
            prevNow = _now;

            if (swingDef?.ProjectileId is null)
            {
                if (_playerAttack.Phase == AttackPhase.Idle) { Collect(p); yield break; }
            }
            else
            {
                if (PlayerCarrierLive(pointOnly: true) || _pendingPlayerSweep is not null) pointSeen = true;
                if (p.ReleasedAt >= 0 && !PlayerCarrierLive(pointOnly: true) && _pendingPlayerSweep is null)
                {
                    if (afterPoint++ >= 1) { Collect(p); yield break; }
                }
            }
        }
        p.Valid = false;
        p.InvalidWhy = $"the observation window never closed (pointSeen={pointSeen})";
        Collect(p);
    }

    /// <summary>Copy the per-target damage, the nearest target's observed outcomes and the validity verdict
    /// out of the live state into the probe.</summary>
    private void Collect(WtProbe p)
    {
        p.Dealt = new double[_wtTargets.Count];
        for (var i = 0; i < _wtTargets.Count; i++)
            p.Dealt[i] = _weaponProbeDealt.GetValueOrDefault(_wtTargets[i].Enemy.EntityId);
        p.Outcomes = _wtTargets.Count > 0
                     && _weaponProbeOutcomes.TryGetValue(_wtTargets[0].Enemy.EntityId, out var seen)
            ? new List<ProcOutcome>(seen) : null;
        if (_wtInvalid is not null && p.Valid) { p.Valid = false; p.InvalidWhy = _wtInvalid; }
    }

    /// <summary>
    /// The buffer probe: an air swing, then a refused QueueOrSwing made LeadMs before that swing's cycle
    /// ends. The tick the machine goes Idle is found by running a fresh AttackStateMachine over the accepted
    /// definition at this tick's length, which is exactly the real machine's arithmetic (each phase lasts
    /// whole ticks; the overshoot is dropped at every boundary), so "150 ms before" is 9 ticks, not an estimate.
    /// Fired means a NEW swing was current within one tick of the first one leaving.
    /// </summary>
    private IEnumerable<int> RunBufferProbe(WtBuffer b)
    {
        foreach (var _ in WaitForQuietPlayer()) yield return 0;
        ClearStreamedEnemies();
        _wtTargets.Clear();
        _wtInvalid = null;

        _playerFacingDeg = _wtHeading;
        if (!ClickAt(null, HeadingAim(), _wtPlayerSim) || _playerAttack.CurrentAttack is not { } first)
        {
            b.Ok = false;
            b.Why = "the first swing did not start";
            yield break;
        }
        var startNow = _now;
        // The machine was started at this hook and is first updated in this tick's phase loop, so it goes
        // Idle in the loop of tick (start + ticksToIdle - 1); the pump runs right after that loop.
        var dtMs = _wtDtMs;
        var sim = new AttackStateMachine("probe");
        sim.StartAttack(first, new Dictionary<string, object?>());
        var ticksToIdle = 0;
        while (sim.Phase != AttackPhase.Idle && ticksToIdle < 100000) { sim.Update(dtMs); ticksToIdle++; }
        var leadTicks = (int)Math.Round(b.LeadMs / dtMs);
        var clickTick = ticksToIdle - 1 - leadTicks;
        if (clickTick < 1)
        {
            b.Ok = false;
            b.Why = $"the cycle ({ticksToIdle} ticks) is shorter than the {b.LeadMs:0} ms lead";
            yield break;
        }
        for (var t = 0; t < clickTick; t++) yield return 0;

        // The refused click: the machine is mid-cycle, so this must be refused and remembered.
        if (QueueOrSwing(null, _wtPlayerSim) || _bufferedClick is null)
        {
            b.Ok = false;
            b.Why = $"the {b.LeadMs:0} ms click was not refused and remembered (phase {_playerAttack.Phase})";
            yield break;
        }

        // Watch for the first swing to leave, then whether a new one is current within one tick.
        var guard = 0;
        while (ReferenceEquals(_playerAttack.CurrentAttack, first) && guard++ < 600) yield return 0;
        if (_playerAttack.CurrentAttack is not null) { b.Fired = true; yield break; }
        yield return 0;
        if (_playerAttack.CurrentAttack is not null) { b.Fired = true; yield break; }
        // Not fired within one tick. Keep watching past the click's expiry, so a late, wrongly timed
        // fire is still seen (and fails the early probe for being late, the late probe for firing at all).
        for (var t = 0; t < 15; t++)
        {
            yield return 0;
            if (_playerAttack.CurrentAttack is not null)
            {
                b.Why = $"a swing started {(_now - startNow) * 1000.0:0} ms after the first click, later than one tick after Idle";
                b.Ok = false;
                yield break;
            }
        }
    }
}
