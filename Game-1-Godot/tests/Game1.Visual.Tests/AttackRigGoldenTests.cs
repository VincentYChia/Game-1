using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Data;
using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// T34: EVERY ENEMY RIG, BYTE-IDENTICAL TO W0 (PEOPLE_AND_GEAR_BUILD_SPEC section 10.5 and D62, task W0b).
///
/// D62 redraws the weapon-rig ornaments for the PLAYER's weapon rigs in mesh mode: W3b gives AttackRig.For an
/// optional ornament length (0 runs today's code) and only SweptAttack passes one. The ATTACKFX_DUMP capture
/// cannot see whether that leaked into an enemy rig, because its sentence names the ornament's word and count
/// only, never where it sits or how big it is (fact 76, finding BLD-23). This golden can: for each of the 27
/// enemy keys, compiled exactly as CombatWorld.DumpAttackRigs compiles them (CombatWorld.cs:2644-2677 at
/// 42e93957: SweepCompiler.FromFootprint with BeginEnemySweep's reach, the probe StrikeIdentity, the row and
/// shape SweptAttack.Show resolves, ForceProfile at AttackRig.Tuning), it hashes FNV-1a 64 over the IEEE bits
/// of every sample of the plan's flat sample array (strokes and bands both index into it), every field of every
/// stroke and every band, the plan-wide amplitudes and dash pattern the renderer multiplies those samples by,
/// and every field of the ornament (its word, count, rate and anchor: today's ornament position and amount;
/// there is no size field before W3b), and compares with the value recorded at W0 and typed below. T34's
/// second half holds the ten player weapon rigs to W0 too, compiled as the dump's weapon section compiles
/// them: AttackRig.For called with no ornament length must stay today's rig.
///
/// The probe definition is a copy of CombatWorld.ProbeDefinition (CombatWorld.cs:2801), which is private to an
/// engine-bound file linked nowhere; a drift between the two copies shows in the ATTACKFX_DUMP capture, which
/// every gate also compares.
///
/// HOW IT FAILS: scaling enemy ornaments by 1.01 (in AttackRig.BuildOrnament, <c>Rate = rate * 1.01f</c>, or
/// <c>AnchorT = 1.01f</c>) turns EnemyRigsUnchanged red. A typed value is never edited to match the code
/// (section 11): a mismatch is a changed enemy rig, and the task that caused it stops and reports it.
/// </summary>
public class AttackRigGoldenTests
{
    /// <summary>Recorded at W0 (HEAD 42e93957 plus W0's test-only files).</summary>
    private static readonly Dictionary<string, ulong> EnemyW0 = new(StringComparer.Ordinal)
    {
        ["aberration_devour"] = 0x4375bc8af174fd40UL,
        ["aberration_lash"] = 0x1df12f795e2a7b10UL,
        ["aberration_warp_strike"] = 0x078f86963c2a1270UL,
        ["beast_bite"] = 0x6ff962ac5f5f6adfUL,
        ["beast_claw"] = 0xdef82baf8fea0247UL,
        ["beast_lunge"] = 0x36f5460359ced52eUL,
        ["construct_slam"] = 0xef0c6b48f0fe76e3UL,
        ["construct_smash"] = 0x056d39a9e4f0ea71UL,
        ["construct_sweep"] = 0x21f371deeb729906UL,
        ["dragon_bite"] = 0xdd4d754ddb0e1859UL,
        ["dragon_breath"] = 0x7a0bd2b2868b61a1UL,
        ["dragon_tail_sweep"] = 0xb6e334cda2c784caUL,
        ["elemental_blast"] = 0x723a0f1f196a5eb9UL,
        ["elemental_eruption"] = 0xea07217b27a06eb0UL,
        ["elemental_pulse"] = 0x03bc180544d58e10UL,
        ["humanoid_overhead"] = 0x1975d31a171f3b38UL,
        ["humanoid_swing"] = 0xd81cfbce87fb10d8UL,
        ["humanoid_thrust"] = 0x416455e0786e9790UL,
        ["insect_charge"] = 0xde6e2d683a3319acUL,
        ["insect_mandible"] = 0xd4a659d365d5998fUL,
        ["insect_sting"] = 0x8813c2c35479581eUL,
        ["ooze_dissolve"] = 0x9a728148c175034dUL,
        ["ooze_engulf"] = 0x344065bda4d87c00UL,
        ["ooze_splash"] = 0x5bb19082d8d216cdUL,
        ["undead_grab"] = 0x9cde9d9ef819b857UL,
        ["undead_rend"] = 0x99120fbb01516dc1UL,
        ["undead_swipe"] = 0x14773d8be5728f07UL,
    };

    /// <summary>Recorded at W0: the ten weapon rigs with no ornament length.</summary>
    private static readonly Dictionary<string, ulong> WeaponW0 = new(StringComparer.Ordinal)
    {
        ["weapon:axe"] = 0x8c9d7f87eb37adccUL,
        ["weapon:bow"] = 0x679dfcf546348560UL,
        ["weapon:dagger"] = 0x2b6d41bbf5320cf5UL,
        ["weapon:hammer_2h"] = 0x674cb649c72698cbUL,
        ["weapon:mace"] = 0x8b2da7a688b07a4bUL,
        ["weapon:spear"] = 0x7eb6b7be391cc44aUL,
        ["weapon:staff"] = 0x86be6ac18dfe5857UL,
        ["weapon:sword_1h"] = 0x35d00ae571578bcaUL,
        ["weapon:sword_2h"] = 0x00e896fbed6bf036UL,
        ["weapon:unarmed"] = 0xa69bd5eeb34bd87bUL,
    };

    /// <summary>CombatWorld.ProbeDefinition, field for field: tier 2 publishes the secondary slot, the boss tag the
    /// heavy, and nothing here trips a behaviour keyword or the tanky/agile tests, so every timing is the
    /// archetype table's own.</summary>
    private static EnemyDefinition ProbeDefinition(string category) => new()
    {
        EnemyId = "attackfx_probe_" + category,
        Name = "attackfx probe",
        Tier = 2,
        Category = category,
        Behavior = "probe",
        Ai = new AiPattern("idle", false, false, 0.0, 0.0, false, new List<string>()),
        AttackSpeed = 1.0,
        Speed = 1.0,
        Defense = 0.0,
        Tags = new List<string> { "boss" },
    };

    /// <summary>SweptAttack.Show's derivation (VisualTheme.RowFor is Rows.Resolve over the same shipped rows).</summary>
    private static RigPlan Rig(StrikeIdentity id, SweepSpec spec, IReadOnlyList<string> tags)
    {
        var row = Env.Rows.Resolve(tags);
        var shape = Env.Rows.ShapeFor(row.Shape);
        var force = ForceProfile.From(id, spec, AttackRig.Tuning);
        return AttackRig.For(id, spec, force, row, shape);
    }

    /// <summary>Every enemy key's plan, as DumpAttackRigs builds it.</summary>
    internal static IEnumerable<(string Key, RigPlan Plan)> EnemyRigs()
    {
        foreach (var category in AttackProfileGenerator.Categories)
        {
            var def = ProbeDefinition(category);
            foreach (var atk in AttackProfileGenerator.Generate(def))
            {
                var reach = atk.Range + 0.6;                       // BeginEnemySweep's own reach
                var arc = atk.Shape == "arc" ? atk.Arc : 360.0;    // EnemyRuntime's own widening
                var spec = SweepCompiler.FromFootprint(
                    atk.Shape, reach, arc, 1.0, 0.5, reach, 0.0, 0.0, atk.Active,
                    "attackfx_probe", 0.0, 0.0, 0.0, 0.0);
                var id = new StrikeIdentity(
                    Key: atk.AttackId, Family: category, IdentitySalt: def.EnemyId,
                    BodyRadius: def.HurtboxRadius, VisualSize: def.VisualSize, Tier: def.Tier,
                    Weight: atk.Weight, DamageMult: atk.DamageMultiplier,
                    ShippedWindupMs: atk.Windup, ActiveMs: atk.Active, RecoveryMs: atk.Recovery, Claimed: true);
                spec.Strike = id;
                yield return (atk.AttackId, Rig(id, spec, atk.Tags));
            }
        }
    }

    /// <summary>Every weapon class's plan, as the dump's weapon section builds it (physical element, the class's
    /// own carrier and timings, the player's hurtbox radius 0.4 and strike weight 2, CombatWorld.cs:301, :311).</summary>
    private static IEnumerable<(string Key, RigPlan Plan)> WeaponRigs()
    {
        var physical = new List<string> { "physical" };
        var ease = SweepCompiler.EaseForArchetype(Env.Rows.Resolve(physical).Archetype);
        var data = new CombatDataLoader();
        foreach (var cls in CombatGen.WeaponProfiles.Keys)
        {
            var atk = PlayerStrikes.ForClass(cls, data).Attack;
            var spec = SweepCompiler.FromAttack(atk, "attackfx_probe", 0.0, 0.0, 0.0, 0.0, ease);
            var id = new StrikeIdentity(
                Key: AttackRig.WeaponKey(cls), Family: "player", IdentitySalt: cls,
                BodyRadius: 0.4, VisualSize: 1.0, Tier: 1, Weight: 2,
                DamageMult: atk.DamageMultiplier, ShippedWindupMs: atk.WindupMs, ActiveMs: atk.ActiveMs,
                RecoveryMs: atk.RecoveryMs, Claimed: true);
            spec.Strike = id;
            yield return (AttackRig.WeaponKey(cls), Rig(id, spec, physical));
        }
    }

    /// <summary>The plan's whole drawn geometry as one FNV-1a 64. Order is fixed by the plan's own arrays.</summary>
    internal static ulong Hash(RigPlan p)
    {
        var h = new Fnv1a64();
        h.Int(p.Samples.Length);
        foreach (var v in p.Samples) h.Float(v);
        h.Int(p.Strokes.Length);
        foreach (var s in p.Strokes) Stroke(ref h, s);
        h.Int(p.Bands.Length);
        foreach (var s in p.Bands) Stroke(ref h, s);
        h.Text(p.Ornament.Word);
        h.Int(p.Ornament.Count);
        h.Float(p.Ornament.Rate);
        h.Int(p.Ornament.AnchorStroke);
        h.Float(p.Ornament.AnchorT);
        h.Float(p.LateralK);
        h.Float(p.VerticalK);
        h.Float(p.StrokeWidthK);
        h.Int(p.Segments);
        h.Float(p.Gap);
        h.Bool(p.IsMiss);
        h.Bool(p.IsNone);
        return h.Value;
    }

    private static void Stroke(ref Fnv1a64 h, in RigStroke s)
    {
        h.Int(s.First); h.Int(s.Count); h.Int((int)s.Mount); h.Int((int)s.Kind);
        h.Float(s.Width); h.Float(s.Taper); h.Bool(s.Primary);
        h.Float(s.OffX); h.Float(s.OffY); h.Float(s.OffZ);
        h.Float(s.LagBase); h.Float(s.LagSpan); h.Float(s.BearingDeg); h.Float(s.Appear);
        h.Int((int)s.Drive.Func); h.Int((int)s.Drive.Channel);
        h.Float(s.Drive.P0); h.Float(s.Drive.P1); h.Float(s.Drive.P2);
        h.Float(s.PointRadius); h.Float(s.Heat);
    }

    private static void AssertTable(string what, IReadOnlyDictionary<string, ulong> w0, List<(string Key, RigPlan Plan)> now)
    {
        var dup = now.GroupBy(n => n.Key, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        Assert.True(dup is null, $"{what}: key {dup?.Key} compiled twice; one hash per key cannot hold it");
        var actual = now.ToDictionary(n => n.Key, n => Hash(n.Plan), StringComparer.Ordinal);
        var bad = new List<string>();
        foreach (var key in w0.Keys.Union(actual.Keys).OrderBy(k => k, StringComparer.Ordinal))
        {
            var had = w0.TryGetValue(key, out var a);
            var has = actual.TryGetValue(key, out var b);
            if (!had) bad.Add($"{key}: not in the W0 table, now 0x{b:x16}");
            else if (!has) bad.Add($"{key}: in the W0 table, no longer compiled");
            else if (a != b) bad.Add($"{key}: W0 0x{a:x16}, now 0x{b:x16}");
        }
        Assert.True(bad.Count == 0,
            $"{what} changed since W0 (acceptance C / D62). Report it; never retype a value to match.\n  " +
            string.Join("\n  ", bad) + "\nall now:\n" +
            string.Join("\n", actual.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"        [\"{k.Key}\"] = 0x{k.Value:x16}UL,")));
    }

    [Fact]
    public void EnemyRigsUnchanged()
    {
        var now = EnemyRigs().ToList();
        // The 27 keys of AttackProfileGenerator, all of them: a probe that stopped producing a slot would
        // otherwise hold fewer rigs to W0 and still pass.
        Assert.Equal(AttackProfileGenerator.AllAttackKeys().OrderBy(k => k, StringComparer.Ordinal),
                     now.Select(n => n.Key).OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(27, now.Count);
        AssertTable("an enemy rig", EnemyW0, now);
    }

    [Fact]
    public void PlayerWeaponRigsWithNoOrnamentLengthUnchanged()
    {
        var now = WeaponRigs().ToList();
        Assert.Equal(10, now.Count);
        AssertTable("a weapon rig with no ornament length", WeaponW0, now);
    }

    /// <summary>The hash sees each part it claims to: a one-ulp nudge of a sample, a stroke field, a band, the
    /// ornament's anchor and its rate each move it. Without this a hash that skipped, say, the bands would pass
    /// every gate while D62 rewrote them.</summary>
    [Fact]
    public void TheHashSeesEveryPartItClaims()
    {
        var plan = EnemyRigs().Select(e => e.Plan).First(p => p.Bands.Length > 0 && p.Ornament.Any && p.Strokes.Length > 0);
        var baseHash = Hash(plan);

        var samples = plan.Samples.ToArray();
        plan.Samples[^1] = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(plan.Samples[^1]) + 1);
        Assert.NotEqual(baseHash, Hash(plan));
        plan.Samples = samples;
        Assert.Equal(baseHash, Hash(plan));

        var t = plan.Ornament.AnchorT;
        plan.Ornament.AnchorT = t * 1.01f;
        Assert.NotEqual(baseHash, Hash(plan));
        plan.Ornament.AnchorT = t;

        var r = plan.Ornament.Rate;
        plan.Ornament.Rate = r * 1.01f;
        Assert.NotEqual(baseHash, Hash(plan));
        plan.Ornament.Rate = r;

        var b = plan.Bands[0];
        plan.Bands[0] = new RigStroke(b.First, b.Count, b.Mount, b.Kind, b.Width * 1.01f, b.Taper, b.Primary, b.OffX, b.OffY,
                                      b.OffZ, b.LagBase, b.LagSpan, b.BearingDeg, b.Appear, b.Drive, b.PointRadius, b.Heat);
        Assert.NotEqual(baseHash, Hash(plan));
        plan.Bands[0] = b;
        Assert.Equal(baseHash, Hash(plan));
    }
}
