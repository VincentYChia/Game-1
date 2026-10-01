using Godot;
using System;
using System.Collections.Generic;

namespace Game1.Godot;

/// <summary>
/// THE SHED VOCABULARY — one word table, one silhouette set, one mesh cache, two consumers.
///
/// Every visual row ships a `sibling` word — flame, crystal, drip, rot, bolt, vines, stars, mist,
/// bloom, hexshell, swirl, glow, wake, crack, dust, sediment, streak, ripple, wisp — parsed by the
/// loader into <see cref="Game1.Core.Data.VisualRow.Sibling"/>. <see cref="StatusDecor"/> was the
/// first thing in the repository to read it; the attack rig is the second, because "what does this
/// element shed as an edge travels through it" and "what does this status hang on a body" are the
/// same question asked of the same authored word.
///
/// WHY THIS FILE EXISTS AT ALL. The attack work needed a small ornament vocabulary and a design
/// proposed authoring a new four-word one beside this. That was rejected: this project's defining
/// scar is three drifted copies of one shape table, and a fourth vocabulary is how a fourth copy is
/// born. So the vocabulary is LIFTED here rather than redesigned, and both consumers call it. The
/// table below is the same 19 rows StatusDecor shipped with, unchanged in word, family, glyph, count
/// and scale — this file is an extraction, not a revision.
///
/// The split between this file and its callers is VOCABULARY vs PLACEMENT. What a word is made of
/// (its family, its silhouette, how many and how big) is shared. Where those instances SIT — on an
/// aura ring under a character, or shed off a blade that is moving — is each caller's own half, and
/// is deliberately not expressible here.
///
/// An UNKNOWN word resolves to NOTHING — <see cref="TryLookup"/> returns false and the caller draws
/// nothing at all. That is deliberate and it is the whole lesson of the defect this vocabulary was
/// built to close: a plausible default, a generic dot for anything unrecognised, is exactly what
/// would let the next dead channel stay dead, because nothing on screen would ever look wrong.
/// </summary>
public static class DecorGlyphs
{
    /// <summary>How a word behaves relative to whatever it is decorating. This, not the glyph, is
    /// what reads at distance. The four arms are the same four StatusDecor published:
    ///   • RISE  (flame, bloom, glow, stars)              — away from the surface, drifting up
    ///   • FALL  (drip, rot, dust, sediment)              — held above it, sinking through and below
    ///   • CLING (crystal, hexshell, vines, crack)        — ON the surface, and staying there
    ///   • TRAVEL(bolt, streak, wake, ripple, swirl, mist, wisp) — running along it
    /// A consumer decides what "the surface" is; the family decides the behaviour.</summary>
    public enum Family { Rise, Fall, Cling, Travel }

    /// <summary>The closed set of silhouettes. Closed on purpose: a word maps to one of these or to
    /// nothing, so an unhandled word cannot quietly borrow someone else's shape.</summary>
    public enum Glyph { Tongue, Petal, Orb, Star, Teardrop, Clot, Flake, Shard, Plate, Strand, Fork, Zigzag, Dash, Chevron, Hoop, Curl, Puff, Comma }

    /// <summary>What one sibling word sheds: a family, a glyph, and the authored density and size the
    /// word was tuned at. A consumer with its own budget may thin <see cref="Count"/> or rescale —
    /// the numbers are the author's intent, not a contract.</summary>
    public readonly struct Entry
    {
        public readonly Family Family;
        public readonly Glyph Glyph;

        /// <summary>How many instances the word was authored to read as. Clamping this is a caller's
        /// business; the attack rig's ornament budget is far tighter than an aura's.</summary>
        public readonly int Count;

        /// <summary>World size of one decorator. Travelling glyphs run larger because they are read
        /// in motion and for a fraction of a second; clinging ones are read at leisure.</summary>
        public readonly float Scale;

        public Entry(Family family, Glyph glyph, int count, float scale)
        { Family = family; Glyph = glyph; Count = count; Scale = scale; }

        /// <summary>The shared immutable mesh for this entry's silhouette. Delegates to
        /// <see cref="MeshFor(Glyph)"/> rather than holding one, so the cache stays the single place
        /// a glyph mesh is ever built.</summary>
        public Mesh Mesh => MeshFor(this.Glyph);
    }

    /// <summary>
    /// The vocabulary, covering every `sibling` the rows actually ship across both elements and
    /// statuses. Anything else resolves to nothing — see the class comment.
    /// </summary>
    private static readonly Dictionary<string, Entry> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["flame"]    = new Entry(Family.Rise,   Glyph.Tongue,   5, 0.17f),
        ["bloom"]    = new Entry(Family.Rise,   Glyph.Petal,    4, 0.15f),
        ["glow"]     = new Entry(Family.Rise,   Glyph.Orb,      5, 0.11f),
        ["stars"]    = new Entry(Family.Rise,   Glyph.Star,     4, 0.13f),

        ["drip"]     = new Entry(Family.Fall,   Glyph.Teardrop, 5, 0.11f),
        ["rot"]      = new Entry(Family.Fall,   Glyph.Clot,     4, 0.14f),
        ["dust"]     = new Entry(Family.Fall,   Glyph.Orb,      6, 0.07f),
        ["sediment"] = new Entry(Family.Fall,   Glyph.Flake,    5, 0.12f),

        ["crystal"]  = new Entry(Family.Cling,  Glyph.Shard,    6, 0.17f),
        ["hexshell"] = new Entry(Family.Cling,  Glyph.Plate,    6, 0.19f),
        ["vines"]    = new Entry(Family.Cling,  Glyph.Strand,   5, 0.19f),
        ["crack"]    = new Entry(Family.Cling,  Glyph.Fork,     4, 0.17f),

        ["bolt"]     = new Entry(Family.Travel, Glyph.Zigzag,   3, 0.22f),
        ["streak"]   = new Entry(Family.Travel, Glyph.Dash,     4, 0.22f),
        ["wake"]     = new Entry(Family.Travel, Glyph.Chevron,  3, 0.22f),
        ["ripple"]   = new Entry(Family.Travel, Glyph.Hoop,     3, 0.20f),
        ["swirl"]    = new Entry(Family.Travel, Glyph.Curl,     4, 0.19f),
        ["mist"]     = new Entry(Family.Travel, Glyph.Puff,     4, 0.24f),
        ["wisp"]     = new Entry(Family.Travel, Glyph.Comma,    3, 0.20f),
    };

    /// <summary>Resolve a sibling word. False means DRAW NOTHING — never a fallback glyph. A null or
    /// empty word is the same answer as an unrecognised one, because an element that ships no
    /// sibling has authored "this sheds nothing" just as deliberately as one that ships a word.</summary>
    public static bool TryLookup(string? sibling, out Entry entry)
    {
        if (sibling is null) { entry = default; return false; }
        return Words.TryGetValue(sibling, out entry);
    }

    /// <summary>Whether a word is in the vocabulary at all, without building anything. Separate from
    /// <see cref="TryLookup"/> for the caller that must distinguish "I deliberately draw nothing for
    /// this word" from "I have not adopted this word yet" — those two states look identical on
    /// screen and confusing them re-creates the silent-default failure this vocabulary exists to
    /// prevent.</summary>
    public static bool Knows(string? sibling) => sibling is not null && Words.ContainsKey(sibling);

    /// <summary>Every word the rows may ship. Exposed so a coverage test can assert the vocabulary
    /// against the sibling column of the shipped visual rows in BOTH directions — the guard the
    /// three-drifted-shape-tables defect lacked.</summary>
    public static IReadOnlyCollection<string> KnownWords => Words.Keys;

    /// <summary>Glyph meshes are immutable — colour rides on the instances — so one mesh per
    /// silhouette is shared by every aura AND every attack in the session instead of rebuilt per
    /// consumer. This cache is the reason the vocabulary had to be lifted whole rather than copied:
    /// two caches of the same 18 meshes is two chances for one of them to drift.</summary>
    private static readonly Dictionary<Glyph, Mesh> GlyphCache = new();

    private const float TubeStroke = 0.085f;   // in glyph-local units; the instance scale shrinks it
    private const int TubeRingVerts = 4;       // decorators are small and many; 4 is the honest count

    public static Mesh MeshFor(Glyph g)
    {
        if (GlyphCache.TryGetValue(g, out var cached)) return cached;
        var m = BuildGlyph(g);
        GlyphCache[g] = m;
        return m;
    }

    /// <summary>
    /// Every silhouette is built from the SAME primitives the skill assemblies use — <see cref="Gen"/>
    /// curves bent by <see cref="Deform"/> and swept by <see cref="TubeMesh"/>, or a Godot primitive
    /// where the thing genuinely is a blob. One material for decorators and skill geometry alike is
    /// what stops the aura layer from looking bolted on.
    ///
    /// All glyphs are authored around unit size in a local frame where +X is OUTWARD from the body,
    /// +Y is up and +Z runs along the ring; the instance transform scales and turns them. An attack
    /// consumer reads that frame as +X outward along reach, +Z lateral — the same three axes the rig
    /// already works in, which is why no glyph had to be re-authored to be shared.
    /// </summary>
    private static Mesh BuildGlyph(Glyph g)
    {
        switch (g)
        {
            case Glyph.Tongue:
            {
                // A strand standing off the body and leaning away from it. Bow displaces the middle
                // and pins the ends, so standing it up turns that bow into the lean.
                var s = Gen.Beam(1.1f, 10);
                Deform.Bow(s, 0.26f, Vector3.Up);
                Deform.Rotate(s, Vector3.Back, -90f);
                return Tube(s);
            }
            case Glyph.Petal:
            {
                // A flower head: a flat ring with a whole number of lobes around it.
                var s = Gen.Circle(0.42f, 12);
                Deform.Wave(s, 0.16f, 5f, Vector3.Up);
                return Tube(s);
            }
            case Glyph.Star:
            {
                // Spokes fanned about the outward axis, so the asterisk presents its face.
                var s = new Scaffold();
                for (var k = 0; k < 3; k++)
                {
                    var spoke = Gen.Beam(1.0f, 2);
                    Deform.Rotate(spoke, Vector3.Back, 90f);
                    Deform.Rotate(spoke, Vector3.Right, k * 60f);
                    s.Append(spoke);
                }
                return Tube(s);
            }
            case Glyph.Clot:
            {
                // A lumpy closed blob — rot reads as something congealed, not something clean.
                var s = Gen.Circle(0.38f, 9);
                Deform.Wave(s, 0.20f, 3f, Vector3.Up);
                return Tube(s);
            }
            case Glyph.Flake:
            {
                // A flat oblong scrap settling out of suspension.
                var s = Gen.Circle(0.45f, 4);
                s.Map(p => new Vector3(p.X * 1.3f, p.Y, p.Z * 0.7f));
                return Tube(s);
            }
            case Glyph.Shard:
            {
                // Stood upright into the outward-facing plane, then stretched tall and narrow. The
                // stretch is baked here rather than applied per instance so the transform stays a
                // pure rotation and the glyph cannot shear as it turns around the ring.
                var s = Gen.Circle(0.40f, 4);
                Deform.Rotate(s, Vector3.Back, 90f);
                s.Map(p => new Vector3(p.X, p.Y * 1.7f, p.Z * 0.55f));
                return Tube(s);
            }
            case Glyph.Plate:
            {
                // The hex of a shell, presenting its face outward — the one silhouette in this set
                // that is meant to look manufactured.
                var s = Gen.Circle(0.50f, 6);
                Deform.Rotate(s, Vector3.Back, 90f);
                return Tube(s);
            }
            case Glyph.Strand:
            {
                // A serpentine climbing the ring. Rotating about the ring's own axis leaves the
                // serpentine where it was put, across the tangent.
                var s = Gen.Beam(1.15f, 12);
                Deform.Wave(s, 0.13f, 2f, Vector3.Back);
                Deform.Rotate(s, Vector3.Back, -90f);
                return Tube(s);
            }
            case Glyph.Fork:
            {
                // A split lying flat ON the ring, with a branch — the difference between a crack and
                // a bolt is that a crack is in the surface and stays there.
                var s = Gen.Beam(0.9f, 2);
                var branch = Gen.Beam(0.5f, 2);
                Deform.Rotate(branch, Vector3.Up, 38f);
                Deform.Translate(branch, new Vector3(0.18f, 0f, 0.10f));
                s.Append(branch);
                return Tube(s);
            }
            case Glyph.Zigzag:
            {
                // Near-vertical and leaning into its travel.
                var s = Gen.Beam(1.0f, 7);
                Deform.Wave(s, 0.20f, 2f, Vector3.Back);
                Deform.Rotate(s, Vector3.Back, -76f);
                return Tube(s);
            }
            case Glyph.Dash:
            {
                // Laid along the tangent, so it points where it is going.
                var s = Gen.Beam(1.25f, 2);
                Deform.Rotate(s, Vector3.Up, 90f);
                return Tube(s);
            }
            case Glyph.Chevron:
            {
                // An arc turned to open backwards along the tangent — the shape water leaves behind.
                var s = Gen.Arc(0.50f, 0.85f, 7);
                Deform.Rotate(s, Vector3.Up, 90f);
                return Tube(s);
            }
            case Glyph.Hoop:
                return Tube(Gen.Circle(0.50f, 14));

            case Glyph.Curl:
            {
                // An arc lifted in the middle: a curl rather than a flat crescent.
                var s = Gen.Arc(0.42f, 2.3f, 14);
                Deform.Bow(s, 0.30f, Vector3.Up);
                return Tube(s);
            }
            case Glyph.Comma:
            {
                var s = Gen.Beam(0.9f, 8);
                Deform.Bow(s, 0.32f, Vector3.Up);
                Deform.Rotate(s, Vector3.Back, -55f);
                return Tube(s);
            }
            case Glyph.Teardrop:
                // Height beyond twice the radius elongates a sphere, which is the whole glyph.
                return new SphereMesh { Radius = 0.34f, Height = 1.10f, RadialSegments = 6, Rings = 3 };

            case Glyph.Puff:
                return new SphereMesh { Radius = 0.55f, Height = 0.50f, RadialSegments = 6, Rings = 3 };

            case Glyph.Orb:
            default:
                return new SphereMesh { Radius = 0.42f, Height = 0.84f, RadialSegments = 6, Rings = 3 };
        }
    }

    private static Mesh Tube(Scaffold s) => TubeMesh.Build(s.Curves, TubeStroke, TubeRingVerts);
}
