using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// CR2 (the owner's 2026-12-09 catalog review: "exclude things like limbs, then count wings as a limb ... for a system
/// approach to different body shapes"; confirmed a scoped fix, not the full body-shape generalization): widens the
/// CANONICAL limb-group match, <see cref="BodyField.RoleIs"/>, from arm-or-leg to arm-or-leg-or-wing. That one function
/// backs both the host-rule vocabulary (<see cref="HostMap.RoleWords"/>) and the engine's <c>encloses</c> reading
/// (<see cref="AssetField.PeopleField.Encloses(IReadOnlyList{CoverCell})"/>, via <c>Body.RoleOf</c>), so widening it
/// here is the one edit that reaches both, for any race or creature, with no per-race authoring.
///
/// This file is deliberately separate from <c>BodyFieldTests.cs</c> (owned by an earlier row; CR2's glob adds new test
/// files only, never edits to it) and keeps its own, narrower scope: the exact function CR2 touched, pinned directly,
/// plus one anchor to real shipped content (Solteria's own <c>wing.R</c> bone) and one wingless-race regression check
/// (Planoman has no <c>Wing</c>-role bone at all, so the widened OR branch can never fire for it).
/// </summary>
public class WingLimbGroupTests
{
    private readonly ITestOutputHelper _out;
    public WingLimbGroupTests(ITestOutputHelper output) => _out = output;

    private static GearLayersConfig Cfg => LayeredBench.Toy.Config;

    private static readonly Lazy<HostMap> Map = new(() =>
    {
        var map = HostMap.Load(Env.Root);
        Assert.True(map.Errors.Count == 0, string.Join("\n", map.Errors));
        return map;
    });

    private static AssetField.PeopleField People(string race)
        => AssetField.PeopleField.Of(PeopleShipped.Kit.Value, new LayerBody(race, "standard", RaceTree.HeadsOf(PeopleShipped.Catalog.Value, race)[0]), Cfg, Map.Value);

    /// <summary>The exact widened condition, pinned over every <see cref="BoneRole"/>: <c>limb</c> now reads arm, every
    /// leg role (<see cref="BodyRules.IsLegRole"/>) and wing, and nothing else - an additive widening, never a loosened
    /// one (every non-limb role, Spine/Neck/Head/Jaw/Tail/Antenna/Mandible/Tendril/Tentacle/Stinger/Core, still reads
    /// false, exactly as before this row).</summary>
    [Fact]
    public void RoleIsLimbNowIncludesWingAndOnlyTheExpectedRoles()
    {
        var want = new HashSet<BoneRole> { BoneRole.Arm, BoneRole.LegFore, BoneRole.LegMid, BoneRole.LegHind, BoneRole.Leg, BoneRole.Wing };
        var checked_ = 0;
        foreach (var role in Enum.GetValues<BoneRole>())
        {
            var word = BodyField.RoleWord(role);
            var isLimb = BodyField.RoleIs(word, BodyField.LimbGroup);
            Assert.Equal(want.Contains(role), isLimb);
            checked_++;
        }
        _out.WriteLine($"checked {checked_} bone roles; limb group: {string.Join(", ", want.Select(BodyField.RoleWord).OrderBy(w => w, StringComparer.Ordinal))}");
        Assert.True(checked_ >= 10, $"only {checked_} bone roles were checked");
        Assert.True(BodyField.RoleIs(BodyField.RoleWord(BoneRole.Wing), BodyField.LimbGroup));
    }

    /// <summary>A plain role word is unaffected: "wing" still equals only "wing" when <paramref name="want"/> is not
    /// <c>limb</c> (RoleIs's first branch, <c>role == want</c>, is untouched by this row).</summary>
    [Fact]
    public void APlainRoleWordStillMatchesOnlyItself()
    {
        Assert.True(BodyField.RoleIs("wing", "wing"));
        Assert.False(BodyField.RoleIs("wing", "arm"));
        Assert.False(BodyField.RoleIs("arm", "wing"));
    }

    /// <summary>Anchor to real shipped content, no fixture: Solteria's own <c>wing.R</c>/<c>wing.L</c> bones (added by
    /// <c>humanoid-kit.json</c>'s solteria entry, role <c>Wing</c>) now group under <c>limb</c> through the exact same
    /// published <see cref="BodyField"/> the engine already builds for gear - the fix reaches Solteria with zero
    /// race-specific code or data, because <c>People(race).Body</c> is read generically for every race.</summary>
    [Fact]
    public void SolteriasOwnWingBonesGroupAsLimb()
    {
        var f = People("solteria");
        var wingBones = f.Body.Recipe.Bones.Where(b => b.Role == BoneRole.Wing).ToList();
        Assert.True(wingBones.Count >= 2, $"solteria should carry at least a wing.R and wing.L bone of role Wing; found {wingBones.Count}");
        foreach (var b in wingBones)
        {
            Assert.True(BodyField.RoleIs(BodyField.RoleWord(b.Role), BodyField.LimbGroup), $"{b.Id}'s role ({b.Role}) should group as limb");
            _out.WriteLine($"{b.Id}: role {b.Role} -> limb group: {BodyField.RoleIs(BodyField.RoleWord(b.Role), BodyField.LimbGroup)}");
        }
    }

    /// <summary>Regression anchor: a wingless race (Planoman) carries no <c>Wing</c>-role bone at all, so the widened
    /// OR branch in <see cref="BodyField.RoleIs"/> can never fire for it - the fix is additive for races that have
    /// wings and a no-op for races that do not, which is the "no regression on a wingless race" half of CR2's
    /// done-when.</summary>
    [Fact]
    public void AWinglessRaceCarriesNoWingRoleBoneSoTheWideningCannotAffectIt()
    {
        var f = People("planoman");
        Assert.Empty(f.Body.Recipe.Bones.Where(b => b.Role == BoneRole.Wing));
        _out.WriteLine($"planoman roles: {string.Join(", ", f.Body.Recipe.Bones.Select(b => b.Role).Distinct())}");
    }

    /// <summary>
    /// CLOSES the independent review's "major" finding on CR2 (2026-12-09): the three facts above pin the exact
    /// widened condition (<see cref="BodyField.RoleIs"/>) and anchor it to Solteria's real wing BONES, but none of
    /// them calls the function the row's own done-when names, <see cref="AssetField.PeopleField.Encloses(System.Collections.Generic.IReadOnlyList{CoverCell})"/>
    /// (the engine's gear-coverage-encloses-a-limb reading), with a wing-part <see cref="CoverCell"/> - the exact
    /// gap <c>BodyFieldTests.ANewTubeArchetypeEnclosesALimbByItsCoverageAlone</c> already closes for <c>leg.R</c>.
    ///
    /// It cannot be closed on REAL shipped content: today every Solteria wing part (<c>wing.blade.R</c>, its
    /// membranes, its feathers) RIDES a wing joint (<c>"rides": "wing.R.1"</c>); none FOLLOWS the wing bone directly
    /// (<c>"bone": "wing.R"</c>, the way <c>leg.R</c>/<c>arm.R</c> follow their own bones as a base-body skin tube),
    /// and <see cref="AssetField.PeopleField"/>'s <c>EnclosedGroups</c> only reaches its <c>Body.RoleOf</c> check
    /// (the one CR2 widens) past an earlier gate that requires exactly a bone-FOLLOWING <see cref="LoftDef"/>
    /// (<c>Geo.Parts[p] is LoftDef { Bone: {} }</c>) - a ridden part is skipped before that check ever runs. No
    /// shipped or toy <see cref="GearLayersConfig"/> declares a <c>wing.*</c> region either (<c>KitCatalogTests</c>
    /// line 839 pins the loader rejecting one as D0-4's own notice describes: "a wing part rides a joint no region
    /// rides"). Both are the same content-authoring gap CR2's row explicitly does not touch.
    ///
    /// So this fact wires a FIXTURE body: one wing bone (role Wing) and one part that FOLLOWS it directly, built by
    /// hand entirely in code - no content JSON is read, no race is touched, and no shipped text, hash or body moves.
    /// <c>BodyRecipeTests.Golden</c> already builds a hand-crafted bone-following <see cref="LoftDef"/> the
    /// identical way (<c>Ctrl</c> empty because <c>Bone</c> is set); this reuses that exact technique for a
    /// <c>Wing</c>-role bone instead of <c>Spine</c>. <see cref="BodyField"/> and <see cref="AssetField.PeopleField"/>
    /// both declare their one constructor <c>private</c>, so both are reached by the same reflection technique
    /// <c>BodyFieldTests.CoreEnclosesLimb</c> already uses for a Core-internal method (this file is linked straight
    /// into Game1.Visual.Tests, so every member above <c>private</c> is already plain same-assembly access; it is
    /// only <c>private</c> itself that still needs reflection, here as there). Both constructors rebuild everything
    /// <c>Encloses</c> reads (<c>Geo.Parts</c>, <c>Body.RoleOf</c>) fresh from the <see cref="BodyRecipe"/> passed
    /// in, so the empty landmark/region-site/host/role/notice collections passed alongside it are never read by the
    /// one method this fact exercises.
    ///
    /// The assertions mirror <c>BodyFieldTests.ANewTubeArchetypeEnclosesALimbByItsCoverageAlone</c>'s own tube/plate
    /// technique exactly (a full ring across a span encloses; a +/-45 degree plate at the same span does not, since
    /// <c>EnclosedGroups</c>' own &gt;180-degree-at-some-station test fails it) plus, as the review asked, a
    /// negative on a wholly unrelated part (a <c>Spine</c>-role tube, which groups as <c>torso</c>, never
    /// <c>limb</c>).
    /// </summary>
    [Fact]
    public void AHandBuiltWingPartEnclosesALimbThroughTheRealEnginesEnclosesFunction()
    {
        var spine = new BoneDef("spine", BoneRole.Spine, null, 0,
            new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 1f, 0f) }, new[] { 0 },
            FrameMode.Sagittal, new Vector3(1f, 0f, 0f), null, null, null);
        var wingBone = new BoneDef("wing.R", BoneRole.Wing, "spine", 0,
            new[] { new Vector3(0f, 0f, 0f), new Vector3(0f, 1f, 0.3f) }, new[] { 0 },
            FrameMode.Rmf, new Vector3(1f, 0f, 0f), null, null, null);

        // A bone-following tube part, Golden()'s own "torso" recipe exactly (Ctrl empty, Bone set): the Prof/Sag
        // values are never read by Encloses (it is not baked here), only Bone and the CoverCell's own span matter.
        static LoftDef TubePart(string id, string bone) => new(id, PartKind.Loft, Fuse.Auto, PartOp.Union, null, 0f, "skin",
            Array.Empty<RegionRule>(), null, bone, 0f, false, false, null, 0f, "",
            Array.Empty<Vector3>(), 0f, 1f, FrameMode.Rmf, new Vector3(1f, 0f, 0f),
            new[] { new ProfileKey(0f, 0.05f, 0.05f), new ProfileKey(1f, 0.05f, 0.05f) },
            Array.Empty<SagKey>(), 2f, CapKind.Round, CapKind.Round, 0f);

        var recipe = new BodyRecipe
        {
            EnemyId = "cr2_wing_fixture",
            Bones = new[] { spine, wingBone },
            Parts = new PartDef[] { TubePart("torso", "spine"), TubePart("wing.R", "wing.R") },
        };

        // BodyField's own constructor is private; its _bones field (what Body.RoleOf reads) is rebuilt from
        // recipe.Bones inside it regardless of what the other six arguments hold, so empty ones are exact, not a
        // shortcut (see the class summary above).
        var bodyCtor = typeof(BodyField).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Single();
        var body = (BodyField)bodyCtor.Invoke(new object[]
        {
            recipe, AssetField.PeopleField.Root,
            new Dictionary<string, BodyGeometry.BoneSpline>(),
            new Dictionary<string, IReadOnlyList<string>>(),
            new List<BodyLandmark>(),
            new Dictionary<string, IReadOnlyList<HostSite>>(),
            new List<string>(),
        });

        var geo = new PieceBuilder.BaseGeometry("cr2_wing_fixture", "standard", "none", recipe, new System.Text.Json.Nodes.JsonObject());

        var fieldCtor = typeof(AssetField.PeopleField).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Single();
        var field = (AssetField.PeopleField)fieldCtor.Invoke(new object[]
        {
            body, geo, CanonMap.Identity,
            new Dictionary<string, (string Part, double S, double Theta)>(),
            new Dictionary<string, List<(CoverCell Cell, string Side)>>(),
            new List<string>(),
        });

        static CoverCell[] Tube(string part) => new[] { new CoverCell(part, 0.2, 0.7, 0, 360, false) };
        static CoverCell[] Plate(string part) => new[] { new CoverCell(part, 0.2, 0.7, -45, 45, false) };

        Assert.Equal(new[] { BodyField.LimbGroup }, field.Encloses(Tube("wing.R")).ToArray());
        Assert.Empty(field.Encloses(Plate("wing.R")));
        Assert.DoesNotContain(BodyField.LimbGroup, field.Encloses(Tube("torso")));
        _out.WriteLine($"fixture wing.R tube encloses: [{string.Join(", ", field.Encloses(Tube("wing.R")))}]; "
                      + $"wing.R plate encloses: [{string.Join(", ", field.Encloses(Plate("wing.R")))}]; "
                      + $"torso tube encloses: [{string.Join(", ", field.Encloses(Tube("torso")))}]");
    }
}
