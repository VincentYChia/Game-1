using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Data;

namespace Game1.Core.Looks.Modifiers;

/// <summary>A load error (VISUAL_ASSET_SYSTEM.md 4.8): the file or loader it came from, the row, family, template or
/// key it refused, and why. Only that subject is refused; the grammar stands.</summary>
public sealed record LoadError(string Source, string Subject, string Message)
{
    public override string ToString() => $"[mods] {Source}: {Subject}: {Message}";
}

/// <summary>A scope's declared bound (VAS 4.3 item 4, 4.8): a constant a floor or cap may name, owned by one scope
/// (a role's saturation cap). A literal bound written in a row is refused; a named bound is data with one home.</summary>
public sealed record ScopeBound(string Name, Scope Scope, double Value);

/// <summary>
/// The shared grade vocabulary (VAS 4.2 scope 12, 3.5 "Grade"): ONE vocabulary and ONE combine law for all gear, in
/// place of Rarity.cs, gear-looks.json rungs and weapon-fx.json grades (three vocabularies and two laws today; those
/// stay as the legacy readers' input until VS5 and VS9 move their readers here, a duplicate the conformance audit
/// counts). Words are case-insensitive. The law is from a closed list: `qualityFirst` (the craft-quality word when
/// the item has one, else the rarity; today's GradeRung precedence, D4) or `max` (the higher of the two).
/// </summary>
public sealed record GradeVocabulary(string Law, int Steps, IReadOnlyDictionary<string, int> Quality,
                                     IReadOnlyDictionary<string, int> Rarity, IReadOnlyDictionary<string, string> Aliases)
{
    public static readonly IReadOnlyList<string> Laws = new[] { "qualityFirst", "max" };
}

/// <summary>
/// The descriptor vocabulary (VAS 4.2 scope 6): each word maps to rows, to a handle, or to an alias of another word.
/// <see cref="Physique"/> lists the words a descriptor row may use on `bulk` (VAS 4.6); <see cref="Ignored"/> the
/// words classified as deliberately moving nothing yet (behaviour words pending the owner, FOLD_IN 7 Q3), so they
/// are printed as ignored rather than unclassified.
/// </summary>
public sealed record DescriptorVocabulary(IReadOnlyDictionary<string, DescriptorWord> Words, IReadOnlyList<string> Physique,
                                          IReadOnlyList<string> Ignored);

public sealed record DescriptorWord(string Word, IReadOnlyList<string> Rows, string? Handle, string? Alias);

/// <summary>
/// What the domain loaders hand the catalog (FOLD_IN 3.1 ModifierCatalog.cs): their selector vocabularies (body roles,
/// regions, strata, slots, part kinds, template-local component names, swatch roles), the parameter names a meaning
/// selector may move with their kinds, their design families (from creature-bodies.json `designs`, humanoid-kit.json
/// `designs`, gear-details*.json, gear-layers.json, weapon-parts-*.json), and the template tree (ID to parent). VS1
/// ships the catalog with none: VS2-VS4 register each domain's as they wire it.
/// </summary>
public sealed class Registries
{
    public HashSet<string> Roles { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Regions { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Strata { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Slots { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Kinds { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Components { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Swatches { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, ParamKind> Params { get; } = new(StringComparer.Ordinal);
    public List<(string Source, string Id, JsonNode Row)> Families { get; } = new();
    public Dictionary<string, string?> Templates { get; } = new(StringComparer.Ordinal);
}

/// <summary>One modifier file's text and where it came from. The path decides whether migration rows are accepted:
/// only under a test project's fixtures directory (VAS 4.14 item 2).</summary>
public sealed record ModifierSource(string Path, string Text);

/// <summary>
/// The stack's data (FOLD_IN 3.1 ModifierCatalog.cs, 3.2, 3.3): the loader for visual-designs.json and
/// visual-modifiers*.json; the purpose, host, grade and descriptor vocabularies; the registry of design families
/// (shared ones from visual-designs.json, domain ones from the domain loaders) with the owner, duplicate, version and
/// interface lints; and every modifier row, parsed strictly. A refused row, family, purpose or template refuses only
/// itself and is listed in <see cref="Errors"/>; nothing here throws on bad data, and nothing here guesses.
/// </summary>
public sealed class ModifierCatalog
{
    private readonly Dictionary<string, PurposeDecl> _purposes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _hosts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DesignDecl> _families = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModifierRow> _rows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ScopeBound> _bounds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ParamDecl> _surface = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _colourRoles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KindBan> _bans = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _domains = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _domainGroups = new(StringComparer.Ordinal);
    private IReadOnlyList<string>? _anyElement;
    private readonly List<LoadError> _errors = new();
    private readonly List<string> _notices = new();
    private readonly Registries _reg;

    private ModifierCatalog(VisualRows rows, Registries reg) { VisualRows = rows; _reg = reg; }

    public VisualRows VisualRows { get; }
    public IReadOnlyDictionary<string, PurposeDecl> Purposes => _purposes;
    public IReadOnlyDictionary<string, string> Hosts => _hosts;
    public IReadOnlyDictionary<string, DesignDecl> Families => _families;
    public IReadOnlyDictionary<string, ModifierRow> Rows => _rows;
    public IReadOnlyDictionary<string, ScopeBound> Bounds => _bounds;
    public Registries Registries => _reg;

    /// <summary>
    /// The SURFACE parameters (visual-designs.json `surface`): finish, film, glimmer, wear, variation and the ply step,
    /// declared ONCE for every component that carries a swatch, whatever its domain, purpose or family (VAS 3.5 "finish
    /// and material response: one set of rows"; the thin-and-finished method, PROPOSAL 3.5 and 4.6). Information comes
    /// from finish and small effects, never from bulk, and an item nobody has made yet carries these the moment it has a
    /// swatch, so "tier polishes every fitting" is one row. No family, purpose interface, template handle or domain
    /// registry may redeclare one: a second declaration would be a second base (VAS 4.3 "the one base").
    /// </summary>
    public IReadOnlyDictionary<string, ParamDecl> Surface => _surface;

    /// <summary>
    /// The shared colour-role vocabulary (visual-designs.json `colourRoles`; PROPOSAL 3.4 item 2): base, field, second,
    /// cord, accentMetal, trim, tie, brocade.ground and brocade.figure, mail.ground and mail.rings. A colourway maps each
    /// role to a swatch, a ramp and a finish; a row reaches a role with the `swatch:` selector (VAS 4.4: "a palette
    /// swatch role"), beside each domain's own swatch roles (<see cref="Registries.Swatches"/>).
    /// </summary>
    public IReadOnlyDictionary<string, string> ColourRoles => _colourRoles;

    /// <summary>The domain bans (visual-modifiers.json `bans`, <see cref="KindBan"/>): the kind table narrowed, as data,
    /// inside some entity domains.</summary>
    public IReadOnlyDictionary<string, KindBan> Bans => _bans;

    /// <summary>
    /// The entity domains (visual-designs.json `domains.words`, P0-3; VAS 4.2 scope 2): creature, person, armor, held,
    /// placed, vessel, stock and effect in the shipped file, each with its one-line definition. A domain is DATA, so a
    /// new kind of item (a vessel, a placed fixture) is one word there, never a code edit, and every domain word a row
    /// or a ban names must be declared, so a misspelt "armour" is a load error rather than a row that binds nothing (R9).
    /// </summary>
    public IReadOnlyDictionary<string, string> Domains => _domains;

    /// <summary>
    /// The one domain word the CODE knows (rv-VS1b F6): an effect's element set keeps the damage rows (VAS 4.2,
    /// "damage-class rows reach effects only"), so the stack and `when.element` ask whether the entity is an effect by
    /// this word. The vocabulary is data, so <see cref="LoadDomains"/> requires the word to be declared: a file that
    /// renamed or dropped it is a load error, never effects that silently lose their damage rows.
    /// </summary>
    public const string EffectDomain = "effect";

    /// <summary>
    /// The domain groups (visual-designs.json `domains.groups`, P0-3): a name that stands for several domain words, in
    /// declared order. The shipped `item` is armor, held, placed, vessel and stock, so "tier polishes every item" is one
    /// row that reaches a placed station or a potion flask the day its domain wires, with no edit to the row. A group
    /// is expanded at load (<see cref="When.Parse"/>, the ban parser), so the parsed row is exactly the one listing
    /// the members, and it pins those members (<see cref="PinnedDomains"/>).
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> DomainGroups => _domainGroups;

    /// <summary>The domain words a word stands for: itself when it is a domain, its members when it is a group, null
    /// when it is neither (the caller's load error).</summary>
    public IReadOnlyList<string>? DomainWords(string word) =>
        _domains.ContainsKey(word) ? new[] { word } : _domainGroups.TryGetValue(word, out var g) ? g : null;

    /// <summary>
    /// What `"element": "any"` names (<see cref="WhenVocab.AnyElement"/>): every key of visual-rows.json's
    /// `elements` block whose class is presentation, in declared order. Statuses are not elements, and the damage
    /// family is the physical substrate, never an identity a presentation row may react to.
    /// </summary>
    public IReadOnlyList<string> AnyElement => _anyElement ??= VisualRows.ElementKeys
        .Where(k => VisualRows.TryGet(k, out var r) && r.Class == VisualRows.PresentationClass).ToList();

    /// <summary>The vocabularies every `when` of this catalog is parsed against.</summary>
    private WhenVocab Vocab => new(w => VisualRows.Canonical(w), AnyElement, DomainWords,
                                   n => (Selector.Parse(n, Exists, false, out var why), why));

    /// <summary>A component carries the surface parameters when it carries a swatch: a palette role or a base colour.
    /// A skeleton handle or a brought-in growth with no swatch has no surface to finish.</summary>
    public static bool CarriesSurface(ComponentDecl c) => c.Colour is not null || c.Swatch is not null;

    /// <summary>The global cap on the summed toward weight of one stage (VAS 4.3): below 1, so the sum of every
    /// toward never becomes a full replacement. NaN when visual-modifiers.json is missing (an error is listed).</summary>
    public double TowardMax { get; private set; } = double.NaN;

    /// <summary>The rider factor of the element set (VAS 4.2): below 1, so a rider never equals the primary.</summary>
    public double RiderFactor { get; private set; } = double.NaN;

    /// <summary>
    /// Whether VAS 4.3 item 5's inherit base rule is on: a neutral swatch takes the primary element's hue, an emissive
    /// one its hue and saturation. VAS 4.10 lists it with the lean and the floor as the palette mechanism that moves
    /// into config, so it is a declared setting (visual-modifiers.json `inheritBase`), never an always-on default:
    /// false in an empty catalog and in the shipped file, so wiring a domain stays inert (FOLD_IN 3.6 step 1) until
    /// the task that turns the palette pass into rows switches it on with them.
    /// </summary>
    public bool InheritBase { get; private set; }

    public GradeVocabulary Grades { get; private set; } = new("qualityFirst", 4, new Dictionary<string, int>(),
        new Dictionary<string, int>(), new Dictionary<string, string>());

    public DescriptorVocabulary Descriptors { get; private set; } =
        new(new Dictionary<string, DescriptorWord>(), Array.Empty<string>(), Array.Empty<string>());

    public IReadOnlyList<LoadError> Errors => _errors;

    /// <summary>Review notices raised at load (possible duplicate families, refused rows a supersedes still names).</summary>
    public IReadOnlyList<string> Notices => _notices;

    /// <summary>The files the stack reads (FOLD_IN 3.3 item 5: the cache-key registries list exactly these).</summary>
    public const string DesignsFile = "visual-designs.json";
    public const string ModifiersFile = "visual-modifiers.json";
    public const string ModifiersGlob = "visual-modifiers*.json";

    /// <summary>
    /// Loads &lt;contentRoot&gt;/Definitions.JSON/visual-designs.json and every visual-modifiers*.json there, in
    /// ordinal name order (so the load is deterministic whatever the directory lists). A missing or unparseable file
    /// is one error; the catalog then holds whatever else loaded.
    /// </summary>
    public static ModifierCatalog Load(string contentRoot, VisualRows rows, Registries? registries = null)
    {
        var dir = Path.Combine(contentRoot, "Definitions.JSON");
        string? designs = null;
        var errors = new List<LoadError>();
        try { designs = File.ReadAllText(Path.Combine(dir, DesignsFile)); }
        catch (Exception e) { errors.Add(new LoadError(DesignsFile, "file", $"would not load ({e.GetType().Name})")); }
        var mods = new List<ModifierSource>();
        try
        {
            foreach (var p in Directory.GetFiles(dir, ModifiersGlob).OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal))
                mods.Add(new ModifierSource(p, File.ReadAllText(p)));
        }
        catch (Exception e) { errors.Add(new LoadError(ModifiersGlob, "directory", $"would not list ({e.GetType().Name})")); }
        var cat = Parse(designs, mods, rows, registries);
        cat._errors.InsertRange(0, errors);
        return cat;
    }

    /// <summary>The catalog of an entity with no data at all: no purposes, no rows. Resolving against it is identity.</summary>
    public static ModifierCatalog Empty(VisualRows rows) => Parse(null, Array.Empty<ModifierSource>(), rows, null);

    /// <summary>Parses from text (the loader's core; tests call it with fixture texts and paths).</summary>
    public static ModifierCatalog Parse(string? designsText, IEnumerable<ModifierSource> modifierFiles, VisualRows rows, Registries? registries)
    {
        var cat = new ModifierCatalog(rows, registries ?? new Registries());
        if (designsText is not null) cat.LoadDesigns(designsText);
        cat.LoadDomainFamilies();
        cat.LintRegistryParams();
        cat.LintTemplateTree();
        var sources = modifierFiles.ToList();
        var main = sources.Where(s => Path.GetFileName(s.Path) == ModifiersFile).ToList();
        if (main.Count == 0 && sources.Count > 0)
            cat.Err(ModifiersFile, "file", "is missing: towardMax, the rider factor and the vocabularies have no home");
        foreach (var s in main) cat.LoadSettings(s);
        var raw = new List<(ModifierSource Src, string Id, JsonElement Row)>();
        foreach (var s in sources) cat.CollectRows(s, raw);
        cat.ParseRows(raw);
        cat.LintDescriptors();
        return cat;
    }

    private void Err(string source, string subject, string msg) => _errors.Add(new LoadError(source, subject, msg));

    // ---------------------------------------------------------------------------------------------------------------
    // visual-designs.json: purposes with their interfaces, the host vocabulary, the shared families and fallbacks.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Parses one JSON text WHOLE: every object and array under it is enumerated here, so a key written twice in one
    /// object is an error now and never later. WHY: on .NET 8 a parsed JsonObject fills its dictionary lazily, so
    /// JsonNode.Parse accepts a duplicate key and the FIRST READ of that object throws ArgumentException, past every
    /// catch of JsonException and out of the loader (GearDetailsConfig met exactly this).
    /// </summary>
    internal static JsonNode? Strict(string text, out string? error)
    {
        error = null;
        try
        {
            var n = JsonNode.Parse(text);
            Touch(n);
            return n;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            error = $"does not parse ({e.Message.Split('\n')[0].Trim()})";
            return null;
        }

        static void Touch(JsonNode? n)
        {
            if (n is JsonObject o) foreach (var (_, v) in o) Touch(v);
            else if (n is JsonArray a) foreach (var v in a) Touch(v);
        }
    }

    /// <summary>
    /// A file's top-level object, member by member, and the members of each ID-keyed section (<paramref name="maps"/>)
    /// one by one: a duplicate key or an unparseable value refuses only that member (one family, one purpose, one
    /// bound), never the file. JsonDocument keeps duplicate names, so they can be seen here and reported.
    /// </summary>
    private JsonObject? Granular(string text, string source, ISet<string> maps, ISet<string> skip)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(text); }
        catch (Exception e) { Err(source, "file", $"does not parse ({e.Message.Split('\n')[0].Trim()})"); return null; }
        if (doc.RootElement.ValueKind != JsonValueKind.Object) { Err(source, "file", "is not an object"); return null; }
        var root = new JsonObject();
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            if (skip.Contains(p.Name)) continue;
            if (root.ContainsKey(p.Name)) { Err(source, p.Name, "duplicate key (the first one stands)"); continue; }
            if (maps.Contains(p.Name) && p.Value.ValueKind == JsonValueKind.Object)
            {
                var section = new JsonObject();
                foreach (var q in p.Value.EnumerateObject())
                {
                    if (section.ContainsKey(q.Name)) { Err(source, p.Name + "." + q.Name, "duplicate key (the first one stands)"); continue; }
                    var n = Strict(q.Value.GetRawText(), out var why);
                    if (why is not null) { Err(source, p.Name + "." + q.Name, why); continue; }
                    section[q.Name] = n;
                }
                root[p.Name] = section;
                continue;
            }
            var v = Strict(p.Value.GetRawText(), out var w);
            if (w is not null) { Err(source, p.Name, w); continue; }
            root[p.Name] = v;
        }
        return root;
    }

    private static readonly HashSet<string> DesignMaps = new(StringComparer.Ordinal) { "purposes", "hosts", "families", "surface", "colourRoles", "domains" };
    private static readonly HashSet<string> SettingsMaps = new(StringComparer.Ordinal) { "bounds", "bans" };
    private static readonly HashSet<string> NoSkip = new(StringComparer.Ordinal);
    private static readonly HashSet<string> SkipRows = new(StringComparer.Ordinal) { "rows" };

    private void LoadDesigns(string text)
    {
        var root = Granular(text, DesignsFile, DesignMaps, NoSkip);
        if (root is null) return;

        foreach (var (k, _) in root)
            if (k is not ("metadata" or "purposes" or "hosts" or "families" or "surface" or "colourRoles" or "domains")) Err(DesignsFile, k, "unknown top-level key");

        if (root["hosts"] is JsonObject hosts)
            foreach (var (h, def) in hosts)
            {
                if (h.StartsWith('_')) continue;
                if (def is JsonValue dv && dv.TryGetValue<string>(out var d) && d.Length > 0) _hosts[h] = d;
                else Err(DesignsFile, "hosts." + h, "a host word needs its one-line definition");
            }
        else Err(DesignsFile, "hosts", "missing: the host vocabulary is closed, so it must be declared (VAS 2.4)");

        LoadDomains(root["domains"]);

        // The colour roles and the surface parameters come before the purposes and the families, which may not reuse a
        // surface name. Both are optional: a catalog without them simply has no shared surface (the test fixtures).
        if (root["colourRoles"] is JsonObject roles)
            foreach (var (w, def) in roles)
            {
                if (w.StartsWith('_')) continue;
                if (def is JsonValue rv && rv.TryGetValue<string>(out var d) && d.Length > 0) _colourRoles[w] = d;
                else Err(DesignsFile, "colourRoles." + w, "a colour role needs its one-line definition");
            }
        if (root["surface"] is JsonObject surface)
            foreach (var (name, node) in surface)
            {
                if (name.StartsWith('_')) continue;
                var p = ParamDecl.Parse(name, node, out var why);
                if (p is null) { Err(DesignsFile, "surface." + name, why!); continue; }
                // One declaration with its one base: a surface number is normalised (R3) and no template supplies it.
                if (p.Unit == ParamUnit.Plan || p.PerTemplate)
                {
                    Err(DesignsFile, "surface." + name, "a surface parameter is normalised and carries its one base here: no plan unit, no perTemplate (R3, VAS 4.3)");
                    continue;
                }
                if (p.Kind == ParamKind.HitBearing)
                {
                    Err(DesignsFile, "surface." + name, "a surface parameter is presentation and is never hit-bearing (R13)");
                    continue;
                }
                _surface[name] = p;
            }

        var fallbacks = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root["purposes"] is JsonObject purposes)
            foreach (var (pid, node) in purposes)
            {
                if (pid.StartsWith('_')) continue;
                var p = ParsePurpose(pid, node, out var why, out var fallback);
                if (p is null) { Err(DesignsFile, "purposes." + pid, why!); continue; }
                _purposes[pid] = p;
                if (fallback is not null) fallbacks[pid] = fallback;
            }
        else Err(DesignsFile, "purposes", "missing: the purpose vocabulary is closed, so it must be declared (VAS 3.3)");

        if (root["families"] is JsonObject fams)
            foreach (var (fid, node) in fams)
                if (!fid.StartsWith('_')) AddFamily(DesignsFile, fid, node);

        // A fallback must be a SHARED family of its own purpose (VAS 3.2 item 3); otherwise the purpose keeps no
        // fallback and the bad reference is refused alone.
        foreach (var (pid, fid) in fallbacks)
        {
            if (_families.TryGetValue(fid, out var f) && f.IsShared && f.Purpose == pid)
                _purposes[pid] = _purposes[pid] with { Fallback = fid };
            else Err(DesignsFile, "purposes." + pid + ".fallback", $"'{fid}' is not a shared family of purpose '{pid}'");
        }
    }

    private PurposeDecl? ParsePurpose(string id, JsonNode? node, out string? error, out string? fallback)
    {
        error = null; fallback = null;
        if (node is not JsonObject o) { error = "is not an object"; return null; }
        foreach (var (k, _) in o)
            if (k is not ("definition" or "interface" or "fallback") && !k.StartsWith('_')) { error = $"unknown key '{k}'"; return null; }
        var def = ParamDecl.Str(o, "definition");
        if (string.IsNullOrEmpty(def)) { error = "needs its one-line definition"; return null; }
        var iface = new Dictionary<string, InterfaceParam>(StringComparer.Ordinal);
        if (o["interface"] is JsonObject io)
            foreach (var (name, pn) in io)
            {
                if (pn is not JsonObject po) { error = $"interface.{name} is not an object"; return null; }
                if (!ParamDecl.TryUnit(ParamDecl.Str(po, "unit"), out var unit) || unit == ParamUnit.Plan) { error = $"interface.{name} has no normalised unit"; return null; }
                if (!ParamDecl.TryKind(ParamDecl.Str(po, "kind"), out var kind)) { error = $"interface.{name} has no known kind"; return null; }
                if (name == ParamDecl.PresenceName) { error = "presence is every component's own and is never an interface parameter"; return null; }
                if (_surface.ContainsKey(name)) { error = $"interface.{name} is a surface parameter (visual-designs.json surface), which every swatch already carries"; return null; }
                iface[name] = new InterfaceParam(name, unit, kind, ParamDecl.Str(po, "meaning") ?? "");
            }
        else if (o.ContainsKey("interface")) { error = "interface is not an object"; return null; }
        fallback = ParamDecl.Str(o, "fallback");
        return new PurposeDecl(id, def, iface, null);
    }

    private void AddFamily(string source, string id, JsonNode? node)
    {
        if (_families.ContainsKey(id)) { Err(source, "families." + id, "duplicate design family ID (the first one stands)"); return; }
        var hostSet = new HashSet<string>(_hosts.Keys, StringComparer.Ordinal);
        var f = DesignDecl.Parse(id, node, source, _purposes, hostSet, out var why);
        if (f is null) { Err(source, "families." + id, why!); return; }
        // A family that redeclared a surface parameter would give it a second base, and ParamOf would read the
        // family's first: the shared finish would silently stop reaching that family's parts.
        if (f.Params.Keys.FirstOrDefault(_surface.ContainsKey) is { } clash)
        {
            Err(source, "families." + id, $"declares '{clash}', a surface parameter every swatch carries (visual-designs.json surface): one declaration, one base (VAS 4.3); move the difference into a row");
            return;
        }
        foreach (var other in _families.Values)
            if (DesignDecl.PossibleDuplicate(f, other))
                _notices.Add($"possible duplicate: '{f.Id}' and '{other.Id}' share generator '{f.Generator}' and every base within 2%; share it or say why not (VAS 3.4 item 2)");
        _families[id] = f;
    }

    private void LoadDomainFamilies()
    {
        // A domain loader may hand over a lazily parsed node that hides a duplicate key until first read; that read
        // must refuse the one family, not throw out of the catalog.
        foreach (var (src, id, row) in _reg.Families)
        {
            JsonNode? node;
            string? why;
            try { node = Strict(row.ToJsonString(), out why); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                Err(src, "families." + id, $"does not parse ({e.Message.Split('\n')[0].Trim()})");
                continue;
            }
            if (why is not null) { Err(src, "families." + id, why); continue; }
            AddFamily(src, id, node);
        }
    }

    /// <summary>A domain registry may name a surface parameter (a meaning selector's vocabulary) only with its declared
    /// kind: two kinds for one name would let the loader and the fold apply different rows of the kind table.</summary>
    private void LintRegistryParams()
    {
        foreach (var (name, kind) in _reg.Params.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            if (_surface.TryGetValue(name, out var s) && s.Kind != kind)
                Err("registries", name, $"registers '{name}' as {ParamDecl.Word(kind)}, but the surface declares it {ParamDecl.Word(s.Kind)} (VAS 4.6)");
    }

    private void LintTemplateTree()
    {
        foreach (var start in _reg.Templates.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var id = start; id is not null && _reg.Templates.TryGetValue(id, out var parent); id = parent)
                if (!seen.Add(id)) { Err("templates", start, $"template inheritance cycles through '{id}' (VAS 4.8)"); break; }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // visual-modifiers.json settings: towardMax, the rider factor, the declared bounds, the grade and descriptor
    // vocabularies. Exactly one file holds them (R14).
    // ---------------------------------------------------------------------------------------------------------------

    private static readonly HashSet<string> DomainKeys = new(StringComparer.Ordinal) { "words", "groups" };

    /// <summary>
    /// The domain vocabulary (P0-3): `words` maps each domain to its one-line definition, `groups` each group name to
    /// a non-empty list of declared words. Required, like the host vocabulary: the domains are closed, so they are
    /// declared, never assumed. A group is refused alone when it names an undeclared word, repeats a word, shares a
    /// name with a domain (a row could then not say which it means) or nests a group (one level keeps a pin readable).
    /// </summary>
    private void LoadDomains(JsonNode? node)
    {
        if (node is not JsonObject o) { Err(DesignsFile, "domains", "missing: the domain vocabulary is closed, so it must be declared (VAS 4.2)"); return; }
        foreach (var (k, _) in o)
            if (!DomainKeys.Contains(k) && !k.StartsWith('_')) Err(DesignsFile, "domains." + k, "unknown key (domains holds words and groups)");
        if (o["words"] is JsonObject words)
            foreach (var (w, def) in words)
            {
                if (w.StartsWith('_')) continue;
                if (def is JsonValue dv && dv.TryGetValue<string>(out var d) && d.Length > 0) _domains[w] = d;
                else Err(DesignsFile, "domains.words." + w, "a domain word needs its one-line definition");
            }
        else Err(DesignsFile, "domains.words", "missing: every entity domain is declared with its definition");
        // Only when the words block itself loaded: a missing block is already its own error, and one cause is
        // reported once.
        if (o["words"] is JsonObject && !_domains.ContainsKey(EffectDomain))
            Err(DesignsFile, "domains.words", $"lacks '{EffectDomain}': the code reads that word to give effects the damage rows of their element set (VAS 4.2)");
        if (o["groups"] is not { } gs) return;
        if (gs is not JsonObject groups) { Err(DesignsFile, "domains.groups", "is not an object of group name to domain words"); return; }
        foreach (var (g, members) in groups)
        {
            if (g.StartsWith('_')) continue;
            var list = When.Words(members);
            string? why = null;
            if (_domains.ContainsKey(g)) why = $"shares its name with the domain '{g}'";
            else if (list is null || list.Count == 0) why = "needs a non-empty list of domain words";
            else if (list.FirstOrDefault(m => !_domains.ContainsKey(m)) is { } bad)
                why = groups.ContainsKey(bad) ? $"names the group '{bad}': groups do not nest" : $"names '{bad}', which is not a declared domain";
            else if (list.Distinct(StringComparer.Ordinal).Count() != list.Count) why = "names a domain twice";
            if (why is not null) { Err(DesignsFile, "domains.groups." + g, why); continue; }
            _domainGroups[g] = list!;
        }
    }

    private static readonly string[] SettingsKeys = { "towardMax", "riderFactor", "inheritBase", "bounds", "grades", "descriptors", "bans" };

    private void LoadSettings(ModifierSource s)
    {
        // The rows are CollectRows' (row by row, so a bad row refuses only itself); a file that does not parse at all
        // is reported once, there, so the settings pass stays quiet about it.
        try { using var probe = JsonDocument.Parse(s.Text); }
        catch { return; }
        var root = Granular(s.Text, ModifiersFile, SettingsMaps, SkipRows);
        if (root is null) return;

        if (ParamDecl.Num(root["towardMax"]) is { } tm && tm > 0 && tm < 1) TowardMax = tm;
        else Err(ModifiersFile, "towardMax", "missing or not in (0, 1): the summed toward weight must stay below a full replacement (VAS 4.3)");
        if (ParamDecl.Num(root["riderFactor"]) is { } rf && rf > 0 && rf < 1) RiderFactor = rf;
        else Err(ModifiersFile, "riderFactor", "missing or not in (0, 1): a rider must never equal the primary (VAS 4.2)");
        // Required, not defaulted: whether a swatch's colour follows the element is a look decision, so a file that
        // forgot it is told so rather than given a plausible answer (R9).
        if (root["inheritBase"] is JsonValue ib && ib.GetValueKind() is JsonValueKind.True or JsonValueKind.False) InheritBase = ib.GetValue<bool>();
        else Err(ModifiersFile, "inheritBase", "missing or not true/false: whether neutral and emissive swatches inherit the primary element's hue is declared, never assumed (VAS 4.3 item 5, 4.10)");

        if (root["bounds"] is JsonObject bounds)
            foreach (var (name, bn) in bounds)
            {
                if (name.StartsWith('_')) continue;
                var scopeWord = bn is JsonObject bo ? ParamDecl.Str(bo, "scope") : null;
                var value = bn is JsonObject bo2 ? ParamDecl.Num(bo2["value"]) : null;
                var scope = When.FactScopes.TryGetValue(scopeWord ?? "", out var sc) ? sc : null;
                if (scope is null || value is null) { Err(ModifiersFile, "bounds." + name, "a declared bound needs a scope (a when key) and a value"); continue; }
                _bounds[name] = new ScopeBound(name, scope.Value, value.Value);
            }

        // Bans are optional (an empty catalog bans nothing beyond the kind table); each refused ban refuses itself.
        if (root["bans"] is JsonObject bans)
            foreach (var (name, bn) in bans)
            {
                if (name.StartsWith('_')) continue;
                var ban = ParseBan(name, bn, DomainWords, out var why);
                if (ban is null) Err(ModifiersFile, "bans." + name, why!);
                else _bans[name] = ban;
            }

        if (root["grades"] is JsonObject g) LoadGrades(g);
        else Err(ModifiersFile, "grades", "missing: the grade vocabulary is the one vocabulary for all gear (VAS 3.5)");

        if (root["descriptors"] is JsonObject d) LoadDescriptors(d);
        else Err(ModifiersFile, "descriptors", "missing: the descriptor vocabulary classifies every descriptor token (VAS 4.2)");
    }

    private static readonly HashSet<string> BanKeys = new(StringComparer.Ordinal) { "domains", "by", "kinds", "params", "why" };

    /// <summary>
    /// Parses one ban strictly: its domains from the declared domains and groups (a group stands for its members), its `by` words (a `when` key, or "seed"), the
    /// kinds and parameter names it forbids (at least one), and its why, which the review sheet prints beside every
    /// refusal it causes. A malformed ban is refused alone; it never silently bans nothing (R9).
    /// </summary>
    private static KindBan? ParseBan(string name, JsonNode? node, Func<string, IReadOnlyList<string>?> domainWords, out string? error)
    {
        error = null;
        if (node is not JsonObject o) { error = "is not an object"; return null; }
        foreach (var (k, _) in o)
            if (!BanKeys.Contains(k) && !k.StartsWith('_')) { error = $"unknown key '{k}'"; return null; }
        var named = When.Words(o["domains"]);
        if (named is null || named.Count == 0) { error = "needs domains: a word or a non-empty list of domain words"; return null; }
        var domains = new List<string>();
        foreach (var d in named)
        {
            if (domainWords(d) is not { } members) { error = $"domain '{d}' is neither a domain nor a domain group of visual-designs.json (VAS 4.2)"; return null; }
            foreach (var m in members) if (!domains.Contains(m, StringComparer.Ordinal)) domains.Add(m);
        }
        var by = When.Words(o["by"]);
        if (by is null || by.Count == 0) { error = "needs by: the when keys (or 'seed') whose rows it binds"; return null; }
        foreach (var w in by)
            if (w != "seed" && (w == "has" || !When.FactScopes.ContainsKey(w))) { error = $"by '{w}' is neither a when key (VAS 4.11) nor 'seed'"; return null; }
        var kinds = new List<ParamKind>();
        if (o.ContainsKey("kinds"))
        {
            var words = When.Words(o["kinds"]);
            if (words is null) { error = "kinds is not a list of kind words"; return null; }
            foreach (var w in words)
            {
                if (!ParamDecl.TryKind(w, out var k)) { error = $"kind '{w}' is not a parameter kind (VAS 4.6)"; return null; }
                kinds.Add(k);
            }
        }
        var ps = o.ContainsKey("params") ? When.Words(o["params"]) : new List<string>();
        if (ps is null) { error = "params is not a list of parameter names"; return null; }
        if (kinds.Count == 0 && ps.Count == 0) { error = "bans nothing: name kinds, params or both"; return null; }
        var why = ParamDecl.Str(o, "why");
        if (string.IsNullOrWhiteSpace(why)) { error = "needs its why: a ban is a standing rule, and the review sheet prints it"; return null; }
        return new KindBan(name, domains, by, kinds, ps, why);
    }

    private void LoadGrades(JsonObject g)
    {
        var law = ParamDecl.Str(g, "law") ?? "";
        if (!GradeVocabulary.Laws.Contains(law)) { Err(ModifiersFile, "grades.law", $"'{law}' is not one of {string.Join(", ", GradeVocabulary.Laws)}"); law = "qualityFirst"; }
        var steps = ParamDecl.Num(g["steps"]) is { } st && st >= 1 && st == Math.Floor(st) ? (int)st : -1;
        if (steps < 1) { Err(ModifiersFile, "grades.steps", "is not a positive integer"); steps = 4; }
        Dictionary<string, int> Ladder(string key)
        {
            var m = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (g[key] is JsonObject o)
                foreach (var (w, n) in o)
                    if (ParamDecl.Num(n) is { } r && r >= 0 && r <= steps && r == Math.Floor(r)) m[w] = (int)r;
                    else Err(ModifiersFile, $"grades.{key}.{w}", $"is not a rung in [0, {steps}]");
            else Err(ModifiersFile, "grades." + key, "missing");
            return m;
        }
        var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (g["aliases"] is JsonObject ao)
            foreach (var (w, n) in ao)
                if (n is JsonValue v && v.TryGetValue<string>(out var t)) aliases[w] = t;
        Grades = new GradeVocabulary(law, steps, Ladder("quality"), Ladder("rarity"), aliases);
    }

    private void LoadDescriptors(JsonObject d)
    {
        var words = new Dictionary<string, DescriptorWord>(StringComparer.OrdinalIgnoreCase);
        if (d["words"] is JsonObject wo)
            foreach (var (w, n) in wo)
            {
                if (w.StartsWith('_')) continue;
                if (n is not JsonObject o) { Err(ModifiersFile, "descriptors.words." + w, "is not an object"); continue; }
                var rows = o.TryGetPropertyValue("rows", out var rn) ? When.Words(rn) : new List<string>();
                var handle = ParamDecl.Str(o, "handle");
                var alias = ParamDecl.Str(o, "alias");
                var forms = (rows is { Count: > 0 } ? 1 : 0) + (handle is null ? 0 : 1) + (alias is null ? 0 : 1);
                if (rows is null || forms != 1) { Err(ModifiersFile, "descriptors.words." + w, "maps to exactly one of rows, a handle or an alias (VAS 4.2)"); continue; }
                words[w] = new DescriptorWord(w, rows, handle, alias);
            }
        List<string> List(string key) => d.TryGetPropertyValue(key, out var n) ? When.Words(n) ?? new List<string>() : new List<string>();
        Descriptors = new DescriptorVocabulary(words, List("physique"), List("ignored"));
    }

    /// <summary>A descriptor word's rows must exist and an alias must name a word; checked after every row loaded.</summary>
    private void LintDescriptors()
    {
        foreach (var w in Descriptors.Words.Values)
        {
            foreach (var r in w.Rows)
                if (!_rows.ContainsKey(r)) Err(ModifiersFile, "descriptors.words." + w.Word, $"maps to row '{r}', which is not loaded");
            if (w.Alias is not null && !Descriptors.Words.ContainsKey(w.Alias))
                Err(ModifiersFile, "descriptors.words." + w.Word, $"is an alias of '{w.Alias}', which is not a descriptor word");
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Rows.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Collects every row of one file with JsonDocument, which (unlike JsonNode) keeps duplicate property names, so a
    /// duplicate row ID refuses only the duplicate, never the whole file.
    /// </summary>
    private void CollectRows(ModifierSource s, List<(ModifierSource, string, JsonElement)> raw)
    {
        var name = Path.GetFileName(s.Path);
        JsonDocument doc;
        try { doc = JsonDocument.Parse(s.Text); }
        catch (Exception e) { Err(name, "file", $"does not parse ({e.Message})"); return; }
        if (doc.RootElement.ValueKind != JsonValueKind.Object) { Err(name, "file", "is not an object"); return; }
        var isMain = name == ModifiersFile;
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            if (p.Name == "metadata") continue;
            if (p.Name == "rows")
            {
                if (p.Value.ValueKind != JsonValueKind.Object) { Err(name, "rows", "is not an object"); continue; }
                foreach (var r in p.Value.EnumerateObject())
                    if (!r.Name.StartsWith('_')) raw.Add((s, r.Name, r.Value.Clone()));
                continue;
            }
            if (SettingsKeys.Contains(p.Name))
            {
                if (!isMain) Err(name, p.Name, $"belongs to {ModifiersFile} alone: one copy of every number (R14)");
                continue;
            }
            Err(name, p.Name, "unknown top-level key");
        }
    }

    private void ParseRows(List<(ModifierSource Src, string Id, JsonElement Row)> raw)
    {
        var parsed = new Dictionary<string, ModifierRow>(StringComparer.Ordinal);
        foreach (var (src, id, el) in raw)
        {
            var file = Path.GetFileName(src.Path);
            if (parsed.ContainsKey(id)) { Err(file, id, "duplicate row ID (the first one loaded stands)"); continue; }
            var node = Strict(el.GetRawText(), out var bad);
            if (bad is not null) { Err(file, id, bad); continue; }
            var row = ParseRow(id, src, node, out var why);
            if (row is null) { Err(file, id, why!); continue; }
            parsed[id] = row;
        }

        // Supersession (VAS 4.12): an unknown row ID refuses the row that names it; a cycle refuses every row on it.
        foreach (var row in parsed.Values.ToList())
            foreach (var target in row.Supersedes)
                if (!parsed.ContainsKey(target) && !raw.Any(r => r.Id == target))
                {
                    Err(Path.GetFileName(row.Source), row.Id, $"supersedes unknown row '{target}'");
                    parsed.Remove(row.Id);
                    break;
                }
        foreach (var row in parsed.Values.ToList())
        {
            var stack = new List<string>();
            if (Cycles(row.Id, parsed, stack))
                foreach (var id in stack.Distinct().Where(parsed.ContainsKey).ToList())
                {
                    Err(Path.GetFileName(parsed[id].Source), id, $"supersedes cycle ({string.Join(" -> ", stack)}) (VAS 4.12)");
                    parsed.Remove(id);
                }
        }
        foreach (var row in parsed.Values)
            foreach (var target in row.Supersedes.Where(t => !parsed.ContainsKey(t)))
                _notices.Add($"row '{row.Id}' supersedes '{target}', which was refused at load");

        foreach (var id in parsed.Keys.OrderBy(k => k, StringComparer.Ordinal)) _rows[id] = parsed[id];
    }

    private static bool Cycles(string start, Dictionary<string, ModifierRow> rows, List<string> path)
    {
        var onPath = new HashSet<string>(StringComparer.Ordinal);
        bool Visit(string id)
        {
            if (!rows.TryGetValue(id, out var r)) return false;
            if (!onPath.Add(id)) { path.Add(id); return true; }
            path.Add(id);
            foreach (var t in r.Supersedes)
                if (t == start || Visit(t)) { if (t == start) path.Add(start); return true; }
            onPath.Remove(id);
            path.RemoveAt(path.Count - 1);
            return false;
        }
        return Visit(start);
    }

    /// <summary>True for a source under a test project's fixtures directory: the one place migration rows load.</summary>
    public static bool IsFixturePath(string path)
    {
        var p = path.Replace('\\', '/');
        return p.Contains("/tests/", StringComparison.OrdinalIgnoreCase) && p.Contains("/fixtures/", StringComparison.OrdinalIgnoreCase);
    }

    private bool Exists(string key, string value) => key switch
    {
        "purpose" => _purposes.ContainsKey(value),
        "design" => _families.ContainsKey(value),
        "host" => _hosts.ContainsKey(value),
        "swatchClass" => Selector.SwatchClasses.Contains(value),
        "role" => _reg.Roles.Contains(value),
        "region" => _reg.Regions.Contains(value),
        "stratum" => _reg.Strata.Contains(value),
        "slot" => _reg.Slots.Contains(value),
        "kind" => _reg.Kinds.Contains(value),
        "component" => _reg.Components.Contains(value),
        "swatch" => _reg.Swatches.Contains(value) || _colourRoles.ContainsKey(value),
        _ => false,
    };

    private ModifierRow? ParseRow(string id, ModifierSource src, JsonNode? node, out string? error)
    {
        error = null;
        if (node is not JsonObject o) { error = "is not an object"; return null; }
        foreach (var (k, _) in o)
            if (!ModifierRow.RowKeys.Contains(k) && !k.StartsWith('_')) { error = $"unknown key '{k}'"; return null; }

        var migration = ParamDecl.Bool(o, "migration");
        if (migration && !IsFixturePath(src.Path))
        {
            error = "a migration-only row outside the test fixtures (VAS 4.14 item 2)";
            return null;
        }

        var when = When.Parse(o["when"], Vocab, out error);
        if (when is null) return null;

        var keys = when.Keys().Distinct().ToList();
        var scopes = keys.Select(k => When.FactScopes[k]).Where(s => s is not null).Select(s => s!.Value).Distinct().ToList();

        var lawWord = o.TryGetPropertyValue("strength", out var sn) ? (sn is JsonValue sv && sv.TryGetValue<string>(out var sw) ? sw : "\u0000") : null;
        if (!ModifierRow.TryLaw(lawWord, out var law, out var lawTier)) { error = $"unknown strength law '{lawWord}' (VAS 4.3)"; return null; }
        if (law == StrengthLaw.TierDelta && !migration) { error = "the strength law tierDelta exists only on migration rows (VAS 4.14)"; return null; }
        if (law == StrengthLaw.ElementShare && !keys.Contains("element")) { error = "the law elementShare needs an element key in its when"; return null; }
        if (law == StrengthLaw.Remaining && !keys.Contains("status")) { error = "the law remaining needs a status key in its when"; return null; }
        if (law == StrengthLaw.Phase && !keys.Contains("state")) { error = "the law phase needs a state key in its when"; return null; }

        var supersedes = o.TryGetPropertyValue("supersedes", out var sup) ? When.Words(sup) : new List<string>();
        if (supersedes is null) { error = "supersedes is not a list of row IDs"; return null; }
        if (supersedes.Contains(id)) { error = "supersedes itself (a cycle, VAS 4.12)"; return null; }

        if (o["effects"] is not JsonArray effArr || effArr.Count == 0) { error = "has no effects"; return null; }

        // Descriptor words a bulk effect may use: every descriptor value in the when must be a physique word.
        var physique = DescriptorValues(when).All(w => Descriptors.Physique.Contains(w, StringComparer.OrdinalIgnoreCase));

        var effects = new List<Effect>();
        var seeded = 0;
        for (var i = 0; i < effArr.Count; i++)
        {
            var e = ParseEffect(i, effArr[i], migration, out var why);
            if (e is null) { error = $"effect {i}: {why}"; return null; }
            if (e.Seeded) seeded++;
            effects.Add(e);
        }
        if (seeded > 0 && seeded < effects.Count) { error = "mixes seeded and unseeded effects: a seeded row is a seed-scope row, applied last (VAS 4.2)"; return null; }
        if (seeded > 0) scopes.Add(Scope.Seed);
        // A strength law that reads a fact is that fact's scope too: a category row at strength atTier:3 is a tier
        // row for the kind table, or "tier is quality, not bulk" could be bypassed by moving the tier test from the
        // `when` into the law.
        var lawScope = law switch
        {
            StrengthLaw.TierQ or StrengthLaw.AtTier or StrengthLaw.TierDelta => Scope.Tier,
            StrengthLaw.Grade => Scope.Grade,
            StrengthLaw.Remaining => Scope.Status,
            StrengthLaw.Phase => Scope.State,
            _ => (Scope?)null,
        };
        if (lawScope is { } ls && !scopes.Contains(ls)) scopes.Add(ls);
        if (scopes.Count == 0) scopes.Add(Scope.Global);
        scopes.Sort();

        for (var i = 0; i < effects.Count; i++)
        {
            var carried = Carry(id, effects[i], out var gone);
            if (carried is null) { error = $"effect {effects[i].Index}: {gone}"; return null; }
            effects[i] = carried;
        }

        var pinned = PinnedDomains(when);
        foreach (var e in effects)
        {
            var why = CheckEffect(e, scopes, physique, migration, keys, pinned);
            if (why is not null) { error = $"effect {e.Index}: {why}"; return null; }
        }

        // VAS 4.5 item 2's review lint: a species-scoped PAIR whose every effect aims by purpose reaches parts other
        // templates also have, so it is probably written below the most general scope that is true ("a frost beast
        // with a mane", never "wolf x frost"). A prompt for the review sheet, never a refusal.
        if (scopes.Contains(Scope.Species) && scopes.Any(sc => sc is not (Scope.Species or Scope.Global))
            && effects.All(e => e.Select.Terms.ContainsKey("purpose") && !e.Select.Terms.ContainsKey("design") && !e.Select.Terms.ContainsKey("component")))
            _notices.Add($"generalise this row? '{id}' is a species-scoped pair whose effects aim only by purpose, which other templates also have: write it at the most general scope that is true (VAS 4.5 item 2)");

        return new ModifierRow
        {
            Id = id, Source = src.Path, When = when, Law = law, LawTier = lawTier, Supersedes = supersedes,
            Migration = migration, Effects = effects, Scopes = scopes,
        };
    }

    /// <summary>
    /// Carries an effect across family version changes (VAS 3.3, 3.4 item 4): an effect aimed by `design:` that names
    /// a parameter the family no longer declares is renamed through the family's migration maps (the earliest map that
    /// names it; every map points at a current parameter, DesignDecl checks that), with a notice for the review sheet.
    /// A parameter a map removed (null) refuses the row: its intent no longer has a home, and guessing one would be a
    /// silent plausible default (R9). Several designs in one selector must agree on the new name. Effects that name a
    /// current parameter, aim by anything else or move presence or colour come back unchanged.
    /// </summary>
    private Effect? Carry(string rowId, Effect e, out string? error)
    {
        error = null;
        if (e.Param == ParamDecl.PresenceName || ParamDecl.IsColourChannel(e.Param) || !e.Select.Terms.TryGetValue("design", out var designs))
            return e;
        string? to = null;
        var via = new List<string>();
        foreach (var d in designs)
        {
            var f = _families[d];
            string? name;
            if (f.Params.ContainsKey(e.Param)) name = e.Param;
            else
            {
                var hit = f.Migrations.OrderBy(m => m.Key).FirstOrDefault(m => m.Value.ContainsKey(e.Param));
                if (hit.Value is null) return e; // named by no map: CheckEffect refuses it as undeclared
                name = hit.Value[e.Param];
                if (name is null)
                {
                    error = $"'{e.Param}' was removed from design '{d}' by its migration map from version {hit.Key}: rewrite the row against version {f.Version} (VAS 3.4 item 4)";
                    return null;
                }
                via.Add($"{d} v{hit.Key}->v{f.Version}");
            }
            if (to is not null && to != name)
            {
                error = $"the designs of this selector carry '{e.Param}' to different parameters ('{to}', '{name}'): split the row per design";
                return null;
            }
            to = name;
        }
        if (to is null || to == e.Param) return e;
        _notices.Add($"row '{rowId}' effect {e.Index}: '{e.Param}' carried to '{to}' by the migration map ({string.Join(", ", via)}); rewrite the row when convenient (VAS 3.4 item 4)");
        return e with { Param = to };
    }

    /// <summary>
    /// The entity domains a `when` PINS: every entity it can match is of one of them (a `domain` fact at the top or in
    /// an `all`). Null when it pins none (no domain test, or one under `any` or `not`, which pins nothing). The loader
    /// refuses a banned effect at load only on a pinned row; any other row is refused per entity in the fold.
    /// </summary>
    internal static IReadOnlyCollection<string>? PinnedDomains(When w)
    {
        switch (w)
        {
            case When.Fact f when f.Key == "domain":
                return f.Values;
            case When.AllOf a:
            {
                List<string>? pinned = null;
                foreach (var p in a.Parts)
                    if (PinnedDomains(p) is { } d)
                        pinned = pinned is null ? d.ToList() : pinned.Where(x => d.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();
                return pinned;
            }
            default:
                return null;
        }
    }

    internal static IEnumerable<string> DescriptorValues(When w) => w switch
    {
        When.Fact f when f.Key == "descriptor" => f.Values,
        When.AllOf a => a.Parts.SelectMany(DescriptorValues),
        When.AnyOf a => a.Parts.SelectMany(DescriptorValues),
        When.NotOf n => DescriptorValues(n.Part),
        _ => Array.Empty<string>(),
    };

    private Effect? ParseEffect(int index, JsonNode? node, bool migration, out string? error)
    {
        error = null;
        if (node is not JsonObject o) { error = "is not an object"; return null; }
        foreach (var (k, _) in o)
            if (!ModifierRow.EffectKeys.Contains(k) && !k.StartsWith('_'))
            {
                error = k is "set" or "=" or "value" or "replace"
                    ? $"'{k}' sets a value; a modifier only adds, multiplies, moves toward a reference or bounds (R5, R6)"
                    : $"unknown key '{k}'";
                return null;
            }
        var ops = ModifierRow.OpWords.Where(o.ContainsKey).ToList();
        if (ops.Count != 1) { error = ops.Count == 0 ? "has no operation (add, mul, toward, floor or cap)" : $"has {ops.Count} operations; an effect has one"; return null; }

        Layer layer;
        switch (ParamDecl.Str(o, "layer"))
        {
            case "L1": layer = Layer.L1; break;
            case "L2": layer = Layer.L2; break;
            case "L3": layer = Layer.L3; break;
            default: error = "layer is not L1, L2 or L3"; return null;
        }
        var select = Selector.Parse(o["select"], Exists, migration, out error);
        if (select is null) return null;
        var param = ParamDecl.Str(o, "param");
        if (string.IsNullOrEmpty(param)) { error = "has no param"; return null; }
        var stage = ParamDecl.Str(o, "stage");

        var e = new Effect { Index = index, Layer = layer, Select = select, Param = param, Stage = stage ?? ParamDecl.MainStage };
        var payload = o[ops[0]];
        switch (ops[0])
        {
            case "add":
                if (ParamDecl.Num(payload) is { } a) return e with { Op = OpKind.Add, Amount = a };
                if (payload is JsonObject so && ParamDecl.Str(so, "seed") is { } ch && so.Count == 2 && ParamDecl.Pair(so["range"], out var lo, out var hi) && lo <= hi)
                    return e with { Op = OpKind.Add, SeedChannel = ch, SeedLo = lo, SeedHi = hi };
                error = "add is neither a number nor {\"seed\": channel, \"range\": [lo, hi]}";
                return null;
            case "mul":
                if (ParamDecl.Num(payload) is not { } k) { error = "mul is not a number"; return null; }
                if (k < 0) { error = "a negative multiplier (VAS 4.8)"; return null; }
                if (k == 0 && param != ParamDecl.PresenceName) { error = "a 0 multiplier on a non-presence parameter: use (1 + delta) factors (VAS 4.3 item 9, 4.8)"; return null; }
                return e with { Op = OpKind.Mul, Amount = k };
            case "toward":
            {
                if (ParamDecl.Num(payload) is not null) { error = "a toward at a literal target (VAS 4.3 item 3, R6)"; return null; }
                if (payload is not JsonObject to) { error = "toward is not {\"to\": reference, \"f\": weight}"; return null; }
                foreach (var (k2, _) in to)
                    if (k2 is not ("to" or "f" or "scale")) { error = $"toward has unknown key '{k2}'"; return null; }
                var f = ParamDecl.Num(to["f"]);
                if (f is null || f <= 0) { error = "toward needs a weight f above 0"; return null; }
                if (f >= 1) { error = "a toward whose weight reaches 1 is a replacement (R6, VAS 4.8)"; return null; }
                var r = ModifierRow.ParseRef(to["to"], ParamDecl.Num(to["scale"]) ?? 1, out error);
                return r is null ? null : e with { Op = OpKind.Toward, Toward = r, Factor = f.Value };
            }
            default:
            {
                var op = ops[0] == "floor" ? OpKind.Floor : OpKind.Cap;
                if (payload is not JsonObject bo)
                {
                    error = $"a {ops[0]} whose bound is neither a reference nor a scope's declared bound (VAS 4.8)";
                    return null;
                }
                if (ParamDecl.Str(bo, "bound") is { } bname && bo.Count == 1) return e with { Op = op, BoundName = bname };
                foreach (var (k2, _) in bo)
                    if (k2 is not ("to" or "scale")) { error = $"{ops[0]} has unknown key '{k2}'"; return null; }
                var r = ModifierRow.ParseRef(bo["to"], ParamDecl.Num(bo["scale"]) ?? 1, out error);
                return r is null ? null : e with { Op = op, Bound = r };
            }
        }
    }

    /// <summary>
    /// The semantic checks of one effect against its row: the parameter is declared for what the selector reaches
    /// (a `purpose:` effect only on interface parameters), the stage fits the channel, a reference fits the parameter,
    /// a named bound exists and belongs to one of the row's scopes, and every scope of the row may modify the
    /// parameter's kind (VAS 4.4 item 5, 4.6, 4.8).
    /// </summary>
    private string? CheckEffect(Effect e, IReadOnlyList<Scope> scopes, bool physique, bool migration, IReadOnlyList<string> keys,
                                IReadOnlyCollection<string>? pinned)
    {
        var isPresence = e.Param == ParamDecl.PresenceName;
        var isColour = ParamDecl.IsColourChannel(e.Param);
        var kinds = new List<ParamKind>();
        IReadOnlyList<ParamDecl> decls = Array.Empty<ParamDecl>();
        // A surface parameter is declared once for every swatch, so it is a valid name under ANY selector (a design, a
        // purpose, a role): the selector says which components, the surface says what the parameter is.
        _surface.TryGetValue(e.Param, out var surf);

        if (e.Select.Terms.TryGetValue("design", out var designs))
        {
            var list = new List<ParamDecl>();
            foreach (var d in designs)
            {
                var f = _families[d];
                if (isPresence) { kinds.Add(f.PresenceKind); continue; }
                if (surf is not null) continue;
                if (!f.Params.TryGetValue(e.Param, out var p)) return $"'{e.Param}' is not a parameter of design '{d}' (VAS 4.4 item 5)";
                kinds.Add(p.Kind); list.Add(p);
            }
            decls = list;
        }
        else if (e.Select.Terms.TryGetValue("purpose", out var purposes))
        {
            foreach (var pu in purposes)
            {
                if (isPresence || surf is not null) continue;
                if (!_purposes[pu].Interface.TryGetValue(e.Param, out var ip))
                    return $"'{e.Param}' is not an interface parameter of purpose '{pu}': a purpose row may name only its interface (VAS 3.3, 4.4 item 5)";
                kinds.Add(ip.Kind);
            }
        }
        else if (!isPresence && !isColour && surf is null)
        {
            if (_reg.Params.TryGetValue(e.Param, out var rk)) kinds.Add(rk);
            else
            {
                var fam = _families.Values.SelectMany(f => f.Params.Values).FirstOrDefault(p => p.Name == e.Param);
                if (fam is null) return $"'{e.Param}' is declared by no family and no domain registry (VAS 4.4 item 5)";
                kinds.Add(fam.Kind);
            }
        }
        if (surf is not null) { kinds.Add(surf.Kind); decls = new[] { surf }; }
        if (isColour) kinds.Add(ParamKind.Colour);

        // Stages: a colour channel names one of the colour stages its space allows; anything else folds in its own
        // declared stages (main for most).
        if (isColour)
        {
            if (ParamDecl.IndexOfStage(e.Stage) < 0) return $"colour channel '{e.Param}' needs a colour stage ({string.Join(", ", ParamDecl.ColourStages)})";
            if (e.Stage == "encode") return "the encode stage is the 8-bit print and takes no rows";
            if ((e.Param == ParamDecl.RgbChannel) != ParamDecl.IsSrgbStage(e.Stage))
                return $"'{e.Param}' does not fold in stage '{e.Stage}': hue, saturation and value fold in the HSV stages, rgb in the sRGB stage (VAS 4.3)";
        }
        else if (decls.Count > 0)
        {
            foreach (var d in decls)
                if (!d.Stages.Contains(e.Stage)) return $"'{e.Param}' has no stage '{e.Stage}' (its stages: {string.Join(", ", d.Stages)})";
        }
        else if (e.Stage != ParamDecl.MainStage) return $"'{e.Param}' folds in one stage; '{e.Stage}' is not it";

        // References must match the parameter they move: a colour channel takes the same channel; a colour-KIND scalar
        // (a film's tint hue, a strength on a channel's 0..1) takes the colour channel its unit names, so "frost leans
        // every film toward its own hue" is a toward from data, never a literal (R6); everything else takes base.
        var r = e.Toward ?? e.Bound;
        if (r is not null)
        {
            var fits = isColour ? r.Channel == e.Param
                     : r.Namespace == "base" || (decls.Count > 0 && decls.All(d => ColourScalarFits(d, r)));
            if (!fits)
                return $"reference '{r}' does not fit '{e.Param}' (a colour channel takes the same channel; a colour-kind scalar takes a hue when it is a circular degree, a saturation or value when it is a channel; other parameters take base)";
        }
        if (e.BoundName is { } bn)
        {
            if (!_bounds.TryGetValue(bn, out var b)) return $"bound '{bn}' is not a declared bound (visual-modifiers.json bounds)";
            if (!scopes.Contains(b.Scope)) return $"bound '{bn}' belongs to the {b.Scope.ToString().ToLowerInvariant()} scope, which this row is not";
        }
        if (e.Op == OpKind.Toward && double.IsNaN(TowardMax)) return "a toward row with no towardMax declared";

        // Seeded adds: the seed may touch shape or jitter only inside the parameter's declared jitter range.
        if (e.Seeded)
            foreach (var d in decls)
                if (d.Kind is ParamKind.Shape or ParamKind.Jitter && (d.Jitter is not { } j || e.SeedLo < j.Lo || e.SeedHi > j.Hi))
                    return $"the seed's range [{ParamDecl.Fmt(e.SeedLo)}, {ParamDecl.Fmt(e.SeedHi)}] is outside '{d.Name}''s declared jitter range";

        // The kind check (VAS 4.6). A migration row may put tier on bulk (VAS 4.14 item 1), nothing else.
        foreach (var k in kinds.Distinct())
        {
            var effective = migration && k == ParamKind.Bulk ? scopes.Where(s => s != Scope.Tier) : scopes;
            if (KindRules.Refusal(effective, k, physique) is { } why) return why;
            if (KindRules.WeightOnHitBearing(keys, k) is { } heavy) return heavy;
            if (KindRules.BannedAtLoad(_bans.Values, pinned, scopes, keys, k, e.Param) is { } banned) return banned;
        }
        // Presence aimed by meaning: only the scopes banned for both structure and flair are decidable here.
        if (isPresence && kinds.Count == 0)
            foreach (var s in scopes)
                if (KindRules.Runtime(s) || s == Scope.Seed) return $"{s.ToString().ToLowerInvariant()} may not modify presence (VAS 4.6)";
        return null;
    }

    /// <summary>Whether a colour reference fits a colour-kind scalar: a hue for a circular degree parameter, a
    /// saturation or value for a channel-unit one. An rgb reference names three numbers and fits no scalar.</summary>
    internal static bool ColourScalarFits(ParamDecl d, RefSpec r) =>
        d.Kind == ParamKind.Colour && r.Channel is { } ch &&
        (ch == "hue" ? d.Circular && d.Unit == ParamUnit.Degrees : ch is "saturation" or "value" && d.Unit == ParamUnit.Channel);

    // ---------------------------------------------------------------------------------------------------------------
    // Vocabulary lookups the stack and the adapters use.
    // ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The grade of an item through the one vocabulary and its law: (rung, progress in [0, 1], source). Null rung when
    /// neither word is known; the unknown word is returned in <paramref name="unknown"/> for the token list.
    /// </summary>
    public (int? Rung, double Progress, string Source) GradeOf(string? rarity, string? quality, out string? unknown)
    {
        unknown = null;
        int? q = null, r = null;
        if (!string.IsNullOrEmpty(quality))
        {
            var w = Grades.Aliases.TryGetValue(quality, out var a) ? a : quality;
            if (Grades.Quality.TryGetValue(w, out var qv)) q = qv; else unknown = quality;
        }
        if (!string.IsNullOrEmpty(rarity))
        {
            var w = Grades.Aliases.TryGetValue(rarity, out var a) ? a : rarity;
            if (Grades.Rarity.TryGetValue(w, out var rv)) r = rv; else unknown ??= rarity;
        }
        int? rung; string source;
        if (Grades.Law == "max") { rung = q is null && r is null ? null : Math.Max(q ?? 0, r ?? 0); source = "max"; }
        else { rung = q ?? r; source = q is not null ? "quality" : r is not null ? "rarity" : "none"; }
        return (rung, rung is { } x ? (double)x / Grades.Steps : 0, source);
    }

    /// <summary>The class of an input token the adapter did not classify (VAS 5.1 step 2): element, grade,
    /// descriptor, physique, ignored or unclassified.</summary>
    public string Classify(string token)
    {
        if (VisualRows.Canonical(token) is not null) return "element";
        if (Grades.Quality.ContainsKey(token) || Grades.Rarity.ContainsKey(token) || Grades.Aliases.ContainsKey(token)) return "grade";
        if (Descriptors.Words.ContainsKey(token)) return "descriptor";
        if (Descriptors.Physique.Contains(token, StringComparer.OrdinalIgnoreCase)) return "descriptor";
        if (Descriptors.Ignored.Contains(token, StringComparer.OrdinalIgnoreCase)) return "ignored";
        return "unclassified";
    }

    /// <summary>The kind of a parameter a component carries, by its declaration (family, own, colour, presence).</summary>
    internal ParamDecl? ParamOf(ComponentDecl c, string param)
    {
        if (param == ParamDecl.PresenceName)
        {
            var fam = c.Design is null ? null : _families.GetValueOrDefault(c.Design);
            return ParamDecl.Presence(c.BasePresence, fam?.PresenceKind ?? (c.Purpose is "ornament" or "flair" ? ParamKind.Flair : ParamKind.Structure));
        }
        if (ParamDecl.IsColourChannel(param))
            return c.Colour is null ? null : ParamDecl.Colour(param, c.Colour.Stages);
        if (c.Params.TryGetValue(param, out var own)) return own;
        if (c.Design is not null && _families.TryGetValue(c.Design, out var f) && f.Params.TryGetValue(param, out var fp))
            return fp.PerTemplate && c.PerTemplate.TryGetValue(param, out var v) ? fp with { Base = v } : fp;
        // Last, the shared surface: no family, handle or interface may redeclare its names, so this never shadows one.
        return _surface.TryGetValue(param, out var sp) && CarriesSurface(c) ? sp : null;
    }
}
