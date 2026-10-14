using System.Diagnostics;
using System.Globalization;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;

namespace Game1.Visual.Headless;

// The Foundation's detail half of the headless probe's people mode (people spec 14.1.2.5, D180; created empty by F1b).
// F2f owns this file in step F2 (spec 14.1.3.1; review 2, RV4R2-15): three registrations, so the dispatch in Program.cs
// never changes for them, and none of them adds a line to, or changes a line of, the default [peoplehash] run (note N4):
//   * `people --legacy-bytes` - the default list's [peoplehash] lines, each look's hash taken from an assembly with the
//     finish rewrite and the channels switched OFF (F2d's PeopleAssemblyOptions.LegacyBytes). On today's tree no piece is
//     tiered, so every line must equal the default run's (T83's comparison); once the armor track tiers its pieces, this
//     mode keeps their un-rewritten bytes comparable with the legacy ones.
//   * `people --channels` - one [peoplechan] line per look of the same list at LOD0 and one at LOD-H, each the look's
//     ComputePeopleHash (Core, the side arrays and the INK region table; note N7): the channel carrier's determinism claim,
//     equal across processes and across --threads 1 and 8.
//   * `people details` - the detail atlas (per layer, and the hash the cache key folds), the detail library's load and
//     levels, and the cache key's gear registry file by file: the inputs a stale people cache would hide, printed so a gate
//     can diff them.
// THE CONTEXT. Every mode here composes its looks against the context the GAME builds (PeopleLibrary.Open): LookContext
// through WithPaths with the detail library and both strangler paths left Legacy (review 2, RV4R2-10), and an assembler
// that reads the library (F2d). Program.cs's PeopleProbe predates both and stays frozen, so the probe is re-opened here
// with them; a legacy look must not move under them, which --legacy-bytes against the default run checks.
public static partial class Program
{
    /// <summary>The Foundation's detail sub-modes and flags (F2f). Called by <see cref="BuildPeopleModes"/>.</summary>
    static partial void RegisterPeopleModesDetails(PeopleModes modes)
    {
        const string owner = "Program.People.Details.cs (F2f)";
        // Both flags own their run (note N4): each replaces the default run with its own and prints its own count line.
        modes.Flag("--legacy-bytes", owner,
                   "the default [peoplehash] list with each look assembled with the finish rewrite and the channels off (T83)",
                   modes: new[] { PeopleModes.DefaultMode }, run: PeopleLegacyBytes);
        modes.Flag("--channels", owner,
                   "one [peoplechan] line per look at LOD0 and at LOD-H: ComputePeopleHash of the channel carrier",
                   modes: new[] { PeopleModes.DefaultMode }, run: PeopleChannels);
        modes.Mode("details", owner,
                   "the detail atlas per layer and its hash, the detail library's load and levels, the cache key's gear registry",
                   PeopleDetails);
    }

    // =================================================================================================================
    // The detail probe: the game's context, the game's assembler, one mesh per recipe per run
    // =================================================================================================================

    /// <summary>
    /// The look machinery as PeopleLibrary.Open builds it for the game (revision 4): the probe's kit, builder and
    /// assembler, with the context routed through <c>WithPaths</c> (both paths Legacy, the detail library and the layered
    /// config) and the assembler given the library. Meshes are kept per recipe for the run, so a piece worn by forty looks
    /// is meshed once at each level, as in the game; no disk cache, so every hash is of a mesh made in this process.
    /// </summary>
    private sealed class DetailProbe
    {
        public required PeopleProbe Probe;
        public required GearDetailsConfig? Details;
        private readonly Dictionary<ulong, BaseMesh> _bases = new();
        private readonly Dictionary<(ulong Hash, LookPiece Piece, bool Muted), PieceMesh> _pieces = new();
        private readonly HashSet<(PeopleMesh Mesh, string Level)> _levels = new();

        public static DetailProbe Open(string root, KitCatalog catalog, BodyConfig cfg, VisualRows rows, PeopleKit kit, ParallelOptions par)
        {
            var probe = PeopleProbe.Open(root, catalog, cfg, rows, kit, par);
            var set = PeopleConfigs.Load(root);
            return new DetailProbe
            {
                Details = set.Details,
                Probe = new PeopleProbe
                {
                    // Layers null by name, as PeopleLibrary passes it until AR1a adds PeopleConfigSet.Layers (see there).
                    Ctx = probe.Ctx.WithPaths(GearPathMode.Legacy, HeldPathMode.Legacy, set.Details, layers: null),
                    Kit = probe.Kit, Builder = probe.Builder, Cfg = probe.Cfg, Par = probe.Par,
                    Assembler = new LookAssembler(catalog, cfg, set.Palette, set.Npc.Muted, set.Gear.SlotCodes, par) { Details = set.Details },
                },
            };
        }

        public LookContext Ctx => Probe.Ctx;

        /// <summary>The look's base body and pieces at LOD0-LOD2 (meshed once per recipe for the run).</summary>
        public (BaseMesh Base, PieceMesh[] Pieces) Meshes(LookRecipe look)
        {
            var baseRecipe = Probe.Kit.BaseRecipe(look.Race, look.Build, look.Head);
            if (!_bases.TryGetValue(baseRecipe.Hash, out var b))
                _bases[baseRecipe.Hash] = b = Probe.Assembler.MeshBase(Probe.Kit, look.Race, look.Build, look.Head);
            var pieces = new PieceMesh[look.Pieces.Count];
            for (var i = 0; i < pieces.Length; i++)
            {
                var piece = look.Pieces[i];
                var built = Probe.Builder.Build(look.Race, look.Build, look.Head, piece, look.Muted);
                var key = (built.Recipe.Hash, piece, look.Muted);
                if (!_pieces.TryGetValue(key, out var m))
                    _pieces[key] = m = Probe.Assembler.MeshPiece(Probe.Builder, look.Race, look.Build, look.Head, piece, look.Muted);
                pieces[i] = m;
            }
            return (b, pieces);
        }

        /// <summary>The look's meshes with their LOD-H level meshed too (F2c's variant makers, F2d's MeshLevel), each
        /// once per run, as PeopleLibrary's EnsureLevel does without its disk.</summary>
        public (BaseMesh Base, PieceMesh[] Pieces) MeshesH(LookRecipe look)
        {
            var levels = Details?.Levels ?? throw new InvalidOperationException("gear-details.json did not load, so LOD-H has no cell");
            var variant = LevelVariant.For(GearGrammar.DetailLevel.LodH, levels);
            var letter = variant.Letter.ToString();
            var (b, pieces) = Meshes(look);
            if (_levels.Add((b, letter)))
                Probe.Assembler.MeshLevel(b, letter, Probe.Kit.BaseRecipe(look.Race, look.Build, look.Head, variant));
            foreach (var p in pieces)
                if (_levels.Add((p, letter)))
                    Probe.Assembler.MeshLevel(p, letter, Probe.Builder.Build(look.Race, look.Build, look.Head, p.Piece, look.Muted, variant).Recipe);
            return (b, pieces);
        }
    }

    /// <summary>The config and kit every detail mode opens with, or the error line it printed (the default run's loading,
    /// restated so a broken config is the same [peopleerror] line here).</summary>
    private static (BodyConfig? Cfg, KitCatalog? Catalog) LoadPeopleConfig(string root)
    {
        try
        {
            var (cfg, warning, _) = BodyConfig.Load(root);
            if (cfg is null) { Console.Out.WriteLine($"[peopleerror] creature-bodies config {warning}"); return (null, null); }
            var (catalog, kitWarning, _) = KitCatalog.Load(root);
            if (catalog is null) { Console.Out.WriteLine($"[peopleerror] {KitCatalog.FileName} {kitWarning}"); return (null, null); }
            return (cfg, catalog);
        }
        catch (Exception e)
        {
            Console.Out.WriteLine($"[peopleerror] config {e.GetType().Name}: {e.Message}");
            return (null, null);
        }
    }

    /// <summary>The looks of the default list, in its order (spec 10.1: the Planoman looks, then one look per race), as
    /// (name, compose) pairs; the base bodies are not looks and are handled by each mode itself.</summary>
    private static List<(string Name, Func<DetailProbe, LookRecipe> Compose)> DetailLooks(string root, KitCatalog catalog, IReadOnlyList<string> races)
    {
        var list = PlanomanLooks(root, catalog).Select(l => (l.Name, (Func<DetailProbe, LookRecipe>)(d => l.Compose(d.Probe)))).ToList();
        foreach (var race in races)
            list.Add(($"race.{race}", d => RaceLook(d.Ctx, race)));
        return list;
    }

    // The default list's race order (PeopleHash's: the kit's valid races in key order, Planoman first).
    private static List<string> RaceOrder(KitCatalog catalog)
    {
        var races = catalog.Races.Where(kv => kv.Value.InvalidReason is null).Select(kv => kv.Key).ToList();
        if (!races.Contains(KitCatalog.Planoman)) races.Insert(0, KitCatalog.Planoman);
        return races;
    }

    // =================================================================================================================
    // people --legacy-bytes (T83; review 2, RV4R2-15)
    // =================================================================================================================

    /// <summary>
    /// <c>people --legacy-bytes [--threads &lt;n&gt;]</c>: the default run's fixed list and names, one
    /// <c>[peoplehash] &lt;name&gt; &lt;key:x16&gt; &lt;hash:x16&gt;</c> line each, after <c>[peoplehash] count=&lt;N&gt;</c>. A base
    /// body's line is its recipe hash and its LOD0 mesh hash, exactly the default's (a base body is meshed, never assembled,
    /// so there is nothing to switch off). A look's line is its MeshKey and <c>Core.ComputeHash()</c> of LOD0 assembled
    /// with <see cref="PeopleAssemblyOptions.LegacyBytes"/>: no finish rewrite, no channels. So <c>diff</c> of the two runs'
    /// [peoplehash] lines is empty while no worn piece is tiered (T83), and a later tiered piece's un-rewritten bytes stay
    /// comparable with the legacy ones. No timing lines: this mode makes no budget claim.
    /// </summary>
    private static int PeopleLegacyBytes(PeopleRun run)
    {
        var (root, rows, threads) = (run.Root, run.Rows, run.Threads);
        var (cfg, catalog) = LoadPeopleConfig(root);
        if (cfg is null || catalog is null) return ExitBodyFailure;
        Console.Out.WriteLine($"[peopleqos] power-throttling {OptOutOfPowerThrottling()} threads={threads}");
        var par = new ParallelOptions { MaxDegreeOfParallelism = threads };
        var kit = new PeopleKit(catalog, cfg, rows, par);
        var bases = PeopleKit.Builds.SelectMany(b => PeopleKit.Heads.Select(h => (Race: KitCatalog.Planoman, Build: b, Head: h,
                                                                                   Name: PeopleKit.BaseId(b, h)))).ToList();
        var races = RaceOrder(catalog);
        foreach (var race in races.Where(r => r != KitCatalog.Planoman))
            foreach (var b in kit.BuildsOf(race))
                foreach (var h in kit.HeadsOf(race))
                    bases.Add((race, b, h, $"base.{race}.{b}.{h}"));
        var looks = DetailLooks(root, catalog, races);
        Console.Out.WriteLine($"[peoplehash] count={bases.Count + looks.Count}");
        var failed = 0;
        foreach (var (race, build, head, name) in bases)
        {
            try
            {
                var recipe = kit.BaseRecipe(race, build, head);
                if (recipe.IsMiss) throw new InvalidOperationException($"MISS {recipe.MissReason}");
                Console.Out.WriteLine($"[peoplehash] {name} {recipe.Hash:x16} {BodyMesher.Build(recipe, cfg, 0, par).ComputeHash():x16}");
            }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {name} {e.GetType().Name}: {e.Message}");
                failed++;
            }
        }
        DetailProbe? probe = null;
        try { probe = DetailProbe.Open(root, catalog, cfg, rows, kit, par); }
        catch (Exception e) { Console.Out.WriteLine($"[peopleerror] looks {e.GetType().Name}: {e.Message}"); }
        var legacy = new PeopleAssemblyOptions { LegacyBytes = true };
        foreach (var (name, compose) in looks)
        {
            try
            {
                if (probe is null) throw new InvalidOperationException("the look machinery did not open (see the line above)");
                var look = compose(probe);
                var (b, pieces) = probe.Meshes(look);
                var arrays = probe.Probe.Assembler.AssemblePeople(look, b, pieces, "0", out _, legacy);
                Console.Out.WriteLine($"[peoplehash] {name} {look.MeshKey:x16} {arrays.Core.ComputeHash():x16}");
            }
            catch (Exception e)
            {
                Console.Out.WriteLine($"[peopleerror] {name} {e.GetType().Name}: {e.Message}");
                failed++;
            }
        }
        Console.Out.WriteLine($"people={bases.Count + looks.Count} failed={failed}");
        return failed == 0 ? ExitOk : ExitBodyFailure;
    }

    // =================================================================================================================
    // people --channels (review 2, RV4R2-15; note N7)
    // =================================================================================================================

    /// <summary>
    /// <c>people --channels [--threads &lt;n&gt;]</c>: for every look of the default list (the Planoman looks, then one per
    /// race), <c>[peoplechan] &lt;name&gt; &lt;hash:x16&gt;</c> at LOD0 and <c>[peoplechan] &lt;name&gt;.h &lt;hash:x16&gt;</c> at LOD-H,
    /// after <c>[peoplechan] count=&lt;N&gt;</c> (N = two per look, so a short run is short by lines a gate can count). The hash
    /// is the carrier's <c>ComputePeopleHash</c>: Core's hash, then each side array behind its length (CUSTOM2, CUSTOM3, UV,
    /// UV2, TANGENT), the packed INK region table and the level letter (API.md section 4). The claim, gated by comparing
    /// <c>grep '^\[peoplechan\] '</c> of two processes and of <c>--threads 1</c> against <c>--threads 8</c>: equal. One
    /// <c>[peoplechanbuild]</c> line per look carries the vertex counts and the region count, never part of the claim.
    /// </summary>
    private static int PeopleChannels(PeopleRun run)
    {
        var (root, rows, threads) = (run.Root, run.Rows, run.Threads);
        var (cfg, catalog) = LoadPeopleConfig(root);
        if (cfg is null || catalog is null) return ExitBodyFailure;
        Console.Out.WriteLine($"[peopleqos] power-throttling {OptOutOfPowerThrottling()} threads={threads}");
        var par = new ParallelOptions { MaxDegreeOfParallelism = threads };
        var kit = new PeopleKit(catalog, cfg, rows, par);
        var looks = DetailLooks(root, catalog, RaceOrder(catalog));
        Console.Out.WriteLine($"[peoplechan] count={looks.Count * 2}");
        DetailProbe? probe = null;
        try { probe = DetailProbe.Open(root, catalog, cfg, rows, kit, par); }
        catch (Exception e) { Console.Out.WriteLine($"[peopleerror] looks {e.GetType().Name}: {e.Message}"); }
        var failed = 0;
        var sw = Stopwatch.StartNew();
        foreach (var (name, compose) in looks)
        {
            LookRecipe? look = null;
            foreach (var level in new[] { "0", "h" })
            {
                var line = level == "0" ? name : $"{name}.h";
                try
                {
                    if (probe is null) throw new InvalidOperationException("the look machinery did not open (see the line above)");
                    look ??= compose(probe);
                    var (b, pieces) = level == "h" ? probe.MeshesH(look) : probe.Meshes(look);
                    var arrays = probe.Probe.Assembler.AssemblePeople(look, b, pieces, level, out var notices);
                    Console.Out.WriteLine($"[peoplechan] {line} {arrays.ComputePeopleHash():x16}");
                    Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"[peoplechanbuild] {line} verts={arrays.Core.Positions.Length} regions={arrays.Regions.Count} custom2={arrays.Custom2.Length} bind={arrays.Uv.Length / 2}"));
                    foreach (var n in notices.Distinct(StringComparer.Ordinal)) Console.Out.WriteLine($"[peoplenotice] {line} {n}");
                }
                catch (Exception e)
                {
                    Console.Out.WriteLine($"[peopleerror] {line} {e.GetType().Name}: {e.Message}");
                    failed++;
                }
            }
        }
        Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[peoplechanbuild] total {sw.Elapsed.TotalSeconds:0.0}s threads={threads}"));
        Console.Out.WriteLine($"people={looks.Count * 2} failed={failed}");
        return failed == 0 ? ExitOk : ExitBodyFailure;
    }

    // =================================================================================================================
    // people details (the atlas, the library, the cache key's registry)
    // =================================================================================================================

    /// <summary>
    /// <c>people details</c>: the inputs of the people cache key that are not a recipe, printed one per line so two runs (or
    /// a run before and after an edit) diff to exactly what moved.
    /// <list type="bullet">
    /// <item><c>[peopleatlas] version=&lt;v&gt; layers=&lt;n&gt; bytes=&lt;b&gt;</c>, then <c>[peopleatlas] &lt;layerId&gt; &lt;fnv:x16&gt;</c> per
    ///   layer in layer order (FNV-1a 64 of that layer's bytes, every mip), then <c>[peopleatlas] hash &lt;x16&gt;</c>, the
    ///   <c>DetailAtlas.Hash</c> the key folds (spec 5.12.9);</item>
    /// <item><c>[peopledetails] library loaded|missing notices=&lt;n&gt;</c> and the <c>levels</c> block the LOD-H ranking
    ///   reads (<c>hResident</c>, <c>hTiles</c>, <c>hLeaveTiles</c>, <c>hStealTiles</c>, <c>hCellDiv</c>, <c>vArmCellDiv</c>);</item>
    /// <item><c>[peoplekey] &lt;file&gt; bytes=&lt;n&gt; fnv=&lt;x16&gt;</c> per registry entry in registry order (PeopleCacheKey.Gather:
    ///   a missing exact file as bytes=0), then <c>[peoplekey] files=&lt;n&gt;</c>.</item>
    /// </list>
    /// The atlas and file lines are a determinism claim (equal across processes); everything is data, no timing.
    /// </summary>
    private static int PeopleDetails(PeopleRun run)
    {
        var root = run.Root;
        var failed = 0;
        try
        {
            var layers = DetailAtlas.Build(DetailAtlas.Version);
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[peopleatlas] version={DetailAtlas.Version} layers={layers.Length} bytes={layers.Sum(l => (long)l.Length)}"));
            for (var i = 0; i < layers.Length; i++)
            {
                var id = i < DetailAtlas.LayerIds.Count ? DetailAtlas.LayerIds[i] : $"spare{i}";
                Console.Out.WriteLine($"[peopleatlas] {id} {Fnv(layers[i]):x16}");
            }
            Console.Out.WriteLine($"[peopleatlas] hash {DetailAtlas.Hash(layers):x16}");
        }
        catch (Exception e)
        {
            Console.Out.WriteLine($"[peopleerror] atlas {e.GetType().Name}: {e.Message}");
            failed++;
        }
        var set = PeopleConfigs.Load(root);
        var gearNotices = set.Notices.Count(n => n.StartsWith("[looks] gear-details", StringComparison.Ordinal));
        Console.Out.WriteLine($"[peopledetails] library {(set.Details is null ? "missing" : "loaded")} notices={gearNotices}");
        if (set.Details is { } details)
        {
            var l = details.Levels;
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[peopledetails] levels hResident={l.HResident} hTiles={l.HTiles} hLeaveTiles={l.HLeaveTiles} hStealTiles={l.HStealTiles} hCellDiv={l.HCellDiv} vArmCellDiv={l.VArmCellDiv}"));
        }
        foreach (var w in set.GearWarnings) Console.Out.WriteLine($"[peopledetails] warning {w}");
        var files = PeopleCacheKey.Gather(root);
        foreach (var f in files)
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[peoplekey] {f.Name} bytes={f.Bytes.Length} fnv={Fnv(f.Bytes):x16}"));
        Console.Out.WriteLine($"[peoplekey] files={files.Count}");
        return failed == 0 ? ExitOk : ExitBodyFailure;
    }

    // FNV-1a 64 over raw bytes (the hash every people key uses, LookHash's constants), for the per-file and per-layer lines.
    private static ulong Fnv(byte[] bytes)
    {
        var h = 14695981039346656037UL;
        foreach (var b in bytes)
        {
            h ^= b;
            h *= 1099511628211UL;
        }
        return h;
    }
}
