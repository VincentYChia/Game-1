namespace Game1.Visual.Tests;

/// <summary>
/// The switches every people-and-gear test agrees on (PEOPLE_AND_GEAR_BUILD_SPEC section 11 "How a test waits for
/// work it does not own"; modelled on <see cref="BodyTestGates"/>, fact 84). Created by W1a; later tasks add cases
/// that carry these switches and edit this file only where section 14 names it (W2c and W4e, one line each).
///
/// Why each switch exists:
///   * Tasks of one wave run in parallel sandboxes on disjoint files (section 14 rules), so a test that needs a
///     sibling task's work in the same wave cannot pass in its own sandbox. It carries the gate trait; sandboxes run
///     dotnet test --filter "People!=Gate"; the wave gate runs everything. Today's gated cases: W1b's
///     PeoplePoseTests cases that build a people base body (RunHasAFlightPhase, StrafePlantsSideways,
///     HiltGripLandsOnTheGrip, BowHandAtTheNock, BowAimFollowsTheDraw, RestSplayHangsTheArm), which need W1c's
///     PeopleKit.BaseRecipe. CameraYawZeroFacesMinusZ and LayersSkipMissingJoints run on enemy rigs and are not
///     gated.
///   * xunit 2.8.1 has no runtime skip: a case that needs a later wave's tuning and simply returned early would
///     report a pass it never earned, so it is parked with an attribute Skip that names the task that clears it,
///     and that task sets the constant to null as its one edit here. The fixture cases of the same tests run
///     unskipped from the start, so the machinery is proven before the data is tuned.
/// </summary>
public static class PeopleTestGates
{
    /// <summary>The trait every in-wave integration case carries: [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)].</summary>
    public const string Trait = "People";

    /// <summary>The trait value that marks an in-wave integration case (filtered out by --filter "People!=Gate").</summary>
    public const string Gate = "Gate";

    /// <summary>
    /// [Fact(Skip = PeopleTestGates.KitTuningSkip)] on every SHIPPED-KIT case of W2d (T4's visibility half and its
    /// distance replica ThirdStepChangesTheOutline, T11, T13, T22, T29, T30 run against the shipped
    /// humanoid-kit.json). W2c tunes the kit and sets this to null.
    ///
    /// Revision 3 (spec 11, S8a): from S8a this parks the PLANOMAN shipped-kit cases only (the player's race on the
    /// heroic G, T39's Planoman rows among them, which W2c re-measures); every shipped case over the other races carries
    /// <see cref="RaceTuningSkip"/> instead, because W2c tunes Planoman's numbers and W2e the races', so one clearing
    /// must never unpark the other's cases.
    /// </summary>
    public const string? KitTuningSkip = "tuned by W2c";

    /// <summary>
    /// [Fact(Skip = PeopleTestGates.ViewmodelTuningSkip)] on every SHIPPED-VIEWMODEL case of W4a's
    /// ViewmodelFramingTests (T7's targets on the shipped viewmodel.json). W4e tunes the anchors and sets this to null.
    /// </summary>
    public const string? ViewmodelTuningSkip = "tuned by W4e";

    /// <summary>
    /// Revision 3 (spec 11, added by S4): [Fact(Skip = PeopleTestGates.RaceDataSkip)] on every SHIPPED-RACE case of
    /// RaceBaseTests (the 24 base recipes, T31 on every race and build, S7b's stature and wing-apex rows, and
    /// RolePropsFitEveryRace on the shipped kit), which need the four races' data that S7b and S7c write. Their fixture
    /// half runs on S1a's toy-race kit from S4. S7c sets this to null.
    /// </summary>
    public const string? RaceDataSkip = null;

    /// <summary>
    /// Revision 3 (spec 11, added by S8a): [Fact(Skip = PeopleTestGates.RaceTuningSkip)] on every SHIPPED-RACE case of
    /// S8a's and S8b's suites: the per-race loops of T13 (each race's envelope, information), T22, T29 and T30 on the
    /// shipped kit (EnvelopeTests, ClearanceTests, NoPokeThroughTests, FitTests), and T37, T39's race rows, T40 and T41's
    /// shipped half (S8b). Their machinery runs unskipped on S1a's toy-race fixture kit from S8a and S8b. W2e tunes the
    /// four races' numbers and sets this to null.
    /// </summary>
    public const string? RaceTuningSkip = "tuned by W2e";
}
