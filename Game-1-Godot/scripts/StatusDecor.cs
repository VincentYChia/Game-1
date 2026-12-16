using Godot;
using System;

// The VOCABULARY half of this class now lives in DecorGlyphs, so the attack rig can ask the same
// authored question ("what does this element shed?") without knowing an aura exists. Aliased rather
// than qualified because the placement switch below is authored in these exact family names, and
// renaming them at the call site would obscure that they are the row words' own words.
using Family = Game1.Godot.DecorGlyphs.Family;

namespace Game1.Godot;

/// <summary>
/// THE DECORATOR CHANNEL, finally read.
///
/// Every visual row ships a `sibling` word — flame, crystal, drip, rot, bolt, vines, stars, mist,
/// bloom, hexshell, swirl, glow, wake, crack, dust, sediment, streak, ripple, wisp — the loader has
/// always parsed it into <see cref="Game1.Core.Data.VisualRow.Sibling"/>, and until now NOTHING in
/// the repository read it. It is the largest authored vocabulary in the system and it was going
/// nowhere, which is precisely why burning, bleeding and poisoned all read as "a coloured hoop":
/// hue was doing all the work. Hue fails at distance, fails against a bright ground, and fails
/// outright for a colourblind player. A silhouette does not.
///
/// The word itself — its family, its silhouette, how many and how big — is resolved by
/// <see cref="DecorGlyphs"/>, which owns that vocabulary for every consumer of it. THIS class owns
/// the other half: where those instances sit on an aura ring and how they move on it. The split is
/// deliberate and it is one-directional — a glyph on a moving blade sits nothing like a glyph on a
/// ring under a character, so placement could never have been shared, while the word table had to be
/// or a second copy of it would exist within the week.
///
/// The word is turned into a handful of pooled decorator instances arranged on the aura ring, and
/// the word decides BOTH what they look like and how they sit relative to that ring — which is the
/// half that carries the meaning:
///   • RISE  (flame, bloom, glow, stars)              — above the ring, drifting up and away
///   • FALL  (drip, rot, dust, sediment)              — hanging above it, sinking through and below
///   • CLING (crystal, hexshell, vines, crack)        — ON the ring, and staying there
///   • TRAVEL(bolt, streak, wake, ripple, swirl, mist, wisp) — running around it
///
/// Placement is a HASH of the word and the instance index, never RNG: the same status on the same
/// enemy must look the same on every frame and in every session, or the aura shimmers and reads as
/// noise rather than as information.
///
/// An UNKNOWN word draws nothing at all. That is deliberate and it is the whole lesson of this
/// defect: a plausible default — a generic dot for anything unrecognised — is exactly what would
/// let the next dead channel stay dead, because nothing on screen would ever look wrong.
///
/// Cost is one merged glyph mesh drawn as one MultiMesh, so a whole decorated status is a single
/// draw call and a single <see cref="VfxBudget"/> unit at <c>BodyDetail</c> — the same droppable
/// class the ring itself sits in.
/// </summary>
public sealed class StatusDecor
{
    // Where each family travels. Small on purpose: this is a readability cue under a character, not
    // an effect competing with the fight above it.
    private const float RiseFoot = 0.02f;
    private const float RiseSpan = 0.55f;
    private const float FallHead = 0.34f;
    private const float FallDrop = 0.12f;
    /// <summary>How far a hash may push a decorator off its even share of the ring. Even spacing with
    /// a deterministic nudge, rather than pure hash placement, which clusters and reads as a clump.</summary>
    private const float Spread = 0.55f;

    private readonly MultiMeshInstance3D _mmi;
    private MultiMesh? _mm;

    private string _word = "";
    private DecorGlyphs.Entry _plan;
    private float[] _jitter = Array.Empty<float>();

    private VfxBudget.Reservation _budget;
    private bool _reserved;

    private StatusDecor(MultiMeshInstance3D mmi) => _mmi = mmi;

    public static StatusDecor Attach(Node3D parent)
    {
        // Vertex colour as albedo is what lets per-instance colour through: the whole point of one
        // MultiMesh is that rise-and-fade is expressed per decorator without a material each.
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            VertexColorUseAsAlbedo = true,
            AlbedoColor = new Color(1, 1, 1, 1),
        };
        var mmi = new MultiMeshInstance3D { Name = "StatusDecor", MaterialOverride = mat, Visible = false };
        parent.AddChild(mmi);
        return new StatusDecor(mmi);
    }

    /// <summary>True once a known word has been accepted AND the budget granted it — the caller uses
    /// this to know whether <see cref="Animate"/> is worth calling.</summary>
    public bool Active => _reserved && _mm is not null;

    /// <summary>
    /// Adopt a sibling word. Rebuilds only when the word actually changes, because these things live
    /// for the length of a status — seconds — and rebuilding a MultiMesh per frame would spend the
    /// whole budget this class is supposed to be cheap against.
    /// </summary>
    public void Show(string? sibling)
    {
        var word = sibling?.Trim() ?? "";

        // Same word and already drawing, or a word we deliberately draw nothing for: no work. A word
        // the BUDGET refused falls through instead, so it is retried on a later frame rather than
        // being lost for the life of the status because one busy frame said no.
        if (string.Equals(word, _word, StringComparison.OrdinalIgnoreCase) && (Active || !DecorGlyphs.Knows(word)))
            return;

        if (!DecorGlyphs.TryLookup(word, out var plan))
        {
            // An unknown or absent word is NOT a small dot. It is nothing.
            Clear();
            _word = word;
            return;
        }

        _word = word;
        _plan = plan;

        if (!_reserved)
        {
            _budget = VfxBudget.Take(1, VfxBudget.Priority.BodyDetail);
            _reserved = _budget.Granted;
            if (!_reserved) { _mmi.Visible = false; return; }
        }

        _mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = DecorGlyphs.MeshFor(plan.Glyph),
            InstanceCount = plan.Count,
        };
        _mmi.Multimesh = _mm;

        // Hashed once, at adopt time, so the arrangement is fixed for the life of the status rather
        // than re-derived every frame.
        _jitter = new float[plan.Count];
        for (var i = 0; i < plan.Count; i++) _jitter[i] = Hash01(word, i);

        _mmi.Visible = true;
    }

    /// <summary>
    /// Place the decorators for this frame. <paramref name="centre"/> is the ring's animated origin
    /// and <paramref name="radius"/> its animated radius, so the decorators ride the ring's own
    /// motion instead of drifting off it.
    /// </summary>
    public void Animate(Vector3 centre, float radius, float cycle, Color colour, float alpha)
    {
        var mm = _mm;
        if (mm is null || !_reserved) return;

        for (var i = 0; i < _plan.Count; i++)
        {
            var u = _jitter[i];
            var baseAngle = Mathf.Tau * ((i + 0.5f) / _plan.Count) + (u - 0.5f) * Spread;

            var theta = baseAngle;
            var rr = radius;
            var y = 0f;
            var w = 1f;

            switch (_plan.Family)
            {
                case Family.Rise:
                {
                    // Staggered by the same hash that placed it, so five tongues of flame are five
                    // separate events rather than one wall moving in lockstep.
                    var c = Frac(cycle + u);
                    rr = radius * (1f + 0.08f * c);
                    y = RiseFoot + RiseSpan * c;
                    w = Mathf.Sin(Mathf.Pi * c);
                    break;
                }
                case Family.Fall:
                {
                    var c = Frac(cycle + u);
                    rr = radius * (1f - 0.04f * c);
                    y = FallHead * (1f - c) - FallDrop * c;
                    w = Mathf.Sin(Mathf.Pi * c);
                    break;
                }
                case Family.Cling:
                    // Nothing moves. "Clings" is the information: a shell of crystal or hex plates is
                    // supposed to look FIXED to the body, and any drift would read as the opposite.
                    break;

                case Family.Travel:
                    theta = baseAngle + cycle * Mathf.Tau;
                    break;
            }

            // The decorator faces outward: a hex plate presents its face, a dash lies along the
            // direction it is running, a shard points away from the body. Uniform scale only, so the
            // rotation stays a rotation — any per-axis stretch a glyph needs is baked into its mesh.
            var basis = new Basis(Vector3.Up, -theta).Scaled(Vector3.One * _plan.Scale);
            var pos = centre + new Vector3(Mathf.Cos(theta) * rr, y, Mathf.Sin(theta) * rr);
            mm.SetInstanceTransform(i, new Transform3D(basis, pos));
            mm.SetInstanceColor(i, new Color(colour.R, colour.G, colour.B, Mathf.Clamp(alpha * w, 0f, 1f)));
        }
    }

    /// <summary>
    /// Stop drawing and hand the budget back. Safe to call repeatedly and on every teardown path —
    /// a held reservation released twice corrupts the counters for the rest of the session just as
    /// surely as one never released at all.
    /// </summary>
    public void Clear()
    {
        if (_reserved) { _budget.Release(); _reserved = false; }

        // The MultiMesh resource is left attached but forgotten: clearing the property would be the
        // only place in this class that hands a null to a Godot binding, and the node is hidden and
        // about to be reused by the next status anyway.
        //
        // The validity check is for the one path that reaches here during teardown — the host dying
        // mid-status — where the budget must still be returned even if the node behind it is gone.
        if (GodotObject.IsInstanceValid(_mmi)) _mmi.Visible = false;
        _mm = null;
        _word = "";
        _jitter = Array.Empty<float>();
    }

    private static float Frac(float v) => v - Mathf.Floor(v);

    /// <summary>
    /// FNV-1a over the word plus the index. A hash, never an RNG: two enemies carrying the same
    /// status must be decorated identically, and the same enemy must not re-roll its arrangement
    /// every time the aura is rebuilt — that shimmer is what makes a cue read as noise.
    /// </summary>
    private static float Hash01(string word, int i)
    {
        unchecked
        {
            var h = 2166136261u;
            foreach (var ch in word) { h ^= ch; h *= 16777619u; }
            h ^= (uint)i;
            h *= 16777619u;
            h ^= h >> 15;
            return (h & 0xFFFFFFu) / (float)0x1000000;
        }
    }
}
