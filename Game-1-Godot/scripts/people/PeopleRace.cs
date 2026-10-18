using Game1.Core.Looks;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 3.6 revision 3, 5.10, D93; task S5): no `using Godot`, no GD.* call, no clock,
// no RNG. Linked into both visual test projects by the scripts/people/*.cs wildcard, so PeopleRaceTests runs exactly the
// grammar the game reads.

/// <summary>
/// What one reading of PEOPLE_RACE decided (D93): <see cref="Mode"/> is a race id of humanoid-kit.json, or
/// <see cref="PeopleRace.Mix"/>, or null (unset: every villager is drawn Planoman); <see cref="Warning"/> is the one
/// line an unreadable value earns, or null.
/// </summary>
public readonly record struct PeopleRaceSetting(string? Mode, string? Warning);

/// <summary>
/// PEOPLE_RACE=&lt;race&gt;|mix, THE ONE PARSER of the engine's race preview (spec 3.6 revision 3, D93; review finding
/// RV3R-29: it was once read in four places). Every villager is drawn Planoman until NPC data carries a race (gap #22),
/// and this override is the only other source of <c>NpcFacts.Race</c>: BuildNpcs (W5b, its one writer), PeopleLibrary's
/// prewarm (S5) and PeopleLab (S6) read it through here, never the variable; Core and the sim never read it at all.
/// Presentation only: it never reads or writes NPC data, and no capture sets it, so it changes no capture.
/// <para>
/// THE GRAMMAR. Trimmed and case-folded as PEOPLE_MODE is (" Versyn " asks for the Versyn). Null or blank is unset, with
/// no warning. "mix" draws a race per look seed by the races' population weights (world:116), through
/// <see cref="RaceTree.ForPreview"/>. A race the kit holds and did not refuse draws every villager of that race. Anything
/// else - a typo, a race the kit has not got yet (the shipped kit holds only Planoman until S7b writes the other four), a
/// race the kit refused - warns once and reads as unset: a villager drawn Planoman is today's game, while guessing which
/// race a typo meant, or composing a refused block, would draw a body no data asked for.
/// </para>
/// <para>
/// WHY THE PARSE TAKES THE KIT. Only the kit can tell a race from a typo ("versyn" is a race the day S7b writes it, "elf"
/// never is), and <see cref="RaceTree.ForPreview"/> throws on a word it does not know, by design: it trusts this parser to
/// have checked. The validity rule is the look functions' own (Core's internal LookRace.IsValid, restated here because it
/// is not visible outside Core): Planoman always, another race only when the kit holds it with no InvalidReason.
/// </para>
/// </summary>
public static class PeopleRace
{
    /// <summary>The variable's name.</summary>
    public const string Variable = "PEOPLE_RACE";

    /// <summary>The word that draws a race per look seed by the races' weights (D93).</summary>
    public const string Mix = "mix";

    private static readonly Lazy<PeopleRaceSetting> Resolved = new(Resolve, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// The override of this process (D93): a race id, <see cref="Mix"/>, or null (unset, or unreadable: every villager is
    /// Planoman). Read ONCE, lazily, on first access, so the read order of its readers never matters, a value cannot
    /// change under a running world, and an unreadable value prints its one warning one time. An unset variable never
    /// loads the people configs (a capsule run reads no people file, PeopleConfigs' rule).
    /// </summary>
    public static string? Current => Resolved.Value.Mode;

    /// <summary>The override is set: a race or "mix" (spec 5.5: the prewarm adds non-Planoman bodies only then).</summary>
    public static bool IsSet => Current is not null;

    /// <summary>
    /// Parses one value of PEOPLE_RACE against <paramref name="kit"/> (see the class comment for the grammar). Pure: it
    /// returns the warning instead of printing it, so a test sees the one line an unknown value earns. A null kit (the
    /// people configs failed to load) reads every value as unset with no warning of its own: the configs' loader has
    /// already said why there are no people to draw (D54's one warning).
    /// </summary>
    public static PeopleRaceSetting Parse(string? env, KitCatalog? kit)
    {
        var asked = (env ?? "").Trim();
        if (asked.Length == 0) return new PeopleRaceSetting(null, null);
        if (kit is null) return new PeopleRaceSetting(null, null);
        var word = asked.ToLowerInvariant();
        if (word == Mix || IsDrawable(kit, word)) return new PeopleRaceSetting(word, null);
        var races = string.Join(", ", DrawableRaces(kit));
        return new PeopleRaceSetting(null,
            $"[people] {Variable}='{asked}' is not {Mix} or a race of {KitCatalog.FileName} ({races}) - every villager is drawn {KitCatalog.Planoman}");
    }

    /// <summary>
    /// The race the override draws for one look seed (D93, spec 5.10): null while <paramref name="mode"/> is null (the
    /// villager keeps npc-looks.json's default, Planoman), the race itself for a race mode, and for <see cref="Mix"/> the
    /// race <see cref="RaceTree.ForPreview"/> draws from Hash01(lookSeed + ":race") over the weights - the same race for
    /// the same seed on every machine and every run. <paramref name="mode"/> is a value <see cref="Parse"/> accepted.
    /// </summary>
    public static string? RaceFor(string lookSeed, string? mode, KitCatalog kit)
    {
        ArgumentNullException.ThrowIfNull(lookSeed);
        ArgumentNullException.ThrowIfNull(kit);
        return mode is null ? null : RaceTree.ForPreview(lookSeed, mode, kit);
    }

    /// <summary><see cref="RaceFor(string, string?, KitCatalog)"/> under this process's <see cref="Current"/>: what
    /// BuildNpcs writes into NpcFacts.Race (W5b), and null on every run that does not set PEOPLE_RACE.</summary>
    public static string? RaceFor(string lookSeed, KitCatalog kit) => RaceFor(lookSeed, Current, kit);

    /// <summary>
    /// Every race <paramref name="mode"/> can draw, in the kit's races order: none while unset, the one race for a race
    /// mode, and for <see cref="Mix"/> every drawable race of positive weight (the ones ForPreview can land on). What the
    /// prewarm warms (spec 5.5 revision 3), so a preview's first villagers of each race do not wait on a base body.
    /// </summary>
    public static IReadOnlyList<string> RacesOf(string? mode, KitCatalog kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        if (mode is null) return Array.Empty<string>();
        if (mode != Mix) return new[] { mode };
        return kit.Races.Where(kv => kv.Value.Weight > 0 && IsDrawable(kit, kv.Key)).Select(kv => kv.Key).ToArray();
    }

    /// <summary>
    /// A race's wings for one look (spec 5.7's wing layer, D94; built once per (race, yield) by PeopleLibrary.WingsFor and
    /// shared): per wing joint, the rest turn and the unfurled turn, as <see cref="PeopleWings"/>. The SPREAD angles and
    /// holdParent are the race's <c>motion.wings.spread</c> (<c>RaceTree.WingsFor</c>). The REST angles are the look's yield
    /// (<c>LookRecipe.WingOutDeg</c>, <c>WingBackDeg</c>: fit.wingYield, a pauldron worn beside a blade) and go to each
    /// wing chain's ROOT only - a joint whose key ends ".0", that does not hold its parent and whose bone does not hang
    /// from another of the race's wing bones (the blade's <c>wing.X.0</c>; LC10) - because the yield turns the blades aside as rigid wholes: the blade's second joint rides its root,
    /// and the tail (<c>wingtail.X.0</c>, holdParent) keeps its body-space angles by design (D94), so a yield given to
    /// either would bend the blade or swing the tail. Every other joint rests at the bind (0, 0). A race with no wings
    /// (every race but the Solteria) gets <see cref="PeopleWings.None"/> whatever the yield, so a wingless body's solver
    /// has nothing to resolve. LC10: each joint also carries its timing, the root <c>motion.wingUnfurl</c> stage its
    /// spread row names (null for a row without one, or a stage the kit lacks, which KitCatalog's lint reports), so the
    /// unfurl plays shoulder, elbow, tips; the rest yield is unaffected by it (progress 0 is exactly the rest).
    /// Pure; engine-free so PeopleRaceTests can read it.
    /// </summary>
    public static PeopleWings Wings(KitCatalog kit, string race, float restOutDeg, float restBackDeg)
    {
        ArgumentNullException.ThrowIfNull(kit);
        ArgumentNullException.ThrowIfNull(race);
        var spread = RaceTree.WingsFor(kit, race);
        if (spread.Count == 0) return PeopleWings.None;
        // LC10: the chains' roots, read from the race's own added bones. A wing joint is a root only when its bone hangs
        // from something that is not one of the race's WING bones (the blade's wing.X hangs from the spine); LC10's
        // feather groups (wing.vaneN.X, children of the blade's joint) end ".0", and the ".0" rule alone would hand each
        // of them the pauldron's yield on top of the blade's, swinging them out of the arch at rest. A wing bone is an
        // added bone whose role is Wing (LC10-fix, the review: every added bone counted, so a wing chain hung from a
        // race's tail or another non-wing added bone would have lost its root silently). A race with no addBones block
        // keeps the ".0" rule (revision 3's fixtures).
        var bones = (kit.Races.TryGetValue(race, out var block) ? block.AddBones : new System.Text.Json.Nodes.JsonArray())
                    .OfType<System.Text.Json.Nodes.JsonObject>()
                    .Select(o => (Id: (string?)o["id"] ?? "", Parent: (string?)o["parent"] ?? "", Role: (string?)o["role"] ?? ""))
                    .Where(o => o.Id.Length > 0).ToList();
        var wingBones = bones.Where(o => o.Role == "Wing").Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        bool HangsFromAWing(string joint) => BoneOfWingKey(joint) is { } bone
                                              && bones.Any(o => o.Id == bone && wingBones.Contains(o.Id) && wingBones.Contains(o.Parent));
        var joints = new Dictionary<string, PeopleWingJoint>(StringComparer.Ordinal);
        foreach (var (joint, s) in spread)
        {
            var root = joint.EndsWith(".0", StringComparison.Ordinal) && !s.HoldParent && !HangsFromAWing(joint);
            var stage = s.Stage is { } name && kit.Motion.WingUnfurl.Stages.TryGetValue(name, out var st) ? st : null;
            joints[joint] = new PeopleWingJoint(root ? restOutDeg : 0f, root ? restBackDeg : 0f,
                                                (float)s.OutDeg, (float)s.BackDeg, s.HoldParent, stage);
        }
        return new PeopleWings(joints);
    }

    /// <summary>LC10-fix: the right-side bone id of a side-free wing key ("wing.vane2.X.0" -> "wing.vane2.R"; an explicit
    /// "wing.R.1" -> "wing.R"), read SEGMENT by segment as the solver's PeopleResolveWings reads a joint id (the first
    /// side segment, "X", "R" or "L", after the first), never by substring, so a bone whose id holds ".X" elsewhere is
    /// not rewritten. The last segment is the joint index. Null for a key with no side segment or no index.</summary>
    public static string? BoneOfWingKey(string key)
    {
        var segs = key.Split('.');
        if (segs.Length < 3) return null;
        var at = Array.FindIndex(segs, 1, segs.Length - 2, x => x is "X" or "R" or "L");
        if (at < 0) return null;
        segs[at] = "R";
        return string.Join('.', segs, 0, segs.Length - 1);
    }

    /// <summary>Planoman always (G is the Planoman, even on a kit with no races block); another race only when the kit
    /// holds it and did not refuse it.</summary>
    private static bool IsDrawable(KitCatalog kit, string race)
        => race == KitCatalog.Planoman || (kit.Races.TryGetValue(race, out var r) && r.InvalidReason is null);

    private static IEnumerable<string> DrawableRaces(KitCatalog kit)
    {
        var races = kit.Races.Keys.Where(k => IsDrawable(kit, k)).ToList();
        if (!races.Contains(KitCatalog.Planoman)) races.Insert(0, KitCatalog.Planoman);
        return races;
    }

    private static PeopleRaceSetting Resolve()
    {
        var raw = System.Environment.GetEnvironmentVariable(Variable);
        // Unset never asks for the kit: PeopleConfigs loads six files on first access, and a run that names no race (every
        // capture, today's game) must not load them for this, nor print a word about them.
        if (string.IsNullOrWhiteSpace(raw)) return new PeopleRaceSetting(null, null);
        var setting = Parse(raw, PeopleConfigs.Current.Kit);
        // WHY Console.Error: this file is engine-free (it is linked into the tests), as PeopleConfigs is, which reports
        // the same way; a Godot console run shows stderr beside the engine's own warnings.
        if (setting.Warning is { } warning) Console.Error.WriteLine(warning);
        return setting;
    }
}
