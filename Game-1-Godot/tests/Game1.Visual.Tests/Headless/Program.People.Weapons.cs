using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;

namespace Game1.Visual.Headless;

// The held half of the headless probe's people mode (people spec 14.1.2.5, D180; created empty by F1b). The weapons
// track owns this file; WE2h registers its two entries here, so Program.cs, the dispatch, never changes for them:
//   * `people held-dump [<class|item|classes|items> ...]` (D150): every composed item's SENTENCE (spec 3.9.5), its keys
//     and its notices, and `compose us=` per key (spec 13: HeldGrammar.Compose per key, warm, the median of 200; target
//     0.5 ms, gate 2 ms, printed as a measurement, D187). Composition only (Core): no mesh, so it is cheap, exact and runs
//     before the builder exists.
//   * `people --held composed` (D157's strangler switch, chosen explicitly, never from an environment variable: RV4-R17):
//     the held [peoplehash] and [peoplebuild] lines, per class x form x tier and per shipped hand item at its own tier.
//     It OWNS its run (review-2 note N4): it replaces the default run, prints its own `[peoplehash] count=` line first,
//     and never adds a line to, or changes a line of, the default [peoplehash] list the gates compare (T84) until the
//     held cut-over (WE9) re-baselines that list on purpose.
//   * `people held-drill3 [<class> ...]` (PLAN row H7, PROPOSAL Drill 3): the guard and fitting gates read from the
//     COMPOSED PARTS the builder meshes, per class x form at T1 and T4 (see PeopleHeldDrill3). The pixel gates of the same
//     drill (area, length, film, glimmer, value spread, night contrast, the hilt) are people_sheet_weapons.py's.
//
// THE ROWS, ONE LIST FOR BOTH (HeldRows): the class rows come from the loaded weapon-parts-*.json (files in ordinal file
// order, classes and their non-latent forms in file order, tiers 1-4), so a chassis task that adds a class (WE2b, WE3a-
// WE3e) adds its lines with no edit here; the item rows from the game's own two equipment files, in file order, each
// through WeaponModelLook.For on the composed path exactly as the game's look functions call it. Every name is fixed
// from the data before anything is composed or meshed, so the count line is printed first and a row that later fails is
// an error line in its place, never a shorter list (T18's rule).
//
// THE MESH COLUMN is HeldBuilder's (WE2a). In a tree where HeldBuilder is still WE0's stub (it throws
// NotImplementedException naming its owner), the column reads `pending` and one [peoplenote] says why: the key column (the
// composition's own mesh key, which hashes the canonical text) is still a full determinism claim, and the same command
// prints the meshes' hashes the moment the builder lands, with no edit here. Any OTHER exception from the builder is an
// error line and a failed run, never `pending`: only the stub's own exception means "not built yet".
public static partial class Program
{
    private const string HeldOwner = "Program.People.Weapons.cs (WE2h)";

    // Spec 13's compose row (per key, warm): target 0.5 ms, gate 2 ms, the median of 200. A measurement (D187).
    private const int ComposeSamples = 200;
    private const double ComposeTargetUs = 500;
    private const double ComposeGateUs = 2000;

    // T72 (spec 13, WE2a's done-when): the held vertex budgets are printed beside each built row as a measurement, read
    // from the ONE source HeldBuilderTests.HeldBudgets reads (request WE/2 item 3): HeldBuilder.HeldGate (the spec's former
    // gates and gear-details.weapons.json's budgets targets) and the budgets mode through DetailBudgets.ResolveMode (the
    // file's word, or PEOPLE_BUDGETS). WHY NOT LITERALS: the probe printed 6000/8000/2500/3000 from its own constants, so a
    // changed budgets row or an `enforce` study never reached its verdict words.

    // Drill 3's composed-part numbers (PLAN H7; PROPOSAL Drill 3), fixed before the first measurement (S2.H7 PROGRESS.md):
    // a guard face is FLAT where its surface normal is within FlatDegrees of the face's own normal, and each face of every
    // guard part must be at least FlatShare flat; a guard arm's taper (an end's section half over the arm's largest, the
    // larger axis ratio) at most TaperCap (PROPOSAL: "a tip-to-root section ratio of about 0.6 or less"; TaperEps absorbs
    // the rounding of a row written at exactly 0.6).
    private const double FlatDegrees = 10.0, FlatShare = 0.80, TaperCap = 0.60, TaperEps = 1e-6;

    /// <summary>The weapons track's sub-modes and flags (WE2h). Called by <see cref="BuildPeopleModes"/>.</summary>
    static partial void RegisterPeopleModesWeapons(PeopleModes modes)
    {
        modes.Mode("held-dump", HeldOwner,
                   "every composed held item's sentence, keys and notices, and compose us= per key (D150; spec 13); " +
                   "bare words filter by class id, item id, 'classes' or 'items'",
                   PeopleHeldDump, positional: true);
        modes.Mode("held-drill3", HeldOwner,
                   "Drill 3's composed-part gates per class x form at T1 and T4: guard faces flat, arm taper, the ornament's " +
                   "pattern contrast, the fittings' roles against the blade (PLAN H7); bare words filter by class id",
                   PeopleHeldDrill3, positional: true);
        // Note N4: the flag applies to the default sub-mode and owns its run, so the default [peoplehash] list is never
        // lengthened by it; the value is spelled out ("composed") so the switch reads as D157's, and anything else is the
        // parser's refusal, never a silently legacy run.
        modes.Flag("--held", HeldOwner,
                   "composed = the held [peoplehash] and [peoplebuild] lines on the composed path (per class x form x tier and per " +
                   "shipped hand item), with their own count line, in place of the default list (note N4)",
                   "<composed>", v => v == "composed", modes: new[] { PeopleModes.DefaultMode }, run: PeopleHeldHash);
    }

    // =================================================================================================================
    // The rows
    // =================================================================================================================

    /// <summary>
    /// One held row: its name, and how to make its composed look and spec from the probe (null look: the row could not
    /// be composed, with the reason). <see cref="Item"/> is the shipped item's id for an item row, null for a class row.
    /// </summary>
    private sealed record HeldRow(string Name, string? Item, Func<HeldProbe, (HeldLook? Look, HeldSpec? Spec, IReadOnlyList<string> Notices)> Compose);

    /// <summary>
    /// The held machinery as the game opens it: the probe's look context on the COMPOSED held path (legacy gear: the held
    /// lines never depend on the armor track's path), with the detail library, the catalog with its grammar, the palette
    /// and the visual rows the composer reads, and the body config the builder parses parts with.
    /// </summary>
    private sealed class HeldProbe
    {
        public required LookContext Ctx;
        public required GearDetailsConfig Details;
        public required BodyConfig Cfg;
        public required ParallelOptions Par;
        public required EquipmentDatabase Equipment;

        public WeaponModelsCatalog Weapons => Ctx.Weapons;

        public HeldSpec Compose(HeldKey key) => HeldGrammar.Compose(key, Ctx.Weapons, Details, Ctx.Rows, Ctx.Palette);

        public static HeldProbe? Open(PeopleRun run, string tag)
        {
            var root = run.Root;
            var (cfg, catalog) = LoadPeopleConfig(root);
            if (cfg is null || catalog is null) return null;
            var par = new ParallelOptions { MaxDegreeOfParallelism = run.Threads };
            PeopleProbe probe;
            try { probe = PeopleProbe.Open(root, catalog, cfg, run.Rows, new PeopleKit(catalog, cfg, run.Rows, par), par); }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {tag} {e.GetType().Name}: {e.Message}");
                return null;
            }
            var set = PeopleConfigs.Load(root);
            if (set.Details is not { } details)
            {
                Console.Out.WriteLine($"[peopleerror] {tag} the detail library did not load ({string.Join("; ", set.Warnings)}); the composed held path needs it");
                return null;
            }
            if (!probe.Ctx.Weapons.GrammarAvailable)
            {
                Console.Out.WriteLine($"[peopleerror] {tag} the held grammar is unavailable: {probe.Ctx.Weapons.GrammarWarning ?? "weapon-models.json carries no v2 blocks"}");
                return null;
            }
            // The game's own two equipment files (CombatWorld boots exactly these), as the armor probe loads them.
            var db = new EquipmentDatabase();
            foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
            {
                var p = Path.Combine(root, "items.JSON", f);
                if (File.Exists(p)) db.LoadFromFile(p);
            }
            return new HeldProbe
            {
                // A player's context: flair and the T4 signature are a player's (C6 mutes a villager's), and the probe's
                // lines are the player's items.
                Ctx = probe.Ctx.WithPaths(GearPathMode.Legacy, HeldPathMode.Composed, details, null).AsPlayer,
                Details = details, Cfg = cfg, Par = par, Equipment = db,
            };
        }
    }

    /// <summary>
    /// The reference material of a class's rows: the material of its lowest-tier shipped item (data, in file order), so
    /// sword_1h's rows are iron like iron_shortsword; a class no shipped item resolves to reads "iron" and says so once.
    /// WHY ONE MATERIAL PER CLASS: tier must be the only axis that moves along a class's four lines, so a step between two
    /// lines is the tier law's and never a material swap's.
    /// </summary>
    private static string ReferenceMaterial(HeldProbe p, string cls, IReadOnlyList<(string Id, EquipmentItem Item, string Hand)> items,
                                            List<string> notes)
    {
        foreach (var (id, item, hand) in items.OrderBy(i => i.Item.Tier))
        {
            var r = WeaponModelLook.For(item, hand, true, p.Ctx);
            if (r.Held is { Grammar: > 0 } h && h.Family == cls) return h.Material;
        }
        notes.Add($"class {cls}: no shipped item composes to it, so its rows are drawn in iron");
        return "iron";
    }

    /// <summary>The shipped hand items in file order: weapons and shields by their slot ("off" for the off hand), the
    /// gathering tools of the tools file by the "tool" hand (D50: swapped in while gathering), exactly the hands the game
    /// composes them with.</summary>
    private static List<(string Id, EquipmentItem Item, string Hand)> ShippedHeld(EquipmentDatabase db)
    {
        var list = new List<(string, EquipmentItem, string)>();
        foreach (var id in db.Items.Keys)
        {
            if (db.CreateEquipmentFromId(id) is not { } item) continue;
            var hand = item.Slot switch
            {
                "mainHand" => "main",
                "offHand" => "off",
                _ => item.ItemType == "tool" ? "tool" : null,
            };
            if (hand is null) continue;
            list.Add((id, item, hand));
        }
        return list;
    }

    /// <summary>
    /// Every held row, names first (see the file header). Class rows: <c>held.&lt;class&gt;.&lt;form&gt;.t&lt;tier&gt;</c>,
    /// the class's default grip span (<see cref="HeldGrammar.GripSpanOf"/> of "default"), no traits, no sign, style 0, its
    /// reference material. Item rows: <c>held.item.&lt;id&gt;</c>, composed through WeaponModelLook.For.
    /// </summary>
    private static List<HeldRow> HeldRows(HeldProbe p, List<string> notes)
    {
        var rows = new List<HeldRow>();
        var items = ShippedHeld(p.Equipment);
        foreach (var file in p.Weapons.Parts!.Files)
            foreach (var cls in file.Classes)
            {
                var material = ReferenceMaterial(p, cls.Id, items, notes);
                var span = HeldGrammar.GripSpanOf("default", cls.Hands);
                foreach (var form in file.Forms.Where(f => f.Class == cls.Id && !f.Latent))
                    for (var tier = GearGrammar.MinTier; tier <= GearGrammar.MaxTier; tier++)
                    {
                        var key = new HeldKey(cls.Id, form.Id, span, tier, "", "", material, 0, false);
                        rows.Add(new HeldRow($"held.{cls.Id}.{form.Id}.t{tier}", null, probe =>
                        {
                            var spec = probe.Compose(key);
                            return (LookOfKey(key, spec, probe), spec, spec.Notices);
                        }));
                    }
            }
        foreach (var (id, item, hand) in items)
            rows.Add(new HeldRow($"held.item.{id}", id, probe =>
            {
                var r = WeaponModelLook.For(item, hand, true, probe.Ctx);
                if (r.Held is not { Grammar: > 0 } look)
                    return (r.Held, null, r.Notices.Count > 0 ? r.Notices : new[] { "the composed path kept the legacy model" });
                var spec = probe.Compose(HeldGrammar.KeyOf(look, !probe.Ctx.IsPlayer));
                return (look, spec, r.Notices.Concat(spec.Notices).Distinct().ToList());
            }));
        return rows;
    }

    /// <summary>
    /// The composed <see cref="HeldLook"/> a class row's key is: the look the game's look functions would write for an
    /// item of that key (WeaponModelLook's Composed step), so the row's key column is the mesh key the held cache would
    /// look the item up by. Hand, grip and pose are not in the mesh key (spec 4.1), so the row fixes them at the main
    /// hand's one fist; Canon is the canonical text's FNV-1a, as Composed writes it.
    /// </summary>
    private static HeldLook LookOfKey(HeldKey key, HeldSpec spec, HeldProbe p)
        => new HeldLook("main", key.Family, key.Tier, key.Style, key.Material, "", "one", false, key.Family)
        {
            Grammar = p.Weapons.GrammarVersion, Form = key.Form, GripSpan = key.GripSpan, Traits = key.Traits, Sign = key.Sign,
            Canon = LookHash.Fnv1a64(spec.CanonicalText).ToString("x16", CultureInfo.InvariantCulture),
        };

    private static bool IncludeRow(HeldRow r, IReadOnlyList<string> words)
    {
        if (words.Count == 0) return true;
        foreach (var w in words)
        {
            if (w == "classes" && r.Item is null) return true;
            if (w == "items" && r.Item is not null) return true;
            if (r.Item == w || r.Name.StartsWith($"held.{w}.", StringComparison.Ordinal)) return true;
        }
        return false;
    }

    // =================================================================================================================
    // people held-dump
    // =================================================================================================================

    /// <summary>
    /// <c>people held-dump</c> (D150): per row, the sentence (one <c>[heldsentence]</c> line per sentence line), the keys
    /// (<c>[heldkey]</c>: the look's mesh key and key text, the canonical text's hash, the structure key's short hash),
    /// every notice (<c>[heldnotice]</c>) and <c>[heldcompose] ... compose us=</c> (the warm median of 200 composes of that
    /// key, against spec 13's 0.5 / 2 ms). A bare word that matches no row is an error, not an empty dump. Exit 0 when
    /// every row composed.
    /// </summary>
    private static int PeopleHeldDump(PeopleRun run)
    {
        var p = HeldProbe.Open(run, "held-dump");
        if (p is null) return ExitBodyFailure;
        var notes = new List<string>();
        var all = HeldRows(p, notes);
        var rows = all.Where(r => IncludeRow(r, run.Words)).ToList();
        var unmatched = run.Words.Where(w => w is not ("classes" or "items") && !all.Any(r => IncludeRow(r, new[] { w }))).ToList();
        if (unmatched.Count > 0)
        {
            Console.Out.WriteLine($"[peopleerror] held-dump: {string.Join(", ", unmatched)} names no class, form or shipped item " +
                                  $"(classes: {string.Join(" ", p.Weapons.Parts!.Files.SelectMany(f => f.Classes).Select(c => c.Id))})");
            return ExitBadUsage;
        }
        Console.Out.WriteLine($"[helddump] grammar={p.Weapons.GrammarVersion} parts={string.Join(",", p.Weapons.Parts!.Files.Select(f => f.Chassis))} " +
                              $"details=loaded path=composed player=1 threads={run.Threads}");
        foreach (var n in notes) Console.Out.WriteLine($"[heldnote] {n}");
        Console.Out.WriteLine($"[helddump] count={rows.Count}");
        var failed = 0;
        var warmed = false;
        foreach (var row in rows)
        {
            try
            {
                var (look, spec, notices) = row.Compose(p);
                foreach (var n in notices) Console.Out.WriteLine($"[heldnotice] {row.Name} {n}");
                if (spec is null || look is null)
                {
                    Console.Out.WriteLine($"[heldpath] {row.Name} legacy family={look?.Family ?? "-"}: not composed (see the notices)");
                    continue;
                }
                foreach (var line in HeldGrammar.Sentence(spec).TrimEnd('\n').Split('\n'))
                    Console.Out.WriteLine($"[heldsentence] {row.Name} {line}");
                Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[heldkey] {row.Name} mesh={look.MeshKey(p.Ctx.Kit.KitVersion, false):x16} canon={LookHash.Fnv1a64(spec.CanonicalText):x16} " +
                    $"struct=0x{HeldGrammar.StructHash(spec):x8} parts={spec.Parts.Count} calls={spec.Calls.Count} ink={spec.Ink.Count} " +
                    $"pieces={spec.Pieces.Count} text={look.KeyText()}"));
                // The placed parts as the builder receives them (the CBS part objects, spec 3.9.5): the geometry the
                // sentence names, so a reviewer can trace a line of the sentence to the exact numbers it placed.
                foreach (var part in spec.Parts)
                    Console.Out.WriteLine($"[heldpart] {row.Name} {part.Id} layer={part.Layer} {part.Part.ToJsonString()}");
                foreach (var piece in spec.Pieces)
                    foreach (var part in piece.Parts)
                        Console.Out.WriteLine($"[heldpart] {row.Name} {piece.Name}:{part.Id} layer={part.Layer} {part.Part.ToJsonString()}");
                var key = spec.Key;
                if (!warmed)
                {
                    // Tier-up of the composer's hot paths before the first timed key (the probe's warm-up discipline).
                    var w = Stopwatch.StartNew();
                    while (w.Elapsed.TotalMilliseconds < WarmMs / 3) p.Compose(key);
                    warmed = true;
                }
                var samples = new double[ComposeSamples];
                for (var i = 0; i < samples.Length; i++)
                {
                    var t = Stopwatch.GetTimestamp();
                    p.Compose(key);
                    samples[i] = Stopwatch.GetElapsedTime(t).TotalMicroseconds;
                }
                Array.Sort(samples);
                var median = samples[samples.Length / 2];
                Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[heldcompose] {row.Name} compose us={median:0.0} (median of {ComposeSamples}; target {ComposeTargetUs:0} gate {ComposeGateUs:0}) " +
                    $"p90={samples[samples.Length * 9 / 10]:0.0} {(median <= ComposeTargetUs ? "within-target" : median <= ComposeGateUs ? "over-target" : "OVER-GATE")}"));
            }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {row.Name} {e.GetType().Name}: {e.Message}");
                failed++;
            }
        }
        Console.Out.WriteLine($"[helddump] RESULT {(failed == 0 ? "PASS" : "FAIL")} failed={failed}");
        return failed == 0 ? ExitOk : ExitBodyFailure;
    }

    // =================================================================================================================
    // people --held composed
    // =================================================================================================================

    /// <summary>
    /// <c>people --held composed</c>: <c>[peoplehash] count=&lt;N&gt;</c> first (N = the held rows), then per row
    /// <c>[peoplehash] &lt;name&gt; &lt;meshKey:x16&gt; &lt;lod0:x16&gt; &lt;v:x16&gt;</c> (the composition's mesh key; the
    /// people hashes of HeldBuilder's LOD0 and V, or <c>pending</c> while the builder is WE0's stub) and a
    /// <c>[peoplebuild]</c> line (vertices at V, LOD0, LOD1 and LOD2 against T72's numbers, and the warm median of three
    /// builds, ms). Only the hash lines are a determinism claim (fact 77); <c>--threads 1</c> and <c>--threads 8</c> must
    /// print the same ones, and so must two processes.
    /// </summary>
    private static int PeopleHeldHash(PeopleRun run)
    {
        var p = HeldProbe.Open(run, "--held composed");
        if (p is null) return ExitBodyFailure;
        Console.Out.WriteLine($"[peopleqos] power-throttling {OptOutOfPowerThrottling()} threads={run.Threads}");
        var notes = new List<string>();
        var rows = HeldRows(p, notes);
        Console.Out.WriteLine($"[peoplehash] count={rows.Count}");
        foreach (var n in notes) Console.Out.WriteLine($"[peoplenote] held {n}");
        // D187 / spec 13.2: the budgets mode the verdict words are read under (the file's word, or PEOPLE_BUDGETS), through
        // the same resolver HeldBuilderTests uses; the probe only prints, so `enforce` changes words, never the exit code.
        var (budgetMode, ignoredMode) = DetailBudgets.ResolveMode(p.Details.Budgets.Mode, Environment.GetEnvironmentVariable("PEOPLE_BUDGETS"));
        if (ignoredMode is not null) Console.Out.WriteLine($"[peoplenote] held PEOPLE_BUDGETS='{ignoredMode}' is no budgets mode; ignored");
        var failed = 0;
        var stub = false;
        foreach (var row in rows)
        {
            HeldLook? look;
            HeldSpec? spec;
            try { (look, spec, _) = row.Compose(p); }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {row.Name} compose {e.GetType().Name}: {e.Message}");
                failed++;
                continue;
            }
            if (look is null || spec is null)
            {
                // A shipped item the composed path cannot compose yet (its class has no grammar rows: a later chassis
                // task's): its legacy look's key, said as such, so the line exists and the reader knows why.
                var legacyKey = look is null ? "-" : look.MeshKey(p.Ctx.Kit.KitVersion, false).ToString("x16", CultureInfo.InvariantCulture);
                Console.Out.WriteLine($"[peoplehash] {row.Name} {legacyKey} legacy legacy");
                continue;
            }
            var key = look.MeshKey(p.Ctx.Kit.KitVersion, false).ToString("x16", CultureInfo.InvariantCulture);
            if (stub)
            {
                Console.Out.WriteLine($"[peoplehash] {row.Name} {key} pending pending");
                continue;
            }
            try
            {
                var built = HeldBuilder.Build(spec, p.Weapons, p.Details, p.Cfg, p.Par);
                var v = HeldBuilder.BuildV(spec, p.Weapons, p.Details, p.Cfg, p.Par);
                Console.Out.WriteLine($"[peoplehash] {row.Name} {key} {built.Lod0.ComputePeopleHash():x16} {v.ComputePeopleHash():x16}");
                var ms = new double[3];
                for (var i = 0; i < ms.Length; i++)
                {
                    var t = Stopwatch.GetTimestamp();
                    HeldBuilder.Build(spec, p.Weapons, p.Details, p.Cfg, p.Par);
                    ms[i] = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
                }
                var sorted = ms.OrderBy(x => x).ToArray();
                int Verts(PeopleArrays a) => a.Core.Positions.Length;
                var (vv, l0) = (Verts(v), Verts(built.Lod0));
                // The words come from HeldBuilder.HeldGate per level (request WE/2 item 3), the source HeldBuilderTests reads.
                string Words(string level, int n)
                {
                    var (gate, target) = HeldBuilder.HeldGate(level, p.Details);
                    return string.Create(CultureInfo.InvariantCulture,
                        $"{level} target {target} gate {gate} {(n <= target ? "ok" : n <= gate ? "over-target" : "OVER-GATE")}");
                }
                Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[peoplebuild] {row.Name} verts v={vv} lod0={l0} lod1={Verts(built.Lod1)} lod2={Verts(built.Lod2)} " +
                    $"(T72 mode {budgetMode}: {Words("v", vv)}; {Words("lod0", l0)}; {Words("lod1", Verts(built.Lod1))}; {Words("lod2", Verts(built.Lod2))}) " +
                    $"ink={built.Regions.Count} notices={built.Notices.Count} ms median={sorted[1]:0.00} [{string.Join(", ", ms.Select(x => x.ToString("0.00", CultureInfo.InvariantCulture)))}]"));
                foreach (var n in built.Notices) Console.Out.WriteLine($"[peoplenote] {row.Name} {n}");
            }
            catch (NotImplementedException e) when (e.Message.Contains("WE2a", StringComparison.Ordinal))
            {
                // WE0's stub, and only the stub (its message names its owner): the builder has not landed in this tree.
                stub = true;
                Console.Out.WriteLine($"[peoplehash] {row.Name} {key} pending pending");
                Console.Out.WriteLine($"[peoplenote] held mesh columns read 'pending' from here on: HeldBuilder is WE0's stub in this tree ({e.Message})");
            }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {row.Name} build {e.GetType().Name}: {e.Message}");
                failed++;
            }
        }
        Console.Out.WriteLine($"[peoplebuild] held rows={rows.Count} failed={failed} builder={(stub ? "pending (WE2a)" : "built")}");
        return failed == 0 ? ExitOk : ExitBodyFailure;
    }

    // =================================================================================================================
    // people held-drill3
    // =================================================================================================================

    /// <summary>
    /// <c>people held-drill3 [&lt;class&gt; ...]</c> (PLAN row H7; PROPOSAL Drill 3, "the tier-4 longsword, by finish and
    /// small effects, at the same size"): the drill's gates that live in the COMPOSED PARTS (the numbers HeldBuilder
    /// meshes), for every class x form of weapon-parts-*.json at T1 and T4 in the class's reference material, so the rule
    /// holds for every item and never for one sword. Per row:
    /// <list type="bullet">
    /// <item><c>[drill3flat]</c> per guard part: the least flat face's share within <see cref="FlatDegrees"/> of its
    ///   normal (a slab: (half - bevel) / half over the face's two axes; a loft: the superellipse of its <c>superN</c> over
    ///   each station's two halves, the least station and face), against <see cref="FlatShare"/>;</item>
    /// <item><c>[drill3taper]</c> per guard loft: the larger axis ratio of an end's half over the loft's largest half,
    ///   against <see cref="TaperCap"/>;</item>
    /// <item><c>[drill3fit]</c> per guard and pommel part: its colour role, finish word and material against the blade's
    ///   (it must differ in role AND in finish word: "by finish and colour role, not by darkness"; S2.H7's looser reading,
    ///   role and finish-or-material, is printed beside it as <c>or=</c>);</item>
    /// <item><c>[drill3self]</c>, first: the taper and flat-share fixtures (<see cref="Drill3SelfCheck"/>), each known-bad
    ///   part FLAGs and each control passes, or the probe fails;</item>
    /// <item><c>[drill3lint]</c>: HeldGrammar.LintPatternContrast over the catalog (once; its lines name their chassis).</item>
    /// </list>
    /// Every line is a measurement (D187); <c>[drill3] RESULT</c> counts the misses and the exit code is 0 whenever every
    /// row composed, so a miss is a reported finding, never a stopped probe.
    /// </summary>
    private static int PeopleHeldDrill3(PeopleRun run)
    {
        var p = HeldProbe.Open(run, "held-drill3");
        if (p is null) return ExitBodyFailure;
        var notes = new List<string>();
        var items = ShippedHeld(p.Equipment);
        var classes = p.Weapons.Parts!.Files.SelectMany(f => f.Classes.Select(c => (File: f, Class: c)))
            .Where(fc => run.Words.Count == 0 || run.Words.Contains(fc.Class.Id)).ToList();
        if (classes.Count == 0)
        {
            Console.Out.WriteLine($"[peopleerror] held-drill3: {string.Join(", ", run.Words)} names no class " +
                                  $"(classes: {string.Join(" ", p.Weapons.Parts.Files.SelectMany(f => f.Classes).Select(c => c.Id))})");
            return ExitBadUsage;
        }
        // Each composed-part gate shown able to fail before it judges a real row (review rv-S2.H7 finding 2): every real
        // guard loft was written at the taper cap, so the real rows alone never showed the taper gate red. A known-bad
        // part must FLAG and its control pass; a gate that cannot tell them apart is BROKEN and the probe fails.
        var selfBroken = Drill3SelfCheck();
        var lint = HeldGrammar.LintPatternContrast(p.Weapons, p.Details);
        foreach (var l in lint) Console.Out.WriteLine($"[drill3lint] {l}");
        Console.Out.WriteLine($"[drill3lint] pattern contrast: {lint.Count} line(s) {(lint.Count == 0 ? "ok" : "FLAG")}");
        int misses = lint.Count, failed = selfBroken;
        static string F(double x) => x.ToString("0.000", CultureInfo.InvariantCulture);
        foreach (var (file, cls) in classes)
        {
            var material = ReferenceMaterial(p, cls.Id, items, notes);
            var span = HeldGrammar.GripSpanOf("default", cls.Hands);
            foreach (var form in file.Forms.Where(f => f.Class == cls.Id && !f.Latent))
                foreach (var tier in new[] { GearGrammar.MinTier, GearGrammar.MaxTier })
                {
                    var name = $"held.{cls.Id}.{form.Id}.t{tier}";
                    HeldSpec spec;
                    try { spec = p.Compose(new HeldKey(cls.Id, form.Id, span, tier, "", "", material, 0, false)); }
                    catch (Exception e)
                    {
                        Console.Out.WriteLine($"[peopleerror] {name} compose {e.GetType().Name}: {e.Message}");
                        failed++;
                        continue;
                    }
                    var guards = spec.Parts.Where(x => x.Slot == "guard").ToList();
                    if (guards.Count == 0) Console.Out.WriteLine($"[drill3flat] {name} no guard part (n/a)");
                    foreach (var g in guards)
                    {
                        var kind = (string?)g.Part["kind"];
                        var flat = FaceFlatShare(g.Part);
                        var ok = flat is { } f0 && f0 >= FlatShare;
                        if (!ok) misses++;
                        // The per-axis reading is printed beside the verdict's area reading (review rv-S2.H7 finding 3) so
                        // the owner weighs the bevel law against the 80% rule with both; the verdict stays the area's,
                        // the definition fixed before measuring.
                        var axis = FaceFlatShare(g.Part, perAxis: true);
                        Console.Out.WriteLine($"[drill3flat] {name} {g.Id} kind={kind} flat={(flat is { } f1 ? F(f1) : "n/a")} " +
                                              $"(>= {F(FlatShare)} within {F(FlatDegrees)} deg) {(ok ? "ok" : "FLAG")} " +
                                              $"perAxis={(axis is { } f2 ? F(f2) : "n/a")}");
                        if (kind != "loft") continue;
                        var taper = ArmTaper(g.Part);
                        var tok = taper is { } t0 && t0 <= TaperCap + TaperEps;
                        if (!tok) misses++;
                        Console.Out.WriteLine($"[drill3taper] {name} {g.Id} end/largest={(taper is { } t1 ? F(t1) : "n/a")} (<= {F(TaperCap)}) {(tok ? "ok" : "FLAG")}");
                    }
                    var blade = spec.Parts.FirstOrDefault(x => x.Slot == "blank");
                    if (blade is null)
                    {
                        Console.Out.WriteLine($"[drill3fit] {name} no blank part (n/a)");
                        continue;
                    }
                    var bk = FitOf(blade, spec, p);
                    foreach (var x in spec.Parts.Where(x => x.Slot is "guard" or "pommel"))
                    {
                        var k = FitOf(x, spec, p);
                        // The drill's own words (review rv-S2.H7 finding 4): "by finish AND colour role", so both must
                        // differ; S2.H7's looser reading (role, and finish OR material) is printed beside it as `or=`, so
                        // a fitting told apart only by another material in the same finish is seen, never passed.
                        var ok = k.Role != bk.Role && k.Finish != bk.Finish;
                        var orOk = k.Role != bk.Role && (k.Finish != bk.Finish || k.Material != bk.Material);
                        if (!ok) misses++;
                        Console.Out.WriteLine($"[drill3fit] {name} {x.Id} role={k.Role} finish={k.Finish} material={k.Material} albedo={k.Albedo} " +
                                              $"vs blank role={bk.Role} finish={bk.Finish} material={bk.Material} albedo={bk.Albedo} {(ok ? "ok" : "FLAG")} " +
                                              $"or={(orOk ? "ok" : "FLAG")}");
                    }
                }
        }
        foreach (var n in notes) Console.Out.WriteLine($"[drill3note] {n}");
        Console.Out.WriteLine($"[drill3] RESULT misses={misses} failed={failed} {(misses == 0 ? "PASS" : "FLAGS")}");
        return failed == 0 ? ExitOk : ExitBodyFailure;
    }

    /// <summary>One part's colour role, finish word, material and albedo, as HeldBuilder bakes them (RoleColourOf and
    /// MaterialOfRole on the part's surface key): the fittings gate's words, read from the colourway, never from an id.</summary>
    private static (string Role, string Finish, string Material, string Albedo) FitOf(HeldPart part, HeldSpec spec, HeldProbe p)
    {
        var key = (string?)part.Part["swatch"] ?? "";
        var (rc, fixedWord, _) = HeldBuilder.RoleColourOf(key, spec, p.Ctx.Palette);
        return (rc?.Role ?? (fixedWord is null ? key : "fixed:" + fixedWord), rc?.Finish ?? "-",
                HeldBuilder.MaterialOfRole(key, spec, p.Ctx.Palette) ?? "-", rc?.Albedo ?? "-");
    }

    /// <summary>
    /// The least flat face of one composed part, as a share of the face (see <see cref="PeopleHeldDrill3"/>), or null for
    /// a kind with no faces (a blob). A slab: each face spans two axes and is flat inside its bevel's roll on both, so its
    /// share is the product of (half - bevel) / half over them (a rounded bevel turns past FlatDegrees almost at once). A
    /// loft: each station's section is the superellipse |y/a|^n + |z/b|^n = 1, whose face across z is flat where the slope
    /// (a/b) t^(n-1) (1 - t^n)^(1/n - 1) of t = |z|/b stays under tan(FlatDegrees); the share is that t, for both faces of
    /// every station, the least kept. Engine-free arithmetic on the numbers the builder parses.
    /// </summary>
    /// With <paramref name="perAxis"/> a slab reads per axis instead (the least (half - bevel) / half over its axes, a
    /// face's flat share along one of its two directions): the reading printed BESIDE the verdict (review rv-S2.H7
    /// finding 3: the exact bevel law leaves 0.85 of each direction flat but 0.741 of the area), never the verdict.
    /// A loft's share is already one direction's, so both readings agree on it.
    internal static double? FaceFlatShare(JsonObject part, bool perAxis = false)
    {
        static double D(JsonNode? n) => n is null ? 0.0 : n.GetValue<double>();
        var kind = (string?)part["kind"];
        if (kind == "slab" && part["half"] is JsonArray h && h.Count == 3)
        {
            var half = new[] { D(h[0]), D(h[1]), D(h[2]) };
            var bevel = D(part["bevel"]);
            var least = 1.0;
            for (var normal = 0; normal < 3; normal++)
            {
                var share = 1.0;
                for (var axis = 0; axis < 3; axis++)
                {
                    if (axis == normal) continue;
                    var one = half[axis] > 0 ? Math.Max(0.0, half[axis] - bevel) / half[axis] : 0.0;
                    share = perAxis ? Math.Min(share, one) : share * one;
                }
                least = Math.Min(least, share);
            }
            return least;
        }
        if (kind == "loft" && part["prof"] is JsonArray prof && prof.Count > 0)
        {
            var n = part["superN"] is null ? 2.0 : D(part["superN"]);
            var least = 1.0;
            foreach (var st in prof.OfType<JsonArray>())
            {
                if (st.Count < 3) continue;
                var (a, b) = (D(st[1]), D(st[2]));
                if (a <= 0 || b <= 0) continue;
                least = Math.Min(least, Math.Min(SuperFlat(n, a / b), SuperFlat(n, b / a)));
            }
            return least;
        }
        return null;
    }

    /// <summary>
    /// The composed-part gates' fixtures (review rv-S2.H7 finding 2), printed as <c>[drill3self]</c> lines before any real
    /// row: each known-bad part must FLAG and its control pass, on the same functions and caps the rows are judged by.
    /// The taper: a loft whose ends are 0.70 of its middle (must FLAG), 0.55 (pass), and one that narrows on ONE section
    /// axis only (must FLAG: the arm must narrow in both, so a reader of one axis or a wrong station index is caught).
    /// The flat share: a slab bevelled at half its thinnest half (must FLAG), an unbevelled slab (pass), a round (superN 2)
    /// loft (must FLAG) and a crisp superN 16 one (pass). Returns the count of BROKEN cases (each fails the probe).
    /// </summary>
    private static int Drill3SelfCheck()
    {
        static JsonObject Loft(double n, params double[][] st)
            => new() { ["kind"] = "loft", ["superN"] = n, ["prof"] = new JsonArray(st.Select(x => (JsonNode?)new JsonArray(x.Select(v => (JsonNode?)v).ToArray())).ToArray()) };
        static JsonObject Slab(double bevel)
            => new() { ["kind"] = "slab", ["half"] = new JsonArray(0.06, 0.012, 0.02), ["bevel"] = bevel };
        var broken = 0;
        void Case(string what, double? value, bool passes, bool mustFlag)
        {
            var good = passes != mustFlag;
            if (!good) broken++;
            Console.Out.WriteLine($"[drill3self] {what}: {(value is { } v ? v.ToString("0.000", CultureInfo.InvariantCulture) : "n/a")} " +
                                  $"{(passes ? "ok" : "FLAG")} (must {(mustFlag ? "FLAG" : "pass")}) {(good ? "ok" : "BROKEN")}");
        }
        foreach (var (what, part, mustFlag) in new[]
                 {
                     ("taper: ends 0.70 of the middle", Loft(8, [0, 0.007, 0.007], [0.5, 0.010, 0.010], [1, 0.007, 0.007]), true),
                     ("taper: ends 0.55 of the middle", Loft(8, [0, 0.0055, 0.0055], [0.5, 0.010, 0.010], [1, 0.0055, 0.0055]), false),
                     ("taper: narrows on one axis only", Loft(8, [0, 0.004, 0.009], [0.5, 0.010, 0.010], [1, 0.004, 0.009]), true),
                 })
        {
            var t = ArmTaper(part);
            Case(what, t, t is { } x && x <= TaperCap + TaperEps, mustFlag);
        }
        foreach (var (what, part, mustFlag) in new[]
                 {
                     ("flat: slab bevelled at half its thinnest half", Slab(0.006), true),
                     ("flat: slab with no bevel", Slab(0.0), false),
                     ("flat: round loft (superN 2)", Loft(2, [0, 0.01, 0.01], [1, 0.01, 0.01]), true),
                     ("flat: crisp loft (superN 16)", Loft(16, [0, 0.01, 0.01], [1, 0.01, 0.01]), false),
                 })
        {
            var f = FaceFlatShare(part);
            Case(what, f, f is { } x && x >= FlatShare, mustFlag);
        }
        Console.Out.WriteLine($"[drill3self] {(broken == 0 ? "PASS" : $"BROKEN {broken}")}");
        return broken;
    }

    /// <summary>The flat share t of a superellipse face (see <see cref="FaceFlatShare"/>): the face's slope is monotone
    /// in t, so a bisection finds where it reaches tan(FlatDegrees).</summary>
    private static double SuperFlat(double n, double aspect)
    {
        var limit = Math.Tan(FlatDegrees * Math.PI / 180.0);
        double Slope(double t) => aspect * Math.Pow(t, n - 1) * Math.Pow(Math.Max(1e-12, 1 - Math.Pow(t, n)), 1.0 / n - 1);
        double lo = 0, hi = 1;
        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2;
            if (Slope(mid) <= limit) lo = mid; else hi = mid;
        }
        return lo;
    }

    /// <summary>A guard loft's taper: per section axis, the larger end half over the loft's largest half, and the larger
    /// of the two axes (the arm must narrow in both; see <see cref="PeopleHeldDrill3"/>). Null with under two stations.</summary>
    internal static double? ArmTaper(JsonObject part)
    {
        if (part["prof"] is not JsonArray prof) return null;
        var st = prof.OfType<JsonArray>().Where(x => x.Count >= 3).ToList();
        if (st.Count < 2) return null;
        double Ratio(int axis)
        {
            var max = st.Max(x => x[axis]!.GetValue<double>());
            var end = Math.Max(st[0][axis]!.GetValue<double>(), st[^1][axis]!.GetValue<double>());
            return max > 0 ? end / max : 1.0;
        }
        return Math.Max(Ratio(1), Ratio(2));
    }
}
