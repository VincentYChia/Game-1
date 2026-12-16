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
///
/// Revision 4 (spec 11.4, 14.1.2.4, D162, D180; F1a). The build from W2c onward runs as two tracks in full-clone
/// sandboxes, so the one "People" trait no longer says WHICH sibling a gated case waits on: ArmorTestGates (Armor=Gate,
/// LayerTuningSkip) and WeaponTestGates (Held=Gate, HeldTuningSkip) carry the tracks' own, and this file keeps the
/// people-wide ones. Sandboxes run --filter "People!=Gate&amp;Armor!=Gate&amp;Held!=Gate"; each step's close runs the trait
/// cases. Ownership by step (spec 14.1.2.4): F1a writes this file; LC1 may set RaceTuningSkip to null (its one edit);
/// AR8 deletes LegacyKitSkip with the legacy gear half; I2 clears ViewmodelTuningSkip.
///
/// LC8 (2026-10-16, the owner's CP1 answers). Two people-wide parkings that lived beside these switches are gone, and no
/// new switch replaces them here. (1) RaceSilhouetteTests' PlanomanWithinSkip is retired: the owner answered its question ("Builds are a distance
/// read"), T37's within-race floor now holds only figures of one build, and every row T37 gates is gated whole
/// (RaceSilhouetteTests.RetiredPlanomanPairs writes the reason down). (2) RaceBudgetTests' shipped case no longer carries
/// the gate trait and no longer fails on a count: the owner's rule "for now I want the absolute highest fidelity
/// possible ... we can always downgrade later" makes every vertex and LOD budget a MEASUREMENT TO REPORT, never a gate that
/// a tuner would turn green by cutting visual detail. So a later people-and-gear case over a vertex count prints it beside
/// its reference (and names any overage the owner accepted) instead of parking on a skip or a trait here; the LOD
/// machinery stays, so a downgrade remains a data edit when the owner asks for one.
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
    ///
    /// Revision 4 (D162, F1a): W2c cleared this and its done-when was not met; its tuning of the legacy kit is
    /// superseded, so nothing will ever set it again. It stays null and marks the Planoman shipped-kit cases that are
    /// GREEN on the legacy kit as W2c left it (they run in every sandbox and gate every merge until AR8 re-types them for
    /// the layered kit); each case W2c left red was moved to <see cref="LegacyKitSkip"/>, by name, in F1a's records.
    /// </summary>
    public const string? KitTuningSkip = null;

    /// <summary>
    /// Revision 4 (spec 11.4, D162; added by F1a): [Fact(Skip = PeopleTestGates.LegacyKitSkip)] on every Planoman
    /// shipped-kit case that is red on the LEGACY kit for a reason no machinery fix closes: the cross-slot rigid conflicts
    /// of the random outfits (W2c-F2), the estimate-model rows of section 9.1 (W2c-F4), T29's gait residue in thin shells
    /// (W2c-F5), T22's two role-preset rows at 0.011, and T30's 36 ear rows on the long and square heads (what stays of
    /// W2c-F3 once a covered vertex inside the piece's own cut is not owed). And (review-2 note 1) every case that dresses
    /// a RACE in the legacy gear (T22, T29 and T30's race loops, T13's race envelope report, the race-only families' T4):
    /// LC1 tunes only the races' bodies and cannot make them green, and AR6 replaces that gear with the layered kit fitted
    /// by rules, so they too wait on the legacy kit's retirement, never on LC1. The legacy kit stays exactly as W2c left
    /// it behind LookContext.GearPath = Legacy (D127, D157), because tuning a path the cut-over deletes is wasted work
    /// (D162); the layered kit that replaces it is gated by its own tests (T44-T60) and AR7 tunes it. AR8 removes the
    /// legacy gear half, re-types or deletes each parked case, and deletes this constant, so a parked case can never
    /// outlive the kit it measured. Each parked case and its measured miss is named in scratchpad/w13/appendixA/F1a.md.
    /// </summary>
    public const string? LegacyKitSkip = "superseded by the layered kit; retired at AR8";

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
    ///
    /// Revision 4 (D163, F1a): W2e was stopped after its first edit, which set this to null with no tuning behind it, and
    /// unparked ten race cases that then failed (fact 155). F1a restores it. W2e's work is split: LC1 tunes the four
    /// races' bodies and sets this to null as its one edit here (its done-when), and AR6v-AR6s fit the layered armor to
    /// each people by rules. So (review-2 note 1) this parks only the races' BODY cases, the ones LC1 can make green:
    /// RaceSilhouetteTests (T37), RaceHitTests (T39, T41) and RaceFitTests' shipped-race cases, which LC1 splits (its
    /// bare rows stay here; its worn rows go to LegacyKitSkip for AR6c). Every case that dresses a race in the legacy gear
    /// is on <see cref="LegacyKitSkip"/>.
    /// </summary>
    public const string? RaceTuningSkip = null;
}
