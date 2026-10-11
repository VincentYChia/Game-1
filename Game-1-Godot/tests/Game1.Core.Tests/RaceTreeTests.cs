using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// T42's S1b rows (people spec 11.2, 4.7, 3.1.5, 3.1.10): the race tree composes, reads its landmarks, maps the
/// canonical frame and hangs a leg panel in the rest frame; and EnvelopeEstimate keeps every revision-2 output.
///
/// What these hold, and the mutation that turns each red:
/// - EmptyDeltaIsTheRoot: Compose("planoman", b, h) on the saved revision-2 kit byte-equals the nine rows revision 2's
///   PeopleKit.BaseRow returned (fixtures/rev2-base-rows.json, captured before S1a), and so does the Planoman of a
///   kit that carries races (the toy fixture). Red if ApplyBuild's arithmetic changes in any digit (shift the arm by
///   rootZ x armZ instead of rootZ x (armZ - 1)), if the head step stops replacing the radii, or if a revision-3 rule
///   rewrites a number it does not move.
/// - The toy race (fixtures/humanoid-kit-races.json) composes to hand-computed values: the posture turns spine.2 about
///   the pivot and leaves the legs; the added wing bones follow G's 19 joints; the claw, written in the hanging frame,
///   lands in the bind carried by the shoulder; the head override applies and the overridden muzzle turns with the
///   head; the trailer's root (a hanging-frame feature piece, RaceFrame.ArmPoint) lands on the postured shoulder at
///   every build. The hand computation is written here, independently of RaceTree's own (explicit cos/sin about
///   each pivot). Red: the composition run with the posture BEFORE the heads (the public steps in the other order)
///   leaves the muzzle unhunched, and the trailer carried by the bind alone floats behind the shoulder.
/// - Landmarks on revision 2's row are the canon values (S1a's independent double-precision replica of the body
///   sampler, scratch canon.py, which the toy fixture's canon block holds); G's are spec 3.1.1a's table.
/// - The canonical maps are the identity with no canon and on the canonical body, and on the toy race carry a knee
///   seat at the canonical knee to the toy's knee, a panel top at the canonical hip to the toy's hip and cap.band's
///   R+(.., -0.086, ..) to a positive height; the identity map (the maps switched off) misses all three.
/// - The rest frame is the identity without restLeg and hangs a toy panel vertical at rest with it; without the
///   frame the panel hangs at the crouch's tilt.
/// - EnvelopeEstimate's revision-2 signatures equal the Revision2 overloads bit for bit over a grid of inputs, and
///   EnvelopeBodyOf reads revision 2's kit back as EnvelopeBody.Revision2 and spec 3.1.1a's G as its four numbers.
/// - HitRadius reproduces every row of spec 9.4's table from its "0.40 x ratio" column and pins the player at 0.40.
/// </summary>
public class RaceTreeTests
{
    private readonly ITestOutputHelper _out;

    public RaceTreeTests(ITestOutputHelper output) => _out = output;

    private static KitCatalog Rev2 => KitCatalog.Parse(File.ReadAllText(KitCatalogTests.FixturePath("humanoid-kit-rev2.json")));

    private static KitCatalog Toy => KitCatalog.Parse(File.ReadAllText(KitCatalogTests.FixturePath("humanoid-kit-races.json")));

    private static JsonObject Part(JsonObject row, string id)
        => row["parts"]!.AsArray().OfType<JsonObject>().Single(p => (string?)p["id"] == id);

    private static JsonObject Bone(JsonObject row, string id)
        => row["bones"]!.AsArray().OfType<JsonObject>().Single(b => (string?)b["id"] == id);

    private static KitVec V(JsonNode? a) => new((double)a![0]!, (double)a[1]!, (double)a[2]!);

    private static KitVec Ctrl(JsonObject node, int i) => V(node["ctrl"]![i]);

    private static void Near(KitVec expected, KitVec actual, double tol, string what)
        => Assert.True((expected - actual).Length <= tol, $"{what}: expected ({expected.X:0.######}, {expected.Y:0.######}, {expected.Z:0.######}), got ({actual.X:0.######}, {actual.Y:0.######}, {actual.Z:0.######}), {(expected - actual).Length:0.0e0} apart");

    // ---- the hand computation (independent of RaceTree: explicit trigonometry about each pivot) -------------------

    /// <summary>A point turned `deg` FORWARD (tipping +y toward +x) about the horizontal z axis through `pivot`.</summary>
    private static KitVec Fwd(KitVec p, KitVec pivot, double deg)
    {
        var t = deg * Math.PI / 180;
        double dx = p.X - pivot.X, dy = p.Y - pivot.Y;
        return new KitVec(pivot.X + dx * Math.Cos(t) + dy * Math.Sin(t), pivot.Y - dx * Math.Sin(t) + dy * Math.Cos(t), p.Z);
    }

    /// <summary>A hanging-frame point turned `deg` OUTWARD (toward +z) about the forward axis through the shoulder.</summary>
    private static KitVec Bind(KitVec p, KitVec shoulder, double deg)
    {
        var t = deg * Math.PI / 180;
        double dy = p.Y - shoulder.Y, dz = p.Z - shoulder.Z;
        return new KitVec(p.X, shoulder.Y + dy * Math.Cos(t) + dz * Math.Sin(t), shoulder.Z - dy * Math.Sin(t) + dz * Math.Cos(t));
    }

    // The toy race's numbers (fixtures/humanoid-kit-races.json): posture pivot 0.62, 10 / 16 / -24; the kit's bind 40;
    // the toy's shoulder (its hangCtrl[0]); G's neck and head bones' first controls (the toy sets neither).
    private static readonly KitVec Pivot = new(0, 0.62, 0);
    private static readonly KitVec Shoulder = new(0, 0.925, 0.14);
    private static readonly KitVec NeckPivot = Fwd(new KitVec(0.015, 0.90, 0), Pivot, 10);
    private static readonly KitVec HeadPivot = Fwd(Fwd(new KitVec(0.025, 0.975, 0), Pivot, 10), NeckPivot, 16);

    private static KitVec HeadTurn(KitVec p) => Fwd(Fwd(Fwd(p, Pivot, 10), NeckPivot, 16), HeadPivot, -24);

    private static KitVec ShoulderShift => Fwd(Shoulder, Pivot, 10) - Shoulder;

    private static KitVec ArmCarry(KitVec hang, double armZ) => Bind(hang, Shoulder, 40) + ShoulderShift + new KitVec(0, 0, Shoulder.Z * (armZ - 1));

    // ---- EmptyDeltaIsTheRoot ----------------------------------------------------------------------------------

    [Fact]
    public void EmptyDeltaIsTheRoot()
    {
        var rows = JsonNode.Parse(File.ReadAllText(KitCatalogTests.FixturePath("rev2-base-rows.json")))!.AsObject();
        Assert.Equal(9, rows.Count);
        var rev2 = Rev2;
        var toy = Toy;
        var basesBefore = rev2.Base.ToJsonString();
        foreach (var (key, expected) in rows)
        {
            var dot = key.IndexOf('.');
            var (build, head) = (key[..dot], key[(dot + 1)..]);
            var want = expected!.ToJsonString();
            Assert.Equal(want, RaceTree.Compose(rev2, KitCatalog.Planoman, build, head).ToJsonString());
            // A kit WITH a races block (the toy fixture, whose base and root tables are revision 2's) composes its
            // Planoman exactly the same: the block is an empty delta.
            Assert.Equal(want, RaceTree.Compose(toy, KitCatalog.Planoman, build, head).ToJsonString());
        }
        // Composing never writes through to the catalog's base (each call deep-copies it).
        Assert.Equal(basesBefore, rev2.Base.ToJsonString());
    }

    // ---- the toy race ----------------------------------------------------------------------------------------

    [Fact]
    public void TheToyRaceComposesToItsTypedValues()
    {
        var kit = Toy;
        var row = RaceTree.Compose(kit, "toy", "standard", "blunt");
        _out.WriteLine(row.ToJsonString());

        // The bones: G's six in G's order, then the added wing and tail; so G's 19 joints come first and the six wing
        // joints after them.
        Assert.Equal(new[] { "spine", "neck", "head", "jaw", "arm.R", "leg.R", "wing.R", "wingtail.R" },
                     row["bones"]!.AsArray().OfType<JsonObject>().Select(b => (string?)b["id"]));
        var joints = Joints(row).ToArray();
        Assert.Equal(25, joints.Length);
        Assert.Equal(Joints(RaceTree.Compose(kit, KitCatalog.Planoman, "standard", "round")), joints.Take(19));
        Assert.All(joints.Skip(19), j => Assert.StartsWith("wing", j));

        // The posture turns the spine above the pivot (spine.2 and the neck base) and nothing below it.
        var spine = Bone(row, "spine");
        Assert.Equal(new KitVec(0, 0.48, 0), Ctrl(spine, 0));
        Assert.Equal(new KitVec(0, 0.62, 0), Ctrl(spine, 1));
        Near(Fwd(new KitVec(0.01, 0.77, 0), Pivot, 10), Ctrl(spine, 2), 1e-12, "spine.2");
        Near(Fwd(new KitVec(0.015, 0.90, 0), Pivot, 10), Ctrl(spine, 3), 1e-12, "the neck base");
        Assert.Equal(new KitVec(0, 0.48, 0.064), Ctrl(Bone(row, "leg.R"), 0));

        // The added wing bone rides spine.2, so it turns with the upper body; its tail bone follows its parent.
        foreach (var (bone, pts) in new[]
                 {
                     ("wing.R", new[] { new KitVec(-0.07, 0.89, 0.063), new KitVec(-0.1, 0.92, 0.21), new KitVec(-0.06, 1.3, 0.03) }),
                     ("wingtail.R", new[] { new KitVec(-0.1, 0.92, 0.21), new KitVec(-0.14, 0.75, 0.23), new KitVec(-0.19, 0.5, 0.21) }),
                 })
            for (var i = 0; i < pts.Length; i++) Near(Fwd(pts[i], Pivot, 10), Ctrl(Bone(row, bone), i), 1e-12, $"{bone}[{i}]");

        // The toy's arm is its own hang turned 40 degrees out about its shoulder, then carried by the posture.
        var hang = new[] { new KitVec(0, 0.925, 0.14), new KitVec(0.01, 0.735, 0.14), new KitVec(0.025, 0.555, 0.14), new KitVec(0.04, 0.505, 0.14) };
        for (var i = 0; i < 4; i++) Near(ArmCarry(hang[i], 1.0), Ctrl(Bone(row, "arm.R"), i), 1e-12, $"arm.R[{i}]");

        // The claw (an added part riding arm.R.2, written in the hanging frame) lands in the bind with the arm, rigidly:
        // its distance to the arm's tip is the hanging one.
        var claw = Part(row, "claw.R");
        Near(ArmCarry(new KitVec(0.05, 0.49, 0.14), 1.0), Ctrl(claw, 0), 1e-12, "claw root");
        Near(ArmCarry(new KitVec(0.07, 0.47, 0.14), 1.0), Ctrl(claw, 1), 1e-12, "claw tip");
        Assert.Equal((new KitVec(0.05, 0.49, 0.14) - hang[3]).Length, (Ctrl(claw, 0) - Ctrl(Bone(row, "arm.R"), 3)).Length, 12);

        // The head override: the blunt head's radii and e, and its muzzle, turned with the head (10 + 16 - 24 = 2
        // degrees forward net, about three pivots).
        var head = Part(row, "head");
        Assert.Equal(new KitVec(0.075, 0.082, 0.07), V(head["radii"]));
        Assert.Equal(2.2, (double)head["e"]!);
        Near(new KitVec(0, 0, -2), V(head["rot"]), 1e-9, "the head blob's turn");
        var muzzle = Part(row, "muzzle");
        Near(HeadTurn(new KitVec(0.07, 1.04, 0)), Ctrl(muzzle, 0), 1e-12, "muzzle root");
        Near(HeadTurn(new KitVec(0.14, 1.032, 0)), Ctrl(muzzle, 1), 1e-12, "muzzle tip");
        Near(HeadTurn(new KitVec(0.07, 1.005, 0)), V(Part(row, "jaw")["center"]), 1e-12, "the jaw (rides jaw.0)");
        Near(HeadTurn(new KitVec(0.02, 1.1, 0)), Ctrl(Part(row, "cranium"), 0), 1e-12, "the cranium");
        // The eye is centred on the head bone (which turned); its body-space offset turns with it.
        var t = -2 * Math.PI / 180;
        Near(new KitVec(0.082 * Math.Cos(t) - (-0.01) * Math.Sin(t), 0.082 * Math.Sin(t) + (-0.01) * Math.Cos(t), 0.034),
             V(Part(row, "eye.R")["center"]!["off"]), 1e-12, "the eye's offset");
        // The trapezius rides spine.2: the upper body's turn.
        Near(Fwd(new KitVec(-0.0115, 0.97, 0.045), Pivot, 10), Ctrl(Part(row, "traps.R"), 0), 1e-12, "traps.R[0]");

        // A plain species row: no delta keys, no kit-only key, the race palette merged with the key hexes kept.
        Assert.False(row.ContainsKey("set") || row.ContainsKey("add") || row.ContainsKey("remove"));
        Assert.All(row["parts"]!.AsArray().OfType<JsonObject>(), p => Assert.False(p.ContainsKey("shellWith"), (string?)p["id"]));
        Assert.Equal("gloss", (string?)row["palette"]!["skin"]!["mat"]);
        Assert.Equal("#B34D4D", (string?)row["palette"]!["skin"]!["hex"]);
        Assert.Equal("#787268", (string?)row["palette"]!["claw"]!["hex"]);
        Assert.Equal("#4DB34D", (string?)row["palette"]!["under"]!["hex"]);

        // One implementation: the frame a piece builder reads moves a point exactly as Compose moved the body's.
        var frame = RaceFrame.For(kit, "toy", "standard");
        Assert.Equal(Ctrl(claw, 0), frame.ArmPoint(new KitVec(0.05, 0.49, 0.14)));
        Assert.Equal(Ctrl(muzzle, 1), frame.PosturePoint("head.0", new KitVec(0.14, 1.032, 0)));
        Assert.Equal(Ctrl(Part(row, "traps.R"), 0), frame.PosturePoint("spine.2", new KitVec(-0.0115, 0.97, 0.045)));
        Assert.Equal(2.0, frame.PostureTurnDeg("head.0"), 12);
        Assert.Equal(26.0, frame.PostureTurnDeg("neck.0"), 12);
        Assert.Equal(10.0, frame.PostureTurnDeg("spine.2"), 12);
        Assert.Equal(0.0, frame.PostureTurnDeg("spine.1"));
    }

    [Fact]
    public void APostureAHeadOverrideAndAHangingPieceLandWhereTheHandComputes()
    {
        // Spec T42's combined row: a posture, a head-part override and an absolute hanging-frame piece together. The
        // muzzle's tip turns with the head (the long head's override this time), and the trailer's root (toy.trailer.
        // plates.X, written relative to the toy's hangCtrl[0]) moves with the shoulder, at every build (armZ's shift).
        var kit = Toy;
        foreach (var (build, armZ) in new[] { ("slim", 0.97), ("standard", 1.0), ("broad", 1.03) })
        {
            var row = RaceTree.Compose(kit, "toy", build, "long");
            Near(HeadTurn(new KitVec(0.165, 1.03, 0)), Ctrl(Part(row, "muzzle"), 1), 1e-12, $"{build}: muzzle tip");
            var frame = RaceFrame.For(kit, "toy", build);
            Near(ArmCarry(new KitVec(-0.025, 0.94, 0.175), armZ), frame.ArmPoint(new KitVec(-0.025, 0.94, 0.175)), 1e-12, $"{build}: trailer root");
            Near(ArmCarry(new KitVec(-0.027, 0.735, 0.145), armZ), frame.ArmPoint(new KitVec(-0.027, 0.735, 0.145)), 1e-12, $"{build}: elbow trailer root");
            // The trailer root sits on the shoulder it roots on: its offset from the composed arm's root is the
            // hanging offset turned into the bind, at every build.
            var rootOffset = frame.ArmPoint(new KitVec(-0.025, 0.94, 0.175)) - Ctrl(Bone(row, "arm.R"), 0);
            Near(Bind(new KitVec(-0.025, 0.94, 0.175), Shoulder, 40) - Shoulder, rootOffset, 1e-12, $"{build}: trailer root against the shoulder");
        }

        // RED 1: the posture before the heads (revision 3's first order, RV3R-13) writes the long muzzle back upright
        // after the head has turned, so the tip lands far from the hand-computed, hunched one.
        var wrong = kit.BaseCopy();
        RaceTree.ApplyDelta(wrong, kit, "toy");
        RaceTree.ApplyHang(wrong, kit, "toy");
        RaceTree.ApplyPosture(wrong, kit, "toy");
        RaceTree.ApplyHead(wrong, kit, "toy", "long");
        RaceTree.ApplyBuild(wrong, kit, "toy", "standard");
        var off = (HeadTurn(new KitVec(0.165, 1.03, 0)) - Ctrl(Part(wrong, "muzzle"), 1)).Length;
        _out.WriteLine($"posture before heads: the muzzle tip lands {off:0.0000} from the hunched one");
        Assert.True(off > 0.02, $"the wrong order moved the muzzle tip only {off}");

        // RED 2: a hanging-frame point carried by the bind alone (no posture carry) floats behind the shoulder.
        var unCarried = Bind(new KitVec(-0.025, 0.94, 0.175), Shoulder, 40);
        var behind = (RaceFrame.For(kit, "toy", "standard").ArmPoint(new KitVec(-0.025, 0.94, 0.175)) - unCarried).Length;
        _out.WriteLine($"bind only: the trailer root floats {behind:0.0000} from the carried one");
        Assert.True(behind > 0.04, $"the posture carry moved the trailer root only {behind}");
    }

    [Fact]
    public void TheVersynHunchCarriesItsShoulderWhereTheSpecSays()
    {
        // Spec 3.1.5 (the posture frame): on spec 3.1.10's Versyn the posture moves the shoulder from (0, 0.904) to
        // about (0.037, 0.901); the muzzle, overridden per head, turns with the head; nothing below the waist moves.
        var kit = RaceCanonTests.Parse(RaceCanonTests.FiveRaceKitJson());
        var row = RaceTree.Compose(kit, "versyn", "standard", "blunt");
        var shoulder = Ctrl(Bone(row, "arm.R"), 0);
        _out.WriteLine($"versyn shoulder ({shoulder.X:0.0000}, {shoulder.Y:0.0000}, {shoulder.Z:0.0000})");
        Near(new KitVec(0.037, 0.901, 0.1382), shoulder, 6e-4, "the Versyn's postured shoulder");
        Assert.Equal(new KitVec(0, 0.5760, 0.0714), Ctrl(Bone(row, "leg.R"), 0));
        Assert.Equal(new KitVec(0, 0.5760, 0), Ctrl(Bone(row, "spine"), 0));
        Assert.True(Ctrl(Part(row, "muzzle"), 1).X > 0.15, "the hunched muzzle reaches forward of its upright 0.1405");
        Assert.Equal(10.0 + 16.0 - 24.0, RaceFrame.For(kit, "versyn", "standard").PostureTurnDeg("head.0"), 12);
    }

    [Fact]
    public void TheBuildMovesTheRaceAnatomyWithItsLimb()
    {
        var kit = Toy;
        var std = RaceTree.Compose(kit, "toy", "standard", "blunt");
        var broad = RaceTree.Compose(kit, "toy", "broad", "blunt");
        var shift = 0.14 * (1.03 - 1);
        // The claw rides arm.R.2 with absolute controls: it shifts with the arm's armZ, as every arm control does.
        for (var i = 0; i < 2; i++)
            Near(Ctrl(Part(std, "claw.R"), i) + new KitVec(0, 0, shift), Ctrl(Part(broad, "claw.R"), i), 1e-12, $"claw[{i}]");
        Near(Ctrl(Bone(std, "arm.R"), 3) + new KitVec(0, 0, shift), Ctrl(Bone(broad, "arm.R"), 3), 1e-12, "arm tip");
        // The trapezius's outer control shifts with the shoulder; its inner one stays at the neck.
        Near(Ctrl(Part(std, "traps.R"), 1) + new KitVec(0, 0, shift), Ctrl(Part(broad, "traps.R"), 1), 1e-12, "traps outer");
        Assert.Equal(Ctrl(Part(std, "traps.R"), 0), Ctrl(Part(broad, "traps.R"), 0));
        // The claw is a loft riding a limb: it keeps its size (facets and lofts riding a limb are not scaled).
        Assert.Equal(Part(std, "claw.R")["prof"]!.ToJsonString(), Part(broad, "claw.R")["prof"]!.ToJsonString());
        // The leg moves with legZ (the hip's z, 0.064 on the toy).
        Near(Ctrl(Bone(std, "leg.R"), 2) + new KitVec(0, 0, 0.064 * 0.03), Ctrl(Bone(broad, "leg.R"), 2), 1e-12, "the ankle");
    }

    // ---- landmarks --------------------------------------------------------------------------------------------

    [Fact]
    public void LandmarksOfRevision2sRowAreTheCanon()
    {
        var lm = RaceTree.Landmarks(RaceTree.Compose(Rev2, KitCatalog.Planoman, "standard", "round"));
        foreach (var (k, (j1, j2)) in lm.BoneS) _out.WriteLine($"boneS.{k}: [{j1:0.000000000}, {j2:0.000000000}]");
        foreach (var (k, h) in lm.Heights) _out.WriteLine($"heights.{k}: {h:0.000000}");
        // S1a's independent replica of the body sampler (double precision, scratch canon.py) wrote the toy fixture's
        // canon block; the Core twin must read revision 2's row back as those values.
        var canon = Toy.Canon!;
        Assert.True(lm.Matches(canon, 1e-6), "revision 2's landmarks are not the canon block");
        // Spec 3.1.5's typed block, to its four decimals where RD's model agrees with the sampler (the spine and the
        // leg). Three typed cells are RD's model and the measurement corrects them (spec 3.1.1a: S7a types the measured
        // values, never these): the elbow, typed 0.4496, is 0.44996 (0.4500 to four decimals); the wrist, typed 0.8765,
        // is 0.87557; the crown, typed 1.152 (the plan stature), is the round head's top, 1.15175.
        Assert.Equal(0.3496, lm.BoneS["spine"].Joint1, 4);
        Assert.Equal(0.7001, lm.BoneS["spine"].Joint2, 4);
        Assert.Equal(0.4485, lm.BoneS["leg"].Joint1, 4);
        Assert.Equal(0.8515, lm.BoneS["leg"].Joint2, 4);
        Assert.Equal(0.449957, lm.BoneS["arm"].Joint1, 6);
        Assert.Equal(0.875574, lm.BoneS["arm"].Joint2, 6);
        Assert.Equal(1.15175, lm.Heights["crown"], 12);
        Assert.Equal(new[] { 0.065, 0.27, 0.50, 0.64, 0.78, 0.90 },
                     new[] { "ankle", "knee", "hip", "waist", "chest", "neckBase" }.Select(k => lm.Heights[k]));
        Assert.Equal(new KitVec(0.090, 0.098, 0.084), lm.Radii["head"]);
        Assert.Equal(new KitVec(0.042, 0.040, 0.036), lm.Radii["hand"]);
        Assert.Equal(new KitVec(0.065, 0.026, 0.034), lm.Radii["foot"]);
    }

    [Fact]
    public void GsLandmarksAreSpec311asTable()
    {
        // Spec 3.1.1a's landmark table, "Bone s (G / canonical)", three decimals: spine 0.733 / 0.700 (chest) and
        // 0.316 / 0.350 (waist), arm 0.479 / 0.450 (elbow) and 0.889 / 0.877 (wrist), leg 0.424 / 0.449 (knee) and
        // 0.853 / 0.852 (ankle). The table is RD's model of the sampler; this is the sampler.
        var g = RaceTree.Landmarks(RaceTree.Compose(RaceCanonTests.Parse(RaceCanonTests.GKitJson()), KitCatalog.Planoman, "standard", "round"));
        var c = RaceTree.Landmarks(RaceTree.Compose(Rev2, KitCatalog.Planoman, "standard", "round"));
        foreach (var (k, (j1, j2)) in g.BoneS) _out.WriteLine($"G boneS.{k}: [{j1:0.000000}, {j2:0.000000}]");
        Assert.Equal(0.316, g.BoneS["spine"].Joint1, 2e-3);
        Assert.Equal(0.733, g.BoneS["spine"].Joint2, 2e-3);
        Assert.Equal(0.479, g.BoneS["arm"].Joint1, 2e-3);
        Assert.Equal(0.889, g.BoneS["arm"].Joint2, 2e-3);
        Assert.Equal(0.424, g.BoneS["leg"].Joint1, 2e-3);
        Assert.Equal(0.853, g.BoneS["leg"].Joint2, 2e-3);
        Assert.Equal(0.350, c.BoneS["spine"].Joint1, 2e-3);
        Assert.Equal(0.700, c.BoneS["spine"].Joint2, 2e-3);
        Assert.Equal(0.450, c.BoneS["arm"].Joint1, 2e-3);
        Assert.Equal(0.877, c.BoneS["arm"].Joint2, 2e-3);
        Assert.Equal(0.449, c.BoneS["leg"].Joint1, 2e-3);
        Assert.Equal(0.852, c.BoneS["leg"].Joint2, 2e-3);
        Assert.Equal(1.152, g.Heights["crown"], 12);
        Assert.Equal(0.5933, g.Heights["hip"], 12);
    }

    // ---- the canonical frame (D100) -----------------------------------------------------------------------------

    /// <summary>The saved revision-2 kit with the toy fixture's canon block (revision 2's own landmarks).</summary>
    private static KitCatalog Rev2WithCanon()
    {
        var json = JsonNode.Parse(File.ReadAllText(KitCatalogTests.FixturePath("humanoid-kit-rev2.json")))!.AsObject();
        json["canon"] = JsonNode.Parse(File.ReadAllText(KitCatalogTests.FixturePath("humanoid-kit-races.json")))!["canon"]!.DeepClone();
        return KitCatalog.Parse(json.ToJsonString());
    }

    [Fact]
    public void TheCanonicalMapsAreTheIdentityWithoutDataAndOnTheCanonicalBody()
    {
        var rev2 = Rev2;
        Assert.Null(rev2.Canon);
        foreach (var b in RaceTree.BuildsOf(rev2, KitCatalog.Planoman).Keys)
            foreach (var h in RaceTree.HeadsOf(rev2, KitCatalog.Planoman))
                Assert.Same(CanonMap.Identity, RaceTree.Canon(rev2, KitCatalog.Planoman, b, h));

        var withCanon = Rev2WithCanon();
        Assert.NotNull(withCanon.Canon);
        var map = RaceTree.Canon(withCanon, KitCatalog.Planoman, "standard", "round");
        Assert.Same(CanonMap.Identity, map);                   // revision 2's row with its round head maps to itself, bit for bit
        Assert.True(map.IsIdentity);
        Assert.Equal(0.4485, map.BoneS("leg.R", 0.4485));
        Assert.Equal(0.78, map.Height(0.78));

        // Another build of the canonical body: its hand and foot are build-scaled (limb 0.94), so the anchor scale
        // follows them; its bones and heights are the canonical ones (an armZ shift moves a limb sideways, never along).
        var slim = RaceTree.Canon(withCanon, KitCatalog.Planoman, "slim", "round");
        Assert.False(slim.IsIdentity);
        // (to 1e-8: the canon block holds S1a's landmarks to nine decimals, so the slim body matches them that closely)
        Assert.Equal(0.46, slim.BoneS("leg.R", 0.46), 8);
        Assert.Equal(0.52, slim.Height(0.52), 8);
        Near(new KitVec(0.94, 0.94, 0.94), slim.AnchorScale("hand.R", new KitVec(1, 1, 1)), 1e-12, "the slim hand's scale");
        Near(new KitVec(1, 1, 1), slim.AnchorScale("head", new KitVec(1, 1, 1)), 1e-12, "the round head's scale");
        Assert.Throws<ArgumentException>(() => slim.AnchorScale("elbow", new KitVec(1, 1, 1)));
    }

    [Fact]
    public void TheCanonicalMapsCarryTheToysLandmarks()
    {
        var kit = Toy;
        var canon = kit.Canon!;
        var map = RaceTree.Canon(kit, "toy", "standard", "blunt");
        Assert.False(map.IsIdentity);
        Assert.Equal(1.10, map.GearScale);
        var body = new RaceBody(RaceTree.Compose(kit, "toy", "standard", "blunt"));
        var toyKnee = body.Ctrl("leg.R", 1);

        // Rule 1: a knee seat authored at the canonical knee (leg s 0.4485) lands on the toy's knee.
        var sKnee = canon.BoneS["leg"].Joint1;
        Near(toyKnee, body.BonePoint("leg.R", map.BoneS("leg.R", sKnee)), 1e-9, "the mapped knee seat");
        Assert.Equal(body.CtrlS("leg.R", 1), map.BoneS("leg.X", sKnee), 12);
        Assert.Equal(body.CtrlS("spine", 2), map.BoneS("spine", canon.BoneS["spine"].Joint2), 12);
        Assert.Equal(0.3, map.BoneS("neck", 0.3));                     // the neck has no interior joint: never mapped
        // ... and with the maps switched off (the identity) the seat misses the toy's knee.
        var miss = (toyKnee - body.BonePoint("leg.R", CanonMap.Identity.BoneS("leg.R", sKnee))).Length;
        _out.WriteLine($"knee seat without the map: {miss:0.0000} from the toy's knee");
        Assert.True(miss > 0.003, $"the unmapped seat is only {miss} from the knee");

        // Rule 2: a panel top at the canonical hip (y 0.50) hangs from the toy's hip (y 0.48); the ladder in between.
        Assert.Equal(0.48, map.Height(canon.Heights["hip"]), 12);
        Assert.Equal(body.Ctrl("leg.R", 1).Y, map.Height(canon.Heights["knee"]), 12);
        Assert.Equal(0.0, map.Height(0.0), 12);
        Assert.NotEqual(0.48, CanonMap.Identity.Height(canon.Heights["hip"]));

        // Rule 3: cap.band's thin band, R+(0.030, -0.086, 0.030) on the head, keeps a positive height on the toy's
        // smaller head (y radius 0.082) only through the map (R + d becomes R (1 + d / R_c)).
        var capBand = Rev2.Pieces["cap.band"].Parts[0]!["radii"]![1]!.GetValue<string>();
        Assert.Equal("R.y-0.086", capBand);
        var r = body.Radii("head");
        Assert.Equal(0.082, r.Y, 12);
        var mapped = r.Y + map.AnchorScale("head", new KitVec(0.030, -0.086, 0.030)).Y;
        var unmapped = r.Y + CanonMap.Identity.AnchorScale("head", new KitVec(0.030, -0.086, 0.030)).Y;
        _out.WriteLine($"cap.band's y radius on the toy: {mapped:0.0000} mapped, {unmapped:0.0000} unmapped");
        Assert.True(mapped > 0, $"the mapped band's height {mapped}");
        Assert.True(unmapped < 0, $"the unmapped band's height {unmapped}");
        Assert.Equal(r.Y * (1 - 0.086 / 0.098), mapped, 12);
    }

    // ---- the rest frame (D108) -----------------------------------------------------------------------------------

    [Fact]
    public void TheRestFrameIsTheIdentityWithoutDataAndHangsAPanelWithIt()
    {
        var down = new KitVec(0, -1, 0);
        // No restLeg (revision 2's builds): the identity, bit for bit, both ways.
        Assert.Null(RaceTree.RestLeg(Rev2, KitCatalog.Planoman, "standard"));
        Assert.Equal(new KitVec(0.1, -0.3, 0.07), RaceTree.RestTurn(null, "leg.R.0", new KitVec(0.1, -0.3, 0.07), undo: true));
        // A zero restLeg (the toy fixture's root builds) turns nothing either.
        var zero = RaceTree.RestLeg(Toy, KitCatalog.Planoman, "standard");
        Assert.Equal(new KitRestLeg(0, 0, 0, 0), zero);
        Assert.Equal(new KitVec(0.1, -0.3, 0.07), RaceTree.RestTurn(zero, "leg.R.1", new KitVec(0.1, -0.3, 0.07), undo: true));

        var rest = RaceTree.RestLeg(Toy, "toy", "standard")!;
        Assert.Equal(new KitRestLeg(14, 1, -28, 0), rest);
        foreach (var joint in new[] { "leg.R.0", "leg.L.0", "leg.R.1", "leg.L.1" })
        {
            // The rest pose turns a panel riding the joint by R; the builder pre-turns it by R's inverse, so at rest the
            // panel hangs vertical (at its flare, here 0).
            var built = RaceTree.RestTurn(rest, joint, down, undo: true);
            var atRest = RaceTree.RestTurn(rest, joint, built, undo: false);
            Near(down, atRest, 1e-12, $"{joint}: the panel at rest");
            // Without the frame it hangs at the crouch's tilt: 14 degrees at the hip, 14 - 28 at the knee.
            var tilt = Math.Acos(Math.Clamp(-RaceTree.RestTurn(rest, joint, down, undo: false).Y, -1, 1)) * 180 / Math.PI;
            _out.WriteLine($"{joint}: unframed panel {tilt:0.00} degrees from vertical");
            Assert.True(tilt > 13, $"{joint}: the crouch tilts an unframed panel only {tilt} degrees");
        }
        // The convention (spec 3.1.5, D108): forward turns the hanging leg toward +x, out toward the leg's own side.
        Assert.True(RaceTree.RestTurn(new KitRestLeg(10, 0, 0, 0), "leg.R.0", down, undo: false).X > 0);
        Assert.True(RaceTree.RestTurn(new KitRestLeg(0, 10, 0, 0), "leg.R.0", down, undo: false).Z > 0);
        Assert.True(RaceTree.RestTurn(new KitRestLeg(0, 10, 0, 0), "leg.L.0", down, undo: false).Z < 0);
        Assert.Throws<ArgumentException>(() => RaceTree.RestTurn(rest, "arm.R.0", down, undo: true));
    }

    // ---- EnvelopeEstimate and the envelope's body ------------------------------------------------------------------

    [Fact]
    public void EnvelopeEstimateWithRevision2IsTodaysEstimate()
    {
        var r2 = EnvelopeBody.Revision2;
        foreach (var fit in new[] { 1.405, 1.475, 1.53 })
            foreach (var (armZ, limb) in new[] { (0.97, 0.94), (1.0, 1.0), (1.03, 1.07) })
                foreach (var splay in new[] { 0.0, 6, 8, 10, 15 })
                {
                    Assert.Equal(EnvelopeEstimate.ArmLateral(armZ, 0.42, splay), EnvelopeEstimate.ArmLateral(r2, armZ, 0.42, splay));
                    Assert.Equal(EnvelopeEstimate.Hand(fit, armZ, limb, splay, 0.036, 0), EnvelopeEstimate.Hand(r2, fit, armZ, limb, splay, 0.036, 0));
                    Assert.Equal(EnvelopeEstimate.Hand(fit, armZ, limb, splay, 0.032, 0.03), EnvelopeEstimate.Hand(r2, fit, armZ, limb, splay, 0.032, 0.03));
                    Assert.Equal(EnvelopeEstimate.Arm(fit, armZ, limb, splay, 0.022, 0.344, 0.0334, 0.02), EnvelopeEstimate.Arm(r2, fit, armZ, limb, splay, 0.022, 0.344, 0.0334, 0.02));
                    Assert.Equal(EnvelopeEstimate.Panel(fit, 0.0639, 0.0578, 0.022, 0.010, 0.010, 0.40, splay + 2, 0.0475, splay * 6),
                                 EnvelopeEstimate.Panel(r2, fit, 0.0639, 0.0578, 0.022, 0.010, 0.010, 0.40, splay + 2, 0.0475, splay * 6));
                    Assert.Equal(EnvelopeEstimate.LegOut(fit, 0.0639, 0.0444, splay / 100), EnvelopeEstimate.LegOut(r2, fit, 0.0639, 0.0444, splay / 100));
                    Assert.Equal(EnvelopeEstimate.Sum(fit, 0.118, 0.049, splay / 100), EnvelopeEstimate.Sum(r2, fit, 0.118, 0.049, splay / 100));
                }
        Assert.Equal(EnvelopeEstimate.SuperEllipse(1.53, 0.1113, 0.0639, 0.0471, 0.0803, 2.8), EnvelopeEstimate.SuperEllipse(r2, 1.53, 0.1113, 0.0639, 0.0471, 0.0803, 2.8));
        // The widest designed revision-2 case (spec 9.1): broad, heavy, bare hands, 0.389.
        Assert.Equal(0.389, EnvelopeEstimate.Hand(1.53, 1.03, 1.07, 10, 0.036, 0), 3);
        // Revision2's profiles are revision 2's lofts.
        Assert.Equal(0.036, r2.ArmRadiusAt(0.5), 12);
        Assert.Equal(0.054, r2.LegRadiusAt(0), 12);
    }

    [Fact]
    public void TheEnvelopesBodyIsReadFromTheComposedRow()
    {
        // Revision 2's kit reads back as EnvelopeBody.Revision2 at every build (the body is UNBUILT: armZ and limb are
        // the estimate's to apply), so the old constants and the composed body are one thing.
        foreach (var b in new[] { "slim", "standard", "broad" })
            Assert.True(RaceTree.EnvelopeBodyOf(Rev2, KitCatalog.Planoman, b).SameAs(EnvelopeBody.Revision2, 1e-12), b);

        // Spec 3.1.1a's G: shoulder z 0.1359, drop 0.4205, forward 0.023, fist 0.0369 (the four S7a types and asserts).
        var g = RaceTree.EnvelopeBodyOf(RaceCanonTests.Parse(RaceCanonTests.GKitJson()), KitCatalog.Planoman, "standard");
        _out.WriteLine($"G's envelope body: {g.ShoulderZ} {g.HandDrop} {g.HandForward} {g.HandLateralR}");
        Assert.Equal(0.1359, g.ShoulderZ, 12);
        Assert.Equal(0.4205, g.HandDrop, 12);
        Assert.Equal(0.023, g.HandForward, 12);
        Assert.Equal(0.0369, g.HandLateralR, 12);
        Assert.Equal(new[] { 0, 0.1957, 0.4788, 0.5781, 0.8894, 1 }, g.ArmS);
        Assert.Equal(0.0691, g.LegR[0], 12);
        Assert.True(RaceTree.EnvelopeBodyOf(RaceCanonTests.Parse(RaceCanonTests.GKitJson()), KitCatalog.Planoman, "broad").SameAs(g, 1e-12));
        // G at the heavy splay keeps revision 2's bare-handed case within a hair (D91: the lever is kept on purpose):
        // spec 9.1's revision-3 table types 0.365; the estimate is 0.3644 (S7a re-types that table).
        Assert.Equal(0.365, EnvelopeEstimate.Hand(g, 1.475, 1.0, 1.0, 10, g.HandLateralR, 0), 1e-3);

        // A postured race: the shoulder carried forward lengthens the fist's forward offset from the body axis.
        var toy = RaceTree.EnvelopeBodyOf(Toy, "toy", "standard");
        Assert.Equal(0.14, toy.ShoulderZ, 12);
        Assert.Equal(0.04 + ShoulderShift.X, toy.HandForward, 12);
        Assert.Equal(0.42, toy.HandDrop, 12);
    }

    [Fact]
    public void HitRadiusRoundsUpToTheStepAndPinsThePlayer()
    {
        const double reference = 0.367;      // R_ref(Planoman, standard), spec 9.4
        Assert.Equal(0.40, RaceTree.HitRadius(reference, reference));
        // Every row of spec 9.4's table, from its "0.40 x ratio" column: (value, stored radius).
        foreach (var (x, stored) in new[]
                 {
                     (0.372, 0.38), (0.425, 0.44),                                   // Planoman slim, broad
                     (0.398, 0.40), (0.373, 0.38), (0.421, 0.44),                     // Versyn
                     (0.470, 0.48), (0.449, 0.46), (0.500, 0.50),                     // Arval (0.500 is a step: not 0.52)
                     (0.555, 0.56), (0.507, 0.52), (0.610, 0.62),                     // Nerrus
                     (0.413, 0.42), (0.389, 0.40), (0.432, 0.44),                     // Solteria
                 })
            Assert.Equal(stored, RaceTree.HitRadius(x / 0.40 * reference, reference), 12);
        // A ratio that lands on a step is that step, never the next one by a last-bit ceiling: 0.40 x 1.1 / 0.02 is
        // 22.000000000000004 in doubles, 0.40 x 1.5 / 0.02 is 30.000000000000004, and 0.56 read back is 28.000000000000007.
        Assert.Equal(0.44, RaceTree.HitRadius(1.1, 1.0), 12);
        Assert.Equal(0.60, RaceTree.HitRadius(1.5, 1.0), 12);
        Assert.Equal(0.56, RaceTree.HitRadius(0.56 / 0.40 * reference, reference), 12);
        Assert.Throws<ArgumentOutOfRangeException>(() => RaceTree.HitRadius(0.3, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => RaceTree.HitRadius(double.NaN, 0.367));
    }

    // ---- the race's tables, motion and preview ---------------------------------------------------------------------

    [Fact]
    public void ARaceReadsItsOwnTablesAndInheritsTheRest()
    {
        var kit = Toy;
        Assert.Same(kit.Builds, RaceTree.BuildsOf(kit, KitCatalog.Planoman));
        Assert.Equal(new[] { "round", "long", "square" }, RaceTree.HeadsOf(kit, KitCatalog.Planoman));
        Assert.Equal(new[] { "blunt", "long" }, RaceTree.HeadsOf(kit, "toy"));
        Assert.Equal(1.406, RaceTree.BuildOf(kit, "toy", "standard").Fit);
        Assert.Equal(new KitHit(0.40, 1.57, 1.68, 0.94), RaceTree.HitOf(kit, "toy", "standard"));
        Assert.Equal(new KitHit(0.38, 1.62, null, null), RaceTree.HitOf(kit, KitCatalog.Planoman, "slim"));
        // Revision 2's builds store no hit: reading one is an error, never a made-up number.
        Assert.Throws<InvalidOperationException>(() => RaceTree.HitOf(Rev2, KitCatalog.Planoman, "standard"));
        Assert.Throws<ArgumentException>(() => RaceTree.Compose(kit, "elf", "standard", "round"));
        Assert.Throws<ArgumentException>(() => RaceTree.Compose(kit, "toy", "standard", "round"));
        Assert.Throws<ArgumentException>(() => RaceTree.Compose(kit, "toy", "huge", "blunt"));
        // Pure: the same inputs give the same bytes, and the catalog is never written through.
        var before = kit.Base.ToJsonString();
        Assert.Equal(RaceTree.Compose(kit, "toy", "broad", "long").ToJsonString(), RaceTree.Compose(kit, "toy", "broad", "long").ToJsonString());
        Assert.Equal(before, kit.Base.ToJsonString());
    }

    [Fact]
    public void MotionForScalesTheRootMotion()
    {
        var kit = Toy;
        Assert.Same(kit.Motion, RaceTree.MotionFor(kit, KitCatalog.Planoman));
        var m = RaceTree.MotionFor(kit, "toy");
        Assert.Equal(kit.Motion.Walk.ArmSwingDeg * 0.9, m.Walk.ArmSwingDeg, 12);
        Assert.Equal(kit.Motion.Run.Stride * 1.1, m.Run.Stride, 12);
        Assert.Equal(kit.Motion.Run.ArmPumpDeg * 0.9, m.Run.ArmPumpDeg, 12);
        Assert.Equal(kit.Motion.Run.LeanDeg + 6, m.Run.LeanDeg, 12);
        Assert.Equal(kit.Motion.Run.LeanSprintDeg + 6, m.Run.LeanSprintDeg, 12);
        Assert.Equal(kit.Motion.Run.Duty, m.Run.Duty);
        Assert.Same(kit.Motion.Gestures, m.Gestures);
        var wings = RaceTree.WingsFor(kit, "toy");
        Assert.Equal(new KitWingSpread(75, 18, false), wings["wing.X.0"]);
        Assert.True(wings["wingtail.X.0"].HoldParent);
        Assert.Empty(RaceTree.WingsFor(kit, KitCatalog.Planoman));
    }

    [Fact]
    public void ForPreviewPicksARaceOrMixesByWeight()
    {
        var kit = Toy;   // planoman 0.60, toy 0.40
        Assert.Equal("toy", RaceTree.ForPreview("Hubtown:Merchant:0", "toy", kit));
        Assert.Equal(KitCatalog.Planoman, RaceTree.ForPreview("Hubtown:Merchant:0", KitCatalog.Planoman, Rev2));
        Assert.Throws<ArgumentException>(() => RaceTree.ForPreview("x", "elf", kit));
        Assert.Equal(KitCatalog.Planoman, RaceTree.ForPreview("x", "mix", Rev2));    // no races block: everyone is Planoman
        var picks = Enumerable.Range(0, 4000).Select(i => RaceTree.ForPreview($"village{i % 37}:resident:{i}", "mix", kit)).ToArray();
        var toyShare = picks.Count(p => p == "toy") / (double)picks.Length;
        _out.WriteLine($"mix: toy share {toyShare:0.000} over {picks.Length} seeds");
        Assert.InRange(toyShare, 0.36, 0.44);
        Assert.All(picks, p => Assert.Contains(p, new[] { "planoman", "toy" }));
        // A look seed always mixes to the same race (the hash is the only variation).
        Assert.Equal(RaceTree.ForPreview("seed:7", "mix", kit), RaceTree.ForPreview("seed:7", "mix", kit));
        var u = LookHash.Hash01("seed:7:race");
        Assert.Equal(u < 0.60 ? "planoman" : "toy", RaceTree.ForPreview("seed:7", "mix", kit));
    }

    /// <summary>The row's joints in bone order (root, then each bone's joints, a mirrored bone's right side then its
    /// left), the order spec 3.1.10 holds every race to: G's 19, then the added bones'.</summary>
    private static IEnumerable<string> Joints(JsonObject row)
    {
        yield return "root";
        foreach (var bone in row["bones"]!.AsArray().OfType<JsonObject>())
        {
            var id = (string)bone["id"]!;
            var ks = bone["joints"]!.AsArray().Select(j => (int)j!).ToArray();
            foreach (var k in ks) yield return $"{id}.{k}";
            if (bone["mirror"] is JsonValue mv && mv.GetValue<bool>())
                foreach (var k in ks) yield return $"{id[..^1]}L.{k}";
        }
    }
}
