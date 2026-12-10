using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T6 as amended (spec 11.4.4 and 5722; the fold-in's VS3w: "T6 is typed"; H4): weapon distinctness BY GEOMETRY on the
/// COMPOSED path, every class of weapon-parts-*.json measured on its own built held mesh. It needs every class, so it
/// carries <c>Held=Gate</c> and runs at the held phase gate (G4, after H9a and H9b type the other classes); a sandbox's
/// filter <c>Held!=Gate</c> skips it.
///
/// THE MEASURES (spec 5521): from each class's standard form at T1, style 0, grip span one: its LENGTH (the extent along
/// +X, pommel or butt to tip; the bow's along +Y, its limb span, spec 3.3), its WIDTH (the greatest extent across that
/// axis) and its HEAD-MASS fraction (the share of its mesh area whose triangles' centres lie in the outer 25% of the
/// length). The ladder lengths and the main ladder's order are spec 3.9.10.1's, typed here once.
/// </summary>
public sealed class WeaponModelsTests(ITestOutputHelper output)
{
    /// <summary>The length ladder (D11 amended; spec 1754): each class's standard form at T1, grip span one, within 3%.
    /// The bow's is its limb span.</summary>
    public static readonly IReadOnlyDictionary<string, double> Ladder = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        ["dagger"] = 0.43, ["sword_1h"] = 0.95, ["axe"] = 0.80, ["mace"] = 0.75, ["sword_2h"] = 1.50,
        ["hammer_2h"] = 1.35, ["staff"] = 1.75, ["spear"] = 2.10, ["bow"] = 1.30,
    };

    /// <summary>The main ladder (dagger, sword, greatsword, spear): each step at least <see cref="StepMin"/> times the last.</summary>
    public static readonly IReadOnlyList<string> MainLadder = ["dagger", "sword_1h", "sword_2h", "spear"];

    public const double LadderTolerance = 0.03, StepMin = 1.30, DistinctMin = 0.30, FormTolerance = 0.03, FormBand = 0.12;

    /// <summary>The slack on a class's own T1 to T4 length law (spec 6554: "follows length[t] (at most 1.06)"), fixed
    /// before measuring (rv-S2.H4 finding 3): the measured ratio L(t) / L(1) of the standard form may exceed the shared
    /// row's <c>length[t]</c> by at most this, a mesh's rounding (its tip and cap stations), never a growth.</summary>
    public const double OwnLengthSlack = 0.003;

    /// <summary>The tier pairs the class-ladder ratio is measured at (spec 6554, MB amendment: "measured at T1 and again
    /// at T4"), plus spec 3.9.10.1's worked case, the largest lower composition at T4 against the smallest upper one at
    /// T1 (the table's longsword T4 against greatsword T1), the strictest of the three. (lower tier, upper tier).</summary>
    public static readonly IReadOnlyList<(int Lower, int Upper)> LadderTierPairs = [(1, 1), (4, 4), (4, 1)];

    /// <summary>One built composition's length (class, form, grip span, tier): the ladder steps compare the largest of
    /// a class against the smallest of the next (spec 3.9.10.1).</summary>
    public sealed record Composition(string Class, string Form, string Grip, int Tier, double Length);

    /// <summary>One class's three measures.</summary>
    public sealed record Measure(string Class, double Length, double Width, double HeadMass);

    /// <summary>The measures of a built held mesh (LOD0), along +X, or +Y for a class whose length axis is its span.</summary>
    public static Measure MeasureOf(string cls, BodyArrays a, bool alongY)
    {
        var p = a.Positions;
        float L(Vector3 v) => alongY ? v.Y : v.X;
        var lo = p.Min(L);
        var hi = p.Max(L);
        var length = hi - lo;
        double Across(Func<Vector3, float> f) => p.Max(f) - p.Min(f);
        var width = Math.Max(alongY ? Across(v => v.X) : Across(v => v.Y), Across(v => v.Z));
        double total = 0, head = 0;
        var ix = a.IndicesCcw;
        for (var t = 0; t + 2 < ix.Length; t += 3)
        {
            var (x, y, z) = (p[ix[t]], p[ix[t + 1]], p[ix[t + 2]]);
            var area = 0.5 * (y - x).Cross(z - x).Length();
            total += area;
            if ((L(x) + L(y) + L(z)) / 3 >= hi - 0.25 * length) head += area;
        }
        return new Measure(cls, length, width, total > 0 ? head / total : 0);
    }

    /// <summary>
    /// T6's rules over a set of measures (and the forms' lengths), each failure one line: every length within
    /// <see cref="LadderTolerance"/> of its ladder entry; every pair of classes differing by at least
    /// <see cref="DistinctMin"/> in one measure; among the melee classes (the bow excluded) the dagger the shortest, the
    /// hammer_2h the widest and the spear the longest; each main-ladder step at least <see cref="StepMin"/>; every form's
    /// length within <see cref="FormTolerance"/> of its class's standard length x its factor, and its factor within
    /// <see cref="FormBand"/> of 1. A class or ladder entry missing from the other side is a failure too (the nine modelled
    /// classes are the spec's; a class with no ladder entry has no length to keep).
    /// </summary>
    public static List<string> Problems(IReadOnlyList<Measure> classes, IReadOnlyList<(string Class, string Form, double Factor, double Length)> forms)
    {
        var e = new List<string>();
        var by = classes.ToDictionary(m => m.Class, StringComparer.Ordinal);
        foreach (var (cls, want) in Ladder)
        {
            if (!by.TryGetValue(cls, out var m)) { e.Add($"{cls}: no class row composes (the ladder names it)"); continue; }
            if (Math.Abs(m.Length / want - 1) > LadderTolerance)
                e.Add(string.Create(CultureInfo.InvariantCulture, $"{cls}: length {m.Length:0.000} is {m.Length / want:0.000} x its ladder {want:0.00} (within {LadderTolerance:P0})"));
        }
        foreach (var m in classes.Where(m => !Ladder.ContainsKey(m.Class))) e.Add($"{m.Class}: a class with no ladder entry");
        static double Rel(double a, double b) => Math.Abs(a - b) / Math.Max(1e-9, Math.Max(a, b));
        for (var i = 0; i < classes.Count; i++)
            for (var j = i + 1; j < classes.Count; j++)
            {
                var (a, b) = (classes[i], classes[j]);
                if (Rel(a.Length, b.Length) < DistinctMin && Rel(a.Width, b.Width) < DistinctMin && Rel(a.HeadMass, b.HeadMass) < DistinctMin)
                    e.Add(string.Create(CultureInfo.InvariantCulture,
                        $"{a.Class} and {b.Class} differ by under {DistinctMin:P0} in length ({Rel(a.Length, b.Length):P0}), width ({Rel(a.Width, b.Width):P0}) and head mass ({Rel(a.HeadMass, b.HeadMass):P0})"));
            }
        var melee = classes.Where(m => m.Class != "bow").ToList();
        if (melee.Count > 0)
        {
            if (by.ContainsKey("dagger") && melee.MinBy(m => m.Length)!.Class != "dagger") e.Add("the dagger is not the shortest melee class");
            if (by.ContainsKey("hammer_2h") && melee.MaxBy(m => m.Width)!.Class != "hammer_2h") e.Add("the hammer_2h is not the widest melee class");
            if (by.ContainsKey("spear") && melee.MaxBy(m => m.Length)!.Class != "spear") e.Add("the spear is not the longest melee class");
        }
        for (var k = 1; k < MainLadder.Count; k++)
            if (by.TryGetValue(MainLadder[k - 1], out var a) && by.TryGetValue(MainLadder[k], out var b) && b.Length / a.Length < StepMin)
                e.Add(string.Create(CultureInfo.InvariantCulture, $"{b.Class} is {b.Length / a.Length:0.00} x {a.Class}, under the main ladder's {StepMin:0.00}"));
        foreach (var f in forms)
        {
            if (Math.Abs(f.Factor - 1) > FormBand) e.Add(string.Create(CultureInfo.InvariantCulture, $"{f.Class}/{f.Form}: factor {f.Factor:0.00} outside 1 +- {FormBand:0.00}"));
            if (by.TryGetValue(f.Class, out var c) && Math.Abs(f.Length / (c.Length * f.Factor) - 1) > FormTolerance)
                e.Add(string.Create(CultureInfo.InvariantCulture, $"{f.Class}/{f.Form}: length {f.Length:0.000} is {f.Length / (c.Length * f.Factor):0.000} x its factor's {c.Length * f.Factor:0.000}"));
        }
        return e;
    }

    /// <summary>
    /// The class-ladder ratio (spec 6554, MB amendment; spec 3.9.10.1's table; rv-S2.H4 finding 3): for each main-ladder
    /// step and each of <see cref="LadderTierPairs"/>, the SMALLEST composition of the upper class at its tier over the
    /// LARGEST of the lower class at its tier is at least <see cref="StepMin"/>. Every form and grip span a class builds
    /// is a composition. A class of the ladder with no composition at a tier is a failure (nothing to hold the step).
    /// </summary>
    public static List<string> LadderStepProblems(IReadOnlyList<Composition> comps)
    {
        var e = new List<string>();
        for (var k = 1; k < MainLadder.Count; k++)
            foreach (var (tl, tu) in LadderTierPairs)
            {
                var lower = comps.Where(c => c.Class == MainLadder[k - 1] && c.Tier == tl).ToList();
                var upper = comps.Where(c => c.Class == MainLadder[k] && c.Tier == tu).ToList();
                if (lower.Count == 0 || upper.Count == 0)
                {
                    e.Add($"{MainLadder[k - 1]} T{tl} -> {MainLadder[k]} T{tu}: no composition of {(lower.Count == 0 ? MainLadder[k - 1] : MainLadder[k])} to measure the step");
                    continue;
                }
                var big = lower.MaxBy(c => c.Length)!;
                var small = upper.MinBy(c => c.Length)!;
                if (small.Length / big.Length < StepMin)
                    e.Add(string.Create(CultureInfo.InvariantCulture,
                        $"{small.Class}/{small.Form} grip {small.Grip} T{tu} ({small.Length:0.000}) is {small.Length / big.Length:0.00} x {big.Class}/{big.Form} grip {big.Grip} T{tl} ({big.Length:0.000}), under the class ladder's {StepMin:0.00}"));
            }
        return e;
    }

    /// <summary>
    /// A class's own T1 to T4 length (spec 6554: "a class's own T1 to T4 length follows length[t] (at most 1.06)"; rv-S2.H4
    /// finding 3): at each tier t, the standard form's length over its T1 length is at most the shared row's
    /// <paramref name="lengthAt"/>(t) plus <see cref="OwnLengthSlack"/>. Tier lengthens the business end only, so the
    /// whole item grows by less than the row; more would be bulk (D120, D134).
    /// </summary>
    public static List<string> OwnLengthProblems(IReadOnlyList<Composition> standard, Func<int, double> lengthAt)
    {
        var e = new List<string>();
        foreach (var g in standard.GroupBy(c => (c.Class, c.Form, c.Grip)))
        {
            if (g.FirstOrDefault(c => c.Tier == 1) is not { } t1) { e.Add($"{g.Key.Class}/{g.Key.Form}: no T1 length to follow"); continue; }
            foreach (var c in g.Where(c => c.Tier > 1))
                if (c.Length / t1.Length > lengthAt(c.Tier) + OwnLengthSlack)
                    e.Add(string.Create(CultureInfo.InvariantCulture,
                        $"{c.Class}/{c.Form} grip {c.Grip}: T{c.Tier} is {c.Length / t1.Length:0.0000} x its T1, past length[{c.Tier}] {lengthAt(c.Tier):0.00} (+{OwnLengthSlack})"));
        }
        return e;
    }

    /// <summary>The grip spans a class composes at (D141; HeldGrammar.GripSpanOf): a two-hand class only two, a one-hand
    /// class with a two-hand mode (the versatile longsword) both, else one.</summary>
    private static IReadOnlyList<string> GripsOf(HeldClassRow cls)
        => cls.Hands == 2 ? [HeldGrammar.GripSpanTwo] : cls.TwoHand is not null ? HeldGrammar.GripSpans : [HeldGrammar.GripSpanOne];

    /// <summary>The built LOD0 of a class at a form, a grip span (one by default) and a tier (T1 by default), style 0,
    /// steel (a bow's wood is its class's surfaces' own; the material changes no length).</summary>
    private static BodyArrays Built(WeaponModelsCatalog w, string cls, string form, string grip = HeldGrammar.GripSpanOne, int tier = 1)
    {
        var key = new HeldKey(cls, form, grip, tier, "", "", "steel", 0, false);
        var spec = HeldGrammar.Compose(key, w, HeldBuildKit.Details, Env.Rows, HeldBuildKit.Palette);
        return HeldBuilder.Build(spec, w, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted).Lod0.Core;
    }

    /// <summary>
    /// Request H4-6 / H9b-5 / G4-1 / G4-2 (the T6 bundle, routed to MOD-H by the delta): the classes T6's ladder, its
    /// comparisons (distinctness, shortest/widest/longest) and its "no ladder entry" line judge. A WEAPON of
    /// <see cref="Ladder"/>'s own words - a class with <c>Hands</c> on a chassis other than board, station, vessel or
    /// device, and not a tool route (gear-looks.json's <c>toolSubtypes</c>: pickaxe, axe_tool, sickle, fishing_rod). A
    /// shield, a placed station, a vessel or a tool has its own rules (its own length against the tier row,
    /// <see cref="OwnLengthProblems"/>, which every class still passes through unfiltered) and is never held to a
    /// weapon's length ladder or distinctness band: H9b-5's own words, "T6 a weapons rule". Before this filter, the
    /// buckler, kite, tower, fishing_rod, flask, forge, refinery, alchemy_table, engineering_bench, altar and turret
    /// each printed "a class with no ladder entry" (0 of them is a defect; none is meant to have one), and the
    /// pickaxe/axe_tool/sickle muddied the dagger-shortest and hammer_2h-widest reads with no row broken.
    /// </summary>
    private static bool IsWeaponLadderClass(WeaponPartsFile file, HeldClassRow cls, IReadOnlyCollection<string> toolIds)
        => file.Chassis is not ("board" or "station" or "vessel" or "device") && !toolIds.Contains(cls.Id);

    /// <summary>T6 (amended): the shipped classes, every one of the ladder's nine, measured and judged; the fixture that
    /// must fail (a pike form at x1.25) is judged by the same rules.</summary>
    [Fact]
    [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)]
    public void TenClassesAreDistinct()
    {
        var w = HeldBuildKit.Weapons;
        var parts = w.Parts!;
        var toolIds = HeldBuildKit.Set.Gear.ToolSubtypes.Values.ToHashSet(StringComparer.Ordinal);
        var classes = new List<Measure>();
        var weaponClasses = new List<Measure>();
        var forms = new List<(string, string, double, double)>();
        var weaponForms = new List<(string, string, double, double)>();
        foreach (var file in parts.Files)
            foreach (var cls in file.Classes)
            {
                // The bow's length axis is its limb span (spec 3.3): a limbed class is measured along +Y.
                var alongY = file.Chassis == "limbed";
                var m = MeasureOf(cls.Id, Built(w, cls.Id, cls.Standard), alongY);
                classes.Add(m);
                var isWeapon = IsWeaponLadderClass(file, cls, toolIds);
                if (isWeapon) weaponClasses.Add(m);
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[t6] {cls.Id}/{cls.Standard}: length {m.Length:0.000} width {m.Width:0.000} head {m.HeadMass:0.000}"));
                foreach (var f in file.Forms.Where(f => f.Class == cls.Id && f.Id != cls.Standard))
                {
                    var fm = MeasureOf(cls.Id, Built(w, cls.Id, f.Id), alongY);
                    forms.Add((cls.Id, f.Id, f.Factor, fm.Length));
                    if (isWeapon) weaponForms.Add((cls.Id, f.Id, f.Factor, fm.Length));
                    output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[t6]   form {f.Id} x{f.Factor:0.00}: length {fm.Length:0.000}"));
                }
            }
        var problems = Problems(weaponClasses, weaponForms);
        // The MB amendment (spec 6554; rv-S2.H4 finding 3): every composition (form x grip span) at T1 and T4, the
        // class-ladder ratio between the extremes at both tiers and across them, and each class's own T1 to T4 length
        // against the shared length row.
        var comps = new List<Composition>();
        var standard = new List<Composition>();
        foreach (var file in parts.Files)
            foreach (var cls in file.Classes)
            {
                var alongY = file.Chassis == "limbed";
                foreach (var f in file.Forms.Where(f => f.Class == cls.Id))
                    foreach (var grip in GripsOf(cls))
                        foreach (var tier in new[] { 1, 4 })
                        {
                            var len = MeasureOf(cls.Id, Built(w, cls.Id, f.Id, grip, tier), alongY).Length;
                            comps.Add(new Composition(cls.Id, f.Id, grip, tier, len));
                            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[t6] composition {cls.Id}/{f.Id} grip {grip} T{tier}: length {len:0.000}"));
                        }
                foreach (var tier in new[] { 1, 2, 3, 4 })
                {
                    var len = MeasureOf(cls.Id, Built(w, cls.Id, cls.Standard, GripsOf(cls)[0], tier), alongY).Length;
                    standard.Add(new Composition(cls.Id, cls.Standard, GripsOf(cls)[0], tier, len));
                    output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"[t6] own length {cls.Id}/{cls.Standard} T{tier}: {len:0.000} (x{len / standard.First(c => c.Class == cls.Id && c.Tier == 1).Length:0.0000} of T1; length[{tier}] {TierQuality.Number("length", tier, HeldBuildKit.Details):0.00})"));
                }
            }
        problems.AddRange(LadderStepProblems(comps));
        problems.AddRange(OwnLengthProblems(standard, t => TierQuality.Number("length", t, HeldBuildKit.Details)));
        // The bow measured along +X must fail the ladder check (spec 5521's fixture): its +X extent is the grip's depth.
        if (parts.Files.FirstOrDefault(f => f.Chassis == "limbed")?.Classes.FirstOrDefault() is { } bow)
        {
            var wrong = MeasureOf(bow.Id, Built(w, bow.Id, bow.Standard), alongY: false);
            var bowLines = Problems([wrong], []);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[t6] fixture: {bow.Id} measured along +X: length {wrong.Length:0.000}"));
            if (!bowLines.Any(l => l.StartsWith(bow.Id + ": length", StringComparison.Ordinal)))
                problems.Add($"{bow.Id} measured along +X passed the ladder check (spec 5521's fixture must fail)");
        }
        else problems.Add("no limbed class composes: the bow-along-+X fixture (spec 5521) has nothing to measure");
        // THE CARRIER CAP (spec 5521 "inside its carrier's outer radius"; 5722 "at the longest composition"; 6554 "at T4")
        // is not typed here: it needs the sim's carrier radius per class (fact 32's reach rows, 0.8 + R) and the
        // third-person hold's grip point, neither of which the held catalog carries. Request H4-6 routes it (to H9a/G4),
        // and this line keeps T6 red until it is typed, so G4 cannot pass a weaker T6.
        problems.Add("the carrier cap (spec 5521/5722/6554) is not typed yet: request w19/requests/H4-6.md");
        foreach (var p in problems) output.WriteLine("[t6] " + p);
        // The fixture that must fail: a pike form at x1.25 of the spear (or of any measured class when the spear has no row).
        var host = classes.FirstOrDefault(c => c.Class == "spear") ?? classes.First();
        var pike = Problems(classes, [(host.Class, "pike", 1.25, host.Length * 1.25)]);
        Assert.Contains(pike, l => l.Contains("pike: factor 1.25", StringComparison.Ordinal));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>
    /// T6's must-fail fixtures that need no class beyond the shipped sword (spec 5521; rv-S2.H4 finding 3), run without
    /// the gate so a sandbox sees T6's rules go red: a copy of sword_1h's measures renamed <c>axe</c> must fail (the
    /// ladder and the distinctness rule), and the MB amendment's two rules must fail on their own fixtures: a ladder step
    /// whose upper class's smallest composition is under 1.30 x the lower's largest at T4, and a class whose own T4 is
    /// 1.10 x its T1 (past length[4] 1.06).
    /// </summary>
    [Fact]
    public void T6sMustFailFixturesFail()
    {
        var w = HeldBuildKit.Weapons;
        var cls = w.Parts!.Files.SelectMany(f => f.Classes).First(c => c.Id == "sword_1h");
        var sword = MeasureOf(cls.Id, Built(w, cls.Id, cls.Standard), alongY: false);
        var renamed = Problems([sword, sword with { Class = "axe" }], []);
        foreach (var l in renamed) output.WriteLine("[t6fix] renamed axe: " + l);
        Assert.Contains(renamed, l => l.StartsWith("sword_1h and axe differ by under", StringComparison.Ordinal));
        Assert.Contains(renamed, l => l.StartsWith("axe: length", StringComparison.Ordinal));

        // A ladder fixture, numbers as spec 3.9.10.1's table but the greatsword T1 at 1.20 x the longsword T4: the cross
        // pair (4, 1) must fail and the same-tier pairs must pass.
        var comps = new List<Composition>
        {
            new("dagger", "dagger", "one", 1, 0.432), new("dagger", "dagger", "one", 4, 0.449),
            new("sword_1h", "longsword", "two", 1, 1.000), new("sword_1h", "longsword", "two", 4, 1.089),
            new("sword_1h", "shortsword", "one", 1, 0.897), new("sword_1h", "shortsword", "one", 4, 0.94),
            new("sword_2h", "greatsword", "two", 1, 1.089 * 1.20), new("sword_2h", "greatsword", "two", 4, 1.45),
            new("spear", "spear", "two", 1, 2.11), new("spear", "spear", "two", 4, 2.17),
        };
        var steps = LadderStepProblems(comps);
        foreach (var l in steps) output.WriteLine("[t6fix] ladder: " + l);
        Assert.Single(steps);
        Assert.Contains("T1 (1.307) is 1.20 x sword_1h/longsword grip two T4 (1.089)", steps[0]);

        // An own-length fixture: T4 at 1.10 x T1 must fail; T4 at exactly length[4] must pass.
        double Row(int t) => TierQuality.Number("length", t, HeldBuildKit.Details);
        var grown = OwnLengthProblems([new("sword_1h", "longsword", "two", 1, 1.0), new("sword_1h", "longsword", "two", 4, 1.10)], Row);
        var follows = OwnLengthProblems([new("sword_1h", "longsword", "two", 1, 1.0), new("sword_1h", "longsword", "two", 4, Row(4))], Row);
        foreach (var l in grown) output.WriteLine("[t6fix] own length: " + l);
        Assert.Single(grown);
        Assert.Empty(follows);
    }
}
