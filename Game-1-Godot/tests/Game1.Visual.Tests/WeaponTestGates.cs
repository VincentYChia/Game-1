namespace Game1.Visual.Tests;

/// <summary>
/// The weapons track's switches (PEOPLE_AND_GEAR_BUILD_SPEC revision 4: 11.4, 11.4.2, 14.1.2.4, 14.1.3's rules; RV4-32;
/// created by F1a, written by the weapons track WE from then on). The twin of <see cref="ArmorTestGates"/>; the
/// people-wide switches stay in PeopleTestGates. Like it, this file is compiled into BOTH test suites (Game1.Core.Tests
/// links it, review-2 note 2), because held cases live in both; it stays plain constants that name nothing of either.
///
/// Why a trait per track: the held grammar (track WE) is built beside the layered armor (track AR), each step's tasks in
/// their own sub-sandboxes on disjoint files. A test that needs a SIBLING task's work in the same step (the cross-chassis
/// cases, which read every chassis file WE3a-WE3e author in parallel; WE2h's slice capture over WE2a's builder) cannot pass
/// in its own sub-sandbox, so it carries [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)]. Every sandbox runs
/// dotnet test --filter "People!=Gate&amp;Armor!=Gate&amp;Held!=Gate", and the step's close (SC-WE2) and the track's merge
/// gate (MB) run the trait cases. The trait names which close owes the case, so the armor track's sandboxes never wait on
/// a held case and a held close never runs an armor case it cannot satisfy (RV4-32).
///
/// Why a skip: xunit 2.8.1 has no runtime skip, so a case that needs a LATER task's tuning and returned early would
/// report a pass it never earned. A shipped-data case of the held grammar (T61-T78's rows on the shipped
/// weapon-models.json v2 and weapon-parts-*.json) is parked with [Fact(Skip = WeaponTestGates.HeldTuningSkip)] until WE8
/// tunes the held items and sets the constant to null as its one edit here. Its fixture half runs unskipped from the task
/// that writes it.
/// </summary>
public static class WeaponTestGates
{
    /// <summary>The trait every in-step held-item integration case carries: [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)].</summary>
    public const string Trait = "Held";

    /// <summary>The trait value that marks an in-step held-item integration case (filtered out by --filter "Held!=Gate").</summary>
    public const string Gate = "Gate";

    /// <summary>[Fact(Skip = WeaponTestGates.HeldTuningSkip)] on every SHIPPED-HELD-DATA case that needs the held items'
    /// numbers tuned (spec 11.4.2, 14.1.5). WE8 tunes them and sets this to null.</summary>
    public const string? HeldTuningSkip = "tuned by WE8";
}
