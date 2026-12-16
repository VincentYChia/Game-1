using System.Globalization;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// H4b (PLAN_DELTA row H4b; checkpoint B's call B3: "No V fuse: the held joint's contact shade as a row"). The plan's
/// fallback for H4's joint metric missing its floor at V -- a geometric fuse, honoured only at V (review4's held
/// spike) -- was overruled: H7 found the T4 guard's block-to-arm joint had no notch to fillet (0.00 px at V), only a
/// shade too faint (8.3%, under H4's 10% floor). So H4b is ONE row instead: <c>weapon-parts-shared.json</c>
/// <c>jointShade.strength</c>, read by <c>HeldBuilder.ContactShade</c> only at V, which <see cref="WeaponPartsConfig"/>
/// bounds to [1.0, 4.0] and defaults to 1.0 (the floor: today's bytes) when absent.
///
/// THIS FILE judges H4b's own done-when, against H4's OWN metric (<see cref="HeldRepresentativesTests.JointMetric"/>,
/// <see cref="HeldRepresentativesTests.Darkening"/>: same assembly, internal, H4b introduces no second measurement):
/// the T4 joint clears the 10% floor at V through the row alone; T2 and T3 still pass; LOD0 is byte-equal; no fuse
/// (no geometry move, at V or LOD0) is built. Two catalogs are composed from the real loaders (H4-1's own method:
/// a fixture is a ROW, never a hand-built spec): <c>Shipped</c> (the real <c>jointShade.strength</c>, today 1.6) and
/// <c>Floor</c> (the same shared file with the row forced to 1.0, H4b's own floor -- what every build looked like
/// before this row existed), so every assertion below is a comparison of two REAL compositions, not a guess at what
/// the strength multiplier would do.
/// </summary>
public sealed class HeldJointShadeTests(ITestOutputHelper output)
{
    private static readonly Lazy<(WeaponModelsCatalog Shipped, WeaponModelsCatalog Floor)> Catalogs = new(() =>
        (HeldFixtureKit.Catalog(), HeldFixtureKit.Catalog(shared: s => s["jointShade"]!["strength"] = 1.0)),
        LazyThreadSafetyMode.ExecutionAndPublication);

    private static (PeopleArrays V, HeldBuilder.HeldVReport Report) BuildV(WeaponModelsCatalog weapons, int tier)
    {
        var spec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(tier), weapons);
        var v = HeldBuilder.BuildV(spec, weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, out var rep, HeldBuildKit.Palette, HeldBuildKit.Muted);
        return (v, rep);
    }

    private static HeldMeshes BuildLod0(WeaponModelsCatalog weapons, int tier)
    {
        var spec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(tier), weapons);
        return HeldBuilder.Build(spec, weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);
    }

    /// <summary>The shipped row strengthens (above the 1.0 floor) and stays inside the owner's ceiling: a row that
    /// read 1.0 would have nothing to darken the joint with, and the parser already refuses anything past 4.0
    /// (<see cref="WeaponPartsConfigTests.JointShadeIsRedOnItsFixture"/>).</summary>
    [Fact]
    public void TheSharedRowReadsAboveTheFloor()
    {
        var strength = Catalogs.Value.Shipped.Parts!.JointShadeStrength;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[heldjointshade] weapon-parts-shared.json jointShade.strength = {strength}"));
        Assert.True(strength > 1.0, "H4b's row must strengthen V, else the joint is never darkened");
        Assert.True(strength <= 4.0, "the owner's ceiling (WeaponPartsConfig.ParseFile)");
        Assert.Equal(1.0, Catalogs.Value.Floor.Parts!.JointShadeStrength);
    }

    /// <summary>
    /// H4b's own done-when, read through H4's metric (valley/drawn, request H4-5's recorded decision): at V, the
    /// shipped row clears H4's 10% floor on T2, T3 AND T4 (T2/T3 already did at the floor, H7's reading; the row
    /// only strengthens, by construction -- <c>strength &gt; 1.0</c> can only darken further -- so it cannot turn a
    /// pass into a fail). T4 is also shown MISSING the floor under the unstrengthened build, so the row, not some
    /// other change on this tree, is what clears it.
    /// </summary>
    [Fact]
    public void TheT4JointClearsTheFloorAtVThroughTheRowAndT2T3StillPass()
    {
        foreach (var tier in new[] { 2, 3, 4 })
        {
            var (floorV, floorRep) = BuildV(Catalogs.Value.Floor, tier);
            var (shipV, shipRep) = BuildV(Catalogs.Value.Shipped, tier);
            var floorSpec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(tier), Catalogs.Value.Floor);
            var shipSpec = HeldFixtureKit.Compose(HeldFixtureKit.Sword(tier), Catalogs.Value.Shipped);
            var floorJ = HeldRepresentativesTests.JointMetric(floorV, floorRep.Side!, floorSpec)!;
            var shipJ = HeldRepresentativesTests.JointMetric(shipV, shipRep.Side!, shipSpec)!;
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[heldjointshade] T{tier} V: floor (strength 1.0) darkening {floorJ.DarkeningDrawn:0.0%} -> shipped darkening {shipJ.DarkeningDrawn:0.0%} (H4's floor {HeldRepresentativesTests.DarkeningMin:0%})"));
            Assert.True(shipJ.DarkeningDrawn >= HeldRepresentativesTests.DarkeningMin,
                $"T{tier} V: the shipped row's darkening {shipJ.DarkeningDrawn:0.0%} misses H4's floor");
            if (tier == 4)
                Assert.True(floorJ.DarkeningDrawn < HeldRepresentativesTests.DarkeningMin,
                    $"T4 V: the unstrengthened build ({floorJ.DarkeningDrawn:0.0%}) must itself miss the floor, or this test cannot show the row is what clears it (H7's reading: 8.3%)");
        }
    }

    /// <summary>
    /// LOD0 is byte-equal (H4b's done-when, literally): the shipped row and the floor build IDENTICAL LOD0 bytes --
    /// positions, colours (where the AO/contact-shade channel lives) and triangle indices -- for every shipped tier,
    /// because <c>HeldBuilder.Channels</c> strengthens <c>ContactShade</c> only when its level is V
    /// (<c>GearGrammar.DetailLevel.V</c>); LOD0's call always passes <c>strengthen: false</c>, which reads strength
    /// 1.0 regardless of the row, reproducing exactly the float-to-byte path <c>ContactShade</c> ran before H4b.
    /// </summary>
    [Fact]
    public void Lod0IsByteEqualBetweenTheFloorAndTheShippedRow()
    {
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            var floorLod0 = BuildLod0(Catalogs.Value.Floor, tier).Lod0;
            var shipLod0 = BuildLod0(Catalogs.Value.Shipped, tier).Lod0;
            Assert.Equal(floorLod0.Core.Positions.Length, shipLod0.Core.Positions.Length);
            Assert.True(floorLod0.Core.Positions.SequenceEqual(shipLod0.Core.Positions), $"T{tier}: LOD0 positions moved");
            Assert.True(floorLod0.Core.Colors.SequenceEqual(shipLod0.Core.Colors), $"T{tier}: LOD0 colours (the AO/contact-shade channel) moved");
            Assert.True(floorLod0.Core.IndicesCcw.SequenceEqual(shipLod0.Core.IndicesCcw), $"T{tier}: LOD0 indices moved (a fuse would add or reorder triangles)");
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[heldjointshade] T{tier} LOD0: {floorLod0.Core.Positions.Length} vertices, {floorLod0.Core.IndicesCcw.Length / 3} triangles, byte-equal between the floor and the shipped row"));
        }
    }

    /// <summary>
    /// No fuse is built (H4b's done-when, the other half): V's own GEOMETRY -- positions and triangle indices, never
    /// only the colour channel -- is unchanged by the row too, for every shipped tier. A geometric fuse (the plan's
    /// rejected fallback, checkpoint B's B3) would move vertices or add triangles at the joint to fillet its notch;
    /// H4b moves only COLOR.a (the contact shade), which this test shows DOES move, so the row is not a no-op.
    /// </summary>
    [Fact]
    public void VsGeometryIsUnchangedByTheRowOnlyItsColourMoves()
    {
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            var (floorV, _) = BuildV(Catalogs.Value.Floor, tier);
            var (shipV, _) = BuildV(Catalogs.Value.Shipped, tier);
            Assert.True(floorV.Core.Positions.SequenceEqual(shipV.Core.Positions), $"T{tier}: V positions moved (a fuse would reshape the joint)");
            Assert.True(floorV.Core.IndicesCcw.SequenceEqual(shipV.Core.IndicesCcw), $"T{tier}: V indices moved (a fuse would add triangles)");
            Assert.False(floorV.Core.Colors.SequenceEqual(shipV.Core.Colors), $"T{tier}: V colours did NOT move -- the row has no measurable effect");
        }
    }
}
