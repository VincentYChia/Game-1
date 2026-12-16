using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T39, HITBOXES MIRROR THE BODY, and T41's shipped half, THE WINGS STAND AND SPREAD (PEOPLE_AND_GEAR_BUILD_SPEC
/// revision 3: D94, D95, D108, 9.4, T39, T41; task S8b).
///
/// T39 (spec 9.4's rule, measured on the meshes, never on a model of them): for every race and every build,
///   * R_ref is the largest horizontal distance from the body's vertical axis of any vertex of the BARE base body
///     (no piece at all, so bare hands and no feature piece), CPU-skinned at rest with the arms at the splay of the widest
///     chest family the race wears (its fit.family map applied: the Versyn's heavy chest is drawn as mail) plus its
///     restSplayAddDeg, its non-key anatomy excluded (talons, nails, the wing blades and tails: thin rigid shapes,
///     exempt as pauldrons are, D10, D95), and RaceTree.HitRadius(R_ref, R_ref(Planoman, standard)) must equal the
///     stored builds.&lt;b&gt;.hit.radius;
///   * the drawn crown (the largest y of the same vertices, placed by the solver's BodyLocal, which lowers the root by the
///     rig's rest crouch: S7a departure 2, the convention every stored height was written in) equals hit.height within
///     0.01 tiles;
///   * a winged race's R_ref with its wings at WingSpread01 = 1 (the wing parts counted this time) gives the stored
///     hit.unfurled.radius;
///   * every build's stored restLeg equals the rig's rest hip and knee rotations within 0.5 degrees, on both legs (D108;
///     S7a departure 3: a fresh solver's restPose, decomposed in RaceTree.RestTurn's own convention, which the row
///     re-applies to prove the decomposition);
///   * the Planoman player's build (envelope.playerBuilds) stores exactly 0.40, equal to PlayerHurtboxRadius read as TEXT
///     from scripts/CombatWorld.cs (fact 100), and every people recipe's HurtboxRadius stays 0.4 (it is in the recipe
///     hash, CI C26).
///
/// T41's shipped half, on the Solteria (and, as machinery, on S1a's toy race): at rest the wing apex stands at least 0.25
/// tiles above the crown and the wings' rest reach is inside the race's exempt cap (exemptCap x hit.radius / 0.40); at
/// spread 1 the tip-to-tip span is at least 1.5 times the rest span; at spread 0 and 1, in rest, walk8 and run8, no
/// vertex of one blade is inside the other, nor of one tail inside the other, nor of any wing part inside the torso, an
/// arm or a hand (and the reverse), CPU-skinned; and the assembled apex the nameplate stands on (LookAssembler's Rest.ApexY,
/// D68) ignores the wings.
///
/// Gates (spec 11): the shipped Planoman rows carry KitTuningSkip (W2c re-measures them), the shipped race rows and T41's
/// shipped half RaceTuningSkip (W2e). Unskipped: the pin and the recipes' 0.4 (they hold on any tuned kit: departure 1 in
/// scratchpad/w13/appendixA/S8b.md), and the machinery on S1a's toy-race kit (tests/Game1.Core.Tests/fixtures/
/// humanoid-kit-races.json), whose stored hit and restLeg are made-up numbers: the HONEST twin stores the values T39
/// measured on that kit, TYPED here (never re-measured and written back, which would let any error in the measure pass
/// its own fixture), and each red fixture is that twin with one thing wrong: a radius 0.04 low; a stored radius that
/// counted a widened crest (a feature piece) in R_ref; the broad build's hit copied from the standard one; a restLeg 2
/// degrees off; a copy of CombatWorld.cs's text with 0.45. The widened-crest HONEST twin stays green, which is what shows
/// the crest is not counted.
///
/// Mutations that turn this file red (each run once, seen red and restored byte-identical; scratchpad/w13/appendixA/
/// S8b.md): count the race's feature pieces in R_ref (Measure always taking the dressed look) -
/// TheWideCrestIsNotCountedAndACountedCrestFails goes red (its honest half); take the crown without BodyLocal -
/// TheToyRaceHitsMirrorItsBody goes red (every height about 0.017 high); measure R_ref without the race's
/// restSplayAddDeg - TheToyRaceHitsMirrorItsBody goes red (the toy's 5 degrees); drop the mirror sign from the left
/// leg's decomposition - the restLeg rows go red; take T41's crown over the wings too - TheToyWingsStandAndSpread goes
/// red (the apex stands 0 over itself); read the pin with a misspelt name - ThePlayerBuildIsPinnedToTheSimsHurtbox goes
/// red.
/// </summary>
internal static class RaceHit
{
    /// <summary>T39's tolerances (spec 11.2 T39): the crown within 0.01 tiles, restLeg within 0.5 degrees.</summary>
    public const double CrownTol = 0.01, RestLegTolDeg = 0.5;

    /// <summary>T41's design floors (spec 11.2 T41): the arch's apex over the crown, and the spread's span ratio.</summary>
    public const double ApexOverCrown = 0.25, SpanRatio = 1.5;

    /// <summary>The head every hit is measured on: the player's (round) for Planoman, the race's first head otherwise
    /// (the head S7a measured Planoman's stored heights on; a long head stands 0.012 tiles taller, past the tolerance).</summary>
    public static string HeadOf(PeopleWorld w, string race)
        => race == KitCatalog.Planoman ? w.Kit.Player.Head : RaceTree.HeadsOf(w.Kit, race)[0];

    /// <summary>
    /// D95, spec 9.4: the splay R_ref is measured at. The widest chest family the race WEARS: every chest family no race
    /// owns, drawn through the race's fit.family map at step 1 (the Versyn's heavy and padded chests are drawn as mail, so
    /// its widest is mail's 8 degrees), plus the race's restSplayAddDeg (the Arval's 5). Read from the kit, so a tuned
    /// splay moves R_ref with it.
    /// </summary>
    public static (double Splay, string Family) WidestSplay(PeopleWorld w, string race)
    {
        var best = double.NegativeInfinity;
        var at = "-";
        foreach (var (name, f) in w.Kit.Families["chestplate"])
        {
            if (f.InvalidReason is not null || f.Races.Count > 0) continue;
            var (drawn, _) = w.Drawn(race, new Outfit("chestplate", name, 1, f.VariantsAt(1).Count == 0 ? -1 : 0));
            if (drawn.ArmSplayDeg > best) { best = drawn.ArmSplayDeg; at = drawn.Name; }
        }
        var add = w.Kit.Races.TryGetValue(race, out var block) ? block.RestSplayAddDeg : 0.0;
        return (best + add, at);
    }

    /// <summary>A look of the bare body: no piece at all (bare hands, no feature piece), the given splay, unmuted.</summary>
    public static LookRecipe Bare(PeopleWorld w, string race, string build, string head, double splay, IReadOnlyList<LookPiece>? pieces = null) => new()
    {
        KitVersion = w.Kit.KitVersion, Race = race, Build = build, Head = head, SkinTone = 0, AccentTone = -1, HairTone = 0,
        UnderlayerTint = w.Kit.Player.Underlayer, Muted = false, ArmSplayDeg = (float)splay, Pieces = pieces ?? Array.Empty<LookPiece>(),
        Held = Array.Empty<HeldLook>(), Flair = Array.Empty<FlairItem>(), Mark = false, DevMarker = false, Notices = Array.Empty<string>(),
    };

    /// <summary>The ids of a base recipe's parts that ride a Wing-role bone (the Solteria's blades and tails, D94).</summary>
    public static IReadOnlySet<string> WingParts(BodyRecipe r)
    {
        var wing = r.Bones.Where(b => b.Role == BoneRole.Wing).Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        return r.Parts.Where(p => p.Rides is { } j && BodyRules.TryParseJoint(j, out var bone, out _) && wing.Contains(bone))
                .Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// The rest pose exactly as PeopleWorld.Rest solves it (the race's motion, the kit's bind, the splay, the race's wings
    /// at the look's rest yield turned toward the given spread, 30 ticks from phase seed 0), with the solver's BodyLocal,
    /// which the cached pose drops: the drawn figure is placed by it (the rest crouch lowers the root, fact 109).
    /// </summary>
    public static (Transform3D[] Skin, Transform3D BodyLocal) RestWithLocal(PeopleWorld w, string race, string build, string head, double splay, float spread,
                                                                          float wingOut = 0f, float wingBack = 0f)
    {
        var b = w.Base(race, build, head);
        var rig = w.Rig(race, build, head);
        var s = new BodyPoseSolver(rig, b.Recipe, PeopleWorld.Cfg, 0f, SpawnReason.Streamed);
        var people = new PeopleInput
        {
            Motion = PeopleMotion.From(RaceTree.MotionFor(w.Kit, race)), BindSplayDeg = (float)w.Kit.BindSplayDeg, ArmSplayDeg = (float)splay,
            FacingOverrideDeg = 0f, Wings = w.Winged(race) ? PeopleRace.Wings(w.Kit, race, wingOut, wingBack) : PeopleWings.None, WingSpread01 = spread,
        };
        var input = new PoseInput
        {
            Dt = 1f / 60f, CameraDistance = 5f, SpeedNominal = 6f, HpFrac = 1f, Alive = true, Ai = BodyAiState.Idle,
            Phase = BodyAttackPhase.Idle, StrikeU = float.NaN, StatusHue = Colors.White, People = people,
        };
        for (var t = 1; t <= 30; t++) { input.Tick = t; s.Solve(input, (_, _) => 0f); }
        var g = s.JointGlobals;
        var skin = new Transform3D[rig.JointCount];
        for (var j = 0; j < skin.Length; j++) skin[j] = g[j] * rig.Binds[j];
        return (skin, s.BodyLocal);
    }

    /// <summary>
    /// D108, S7a departure 3: the rig's rest hip and knee rotations of one leg, from a FRESH solver (its restPose: the
    /// crouched root and each leg's two-bone IK to its foot rest, before any idle shifts the hips), decomposed in
    /// RaceTree.RestTurn's convention: the hip's image of the hanging axis d gives fwd = asin(d.x) and out =
    /// atan2(side d.z, -d.y); the knee's, with the fitted hip undone, the same. Re-applying RestTurn to the result must give
    /// back both measured axes (else the convention is not RestTurn's and the stored numbers would be compared in another
    /// frame): an InvalidOperationException, never a quiet pass.
    /// </summary>
    public static KitRestLeg RigRestLeg(PeopleWorld w, string race, string build, string head, string side)
    {
        var b = w.Base(race, build, head);
        var rig = w.Rig(race, build, head);
        var fresh = new BodyPoseSolver(rig, b.Recipe, PeopleWorld.Cfg, 0f, SpawnReason.Streamed);
        var sign = side == "R" ? 1.0 : -1.0;
        static double Deg(double rad) => rad * 180.0 / Math.PI;
        var hipJoint = $"leg.{side}.0";
        var d = fresh.JointGlobals[rig.IndexOf(hipJoint)].Basis * new Vector3(0, -1, 0);
        var fwd = Deg(Math.Asin(Math.Clamp(d.X, -1f, 1f)));
        var outd = Deg(Math.Atan2(sign * d.Z, -d.Y));
        var dk = fresh.JointGlobals[rig.IndexOf($"leg.{side}.1")].Basis * new Vector3(0, -1, 0);
        var kl = RaceTree.RestTurn(new KitRestLeg(fwd, outd, 0, 0), hipJoint, new KitVec(dk.X, dk.Y, dk.Z), undo: true);
        var leg = new KitRestLeg(fwd, outd, Deg(Math.Asin(Math.Clamp(kl.X, -1.0, 1.0))), Deg(Math.Atan2(sign * kl.Z, -kl.Y)));
        var hip = RaceTree.RestTurn(leg, hipJoint, new KitVec(0, -1, 0), undo: false);
        var knee = RaceTree.RestTurn(leg, $"leg.{side}.1", new KitVec(0, -1, 0), undo: false);
        var miss = Math.Max(Math.Max(Math.Abs(hip.X - d.X), Math.Max(Math.Abs(hip.Y - d.Y), Math.Abs(hip.Z - d.Z))),
                            Math.Max(Math.Abs(knee.X - dk.X), Math.Max(Math.Abs(knee.Y - dk.Y), Math.Abs(knee.Z - dk.Z))));
        if (miss > 1e-4)
            throw new InvalidOperationException($"{race} {build} leg.{side}: RestTurn does not reproduce the rig's rest axes (miss {miss:0.000000}); the decomposition is not RestTurn's convention");
        return leg;
    }

    /// <summary>One race build as T39 measures it (tiles, degrees).</summary>
    internal sealed record Reach(string Race, string Build, string Head, double Splay, string SplayFamily, double RRef, string RRefAt,
                                 double Crown, string CrownAt, double? Unfurled, string UnfurledAt, KitRestLeg LegR, KitRestLeg LegL)
    {
        public override string ToString()
            => FormattableString.Invariant($"{Race,-9} {Build,-8} {Head,-7} splay {Splay,5:0.0} ({SplayFamily}) R_ref {RRef:0.0000} ({RRefAt}) crown {Crown:0.0000} ({CrownAt})")
               + (Unfurled is { } u ? FormattableString.Invariant($" unfurled {u:0.0000} ({UnfurledAt})") : "")
               + FormattableString.Invariant($" restLeg R hip [{LegR.HipFwdDeg:0.00}, {LegR.HipOutDeg:0.00}] knee [{LegR.KneeFwdDeg:0.00}, {LegR.KneeOutDeg:0.00}]")
               + FormattableString.Invariant($" L hip [{LegL.HipFwdDeg:0.00}, {LegL.HipOutDeg:0.00}] knee [{LegL.KneeFwdDeg:0.00}, {LegL.KneeOutDeg:0.00}]");
    }

    /// <summary>
    /// T39's measurement of one race build (spec 9.4). <paramref name="countFeatures"/> measures the reach of the look
    /// WITH the race's feature and always-worn pieces and its anatomy counted: what a stored radius that "counted its
    /// crest" was taken from (the red fixture's value); T39 itself never passes it.
    /// </summary>
    public static Reach Measure(PeopleWorld w, string race, string build, bool countFeatures = false)
    {
        var head = HeadOf(w, race);
        var (splay, family) = WidestSplay(w, race);
        var bare = Bare(w, race, build, head, splay);
        var f = w.Assemble(bare, 0);
        var b = f.Base;
        var lod0 = b.Lod(0);
        var parts = f.BaseParts;
        var anatomy = RaceFeatures.AnatomyParts(f);
        var wings = WingParts(b.Recipe);
        var kinds = b.Kinds[0]!;
        string Where(int v) => anatomy.Contains(parts[v]) || wings.Contains(parts[v]) ? "anatomy." + parts[v]
                              : "base." + ((PeopleVertexKind)kinds[v]).ToString().ToLowerInvariant();

        var (skin, local) = RestWithLocal(w, race, build, head, splay, 0f);
        var (p, _) = CpuSkin.Apply(lod0, skin);
        bool Counted(int v) => !anatomy.Contains(parts[v]) && !wings.Contains(parts[v]);
        double rRef = 0, crown = double.NegativeInfinity;
        string rAt = "-", cAt = "-";
        for (var v = 0; v < p.Length; v++)
        {
            if (!Counted(v)) continue;
            var r = Math.Sqrt(p[v].X * p[v].X + p[v].Z * p[v].Z);
            if (r > rRef) { rRef = r; rAt = Where(v); }
            var y = (local * p[v]).Y;
            if (y > crown) { crown = y; cAt = Where(v); }
        }
        if (countFeatures)
        {
            // The red fixture's source: the reach over the look a body of this race is DRAWN in by default (its feature and
            // always-worn pieces), every vertex counted, anatomy included.
            var dressed = w.WearRace(race, build, Array.Empty<Outfit>(), head);
            var all = w.Assemble(Bare(w, race, build, head, splay, dressed.Pieces), 0);
            var (q, _) = CpuSkin.Apply(all.Arrays, skin);
            rRef = 0;
            for (var v = 0; v < q.Length; v++)
            {
                var r = Math.Sqrt(q[v].X * q[v].X + q[v].Z * q[v].Z);
                if (r > rRef) { rRef = r; rAt = all.PieceAt(v)?.PieceId ?? "base"; }
            }
        }

        double? unfurled = null;
        var uAt = "-";
        if (w.Winged(race))
        {
            // D95: the same rule over the body WITH its wings, spread to 1 (the other anatomy still exempt).
            var (skin1, _) = RestWithLocal(w, race, build, head, splay, 1f);
            var (p1, _) = CpuSkin.Apply(lod0, skin1);
            double u = 0;
            for (var v = 0; v < p1.Length; v++)
            {
                if (anatomy.Contains(parts[v]) && !wings.Contains(parts[v])) continue;
                var r = Math.Sqrt(p1[v].X * p1[v].X + p1[v].Z * p1[v].Z);
                if (r > u) { u = r; uAt = Where(v); }
            }
            unfurled = u;
        }
        return new Reach(race, build, head, splay, family, rRef, rAt, crown, cAt, unfurled, uAt,
                         RigRestLeg(w, race, build, head, "R"), RigRestLeg(w, race, build, head, "L"));
    }

    /// <summary>
    /// T39 over the named races of a world (every build of each): the reference R_ref(Planoman, standard) measured in the
    /// same world, one printed row per race build, and one line per stored value that does not mirror its body.
    /// </summary>
    public static List<string> Check(PeopleWorld w, IEnumerable<string> races, ITestOutputHelper output)
    {
        var fails = new List<string>();
        var reference = Measure(w, KitCatalog.Planoman, "standard").RRef;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{w.Name}: R_ref(planoman, standard) = {reference:0.0000} tiles"));
        var playerBuilds = w.Kit.Envelope.PlayerBuilds ?? Array.Empty<string>();
        var list = races.SelectMany(r => RaceTree.BuildsOf(w.Kit, r).Keys.Select(b => (Race: r, Build: b))).ToArray();
        var measured = new Reach[list.Length];
        Parallel.For(0, list.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => measured[i] = Measure(w, list[i].Race, list[i].Build));
        foreach (var m in measured)
        {
            output.WriteLine(m.ToString());
            var name = $"{w.Name}: {m.Race} {m.Build}";
            var b = RaceTree.BuildOf(w.Kit, m.Race, m.Build);
            if (b.Hit is not { } hit) { fails.Add($"{name} stores no hit (D95)"); continue; }
            var radius = RaceTree.HitRadius(m.RRef, reference);
            var pinned = m.Race == KitCatalog.Planoman && playerBuilds.Contains(m.Build, StringComparer.Ordinal);
            output.WriteLine(FormattableString.Invariant(
                $"    hit radius {radius:0.00} (0.40 x {m.RRef:0.0000} / {reference:0.0000} = {0.40 * m.RRef / reference:0.0000}, up to 0.02) stored {hit.Radius:0.00}{(pinned ? " [the player's build, pinned]" : "")}; crown {m.Crown:0.0000} stored height {hit.Height:0.00}"));
            if (Math.Abs(radius - hit.Radius) > 1e-9)
                fails.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: stored hit.radius {hit.Radius:0.00}, the body gives {radius:0.00} (R_ref {m.RRef:0.0000} at {m.RRefAt})"));
            if (pinned && hit.Radius != 0.40)
                fails.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: the player's build stores {hit.Radius:0.00}, not the pinned 0.40 (D95)"));
            if (!(Math.Abs(m.Crown - hit.Height) <= CrownTol))
                fails.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: stored hit.height {hit.Height:0.00}, the drawn crown is {m.Crown:0.0000} at {m.CrownAt} (tolerance {CrownTol})"));
            if (m.Unfurled is { } u)
            {
                var ur = RaceTree.HitRadius(u, reference);
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    unfurled radius {ur:0.00} (reach {u:0.0000} at {m.UnfurledAt}) stored {(hit.UnfurledRadius is { } s ? s.ToString("0.00", CultureInfo.InvariantCulture) : "none")}"));
                if (hit.UnfurledRadius is not { } su || Math.Abs(su - ur) > 1e-9)
                    fails.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: stored hit.unfurled.radius {(hit.UnfurledRadius?.ToString("0.00", CultureInfo.InvariantCulture) ?? "none")}, the spread wings give {ur:0.00} (reach {u:0.0000})"));
            }
            if (b.RestLeg is not { } stored) { fails.Add($"{name} stores no restLeg (D108)"); continue; }
            foreach (var (side, leg) in new[] { ("R", m.LegR), ("L", m.LegL) })
            {
                var worst = new[]
                {
                    Math.Abs(leg.HipFwdDeg - stored.HipFwdDeg), Math.Abs(leg.HipOutDeg - stored.HipOutDeg),
                    Math.Abs(leg.KneeFwdDeg - stored.KneeFwdDeg), Math.Abs(leg.KneeOutDeg - stored.KneeOutDeg),
                }.Max();
                if (!(worst <= RestLegTolDeg))
                    fails.Add(string.Create(CultureInfo.InvariantCulture,
                        $"{name} leg.{side}: stored restLeg hip [{stored.HipFwdDeg:0.00}, {stored.HipOutDeg:0.00}] knee [{stored.KneeFwdDeg:0.00}, {stored.KneeOutDeg:0.00}], the rig rests at hip [{leg.HipFwdDeg:0.00}, {leg.HipOutDeg:0.00}] knee [{leg.KneeFwdDeg:0.00}, {leg.KneeOutDeg:0.00}] ({worst:0.00} deg off)"));
            }
        }
        return fails;
    }

    // ---- T41's shipped half (the wings stand and spread) -----------------------------------------------------------

    /// <summary>One winged race build as T41 measures it (tiles; spans are the wings' lateral extent, z max - z min).</summary>
    internal sealed record WingRow(string Race, string Build, double Crown, double WingApex, double RestReach, double Cap,
                                   double RestSpan, double SpreadSpan, double NameplateApex, double BodyApexBind, double WingApexBind,
                                   IReadOnlyList<string> Contacts)
    {
        public override string ToString() => FormattableString.Invariant(
            $"{Race} {Build}: wing apex {WingApex:0.0000} over the crown {Crown:0.0000} by {WingApex - Crown:+0.0000;-0.0000} (floor {ApexOverCrown}); rest reach {RestReach:0.0000} (cap {Cap:0.000}); span rest {RestSpan:0.0000} spread {SpreadSpan:0.0000} (x{SpreadSpan / RestSpan:0.00}, floor x{SpanRatio}); nameplate apex {NameplateApex:0.0000} (body {BodyApexBind:0.0000}, wings {WingApexBind:0.0000}, bind); contacts {Contacts.Count}");
    }

    /// <summary>
    /// T41's shipped rows for one winged race build (spec 11.2 T41), on the BARE body at the splay T39 uses: the wing
    /// apex over the crown at rest (both placed by BodyLocal, the drawn heights); the wings' rest reach against the race's
    /// exempt cap (exemptCap x its stored hit.radius / the player's hit radius, spec 9.4); the wings' lateral span at
    /// spread 1 against spread 0; and, at spread 0 and 1 in every hard pose (rest, walk8, run8), every contact between
    /// the two blades, the two tails, and any wing part and the torso, an arm or a hand: a vertex of one inside the other,
    /// both ways (RaceRigid.Depth over posed triangle sets, the generalised winding number confirming every inside, so an
    /// open region set reads right). A wing part is a base part riding a Wing-role bone; it is grouped by its bone
    /// (wing.R, wing.L, wingtail.R, wingtail.L), and the body regions leave every anatomy part out (the assembler files a
    /// wing vertex under the torso's region by its joint, spec 5.5 revision 3, so a region by kind alone would hold the
    /// wings themselves). The nameplate's apex is the ASSEMBLED Rest.ApexY (bind space, D68), compared with the bind
    /// apex of the body's non-wing vertices.
    /// </summary>
    public static WingRow Wings(PeopleWorld w, string race, string build)
    {
        var head = HeadOf(w, race);
        var (splay, _) = WidestSplay(w, race);
        var f = w.Assemble(Bare(w, race, build, head, splay), 0);
        var b = f.Base;
        var lod0 = b.Lod(0);
        var parts = f.BaseParts;
        var anatomy = RaceFeatures.AnatomyParts(f);
        var wingParts = WingParts(b.Recipe);
        var boneOf = b.Recipe.Parts.Where(p => wingParts.Contains(p.Id))
                      .ToDictionary(p => p.Id, p => BodyRules.TryParseJoint(p.Rides!, out var bone, out _) ? bone : "", StringComparer.Ordinal);
        bool IsWing(int v) => wingParts.Contains(parts[v]);
        bool IsBody(int v) => !IsWing(v) && !anatomy.Contains(parts[v]);
        var wingVerts = Enumerable.Range(0, parts.Length).Where(IsWing).ToArray();
        Assert.True(wingVerts.Length > 0, $"{w.Name}: {race} {build} has no wing vertex to measure");

        var (skin0, local0) = RestWithLocal(w, race, build, head, splay, 0f);
        var (p0, _) = CpuSkin.Apply(lod0, skin0);
        var (skin1, _) = RestWithLocal(w, race, build, head, splay, 1f);
        var (p1, _) = CpuSkin.Apply(lod0, skin1);
        var crown = Enumerable.Range(0, p0.Length).Where(IsBody).Max(v => (local0 * p0[v]).Y);
        var wingApex = wingVerts.Max(v => (local0 * p0[v]).Y);
        var reach = wingVerts.Max(v => Math.Sqrt(p0[v].X * p0[v].X + p0[v].Z * p0[v].Z));
        double Span(Vector3[] p) => wingVerts.Max(v => p[v].Z) - wingVerts.Min(v => p[v].Z);
        var e = w.Kit.Envelope;
        var cap = e.ExemptCap * RaceTree.HitOf(w.Kit, race, build).Radius / e.HitRadius;

        // The nameplate's apex (D68): the assembled rest, in bind space, against the bind apex with and without the wings.
        var bind = f.Arrays.Positions;
        var bodyApex = Enumerable.Range(0, bind.Length).Where(v => !IsWing(f.Sources.Vertex[v])).Max(v => bind[v].Y);
        var wingApexBind = Enumerable.Range(0, bind.Length).Where(v => IsWing(f.Sources.Vertex[v])).Max(v => bind[v].Y);

        // Contacts, both spreads, every hard pose.
        var kinds = b.Kinds[0]!;
        var tris = lod0.IndicesCcw.Concat(lod0.FlameIndicesCcw).ToArray();
        int[] TrisOf(Func<int, bool> keep)
        {
            var list = new List<int>();
            for (var t = 0; t + 2 < tris.Length; t += 3)
                if (keep(tris[t]) && keep(tris[t + 1]) && keep(tris[t + 2])) list.AddRange(new[] { tris[t], tris[t + 1], tris[t + 2] });
            return list.ToArray();
        }
        var groups = wingParts.Select(id => boneOf[id]).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)
                              .ToDictionary(bone => bone, bone => TrisOf(v => IsWing(v) && boneOf[parts[v]] == bone), StringComparer.Ordinal);
        var regions = new (string Name, PeopleVertexKind Kind, int Side)[]
        {
            ("torso", PeopleVertexKind.Torso, 0), ("arm.R", PeopleVertexKind.Arm, 1), ("arm.L", PeopleVertexKind.Arm, -1),
            ("hand.R", PeopleVertexKind.Hand, 1), ("hand.L", PeopleVertexKind.Hand, -1),
        }.Select(r => (r.Name, Tris: TrisOf(v => IsBody(v) && kinds[v] == (byte)r.Kind && (r.Side == 0 || Math.Sign(lod0.Positions[v].Z) == r.Side)))).ToArray();
        var pairs = new List<(string A, int[] TA, string B, int[] TB)>();
        foreach (var (bone, t) in groups)
        {
            if (bone.EndsWith(".R", StringComparison.Ordinal) && groups.TryGetValue(bone[..^1] + "L", out var twin)) pairs.Add((bone, t, bone[..^1] + "L", twin));
            foreach (var (name, rt) in regions) pairs.Add((bone, t, name, rt));
        }
        var contacts = new List<string>();
        var unit = f.Unit;
        foreach (var spread in new[] { 0f, 1f })
            foreach (var pose in w.HardPoses(race, build, head, (float)splay, 0f, 0f, spread))
            {
                var (pp, nn) = CpuSkin.Apply(lod0, pose.Skin);
                foreach (var (a, ta, bb, tb) in pairs)
                {
                    if (ta.Length == 0 || tb.Length == 0) continue;
                    var bvhA = new TriBvh(pp, nn, ta);
                    var bvhB = new TriBvh(pp, nn, tb);
                    if (!bvhA.BoxesOverlap(bvhB, 0f)) continue;
                    var depth = Math.Max(RaceRigid.Depth(ta.Distinct().Select(v => pp[v]), bvhB, unit), RaceRigid.Depth(tb.Distinct().Select(v => pp[v]), bvhA, unit));
                    if (depth > 0)
                        contacts.Add(FormattableString.Invariant($"{race} {build} spread {spread:0} {pose.Name}: {a} and {bb} meet, {depth:0.0000} plan units deep"));
                }
            }
        return new WingRow(race, build, crown, wingApex, reach, cap, Span(p0), Span(p1), f.Arrays.Rest.ApexY, bodyApex, wingApexBind, contacts);
    }

    /// <summary>T41's verdict on one row: every failing clause, one line each.</summary>
    public static IEnumerable<string> WingFails(WingRow r)
    {
        if (!(r.WingApex - r.Crown >= ApexOverCrown))
            yield return FormattableString.Invariant($"{r.Race} {r.Build}: the wing apex stands {r.WingApex - r.Crown:0.0000} over the crown, under {ApexOverCrown}");
        if (!(r.RestReach <= r.Cap))
            yield return FormattableString.Invariant($"{r.Race} {r.Build}: the wings' rest reach {r.RestReach:0.0000} is past the race's exempt cap {r.Cap:0.000}");
        if (!(r.SpreadSpan >= SpanRatio * r.RestSpan))
            yield return FormattableString.Invariant($"{r.Race} {r.Build}: the spread span {r.SpreadSpan:0.0000} is under {SpanRatio} x the rest span {r.RestSpan:0.0000}");
        if (!(Math.Abs(r.NameplateApex - r.BodyApexBind) <= 1e-4))
            yield return FormattableString.Invariant($"{r.Race} {r.Build}: the nameplate's apex {r.NameplateApex:0.0000} is not the body's {r.BodyApexBind:0.0000} (wings {r.WingApexBind:0.0000}): the wings lift the name (D68)");
        foreach (var c in r.Contacts) yield return c;
    }

    /// <summary>Fact 100: the sim's player hurtbox radius, read as TEXT from a CombatWorld.cs source (the file is
    /// engine-bound and linked into no test project), or null when the declaration is not there.</summary>
    public static double? PlayerHurtboxRadius(string combatWorldText)
    {
        var m = Regex.Match(combatWorldText, @"\bconst\s+double\s+PlayerHurtboxRadius\s*=\s*([0-9]+(?:\.[0-9]+)?)\s*;");
        return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>The kit's player build (D92, D107: Planoman at its envelope.playerBuilds), whose radius is pinned.</summary>
    public static string PlayerBuild(KitCatalog kit) => (kit.Envelope.PlayerBuilds ?? Array.Empty<string>()).Single();

    /// <summary>
    /// The pin (D95, fact 100): the stored radius of the kit's player build is exactly 0.40, and the sim's
    /// PlayerHurtboxRadius, read as text from <paramref name="combatWorldText"/>, is the same number. One line per
    /// failure.
    /// </summary>
    public static IEnumerable<string> PinFails(KitCatalog kit, string combatWorldText)
    {
        var build = PlayerBuild(kit);
        var stored = RaceTree.HitOf(kit, KitCatalog.Planoman, build).Radius;
        var sim = PlayerHurtboxRadius(combatWorldText);
        if (stored != 0.40)
            yield return FormattableString.Invariant($"the player's build ({build}) stores hit.radius {stored:0.00}, not 0.40 (D95)");
        if (sim is null)
            yield return "CombatWorld.cs declares no 'const double PlayerHurtboxRadius = <number>;' (fact 100)";
        else if (sim.Value != stored)
            yield return FormattableString.Invariant($"the sim's PlayerHurtboxRadius {sim.Value} is not the player's stored hit.radius {stored:0.00} (fact 100)");
    }
}

public class RaceHitTests
{
    private readonly ITestOutputHelper _out;

    public RaceHitTests(ITestOutputHelper output) => _out = output;

    private static PeopleWorld Shipped => PeopleWorld.Shipped.Value;

    private static string CombatWorldPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "CombatWorld.cs");

    // ==================================================================================================================
    // The toy-race kit's honest numbers: what T39 measured on S1a's fixture kit (S8b, scratchpad/w16/S8b/probe1.log),
    // typed. The kit's root body is revision 2's (its Planoman), its race "toy" a postured, winged, clawed body; neither
    // moves when the shipped kit is tuned, so these numbers move only if the mesher, the solver or the fixture file does,
    // and then this file is re-measured on purpose, never edited to pass.
    // ==================================================================================================================

    private static readonly (string Build, double Radius, double Height)[] ToyPlanoman =
        { ("slim", 0.38, 1.60), ("standard", 0.40, 1.68), ("broad", 0.44, 1.74) };

    /// <summary>restLeg of every toy-kit Planoman build: hip [fwd, out], knee [fwd, out] (measured 10.34, 4.04, -21.85, -9.02).</summary>
    private static readonly double[] ToyPlanomanLeg = { 10.34, 4.04, -21.85, -9.02 };

    private static readonly (string Build, double Radius, double Height, double Unfurled)[] ToyRace =
        { ("slim", 0.44, 1.56, 0.68), ("standard", 0.48, 1.62, 0.70), ("broad", 0.50, 1.67, 0.72) };

    /// <summary>restLeg of every toy build (measured 10.81, 4.19, -23.82, -9.88).</summary>
    private static readonly double[] ToyRaceLeg = { 10.81, 4.19, -23.82, -9.88 };

    private static JsonObject RestLeg(double[] v) => new() { ["hip"] = new JsonArray(v[0], v[1]), ["knee"] = new JsonArray(v[2], v[3]) };

    /// <summary>The toy kit with every stored hit and restLeg replaced by the typed honest numbers.</summary>
    internal static void Honest(JsonObject j)
    {
        foreach (var (build, radius, height) in ToyPlanoman)
        {
            var b = j["builds"]![build]!.AsObject();
            b["hit"] = new JsonObject { ["radius"] = radius, ["height"] = height };
            b["restLeg"] = RestLeg(ToyPlanomanLeg);
        }
        foreach (var (build, radius, height, unfurled) in ToyRace)
        {
            var b = j["races"]!["toy"]!["builds"]![build]!.AsObject();
            b["hit"] = new JsonObject { ["radius"] = radius, ["height"] = height, ["unfurled"] = new JsonObject { ["radius"] = unfurled } };
            b["restLeg"] = RestLeg(ToyRaceLeg);
        }
    }

    private static JsonObject ToyBuild(JsonObject j, string build) => j["races"]!["toy"]!["builds"]![build]!.AsObject();

    /// <summary>A crest that reaches past the body: one more spine on toy.crest.spined (the default crest), running out
    /// sideways to z 0.36 plan units (0.51 tiles at the standard fit), so a reach that counted it would store a larger
    /// radius. A feature piece: it changes no base body, so the honest numbers still hold.</summary>
    private static void WideCrest(JsonObject j)
        => PeopleWorld.PieceJson(j, "toy.crest.spined")["parts"]!.AsArray().Add(JsonNode.Parse(
            """{ "kind": "loft", "ctrl": [[0.0, 1.14, 0], [-0.02, 1.16, 0.36]], "prof": [[0, 0.016, 0.016], [1, 0.0015, 0.0015]], "caps": ["round", "point"], "rides": "head.0", "lod2": true }"""));

    private void Print(IEnumerable<string> fails, string what)
    {
        var list = fails.ToList();
        _out.WriteLine($"{what}: {list.Count} failing row(s)");
        foreach (var f in list) _out.WriteLine("    " + f);
    }

    // ==================================================================================================================
    // Shipped kit: Planoman (KitTuningSkip: W2c re-measures and re-stores), the races and T41 (RaceTuningSkip: W2e)
    // ==================================================================================================================

    /// <summary>T39's Planoman rows on the shipped kit: G's three builds (S7a measured and stored them; W2c re-measures).</summary>
    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void PlanomanHitsMirrorTheBody()
    {
        var fails = RaceHit.Check(Shipped, new[] { KitCatalog.Planoman }, _out);
        Print(fails, "shipped Planoman");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>T39's race rows on the shipped kit: every build of the four races (S7b stores them; W2e re-measures).</summary>
    [Fact(Skip = PeopleTestGates.RaceTuningSkip)]
    public void EveryRaceHitMirrorsItsBody()
    {
        var w = Shipped;
        var races = w.Races.Where(r => r != KitCatalog.Planoman).ToArray();
        Assert.True(races.Length == 4, $"the shipped kit holds {races.Length} races besides Planoman: {string.Join(", ", races)}");
        var fails = RaceHit.Check(w, races, _out);
        Print(fails, "shipped races");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>T41's shipped half: every build of every winged race (the Solteria).</summary>
    [Fact(Skip = PeopleTestGates.RaceTuningSkip)]
    public void TheSolteriaWingsStandAndSpread()
    {
        var w = Shipped;
        var winged = w.Races.Where(w.Winged).ToArray();
        Assert.Contains("solteria", winged);
        var fails = new List<string>();
        foreach (var race in winged)
            foreach (var build in RaceTree.BuildsOf(w.Kit, race).Keys)
            {
                var row = RaceHit.Wings(w, race, build);
                _out.WriteLine(row.ToString());
                fails.AddRange(RaceHit.WingFails(row));
            }
        Print(fails, "shipped wings");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    // ==================================================================================================================
    // Unskipped: the pin and the recipes' hurtbox (no tuning moves them)
    // ==================================================================================================================

    /// <summary>
    /// The pin (D95, fact 100): the shipped player build stores exactly 0.40 and CombatWorld.cs declares the same
    /// PlayerHurtboxRadius. Its fixture, a scratch copy of the file's text with 0.45, must fail.
    /// </summary>
    [Fact]
    public void ThePlayerBuildIsPinnedToTheSimsHurtbox()
    {
        Assert.True(File.Exists(CombatWorldPath), $"no CombatWorld.cs at {CombatWorldPath}");
        var text = File.ReadAllText(CombatWorldPath);
        var kit = Shipped.Kit;
        _out.WriteLine(FormattableString.Invariant($"player build {RaceHit.PlayerBuild(kit)}: stored {RaceTree.HitOf(kit, KitCatalog.Planoman, RaceHit.PlayerBuild(kit)).Radius:0.00}, CombatWorld.cs {RaceHit.PlayerHurtboxRadius(text)}"));
        var shipped = RaceHit.PinFails(kit, text).ToList();
        Assert.True(shipped.Count == 0, string.Join("\n", shipped));

        var scratch = Regex.Replace(text, @"(\bconst\s+double\s+PlayerHurtboxRadius\s*=\s*)0\.4\s*;", "${1}0.45;");
        Assert.NotEqual(text, scratch);
        var red = RaceHit.PinFails(kit, scratch).ToList();
        Print(red, "fixture, PlayerHurtboxRadius 0.45");
        Assert.Contains(red, l => l.Contains("0.45", StringComparison.Ordinal));
    }

    /// <summary>
    /// CI C26: every people recipe's HurtboxRadius stays 0.4 (it is in the recipe hash, so a race that set its own would
    /// re-key every cache, and the sim reads none of them): every base body of every race, build and head of the shipped
    /// and the toy kit, and every piece of a race look (its features, its always-worn mount, a worn family).
    /// </summary>
    [Fact]
    public void EveryPeopleRecipeKeepsTheSimsHurtboxRadius()
    {
        var bad = new List<string>();
        foreach (var w in new[] { Shipped, PeopleWorld.Toy.Value })
            foreach (var race in w.Races)
                foreach (var build in RaceTree.BuildsOf(w.Kit, race).Keys)
                {
                    foreach (var head in RaceTree.HeadsOf(w.Kit, race))
                    {
                        var r = w.People.BaseRecipe(race, build, head);
                        if (r.HurtboxRadius != 0.4f) bad.Add($"{w.Name}: {r.EnemyId} HurtboxRadius {r.HurtboxRadius}");
                    }
                    var look = w.WearRace(race, build, new[] { new Outfit("chestplate", "padded", 2) });
                    foreach (var p in look.Pieces)
                    {
                        var r = w.PieceRecipe(look, p);
                        if (r.HurtboxRadius != 0.4f) bad.Add($"{w.Name}: {r.EnemyId} HurtboxRadius {r.HurtboxRadius}");
                    }
                }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // ==================================================================================================================
    // The machinery on S1a's toy-race kit (unskipped), each red fixture beside the green twin it differs from
    // ==================================================================================================================

    /// <summary>The honest twin: the typed numbers mirror the toy kit's bodies, every race and build green.</summary>
    [Fact]
    public void TheToyRaceHitsMirrorItsBody()
    {
        var w = PeopleWorld.ToyFixture("toy honest", Honest);
        var fails = RaceHit.Check(w, w.Races, _out);
        Print(fails, "honest toy");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>A stored radius 0.04 low (the toy's standard 0.48 stored as 0.44) must fail.</summary>
    [Fact]
    public void ARadiusFourHundredthsLowFails()
    {
        var w = PeopleWorld.ToyFixture("toy radius 0.04 low", j => { Honest(j); ToyBuild(j, "standard")["hit"]!["radius"] = 0.44; });
        var fails = RaceHit.Check(w, new[] { "toy" }, _out);
        Print(fails, "fixture, radius 0.04 low");
        Assert.Contains(fails, l => l.Contains("toy standard: stored hit.radius 0.44, the body gives 0.48", StringComparison.Ordinal));
        Assert.Single(fails);
    }

    /// <summary>
    /// The crest is not counted. With a crest widened past the body (WideCrest), the honest numbers still mirror the bare
    /// body (green: R_ref never sees a feature piece), and a stored radius taken over the look WITH its crest must fail.
    /// </summary>
    [Fact]
    public void TheWideCrestIsNotCountedAndACountedCrestFails()
    {
        var honest = PeopleWorld.ToyFixture("toy wide crest, honest", j => { Honest(j); WideCrest(j); });
        var green = RaceHit.Check(honest, new[] { "toy" }, _out);
        Print(green, "fixture, a wide crest, honest numbers");
        Assert.True(green.Count == 0, string.Join("\n", green));

        var reference = RaceHit.Measure(honest, KitCatalog.Planoman, "standard").RRef;
        var counted = RaceHit.Measure(honest, "toy", "standard", countFeatures: true);
        var countedRadius = RaceTree.HitRadius(counted.RRef, reference);
        _out.WriteLine(FormattableString.Invariant($"the reach WITH the crest: {counted.RRef:0.0000} at {counted.RRefAt} -> hit {countedRadius:0.00} (honest 0.48)"));
        Assert.True(countedRadius >= 0.50, $"the widened crest does not reach past the body (counted radius {countedRadius}): the fixture shows nothing");
        var red = PeopleWorld.ToyFixture("toy wide crest, counted", j => { Honest(j); WideCrest(j); ToyBuild(j, "standard")["hit"]!["radius"] = countedRadius; });
        var fails = RaceHit.Check(red, new[] { "toy" }, _out);
        Print(fails, "fixture, a radius that counted the crest");
        Assert.Contains(fails, l => l.Contains("toy standard: stored hit.radius", StringComparison.Ordinal));
    }

    /// <summary>The broad build's hit a copy of the standard one (a race whose builds were never measured apart) must fail.</summary>
    [Fact]
    public void ABroadHitCopiedFromTheStandardOneFails()
    {
        var w = PeopleWorld.ToyFixture("toy broad hit copied", j =>
        {
            Honest(j);
            ToyBuild(j, "broad")["hit"] = ToyBuild(j, "standard")["hit"]!.DeepClone();
        });
        var fails = RaceHit.Check(w, new[] { "toy" }, _out);
        Print(fails, "fixture, broad hit = standard hit");
        Assert.Contains(fails, l => l.Contains("toy broad: stored hit.radius 0.48, the body gives 0.50", StringComparison.Ordinal));
        Assert.Contains(fails, l => l.Contains("toy broad: stored hit.height 1.62", StringComparison.Ordinal));
        Assert.Contains(fails, l => l.Contains("toy broad: stored hit.unfurled.radius 0.70", StringComparison.Ordinal));
    }

    /// <summary>A restLeg 2 degrees off (the standard build's hip forward angle) must fail, on both legs.</summary>
    [Fact]
    public void ARestLegTwoDegreesOffFails()
    {
        var w = PeopleWorld.ToyFixture("toy restLeg 2 deg off", j =>
        {
            Honest(j);
            var leg = (double[])ToyRaceLeg.Clone();
            leg[0] += 2.0;
            ToyBuild(j, "standard")["restLeg"] = RestLeg(leg);
        });
        var fails = RaceHit.Check(w, new[] { "toy" }, _out);
        Print(fails, "fixture, restLeg 2 degrees off");
        Assert.Contains(fails, l => l.Contains("toy standard leg.R: stored restLeg", StringComparison.Ordinal));
        Assert.Contains(fails, l => l.Contains("toy standard leg.L: stored restLeg", StringComparison.Ordinal));
        Assert.Equal(2, fails.Count);
    }

    // ---- T41's machinery on the toy ----------------------------------------------------------------------------------

    /// <summary>The toy's blade raised so its arch stands over the crown as the Solteria's must: its tip from y 1.30 to
    /// 1.42 plan units, which puts the standard build's wing apex 0.356 tiles over its crown (S8b's run; the toy as S1a
    /// authored it stands under T41's 0.25, so it cannot be the green twin).</summary>
    private static void RaisedArch(JsonObject j) => BladeTip(j, 1.42);

    private static void BladeTip(JsonObject j, double y)
    {
        var blade = j["races"]!["toy"]!["add"]!.AsArray().OfType<JsonObject>().Single(p => (string?)p["id"] == "wing.blade.R");
        var ctrl = blade["ctrl"]!.AsArray();
        ctrl[^1] = new JsonArray(-0.06, y, 0.03);
    }

    private List<string> ToyWings(PeopleWorld w)
    {
        var fails = new List<string>();
        foreach (var build in RaceTree.BuildsOf(w.Kit, "toy").Keys)
        {
            var row = RaceHit.Wings(w, "toy", build);
            _out.WriteLine(row.ToString());
            fails.AddRange(RaceHit.WingFails(row));
        }
        return fails;
    }

    /// <summary>T41's rows hold on the toy with a raised arch: apex over the crown, rest reach inside the cap, the
    /// spread's span, no blade, tail or body contact at spread 0 and 1 in rest, walk8 and run8, and a nameplate the
    /// wings do not lift.</summary>
    [Fact]
    public void TheToyWingsStandAndSpread()
    {
        var fails = ToyWings(PeopleWorld.ToyFixture("toy raised arch", j => { Honest(j); RaisedArch(j); }));
        Print(fails, "toy, raised arch");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>A fixture arch whose tips sit below the head apex (the blade's tip at y 1.10 plan units) must fail the
    /// apex row, and only it.</summary>
    [Fact]
    public void AnArchBelowTheCrownFails()
    {
        var fails = ToyWings(PeopleWorld.ToyFixture("toy low arch", j => { Honest(j); BladeTip(j, 1.10); }));
        Print(fails, "fixture, the arch below the crown");
        Assert.Contains(fails, l => l.Contains("the wing apex stands", StringComparison.Ordinal));
    }
}
