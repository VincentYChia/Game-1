using System.Text.Json.Nodes;

namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// A purpose word of the closed vocabulary (VISUAL_ASSET_SYSTEM.md 3.3 "Purpose interfaces"; visual-designs.json
/// `purposes`): its one-line definition, its INTERFACE parameters (the ones a `purpose:` row may name, so "tier
/// sharpens every horn" is written once and reaches a family nobody has made yet) and its optional shared fallback
/// family (VAS 3.2 item 3). Adding a purpose is a data row.
/// </summary>
public sealed record PurposeDecl(string Id, string Definition, IReadOnlyDictionary<string, InterfaceParam> Interface, string? Fallback);

/// <summary>One interface parameter of a purpose: a name, a unit, a kind and what it means. Every family of the
/// purpose maps it to one of its own parameters with the same kind.</summary>
public sealed record InterfaceParam(string Name, ParamUnit Unit, ParamKind Kind, string Meaning);

/// <summary>How a family realises one interface parameter: one of its own parameters, or that parameter's
/// reciprocal (`{"param": "taper", "invert": true}`: VAS 3.3's example "tipSharpness": "1 / taper"). Through an
/// inverted mapping a multiplier k reaches the parameter as 1/k and a floor becomes a cap; an add or a toward has no
/// exact image there, so it is refused for that component with a notice, never applied approximately.</summary>
public sealed record InterfaceMap(string Param, bool Invert);

/// <summary>The host a family needs (VAS 3.3 `consumes`, 2.4): a body role and an attachment mode for a family a
/// template places, and HOST WORDS for a family that may arrive by modifier on any template (so frost's
/// crystal.accretion lands on a wolf's dorsal, a sword's guard and tip, and a chest's collar alike).</summary>
public sealed record ConsumeDecl(string? Role, string? Attach, string? At, IReadOnlyList<string> Hosts);

/// <summary>
/// A design family as the stack sees it (VAS 3.3; FOLD_IN 3.1 DesignDecl.cs): its ID (namespaced by purpose), its
/// purpose, the substrate generator it configures, its owners (`shared`, or the templates that may use it, with
/// their descendants), the families it deliberately matches, its version and the migration maps that carry rows
/// across a version change, its parameters (each with its ONE base, VAS 4.3), how it implements its purpose's
/// interface, what host it consumes, what it publishes, and its read rung. The geometry lives engine-side; this is
/// the declaration the fold, the owner lint and the dependency index need.
/// </summary>
public sealed record DesignDecl
{
    public string Id { get; init; } = "";
    public string Purpose { get; init; } = "";
    public string Generator { get; init; } = "";
    public IReadOnlyList<string> Owners { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> SameDesignAs { get; init; } = Array.Empty<string>();
    public int Version { get; init; } = 1;
    public IReadOnlyDictionary<int, IReadOnlyDictionary<string, string?>> Migrations { get; init; } =
        new Dictionary<int, IReadOnlyDictionary<string, string?>>();
    public IReadOnlyDictionary<string, ParamDecl> Params { get; init; } = new Dictionary<string, ParamDecl>();
    public IReadOnlyDictionary<string, InterfaceMap> Implements { get; init; } = new Dictionary<string, InterfaceMap>();
    public ConsumeDecl Consumes { get; init; } = new(null, null, null, Array.Empty<string>());
    public IReadOnlyList<string> Publishes { get; init; } = Array.Empty<string>();

    /// <summary>far, mid or close (VAS 2.6). A close family's presence is flair (grade and role may move it);
    /// a far one's is structure, which tier may move only on a rung component.</summary>
    public string Read { get; init; } = "far";

    /// <summary>The file (or domain loader) it came from, for the review sheet.</summary>
    public string Source { get; init; } = "";

    public const string SharedOwner = "shared";

    public bool IsShared => Owners.Contains(SharedOwner, StringComparer.Ordinal);

    /// <summary>The kind of this family's presence parameter (VAS 4.6: structure, or flair for decoration that reads
    /// close or whose purpose is ornament or flair).</summary>
    public ParamKind PresenceKind => Read == "close" || Purpose is "ornament" or "flair" ? ParamKind.Flair : ParamKind.Structure;

    public string DependencyId => Id + "@" + Version;

    private static readonly HashSet<string> FamilyKeys = new(StringComparer.Ordinal)
    {
        "purpose", "generator", "owner", "sameDesignAs", "version", "migrations", "params", "implements", "consumes",
        "publishes", "read", "why",
    };

    /// <summary>
    /// Parses and lints one family row (VAS 3.3, 3.4, 4.8). Every failure refuses THIS family alone, never its
    /// purpose or the grammar: an unknown key; an unknown purpose; no owner; a parameter that does not parse; a plan
    /// unit (L1 parameters are normalised, R3); an interface parameter left unmapped, mapped to an undeclared
    /// parameter or to one of another kind; a version above 1 without the migration map of every earlier version, or
    /// a map that names an undeclared parameter; a consumed host word outside the host vocabulary; an unknown read rung.
    /// </summary>
    public static DesignDecl? Parse(string id, JsonNode? node, string source, IReadOnlyDictionary<string, PurposeDecl> purposes,
                                    ISet<string> hosts, out string? error)
    {
        error = null;
        if (node is not JsonObject o) { error = "is not an object"; return null; }
        foreach (var (k, _) in o)
            if (!FamilyKeys.Contains(k) && !k.StartsWith('_')) { error = $"has unknown key '{k}'"; return null; }

        var purposeWord = ParamDecl.Str(o, "purpose");
        if (purposeWord is null || !purposes.TryGetValue(purposeWord, out var purpose))
        {
            error = $"names purpose '{purposeWord}', which is not in visual-designs.json purposes";
            return null;
        }

        var owners = o.TryGetPropertyValue("owner", out var on) ? When.Words(on) : null;
        if (owners is null || owners.Count == 0) { error = "has no owner (`shared` or the templates that may use it)"; return null; }

        var version = 1;
        if (o.TryGetPropertyValue("version", out var vn))
        {
            var v = ParamDecl.Num(vn);
            if (v is null || v < 1 || v != Math.Floor(v.Value)) { error = "version is not a positive integer"; return null; }
            version = (int)v.Value;
        }

        var ps = new Dictionary<string, ParamDecl>(StringComparer.Ordinal);
        if (o.TryGetPropertyValue("params", out var pn))
        {
            if (pn is not JsonObject po) { error = "params is not an object"; return null; }
            foreach (var (pname, pval) in po)
            {
                if (pname.StartsWith('_')) continue;
                var p = ParamDecl.Parse(pname, pval, out var why);
                if (p is null) { error = why; return null; }
                if (p.Unit == ParamUnit.Plan) { error = $"parameter '{pname}' uses plan units, which only a root template's skeleton may (R3, VAS 4.8)"; return null; }
                ps[pname] = p;
            }
        }

        var migrations = new Dictionary<int, IReadOnlyDictionary<string, string?>>();
        if (o.TryGetPropertyValue("migrations", out var mn))
        {
            if (mn is not JsonObject mo) { error = "migrations is not an object"; return null; }
            foreach (var (fromText, map) in mo)
            {
                if (!int.TryParse(fromText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var from)
                    || from < 1 || from >= version)
                {
                    error = $"migrations key '{fromText}' is not an earlier version";
                    return null;
                }
                if (map is not JsonObject mapo) { error = $"migrations.{fromText} is not an object"; return null; }
                var m = new Dictionary<string, string?>(StringComparer.Ordinal);
                foreach (var (oldName, newNode) in mapo)
                {
                    string? newName = null;
                    if (newNode is not null)
                    {
                        newName = newNode is JsonValue nv && nv.TryGetValue<string>(out var s) ? s : null;
                        if (newName is null || (!ps.ContainsKey(newName) && newName != ParamDecl.PresenceName))
                        {
                            error = $"migrations.{fromText}.{oldName} maps to '{newNode.ToJsonString()}', which is not a declared parameter";
                            return null;
                        }
                    }
                    m[oldName] = newName;
                }
                migrations[from] = m;
            }
        }
        for (var v = 1; v < version; v++)
            if (!migrations.ContainsKey(v))
            {
                error = $"is version {version} but ships no migration from version {v}: a family's parameters change only with the map for the rows that name them (VAS 3.4 item 4)";
                return null;
            }

        var impl = new Dictionary<string, InterfaceMap>(StringComparer.Ordinal);
        if (o.TryGetPropertyValue("implements", out var iN))
        {
            if (iN is not JsonObject io) { error = "implements is not an object"; return null; }
            foreach (var (iname, inode) in io)
            {
                if (!purpose.Interface.ContainsKey(iname)) { error = $"implements '{iname}', which is not an interface parameter of '{purpose.Id}'"; return null; }
                InterfaceMap? map = inode switch
                {
                    JsonValue jv when jv.TryGetValue<string>(out var s) => new InterfaceMap(s, false),
                    JsonObject jo when ParamDecl.Str(jo, "param") is { } s2 && jo.Count <= 2
                                       && (jo.Count == 1 || jo.ContainsKey("invert")) => new InterfaceMap(s2, ParamDecl.Bool(jo, "invert")),
                    _ => null,
                };
                if (map is null) { error = $"implements.{iname} is neither a parameter name nor {{\"param\", \"invert\"}}"; return null; }
                if (!ps.TryGetValue(map.Param, out var target)) { error = $"implements.{iname} maps to '{map.Param}', which the family does not declare"; return null; }
                if (target.Kind != purpose.Interface[iname].Kind)
                {
                    error = $"implements.{iname} maps a {ParamDecl.Word(purpose.Interface[iname].Kind)} interface parameter to '{map.Param}', a {ParamDecl.Word(target.Kind)} parameter";
                    return null;
                }
                impl[iname] = map;
            }
        }
        foreach (var iname in purpose.Interface.Keys)
            if (!impl.ContainsKey(iname))
            {
                error = $"leaves interface parameter '{iname}' of purpose '{purpose.Id}' unmapped: the family is refused alone, so a global purpose row still reaches every other {purpose.Id} family (VAS 3.3)";
                return null;
            }

        var consumes = new ConsumeDecl(null, null, null, Array.Empty<string>());
        if (o.TryGetPropertyValue("consumes", out var cn))
        {
            if (cn is not JsonObject co) { error = "consumes is not an object"; return null; }
            foreach (var (ck, _) in co)
                if (ck is not ("role" or "attach" or "at" or "hosts")) { error = $"consumes has unknown key '{ck}'"; return null; }
            var hostWords = co.TryGetPropertyValue("hosts", out var hn) ? When.Words(hn) : new List<string>();
            if (hostWords is null) { error = "consumes.hosts is not a list of host words"; return null; }
            foreach (var h in hostWords)
                if (!hosts.Contains(h)) { error = $"consumes host word '{h}', which is not in the host vocabulary (visual-designs.json hosts)"; return null; }
            var at = ParamDecl.Str(co, "at");
            if (at is not null && !ps.ContainsKey(at)) { error = $"consumes.at names '{at}', which the family does not declare"; return null; }
            consumes = new ConsumeDecl(ParamDecl.Str(co, "role"), ParamDecl.Str(co, "attach"), at, hostWords);
        }

        var read = ParamDecl.Str(o, "read") ?? "far";
        if (read is not ("far" or "mid" or "close")) { error = $"read '{read}' is not far, mid or close"; return null; }

        return new DesignDecl
        {
            Id = id,
            Purpose = purpose.Id,
            Generator = ParamDecl.Str(o, "generator") ?? "",
            Owners = owners,
            SameDesignAs = o.TryGetPropertyValue("sameDesignAs", out var sn) ? When.Words(sn) ?? new List<string>() : new List<string>(),
            Version = version,
            Migrations = migrations,
            Params = ps,
            Implements = impl,
            Consumes = consumes,
            Publishes = o.TryGetPropertyValue("publishes", out var pubn) ? When.Words(pubn) ?? new List<string>() : new List<string>(),
            Read = read,
            Source = source,
        };
    }

    /// <summary>
    /// The duplicate lint (VAS 3.4 item 2), a REVIEW warning and never an error: two families with one generator, the
    /// same parameter names and every base within 2% of each other, and no sameDesignAs between them, are possibly one
    /// design. "Share it or say why not."
    /// </summary>
    public static bool PossibleDuplicate(DesignDecl a, DesignDecl b)
    {
        if (a.Id == b.Id || a.Generator.Length == 0 || a.Generator != b.Generator) return false;
        if (a.SameDesignAs.Contains(b.Id) || b.SameDesignAs.Contains(a.Id)) return false;
        if (!a.Params.Keys.OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(b.Params.Keys.OrderBy(k => k, StringComparer.Ordinal))) return false;
        foreach (var (name, pa) in a.Params)
        {
            var pb = b.Params[name];
            if (pa.Base is null != pb.Base is null) return false;
            if (pa.Base is { } x && pb.Base is { } y && Math.Abs(x - y) > 0.02 * Math.Max(Math.Abs(x), Math.Abs(y))) return false;
        }
        return true;
    }
}
