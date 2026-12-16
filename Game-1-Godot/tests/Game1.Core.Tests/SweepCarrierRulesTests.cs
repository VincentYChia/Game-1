using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// The kernel rules the weapon integration adds (spec WEAPON_INTEGRATION_SPEC.md, D7 and D8), and the
/// proof that every carrier that existed before them still lands exactly where it used to.
///
/// UncappedCarriersAreUnchanged pins a reference list captured from the kernel BEFORE the edit:
/// arc, disc, line and uncapped point sweeps over twelve stationary targets, every contact written as
/// (case, tick, rank, target, ContactParam bits, hit point bits). Any change to an uncapped carrier's
/// contacts - a different target, order, tick or even one bit of u - turns it red.
///
/// The mutations that turn the rest red, each one the rule it guards:
///   - SweepSystem.Step re-seating FacingDeg unconditionally (HoldFacing ignored): HoldFacingFollowsPositionNotFacing.
///   - CollectContacts admitting inside the hurtbox loop again (today's break): ACappedCarrierAdmitsByContactOrder.
///   - the D7(b) finish deleted: AnArrowAtCapacityIsFinished.
///   - SweepSystem.Solve routing SweepKind.Point back to SweepContact.Line: ArrowHitsAnApproachingTarget
///     (the Python port hits targets the Line solve drops).
///   - SweepContact.Point admitting at uPrev without its far-intersection test: ArrowHitsAnApproachingTarget
///     (a target that becomes hittable behind the arrow is struck).
///   - FromProjectile with MaxTargets fixed at 0, or DurationMs from Speed alone: FromProjectileCompilesThePythonNumbers.
/// </summary>
public class SweepCarrierRulesTests
{
    private const double Tick = 1000.0 / 60.0;
    private readonly ITestOutputHelper _out;

    public SweepCarrierRulesTests(ITestOutputHelper output) => _out = output;

    /// <summary>The arrow every rule below is about: CombatGen's projectile with Python's defaults
    /// (speed 12, range 10, radius 0.3, non-piercing for physical tags) - the numbers the bow's
    /// strike will carry (fact 15). Built here directly rather than through PlayerStrikes, which is a
    /// sibling task's code in the same wave.</summary>
    private static ProjectileDefinition Arrow(bool piercing = false) =>
        CombatGen.GenerateProjectileFromTags("bow",
            piercing ? new List<string> { "physical", "piercing" } : new List<string> { "physical" });

    // ---- UncappedCarriersAreUnchanged -------------------------------------------------------------

    /// <summary>Twelve stationary targets placed so every carrier kind meets several of them: in front,
    /// to the side, behind the origin, overlapping the origin, far down the axis, one raised within the
    /// height gate (t09, z 1.9) and one raised beyond it (t10, z 2.6).</summary>
    private static Hurtbox[] Targets() => new[]
    {
        new Hurtbox("t00", 0.4) { WorldX = 1.0, WorldY = 0.0 },
        new Hurtbox("t01", 0.4) { WorldX = 2.2, WorldY = 0.3 },
        new Hurtbox("t02", 0.5) { WorldX = 2.9, WorldY = -0.6 },
        new Hurtbox("t03", 0.4) { WorldX = 0.2, WorldY = 0.1 },
        new Hurtbox("t04", 0.4) { WorldX = -1.2, WorldY = 0.4 },
        new Hurtbox("t05", 0.6) { WorldX = 1.4, WorldY = 1.4 },
        new Hurtbox("t06", 0.4) { WorldX = 0.0, WorldY = 2.1 },
        new Hurtbox("t07", 0.4) { WorldX = 4.5, WorldY = 0.05 },
        new Hurtbox("t08", 0.8) { WorldX = 7.3, WorldY = -0.35 },
        new Hurtbox("t09", 0.4) { WorldX = 3.6, WorldY = 2.7, WorldZ = 1.9 },
        new Hurtbox("t10", 0.3) { WorldX = -0.5, WorldY = -1.9, WorldZ = 2.6 },
        new Hurtbox("t11", 0.4) { WorldX = 9.6, WorldY = 0.2 },
    };

    /// <summary>A pose provider that walks +0.1 tile along x and turns 10 degrees every call - the
    /// owner-anchored case, whose re-seat block the HoldFacing edit rewrites.</summary>
    private static SweepSystem.PoseProvider Walker()
    {
        var calls = 0;
        return (string id, out double x, out double y, out double f) =>
        {
            calls++;
            x = 0.1 * calls; y = 0.0; f = 10.0 * calls;
            return true;
        };
    }

    /// <summary>The fixed case set. Every spec is built fresh per run, because Step re-seats an
    /// owner-anchored spec in place. MaxTargets is 0 (uncapped) everywhere: the capped rule is new
    /// behaviour and has its own tests.</summary>
    private static List<(string Name, Func<SweepSpec> Make, bool Walk)> Cases() => new()
    {
        ("arc-unarmed-out", () => SweepCompiler.FromFootprint("arc", 1.8, 50.0, 1.0, 0.5, 2.0, 0.8, 0.0,
            160.0, "player", 0, 0, 0, 0.0, SweepEase.Out), false),
        ("arc-wide-inner-rev", () => new SweepSpec
        {
            Kind = SweepKind.Arc, Anchor = SweepAnchor.Fixed, FacingDeg = 30, ArcDegrees = 120,
            Radius = 2.6, InnerRadius = 0.5, CarrierRadius = 0.1, DurationMs = 300, SweepDir = -1,
            Ease = SweepEase.In, OwnerId = "player",
        }, false),
        ("arc-owner-walking", () => new SweepSpec
        {
            Kind = SweepKind.Arc, Anchor = SweepAnchor.Owner, FacingDeg = 0, ArcDegrees = 90,
            Radius = 2.4, CarrierRadius = 0.0, DurationMs = 360, OwnerId = "player",
        }, true),
        ("disc-rim", () => new SweepSpec
        {
            Kind = SweepKind.Disc, Anchor = SweepAnchor.Fixed, OriginX = 0.5, OriginY = 0.2,
            Radius = 3.0, CarrierRadius = 0.2, DurationMs = 300, Ease = SweepEase.InOut, OwnerId = "player",
        }, false),
        ("disc-circle-footprint", () => SweepCompiler.FromFootprint("circle", 2.5, 90.0, 1.0, 0.5, 2.0, 0.0, 0.0,
            200.0, "player", 0, 0, 0, 0.0), false),
        ("line-thrust", () => new SweepSpec
        {
            Kind = SweepKind.Line, Anchor = SweepAnchor.Fixed, FacingDeg = 0, Radius = 5.0,
            CarrierRadius = 0.25, DurationMs = 200, OwnerId = "player",
        }, false),
        ("line-diagonal-inout", () => new SweepSpec
        {
            Kind = SweepKind.Line, Anchor = SweepAnchor.Fixed, FacingDeg = 45, Radius = 6.0,
            CarrierRadius = 0.3, DurationMs = 250, Ease = SweepEase.InOut, OwnerId = "player",
        }, false),
        ("line-channel-rehit", () => new SweepSpec
        {
            Kind = SweepKind.Line, Anchor = SweepAnchor.Fixed, FacingDeg = 0, Radius = 8.0,
            CarrierRadius = 0.2, DurationMs = 600, RehitIntervalMs = 100, OwnerId = "player",
        }, false),
        ("point-bow", () => new SweepSpec
        {
            Kind = SweepKind.Point, Anchor = SweepAnchor.Fixed, FacingDeg = 0, Radius = 10.0,
            CarrierRadius = 0.3, DurationMs = 1000.0 * 10.0 / 12.0, OwnerId = "player",
        }, false),
        ("point-fast", () => new SweepSpec
        {
            Kind = SweepKind.Point, Anchor = SweepAnchor.Fixed, FacingDeg = 0, Radius = 20.0,
            CarrierRadius = 0.05, DurationMs = 50, OwnerId = "player",
        }, false),
        ("point-angled", () => new SweepSpec
        {
            Kind = SweepKind.Point, Anchor = SweepAnchor.Fixed, FacingDeg = 20, Radius = 10.0,
            CarrierRadius = 0.3, DurationMs = 700, Ease = SweepEase.Out, OwnerId = "player",
        }, false),
        ("point-from-behind", () => new SweepSpec
        {
            Kind = SweepKind.Point, Anchor = SweepAnchor.Fixed, OriginX = -1.0, OriginY = 0.0, FacingDeg = 0,
            Radius = 12.0, CarrierRadius = 0.3, DurationMs = 1000, OwnerId = "player",
        }, false),
    };

    /// <summary>Every contact every case produces, one line each, bit-exact.</summary>
    private static List<string> Fingerprint()
    {
        var lines = new List<string>();
        foreach (var (name, make, walk) in Cases())
        {
            var sys = new SweepSystem();
            if (walk) sys.Poses = Walker();
            sys.Spawn(make());
            var targets = Targets();
            for (var tick = 0; tick < 1000 && sys.Active.Count > 0; tick++)
                foreach (var c in sys.Step(Tick, targets))
                    lines.Add($"{name}|{tick}|{c.HitIndex}|{c.TargetId}|{Bits(c.ContactParam)}|" +
                              $"{Bits(c.HitPoint.X)}|{Bits(c.HitPoint.Y)}");
        }
        return lines;
    }

    private static string Bits(double v) => BitConverter.DoubleToInt64Bits(v).ToString("X16");

    /// <summary>
    /// Captured from the kernel at HEAD 33506c8a + W1a, BEFORE the W1b edit (HoldFacing, the capped
    /// admission order, the Point solve), by writing Fingerprint() out once. It is data, not a
    /// re-derivation: regenerating it from the edited kernel would certify whatever the edit did.
    /// The point cases are the claim D7(c) rests on - SweepContact.Point is SweepContact.Line on every
    /// stationary target - and arc-owner-walking pins the owner re-seat that HoldFacing rewrote.
    ///
    /// THREE ARC LINES WERE RE-PINNED AT W2-kernelfix (spec Appendix D), the only lines that fix moved,
    /// each checked by closed form rather than copied from the new kernel: the contact is the blade's TIP
    /// at exactly the target's contact radius, and 1e-6 of progress earlier it is not touching.
    /// arc-wide-inner-rev t02 (tick 15) was pinned at u 0.75 with its hit point (2.6, 0) 0.671 tiles from
    /// a target whose contact radius is 0.6 - the old solve's infinite-ray tangent, a contact where the
    /// blade touched nothing; the tip really enters at u 0.7649. arc-owner-walking t02 (tick 1) and t04
    /// (tick 14) are tip entries the old solve never reported at all. Every other line is unchanged.
    /// </summary>
    private static readonly string[] Reference =
    {
        "arc-unarmed-out|0|0|t00|0000000000000000|3FED2593321BA25C|BFD23D194E9EC48E",
        "arc-unarmed-out|0|1|t02|0000000000000000|4003D9DED03D0B31|BFE8D7FC57036C22",
        "arc-unarmed-out|0|2|t03|0000000000000000|3FC3AB70B1F65A94|BFA89DE0CDF70B10",
        "arc-unarmed-out|2|0|t01|3FDB2FBD9C93422B|4001743F590FC20B|BFB97E55E80B791B",
        "arc-wide-inner-rev|0|0|t03|0000000000000000|3C81A62633145C07|3FE0000000000000",
        "arc-wide-inner-rev|0|1|t06|0000000000000000|3CA2880E826EFA3B|4000CCCCCCCCCCCE",
        "arc-wide-inner-rev|8|0|t05|3FC9EA34CD8B2E2B|3FE862403C52B829|3FFB02131509D71E",
        "arc-wide-inner-rev|12|0|t00|3FE0000000000000|3FE8000000000000|3FDBB67AE8584CAA",
        "arc-wide-inner-rev|13|0|t01|3FE2757A390926B1|40002E51AB908D93|3FE88F2CDFF84FB9",
        "arc-wide-inner-rev|15|0|t02|3FE87A0D343826FC|4004CA3534D8B0A1|BFB4C41F01598E5C",
        "arc-owner-walking|0|0|t03|0000000000000000|3FBEBFF2632DF05A|BF8CD8EE5B7D7045",
        "arc-owner-walking|1|0|t02|3FABCD02770306EF|4003A10C73BEAD7D|BFEA68DB985388F6",
        "arc-owner-walking|2|0|t01|3FC10647FDCC8928|40016E4DAD67C59C|BFB974F614493DBD",
        "arc-owner-walking|5|0|t00|3FCDA12F684BDA14|3FEB9CF33B9EB776|3FC84CF4E302F01F",
        "arc-owner-walking|5|1|t05|3FD0A599BE8552D8|3FFC5D4202EC7854|3FEDC14E288B593B",
        "arc-owner-walking|10|0|t06|3FDE87882E250F7D|3FD85B3E3ECB9CAA|4001C9059971E736",
        "arc-owner-walking|14|0|t04|3FE5DD48FD4D2E1F|BFEAAD0F00DDF6E4|3FE1EFDABA25BD93",
        "disc-rim|0|0|t00|0000000000000000|3FE0000000000000|3FC999999999999A",
        "disc-rim|0|1|t03|0000000000000000|3FE0000000000000|3FC999999999999A",
        "disc-rim|5|0|t05|3FCDDDDDDDDDDDDD|3FED70A3D70A3D70|3FE851EB851EB852",
        "disc-rim|7|0|t01|3FD78783FA78C057|3FF99DD7454112D3|3FD0F1F0649FE04A",
        "disc-rim|7|1|t04|3FD7B77F319B962D|BFE354DDBBFB77BC|3FD51D00F907F808",
        "disc-rim|8|0|t06|3FDD1D047D906B65|3FC38B8AB73CB6BA|3FF850EAE8F65C68",
        "disc-rim|10|0|t02|3FE384A260E8E9F2|4001E32AE966A006|BFD83BA5A19A3343",
        "disc-circle-footprint|0|0|t03|0000000000000000|0000000000000000|0000000000000000",
        "disc-circle-footprint|2|0|t00|3FCEB851EB851EB8|3FE3333333333333|0000000000000000",
        "disc-circle-footprint|4|0|t04|3FD62447F9696AA7|BFEA41C12B6E3A91|3FD1812B72497C61",
        "disc-circle-footprint|6|0|t05|3FE1A9A72B1DDC93|3FEF393A8F4D4286|3FEF393A8F4D4286",
        "disc-circle-footprint|8|0|t06|3FE5C28F5C28F5C3|0000000000000000|3FFB333333333334",
        "disc-circle-footprint|8|1|t01|3FE74CF4EC744A58|3FFCDBD2E8024D18|3FCF7B71B748541A",
        "disc-circle-footprint|11|0|t02|3FEF81938EED49D8|4003486FF4E2FFBF|BFDFEAA7A6FC22E4",
        "line-thrust|0|0|t03|0000000000000000|0000000000000000|0000000000000000",
        "line-thrust|0|1|t00|3FB1EB851EB851EB|3FD6666666666666|0000000000000000",
        "line-thrust|3|0|t01|3FD4C777069A1F4D|3FF9F954C840A720|0000000000000000",
        "line-thrust|5|0|t02|3FDF5C28F5C28F5B|4003999999999999|0000000000000000",
        "line-thrust|9|0|t07|3FE8A6FED56A8C6B|400ED0BE8AC52F86|0000000000000000",
        "line-diagonal-inout|0|0|t03|0000000000000000|0000000000000000|0000000000000000",
        "line-diagonal-inout|4|0|t05|3FC709B036CB5E90|3FE86F71708D7D63|3FE86F71708D7D63",
        "line-diagonal-inout|9|0|t09|3FE63430A6711604|40078CFE75BB351A|40078CFE75BB351A",
        "line-channel-rehit|0|0|t03|0000000000000000|0000000000000000|0000000000000000",
        "line-channel-rehit|1|0|t00|3FA9999999999998|3FD9999999999998|0000000000000000",
        "line-channel-rehit|6|0|t03|3FC8E38E38E38E3A|3FC9999999999998|0000000000000000",
        "line-channel-rehit|7|0|t01|3FCAE2DB20B24F66|3FFAE2DB20B24F66|0000000000000000",
        "line-channel-rehit|7|1|t00|3FCC71C71C71C71D|3FF0000000000000|0000000000000000",
        "line-channel-rehit|11|0|t02|3FD450C879297701|400450C879297701|0000000000000000",
        "line-channel-rehit|13|0|t03|3FD8E38E38E38E37|3FC999999999999A|0000000000000000",
        "line-channel-rehit|14|0|t00|3FDAAAAAAAAAAAA9|3FF0000000000000|0000000000000000",
        "line-channel-rehit|14|1|t01|3FDAAAAAAAAAAAA9|400199999999999A|0000000000000000",
        "line-channel-rehit|17|0|t07|3FDF37795E9C8919|400F37795E9C8919|0000000000000000",
        "line-channel-rehit|17|1|t02|3FE0000000000000|4007333333333333|0000000000000000",
        "line-channel-rehit|19|0|t03|3FE1C71C71C71C72|3FC999999999999A|0000000000000000",
        "line-channel-rehit|20|0|t00|3FE2AAAAAAAAAAAC|3FEFFFFFFFFFFFFF|0000000000000000",
        "line-channel-rehit|20|1|t01|3FE2AAAAAAAAAAAC|400199999999999A|0000000000000000",
        "line-channel-rehit|23|0|t02|3FE5555555555557|4007333333333333|0000000000000000",
        "line-channel-rehit|23|1|t07|3FE5555555555557|4012000000000000|0000000000000000",
        "line-channel-rehit|25|0|t03|3FE71C71C71C71C9|3FC9999999999999|0000000000000000",
        "line-channel-rehit|26|0|t00|3FE8000000000003|3FEFFFFFFFFFFFFF|0000000000000000",
        "line-channel-rehit|26|1|t01|3FE8000000000003|4001999999999999|0000000000000000",
        "line-channel-rehit|28|0|t08|3FE973F7E2FF2D12|401973F7E2FF2D12|0000000000000000",
        "line-channel-rehit|29|0|t02|3FEAAAAAAAAAAAAE|4007333333333334|0000000000000000",
        "line-channel-rehit|29|1|t07|3FEAAAAAAAAAAAAE|4012000000000000|0000000000000000",
        "line-channel-rehit|31|0|t03|3FEC71C71C71C71F|3FC9999999999999|0000000000000000",
        "line-channel-rehit|33|0|t00|3FEE38E38E38E38F|3FEFFFFFFFFFFFFF|0000000000000000",
        "line-channel-rehit|33|1|t01|3FEE38E38E38E38F|4001999999999999|0000000000000000",
        "line-channel-rehit|35|0|t08|3FF0000000000000|401D333333333333|0000000000000000",
        "point-bow|0|0|t03|0000000000000000|0000000000000000|0000000000000000",
        "point-bow|1|0|t00|3F9EB851EB851EBA|3FD3333333333334|0000000000000000",
        "point-bow|7|0|t01|3FC410879B3F3EF1|3FF914A9820F0EAD|0000000000000000",
        "point-bow|11|0|t02|3FCE58CCE8605430|4002F780113C349E|0000000000000000",
        "point-bow|19|0|t07|3FD854D975EC5376|400E6A0FD3676854|0000000000000000",
        "point-bow|31|0|t08|3FE405DF1885F503|40190756DEA77244|0000000000000000",
        "point-bow|44|0|t11|3FEC92C8AFE3867B|4021DBBD6DEE340D|0000000000000000",
        "point-fast|0|0|t03|0000000000000000|0000000000000000|0000000000000000",
        "point-fast|0|1|t00|3F9C28F5C28F5C2A|3FE199999999999A|0000000000000000",
        "point-fast|0|2|t01|3FB7DDE34B4C2BAF|3FFDD55C1E1F369B|0000000000000000",
        "point-fast|0|3|t07|3FC9F015D2A001D0|4010360DA3A40122|0000000000000000",
        "point-fast|0|4|t08|3FD4E19C43BC3722|401A1A0354AB44EA|0000000000000000",
        "point-fast|1|0|t11|3FDD6E17052B61B2|402264CE633B1D0F|0000000000000000",
        "point-angled|0|0|t03|0000000000000000|0000000000000000|0000000000000000",
        "point-angled|0|1|t00|3FA0D771FCE3762B|3FD3C84AA7F95947|3FBCCD0171743270",
        "point-angled|3|0|t05|3FC2B9C3C89AFFFD|3FF5FED4ECB13F63|3FE002E908EF8228",
        "point-angled|3|1|t01|3FC5242F7B3071F3|3FF8D53D0A61FF0D|3FE213B0EDC9A590",
        "point-from-behind|0|0|t04|0000000000000000|BFF0000000000000|0000000000000000",
        "point-from-behind|2|0|t03|3FA5A3C12A4C7B07|BFDF8A5E408D4776|0000000000000000",
        "point-from-behind|6|0|t00|3FBBBBBBBBBBBBBC|3FD3333333333334|0000000000000000",
        "point-from-behind|12|0|t01|3FCB631BAC0A09C8|3FF914A9820F0EAC|0000000000000000",
        "point-from-behind|16|0|t02|3FD1FA5560D2CDBF|4002F780113C349E|0000000000000000",
        "point-from-behind|24|0|t07|3FD99C0A8CEF9AE3|400E6A0FD3676854|0000000000000000",
        "point-from-behind|36|0|t08|3FE35A39E9C4F6D9|40190756DEA77246|0000000000000000",
        "point-from-behind|49|0|t11|3FEA7A51E7E84567|4021DBBD6DEE340D|0000000000000000",
    };

    /// <summary>
    /// D3 and D7: the kernel changes must reach no carrier that existed before them. Mutation that turns
    /// this red: drop the "if (!s.Spec.HoldFacing)" guard's negation (arc-owner-walking freezes its
    /// facing), or admit a Point target at uPrev without the far-intersection test, or route every
    /// carrier through the capped list (ties re-sort), or perturb any solve by one ulp.
    /// </summary>
    [Fact]
    public void UncappedCarriersAreUnchanged()
    {
        var got = Fingerprint();
        // Every moved contact is listed, not just the first, so a failure names every case it reached.
        var moved = new List<string>();
        for (var i = 0; i < Math.Min(got.Count, Reference.Length); i++)
            if (Reference[i] != got[i]) moved.Add($"#{i}: reference {Reference[i]} / now {got[i]}");
        foreach (var m in moved) _out.WriteLine(m);
        Assert.True(moved.Count == 0,
            $"{moved.Count} of {Reference.Length} contacts moved; first {moved.FirstOrDefault()}");
        Assert.Equal(Reference.Length, got.Count);
    }

    // ---- D8: HoldFacing ---------------------------------------------------------------------------

    /// <summary>
    /// An owner-anchored carrier whose owner walks 0.1 tile and turns 10 degrees per tick. With
    /// HoldFacing it follows the walk and keeps the facing it was spawned with; without it, both
    /// track - today's rule, still the default for every enemy, skill and channel. Fails if the
    /// re-seat writes the facing regardless (the steering lever is back), or stops writing the
    /// position (the swing would detach from the body).
    /// </summary>
    [Fact]
    public void HoldFacingFollowsPositionNotFacing()
    {
        foreach (var hold in new[] { true, false })
        {
            var sys = new SweepSystem { Poses = Walker() };
            var inst = sys.Spawn(new SweepSpec
            {
                Kind = SweepKind.Arc, Anchor = SweepAnchor.Owner, FacingDeg = 0, ArcDegrees = 90,
                Radius = 2.0, DurationMs = 360, OwnerId = "player", HoldFacing = hold,
            });
            for (var call = 1; call <= 12; call++)
            {
                sys.Step(Tick, Array.Empty<Hurtbox>());
                Assert.Equal(0.1 * call, inst.Spec.OriginX, 12);
                Assert.Equal(0.0, inst.Spec.OriginY, 12);
                Assert.Equal(hold ? 0.0 : 10.0 * call, inst.Spec.FacingDeg, 12);
            }
        }
    }

    // ---- D7(a): capped carriers admit by contact order ---------------------------------------------

    /// <summary>
    /// MaxTargets 1; two targets on the flight line at 3.0 and 3.15 (radius 0.4) whose near edges
    /// (2.30 and 2.45 tiles of travel, with the carrier's 0.3) fall inside ONE tick's stretch, the far
    /// one registered first. The near one must take the only slot, for a point and for a line. Fails on
    /// the old in-loop admission, which gave the slot to the first-registered (far) target. The mirrored
    /// pair pins the tie rule: identical u, so the ordinal id decides, whatever the registration order.
    /// </summary>
    [Fact]
    public void ACappedCarrierAdmitsByContactOrder()
    {
        foreach (var kind in new[] { SweepKind.Point, SweepKind.Line })
        {
            // 10 tiles in 10 ticks: one tile per tick, so tick 3 sweeps [2, 3] and holds both near edges.
            var spec = new SweepSpec
            {
                Kind = kind, Anchor = SweepAnchor.Fixed, FacingDeg = 0, Radius = 10.0,
                CarrierRadius = 0.3, DurationMs = 10 * Tick, MaxTargets = 1, OwnerId = "player",
            };
            var far = new Hurtbox("far", 0.4) { WorldX = 3.15, WorldY = 0.0 };
            var near = new Hurtbox("near", 0.4) { WorldX = 3.0, WorldY = 0.0 };
            var got = Run(spec, far, near);
            Assert.True(got.Count == 1, $"{kind}: {got.Count} contacts, expected exactly one");
            Assert.True(got[0].Contact.TargetId == "near",
                $"{kind}: the capped carrier spent its slot on '{got[0].Contact.TargetId}', registered first, " +
                "not on the target it reached first");
            Assert.Equal(3, got[0].Tick);

            var tie = spec.Clone();
            var b = new Hurtbox("b", 0.4) { WorldX = 3.0, WorldY = 0.2 };
            var a = new Hurtbox("a", 0.4) { WorldX = 3.0, WorldY = -0.2 };
            var tied = Run(tie, b, a);
            Assert.Single(tied);
            Assert.Equal("a", tied[0].Contact.TargetId);
        }
    }

    /// <summary>Run a fresh copy of <paramref name="spec"/> to completion; every contact with its tick (1-based).</summary>
    private static List<(int Tick, ContactEvent Contact)> Run(SweepSpec spec, params Hurtbox[] targets)
    {
        var sys = new SweepSystem();
        sys.Spawn(spec.Clone());
        var all = new List<(int, ContactEvent)>();
        for (var tick = 1; tick <= 1000 && sys.Active.Count > 0; tick++)
            foreach (var c in sys.Step(Tick, targets)) all.Add((tick, c));
        return all;
    }

    // ---- D7(b): an arrow at capacity is finished ---------------------------------------------------

    /// <summary>
    /// The non-piercing arrow is Finished and gone from Active on the very tick of its first contact,
    /// well short of its 833 ms flight, so the target behind is never touched. A piercing arrow
    /// (MaxTargets 0) hits both and flies to DurationMs. Fails if the finish rule is deleted (the
    /// arrow is drawn flying on through the enemy it struck) or applied to an uncapped carrier.
    /// </summary>
    [Fact]
    public void AnArrowAtCapacityIsFinished()
    {
        var front = new Hurtbox("front", 0.4) { WorldX = 4.0, WorldY = 0.0 };
        var behind = new Hurtbox("behind", 0.4) { WorldX = 6.0, WorldY = 0.0 };
        var targets = new[] { front, behind };

        var sys = new SweepSystem();
        var arrow = sys.Spawn(SweepCompiler.FromProjectile(Arrow(), "player", 0, 0, 0, 0));
        var hits = new List<string>();
        var ticks = 0;
        while (sys.Active.Count > 0 && ticks < 1000)
        {
            ticks++;
            var c = sys.Step(Tick, targets);
            hits.AddRange(c.Select(x => x.TargetId));
            if (c.Count > 0)
            {
                Assert.True(arrow.Finished, "the arrow struck its one target but is not Finished");
                Assert.DoesNotContain(arrow, sys.Active);
                Assert.True(arrow.ElapsedMs < arrow.Spec.DurationMs,
                    $"the arrow was finished by its flight time ({arrow.ElapsedMs:F1} ms), not by its hit");
            }
        }
        Assert.Equal(new[] { "front" }, hits);

        var pierceSys = new SweepSystem();
        var pierce = pierceSys.Spawn(SweepCompiler.FromProjectile(Arrow(piercing: true), "player", 0, 0, 0, 0));
        Assert.Equal(0, pierce.Spec.MaxTargets);
        var pierced = new List<string>();
        ticks = 0;
        while (pierceSys.Active.Count > 0 && ticks < 1000)
        {
            ticks++;
            pierced.AddRange(pierceSys.Step(Tick, targets).Select(x => x.TargetId));
        }
        Assert.Equal(new[] { "front", "behind" }, pierced);
        Assert.True(pierce.ElapsedMs >= pierce.Spec.DurationMs,
            $"the piercing arrow stopped at {pierce.ElapsedMs:F1} ms of its {pierce.Spec.DurationMs:F1}");
        // ...and stopped on the first tick that reached it, by the expiry rule, not by the capacity rule.
        // (Fifty sixtieths sum to a hair under 833.33 ms in doubles, so the expiring tick is the 51st;
        // the assertion is on elapsed time, which is what the rule reads.)
        Assert.True(pierce.ElapsedMs - Tick < pierce.Spec.DurationMs,
            $"the piercing arrow outlived its flight: {pierce.ElapsedMs:F3} ms after {ticks} ticks");
    }

    // ---- D6/D7(c): the arrow against Python's projectile -------------------------------------------

    /// <summary>Python's projectile (the Core port, 60 Hz) fired from the origin along +x: does it ever
    /// touch a target standing at (tx, ty) - or, with <paramref name="closing"/> > 0, walking toward the
    /// archer at that speed (tiles/s), moved after every tick?</summary>
    private static bool PythonHits(double tx, double ty, double targetRadius, double closing = 0)
    {
        var hs = new HitboxSystem();
        var hb = hs.RegisterHurtbox("t", targetRadius);
        hb.WorldX = tx; hb.WorldY = ty;
        var ps = new ProjectileSystem(hs);
        ps.Spawn(Arrow(), (0, 0), 0.0, "player", new Dictionary<string, object?>());
        for (var tick = 0; tick < 400 && ps.Count > 0; tick++)
        {
            if (ps.Update(Tick).Count > 0) return true;
            hb.WorldX -= closing * Tick / 1000.0;
        }
        return false;
    }

    /// <summary>The kernel's arrow under exactly the same conditions as <see cref="PythonHits"/>.</summary>
    private static bool KernelHits(double tx, double ty, double targetRadius, double closing = 0)
    {
        var hb = new Hurtbox("t", targetRadius) { WorldX = tx, WorldY = ty };
        var targets = new[] { hb };
        var sys = new SweepSystem();
        sys.Spawn(SweepCompiler.FromProjectile(Arrow(), "player", 0, 0, 0, 0));
        for (var tick = 0; tick < 400 && sys.Active.Count > 0; tick++)
        {
            if (sys.Step(Tick, targets).Count > 0) return true;
            hb.WorldX -= closing * Tick / 1000.0;
        }
        return false;
    }

    /// <summary>
    /// Stationary coverage: a 0.05-tile grid of target centres (radius 0.4) over x in [-1.5, 12],
    /// y in [-1.5, 1.5], through the Python port and through FromProjectile + SweepSystem. The kernel
    /// may cover a little more (it tests the spawn tick and the final stretch, which Python never
    /// tests) but must lose almost nothing. Floors: lost &lt; 1% of both, region &lt; 1.10x,
    /// agreement &gt; 0.90. Fails if the arrow's numbers drift from Python's (a 0.5-tile melee stub
    /// covers a sliver), or if the Point solve starts dropping or inventing targets wholesale.
    /// </summary>
    [Fact]
    public void ArrowCoversWhatThePythonProjectileCovered()
    {
        int both = 0, lost = 0, gained = 0, gainedNear = 0, gainedFar = 0;
        for (var gx = -150; gx <= 1200; gx += 5)
        for (var gy = -150; gy <= 150; gy += 5)
        {
            var tx = gx / 100.0;
            var ty = gy / 100.0;
            var py = PythonHits(tx, ty, 0.4);
            var k = KernelHits(tx, ty, 0.4);
            if (py && k) both++;
            else if (py) lost++;
            else if (k)
            {
                gained++;
                if (tx < 1.0) gainedNear++;        // the spawn tick: Python never tests p(0)
                else if (tx > 9.0) gainedFar++;    // the last stretch: Python despawns before testing it
            }
        }
        var region = (double)(both + gained) / Math.Max(1, both + lost);
        var agreement = (double)both / Math.Max(1, both + lost + gained);
        _out.WriteLine($"arrow vs python: both={both} lost={lost} gained={gained} region x{region:F3} " +
                       $"agreement={agreement:P1} (gained near the bow {gainedNear}, at the end of the flight " +
                       $"{gainedFar}, along the flanks {gained - gainedNear - gainedFar})");

        Assert.True(lost < 0.01 * both, $"the arrow loses {lost} of {both} cells Python's projectile hits");
        Assert.True(region < 1.10, $"the arrow's region ballooned to x{region:F3} of Python's");
        Assert.True(agreement > 0.90, $"agreement {agreement:P1} is below the 90% floor");
    }

    /// <summary>
    /// Approaching targets (fact 14): radius 0.4 and 0.8, starting 9 tiles dead ahead, closing head-on
    /// at 1.0, 2.4, 2.8 and 4.0 tiles/s (slime/golem to inferno_drake), over 60 start phases (fractions
    /// of one tick's relative travel) x lateral offsets 0, 0.05, ..., 0.65. The target moves between
    /// Step calls, and the same motion feeds the Python port. EVERY case the Python port hits, the
    /// kernel hits. Mutation: routing SweepKind.Point back to SweepContact.Line drops 8-25% of them
    /// (the target steps from just ahead of the tip to just behind it within one tick).
    /// </summary>
    [Fact]
    public void ArrowHitsAnApproachingTarget()
    {
        var failures = new List<string>();
        var misses = new List<string>();
        foreach (var radius in new[] { 0.4, 0.8 })
        foreach (var speed in new[] { 1.0, 2.4, 2.8, 4.0 })
        {
            var relativePerTick = (12.0 + speed) * Tick / 1000.0;
            int pyHits = 0, lostCount = 0, gainedCount = 0;
            for (var phase = 0; phase < 60; phase++)
            for (var lane = 0; lane <= 13; lane++)
            {
                var tx = 9.0 + relativePerTick * phase / 60.0;
                var ty = lane * 0.05;
                var py = PythonHits(tx, ty, radius, speed);
                var k = KernelHits(tx, ty, radius, speed);
                if (py) pyHits++;
                if (py && !k)
                {
                    lostCount++;
                    if (failures.Count < 5) failures.Add($"r{radius} v{speed} phase {phase} lane {ty:F2}");
                }
                if (k && !py) gainedCount++;
            }
            _out.WriteLine($"r{radius:F1} closing {speed:F1} t/s: python hits {pyHits}/840, kernel lost " +
                           $"{lostCount}, gained {gainedCount}");
            if (lostCount > 0) misses.Add($"r{radius} at {speed} t/s: {lostCount} of {pyHits}");
        }
        // Asserted after every speed has run, so a failure reports the whole table, not its first row.
        Assert.True(misses.Count == 0,
            $"the arrow misses approaching targets Python's projectile hits: {string.Join("; ", misses)} " +
            $"(first cases: {string.Join("; ", failures)})");

        // The other half of the rule: the Point solve admits a late target only while its circle still
        // reaches the stretch flown THIS tick (far intersection >= uPrev). A target that becomes
        // hittable in the lane BEHIND the arrow - here, invulnerable until the tip is past 5 tiles,
        // then standing at 2 - is not hit. Without the far test it would be struck at uPrev: a phantom
        // hit three tiles behind the arrow, which no stationary or approaching case above can see.
        var late = new Hurtbox("late", 0.4) { WorldX = 2.0, WorldY = 0.0, Invulnerable = true };
        var behindLane = new[] { late };
        var sys = new SweepSystem();
        var arrow = sys.Spawn(SweepCompiler.FromProjectile(Arrow(), "player", 0, 0, 0, 0));
        var phantom = new List<double>();
        for (var tick = 0; tick < 400 && sys.Active.Count > 0; tick++)
        {
            if (arrow.UNow * arrow.Spec.Radius > 5.0) late.Invulnerable = false;
            phantom.AddRange(sys.Step(Tick, behindLane).Select(c => c.ContactParam * arrow.Spec.Radius));
        }
        Assert.True(phantom.Count == 0,
            $"the arrow struck a target 3 tiles behind its tip, at {string.Join(", ", phantom.Select(d => d.ToString("F2")))} tiles");
    }

    /// <summary>
    /// The compiled carrier carries Python's arrow, not a melee stub: Point, Fixed (an arrow does not
    /// follow the archer), travel 10, radius 0.3, flight 833.33 ms (10 tiles at 12 tiles/s), one target
    /// unless piercing, from the given origin and facing.
    /// </summary>
    [Fact]
    public void FromProjectileCompilesThePythonNumbers()
    {
        var s = SweepCompiler.FromProjectile(Arrow(), "player", 1.5, -2.0, 0.75, 37.0);
        Assert.Equal(SweepKind.Point, s.Kind);
        Assert.Equal(SweepAnchor.Fixed, s.Anchor);
        Assert.Equal(SweepEase.Linear, s.Ease);
        Assert.Equal(10.0, s.Radius, 12);
        Assert.Equal(0.3, s.CarrierRadius, 12);
        Assert.Equal(833.33, s.DurationMs, 2);
        Assert.Equal(1, s.MaxTargets);
        Assert.Equal("player", s.OwnerId);
        Assert.Equal((1.5, -2.0, 0.75, 37.0), (s.OriginX, s.OriginY, s.OriginZ, s.FacingDeg));
        Assert.False(s.HoldFacing);
        Assert.False(s.WeaponFx);

        Assert.Equal(0, SweepCompiler.FromProjectile(Arrow(piercing: true), "player", 0, 0, 0, 0).MaxTargets);

        // Flight time is travel over speed: a 5-tile, 10-tiles/s bolt flies 500 ms.
        var bolt = new ProjectileDefinition { MaxRange = 5.0, Speed = 10.0, HitboxRadius = 0.2 };
        Assert.Equal(500.0, SweepCompiler.FromProjectile(bolt, "x", 0, 0, 0, 0).DurationMs, 9);
    }
}
