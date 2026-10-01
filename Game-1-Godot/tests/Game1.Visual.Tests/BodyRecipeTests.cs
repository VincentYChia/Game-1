using System.Globalization;
using System.Reflection;
using Game1.Godot;
using Godot;
using Xunit;
using static Game1.Godot.BodyConfig;

namespace Game1.Visual.Tests;

/// <summary>
/// THE RECIPE HASH, HELD TO A TEXT WRITTEN BY HAND.
///
/// A recipe's hash keys the disk cache (W6b), flags MULTI-RECIPE in BODY_DUMP and pins the resolver's
/// fixtures, so a canonical writer that drifted - a key order, a float format, a field quietly left out -
/// would change every hash while every test that recomputed the expectation with the same writer stayed
/// green. So the golden below was written by hand from the format rules (scratchpad golden.py) and hashed by
/// an independent FNV-1a 64 that first passes the published test vectors. Nothing here derives an expected
/// value from BodyRecipe.
/// </summary>
public class BodyRecipeTests
{
    /// <summary>The canonical text of <see cref="Golden"/> at mesher version 1, written by hand.</summary>
    private const string GoldenText =
        "{Archetype:\"q\\\"b\\\\s\",BodySwatch:\"stone\",Bones:[{Ctrl:[[0,0.4,0],[0,0.52,0]],Foot:null," +
        "Frame:Sagittal,Id:\"spine\",Joints:[0],Limits:null,Module:null,Parent:null,ParentJoint:0,RmfRef:[1," +
        "0,0],Role:Spine,ScaleLen:1},{Ctrl:[[0,0.4,0.1],[0.1,0.035,0.17]],Foot:[0.035,0,0.17],Frame:Rmf," +
        "Id:\"leg.R\",Joints:[0,1],Limits:[{Cone:70,HingeAxis:null,HingeHi:0,HingeLo:0,Twist:20},{Cone:0," +
        "HingeAxis:[0,0,-1],HingeHi:40,HingeLo:0,Twist:0}],Module:\"feet.heavy\",Parent:\"spine\",ParentJoint:0," +
        "RmfRef:[0,1,0],Role:Leg,ScaleLen:1.25}],Category:\"construct\",Death:Crumble,EnemyId:\"golden_probe\"," +
        "Gait:{Duty:0.65,Kind:Biped,Lift:0.05,Phases:{\"leg.L\":0,\"leg.R\":0.5},Stride:0.3,TrotDuty:0," +
        "TrotPhases:{},TrotStride:0},GeneratorKinds:{\"cloudA\":Radial,\"gen.R\":Clump}," +
        "HurtboxRadius:0.96,Idle:CorePulse,IsMiss:false,JoinGroups:[{K:0.05," +
        "Name:\"cloud\",Parts:[\"cloudA.0\",\"cloudA.1\"]}],Palette:{\"role:eye\":{Back:0,Emit:1,Key:\"role:eye\"," +
        "Mat:Gloss,Metal:0,Rough:0.3,Spec:0.55,Srgb:[1,0.89412,0.35294,1]},\"stone\":{Back:0,Emit:0," +
        "Key:\"stone\",Mat:Matte,Metal:0,Rough:0.86,Spec:0.2,Srgb:[0.5,0.25,0.12346,1]}},Parts:[{Bone:\"spine\"," +
        "CapEnd:Point,CapStart:Round,Ctrl:[],Flare:0,Frame:Sagittal,Fuse:Auto,Group:\"\",Id:\"torso\"," +
        "JoinK:0,JoinPart:null,KeepLod2:false,Kind:Loft,Module:null,Op:Union,PieceHash:0.12346,Prof:[{A:0.14," +
        "B:0.15,S:0},{A:0.135,B:0.145,S:1}],Ref:[1,0,0],Regions:[{Count:0,Duty:0,Freq:0,Kind:Set,Soft:0," +
        "Stops:null,Swatch:\"light\",When:{AbsZ:null,Axis:null,CosTheta:null,LocalRadialYZ:null,LocalX:null," +
        "LocalY:null,LocalZ:[-0.12,0.12],Ny:null,PartGlob:null,Range:null,S:[0.62,1],V:null,Y:null}," +
        "Width:0}],Rides:null,Sag:[{Off:-0.03,S:0.8}],Skirt:false,SuperN:2,Swatch:\"stone\",Sway:0,T0:0," +
        "T1:1},{Bone:null,Center:[0.236,0.655,0],E:2.6,Fuse:Detail,Group:\"\",Id:\"eye\",JoinK:0.03," +
        "JoinPart:\"torso\",KeepLod2:true,Kind:Blob,Module:\"core.eye\",Op:Union,PieceHash:0.5,Radii:[0.02," +
        "0.066,0.066],Regions:[{Count:0,Duty:0,Freq:0,Kind:Gradient,Soft:0,Stops:[[0.1,\"stone\"],[0.9," +
        "\"light\"]],Swatch:\"\",When:{AbsZ:null,Axis:\"y\",CosTheta:null,LocalRadialYZ:null,LocalX:null," +
        "LocalY:null,LocalZ:null,Ny:null,PartGlob:null,Range:null,S:null,V:null,Y:null},Width:0}],Rides:\"spine.0\"," +
        "Rot:[0,0.70711,0,0.70711],Skirt:false,Swatch:\"role:eye\",Sway:0.5},{Bevel:0.025,Bone:null," +
        "Center:[0.01,0.385,0],Fuse:Mass,Group:\"\",Half:[0.12,0.085,0.185],Id:\"skirt\",JoinK:0.02," +
        "JoinPart:\"torso\",KeepLod2:false,Kind:Slab,Module:null,Op:Subtract,PieceHash:0.25,Regions:[{Count:7," +
        "Duty:0.15,Freq:0,Kind:Band,Soft:0,Stops:null,Swatch:\"light\",When:{AbsZ:null,Axis:\"lx\",CosTheta:null," +
        "LocalRadialYZ:null,LocalX:null,LocalY:null,LocalZ:null,Ny:null,PartGlob:null,Range:[-1,1],S:null," +
        "V:null,Y:null},Width:0}],Rides:\"spine.0\",Rot:[0,0,0,1],Skirt:true,Swatch:\"stone\",Sway:0," +
        "Taper:-0.22},{Bone:null,Center:[0.085,0.25,0.15],Fuse:Detail,Group:\"gen.R\",HalfDepth:0.024," +
        "Id:\"knee.R\",Jitter:0.2,JoinK:0,JoinPart:null,KeepLod2:false,Kind:Facet,Module:null,Op:Union," +
        "PieceHash:0.75,Radius:0.09,Regions:[{Count:0,Duty:0,Freq:9,Kind:Crack,Soft:0,Stops:null,Swatch:\"joint\"," +
        "When:{AbsZ:null,Axis:null,CosTheta:null,LocalRadialYZ:null,LocalX:null,LocalY:null,LocalZ:null," +
        "Ny:null,PartGlob:null,Range:null,S:null,V:null,Y:null},Width:0.012}],Rides:\"leg.R.1\",Rot:[0," +
        "0,-0.70711,0.70711],Sides:6,Skirt:false,Swatch:\"light\",Sway:0,TipBottom:0,TipTop:0.07},{Bone:null," +
        "Fuse:Detail,Group:\"\",Id:\"wing.R\",JoinK:0,JoinPart:null,KeepLod2:true,Kind:Membrane,Module:\"wings.membrane\"," +
        "Op:Union,PieceHash:1,Regions:[],Rides:\"wing.R.0\",Sag:0,ScallopCount:4,ScallopDepth:0.03,Skirt:false," +
        "Spars:[[[0.1,0.58,0.08],[0,0.78,0.2]],[[0,0.78,0.2],[-0.2,0.9,0.34]]],Swatch:\"role:accent\"," +
        "Sway:0,Thickness:0.008}],Plan:\"biped\",Rim:0.3,Sockets:[{Joint:\"root\",RestPoint:[0,0,0]," +
        "Socket:Base},{Joint:\"spine.0\",RestPoint:[0.26,0.655,0],Socket:Maw}],Stance:\"heavy\\u0009\"," +
        "Symmetric:true,Tier:3,TierGlow:0,Unit:2.04,Units:\"H\",VisualSize:2.4}|MesherVersion=1";

    /// <summary>FNV-1a 64 over the UTF-16 units of <see cref="GoldenText"/>, computed outside C# (golden.py,
    /// then the W1.0 review's oracle.py, which re-derived the old hash before inserting GeneratorKinds).</summary>
    private const ulong GoldenHash = 0xCB28EB2FE9142BC6UL;

    /// <summary>
    /// The canonical text of <c>new BodyRecipe()</c>, typed by hand from spec 2.2's field list with every field
    /// at its initializer, keys sorted by an independent ordinal sort (oracle.py). It pins the defaults the
    /// writers build on - above all Rim NaN, "no row set a rim" - and the empty forms of every container.
    /// </summary>
    private const string DefaultText =
        "{Archetype:\"\",BodySwatch:\"\",Bones:[],Category:\"\",Death:ToppleSide,EnemyId:\"\",Gait:{Duty:0,Kind:None," +
        "Lift:0,Phases:{},Stride:0,TrotDuty:0,TrotPhases:{},TrotStride:0},GeneratorKinds:{},HurtboxRadius:0," +
        "Idle:Breathe,IsMiss:false,JoinGroups:[],Palette:{},Parts:[],Plan:\"\",Rim:NaN,Sockets:[],Stance:\"\"," +
        "Symmetric:false,Tier:0,TierGlow:0,Unit:0,Units:\"BL\",VisualSize:0}|MesherVersion=1";

    /// <summary>FNV-1a 64 of <see cref="DefaultText"/>, computed by oracle.py.</summary>
    private const ulong DefaultHash = 0xB3A735E592F85CF0UL;

    // ---- the golden ----------------------------------------------------------------------------------

    [Fact]
    public void DefaultRecipeWritesTheHandWrittenText()
    {
        var r = new BodyRecipe();
        Assert.True(float.IsNaN(r.Rim), "a recipe nobody gave a rim must say so (NaN), not claim an authored rim of 0");
        Assert.Equal(DefaultText, r.CanonicalText(1));
        Assert.Equal(DefaultHash, BodyRecipe.Fnv1a64(DefaultText));
        Assert.Equal(DefaultHash, BodyRecipe.Fnv1a64(r.CanonicalText(1)));
    }

    [Fact]
    public void GoldenRecipeWritesTheHandWrittenText()
    {
        var text = Golden().CanonicalText(1);
        if (text != GoldenText)
        {
            var at = 0;
            while (at < Math.Min(text.Length, GoldenText.Length) && text[at] == GoldenText[at]) at++;
            Assert.Fail($"canonical text differs from the golden at char {at}:\n  got  ...{Slice(text, at)}\n  want ...{Slice(GoldenText, at)}");
        }
    }

    [Fact]
    public void GoldenHashIsFnv1a64OverTheText()
    {
        Assert.Equal(GoldenHash, BodyRecipe.Fnv1a64(GoldenText));
        Assert.Equal(GoldenHash, BodyRecipe.Fnv1a64(Golden().CanonicalText(1)));
    }

    [Fact]
    public void Fnv1a64MatchesThePublishedVectorsAndHashesUtf16Units()
    {
        // Landon Curt Noll's FNV-1a 64 test vectors; ASCII text has the same UTF-16 units as bytes.
        Assert.Equal(0xcbf29ce484222325UL, BodyRecipe.Fnv1a64(""));
        Assert.Equal(0xaf63dc4c8601ec8cUL, BodyRecipe.Fnv1a64("a"));
        Assert.Equal(0x85944171f73967e8UL, BodyRecipe.Fnv1a64("foobar"));
        // Beyond ASCII the spec's choice shows: whole 16-bit units, not UTF-8 bytes. The surrogate pair's
        // UTF-8 FNV would be 0x0CF987387BFA4BB8; its two UTF-16 units give this (both from golden.py).
        Assert.Equal(0xAF64644C8602D3A4UL, BodyRecipe.Fnv1a64(new string((char)0x00E9, 1)));
        Assert.Equal(0xAF45B74C85CEB3ADUL, BodyRecipe.Fnv1a64(new string((char)0x263A, 1)));
        Assert.Equal(0xE5A1AA0A23BE6DE7UL, BodyRecipe.Fnv1a64("\U0001D11E"));
    }

    [Fact]
    public void ComputeHashUsesTheShippedMesherVersion()
    {
        var r = Golden();
        Assert.EndsWith("|MesherVersion=" + BodyMesher.MesherVersion.ToString(CultureInfo.InvariantCulture), r.CanonicalText(), StringComparison.Ordinal);
        Assert.Equal(BodyRecipe.Fnv1a64(r.CanonicalText(BodyMesher.MesherVersion)), r.ComputeHash());
    }

    [Fact]
    public void TheMesherVersionReachesTheHash()
    {
        var r = Golden();
        var v1 = r.CanonicalText(1);
        var v2 = r.CanonicalText(2);
        Assert.NotEqual(v1, v2);
        Assert.Equal(v1[..v1.LastIndexOf('|')], v2[..v2.LastIndexOf('|')]);
        Assert.EndsWith("|MesherVersion=2", v2, StringComparison.Ordinal);
        Assert.NotEqual(BodyRecipe.Fnv1a64(v1), BodyRecipe.Fnv1a64(v2));
    }

    // ---- keys sorted, arrays authored -----------------------------------------------------------------

    [Fact]
    public void DictionaryKeyOrderAndSocketOrderDoNotReachTheText()
    {
        var a = Golden();
        var b = Golden();
        b.Palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal)
        {
            ["role:eye"] = a.Palette["role:eye"],
            ["stone"] = a.Palette["stone"],
        };
        b.Gait = a.Gait with
        {
            Phases = new Dictionary<string, float>(StringComparer.Ordinal) { ["leg.L"] = 0f, ["leg.R"] = 0.5f },
        };
        b.Sockets = a.Sockets.Reverse().ToArray();
        b.GeneratorKinds = new Dictionary<string, BodyGenKind>(StringComparer.Ordinal)
        {
            ["cloudA"] = BodyGenKind.Radial,
            ["gen.R"] = BodyGenKind.Clump,
        };
        Assert.NotEqual(a.Palette.Keys.First(), b.Palette.Keys.First());
        Assert.NotEqual(a.Sockets[0].Socket, b.Sockets[0].Socket);
        Assert.NotEqual(a.GeneratorKinds.Keys.First(), b.GeneratorKinds.Keys.First());
        Assert.Equal(a.CanonicalText(1), b.CanonicalText(1));
    }

    [Fact]
    public void AuthoredArrayOrderReachesTheText()
    {
        var baseline = Golden().CanonicalText(1);

        var bones = Golden();
        bones.Bones = bones.Bones.Reverse().ToArray();
        Assert.NotEqual(baseline, bones.CanonicalText(1));

        var parts = Golden();
        (parts.Parts[0], parts.Parts[1]) = (parts.Parts[1], parts.Parts[0]);
        Assert.NotEqual(baseline, parts.CanonicalText(1));

        var group = Golden();
        group.JoinGroups = new[] { group.JoinGroups[0] with { Parts = group.JoinGroups[0].Parts.Reverse().ToArray() } };
        Assert.NotEqual(baseline, group.CanonicalText(1));
    }

    // ---- numbers --------------------------------------------------------------------------------------

    [Fact]
    public void FloatsAreRoundedToOneHundredThousandth()
    {
        var baseline = Golden();
        baseline.Rim = 0.3f;
        var within = Golden();
        within.Rim = 0.300003f;          // rounds to 0.30000
        var beyond = Golden();
        beyond.Rim = 0.30002f;           // rounds to 0.30002
        Assert.Contains(",Rim:0.3,", baseline.CanonicalText(1), StringComparison.Ordinal);
        Assert.Equal(baseline.CanonicalText(1), within.CanonicalText(1));
        Assert.Contains(",Rim:0.30002,", beyond.CanonicalText(1), StringComparison.Ordinal);
        Assert.NotEqual(BodyRecipe.Fnv1a64(baseline.CanonicalText(1)), BodyRecipe.Fnv1a64(beyond.CanonicalText(1)));
    }

    [Fact]
    public void NegativeZeroHashesAsZero()
    {
        // A mirrored midline value is -0: it must not hash differently from its own mirror.
        var a = Golden();
        a.TierGlow = 0f;
        var b = Golden();
        b.TierGlow = -0f;
        Assert.Equal(a.CanonicalText(1), b.CanonicalText(1));
        Assert.Contains(",TierGlow:0,", b.CanonicalText(1), StringComparison.Ordinal);
    }

    [Fact]
    public void TheTextIsTheSameInEveryCulture()
    {
        var invariant = Golden().CanonicalText(1);
        var saved = CultureInfo.CurrentCulture;
        try
        {
            // German writes 0,3 and a comma is this format's separator: a culture leak would corrupt structure.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal(invariant, Golden().CanonicalText(1));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            Assert.Equal(invariant, Golden().CanonicalText(1));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    // ---- what is hashed -------------------------------------------------------------------------------

    /// <summary>The recipe fields the canonical text covers: everything the builders read.</summary>
    private static readonly string[] Hashed =
    {
        "Archetype", "BodySwatch", "Bones", "Category", "Death", "EnemyId", "Gait", "GeneratorKinds", "HurtboxRadius",
        "Idle", "IsMiss", "JoinGroups", "Palette", "Parts", "Plan", "Rim", "Sockets", "Stance", "Symmetric", "Tier",
        "TierGlow", "Unit", "Units", "VisualSize",
    };

    /// <summary>The story of the body, which must not move its hash (see BodyRecipe.CanonicalText).</summary>
    private static readonly string[] Diagnostics =
    {
        "Route", "MissReason", "Provenance", "Notices", "Clamps", "Derivation", "Sentence", "StructureKey", "Hash",
    };

    [Fact]
    public void EveryRecipeFieldIsEitherHashedOrADeclaredDiagnostic()
    {
        var fields = typeof(BodyRecipe).GetFields(BindingFlags.Public | BindingFlags.Instance);
        var names = fields.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        var classified = Hashed.Concat(Diagnostics).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.True(names.SequenceEqual(classified),
            "a BodyRecipe field was added or renamed; classify it as hashed or diagnostic here. Fields: " + string.Join(", ", names));

        var baseline = Golden().CanonicalText(1);
        var checkedFields = 0;
        foreach (var f in fields)
        {
            var r = Golden();
            f.SetValue(r, Mutate(f.GetValue(r), f.FieldType));
            var text = r.CanonicalText(1);
            if (Hashed.Contains(f.Name)) Assert.True(text != baseline, $"changing BodyRecipe.{f.Name} did not change the canonical text");
            else Assert.True(text == baseline, $"BodyRecipe.{f.Name} is a diagnostic but changed the canonical text");
            checkedFields++;
        }
        Assert.Equal(Hashed.Length + Diagnostics.Length, checkedFields);
    }

    [Fact]
    public void EveryPositionalFieldOfEveryRecordReachesTheText()
    {
        var baseline = Golden().CanonicalText(1);
        var checkedParams = 0;

        void Check(object sample, Action<BodyRecipe, object> embed)
        {
            var t = sample.GetType();
            var ctor = t.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
            var ps = ctor.GetParameters();
            Assert.True(ps.Length > 0, $"{t.Name} has no positional parameters to probe");
            for (var i = 0; i < ps.Length; i++)
            {
                var args = ps.Select(p => t.GetProperty(p.Name!)!.GetValue(sample)).ToArray();
                args[i] = Mutate(args[i], ps[i].ParameterType);
                var r = Golden();
                embed(r, ctor.Invoke(args));
                Assert.True(r.CanonicalText(1) != baseline, $"{t.Name}.{ps[i].Name} does not reach the canonical text");
                checkedParams++;
            }
        }

        var g = Golden();
        for (var k = 0; k < g.Parts.Length; k++)
        {
            var slot = k;
            Check(g.Parts[slot], (r, x) => r.Parts[slot] = (PartDef)x);
        }
        for (var k = 0; k < g.Bones.Length; k++)
        {
            var slot = k;
            Check(g.Bones[slot], (r, x) => r.Bones[slot] = (BoneDef)x);
        }
        Check(g.Bones[1].Limits![1], (r, x) => r.Bones[1] = r.Bones[1] with { Limits = new[] { r.Bones[1].Limits![0], (JointLimit)x } });
        Check(g.Palette["stone"], (r, x) => r.Palette = new Dictionary<string, SwatchDef>(r.Palette, StringComparer.Ordinal) { ["stone"] = (SwatchDef)x });
        for (var k = 0; k < 4; k++)
        {
            var part = k;
            Check(g.Parts[part].Regions[0], (r, x) => r.Parts[part] = r.Parts[part] with { Regions = new[] { (RegionRule)x } });
        }
        Check(g.Parts[0].Regions[0].When, (r, x) => r.Parts[0] = r.Parts[0] with { Regions = new[] { r.Parts[0].Regions[0] with { When = (RegionWhen)x } } });
        var loft = (LoftDef)g.Parts[0];
        Check(loft.Prof[1], (r, x) => r.Parts[0] = ((LoftDef)r.Parts[0]) with { Prof = new[] { loft.Prof[0], (ProfileKey)x } });
        Check(loft.Sag[0], (r, x) => r.Parts[0] = ((LoftDef)r.Parts[0]) with { Sag = new[] { (SagKey)x } });
        Check(g.Sockets[0], (r, x) => r.Sockets = new[] { (SocketBinding)x, r.Sockets[1] });
        Check(g.Gait, (r, x) => r.Gait = (GaitSpec)x);
        Check(g.JoinGroups[0], (r, x) => r.JoinGroups = new[] { (JoinGroup)x });

        // 5 parts (27 + 20 + 21 + 24 + 21) + 2 bones (12 each) + limit 5 + swatch 8 + 4 rules (9 each) + when 13
        // + profile key 3 + sag key 2 + socket 3 + gait 8 + group 3.
        Assert.Equal(113 + 24 + 5 + 8 + 36 + 13 + 3 + 2 + 3 + 8 + 3, checkedParams);
    }

    // ---- helpers --------------------------------------------------------------------------------------

    private static string Slice(string s, int at) => s.Substring(Math.Max(0, at - 20), Math.Min(60, s.Length - Math.Max(0, at - 20)));

    internal static RegionWhen When((float, float)? s = null, (float, float)? localZ = null, string? axis = null, (float, float)? range = null)
        => new(null, s, null, null, null, null, localZ, null, null, null, null, axis, range);

    /// <summary>A recipe exercising every writer path: all five part kinds, all four region kinds, a hinge
    /// and a cone limit, two palette keys inserted out of order, two sockets authored out of order, a join
    /// group, a quote, a backslash and a control character, a value that rounds, and a negative zero.</summary>
    internal static BodyRecipe Golden()
    {
        var torso = new LoftDef("torso", PartKind.Loft, Fuse.Auto, PartOp.Union, null, 0f, "stone",
            new[] { new RegionRule(RegionKind.Set, "light", When(s: (0.62f, 1f), localZ: (-0.12f, 0.12f)), 0f, null, 0, 0f, 0f, 0f) },
            null, "spine", 0f, false, false, null, 0.123456f, "",
            Array.Empty<Vector3>(), 0f, 1f, FrameMode.Sagittal, new Vector3(1f, 0f, 0f),
            new[] { new ProfileKey(0f, 0.14f, 0.15f), new ProfileKey(1f, 0.135f, 0.145f) },
            new[] { new SagKey(0.8f, -0.03f) }, 2f, CapKind.Round, CapKind.Point, 0.000004f);
        var eye = new BlobDef("eye", PartKind.Blob, Fuse.Detail, PartOp.Union, "torso", 0.03f, "role:eye",
            new[] { new RegionRule(RegionKind.Gradient, "", When(axis: "y"), 0f, new[] { (0.1f, "stone"), (0.9f, "light") }, 0, 0f, 0f, 0f) },
            "spine.0", null, 0.5f, true, false, "core.eye", 0.5f, "",
            new Vector3(0.236f, 0.655f, -0f), new Vector3(0.02f, 0.066f, 0.066f), new Quaternion(0f, 0.70710678f, 0f, 0.70710678f), 2.6f);
        var skirt = new SlabDef("skirt", PartKind.Slab, Fuse.Mass, PartOp.Subtract, "torso", 0.02f, "stone",
            new[] { new RegionRule(RegionKind.Band, "light", When(axis: "lx", range: (-1f, 1f)), 0f, null, 7, 0.15f, 0f, 0f) },
            "spine.0", null, 0f, false, true, null, 0.25f, "",
            new Vector3(0.01f, 0.385f, 0f), new Vector3(0.12f, 0.085f, 0.185f), new Quaternion(0f, 0f, 0f, 1f), 0.025f, -0.22f);
        var knee = new FacetDef("knee.R", PartKind.Facet, Fuse.Detail, PartOp.Union, null, 0f, "light",
            new[] { new RegionRule(RegionKind.Crack, "joint", When(), 0f, null, 0, 0f, 9f, 0.012f) },
            "leg.R.1", null, 0f, false, false, null, 0.75f, "gen.R",
            new Vector3(0.085f, 0.25f, 0.15f), new Quaternion(0f, 0f, -0.70710678f, 0.70710678f), 6, 0.09f, 0.024f, 0.07f, 0f, 0.2f);
        var wing = new MembraneDef("wing.R", PartKind.Membrane, Fuse.Detail, PartOp.Union, null, 0f, "role:accent",
            Array.Empty<RegionRule>(), "wing.R.0", null, 0f, true, false, "wings.membrane", 1f, "",
            new[]
            {
                new[] { new Vector3(0.1f, 0.58f, 0.08f), new Vector3(0f, 0.78f, 0.2f) },
                new[] { new Vector3(0f, 0.78f, 0.2f), new Vector3(-0.2f, 0.9f, 0.34f) },
            },
            0.008f, 4, 0.03f, 0f);

        return new BodyRecipe
        {
            EnemyId = "golden_probe", Plan = "biped", Stance = "heavy\t", Route = "species", BodySwatch = "stone",
            Units = "H", Unit = 2.04f, VisualSize = 2.4f, HurtboxRadius = 0.96f, Tier = 3, Category = "construct",
            Bones = new[]
            {
                new BoneDef("spine", BoneRole.Spine, null, 0, new[] { new Vector3(0f, 0.4f, 0f), new Vector3(0f, 0.52f, 0f) },
                            new[] { 0 }, FrameMode.Sagittal, new Vector3(1f, 0f, 0f), null, null, null),
                new BoneDef("leg.R", BoneRole.Leg, "spine", 0, new[] { new Vector3(0f, 0.4f, 0.1f), new Vector3(0.1f, 0.035f, 0.17f) },
                            new[] { 0, 1 }, FrameMode.Rmf, new Vector3(0f, 1f, 0f), new Vector3(0.035f, 0f, 0.17f), "feet.heavy",
                            new[] { new JointLimit(70f, 20f, null, 0f, 0f), new JointLimit(0f, 0f, new Vector3(0f, 0f, -1f), 0f, 40f) }, 1.25f),
            },
            Parts = new PartDef[] { torso, eye, skirt, knee, wing },
            // Inserted "stone" first: the text must still list "role:eye" first (ordinal key order).
            Palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal)
            {
                ["stone"] = new SwatchDef("stone", new Color(0.5f, 0.25f, 0.123456f, 1f), MatClass.Matte, 0.86f, 0.2f, 0f, 0f, 0f),
                ["role:eye"] = new SwatchDef("role:eye", new Color(1f, 0.894118f, 0.352941f, 1f), MatClass.Gloss, 0.3f, 0.55f, 0f, 0f, 1f),
            },
            // Authored MAW first: the text lists BASE first (sockets are sorted).
            Sockets = new[]
            {
                new SocketBinding(BodySocket.Maw, "spine.0", new Vector3(0.26f, 0.655f, 0f)),
                new SocketBinding(BodySocket.Base, "root", Vector3.Zero),
            },
            Gait = new GaitSpec(GaitKind.Biped, 0.3f, 0.65f, 0.05f, 0f, 0f,
                                new Dictionary<string, float>(StringComparer.Ordinal) { ["leg.R"] = 0.5f, ["leg.L"] = 0f },
                                new Dictionary<string, float>(StringComparer.Ordinal)),
            Idle = IdleVerb.CorePulse, Death = DeathVerb.Crumble, Rim = 0.3f, TierGlow = -0.000001f,
            Archetype = "q\"b\\s", Symmetric = true, IsMiss = false, MissReason = "not hashed",
            Provenance = new() { "provenance" }, Notices = new() { "notice" }, Clamps = new() { "clamp" },
            Derivation = new BodyDerivation { Route = "species" }, Sentence = "route=species", StructureKey = "key", Hash = 42UL,
            JoinGroups = new[] { new JoinGroup("cloud", 0.05f, new[] { "cloudA.0", "cloudA.1" }) },
            // Inserted "gen.R" first: the text must still list "cloudA" first.
            GeneratorKinds = new Dictionary<string, BodyGenKind>(StringComparer.Ordinal)
            {
                ["gen.R"] = BodyGenKind.Clump,
                ["cloudA"] = BodyGenKind.Radial,
            },
        };
    }

    /// <summary>A different value of the same type, far enough away that 1e-5 rounding cannot hide it.</summary>
    internal static object? Mutate(object? v, Type t)
    {
        if (t == typeof(string)) return (string?)v + "x";
        if (t == typeof(float)) return (float)v! + 1f;
        if (t == typeof(int)) return (int)v! + 1;
        if (t == typeof(long)) return (long)v! + 1L;
        if (t == typeof(ulong)) return (ulong)v! + 1UL;
        if (t == typeof(bool)) return !(bool)v!;
        if (t.IsEnum)
        {
            var values = Enum.GetValues(t);
            return values.GetValue((Array.IndexOf(values, v) + 1) % values.Length);
        }
        if (t == typeof(Vector3)) return (Vector3)v! + new Vector3(1f, 0f, 0f);
        if (t == typeof(Vector3?)) return v is Vector3 x ? x + new Vector3(1f, 0f, 0f) : new Vector3(1f, 2f, 3f);
        if (t == typeof(Quaternion)) { var q = (Quaternion)v!; return new Quaternion(q.X + 1f, q.Y, q.Z, q.W); }
        if (t == typeof(Color)) { var c = (Color)v!; return new Color(c.R + 0.5f, c.G, c.B, c.A); }
        if (t == typeof((float, float)?)) return v is ValueTuple<float, float> p ? (p.Item1 + 1f, p.Item2) : (1f, 2f);
        if (t == typeof(RegionWhen)) return ((RegionWhen)v!) with { PartGlob = ((RegionWhen)v!).PartGlob + "x" };
        if (t == typeof(GaitSpec)) return ((GaitSpec)v!) with { Stride = ((GaitSpec)v!).Stride + 1f };
        if (t == typeof(List<string>)) return new List<string>((List<string>)v!) { "x" };
        if (t == typeof(BodyDerivation)) return new BodyDerivation { Route = "mutated" };
        if (t == typeof(IReadOnlyDictionary<string, float>))
            return new Dictionary<string, float>((IReadOnlyDictionary<string, float>)v!, StringComparer.Ordinal) { ["zz"] = 1f };
        if (t == typeof(IReadOnlyDictionary<string, BodyGenKind>))
            return new Dictionary<string, BodyGenKind>((IReadOnlyDictionary<string, BodyGenKind>)v!, StringComparer.Ordinal) { ["zz"] = BodyGenKind.Tines };
        if (t == typeof(IReadOnlyDictionary<string, SwatchDef>))
            return new Dictionary<string, SwatchDef>((IReadOnlyDictionary<string, SwatchDef>)v!, StringComparer.Ordinal)
            {
                ["zz"] = new SwatchDef("zz", new Color(0f, 0f, 0f, 1f), MatClass.Matte, 0f, 0f, 0f, 0f, 0f),
            };
        if (t.IsArray)
        {
            var e = t.GetElementType()!;
            var old = (Array?)v;
            var n = old?.Length ?? 0;
            var grown = Array.CreateInstance(e, n + 1);
            old?.CopyTo(grown, 0);
            grown.SetValue(Element(e), n);
            return grown;
        }
        throw new NotSupportedException($"no mutation for {t}");
    }

    private static object Element(Type e)
    {
        if (e == typeof(Vector3)) return new Vector3(1f, 1f, 1f);
        if (e == typeof(Vector3[])) return new[] { new Vector3(1f, 1f, 1f) };
        if (e == typeof(int)) return 9;
        if (e == typeof(string)) return "x";
        if (e == typeof(ProfileKey)) return new ProfileKey(0.5f, 1f, 1f);
        if (e == typeof(SagKey)) return new SagKey(0.5f, 1f);
        if (e == typeof(JointLimit)) return new JointLimit(1f, 1f, null, 0f, 0f);
        if (e == typeof(RegionRule)) return new RegionRule(RegionKind.Crack, "x", When(), 0f, null, 0, 0f, 1f, 1f);
        if (e == typeof(ValueTuple<float, string>)) return (0.5f, "x");
        if (e == typeof(BoneDef)) return new BoneDef("extra", BoneRole.Tail, null, 0, new[] { Vector3.Zero, Vector3.One }, new[] { 0 }, FrameMode.Sagittal, new Vector3(1f, 0f, 0f), null, null, null);
        if (e == typeof(PartDef))
            return new BlobDef("extra", PartKind.Blob, Fuse.Auto, PartOp.Union, null, 0f, "x", Array.Empty<RegionRule>(), "root", null, 0f, false, false, null, 0f, "",
                               Vector3.Zero, Vector3.One, new Quaternion(0f, 0f, 0f, 1f), 2f);
        if (e == typeof(SocketBinding)) return new SocketBinding(BodySocket.Tail, "root", Vector3.One);
        if (e == typeof(JoinGroup)) return new JoinGroup("g", 1f, new[] { "a" });
        throw new NotSupportedException($"no element for {e}");
    }
}

/// <summary>
/// The shared conventions of spec 2.4 and 5.1 (BodyRules), each checked against the geometry the spec
/// states in prose rather than against its own formula.
/// </summary>
public class BodyRulesTests
{
    private const float Tol = 1e-5f;

    private static void Near(Vector3 want, Vector3 got, float tol = Tol, string what = "")
        => Assert.True((want - got).Length() <= tol, $"{what} want {want} got {got}");

    [Fact]
    public void EulerMatchesTheSpecsWorkedExample()
    {
        // Spec 2.9 entity_primordial: "rot (60,0,0) carries [a facet's +Y tip] to (0, 0.5, 0.87)".
        Near(new Vector3(0f, 0.5f, Mathf.Sqrt(3f) / 2f), BodyRules.EulerDegrees(new Vector3(60f, 0f, 0f)) * new Vector3(0f, 1f, 0f));
        // Right-hand about +Z: +X toward +Y.
        Near(new Vector3(0f, 1f, 0f), BodyRules.EulerDegrees(new Vector3(0f, 0f, 90f)) * new Vector3(1f, 0f, 0f));
    }

    [Fact]
    public void EulerAppliesXThenYThenZ()
    {
        // X first: +Y -> +Z; then Y: +Z -> +X. The reverse order would leave +Y on +Z.
        Near(new Vector3(1f, 0f, 0f), BodyRules.EulerDegrees(new Vector3(90f, 90f, 0f)) * new Vector3(0f, 1f, 0f));
        // Y first: +X -> -Z; then Z leaves -Z alone. The reverse order would give +Y.
        Near(new Vector3(0f, 0f, -1f), BodyRules.EulerDegrees(new Vector3(0f, 90f, 90f)) * new Vector3(1f, 0f, 0f));
    }

    [Fact]
    public void MirroredRotationIsTheRotationConjugatedByTheReflection()
    {
        var rng = new Lcg(0xB0D1E5UL);
        for (var i = 0; i < 200; i++)
        {
            var q = new Quaternion(rng.Signed(), rng.Signed(), rng.Signed(), rng.Signed()).Normalized();
            var p = new Vector3(rng.Signed(), rng.Signed(), rng.Signed()) * 3f;
            var mirroredThenRotated = BodyRules.MirrorRotation(q) * BodyRules.MirrorPoint(p);
            var rotatedThenMirrored = BodyRules.MirrorPoint(q * p);
            Near(rotatedThenMirrored, mirroredThenRotated, 1e-4f, $"sample {i}");
        }
    }

    [Fact]
    public void AMirroredHingeOpensOutwardOnBothSides()
    {
        // Spec 2.4: the Mandible hinge is authored about -Y on the .R (+Z) side, and "a positive angle opens
        // both sides outward". Outward is +Z on the right and -Z on the left.
        var authored = new Vector3(0f, -1f, 0f);
        var tip = new Vector3(1f, 0f, 0f);
        var right = new Quaternion(authored, Mathf.DegToRad(30f)) * tip;
        var left = new Quaternion(BodyRules.MirrorAxis(authored), Mathf.DegToRad(30f)) * tip;
        Assert.True(right.Z > 0.4f, $"right mandible tip {right} should open toward +Z");
        Assert.True(left.Z < -0.4f, $"left mandible tip {left} should open toward -Z");
        Near(BodyRules.MirrorPoint(right), left);
    }

    [Fact]
    public void MirrorIdRewritesOnlyWholeRSegments()
    {
        Assert.Equal("arm.L.3", BodyRules.MirrorId("arm.R.3"));
        Assert.Equal("legF.L", BodyRules.MirrorId("legF.R"));
        Assert.Equal("cheek.L", BodyRules.MirrorId("cheek.R"));
        Assert.Equal("a.L.L", BodyRules.MirrorId("a.R.R"));
        Assert.Equal("foo.Root", BodyRules.MirrorId("foo.Root"));
        Assert.Equal("R", BodyRules.MirrorId("R"));
        Assert.Equal("spine", BodyRules.MirrorId("spine"));
        Assert.Equal("root", BodyRules.MirrorId("root"));
        Assert.Equal("", BodyRules.MirrorId(""));
    }

    [Fact]
    public void MirrorBoneMirrorsPointsNamesAndHinges()
    {
        var b = new BoneDef("mandible.R", BoneRole.Mandible, "head", 0,
                            new[] { new Vector3(0.58f, 0.46f, 0.06f), new Vector3(0.74f, 0.38f, 0.12f) }, new[] { 0 },
                            FrameMode.Rmf, new Vector3(0.2f, 0.3f, 0.4f), new Vector3(0.1f, 0f, 0.5f), "mandibles.sickle",
                            new[] { new JointLimit(0f, 0f, new Vector3(0f, -1f, 0f), 0f, 45f), new JointLimit(10f, 5f, null, 0f, 0f) });
        var m = BodyRules.Mirror(b);
        Assert.Equal("mandible.L", m.Id);
        Assert.Equal("head", m.Parent);
        Assert.Equal(0, m.ParentJoint);
        Assert.Equal(BoneRole.Mandible, m.Role);
        Assert.Equal("mandibles.sickle", m.Module);
        Near(new Vector3(0.58f, 0.46f, -0.06f), m.Ctrl[0]);
        Near(new Vector3(0.74f, 0.38f, -0.12f), m.Ctrl[1]);
        Near(new Vector3(0.2f, 0.3f, -0.4f), m.RmfRef);
        Near(new Vector3(0.1f, 0f, -0.5f), m.Foot!.Value);
        Near(new Vector3(0f, 1f, 0f), m.Limits![0].HingeAxis!.Value);
        Assert.Equal(45f, m.Limits[0].HingeHi);
        Assert.Null(m.Limits[1].HingeAxis);
        Assert.Equal(10f, m.Limits[1].Cone);
        // The source is untouched: records are copied, never edited in place.
        Assert.Equal(0.06f, b.Ctrl[0].Z);
    }

    [Fact]
    public void MirrorPartMirrorsGeometryReferencesAndLocalZRegions()
    {
        var rot = BodyRules.EulerDegrees(new Vector3(10f, 20f, 30f));
        var blob = new BlobDef("boot.R", PartKind.Blob, Fuse.Auto, PartOp.Union, "leg.R", 0.03f, "stone",
            new[]
            {
                new RegionRule(RegionKind.Set, "light", new RegionWhen("toe*.R", null, null, null, (0.45f, 1f), null, (0.2f, 0.9f), null, null, null, null, null, null), 0f, null, 0, 0f, 0f, 0f),
                new RegionRule(RegionKind.Gradient, "", BodyRecipeTests.When(axis: "lz", range: (-1f, 0.5f)), 0f, new[] { (-0.5f, "a"), (0.5f, "b") }, 0, 0f, 0f, 0f),
            },
            "leg.R.2", null, 0f, false, false, "feet.heavy", 0.7f, "gen.R",
            new Vector3(1f, 2f, 3f), new Vector3(0.1f, 0.2f, 0.3f), rot, 2.6f);
        var m = (BlobDef)BodyRules.Mirror(blob);
        Assert.Equal("boot.L", m.Id);
        Assert.Equal("leg.L", m.JoinPart);
        Assert.Equal("leg.L.2", m.Rides);
        Assert.Equal("gen.L", m.Group);
        Assert.Equal("feet.heavy", m.Module);
        Assert.Equal("stone", m.Swatch);
        Assert.Equal(0.7f, m.PieceHash);
        Near(new Vector3(1f, 2f, -3f), m.Center);
        Near(new Vector3(0.1f, 0.2f, 0.3f), m.Radii);
        // A point of the part, expressed in its own frame, lands on the mirror of where it landed before.
        var local = new Vector3(0.05f, -0.1f, 0.2f);
        Near(BodyRules.MirrorPoint(blob.Center + blob.Rot * local), m.Center + m.Rot * BodyRules.MirrorPoint(local), 1e-4f);

        var set = m.Regions[0].When;
        Assert.Equal("toe*.L", set.PartGlob);
        Assert.Equal((0.45f, 1f), set.LocalX);
        Assert.Equal((-0.9f, -0.2f), set.LocalZ);
        var grad = m.Regions[1];
        Assert.Equal((-0.5f, 1f), grad.When.Range);
        Assert.Equal(new[] { (-0.5f, "b"), (0.5f, "a") }, grad.Stops);
    }

    [Fact]
    public void MirrorLoftAndMembraneMirrorEveryPoint()
    {
        var loft = new LoftDef("ear.R", PartKind.Loft, Fuse.Detail, PartOp.Union, null, 0f, "body", Array.Empty<RegionRule>(),
            "head.0", "earBone.R", 0f, false, false, null, 0f, "",
            new[] { new Vector3(0.5f, 1.37f, 0.115f), new Vector3(0.46f, 1.64f, 0.23f) }, 0f, 1f, FrameMode.Rmf, new Vector3(0.3f, 0f, 0.4f),
            new[] { new ProfileKey(0f, 0.05f, 0.13f) }, Array.Empty<SagKey>(), 2f, CapKind.Round, CapKind.Point, 0.15f);
        var ml = (LoftDef)BodyRules.Mirror(loft);
        Assert.Equal("ear.L", ml.Id);
        Assert.Equal("earBone.L", ml.Bone);
        Near(new Vector3(0.46f, 1.64f, -0.23f), ml.Ctrl[1]);
        Near(new Vector3(0.3f, 0f, -0.4f), ml.Ref);
        Assert.Equal(0.15f, ml.Flare);

        var sheet = new MembraneDef("wing.R", PartKind.Membrane, Fuse.Detail, PartOp.Union, null, 0f, "m", Array.Empty<RegionRule>(),
            "wing.R.0", null, 0f, true, false, null, 0f, "",
            new[] { new[] { new Vector3(0.1f, 0.58f, 0.08f), new Vector3(0f, 0.78f, 0.2f) } }, 0.008f, 4, 0.03f, 0f);
        var ms = (MembraneDef)BodyRules.Mirror(sheet);
        Assert.Equal("wing.L.0", ms.Rides);
        Near(new Vector3(0f, 0.78f, -0.2f), ms.Spars[0][1]);
    }

    [Fact]
    public void JointOrderIsRootThenEachBonesJointsInRecipeOrder()
    {
        var r = new BodyRecipe
        {
            Bones = new[]
            {
                new BoneDef("spine", BoneRole.Spine, null, 0, new Vector3[3], new[] { 0, 1 }, FrameMode.Sagittal, Vector3.Right, null, null, null),
                new BoneDef("arm.R", BoneRole.Arm, "spine", 1, new Vector3[5], new[] { 0, 2, 3 }, FrameMode.Rmf, Vector3.Right, null, null, null),
            },
        };
        Assert.Equal(new[] { "root", "spine.0", "spine.1", "arm.R.0", "arm.R.2", "arm.R.3" }, BodyRules.JointOrder(r));
        Assert.Equal(new[] { "root" }, BodyRules.JointOrder(new BodyRecipe()));
    }

    [Fact]
    public void TryParseJointSplitsAtTheLastDotAndRejectsTypos()
    {
        Assert.True(BodyRules.TryParseJoint("arm.R.3", out var bone, out var ctrl));
        Assert.Equal(("arm.R", 3), (bone, ctrl));
        Assert.True(BodyRules.TryParseJoint("leg.L.12", out bone, out ctrl));
        Assert.Equal(("leg.L", 12), (bone, ctrl));
        Assert.Equal("crown.0.1", BodyRules.JointId("crown.0", 1));
        foreach (var bad in new[] { "root", "spine", "spine.", ".3", "arm.R.x", "arm.R.-1", "arm.R.+1", "arm.R. 3", "" })
            Assert.False(BodyRules.TryParseJoint(bad, out _, out _), $"'{bad}' parsed as a joint");
    }

    [Fact]
    public void LegRolesAreExactlyTheFourThatNeedAFoot()
    {
        var legs = Enum.GetValues<BoneRole>().Where(BodyRules.IsLegRole).ToArray();
        Assert.Equal(new[] { BoneRole.LegFore, BoneRole.LegMid, BoneRole.LegHind, BoneRole.Leg }, legs);
    }

    [Fact]
    public void VocabularySizesArePinned()
    {
        // Spec 2.2 pins 5 part kinds and 4 generator kinds; the palette role set is closed at 12 (D38).
        Assert.Equal(5, Enum.GetValues<PartKind>().Length);
        Assert.Equal(4, Enum.GetValues<BodyGenKind>().Length);
        Assert.Equal(new[] { "body", "belly", "dark", "light", "accent", "bone", "eye", "glow", "flame", "mane", "horn", "nose" }, BodyConfig.PaletteRoles);
        Assert.Equal("role:", BodyConfig.RolePrefix);
    }

    // ---- Appendix A's defaults and the one part conversion ----------------------------------------------

    [Fact]
    public void AppendixADefaultsAreTheSpecClassInitializers()
    {
        // Appendix A, "Defaults of optional keys", typed from the spec. The loader leaves an absent key at
        // these initializers, so they are the only copy of each default.
        var loft = new LoftSpec();
        Assert.Equal((0f, 1f), loft.Span);
        Assert.Equal(CapKind.Round, loft.CapStart);
        Assert.Equal(CapKind.Round, loft.CapEnd);
        Assert.Equal(2f, loft.SuperN);
        Assert.Equal(0f, loft.Flare);
        Assert.Equal(Fuse.Auto, loft.Fuse);
        Assert.Equal(PartOp.Union, loft.Op);
        Assert.False(loft.Mirror);
        Assert.Equal(0f, loft.Sway);
        Assert.False(loft.Lod2);
        Assert.False(loft.Skirt);
        Assert.Equal(2f, new BlobSpec().E);
        Assert.Equal(Vector3.Zero, new BlobSpec().Rot);
        var slab = new SlabSpec();
        Assert.Equal(0.02f, slab.Bevel);
        Assert.Equal(0f, slab.Taper);
        var facet = new FacetSpec();
        Assert.Equal(8, facet.Sides);
        Assert.Equal(0.02f, facet.HalfDepth);
        Assert.Equal((0f, 0f, 0f), (facet.TipTop, facet.TipBottom, facet.Jitter));
        Assert.Equal(0f, new MembraneSpec().Sag);
        var clump = new ClumpSpec();
        Assert.Equal(0.15f, clump.Sag);
        Assert.Equal(0.6f, clump.Flat);
        Assert.Equal(new Vector3(0f, 1f, 0f), clump.Ref);
        Assert.Null(clump.DirTo);
        Assert.Equal((0f, 0f, 0f, 0f, 0f), (clump.Lateral, clump.FanZ, clump.SpreadDeg, clump.Bump, clump.Falloff));
        var radial = new RadialSpec();
        Assert.Equal((0f, 0f, 0f), (radial.Y, radial.Jitter, radial.SizeJitter));
        Assert.Null(radial.Arc);
        Assert.Null(radial.LenJitter);
        var scatter = new ScatterSpec();
        Assert.Equal((1f, 1f), scatter.Size);
        Assert.Equal((0f, 0f), scatter.Sink);
    }

    private static BoneDef TestBone(string id, BoneRole role, FrameMode frame, Vector3 rmfRef, string? parent = null)
        => new(id, role, parent, 0, new[] { Vector3.Zero, new Vector3(0f, 1f, 0f) }, new[] { 0 }, frame, rmfRef, null, null, null);

    private static RegionRule SetRule(string swatch) => new(RegionKind.Set, swatch, BodyRecipeTests.When(), 0f, null, 0, 0f, 0f, 0f);

    [Fact]
    public void ToDefGivesABoneFollowingLoftTheBonesFrameAndNoCtrlOfItsOwn()
    {
        var spine = TestBone("spine", BoneRole.Spine, FrameMode.Sagittal, new Vector3(0f, 0f, 1f));
        BoneDef? Lookup(string id) => id == "spine" ? spine : null;
        var spec = new LoftSpec
        {
            Id = "torso", Swatch = "body", Bone = "spine", Span = (0.1f, 0.9f), Lod2 = true, Skirt = false, Sway = 0.4f,
            Module = "ruff.chest", JoinPart = "neck", JoinK = 0.1f, Fuse = Fuse.Mass, Op = PartOp.Subtract,
            Prof = new[] { new ProfileKey(0f, 0.2f, 0.1f) }, Sag = new[] { new SagKey(0.8f, -0.03f) },
            CapEnd = CapKind.Point, SuperN = 4f, Flare = 0.15f,
        };
        spec.Regions.Add(SetRule("white"));
        var d = Assert.IsType<LoftDef>(BodyRules.ToDef(spec, Lookup));
        Assert.Equal((PartKind.Loft, "torso", "body", "spine"), (d.Kind, d.Id, d.Swatch, d.Bone));
        Assert.Empty(d.Ctrl);
        Assert.Null(d.Rides);
        Assert.Equal((0.1f, 0.9f), (d.T0, d.T1));
        Assert.Equal(FrameMode.Sagittal, d.Frame);
        Assert.Equal(new Vector3(0f, 0f, 1f), d.Ref);
        // Lod2 and Skirt differ on purpose: a conversion that read one flag for the other must show it.
        Assert.Equal((true, false, 0.4f, "ruff.chest"), (d.KeepLod2, d.Skirt, d.Sway, d.Module));
        Assert.Equal(("neck", 0.1f, Fuse.Mass, PartOp.Subtract), (d.JoinPart, d.JoinK, d.Fuse, d.Op));
        Assert.Equal((CapKind.Round, CapKind.Point, 4f, 0.15f), (d.CapStart, d.CapEnd, d.SuperN, d.Flare));
        Assert.Equal(spec.Prof, d.Prof);
        Assert.Equal(spec.Sag, d.Sag);
        Assert.Equal("white", Assert.Single(d.Regions).Swatch);
        Assert.Equal((0f, ""), (d.PieceHash, d.Group));

        // The part's own frame and ref win over the bone's.
        spec.Frame = FrameMode.Rmf;
        spec.Ref = new Vector3(1f, 0f, 0f);
        var own = (LoftDef)BodyRules.ToDef(spec, Lookup);
        Assert.Equal(FrameMode.Rmf, own.Frame);
        Assert.Equal(new Vector3(1f, 0f, 0f), own.Ref);
    }

    [Fact]
    public void ToDefGivesAnOwnCtrlLoftRmfAndTheBoneDefaultRefWithoutAliasingTheConfig()
    {
        var ctrl = new[] { new Vector3(0.5f, 1.37f, 0.115f), new Vector3(0.46f, 1.64f, 0.23f) };
        var spec = new LoftSpec { Id = "ear.R", Swatch = "body", Rides = "head.0", Ctrl = ctrl };
        var d = (LoftDef)BodyRules.ToDef(spec, _ => null);
        Assert.Equal(FrameMode.Rmf, d.Frame);                    // App. A: "the bone's frame, else rmf"
        Assert.Equal(new Vector3(1f, 0f, 0f), d.Ref);            // spec 2.4's bone default; App. A gives lofts none
        Assert.Null(d.Bone);
        Assert.Equal("head.0", d.Rides);
        Assert.Equal((0f, 1f), (d.T0, d.T1));
        Assert.Equal(ctrl, d.Ctrl);
        ctrl[0] = Vector3.Zero;                                  // editing the config must not reach the recipe
        Assert.Equal(new Vector3(0.5f, 1.37f, 0.115f), d.Ctrl[0]);
        spec.Regions.Add(SetRule("pink"));
        Assert.Empty(d.Regions);
    }

    [Fact]
    public void ToDefConvertsEulerRotationsAndBoneCentres()
    {
        // App. A golem_stone's bezel: rot [0, 0, -90] turns the facet's +Y axis to face +X, forward.
        var bezel = new FacetSpec
        {
            Id = "bezel", Swatch = "light", Rides = "spine.1", Center = new Vector3(0.212f, 0.655f, 0f),
            Rot = new Vector3(0f, 0f, -90f), Sides = 8, Radius = 0.115f, HalfDepth = 0.03f, TipTop = 0.07f, TipBottom = 0.01f, Jitter = 0.2f,
        };
        var f = Assert.IsType<FacetDef>(BodyRules.ToDef(bezel, _ => null));
        Near(new Vector3(1f, 0f, 0f), f.Rot * new Vector3(0f, 1f, 0f));
        Assert.Equal((PartKind.Facet, 8, 0.115f, 0.03f, 0.07f, 0.01f, 0.2f), (f.Kind, f.Sides, f.Radius, f.HalfDepth, f.TipTop, f.TipBottom, f.Jitter));
        Assert.Equal(new Vector3(0.212f, 0.655f, 0f), f.Center);

        // App. A golem_stone's skirt slab.
        var skirt = new SlabSpec
        {
            Id = "skirt", Swatch = "stone", Rides = "spine.0", Center = new Vector3(0.01f, 0.385f, 0f),
            Half = new Vector3(0.12f, 0.085f, 0.185f), Bevel = 0.025f, Taper = -0.22f, Rot = new Vector3(28f, 0f, -8f),
        };
        var s = Assert.IsType<SlabDef>(BodyRules.ToDef(skirt, _ => null));
        Assert.Equal((PartKind.Slab, 0.025f, -0.22f), (s.Kind, s.Bevel, s.Taper));
        Assert.Equal(new Vector3(0.12f, 0.085f, 0.185f), s.Half);
        Near(BodyRules.EulerDegrees(new Vector3(28f, 0f, -8f)) * new Vector3(0.3f, 0.2f, 0.1f), s.Rot * new Vector3(0.3f, 0.2f, 0.1f));

        // Spec 2.6's biped eye: c={bone:head, s:.6, off:(.06,.02,.04)} is the spline point at s .6 plus off.
        var head = TestBone("head", BoneRole.Head, FrameMode.Sagittal, new Vector3(1f, 0f, 0f));
        var eye = new BlobSpec
        {
            Id = "eye.R", Swatch = "eye", Rides = "head.0", Fuse = Fuse.Detail, Radii = new Vector3(0.015f, 0.015f, 0.015f),
            CenterOn = new BonePoint("head", 0.6f, new Vector3(0.06f, 0.02f, 0.04f)), Rot = new Vector3(60f, 0f, 0f), E = 2.6f,
        };
        var o = Assert.IsType<BlobDef>(BodyRules.ToDef(eye, id => id == "head" ? head : null,
                                                        (bone, at) => bone == "head" ? new Vector3(at, 1f, 0f) : new Vector3(99f, 99f, 99f)));
        Near(new Vector3(0.66f, 1.02f, 0.04f), o.Center);
        Near(new Vector3(0f, 0.5f, Mathf.Sqrt(3f) / 2f), o.Rot * new Vector3(0f, 1f, 0f));
        Assert.Equal((PartKind.Blob, Fuse.Detail, 2.6f), (o.Kind, o.Fuse, o.E));
        Assert.Null(o.Bone);

        var sparsIn = new[] { new[] { new Vector3(0.1f, 0.58f, 0.08f), new Vector3(0f, 0.78f, 0.2f) } };
        var wing = new MembraneSpec { Id = "wing.R", Swatch = "accent", Rides = "wing.R.0", Spars = sparsIn, Thickness = 0.008f, ScallopCount = 4, ScallopDepth = 0.03f, Sag = 0.01f };
        var m = Assert.IsType<MembraneDef>(BodyRules.ToDef(wing, _ => null));
        Assert.Equal((PartKind.Membrane, 0.008f, 4, 0.03f, 0.01f), (m.Kind, m.Thickness, m.ScallopCount, m.ScallopDepth, m.Sag));
        sparsIn[0][1] = Vector3.Zero;
        Assert.Equal(new Vector3(0f, 0.78f, 0.2f), m.Spars[0][1]);
    }

    [Fact]
    public void ToDefRefusesToGuess()
    {
        var spine = TestBone("spine", BoneRole.Spine, FrameMode.Sagittal, new Vector3(1f, 0f, 0f));
        BoneDef? Lookup(string id) => id == "spine" ? spine : null;
        Assert.Throws<ArgumentException>(() => BodyRules.ToDef(new LoftSpec { Id = "a", Bone = "spine", Ctrl = new[] { Vector3.Zero, Vector3.One } }, Lookup));
        Assert.Throws<ArgumentException>(() => BodyRules.ToDef(new LoftSpec { Id = "b" }, Lookup));
        Assert.Throws<ArgumentException>(() => BodyRules.ToDef(new LoftSpec { Id = "c", Bone = "tail" }, Lookup));
        Assert.Throws<ArgumentException>(() => BodyRules.ToDef(new ClumpSpec { Id = "d" }, Lookup));
        Assert.Throws<ArgumentException>(() => BodyRules.ToDef(new BlobSpec { Id = "e", CenterOn = new BonePoint("spine", 0.5f, Vector3.Zero) }, Lookup));
        Assert.Throws<ArgumentException>(() => BodyRules.ToDef(new BlobSpec { Id = "f", CenterOn = new BonePoint("tail", 0.5f, Vector3.Zero) }, Lookup, (_, _) => Vector3.Zero));
    }

    [Fact]
    public void SwatchKeysListEveryReferenceOnceInFirstSeenOrder()
    {
        var torso = new LoftSpec { Swatch = "body" };
        torso.Regions.Add(SetRule("white"));
        torso.Regions.Add(new RegionRule(RegionKind.Gradient, "", BodyRecipeTests.When(axis: "s"), 0f, new[] { (0.1f, "belly2"), (0.9f, "white") }, 0, 0f, 0f, 0f));
        torso.Regions.Add(SetRule("body"));
        Assert.Equal(new[] { "body", "white", "belly2" }, BodyRules.SwatchKeys(torso));

        var scatter = new ScatterSpec { Swatch = "light" };
        var stud = new BlobSpec { Swatch = "gem" };
        stud.Regions.Add(SetRule("light"));
        stud.Regions.Add(SetRule("rim"));
        scatter.Template.Parts.Add(new SlabSpec { Swatch = "" });
        scatter.Template.Parts.Add(stud);
        Assert.Equal(new[] { "light", "gem", "rim" }, BodyRules.SwatchKeys(scatter));
    }

    // ---- the plan-default copy rule --------------------------------------------------------------------

    private static BoneSpec Spec(string id, BoneRole role, string? parent, bool mirror = false)
        => new() { Def = TestBone(id, role, FrameMode.Rmf, new Vector3(1f, 0f, 0f), parent), Mirror = mirror };

    /// <summary>beetle_brown's bones, parts and sockets as spec 2.9 lists them (ids and references only).</summary>
    private static SpeciesRow BeetleBrown()
    {
        var row = new SpeciesRow
        {
            Bones = new List<BoneSpec>
            {
                Spec("spine", BoneRole.Spine, null), Spec("head", BoneRole.Head, "spine"),
                Spec("antenna.R", BoneRole.Antenna, "head", true), Spec("legF.R", BoneRole.LegFore, "spine", true),
                Spec("legM.R", BoneRole.LegMid, "spine", true), Spec("legH.R", BoneRole.LegHind, "spine", true),
            },
            Parts = new List<PartSpec>
            {
                new BlobSpec { Id = "belly", Rides = "spine.0" }, new BlobSpec { Id = "pronotum", Rides = "spine.1" },
                new BlobSpec { Id = "pronotumLip", Rides = "spine.1" }, new BlobSpec { Id = "elytron.R", Rides = "spine.0", Mirror = true },
                new BlobSpec { Id = "elytronLip.R", Rides = "spine.0", Mirror = true }, new BlobSpec { Id = "head", Rides = "head.0" },
                new BlobSpec { Id = "eye.R", Rides = "head.0", Mirror = true }, new LoftSpec { Id = "antler.R", Bone = "antenna.R", Mirror = true },
                new TinesSpec { Id = "tines.R", Host = "antler.R", Mirror = true }, new LoftSpec { Id = "legF.R", Bone = "legF.R", Mirror = true },
                new LoftSpec { Id = "legM.R", Bone = "legM.R", Mirror = true }, new LoftSpec { Id = "legH.R", Bone = "legH.R", Mirror = true },
                new BlobSpec { Id = "kneeF.R", Rides = "legF.R.1", Mirror = true },
            },
        };
        row.Sockets[BodySocket.Maw] = new SocketSpec { Joint = "head.0", At = new Vector3(0.58f, 0.60f, 0f) };
        row.Sockets[BodySocket.LimbF] = new SocketSpec { Joint = "legF.R.2", Foot = true };
        row.Sockets[BodySocket.LimbR] = new SocketSpec { Joint = "legH.R.2", Foot = true };
        row.Sockets[BodySocket.Core] = new SocketSpec { Joint = "spine.1", At = new Vector3(0.05f, 0.66f, 0f) };
        row.Sockets[BodySocket.Base] = new SocketSpec { Joint = "root", At = Vector3.Zero };
        return row;
    }

    [Fact]
    public void PlanCopyBringsWhatTheSpecSaysMultipodDefaultsBring()
    {
        // Spec 2.6 multipod8: "The copy brings beetle_brown's spine and head (ridden by kept parts) and its
        // legF.R and legH.R (bound by its LIMB sockets); legM.R is not copied."
        var eight = BodyRules.PlanCopy(BeetleBrown(), new[] { "belly", "pronotum", "elytron.R", "head", "eye.R" });
        Assert.Equal(new[] { "spine", "head", "legF.R", "legH.R" }, eight.Bones.Select(b => b.Def.Id));
        Assert.Equal(new[] { "belly", "pronotum", "elytron.R", "head", "eye.R" }, eight.Parts.Select(p => p.Id));
        Assert.Equal(new[] { BodySocket.Maw, BodySocket.Base, BodySocket.Core, BodySocket.LimbF, BodySocket.LimbR }, eight.Sockets.Select(s => s.Key));
        Assert.Empty(eight.MissingParts);
        Assert.Empty(eight.MissingBones);

        // Spec 2.6 multipod6: "beetle_brown's own antenna.R is not copied, because no kept part rides it".
        var six = BodyRules.PlanCopy(BeetleBrown(), new[] { "belly", "pronotum", "elytron.R", "head", "eye.R", "legF.R", "legM.R", "legH.R" });
        Assert.Equal(new[] { "spine", "head", "legF.R", "legM.R", "legH.R" }, six.Bones.Select(b => b.Def.Id));
        Assert.DoesNotContain(six.Bones, b => b.Def.Id == "antenna.R");
    }

    [Fact]
    public void PlanCopyFollowsAncestorsAndMirroredReferencesAndReportsWhatItCannotFind()
    {
        var row = new SpeciesRow
        {
            Bones = new List<BoneSpec>
            {
                Spec("spine", BoneRole.Spine, null), Spec("tail", BoneRole.Tail, "spine"),
                Spec("arm.R", BoneRole.Arm, "spine", mirror: true), Spec("leg.R", BoneRole.Leg, "spine"),
                Spec("claw", BoneRole.Stinger, "hand"),
            },
            Parts = new List<PartSpec>
            {
                new BlobSpec { Id = "fin", Rides = "wing.L.0" }, new BlobSpec { Id = "sock", Rides = "leg.L.1" },
                new BlobSpec { Id = "nail", Rides = "claw.0" }, new BlobSpec { Id = "gem", CenterOn = new BonePoint("tail", 0.5f, Vector3.Zero) },
            },
        };
        // golem_stone binds HAND.L to "arm.L.3" while authoring arm.R with mirror: the copy brings arm.R.
        row.Sockets[BodySocket.HandL] = new SocketSpec { Joint = "arm.L.3", At = Vector3.One };
        var copy = BodyRules.PlanCopy(row, new[] { "fin", "ghost", "sock", "nail", "gem" });
        Assert.Equal(new[] { "spine", "tail", "arm.R", "claw" }, copy.Bones.Select(b => b.Def.Id));
        Assert.Equal(new[] { "ghost" }, copy.MissingParts);
        // wing.L has no authored twin at all; leg.L's twin leg.R is not mirrored; claw's parent is absent.
        Assert.Equal(new[] { "wing.L", "leg.L", "hand" }, copy.MissingBones);
    }

    private sealed class Lcg
    {
        private ulong _s;
        public Lcg(ulong seed) => _s = seed;
        public float Signed()
        {
            _s = _s * 6364136223846793005UL + 1442695040888963407UL;
            return (float)((_s >> 40) / (double)(1UL << 24)) * 2f - 1f;
        }
    }
}

/// <summary>
/// The strike-parameter key table and spec 5.7.1's key-by-key merge, checked against the key names the spec
/// prints in its strikeStyles JSON and against its own two worked merges.
/// </summary>
public class StrikeParamsTests
{
    /// <summary>Every key of spec 2.4's strikeStyles block, typed from the spec.</summary>
    private static readonly string[] SpecKeys =
    {
        "reachCocked", "reachStruck", "raise", "coilPull", "lean", "jawOpenDeg", "gap", "curlDeg", "upDeg", "dipDeg",
        "clearance", "lagDeg", "lift", "pitchDeg", "landSquash", "landSec", "drop", "leanBackDeg", "thrustDeg",
        "armSpreadDeg", "emitPulse", "xz", "y", "coilXZ", "coilY",
    };

    private static FieldInfo[] Fields => typeof(StrikeParams).GetFields(BindingFlags.Public | BindingFlags.Instance);

    private static void Set(StrikeParams p, FieldInfo f, float v)
    {
        if (f.FieldType == typeof(float?)) f.SetValue(p, (float?)v);
        else f.SetValue(p, ((float, float)?)(v, v + 0.5f));
    }

    [Fact]
    public void KeysAreExactlyTheSpecsStrikeStyleKeys()
    {
        Assert.Equal(SpecKeys.Length, StrikeParams.Keys.Count);
        Assert.Equal(SpecKeys.OrderBy(k => k, StringComparer.Ordinal), StrikeParams.Keys.OrderBy(k => k, StringComparer.Ordinal));
    }

    [Fact]
    public void EveryFieldIsWiredToExactlyOneDistinctKey()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in Fields)
        {
            var p = new StrikeParams();
            Assert.Empty(p.DefinedKeys());
            Set(p, f, 1f);
            var defined = p.DefinedKeys().ToArray();
            Assert.True(defined.Length == 1, $"setting {f.Name} defined [{string.Join(",", defined)}]");
            Assert.True(seen.Add(defined[0]), $"{f.Name} maps to {defined[0]}, which another field already uses");
            Assert.True(p.Defines(defined[0]));
        }
        Assert.Equal(StrikeParams.Keys.Count, seen.Count);
        Assert.False(new StrikeParams { Lean = 0f }.Defines("nope"));
    }

    [Fact]
    public void MergeWithNoVerbCopiesEveryFieldOfTheStyle()
    {
        var style = new StrikeParams();
        var i = 0;
        foreach (var f in Fields) Set(style, f, 10f + i++);
        var ignored = new List<string>();
        var merged = style.MergedWith(null, ignored);
        Assert.NotSame(style, merged);
        Assert.Empty(ignored);
        foreach (var f in Fields) Assert.Equal(f.GetValue(style), f.GetValue(merged));
    }

    [Fact]
    public void AVerbReplacesEveryKeyTheStyleDefines()
    {
        var style = new StrikeParams();
        var verb = new StrikeParams();
        var i = 0;
        foreach (var f in Fields) { Set(style, f, 10f + i); Set(verb, f, 100f + i); i++; }
        var before = Fields.Select(f => f.GetValue(style)).ToArray();
        var ignored = new List<string>();
        var merged = style.MergedWith(verb, ignored);
        Assert.Empty(ignored);
        foreach (var f in Fields) Assert.Equal(f.GetValue(verb), f.GetValue(merged));
        // The style row itself is untouched: the merge writes a copy.
        Assert.Equal(before, Fields.Select(f => f.GetValue(style)).ToArray());
    }

    [Fact]
    public void TheSpecsTwoWorkedMergesHold()
    {
        // Spec 5.7.1: "elemental_eruption substituted to Surge keeps its lift 0.10 and Surge's drop 0.3".
        var surge = new StrikeParams { Lift = 0.12f, Drop = 0.3f, Lean = 0f };
        var eruption = new StrikeParams { Lift = 0.10f };
        var ignored = new List<string>();
        var s = surge.MergedWith(eruption, ignored);
        Assert.Equal(0.10f, s.Lift);
        Assert.Equal(0.3f, s.Drop);
        Assert.Equal(0f, s.Lean);
        Assert.Empty(ignored);

        // Spec 9.1: "an ooze verb substituted to Brace ignores xz and y and counts them".
        var brace = new StrikeParams { LeanBackDeg = 8f, ThrustDeg = 6f, ArmSpreadDeg = 35f, EmitPulse = 0.8f, Lean = 0f };
        var engulf = new StrikeParams { XZ = 0.22f, Y = -0.12f };
        ignored.Clear();
        var b = brace.MergedWith(engulf, ignored);
        Assert.Equal(new[] { "xz", "y" }, ignored);
        Assert.Null(b.XZ);
        Assert.Null(b.Y);
        Assert.Equal(8f, b.LeanBackDeg);
        Assert.Equal(35f, b.ArmSpreadDeg);
    }
}
