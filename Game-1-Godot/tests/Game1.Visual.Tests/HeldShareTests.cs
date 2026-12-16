using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// PLAN row H5, "the held share of finish", its three done-when clauses:
/// <list type="number">
/// <item>"the body and held outputs are byte-equal with no chamfer row" (<see cref="TheHeldAndSlabBytesLine"/>, the slab
///   emits pinned against the run before the row's edits, the held keys printed for the gate's line-for-line diff;
///   <see cref="NoShippedSlabNamesAProfile"/>, the T16 pin; <see cref="AFinishThatGivesNoShareMovesNoByte"/>);</item>
/// <item>"a chamfer row gives a flat, bright facet": a slab ROW that says <c>"profile": "chamfer"</c>, parsed by the body
///   loader (<see cref="TheProfileIsAClosedWordOfTheSlabRow"/>), is flat (<see cref="AChamferIsFlatFacets"/>, and under a
///   taper <see cref="AChamferIsFlatFacetsUnderATaper"/>) and bright (<see cref="AChamferFacetCatchesTheLightWhole"/>);</item>
/// <item>"the T4 blade's F0 carries the film at every level" (<see cref="TheT4BladesF0CarriesTheFilmAtEveryLevel"/>), and a
///   finish that binds only FAMILIES is baked where the role gives no slot, so MaterialShare drops nothing the shader drew
///   (<see cref="AFamilyBoundFinishIsBakedWhereTheRoleGivesNoSlot"/>).</item>
/// </list>
/// Mutations that turn this file red (records of S2.H5 and S2.H5-fix): the chamfer's offset normalized like the round one
/// (AChamferIsFlatFacets, AChamferFacetCatchesTheLightWhole); the film step left out of BakeShare
/// (TheT4BladesF0CarriesTheFilmAtEveryLevel); FL: the lift's move toward f0 left out of MetalLift (the formula check
/// and the toward-f0 hue gates of TheT4BladesF0CarriesTheFilmAtEveryLevel and AFamilyBoundFinishIsBakedWhereTheRoleGivesNoSlot); a slab with no profile baked as a chamfer (TheHeldAndSlabBytesLine's
/// pinned slab lines); the profile word dropped by the parser (TheProfileIsAClosedWordOfTheSlabRow and the flat and bright
/// cases); the family fallback left out of ShareSlotOf (AFamilyBoundFinishIsBakedWhereTheRoleGivesNoSlot).
///
/// The bytes that must NOT move. A held item's four levels and a set of slab
/// emits are hashed and printed as <c>[h5bytes]</c> lines, so one run before the row's edits and one after compare line
/// for line (the row's first done-when clause: "the body and held outputs are byte-equal with no chamfer row"). The
/// held keys are sword_1h's three shipped items plus the longsword at T1-T4 (the heaviest keys: the crease, the bevel
/// cut and the T4 ornament at V); the slabs cover the rolled, the hard and the tapered box, each with and without the
/// crease switch and at LOD1's ring scale, which are every branch the slab emitter has.
/// </summary>
public sealed class HeldShareTests(ITestOutputHelper output)
{
    private static readonly IReadOnlyDictionary<string, BodyGeometry.BoneSpline> NoBones =
        new Dictionary<string, BodyGeometry.BoneSpline>(StringComparer.Ordinal);

    /// <summary>The slab fixtures: (name, json, crease switch, ring scale).</summary>
    internal static readonly (string Name, string Json, float? Crease, float RingScale)[] Slabs =
    [
        ("rolled", SlabJson(0.02f, 0f), null, 1f),
        ("rolled.crease", SlabJson(0.02f, 0f), 35f, 1f),
        ("hard.crease", SlabJson(0f, 0f), 35f, 1f),
        ("taper", SlabJson(0.015f, 0.3f), null, 1f),
        ("taper.crease", SlabJson(0.015f, 0.3f), 35f, 1f),
        ("rolled.lod1", SlabJson(0.02f, 0f), null, 0.6f),
    ];

    /// <summary>A slab row as a piece's part list writes it; <paramref name="profile"/> is its <c>"profile"</c> word, the key
    /// absent when null.</summary>
    internal static string SlabJson(float bevel, float taper, string? profile = null)
        => "{\"id\":\"plate\",\"kind\":\"slab\",\"swatch\":\"body\",\"rides\":\"root\",\"fuse\":\"detail\",\"center\":[0,0,0],"
           + "\"half\":[0.1,0.05,0.08],\"bevel\":" + bevel.ToString(System.Globalization.CultureInfo.InvariantCulture)
           + ",\"taper\":" + taper.ToString(System.Globalization.CultureInfo.InvariantCulture)
           + (profile is null ? "" : ",\"profile\":\"" + profile + "\"") + "}";

    /// <summary>The <c>[h5bytes]</c> slab lines of the run BEFORE row H5's edits (S2.H5's h5bytes.before.txt), in
    /// <see cref="Slabs"/> order: a slab that names no profile is today's mesh byte for byte. Pinned here because the slab
    /// emitter is this row's code and nothing else moves them; the held keys' lines are a function of the weapon data
    /// other rows own (a new held row legitimately moves them), so they are printed for the gate's diff against the
    /// same baseline instead of being pinned in the suite.</summary>
    internal static readonly string[] SlabGolden =
    [
        "[h5bytes] slab rolled verts=488 e61de1c40abfa791",
        "[h5bytes] slab rolled.crease verts=1016 eb5365f0b4b5092f",
        "[h5bytes] slab hard.crease verts=600 b5444491b72978da",
        "[h5bytes] slab taper verts=488 857c1ee69a02d993",
        "[h5bytes] slab taper.crease verts=1101 170368df258068a5",
        "[h5bytes] slab rolled.lod1 verts=152 3a8ca8fccac37d4f",
    ];

    internal static BodyGeometry.EmitSwitches Switches(float? crease) => BodyGeometry.EmitSwitches.Default with { CreaseDeg = crease };

    /// <summary>FNV-1a over a part mesh's positions, normals, locals and indices (its whole emitted state).</summary>
    internal static ulong MeshBytes(BodyGeometry.PartMesh m)
    {
        var h = 14695981039346656037UL;
        void Add(ReadOnlySpan<byte> b) { foreach (var x in b) { h ^= x; h *= 1099511628211UL; } }
        void F(float[] f) => Add(System.Runtime.InteropServices.MemoryMarshal.AsBytes(f.AsSpan()));
        F(m.Positions.SelectMany(q => new[] { q.X, q.Y, q.Z }).ToArray());
        F(m.Normals.SelectMany(q => new[] { q.X, q.Y, q.Z }).ToArray());
        foreach (var l in m.Locals) Add(System.Text.Encoding.UTF8.GetBytes(l.ToString()));
        Add(System.Runtime.InteropServices.MemoryMarshal.AsBytes(m.Indices.ToArray().AsSpan()));
        return h;
    }

    internal static IEnumerable<HeldKey> ByteKeys()
        => HeldBuildKit.Shipped.Select(s => s.Key).Concat(Enumerable.Range(1, 4).Select(t => HeldBuildKit.Key("longsword", t))).Distinct();

    [Fact]
    public void TheHeldAndSlabBytesLine()
    {
        var lines = new List<string>();
        foreach (var k in ByteKeys())
        {
            var m = HeldBuildKit.Build(k);
            var (v, _) = HeldBuildKit.BuildV(k);
            foreach (var (name, a) in new[] { ("LOD0", m.Lod0), ("LOD1", m.Lod1), ("LOD2", m.Lod2), ("V", v) })
                lines.Add(FormattableString.Invariant($"[h5bytes] held {k.Form} T{k.Tier} {k.Material} s{k.Style} {name} verts={a.Core.Positions.Length} {HeldChecks.Bytes(a):x16}"));
        }
        var slabs = new List<string>();
        foreach (var (name, json, crease, scale) in Slabs)
        {
            var mesh = BodyGeometry.Bake(ToyBodies.Part(json), NoBones, 0.02f, true).Emit(0.02f, 7, 22, scale, Switches(crease));
            slabs.Add(FormattableString.Invariant($"[h5bytes] slab {name} verts={mesh.Positions.Count} {MeshBytes(mesh):x16}"));
        }
        foreach (var l in lines.Concat(slabs)) output.WriteLine(l);
        Assert.Equal(ByteKeys().Count() * 4, lines.Count);
        Assert.Equal(SlabGolden, slabs);
    }

    /// <summary>T16 for the profile: no shipped body names one, so every enemy, people and held part's canonical object,
    /// and so every recipe text and hash, is what it was (the profile is a key only when set).</summary>
    [Fact]
    public void NoShippedSlabNamesAProfile()
    {
        static void None(string what, IEnumerable<PartDef> parts, string text)
        {
            Assert.All(parts.OfType<SlabDef>(), sl => Assert.True(sl.Profile is null, $"{what}: slab '{sl.Id}' names profile '{sl.Profile}'"));
            Assert.DoesNotContain("Profile:", text);
        }
        var (enemies, people, held, slabs) = (0, 0, 0, 0);
        foreach (var (id, def) in ToyBodies.EveryBody())
        {
            var r = BodyResolver.Resolve(def, ToyBodies.Cfg, Env.Rows);
            None(id, r.Parts, r.CanonicalText());
            Assert.Equal(BodyRecipe.Fnv1a64(r.CanonicalText()), r.Hash);
            slabs += r.Parts.OfType<SlabDef>().Count();
            enemies++;
        }
        foreach (var build in PeopleKit.Builds)
            foreach (var head in PeopleKit.Heads)
            {
                var r = PeopleShipped.Kit.Value.BaseRecipe(build, head);
                None($"people {build}/{head}", r.Parts, r.CanonicalText());
                slabs += r.Parts.OfType<SlabDef>().Count();
                people++;
            }
        foreach (var k in ByteKeys())
        {
            var spec = HeldBuildKit.Compose(k);
            var plan = HeldBuilder.Plan.Of(spec, spec.Parts, "", HeldBuildKit.Cfg, HeldBuildKit.Palette, HeldBuildKit.Muted, new List<string>(), HeldBuildKit.Details, HeldBuildKit.Weapons);
            None($"held {k.Form} T{k.Tier}", plan.Defs, string.Concat(plan.Defs.Select(PartText)));
            slabs += plan.Defs.OfType<SlabDef>().Count();
            held++;
        }
        output.WriteLine(FormattableString.Invariant($"[h5t16] {enemies} enemy bodies, {people} people base recipes, {held} held plans: {slabs} slabs, none names a profile, no 'Profile:' in any text"));
        Assert.True(enemies >= 35, $"bodies-all's W0 count is 35; only {enemies} enumerated");
        Assert.True(slabs > 0, "no slab was enumerated: the pin would hold vacuously");
    }

    /// <summary>A part's canonical text, as a one-part recipe writes it (the recipe text is what the mesh caches and the
    /// recipe hash key on, so a part that writes the same object here keeps every key).</summary>
    private static string PartText(PartDef p) => new BodyRecipe { Parts = [p] }.CanonicalText();

    /// <summary>The profile is a closed word of the slab row: "chamfer" is the chamfer (a key of the part's canonical
    /// object, so another recipe hash); "round", the default spelled out, is the same part as no key; any other word is a
    /// load error, never a silent rounded box.</summary>
    [Fact]
    public void TheProfileIsAClosedWordOfTheSlabRow()
    {
        var none = (SlabDef)ToyBodies.Part(SlabJson(Bevel, 0f));
        var round = (SlabDef)ToyBodies.Part(SlabJson(Bevel, 0f, "round"));
        var chamfer = (SlabDef)ToyBodies.Part(SlabJson(Bevel, 0f, "chamfer"));
        Assert.Null(none.Profile);
        Assert.Null(round.Profile);
        Assert.Equal("chamfer", chamfer.Profile);
        Assert.Equal(PartText(none), PartText(round));
        Assert.Contains("Profile:\"chamfer\"", PartText(chamfer));
        Assert.NotEqual(BodyRecipe.Fnv1a64(PartText(none)), BodyRecipe.Fnv1a64(PartText(chamfer)));
        // The mirror and the generator's placement copy a part by `with`, which keeps the init-only field.
        Assert.Equal("chamfer", (chamfer with { Center = new Vector3(0.1f, 0f, 0f) }).Profile);
        var bad = Assert.Throws<FormatException>(() => ToyBodies.Part(SlabJson(Bevel, 0f, "bevelled")));
        Assert.Contains("'bevelled' is not one of round|chamfer", bad.Message);
        // A part built in code with an unknown word is refused at its bake, not drawn round.
        Assert.Throws<ArgumentException>(() => BodyGeometry.Bake(chamfer with { Profile = "bevelled" }, NoBones, 0.02f, true));
        output.WriteLine($"[h5row] none == round: {PartText(none) == PartText(round)}; chamfer text carries Profile:\"chamfer\"; 'bevelled' refused: {bad.Message}");
    }

    // ---- the finish that gives no share -------------------------------------------------------------------------

    /// <summary>The default role words with no slot, then the given extra roles: a role table Validate accepts.</summary>
    internal static List<SurfaceRole> RolesWith(params SurfaceRole[] extra)
        => LookFinish.DefaultRoleWords.Select(w => new SurfaceRole(w, 0f, 0f, 0f, 0)).Concat(extra).ToList();

    [Fact]
    public void AFinishThatGivesNoShareMovesNoByte()
    {
        var key = HeldBuildKit.Key("longsword", 4);
        var spec = HeldBuildKit.Compose(key);
        var slot = new FinishSlot { MetalLift = 2f, FilmR = 0.1f, FilmG = 0.2f, FilmB = 0.9f, Film = 0.5f };
        var finishes = new (string Name, LookFinish? F)[]
        {
            ("null", null),
            ("identity", LookFinish.Identity),
            // A role no held surface of the longsword resolves to (a brocade figure), and the field bound to slot 0.
            ("no held role", LookFinish.Identity with { Roles = RolesWith(new SurfaceRole("brocade.figure", 0.5f, 0.1f, 0.1f, 1)), Slots = [FinishSlot.Identity, slot] }),
            ("field at slot 0", LookFinish.Identity with { Roles = RolesWith(new SurfaceRole("field", 0.5f, 0.5f, 0.5f, 0)), Slots = [FinishSlot.Identity, slot] }),
        };
        ulong[]? want = null;
        foreach (var (name, f) in finishes)
        {
            f?.Validate();
            var m = HeldBuilder.Build(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted, f);
            var v = HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted, f);
            var got = new[] { HeldChecks.Bytes(m.Lod0), HeldChecks.Bytes(m.Lod1), HeldChecks.Bytes(m.Lod2), HeldChecks.Bytes(v) };
            var text = HeldBuilder.ShareText(spec, HeldBuildKit.Palette, f);
            output.WriteLine(FormattableString.Invariant($"[h5share] {name}: {string.Join(" ", got.Select(x => x.ToString("x16")))} text '{text}'"));
            Assert.Equal("", text);
            if (want is null) want = got; else Assert.Equal(want, got);
        }
        // The shipped build of the key (the cached one every other held test reads) is the same bytes.
        Assert.Equal(want![0], HeldChecks.Bytes(HeldBuildKit.Build(key).Lod0));
    }

    // ---- the chamfer -----------------------------------------------------------------------------------------------

    private static readonly Vector3 Half = new(0.1f, 0.05f, 0.08f);
    private const float Bevel = 0.02f;

    /// <summary>A slab ROW (parsed by the body loader, so the profile arrives as data) baked and emitted at a held
    /// level's cell.</summary>
    private static BodyGeometry.PartMesh EmitSlab(string? profile, float? crease, float taper = 0f)
        => BodyGeometry.Bake(ToyBodies.Part(SlabJson(Bevel, taper, profile)), NoBones, 0.02f, true).Emit(0.02f, 7, 22, 1f, Switches(crease));

    /// <summary>The chamfered box's planes in the first octant's folded coordinates (normal, offset): the 3 faces, the 3
    /// edge facets and the corner triangle, which the 26 planes fold to.</summary>
    private static IEnumerable<(Vector3 N, float O)> ChamferPlanes()
    {
        var (hx, hy, hz, b) = (Half.X, Half.Y, Half.Z, Bevel);
        var s2 = MathF.Sqrt(2f); var s3 = MathF.Sqrt(3f);
        yield return (new Vector3(1, 0, 0), hx);
        yield return (new Vector3(0, 1, 0), hy);
        yield return (new Vector3(0, 0, 1), hz);
        yield return (new Vector3(1, 1, 0) / s2, (hx + hy - b) / s2);
        yield return (new Vector3(1, 0, 1) / s2, (hx + hz - b) / s2);
        yield return (new Vector3(0, 1, 1) / s2, (hy + hz - b) / s2);
        yield return (new Vector3(1, 1, 1) / s3, (hx + hy + hz - 2 * b) / s3);
    }

    private static Vector3 Fold(Vector3 p) => new(MathF.Abs(p.X), MathF.Abs(p.Y), MathF.Abs(p.Z));
    private static Vector3 Unfold(Vector3 n, Vector3 p) => new(n.X * MathF.Sign(p.X), n.Y * MathF.Sign(p.Y), n.Z * MathF.Sign(p.Z));

    /// <summary>G2: every vertex of a chamfered slab lies on one of its planes and carries that plane's normal (a vertex
    /// on a border, split by the crease, carries one of its planes' normals per copy); the edge facet is b sqrt 2 wide.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(35f)]
    public void AChamferIsFlatFacets(float? crease)
    {
        var m = EmitSlab("chamfer", crease);
        var cosTol = MathF.Cos(0.5f * MathF.PI / 180f);
        var (offPlane, offNormal, facetVerts) = (0, 0, 0);
        var worstD = 0f; var worstA = 0f;
        var across = new List<float>();
        var inner = Half - new Vector3(Bevel, Bevel, Bevel);
        for (var v = 0; v < m.Positions.Count; v++)
        {
            var q = Fold(m.Positions[v]);
            var on = ChamferPlanes().Where(pl => MathF.Abs(pl.N.Dot(q) - pl.O) <= 1e-5f).ToList();
            worstD = MathF.Max(worstD, ChamferPlanes().Min(pl => MathF.Abs(pl.N.Dot(q) - pl.O)));
            if (on.Count == 0) { offPlane++; continue; }
            var best = on.Max(pl => Unfold(pl.N, m.Positions[v]).Dot(m.Normals[v]));
            worstA = MathF.Max(worstA, MathF.Acos(Math.Clamp(best, -1f, 1f)) * 180f / MathF.PI);
            if (best < cosTol) offNormal++;
            // The +x+y edge facet's own vertices (z inside the inner box): their offset over the inner box spans the facet.
            if (q.Z <= inner.Z + 1e-6f && q.X > inner.X - 1e-6f && q.Y > inner.Y - 1e-6f && MathF.Abs(q.X + q.Y - (Half.X + Half.Y - Bevel)) <= 1e-5f)
            {
                facetVerts++;
                across.Add(q.X - inner.X);
            }
        }
        var width = across.Count == 0 ? 0f : (across.Max() - across.Min()) * MathF.Sqrt(2f);
        output.WriteLine(FormattableString.Invariant($"[h5flat] crease {(crease is { } c ? c.ToString("0") : "none")}: {m.Positions.Count} verts, off-plane {offPlane}, off-normal {offNormal}, worst plane distance {worstD:0.########}, worst normal angle {worstA:0.###} deg; +x+y facet {facetVerts} verts, width {width:0.######} (b sqrt2 {Bevel * MathF.Sqrt(2f):0.######})"));
        Assert.Equal(0, offPlane);
        Assert.Equal(0, offNormal);
        Assert.True(facetVerts >= 3, $"the +x+y facet has {facetVerts} vertices");
        Assert.True(MathF.Abs(width - Bevel * MathF.Sqrt(2f)) <= 0.01f * Bevel * MathF.Sqrt(2f), $"facet width {width}");
    }

    /// <summary>G2 under a taper (rv-S2.H5 finding 6: a guard or a plate, the likely first rows, are often tapered), by a
    /// test that needs no plane list: every triangle is flat-shaded (its three vertex normals within 0.5 degrees of its own
    /// geometric normal), the vertices grouped by normal each lie on one plane (the spread of n.p within 1e-5), and there
    /// are exactly the chamfered box's 26 planes (6 faces, 12 edge facets, 8 corner triangles). Taper 0 is the control.</summary>
    [Theory]
    [InlineData(0.3f, null)]
    [InlineData(0.3f, 35f)]
    [InlineData(0f, null)]
    public void AChamferIsFlatFacetsUnderATaper(float taper, float? crease)
    {
        var m = EmitSlab("chamfer", crease, taper);
        var cosTol = MathF.Cos(0.5f * MathF.PI / 180f);
        var (tris, bent) = (0, 0);
        var worstTri = 0f;
        for (var t = 0; t + 2 < m.Indices.Count; t += 3)
        {
            int a = m.Indices[t], b = m.Indices[t + 1], c = m.Indices[t + 2];
            var cr = (m.Positions[b] - m.Positions[a]).Cross(m.Positions[c] - m.Positions[a]);
            if (cr.Length() * 0.5f <= 1e-12f) continue;
            var fn = cr.Normalized();
            tris++;
            foreach (var v in new[] { a, b, c })
            {
                var d = Math.Clamp(fn.Dot(m.Normals[v]), -1f, 1f);
                worstTri = MathF.Max(worstTri, MathF.Acos(d) * 180f / MathF.PI);
                if (d < cosTol) bent++;
            }
        }
        var groups = new List<(Vector3 N, float Lo, float Hi, int Count)>();
        for (var v = 0; v < m.Positions.Count; v++)
        {
            var n = m.Normals[v];
            var g = groups.FindIndex(q => q.N.Dot(n) >= cosTol);
            var o = n.Dot(m.Positions[v]);
            if (g < 0) groups.Add((n, o, o, 1));
            else
            {
                var q = groups[g];
                var on = q.N.Dot(m.Positions[v]);
                groups[g] = (q.N, MathF.Min(q.Lo, on), MathF.Max(q.Hi, on), q.Count + 1);
            }
        }
        var spread = groups.Max(q => q.Hi - q.Lo);
        output.WriteLine(FormattableString.Invariant($"[h5flat] taper {taper:0.##} crease {(crease is { } c0 ? c0.ToString("0") : "none")}: {m.Positions.Count} verts, {tris} triangles, {bent} vertex normals over 0.5 deg off their triangle (worst {worstTri:0.###} deg), {groups.Count} normal groups (gate 26), worst plane spread {spread:0.########} (gate 1e-5)"));
        Assert.Equal(0, bent);
        Assert.Equal(26, groups.Count);
        Assert.True(spread <= 1e-5f, $"a facet is not one plane: spread {spread}");
    }

    /// <summary>The share of the +x+y edge band's area (the facet, or the round profile's roll) whose interpolated normal
    /// lies within 5 degrees of the band's bisector, sampled on a barycentric grid per triangle and area-weighted.</summary>
    private static float LitShare(BodyGeometry.PartMesh m)
    {
        var inner = Half - new Vector3(Bevel, Bevel, Bevel);
        var h = new Vector3(1f, 1f, 0f).Normalized();
        var cos5 = MathF.Cos(5f * MathF.PI / 180f);
        double lit = 0, all = 0;
        const int k = 8;
        for (var t = 0; t + 2 < m.Indices.Count; t += 3)
        {
            int a = m.Indices[t], b = m.Indices[t + 1], c = m.Indices[t + 2];
            var (pa, pb, pc) = (m.Positions[a], m.Positions[b], m.Positions[c]);
            var cen = (pa + pb + pc) / 3f;
            // The band: the +x+y quadrant past the inner box in x and y, inside it in z (no corner).
            if (!(cen.X > inner.X + 1e-6f && cen.Y > inner.Y + 1e-6f && MathF.Abs(cen.Z) < inner.Z)) continue;
            var wt = (pb - pa).Cross(pc - pa).Length() * 0.5f / ((k + 1) * (k + 2) / 2);
            for (var i = 0; i <= k; i++)
                for (var j = 0; i + j <= k; j++)
                {
                    float u = (float)i / k, w = (float)j / k;
                    var n = (m.Normals[a] * (1 - u - w) + m.Normals[b] * u + m.Normals[c] * w).Normalized();
                    all += wt;
                    if (n.Dot(h) >= cos5) lit += wt;
                }
        }
        return all > 0 ? (float)(lit / all) : 0f;
    }

    /// <summary>G3: with the half vector on the facet's normal, the whole chamfer facet catches the glint (at least 0.90
    /// of the band), where a round roll lights only the strip near its bisector (at most 0.25).</summary>
    [Fact]
    public void AChamferFacetCatchesTheLightWhole()
    {
        var chamfer = LitShare(EmitSlab("chamfer", null));
        var chamferV = LitShare(EmitSlab("chamfer", 35f));
        var round = LitShare(EmitSlab(null, 35f));
        var roundLod = LitShare(EmitSlab(null, null));
        output.WriteLine(FormattableString.Invariant($"[h5bright] lit share of the +x+y edge band (N.H >= cos 5 deg): chamfer {chamfer:0.####}, chamfer crease35 {chamferV:0.####}; round crease35 {round:0.####}, round {roundLod:0.####} (gates: chamfer >= 0.90, round crease35 <= 0.25)"));
        Assert.True(chamfer >= 0.90f && chamferV >= 0.90f, $"chamfer {chamfer} / {chamferV}");
        Assert.True(round <= 0.25f, $"round {round}");
    }

    // ---- the T4 blade's F0 and film at every level ----------------------------------------------------------------

    /// <summary>The held blade's film from the SHIPPED stack rows (no number written here): one component on the field
    /// role sitting on the edge and tip hosts, as a blade does, resolved at <paramref name="tier"/> in the held domain.
    /// Returns film.strength and film.tint (degrees).</summary>
    private static (double Strength, double Tint) StackFilm(int tier, string fieldHex)
    {
        var c = ModifierCatalog.Load(Env.Root, Env.Rows);
        Assert.True(c.Errors.Count == 0, string.Join("\n", c.Errors));
        var col = LookColor.FromHex(fieldHex);
        var tpl = new TemplateDecl
        {
            Id = "h5.blade", Hosts = ["edge", "tip"],
            Components = [new ComponentDecl { Name = "blade", Swatch = "field", SwatchClass = "neutral", Hosts = ["edge", "tip"],
                                              Colour = new SwatchDecl(col.R, col.G, col.B, true, false, ["material", "element", "word", "role", "seed"]) }],
        };
        var (set, errors) = ComponentSet.Build("h5.blade", null, new Dictionary<string, TemplateDecl>(StringComparer.Ordinal) { ["h5.blade"] = tpl }, c);
        Assert.True(errors.Count == 0, string.Join("\n", errors));
        var r = Stack.Resolve(new EntityFacts { Domain = "held", Tier = tier, SeedKey = "h5" }, set, c);
        var blade = r["blade"];
        Assert.NotNull(blade);
        return (blade!.Values["film.strength"], blade.Values["film.tint"]);
    }

    private static double Lin(double u) => u <= 0.04045 ? u / 12.92 : Math.Pow((u + 0.055) / 1.055, 2.4);
    private static double LumaLin(Color c) => 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    private static double HueLab(Color c) => new LookColor(c.R, c.G, c.B).ToLch().H;
    private static double ChromaLab(Color c) => new LookColor(c.R, c.G, c.B).ToLch().C;
    private static double Arc(double a, double b) { var d = Math.Abs(a - b) % 360; return Math.Min(d, 360 - d); }
    private static string ToHex(Color c) => new LookColor(c.R, c.G, c.B).ToHex();

    /// <summary>The finish a held item's assembly would build for its blade (a fixture: its builder is W11's): the field
    /// role bound to slot 1 with the steel field's physical lift (the one rule, FinishSlot.LiftedToward: the lift and its
    /// f0 target) and, when <paramref name="film"/>, the shipped stack's film at the tier (its tint hue at full saturation,
    /// in linear light).</summary>
    private static (LookFinish Finish, HeldBuilder.HeldShare Share, double Strength, double Tint) BladeFinish(int tier, bool film)
    {
        var field = HeldBuildKit.Palette.ColourwayFor("steel")["field"];
        Assert.NotNull(field);
        var (strength, tint) = StackFilm(tier, field!.Albedo);
        var t = LookColor.FromHsv(tint, 1, 1);
        var slot = new FinishSlot
        {
            FilmR = (float)Lin(t.R), FilmG = (float)Lin(t.G), FilmB = (float)Lin(t.B),
            Film = film ? (float)strength : 0f,
        }.LiftedToward(field.Albedo, field.F0);
        Assert.True(slot.MetalLift > 0f, "the steel field has no lift: its role carries no f0");
        var al = LookColor.FromHex(field.Albedo);
        var f = LookFinish.Identity with
        {
            Roles = RolesWith(new SurfaceRole("field", (float)Lin(al.R), (float)Lin(al.G), (float)Lin(al.B), 1)),
            Slots = [FinishSlot.Identity, slot],
        };
        f.Validate();
        return (f, new HeldBuilder.HeldShare(slot.MetalLift, slot.FilmR, slot.FilmG, slot.FilmB, slot.Film) { F0R = slot.F0R, F0G = slot.F0G, F0B = slot.F0B }, strength, tint);
    }

    /// <summary>One level's reading: the identity and the share arrays agree on every byte but colour; the vertices whose
    /// colour moved; the worst deviation of their linear-luma ratio from the swatch's and of their CIELAB hue from it.</summary>
    private (int Changed, int Kept, double WorstRatio, double WorstHue) Level(string name, PeopleArrays id, PeopleArrays sh, double ratio, double hue)
    {
        Assert.Equal(id.Core.Positions, sh.Core.Positions);
        Assert.Equal(id.Core.Normals, sh.Core.Normals);
        Assert.Equal(id.Core.Custom0, sh.Core.Custom0);
        Assert.Equal(id.Core.Custom1, sh.Core.Custom1);
        Assert.Equal(id.Custom2, sh.Custom2);
        Assert.Equal(id.Custom3, sh.Custom3);
        Assert.Equal(id.Core.IndicesCcw, sh.Core.IndicesCcw);
        var (changed, kept) = (0, 0);
        double worstR = 0, worstH = 0;
        for (var v = 0; v < id.Core.Colors.Length; v++)
        {
            var (a, b) = (id.Core.Colors[v], sh.Core.Colors[v]);
            if (a == b) { kept++; continue; }
            changed++;
            Assert.Equal(a.A, b.A);
            worstR = Math.Max(worstR, Math.Abs(LumaLin(b) / Math.Max(LumaLin(a), 1e-9) / ratio - 1));
            worstH = Math.Max(worstH, Arc(HueLab(b), hue));
        }
        output.WriteLine(FormattableString.Invariant($"[h5film] {name}: changed {changed}, kept {kept}, worst luma ratio deviation {worstR:0.0000} (gate 0.02), worst hue arc {worstH:0.00} deg (gate 5)"));
        return (changed, kept, worstR, worstH);
    }

    /// <summary>G4: the T4 longsword with its blade's share (the steel F0 lift and the stack's T4 film) carries it at V,
    /// LOD0, LOD1 and LOD2 alike, on the blade's vertices only; at T1 the lift alone moves the blade's hue TOWARD steel's
    /// own f0 (FL, question 7: before FL it kept the albedo's blue at a raised value), and never past 20 degrees from it.</summary>
    [Fact]
    public void TheT4BladesF0CarriesTheFilmAtEveryLevel()
    {
        foreach (var (tier, film) in new[] { (4, true), (1, false) })
        {
            var key = HeldBuildKit.Key("longsword", tier);
            var spec = HeldBuildKit.Compose(key);
            var (finish, share, strength, tint) = BladeFinish(tier, film);
            var notices = new List<string>();
            var swId = HeldBuilder.Plan.Of(spec, spec.Parts, "", HeldBuildKit.Cfg, HeldBuildKit.Palette, HeldBuildKit.Muted, notices, HeldBuildKit.Details, HeldBuildKit.Weapons).Swatches["body"].Srgb;
            var swSh = HeldBuilder.Plan.Of(spec, spec.Parts, "", HeldBuildKit.Cfg, HeldBuildKit.Palette, HeldBuildKit.Muted, notices, HeldBuildKit.Details, HeldBuildKit.Weapons, finish).Swatches["body"].Srgb;
            var ratio = LumaLin(swSh) / LumaLin(swId);
            var hue = HueLab(swSh);
            // A FORMULA CHECK of the baked swatch (not a parity check with the shader, rv-S2.H5 finding 5): the two terms
            // F4 d and e written out again from the identity swatch (linear light, METALLIC the finish row's metal byte for
            // steel at the drawn tier; FL's lift: the gain, then the move toward f0 by k / (1 + k)), within one 8-bit
            // level per channel after the swatch's clamp. The shader applies
            // them after its family tint and cavity mix and scales them by people_detail and the film by 1 - wear, which a
            // vertex colour cannot carry (HeldBuilder's section comment). The unclamped peak is printed, because a lift and
            // a film can push a channel past 1.
            var fam = HeldBuildKit.Details.ByMaterial.TryGetValue("steel", out var fm) && fm.Length > 0 ? fm : null;
            var metal = BodyMesher.Unorm8(FinishRow.For(HeldBuildKit.Palette.Materials["steel"].Mat, tier, HeldBuildKit.Details, fam).Metal) / 255.0;
            // FL's lift written out independently of MetalLift.cs: the value gain 1 + k, then the move toward the f0 target's
            // chromaticity at the gained colour's own luminance by k / (1 + k).
            var k = share.MetalLift * metal;
            double[] lin = [Lin(swId.R) * (1 + k), Lin(swId.G) * (1 + k), Lin(swId.B) * (1 + k)];
            double[] f0 = [share.F0R, share.F0G, share.F0B];
            var gl = 0.2126 * lin[0] + 0.7152 * lin[1] + 0.0722 * lin[2];
            var fl = 0.2126 * f0[0] + 0.7152 * f0[1] + 0.0722 * f0[2];
            Assert.True(fl > 0, "the blade's share carries no f0 target");
            lin = lin.Select((x, i) => x + (gl * f0[i] / fl - x) * (k / (1 + k))).ToArray();
            var l = 0.2126 * lin[0] + 0.7152 * lin[1] + 0.0722 * lin[2];
            var tl = 0.2126 * share.FilmR + 0.7152 * share.FilmG + 0.0722 * share.FilmB;
            double[] tn = [share.FilmR / tl, share.FilmG / tl, share.FilmB / tl];
            var mirror = lin.Select((x, i) => x + (l * tn[i] - x) * share.Film).ToArray();
            static double Gam(double u) { u = Math.Clamp(u, 0, 1); return u <= 0.0031308 ? 12.92 * u : 1.055 * Math.Pow(u, 1 / 2.4) - 0.055; }
            var want = new LookColor(Gam(mirror[0]), Gam(mirror[1]), Gam(mirror[2]));
            var off = new[] { Math.Abs(want.R - swSh.R), Math.Abs(want.G - swSh.G), Math.Abs(want.B - swSh.B) }.Max() * 255;
            output.WriteLine(FormattableString.Invariant($"[h5film] T{tier}: formula check {want.ToHex()} (metallic {metal:0.###}, unclamped linear peak {mirror.Max():0.###}), baked {ToHex(swSh)}, off {off:0.##} levels (gate 1)"));
            Assert.True(off <= 1.0, $"the baked swatch is {off} levels off the two terms written out");
            output.WriteLine(FormattableString.Invariant($"[h5film] T{tier}: share {share.Text}; stack film.strength {strength:0.###} film.tint {tint:0.#}; body swatch {ToHex(swId)} -> {ToHex(swSh)}, linear luma x{ratio:0.###}, Lab hue {HueLab(swId):0.##} -> {hue:0.##}; text '{HeldBuilder.ShareText(spec, HeldBuildKit.Palette, finish)}'"));
            Assert.True(ratio > 1.5, $"the steel lift moved the swatch's luma only x{ratio}");
            if (film)
            {
                Assert.True(strength > 0, "the shipped T4 rows give the blade's edge no film");
                Assert.True(Arc(hue, HueLab(swId)) > 2.0, "the film did not move the blade's hue");
            }
            else
            {
                // FL: the lift alone moves the hue toward steel's own reflectance, never away and never past 20 degrees.
                var f0Hue = LookColor.FromHex(HeldBuildKit.Palette.Materials["steel"].F0!).ToLch().H;
                output.WriteLine(FormattableString.Invariant($"[flheld] T{tier} lift alone: Lab hue {HueLab(swId):0.##} -> {hue:0.##}, steel f0 hue {f0Hue:0.##}; C* {ChromaLab(swId):0.##} -> {ChromaLab(swSh):0.##}"));
                Assert.True(Arc(hue, f0Hue) <= Arc(HueLab(swId), f0Hue) + 0.5, $"the lift moved the hue away from steel's f0 ({Arc(HueLab(swId), f0Hue)} -> {Arc(hue, f0Hue)} deg)");
                Assert.True(Arc(hue, f0Hue) <= 20.0, $"the lifted hue is {Arc(hue, f0Hue)} deg from steel's f0");
            }
            var idM = HeldBuildKit.Build(key);
            var (idV, _) = HeldBuildKit.BuildV(key);
            var shM = HeldBuilder.Build(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted, finish);
            var shV = HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted, finish);
            foreach (var (name, a, b) in new[] { ("V", idV, shV), ("LOD0", idM.Lod0, shM.Lod0), ("LOD1", idM.Lod1, shM.Lod1), ("LOD2", idM.Lod2, shM.Lod2) })
            {
                var (changed, kept, wr, wh) = Level($"T{tier} {name}", a, b, ratio, hue);
                Assert.True(changed > 0, $"{name}: no vertex carries the share");
                Assert.True(kept > 0, $"{name}: every vertex moved (the share reached more than the blade's role)");
                Assert.True(wr <= 0.02, $"{name}: luma ratio off by {wr}");
                Assert.True(wh <= 5.0, $"{name}: hue off by {wh} deg");
            }
        }
    }

    /// <summary>
    /// G5: a finish that binds the steel field's surface FAMILY to a lifted slot, with no role table (the finish board's
    /// held finish) or with the field's role left at slot 0, bakes that slot's lift into every surface of the family at
    /// V, LOD0, LOD1 and LOD2: the slot the detail shader draws a host surface with (family_pbr.w), which MaterialShare
    /// zeroes, so the held material never loses a lift it drew before (rv-S2.H5 finding 2).
    /// </summary>
    [Theory]
    [InlineData("roles empty")]
    [InlineData("field at slot 0")]
    public void AFamilyBoundFinishIsBakedWhereTheRoleGivesNoSlot(string table)
    {
        var key = HeldBuildKit.Key("longsword", 1);
        var spec = HeldBuildKit.Compose(key);
        var field = HeldBuildKit.Palette.ColourwayFor("steel")["field"];
        Assert.NotNull(field);
        var family = HeldBuilder.FamilyOfKey("body", spec, HeldBuildKit.Palette, HeldBuildKit.Details);
        var sub = SurfaceChart.SubClassOf(family);
        Assert.True(family.Length > 0 && sub < SurfaceChart.SubClasses.Count && HeldBuildKit.Palette.Pbr.ContainsKey(family),
                    $"the blade's family '{family}' (sub-class {sub}) has no pbr row: the shader would draw it as the miss");
        var slot = new FinishSlot().LiftedToward(field!.Albedo, field.F0);
        var families = new int[LookFinish.Families];
        families[sub] = 1;
        var finish = LookFinish.Identity with
        {
            Roles = table == "roles empty" ? [] : RolesWith(new SurfaceRole("field", 0.1f, 0.1f, 0.1f, 0)),
            Slots = [FinishSlot.Identity, slot],
            FamilySlots = families,
        };
        finish.Validate();
        var notices = new List<string>();
        var plan = HeldBuilder.Plan.Of(spec, spec.Parts, "", HeldBuildKit.Cfg, HeldBuildKit.Palette, HeldBuildKit.Muted, notices, HeldBuildKit.Details, HeldBuildKit.Weapons);
        var planSh = HeldBuilder.Plan.Of(spec, spec.Parts, "", HeldBuildKit.Cfg, HeldBuildKit.Palette, HeldBuildKit.Muted, notices, HeldBuildKit.Details, HeldBuildKit.Weapons, finish);
        // The coverage the review asked for: every key whose family the shader would draw with a lift or a film is baked.
        var covered = 0;
        foreach (var k in plan.Swatches.Keys)
        {
            var fam = HeldBuilder.FamilyOfKey(k, spec, HeldBuildKit.Palette, HeldBuildKit.Details);
            if (fam.Length == 0 || !HeldBuildKit.Palette.Pbr.ContainsKey(fam) || SurfaceChart.SubClassOf(fam) >= SurfaceChart.SubClasses.Count) continue;
            var s = finish.Slots[finish.FamilySlots[SurfaceChart.SubClassOf(fam)]];
            if (s.MetalLift <= 0f && s.Film <= 0f) continue;
            Assert.True(HeldBuilder.ShareSlotOf(k, spec, HeldBuildKit.Palette, finish, HeldBuildKit.Details) > 0, $"key '{k}' (family '{fam}') draws a lifted slot in the shader but bakes none");
            covered++;
        }
        var swId = plan.Swatches["body"].Srgb;
        var swSh = planSh.Swatches["body"].Srgb;
        var mat = HeldBuildKit.Palette.Materials["steel"];
        var fm = HeldBuildKit.Details.ByMaterial.TryGetValue("steel", out var f0) && f0.Length > 0 ? f0 : null;
        var metal = BodyMesher.Unorm8(FinishRow.For(mat.Mat, HeldBuilder.DrawnTier(key), HeldBuildKit.Details, fm).Metal) / 255f;
        var want = HeldBuilder.BakeShare(ToHex(swId), new HeldBuilder.HeldShare(slot.MetalLift, 0f, 0f, 0f, 0f) { F0R = slot.F0R, F0G = slot.F0G, F0B = slot.F0B }, metal);
        output.WriteLine(FormattableString.Invariant($"[h5family] {table}: family '{family}' (sub-class {sub}) on slot 1, lift {slot.MetalLift:0.###} x metallic {metal:0.###}; {covered} keys covered; body {ToHex(swId)} -> {ToHex(swSh)} (want {want}); text '{HeldBuilder.ShareText(spec, HeldBuildKit.Palette, finish, HeldBuildKit.Details)}'"));
        Assert.Equal(want, ToHex(swSh));
        Assert.NotEqual(ToHex(swId), ToHex(swSh));
        var idM = HeldBuildKit.Build(key);
        var (idV, _) = HeldBuildKit.BuildV(key);
        var shM = HeldBuilder.Build(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted, finish);
        var shV = HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted, finish);
        var f0Hue = LookColor.FromHex(mat.F0!).ToLch().H;
        foreach (var (name, a, b) in new[] { ("V", idV, shV), ("LOD0", idM.Lod0, shM.Lod0), ("LOD1", idM.Lod1, shM.Lod1), ("LOD2", idM.Lod2, shM.Lod2) })
        {
            Assert.Equal(a.Core.Positions, b.Core.Positions);
            Assert.Equal(a.Core.Normals, b.Core.Normals);
            var (changed, kept, dim) = (0, 0, 0);
            double worstHue = 0;
            for (var v = 0; v < a.Core.Colors.Length; v++)
            {
                var (ca, cb) = (a.Core.Colors[v], b.Core.Colors[v]);
                if (ca == cb) { kept++; continue; }
                changed++;
                if (LumaLin(cb) <= LumaLin(ca)) dim++;
                // FL: the lift moves a hue TOWARD the slot's f0, never away by more than TheT4BladesF0CarriesTheFilmAtEveryLevel's
                // own per-vertex gate (wh <= 5.0, the same measurement over the same V/LOD0-2 levels): the family path covers the
                // WHOLE "metal" family (blade, guard, pommel, rivets), whose per-surface METALLIC varies more than the single
                // blade-edge ROLE that test reads, and V additionally carries the crease (cavity) darkening, which is a uniform
                // linear scale downstream of the bake and so is not hue-neutral in CIELAB's non-linear f() near a low-chroma
                // lifted colour (a measured fixture, not a flaw in the lift: the lift itself is proved hue-correct, within 20
                // degrees, by Core's MetalLiftTests law, run on the un-darkened swatch). A lifted colour under C* 1 reads
                // neutral and its hue angle is noise, so it is not judged.
                if (ChromaLab(cb) >= 1.0) worstHue = Math.Max(worstHue, Arc(HueLab(cb), f0Hue) - Arc(HueLab(ca), f0Hue));
            }
            output.WriteLine(FormattableString.Invariant($"[h5family] {table} {name}: changed {changed}, kept {kept}, not brighter {dim} (gate 0), worst move away from the f0 hue {worstHue:0.00} deg (gate 5.0)"));
            Assert.True(changed > 0, $"{name}: no vertex carries the family's lift");
            Assert.True(kept > 0, $"{name}: every vertex moved");
            Assert.Equal(0, dim);
            Assert.True(worstHue <= 5.0, $"{name}: the lift moved a hue {worstHue} deg away from steel's f0");
        }
    }
}
