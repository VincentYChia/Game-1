namespace Game1.Visual.Tests;

/// <summary>
/// The armor track's switches (PEOPLE_AND_GEAR_BUILD_SPEC revision 4: 11.4, 14.1.2.4, 14.1.3's rules; RV4-32; created
/// by F1a, written by the armor track AR from then on). Modelled on PeopleTestGates, whose people-wide switches stay
/// where they are. This file is compiled into BOTH test suites (Game1.Core.Tests links it, review-2 note 2), because
/// armor cases live in both; it must therefore stay plain constants that name nothing of either project.
///
/// Why a trait per track: revision 4 builds the layered armor (track AR) and the held grammar (track WE) at the same time,
/// each step's tasks in their own sub-sandboxes on disjoint files, merged into the track sandbox only by the hash-checked
/// merge (14.1.2.2). A test that needs a SIBLING task's work in the same step (AR1b's toy outfit read through AR1a's
/// parser; AR4h's slice capture over AR2a's and AR2b's builders) cannot pass in its own sub-sandbox, so it carries
/// [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]. Every sandbox runs
/// dotnet test --filter "People!=Gate&amp;Armor!=Gate&amp;Held!=Gate", and the step's close (SC-AR1, SC-AR2, SC-AR3) and
/// the track's merge gate (MA) run the trait cases. One shared "People" trait would make the weapons track's sandboxes
/// filter out armor cases they could run, and an armor close would run weapons cases it cannot satisfy: the trait names
/// which close owes the case (RV4-32).
///
/// Why a skip: xunit 2.8.1 has no runtime skip, so a case that needs a LATER task's tuning and returned early would
/// report a pass it never earned. A shipped-data case of the layered kit (the outfits' T2, T4, T13, T22, T29 and T30 rows
/// on the shipped gear-outfits-*.json) is parked with [Fact(Skip = ArmorTestGates.LayerTuningSkip)] until AR7 tunes the
/// layered kit and sets the constant to null as its one edit here. Its fixture half runs unskipped from the task that
/// writes it, so the machinery is proven before the data is tuned.
/// </summary>
public static class ArmorTestGates
{
    /// <summary>The trait every in-step armor integration case carries: [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)].</summary>
    public const string Trait = "Armor";

    /// <summary>The trait value that marks an in-step armor integration case (filtered out by --filter "Armor!=Gate").</summary>
    public const string Gate = "Gate";

    /// <summary>[Fact(Skip = ArmorTestGates.LayerTuningSkip)] on every SHIPPED-LAYERED-KIT case that needs the layered kit's
    /// numbers tuned (spec 11.4, 14.1.4). AR7 tunes the layered kit and sets this to null.</summary>
    public const string? LayerTuningSkip = "tuned by AR7";
}
