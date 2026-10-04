using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// The kernel rules the weapon integration adds (spec WEAPON_INTEGRATION_SPEC.md, D7 and D8), and the
/// proof that every carrier that existed before them still lands exactly where it used to.
///
/// UncappedCarriersAreUnchanged pins a reference list captured from the kernel BEFORE the edit:
/// arc, disc, line and uncapped point sweeps over twelve stationary targets, every contact written as
/// (case, tick, rank, target, ContactParam bits, hit point bits). Any change to an uncapped carrier's
/// contacts - a different target, order, tick or even one bit of u - turns it red.
/// </summary>
public class SweepCarrierRulesTests
{
    private const double Tick = 1000.0 / 60.0;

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
        "arc-wide-inner-rev|15|0|t02|3FE8000000000000|4004CCCCCCCCCCCD|0000000000000000",
        "arc-owner-walking|0|0|t03|0000000000000000|3FBEBFF2632DF05A|BF8CD8EE5B7D7045",
        "arc-owner-walking|2|0|t01|3FC10647FDCC8928|40016E4DAD67C59C|BFB974F614493DBD",
        "arc-owner-walking|5|0|t00|3FCDA12F684BDA14|3FEB9CF33B9EB776|3FC84CF4E302F01F",
        "arc-owner-walking|5|1|t05|3FD0A599BE8552D8|3FFC5D4202EC7854|3FEDC14E288B593B",
        "arc-owner-walking|10|0|t06|3FDE87882E250F7D|3FD85B3E3ECB9CAA|4001C9059971E736",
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
        for (var i = 0; i < Math.Min(got.Count, Reference.Length); i++)
            Assert.True(Reference[i] == got[i],
                $"contact {i} moved: reference {Reference[i]} / now {got[i]}");
        Assert.Equal(Reference.Length, got.Count);
    }
}
