using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;

namespace Game1.Visual.Headless;

// The armor half of the headless probe's people mode (people spec 14.1.2.5, D180; split out of Program.cs by F1b with
// every line unchanged): the Planoman-look and role [peoplehash] lines (W2c) and the reflection calls into Core's
// internal look steps (fact 160: a signature change compiles cleanly and fails only when the probe runs). The armor
// track owns this file: AR1b keeps the reflection calls in step with LookOutfit.Finish and registers `armor-dump` and
// `--fit none` here, AR8 re-types the Planoman looks; Program.cs, the dispatch, never changes for them.
public static partial class Program
{
    /// <summary>
    /// The armor track's sub-modes and flags (AR1b; spec 14.1.2.5, 14.1.2.7, D157, D180). Called by
    /// <see cref="BuildPeopleModes"/>. None of them touches the default [peoplehash] run (note N4): <c>armor-dump</c> is
    /// its own sub-mode with its own count line, and its two flags apply to it only.
    /// <list type="bullet">
    /// <item><c>people armor-dump</c>: the shipped armor (each item alone, then the shipped set) composed on the chosen
    /// path, every piece with its path (layered or legacy, spec 14.1.2.7: "each piece's path is printed in armor-dump"),
    /// and every layered outfit's sentence (spec 3.8.9, D126) with its structure key's text.</item>
    /// <item><c>--gear legacy|layered</c> (default layered): the strangler switch, chosen EXPLICITLY (spec 14.1.2.7), never
    /// from an environment variable (RV4-R17: T35's environment list is untouched).</item>
    /// <item><c>--fit none</c>: no people's fit applies (GearLayersCatalog.WithoutFits, RA fix 20): the conformal rule K1
    /// only, printed on the dump's head line so a picture made with it is never taken for one with the race's rules.</item>
    /// </list>
    /// </summary>
    static partial void RegisterPeopleModesArmor(PeopleModes modes)
    {
        const string owner = "Program.People.Armor.cs (AR1b)";
        modes.Mode("armor-dump", owner,
                   "the shipped armor composed on the chosen gear path: each piece's path, each layered outfit's sentence (spec 3.8.9)",
                   PeopleArmorDump);
        // AR4h (spec 14.1.4 AR4h, T53, T84; review-2 note N4): `--gear` also applies to the default sub-mode, where it
        // OWNS ITS RUN, so `people --gear layered` replaces the default [peoplehash] list with the layered one and its own
        // count line, and the default `people` run stays byte-equal to the track's baseline (JC4.peoplehash) until AR8.
        // A flag that owns its run replaces the runner of every sub-mode it is given to (PeopleModes.TryParse), so the run
        // dispatches on the sub-mode: armor-dump keeps its own dump, the default sub-mode gets the layered list on
        // `layered` and the unchanged default list on `legacy` (the legacy path IS the default list).
        modes.Flag("--gear", owner,
                   "armor-dump: the gear path, legacy or layered (default layered; D157); the default sub-mode: layered prints " +
                   "the layered [peoplehash] list with its own count line (AR4h, T53), legacy the default list",
                   "<legacy|layered>", v => v is "legacy" or "layered", modes: new[] { PeopleModes.DefaultMode, "armor-dump" },
                   run: r => r.Mode.Name == "armor-dump" ? PeopleArmorDump(r)
                             : r.Value("--gear") == "layered" ? PeopleLayeredHash(r) : PeopleHash(r));
        modes.Flag("--fit", owner, "armor-dump only: none = no people's fit (K1 only; RA fix 20)", "<none>",
                   v => v == "none", modes: new[] { "armor-dump" });
    }

    /// <summary>
    /// <c>people armor-dump</c> (AR1b): composition only (Core, no meshes), so it is cheap and exact. The layered config is
    /// the PeopleConfigs set's when it carries one (AR1a's load), else loaded here from the content root through the same
    /// loader and catalog (GearLayersConfig.Load, GearLayersCatalog.Create), every warning and notice printed; a missing
    /// config leaves every slot on the revision-3 path, which the dump says piece by piece. Exit 0 when every look
    /// composed, else the body-failure exit.
    /// </summary>
    private static int PeopleArmorDump(PeopleRun run)
    {
        var root = run.Root;
        var layered = (run.Value("--gear") ?? "layered") == "layered";
        var fitsOff = run.Value("--fit") == "none";
        var (cfg, catalog) = LoadPeopleConfig(root);
        if (cfg is null || catalog is null) return ExitBodyFailure;
        var par = new ParallelOptions { MaxDegreeOfParallelism = run.Threads };
        var probe = PeopleProbe.Open(root, catalog, cfg, run.Rows, new PeopleKit(catalog, cfg, run.Rows, par), par);
        var set = PeopleConfigs.Load(root);
        var layers = LayeredCatalog(root, set, catalog, "[armordump]");
        if (layers is not null && fitsOff) layers = layers.WithoutFits();
        var ctx = probe.Ctx.WithPaths(layered ? GearPathMode.Layered : GearPathMode.Legacy, HeldPathMode.Legacy, set.Details, layers);
        var outfits = layers?.Config.Outfits.Sum(kv => kv.Value.Count) ?? 0;
        Console.Out.WriteLine($"[armordump] gear={(layered ? "layered" : "legacy")} fit={(fitsOff ? "none" : "race")} " +
                              $"layers={(layers is null ? "absent" : "loaded")} details={(set.Details is null ? "absent" : "loaded")} outfits={outfits}");

        var looks = PlanomanLooks(root, catalog).Where(l => l.Name.StartsWith("look.item.", StringComparison.Ordinal) || l.Name == "look.shipped").ToList();
        Console.Out.WriteLine($"[armordump] count={looks.Count}");
        var failed = 0;
        foreach (var (name, compose) in looks)
        {
            try
            {
                var recipe = compose(new PeopleProbe { Ctx = ctx, Kit = probe.Kit, Builder = probe.Builder, Assembler = probe.Assembler, Cfg = probe.Cfg, Par = probe.Par });
                var count = recipe.Pieces.Count(p => p.Source is not null);
                Console.Out.WriteLine($"[armordump] {name} pieces={recipe.Pieces.Count} layered={count} hash={recipe.Hash:x16}");
                foreach (var p in recipe.Pieces.Where(p => p.EquipSlot.Length > 0))
                    Console.Out.WriteLine($"[armorpiece] {name} {p.PieceId} path={(p.Source is null ? "legacy" : "layered")} " +
                                          $"equip={p.EquipSlot} stratum={(p.Stratum.Length == 0 ? "-" : p.Stratum)} ply={p.Ply} tier={p.Tier}");
                if (recipe.Layered is { } look && layers is not null && set.Details is { } details)
                    foreach (var o in look.Outfits)
                    {
                        foreach (var line in ArmorSentence.Sentence(o, look, layers.Config, details, recipe.Build).Split('\n'))
                            Console.Out.WriteLine($"[armorsentence] {name} {line}");
                        foreach (var line in ArmorSentence.KeyText(o).Split('\n'))
                            Console.Out.WriteLine($"[armorkey] {name} {line}");
                    }
                foreach (var n in recipe.Notices.Where(n => n.StartsWith("[layers]", StringComparison.Ordinal)))
                    Console.Out.WriteLine($"[armornotice] {name} {n}");
            }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {name} {e.GetType().Name}: {e.Message}");
                failed++;
            }
        }
        Console.Out.WriteLine($"[armordump] RESULT {(failed == 0 ? "PASS" : "FAIL")} failed={failed}");
        return failed == 0 ? ExitOk : ExitBodyFailure;
    }

    /// <summary>The layered catalog a run reads (AR1b's rule, shared by armor-dump and the layered list since AR4h): the
    /// PeopleConfigs set's when it carries one (AR1a's load), else loaded here from the content root through the same loader
    /// and catalog, every warning and notice printed under <paramref name="tag"/>; null when the files are absent.</summary>
    private static GearLayersCatalog? LayeredCatalog(string root, PeopleConfigSet set, KitCatalog catalog, string tag)
    {
        if (set.Layers is GearLayersCatalog loaded) return loaded;
        var (config, warning, notices) = GearLayersConfig.Load(root);
        if (warning is not null) Console.Out.WriteLine($"{tag} warning {warning}");
        foreach (var n in notices) Console.Out.WriteLine($"{tag} notice {n}");
        if (config is null) return null;
        var (created, more) = GearLayersCatalog.Create(config, catalog, set.Details);
        foreach (var n in more) Console.Out.WriteLine($"{tag} notice {n}");
        return created;
    }

    // =================================================================================================================
    // The layered [peoplehash] list (AR4h; spec 10.1, 13, T53, T84; review-2 note N4)
    // =================================================================================================================

    /// <summary>
    /// <c>people --gear layered [--threads n]</c> (AR4h): the LAYERED [peoplehash] list, printed only under this flag with its
    /// own <c>[peoplehash] count=</c> line (note N4), so the default list (T84's baseline) never gains or changes a line.
    /// THE LIST, fixed from the layered config before anything is meshed (so a look that fails later is a short line a gate
    /// can count): every outfit of every armor slot in the loaded catalog at tiers 1-4 worn alone on Planoman
    /// (<c>layered.&lt;slot&gt;.&lt;outfit&gt;.t&lt;tier&gt;</c>), then every outfit id that outfits all five armor slots worn
    /// head to toe (<c>layered.full.&lt;outfit&gt;.t&lt;tier&gt;</c>), then armor-dump's shipped items and shipped set composed
    /// on the layered path (<c>layered.look.item.&lt;id&gt;</c>, <c>layered.look.shipped</c>). Slots, outfits and tiers run in
    /// ordinal order, never a dictionary's.
    /// EACH LINE: <c>[peoplehash] &lt;name&gt; &lt;MeshKey:x16&gt; &lt;LOD0 mesh hash:x16&gt;</c>, the look meshed and assembled
    /// exactly as the lab draws it (<see cref="LayeredMeshes"/>: every layered asset through LayerBuilder, its details, its
    /// exposed edges' modules and PieceBuilder; every revision-3 piece through MeshPiece), so T53's "one look hash and piece
    /// bytes across two processes and across --threads 1 and 8" is a claim about the bytes the figures are drawn from.
    /// Beside them, never counted and never a determinism claim: one <c>[peoplebuild]</c> line per look (its vertices per
    /// LOD split by share: base body, revision-3 pieces and layer assets, against spec 13's layer-shell row 9,500 / 3,000 /
    /// 1,150) and, for the T4 head-to-toe looks, one <c>[peoplepiece]</c> line per layered asset (its warm 3-LOD build,
    /// forms to meshes, against spec 13's 40 ms target and 120 ms gate). Exit 0 when every look built.
    /// </summary>
    private static int PeopleLayeredHash(PeopleRun run)
    {
        var (root, threads) = (run.Root, run.Threads);
        var (cfg, catalog) = LoadPeopleConfig(root);
        if (cfg is null || catalog is null) return ExitBodyFailure;
        Console.Out.WriteLine($"[peopleqos] power-throttling {OptOutOfPowerThrottling()} threads={threads}");
        var par = new ParallelOptions { MaxDegreeOfParallelism = threads };
        var kit = new PeopleKit(catalog, cfg, run.Rows, par);
        var set = PeopleConfigs.Load(root);
        var layers = LayeredCatalog(root, set, catalog, "[peoplelayered]");
        if (layers is null || set.Details is not { } details)
        {
            // The count line still comes first: a run with no layered config names zero looks and says why, so a gate that
            // expected the list reads a short run, never a pass.
            Console.Out.WriteLine("[peoplehash] count=0");
            Console.Out.WriteLine($"[peopleerror] layered the layered config or the detail library did not load (layers={(layers is null ? "absent" : "loaded")}, details={(set.Details is null ? "absent" : "loaded")})");
            return ExitBodyFailure;
        }
        var probe = PeopleProbe.Open(root, catalog, cfg, run.Rows, kit, par);
        var ctx = probe.Ctx.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, details, layers);
        var looks = LayeredLookList(root, catalog, layers);
        Console.Out.WriteLine($"[peoplehash] count={looks.Count}");
        // The layered assembler carries the detail library and the layered config (AR2b's masking, exposure and inter-layer
        // AO read them), built as LayerMaskingTests' bench builds it and as the lab's layered figures are.
        var asm = new LookAssembler(catalog, cfg, set.Palette, set.Npc.Muted, set.Gear.SlotCodes, par) { Details = details, Layers = layers.Config };
        var builder = new PieceBuilder(kit, set.Palette, set.Npc.Muted);
        var failed = 0;
        // THE MEASURING STICK FIRST (review rv-AR4h finding 5): [peoplethick] and [peoplegap] become R3's baselines, so
        // the ray and stack logic behind them is read once on synthetic meshes whose answers are known before any look
        // is measured. A wrong answer is an error line and a failed run (the numbers after it cannot be trusted), but
        // the list still prints, so the hash lines stay comparable.
        foreach (var (label, got, want, ok) in ArmorMetrics.SelfCheck())
        {
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[peoplemetrics] self-check {label} got {got:0.0000} want {want:0.0000} {(ok ? "ok" : "BROKEN")}"));
            if (!ok)
            {
                Console.Out.WriteLine($"[peopleerror] armor-metrics self-check {label} reads a wrong answer");
                failed++;
            }
        }
        foreach (var (name, compose) in looks)
        {
            try
            {
                var look = compose(ctx);
                var notices = new List<string>(look.Notices);
                var tally = new CloseTally();
                var meshes = LayeredMeshes(look, asm, builder, kit, layers, details, notices, out var assets, tally);
                // A fresh base body per look, as the default list's PeopleProbe.Assemble meshes one: the masks a look cuts
                // on a shared base would otherwise depend on which looks were assembled before it.
                var b = asm.MeshBase(kit, look.Race, look.Build, look.Head);
                // ROW W2 (request W1-1 / W2-1 item 1, review2 N-S2-11): the probe prints the bytes the lab draws, the
                // CONFORMAL visible surface of every layer on the conformal path (LookAssembler.Conformal over this base),
                // so the hash, the shares and the metrics below are of the drawn surface, not the formed solid.
                meshes = asm.Conformal(look, b, meshes, kit, layers, notices).ToList();
                var arrays = new BodyArrays[3];
                var shares = new string[3];
                // AssemblySources numbers the DRAWN meshes, which the assembler orders by the look's pieces and, within a
                // layered piece's several meshes, by recipe id: so the k-th drawn mesh belongs to the look piece whose run
                // of meshes covers k, and whether it is layered is that piece's.
                var layeredAt = look.Pieces.SelectMany(p => Enumerable.Repeat(p.Source is not null, meshes.Count(m => ReferenceEquals(m.Piece, p)))).ToArray();
                for (var lod = 0; lod < 3; lod++)
                {
                    arrays[lod] = asm.Assemble(look, b, meshes, lod, out var more, out var sources);
                    notices.AddRange(more);
                    int baseV = 0, legacyV = 0, layeredV = 0;
                    foreach (var m in sources.Mesh)
                    {
                        if (m < 0) baseV++;
                        else if (m < layeredAt.Length && layeredAt[m]) layeredV++;
                        else legacyV++;
                    }
                    shares[lod] = string.Create(CultureInfo.InvariantCulture, $"lod{lod} base={baseV} rev3={legacyV} layered={layeredV}");
                }
                Console.Out.WriteLine($"[peoplehash] {name} {look.MeshKey:x16} {arrays[0].ComputeHash():x16}");
                Console.Out.WriteLine(VertsLine("[peoplebuild]", name, arrays, catalog.Budgets.LookVerts)
                                      + $" build={look.Build} head={look.Head} pieces={look.Pieces.Count} assets={assets} meshes={meshes.Count}"
                                      + $" shares {string.Join("; ", shares)} (layer shells 9500/3000/1150, spec 13)");
                // THE REPORTED METRICS OF THE THIN METHOD (PROPOSAL rev 2, 3.3, 3.9; AR4h): printed beside the hash, never
                // counted and never gated here. The face-by-face thickness totals and the open gaps are read on the LOD0
                // meshes in the bind pose (the frame PROPOSAL 3.3's measured table was taken in, so the two compare line for
                // line); the close rung reads the records the shader is handed (eye8 draws LOD0, eye4 LOD-H) and the
                // records that survive LOD0's assembly (AssemblePeople, after the hash's plain assembly, so the hash line
                // is the bytes it always was).
                var (thick, gaps) = ArmorMetrics.Read(kit, look, b, meshes);
                Console.Out.WriteLine($"[peoplethick] {name} {thick}");
                Console.Out.WriteLine($"[peoplegap] {name} {gaps}");
                var assembled = asm.AssemblePeople(look, b, meshes, "0", out var closeNotices);
                notices.AddRange(closeNotices);
                Console.Out.WriteLine($"[peopleclose] {name} {tally.Text(assembled.Regions.Count)}");
                foreach (var n in notices.Concat(arrays.SelectMany(a => a.Stats.Notices)).Distinct(StringComparer.Ordinal))
                    Console.Out.WriteLine($"[peoplenotice] {name} {n}");
                if (name.StartsWith("layered.full.", StringComparison.Ordinal) && name.EndsWith(".t4", StringComparison.Ordinal))
                    PieceTimings(name, look, asm, builder, kit, layers, details);
            }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {name} {e.GetType().Name}: {e.Message}");
                failed++;
            }
        }
        Console.Out.WriteLine($"people={looks.Count} failed={failed}");
        return failed == 0 ? ExitOk : ExitBodyFailure;
    }

    /// <summary>The five armor slots, in the order a head-to-toe figure is dressed (spec 3.8.19.2's groups).</summary>
    private static readonly string[] ArmorSlots = { "chestplate", "helmet", "gauntlets", "leggings", "boots" };

    /// <summary>
    /// The layered list's names and compositions (see <see cref="PeopleLayeredHash"/>), from the catalog's shared outfit
    /// rows only (a people's own outfits are its fit's, drawn through the family map on that people's figures). Each
    /// composition is a D66 preview item per slot (<c>preview:&lt;slot&gt;:&lt;outfit&gt;:&lt;tier&gt;:&lt;material&gt;</c>, the
    /// outfit row's base material or steel for "item", so the outfit, the tier and the material are named outright and no item id draws a variant) worn through PlayerLook.For on
    /// the layered context, the game's own path (spec 4.8).
    /// </summary>
    private static List<(string Name, Func<LookContext, LookRecipe> Compose)> LayeredLookList(string root, KitCatalog catalog, GearLayersCatalog layers)
    {
        var list = new List<(string, Func<LookContext, LookRecipe>)>();
        var outfits = layers.Config.Outfits;
        foreach (var slot in outfits.Keys.OrderBy(s => s, StringComparer.Ordinal))
            foreach (var outfit in outfits[slot].Keys.OrderBy(o => o, StringComparer.Ordinal))
                for (var tier = 1; tier <= 4; tier++)
                {
                    var (s, o, t) = (slot, outfit, tier);
                    list.Add(($"layered.{s}.{o}.t{t}", ctx => LayeredWear(ctx, new[] { (s, o, t) })));
                }
        var full = outfits.Values.SelectMany(v => v.Keys).Distinct(StringComparer.Ordinal)
                          .Where(o => ArmorSlots.All(s => outfits.TryGetValue(s, out var row) && row.ContainsKey(o)))
                          .OrderBy(o => o, StringComparer.Ordinal);
        foreach (var outfit in full)
            for (var tier = 1; tier <= 4; tier++)
            {
                var (o, t) = (outfit, tier);
                list.Add(($"layered.full.{o}.t{t}", ctx => LayeredWear(ctx, ArmorSlots.Select(s => (s, o, t)).ToArray())));
            }
        // armor-dump's shipped looks, on the layered context the caller hands in (PlanomanLooks composes through
        // PlayerLook.For on whatever context its probe carries).
        foreach (var (name, compose) in PlanomanLooks(root, catalog).Where(l => l.Name.StartsWith("look.item.", StringComparison.Ordinal) || l.Name == "look.shipped"))
        {
            var c = compose;
            list.Add(($"layered.{name}", ctx => c(new PeopleProbe { Ctx = ctx, Kit = null!, Builder = null!, Assembler = null!, Cfg = null!, Par = null! })));
        }
        return list;
    }

    /// <summary>A Planoman preview look wearing each (slot, outfit, tier) as D66's preview item, through
    /// PlayerLook.For on <paramref name="ctx"/>.</summary>
    internal static LookRecipe LayeredWear(LookContext ctx, IReadOnlyList<(string Slot, string Outfit, int Tier)> wear)
    {
        var eq = new EquipmentManager();
        var layers = ctx.Layers as GearLayersCatalog;
        foreach (var (slot, outfit, tier) in wear)
        {
            // D66's material rule (the lab's OutfitMaterial): the outfit row's own base material, steel for "item".
            var material = layers is not null && layers.Config.Outfits.TryGetValue(slot, out var rows) && rows.TryGetValue(outfit, out var row)
                           && row.BaseMaterial != "item" ? row.BaseMaterial : "steel";
            eq.Slots[slot] = new EquipmentItem
            {
                ItemId = string.Create(CultureInfo.InvariantCulture, $"preview:{slot}:{outfit}:{tier}:{material}"),
                Name = string.Create(CultureInfo.InvariantCulture, $"Preview {outfit} (T{tier} {material})"),
                Tier = tier, Rarity = "common", Slot = slot, Defense = 0, ItemType = "armor", Subtype = outfit, Tags = new List<string>(),
            };
        }
        return PlayerLook.For(eq, new PlayerLookState(null), ctx);
    }

    /// <summary>
    /// Every piece mesh of a look, the layered ones included: the one layered meshing chain (LayeredMeshing.MeshesOf, row
    /// W0, request AR4h-1), the very function PeopleLab's layered sets and the bench call, at LOD0-LOD2 only (no detail
    /// level: the hash line is LOD0's plain assembly). WHY ONE CALL: until W0 this file held its own copy of the chain
    /// (and of the lab's AssetInk), equal to the lab's only because both were written from the bench, so the claim that
    /// each [peoplehash] line is of the bytes the lab draws rested on two copies staying in step; now it is by
    /// construction, and LayeredMeshingTests holds that no other file composes the chain. <paramref name="assets"/>
    /// counts the layered assets; <paramref name="tally"/> sees every asset's records and instances (the close rung).
    /// </summary>
    private static List<PieceMesh> LayeredMeshes(LookRecipe look, LookAssembler asm, PieceBuilder builder, PeopleKit kit,
                                                 GearLayersCatalog layers, GearDetailsConfig details, List<string> notices, out int assets,
                                                 CloseTally? tally = null)
        => LayeredMeshing.MeshesOf(look, asm, builder, kit, layers, details, null, notices, out assets, tally is null ? null : tally.Add);

    /// <summary>
    /// THE CLOSE RUNG'S COUNTS OF ONE LOOK (PROPOSAL rev 2, 3.9: "for the same look, at eye8, the new build must have at
    /// least today's count of INK and film records"; AR4h prints them, REPORTED, not yet a gate): the INK records handed
    /// to the asset pieces (by region kind), the records the shader receives after assembly at LOD0 (eye8's level; the
    /// assembler drops a record no vertex wants and merges equal ones), and every placed module instance's depth at the
    /// lod0 and lodH ladder columns (a cell's deepest word: sil, relief, crease, ink, finish, none). FILM is printed as
    /// 0 because no film form exists yet (it arrives with FIN-2 and the R4 shader terms): the line names it, so the
    /// baseline taken today reads as "no film", never as a missing column. The lab's record carries the same counts.
    /// </summary>
    internal sealed class CloseTally
    {
        private int _inputs;
        private int _modules;
        private readonly SortedDictionary<string, int> _kinds = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> _lod0 = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> _lodH = new(StringComparer.Ordinal);

        /// <summary>The depth words, deepest first (T82's ranking: a cell holding several reads its deepest).</summary>
        internal static readonly string[] Words = { "sil", "relief", "crease", "ink", "finish", "none" };

        public void Add(IEnumerable<InkRegion> ink, IEnumerable<DetailBuilder.ModuleInstance> instances)
        {
            foreach (var r in ink)
            {
                _inputs++;
                _kinds[r.Kind] = _kinds.GetValueOrDefault(r.Kind) + 1;
            }
            foreach (var i in instances)
            {
                _modules++;
                // The ladder's columns are v, lodH, lod0, lod1, lod2 (GearGrammar.LadderColumns).
                Bump(_lodH, Deepest(i.Ladder.Count > 1 ? i.Ladder[1] : Array.Empty<string>()));
                Bump(_lod0, Deepest(i.Ladder.Count > 2 ? i.Ladder[2] : Array.Empty<string>()));
            }
        }

        private static void Bump(SortedDictionary<string, int> d, string w) => d[w] = d.GetValueOrDefault(w) + 1;

        /// <summary>A ladder cell's deepest word; an unresolved byDepth reads as relief (T82's rank for it).</summary>
        internal static string Deepest(IReadOnlyList<string> cell)
        {
            foreach (var w in Words)
                if (cell.Contains(w)) return w;
            return cell.Contains(GearGrammar.DepthByDepth) ? "relief" : "none";
        }

        private static string Depths(SortedDictionary<string, int> d)
            => string.Join(" ", Words.Select(w => string.Create(CultureInfo.InvariantCulture, $"{w}={d.GetValueOrDefault(w)}")));

        public string Text(int assembled)
            => string.Create(CultureInfo.InvariantCulture,
                $"ink={_inputs} ({string.Join(" ", GearGrammar.InkRegionKinds.Select(k => string.Create(CultureInfo.InvariantCulture, $"{k}={_kinds.GetValueOrDefault(k)}")))}) ")
               + string.Create(CultureInfo.InvariantCulture,
                $"assembledLod0={assembled} film=0 (no film form until FIN-2) modules={_modules} lod0[{Depths(_lod0)}] lodH[{Depths(_lodH)}] (PROPOSAL 3.9, reported)");
    }

    /// <summary>
    /// Spec 13's layered-piece row, measured (AR4h; never a determinism claim): each layered asset of a T4 head-to-toe look
    /// built from its forms to its three LOD meshes twice, the second (warm) build timed and printed against the 40 ms
    /// target and 120 ms gate. A one-asset look is composed by meshing only that asset's pieces (the base and the other
    /// assets are not part of a piece's build cost).
    /// </summary>
    private static void PieceTimings(string name, LookRecipe look, LookAssembler asm, PieceBuilder builder, PeopleKit kit,
                                     GearLayersCatalog layers, GearDetailsConfig details)
    {
        foreach (var p in look.Pieces.Where(p => p.Source is not null))
        {
            var one = new LookRecipe
            {
                KitVersion = look.KitVersion, Race = look.Race, Build = look.Build, Head = look.Head, SkinTone = look.SkinTone,
                AccentTone = look.AccentTone, HairTone = look.HairTone, UnderlayerTint = look.UnderlayerTint, Muted = look.Muted,
                ArmSplayDeg = look.ArmSplayDeg, WingOutDeg = look.WingOutDeg, WingBackDeg = look.WingBackDeg, Pieces = new[] { p },
                Held = look.Held, Flair = look.Flair, Mark = look.Mark, DevMarker = look.DevMarker, Notices = Array.Empty<string>(),
            };
            var runs = new double[2];
            var count = 0;
            for (var k = 0; k < runs.Length; k++)
            {
                var sw = Stopwatch.StartNew();
                count = LayeredMeshes(one, asm, builder, kit, layers, details, new List<string>(), out _).Count;
                runs[k] = sw.Elapsed.TotalMilliseconds;
            }
            var warm = runs[^1];
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[peoplepiece] {name} {p.Source!.Instance.AssetId} meshes={count} cold={runs[0]:0.0}ms warm={warm:0.0}ms (spec 13: target 40, gate 120){(warm > 120 ? " OVER-GATE" : warm > 40 ? " over-target" : "")}"));
        }
    }

    /// <summary>
    /// The two look steps a race look is finished by, which Core keeps internal (<c>LookOutfit.Finish</c> on a race,
    /// <c>LookRace.WingYield</c>), reached by name. WHY reflection rather than a copy: spec 4.4's rule is ONE
    /// implementation of the race's replacements, hide rules, placement parameters and sort, so a look this probe hashes
    /// is exactly a look the game would compose; a second copy here could drift and still print a stable hash. The
    /// visual suite reaches the same two methods the same way (EnvelopeTests' CoreLooks); a renamed method is an
    /// exception naming it, never a silently different look. PeopleLab's races set does the same.
    /// </summary>
    private static class CoreLookSteps
    {
        private static readonly Assembly Core = typeof(LookContext).Assembly;
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

        private static MethodInfo Method(string type, string name, int parameters)
            => Core.GetType(type, throwOnError: true)!.GetMethods(Any).SingleOrDefault(m => m.Name == name && m.GetParameters().Length == parameters)
               ?? throw new InvalidOperationException($"{type}.{name} with {parameters} parameters is gone; the race look steps have one implementation (spec 4.4)");

        private static readonly Lazy<MethodInfo> FinishM = new(() => Method("Game1.Core.Looks.LookOutfit", "Finish", 6));
        private static readonly Lazy<MethodInfo> WingYieldM = new(() => Method("Game1.Core.Looks.LookRace", "WingYield", 2));

        /// <summary>LookOutfit.Finish(candidates, race, build, ctx, head, slotMaterials: null).</summary>
        public static IReadOnlyList<LookPiece> Finish(IEnumerable<LookPiece> pieces, string race, string build, string head, LookContext ctx)
            => (IReadOnlyList<LookPiece>)FinishM.Value.Invoke(null, new object?[] { pieces.ToList(), race, build, ctx, head, null })!;

        /// <summary>LookRace.WingYield(block, finished): the wings' rest turn while a listed piece is worn.</summary>
        public static (float Out, float Back) WingYield(KitRace? block, IReadOnlyList<LookPiece> finished)
        {
            var t = (ValueTuple<float, float>)WingYieldM.Value.Invoke(null, new object?[] { block, finished })!;
            return (t.Item1, t.Item2);
        }
    }

    /// <summary>The shipped armor items (spec 3.1.9), one per row, in the table's order.</summary>
    private static readonly (string Slot, string Item)[] ShippedArmor =
    {
        ("chestplate", "leather_tunic"), ("chestplate", "iron_chestplate"), ("helmet", "steel_helm"),
        ("leggings", "steel_leggings"), ("boots", "iron_boots"), ("gauntlets", "iron_studded_gauntlets"),
    };

    /// <summary>
    /// W2c (spec 10.1): the Planoman looks of the fixed list, in this order, each a name and how to compose it:
    /// <c>look.item.&lt;itemId&gt;</c>, the six shipped armor items each worn alone; <c>look.shipped</c>, the full shipped set
    /// (one item per slot, the heavier chest of the two, so the iron chest plate, as the shipped gear is played);
    /// <c>look.&lt;slot&gt;.&lt;family&gt;.s&lt;step&gt;</c>, one look per Planoman family (a race-only family is the races'
    /// and W2e's) at every step, as a D66 preview item through PlayerLook.For, so the variant is the one the item's own
    /// id hashes to, exactly as ARMOR_LOADOUT would draw it; and <c>look.role.&lt;role&gt;.v&lt;v&gt;</c>, every role preset's
    /// variants 0 to 3 (fewer where the preset has fewer), each the first seed "&lt;role&gt;:&lt;i&gt;" whose variation index is
    /// v (BootLooks' rule), on a fixed nation so the guard's tabard and emblem are in the hash. WHY THE NAMES ARE BUILT
    /// HERE, from the catalog and npc-looks.json only: the count line comes first, so the list must be known before a
    /// single mesh exists, and a look that fails later prints an error in its place rather than shortening the list.
    /// Every composition is pure (spec 4): items from the equipment database as the game boots it, preview items as
    /// CombatWorld.Armor builds them, villagers through NpcLook.For.
    /// </summary>
    private static List<(string Name, Func<PeopleProbe, LookRecipe> Compose)> PlanomanLooks(string root, KitCatalog catalog)
    {
        var list = new List<(string, Func<PeopleProbe, LookRecipe>)>();
        // The game's own two equipment files (CombatWorld boots exactly these), loaded once, on first use.
        var equipment = new Lazy<EquipmentDatabase>(() =>
        {
            var db = new EquipmentDatabase();
            foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
            {
                var p = Path.Combine(root, "items.JSON", f);
                if (File.Exists(p)) db.LoadFromFile(p);
            }
            return db;
        });
        EquipmentItem Item(string id) => equipment.Value.CreateEquipmentFromId(id)
                                         ?? throw new InvalidOperationException($"'{id}' is not in the game's equipment files");
        LookRecipe Wear(PeopleProbe probe, params (string Slot, EquipmentItem Item)[] items)
        {
            var eq = new EquipmentManager();
            foreach (var (slot, item) in items) eq.Slots[slot] = item;
            return PlayerLook.For(eq, new PlayerLookState(null), probe.Ctx);
        }

        foreach (var (slot, id) in ShippedArmor)
            list.Add(($"look.item.{id}", p => Wear(p, (slot, Item(id)))));
        list.Add(("look.shipped", p => Wear(p, ShippedArmor.Where(a => a.Item != "leather_tunic").Select(a => (a.Slot, Item(a.Item))).ToArray())));

        foreach (var (slot, fams) in catalog.Families)
            foreach (var (family, f) in fams)
            {
                if (f.Races.Count > 0) continue;
                for (var step = 1; step <= 4; step++)
                {
                    var tier = step;
                    list.Add(($"look.{slot}.{family}.s{step}", p => Wear(p, (slot, Preview(p.Ctx, slot, family, tier)))));
                }
            }

        // The roles: npc-looks.json's presets in key order, aliases ("same") left out, as RoleLooks reads them.
        var npc = PeopleConfigs.Load(root).Npc;
        foreach (var (role, preset) in npc.Presets.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (preset.Variants <= 0) continue;
            for (var v = 0; v < Math.Min(4, preset.Variants); v++)
            {
                var variant = v;
                list.Add(($"look.role.{role}.v{v}", p => RoleLook(p.Ctx, role, variant)));
            }
        }
        return list;
    }

    /// <summary>A D66 preview item exactly as CombatWorld.Armor's loadout builds one: the family's weight word from
    /// gear-looks.json's familyFor, its base material (the preview default where the family is the item's own).</summary>
    private static EquipmentItem Preview(LookContext ctx, string slot, string family, int tier)
    {
        var f = ctx.Kit.Families[slot][family];
        var material = f.BaseMaterial == "item" ? ctx.Gear.PreviewDefaults.ItemMaterial : f.BaseMaterial;
        var weight = ctx.Gear.FamilyFor.TryGetValue(slot, out var byWeight)
            ? byWeight.Where(kv => kv.Value.Contains(family)).Select(kv => kv.Key).FirstOrDefault() : null;
        return new EquipmentItem
        {
            ItemId = string.Create(CultureInfo.InvariantCulture, $"preview:{slot}:{family}:{tier}:{material}"),
            Name = string.Create(CultureInfo.InvariantCulture, $"Preview {family} (T{tier} {material})"),
            Tier = tier, Rarity = "common", Slot = slot, Defense = 0, ItemType = "armor", Subtype = family,
            Tags = weight is null ? new List<string>() : new List<string> { weight },
        };
    }

    /// <summary>One villager of a role at variation index <paramref name="v"/> (the first seed that draws it), through
    /// the settlement-role word that names the role (else its template name), on the nation Korsheim, Planoman.</summary>
    private static LookRecipe RoleLook(LookContext ctx, string role, int v)
    {
        var npc = ctx.Npc;
        var preset = npc.Presets[role];
        string? WordFor(string source) => npc.RoleRules.FirstOrDefault(r => r.Source == source)?.Map.FirstOrDefault(kv => kv.Value == role).Key;
        var settlement = WordFor("settlementRole");
        var template = settlement is null ? WordFor("templateName") : null;
        var seed = Enumerable.Range(0, 400).Select(i => string.Create(CultureInfo.InvariantCulture, $"{role}:{i}"))
                       .First(s => LookHash.Pick(s + ":v", Math.Max(1, preset.Variants)) == v);
        var facts = new NpcFacts { Id = seed, LookSeed = seed, SettlementRole = settlement, TemplateName = template, Nation = "Korsheim" };
        var emblems = EmblemTable.Build(new[] { "Korsheim" }, Array.Empty<string>(), npc);
        return NpcLook.For(facts, ctx, emblems, devMarkersOn: false);
    }

    // =================================================================================================================
    // The thin method's reported geometry metrics (AR4h; PROPOSAL rev 2, 3.3; never gates here)
    // =================================================================================================================

    /// <summary>
    /// THE FACE-BY-FACE THICKNESS TOTALS AND THE OPEN GAPS (PROPOSAL rev 2, 3.3), read on one look's LOD0 meshes in the
    /// bind pose, REPORTED beside the layered [peoplehash] lines (AR4h; the gates are R3's, after the thin substrate).
    /// <para>HOW. Each sample is a ray from a body part's axis point (PieceBuilder.BaseGeometry.Centre at the canonical s
    /// carried to the body, LayerGeometry.BodyS) along body theta (LayerGeometry.Dir: 0 the front, 90 the outer side of a
    /// sided part and the right of the torso, 270 the inner side): the rule LayeredBench.Axis gives the bench and the
    /// thickness unit cast its rays with, so the numbers here compare line for line with PROPOSAL 3.3's measured table
    /// (review3/thickness/dump). The SKIN is where the ray leaves the bare base body (its own LOD0 mesh, never the
    /// assembled one, which is masked under the armor); the NEXT BODY is where it enters the base again (the arm across
    /// the armpit, the other thigh). The face TOTAL is the outer edge of the armor stacked on the skin: every armor
    /// span (each piece mesh's own solid intervals along the ray, unioned) that starts within the stack tolerance of the
    /// stack so far is joined to it, so a plate over mail over a gambeson reads as one total and a neighbour's armor
    /// across a gap does not (StackTolerance, PROPOSAL 3.3's hang standoff); a hang face reads the REACH instead, the
    /// outermost armor surface before the next body, because a hang stands off by design.</para>
    /// <para>THE GAPS. On the four gap rays (the armpit and the chest side on the torso's right, between the thighs and
    /// between the shins from the right leg inward) the bare gap is skin to next body, and the free gap is the longest
    /// interval inside it that no armor span covers; "open" is free over bare, against PROPOSAL 3.3's "at least 60%
    /// open". 3.3's caveat stands: these are bind-pose gaps; the rest pose closes the armpit by 32.5 degrees, and R3
    /// re-measures there before Drill 1.</para>
    /// <para>UNITS. Plan units (the meshes' tiles over the base recipe's Unit), and each total also as a percentage of
    /// the host radius on that ray (axis to skin), the form PROPOSAL 3.10 says every race is judged in. The limits are
    /// Planoman's plan numbers from 3.3's face table; the layered list is Planoman's, so they apply as written.</para>
    /// </summary>
    internal static class ArmorMetrics
    {
        /// <summary>How far an armor span may start beyond the stack so far and still join it (plan): 3.3's hang standoff
        /// (at most 0.004). A wider space is a gap, and what lies beyond it is another face's armor or a hang.</summary>
        internal const double StackTolerance = 0.004;

        /// <summary>A zero-thickness face reads at most this much (plan; half a millimetre at Planoman's scale), so the
        /// suit's paint and the mesher's half-cell noise are not read as armor on a face whose limit is 0.</summary>
        internal const double ZeroFace = 0.0005;

        /// <summary>One sample ray: the part, its canonical s, body theta (degrees), or straight up from the axis point.</summary>
        internal sealed record Ray(string Part, double S, double Theta, bool Up = false)
        {
            public string Label => Up ? string.Create(CultureInfo.InvariantCulture, $"{Part}@{S:0.00}/up")
                                      : string.Create(CultureInfo.InvariantCulture, $"{Part}@{S:0.00}/{Theta:0}");
        }

        /// <summary>One face of PROPOSAL 3.3's table: its name, its rays, its limit (plan) and, for the limbs' outer and
        /// front faces, the band's lower edge (under it is "under the band", a light outfit's normal read, never a flag),
        /// and whether it reads the reach (a hang) rather than the stack.</summary>
        internal sealed record Face(string Name, double Max, double Min, bool Reach, Ray[] Rays);

        /// <summary>PROPOSAL 3.3's face table, on the right side (the left mirrors it): torso front and back at most 0.015;
        /// the torso side under the arm (s 0.60-0.75) at most 0.002; the shoulder top at most 0.025; the outer and front
        /// faces of the limbs 0.008-0.012; the inner upper arm and forearm at most 0.002; the inner thigh 0 (suit only);
        /// the inner shin at most 0.004; and the hips' hang reach at most 0.030.</summary>
        internal static readonly Face[] Faces =
        {
            new("torso.front", 0.015, 0, false, new[] { new Ray("torso", 0.70, 0), new Ray("torso", 0.47, 0) }),
            new("torso.back", 0.015, 0, false, new[] { new Ray("torso", 0.70, 180), new Ray("torso", 0.47, 180) }),
            new("torso.side", 0.002, 0, false, new[] { new Ray("torso", 0.70, 90), new Ray("torso", 0.60, 90) }),
            new("shoulder.top", 0.025, 0, false, new[] { new Ray("arm.R", 0.06, 0, Up: true) }),
            new("limb.outer", 0.012, 0.008, false, new[] { new Ray("arm.R", 0.30, 90), new Ray("arm.R", 0.70, 90), new Ray("leg.R", 0.25, 90), new Ray("leg.R", 0.66, 90) }),
            new("limb.front", 0.012, 0.008, false, new[] { new Ray("arm.R", 0.30, 0), new Ray("arm.R", 0.70, 0), new Ray("leg.R", 0.25, 0), new Ray("leg.R", 0.66, 0) }),
            new("arm.inner", 0.002, 0, false, new[] { new Ray("arm.R", 0.30, 270), new Ray("arm.R", 0.70, 270) }),
            new("thigh.inner", 0, 0, false, new[] { new Ray("leg.R", 0.25, 270) }),
            new("shin.inner", 0.004, 0, false, new[] { new Ray("leg.R", 0.66, 270) }),
            new("hips.hang", 0.030, 0, true, new[] { new Ray("torso", 0.20, 0), new Ray("torso", 0.20, 90), new Ray("torso", 0.20, 180) }),
        };

        /// <summary>The four gap rays of PROPOSAL 3.3's gate table (its bare gaps, measured by the thickness unit at LOD0 in
        /// the bind pose: 0.0310, 0.0904, 0.0109 and 0.0438).</summary>
        internal static readonly (string Name, Ray Ray)[] Gaps =
        {
            ("armpit", new Ray("torso", 0.70, 90)), ("chest.side", new Ray("torso", 0.60, 90)),
            ("thighs", new Ray("leg.R", 0.25, 270)), ("shins", new Ray("leg.R", 0.66, 270)),
        };

        /// <summary>PROPOSAL 3.3: "at least 60% open".</summary>
        internal const double OpenMin = 0.60;

        /// <summary>
        /// The two reported lines of one look: the faces (each its worst ray's total, plan and % of the host radius,
        /// against its limit: ok, under the band, OVER, or bare when no armor touches it) and the gaps (bare, free, open
        /// fraction, against 60%). Pure and deterministic: the rays and the meshes are the look's, the order the tables'.
        /// </summary>
        public static (string Faces, string Gaps) Read(PeopleKit kit, LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> meshes)
        {
            var unit = baseMesh.Recipe.Unit;
            var geo = LayerGeometry.Base(kit, look.Race, look.Build, look.Head);
            var canon = LayerGeometry.Canon(kit, look.Race, look.Build, look.Head);
            var body = Tris(baseMesh.Lod(0), unit);
            var armor = meshes.Select(m => Tris(m.Lod(0), unit)).Where(t => t.Length > 0).ToList();
            var faces = new List<string>();
            foreach (var f in Faces)
            {
                (double Total, double R, string Ray)? worst = null;
                foreach (var ray in f.Rays)
                {
                    if (Cast(geo, canon, ray, body, armor, f.Reach) is not { } m) continue;
                    if (worst is null || m.Total > worst.Value.Total) worst = (m.Total, m.R, ray.Label);
                }
                if (worst is not { } w)
                {
                    faces.Add($"{f.Name} unread");
                    continue;
                }
                var limit = f.Max <= 0 ? ZeroFace : f.Max;
                var verdict = w.Total <= 1e-6 ? "bare" : w.Total > limit ? "OVER" : w.Total < f.Min ? "under-band" : "ok";
                var band = f.Min > 0 ? string.Create(CultureInfo.InvariantCulture, $"{f.Min:0.000}-{f.Max:0.000}")
                                     : string.Create(CultureInfo.InvariantCulture, $"<={f.Max:0.000}");
                faces.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{f.Name} {w.Total:0.0000} ({100 * w.Total / w.R:0.#}% r) {band} {verdict} at {w.Ray}{(f.Reach ? " reach" : "")}"));
            }
            var gaps = new List<string>();
            foreach (var (name, ray) in Gaps)
            {
                if (Gap(geo, canon, ray, body, armor) is not { } g)
                {
                    gaps.Add($"{name} no-bare-gap");
                    continue;
                }
                var open = g.Bare > 0 ? g.Free / g.Bare : 0;
                gaps.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{name} bare {g.Bare:0.0000} free {g.Free:0.0000} open {100 * open:0}% {(open >= OpenMin ? "ok" : g.Free <= 1e-6 ? "CLOSED" : "SHUT")}"));
            }
            return ("faces(bind,lod0,plan) " + string.Join("; ", faces) + " (PROPOSAL 3.3, reported)",
                    "gaps(bind,lod0,plan) " + string.Join("; ", gaps) + " (open >= 60%, PROPOSAL 3.3, reported)");
        }

        /// <summary>A ray's origin and direction (plan units, bind frame), as LayeredBench.Axis makes them.</summary>
        private static (double[] O, double[] D) Axis(PieceBuilder.BaseGeometry geo, CanonMap canon, Ray ray)
        {
            var sb = LayerGeometry.BodyS(canon, ray.Part, ray.S);
            var c = geo.Centre(ray.Part, sb);
            var d = ray.Up ? new global::Godot.Vector3(0, 1, 0) : LayerGeometry.Dir(geo, ray.Part, sb, ray.Theta);
            return (new double[] { c.X, c.Y, c.Z }, new double[] { d.X, d.Y, d.Z });
        }

        /// <summary>
        /// One face ray: the host radius (axis to skin) and the total over the skin (the stack, or the reach of a hang),
        /// or null when the ray never leaves the body (an origin outside it). The search stops at the next body (a
        /// neighbour's skin) and, for the reach, also 0.15 plan out (past any hang this kit draws).
        /// </summary>
        private static (double Total, double R)? Cast(PieceBuilder.BaseGeometry geo, CanonMap canon, Ray ray, double[] body,
                                                     List<double[]> armor, bool reach)
        {
            var (o, d) = Axis(geo, canon, ray);
            return Along(o, d, body, armor, reach);
        }

        /// <summary>Cast's kernel on any ray (plan units): the host radius and the total over the skin, or null when the ray
        /// never leaves the body. Split from Cast so SelfCheck reads it on meshes whose answer is known.</summary>
        internal static (double Total, double R)? Along(double[] o, double[] d, double[] body, List<double[]> armor, bool reach)
        {
            var (skin, next) = SkinAndNext(body, o, d);
            if (skin is not { } s) return null;
            var spans = Union(armor.SelectMany(a => Spans(Hits(a, o, d))));
            var stop = Math.Min(next, s + 0.15);
            if (reach)
            {
                var outer = spans.Where(x => x.A < stop && x.B > s).Select(x => Math.Min(x.B, stop)).DefaultIfEmpty(s).Max();
                return (Math.Max(0, outer - s), s);
            }
            var cursor = s;
            foreach (var (a, b) in spans)
            {
                if (b <= cursor) continue;
                if (a > cursor + StackTolerance || a >= stop) break;
                cursor = Math.Min(Math.Max(cursor, b), stop);
            }
            return (cursor - s, s);
        }

        /// <summary>One gap ray: the bare gap (skin to the next body) and the longest interval inside it no armor covers;
        /// null when the ray meets no second body part.</summary>
        private static (double Bare, double Free)? Gap(PieceBuilder.BaseGeometry geo, CanonMap canon, Ray ray, double[] body, List<double[]> armor)
        {
            var (o, d) = Axis(geo, canon, ray);
            return GapAlong(o, d, body, armor);
        }

        /// <summary>Gap's kernel on any ray (plan units), split from Gap as <see cref="Along"/> is from Cast.</summary>
        internal static (double Bare, double Free)? GapAlong(double[] o, double[] d, double[] body, List<double[]> armor)
        {
            var (skin, next) = SkinAndNext(body, o, d);
            if (skin is not { } s || double.IsPositiveInfinity(next)) return null;
            var covered = Union(armor.SelectMany(a => Spans(Hits(a, o, d))).Where(x => x.B > s && x.A < next)
                                     .Select(x => (Math.Max(x.A, s), Math.Min(x.B, next))));
            double free = 0, at = s;
            foreach (var (a, b) in covered)
            {
                free = Math.Max(free, a - at);
                at = Math.Max(at, b);
            }
            free = Math.Max(free, next - at);
            return (next - s, free);
        }

        /// <summary>Where the ray leaves the bare body (the first exiting hit: the origin is inside its part) and where it
        /// enters the body again (+infinity when it never does).</summary>
        private static (double? Skin, double Next) SkinAndNext(double[] body, double[] o, double[] d)
        {
            var hits = Hits(body, o, d);
            var exit = hits.FindIndex(h => h.Exit);
            if (exit < 0) return (null, double.PositiveInfinity);
            var skin = hits[exit].T;
            var next = hits.Skip(exit + 1).Where(h => !h.Exit && h.T > skin + 1e-6).Select(h => h.T).DefaultIfEmpty(double.PositiveInfinity).First();
            return (skin, next);
        }

        /// <summary>
        /// THE KNOWN-ANSWER CASES (review rv-AR4h finding 5): synthetic closed meshes in plan units, upright cylinders whose
        /// ray answers are exact (the ray leaves the axis along +x through a ring vertex, so each wall crossing is at the
        /// radius itself, never the chord). The body is a 0.100 cylinder (and, for the gaps, a second one centred 0.300
        /// along x, so the bare gap is 0.100). Each case is (label, got, want, ok), ok within 1e-6:
        /// - a 0.010 shell on the skin stacks to 0.010;
        /// - two plies (0.004, then 0.004 after a 0.002 space, inside StackTolerance) stack as one total, 0.010;
        /// - a shell standing off 0.006 (past StackTolerance) is not stacked (0), and its reach reads 0.016;
        /// - with no armor the gap is bare 0.100 and all of it free;
        /// - a 0.010 shell on the near body leaves 0.090 free;
        /// - a block filling the gap leaves 0 free (the CLOSED verdict's reading).
        /// </summary>
        internal static IReadOnlyList<(string Label, double Got, double Want, bool Ok)> SelfCheck()
        {
            var o = new double[] { 0, 0, 0 };
            var d = new double[] { 1, 0, 0 };
            var body = Cylinder(0, 0.100, outward: true);
            var bodies = body.Concat(Cylinder(0.300, 0.100, outward: true)).ToArray();
            double[] Shell(double r0, double r1) => Cylinder(0, r1, outward: true).Concat(Cylinder(0, r0, outward: false)).ToArray();
            var cases = new List<(string, double, double)>
            {
                ("stack.shell-0.010", Along(o, d, body, [Shell(0.100, 0.110)], false)?.Total ?? double.NaN, 0.010),
                ("stack.two-plies", Along(o, d, body, [Shell(0.100, 0.104), Shell(0.106, 0.110)], false)?.Total ?? double.NaN, 0.010),
                ("stack.standoff-0.006", Along(o, d, body, [Shell(0.106, 0.116)], false)?.Total ?? double.NaN, 0.0),
                ("reach.standoff-0.006", Along(o, d, body, [Shell(0.106, 0.116)], true)?.Total ?? double.NaN, 0.016),
                ("gap.bare", GapAlong(o, d, bodies, [])?.Bare ?? double.NaN, 0.100),
                ("gap.free-unarmored", GapAlong(o, d, bodies, [])?.Free ?? double.NaN, 0.100),
                ("gap.free-shell-0.010", GapAlong(o, d, bodies, [Shell(0.100, 0.110)])?.Free ?? double.NaN, 0.090),
                ("gap.free-filled", GapAlong(o, d, bodies, [Box(0.095, 0.205, 0.05)])?.Free ?? double.NaN, 0.0),
            };
            return cases.Select(c => (c.Item1, c.Item2, c.Item3, Math.Abs(c.Item2 - c.Item3) <= 1e-6)).ToList();
        }

        /// <summary>A closed upright cylinder (y from -0.05 to 0.05, 32 sides, capped) centred at (cx, 0, 0), as a
        /// triangle soup, its windings facing out of the solid (<paramref name="outward"/>) or into the axis (a shell's
        /// inner wall, whose solid lies outside it). Ring vertex 0 lies on +x, where SelfCheck's rays cross.</summary>
        private static double[] Cylinder(double cx, double r, bool outward)
        {
            const int n = 32;
            const double h = 0.05;
            var tris = new List<double>();
            var sign = outward ? 1.0 : -1.0;
            double[] P(int i, double y) => new[] { cx + r * Math.Cos(2 * Math.PI * i / n), y, r * Math.Sin(2 * Math.PI * i / n) };
            for (var i = 0; i < n; i++)
            {
                var mid = 2 * Math.PI * (i + 0.5) / n;
                var side = new[] { sign * Math.Cos(mid), 0, sign * Math.Sin(mid) };
                Wound(tris, P(i, -h), P(i + 1, -h), P(i + 1, h), side);
                Wound(tris, P(i, -h), P(i + 1, h), P(i, h), side);
                Wound(tris, new[] { cx, h, 0 }, P(i, h), P(i + 1, h), new[] { 0, sign, 0 });
                Wound(tris, new[] { cx, -h, 0 }, P(i + 1, -h), P(i, -h), new[] { 0, -sign, 0 });
            }
            return tris.ToArray();
        }

        /// <summary>A closed axis-aligned box from x0 to x1 (half-extent e in y and z), windings facing out.</summary>
        private static double[] Box(double x0, double x1, double e)
        {
            var tris = new List<double>();
            double[] V(int i) => new[] { (i & 1) == 0 ? x0 : x1, (i & 2) == 0 ? -e : e, (i & 4) == 0 ? -e : e };
            // The six faces as corner quads (bit 0 = x, bit 1 = y, bit 2 = z), each with the direction it faces.
            (int[] Q, double[] N)[] faces =
            {
                (new[] { 0, 2, 6, 4 }, new double[] { -1, 0, 0 }), (new[] { 1, 3, 7, 5 }, new double[] { 1, 0, 0 }),
                (new[] { 0, 1, 5, 4 }, new double[] { 0, -1, 0 }), (new[] { 2, 3, 7, 6 }, new double[] { 0, 1, 0 }),
                (new[] { 0, 1, 3, 2 }, new double[] { 0, 0, -1 }), (new[] { 4, 5, 7, 6 }, new double[] { 0, 0, 1 }),
            };
            foreach (var (q, nrm) in faces)
            {
                Wound(tris, V(q[0]), V(q[1]), V(q[2]), nrm);
                Wound(tris, V(q[0]), V(q[2]), V(q[3]), nrm);
            }
            return tris.ToArray();
        }

        /// <summary>One triangle appended to a soup, wound so its counter-clockwise normal points along
        /// <paramref name="away"/> (Hits reads that normal as the way out of the solid).</summary>
        private static void Wound(List<double> tris, double[] a, double[] b, double[] c, double[] away)
        {
            double e1x = b[0] - a[0], e1y = b[1] - a[1], e1z = b[2] - a[2], e2x = c[0] - a[0], e2y = c[1] - a[1], e2z = c[2] - a[2];
            var dot = (e1y * e2z - e1z * e2y) * away[0] + (e1z * e2x - e1x * e2z) * away[1] + (e1x * e2y - e1y * e2x) * away[2];
            foreach (var q in dot > 0 ? new[] { a, b, c } : new[] { a, c, b }) tris.AddRange(q);
        }

        /// <summary>A mesh's triangles as a flat array of plan-unit corners (9 doubles each), in index order.</summary>
        private static double[] Tris(BodyArrays a, float unit)
        {
            var t = a.IndicesCcw;
            var p = a.Positions;
            var u = (double)unit;
            var outv = new double[t.Length / 3 * 9];
            for (var i = 0; i + 2 < t.Length; i += 3)
                for (var k = 0; k < 3; k++)
                {
                    var q = p[t[i + k]];
                    outv[i * 3 + k * 3] = q.X / u;
                    outv[i * 3 + k * 3 + 1] = q.Y / u;
                    outv[i * 3 + k * 3 + 2] = q.Z / u;
                }
            return outv;
        }

        /// <summary>
        /// Every crossing of the ray with a triangle soup (Moller-Trumbore, doubles), t &gt; 0, sorted, each with whether
        /// the ray EXITS there (the triangle's counter-clockwise normal faces along the ray: the mesher's winding is
        /// outward). A ray through an edge two triangles share is one crossing, not two.
        /// </summary>
        private static List<(double T, bool Exit)> Hits(double[] tri, double[] o, double[] d)
        {
            var list = new List<(double T, bool Exit)>();
            for (var i = 0; i + 8 < tri.Length; i += 9)
            {
                double e1x = tri[i + 3] - tri[i], e1y = tri[i + 4] - tri[i + 1], e1z = tri[i + 5] - tri[i + 2];
                double e2x = tri[i + 6] - tri[i], e2y = tri[i + 7] - tri[i + 1], e2z = tri[i + 8] - tri[i + 2];
                double px = d[1] * e2z - d[2] * e2y, py = d[2] * e2x - d[0] * e2z, pz = d[0] * e2y - d[1] * e2x;
                var det = e1x * px + e1y * py + e1z * pz;
                if (Math.Abs(det) < 1e-14) continue;
                var inv = 1.0 / det;
                double sx = o[0] - tri[i], sy = o[1] - tri[i + 1], sz = o[2] - tri[i + 2];
                var u = (sx * px + sy * py + sz * pz) * inv;
                if (u < -1e-9 || u > 1 + 1e-9) continue;
                double qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
                var v = (d[0] * qx + d[1] * qy + d[2] * qz) * inv;
                if (v < -1e-9 || u + v > 1 + 1e-9) continue;
                var t = (e2x * qx + e2y * qy + e2z * qz) * inv;
                if (t <= 1e-7) continue;
                double nx = e1y * e2z - e1z * e2y, ny = e1z * e2x - e1x * e2z, nz = e1x * e2y - e1y * e2x;
                list.Add((t, nx * d[0] + ny * d[1] + nz * d[2] > 0));
            }
            list.Sort((a, b) => a.T != b.T ? a.T.CompareTo(b.T) : a.Exit.CompareTo(b.Exit));
            var dedup = new List<(double T, bool Exit)>(list.Count);
            foreach (var h in list)
                if (dedup.Count == 0 || Math.Abs(dedup[^1].T - h.T) >= 1e-6 || dedup[^1].Exit != h.Exit) dedup.Add(h);
            return dedup;
        }

        /// <summary>A closed mesh's solid intervals along the ray: entry to exit, from 0 when the origin is inside it.</summary>
        private static List<(double A, double B)> Spans(List<(double T, bool Exit)> hits)
        {
            var spans = new List<(double, double)>();
            var inside = hits.Count > 0 && hits[0].Exit;
            var start = 0.0;
            foreach (var (t, exit) in hits)
            {
                if (!inside && !exit) { inside = true; start = t; }
                else if (inside && exit) { spans.Add((start, t)); inside = false; }
            }
            return spans;
        }

        /// <summary>Overlapping or touching intervals merged, in order.</summary>
        private static List<(double A, double B)> Union(IEnumerable<(double A, double B)> spans)
        {
            var outl = new List<(double A, double B)>();
            foreach (var (a, b) in spans.OrderBy(x => x.A).ThenBy(x => x.B))
            {
                if (outl.Count > 0 && a <= outl[^1].B + 1e-6) outl[^1] = (outl[^1].A, Math.Max(outl[^1].B, b));
                else outl.Add((a, b));
            }
            return outl;
        }
    }
}
