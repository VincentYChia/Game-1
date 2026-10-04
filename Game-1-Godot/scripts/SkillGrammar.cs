using Godot;
using Game1.Core.Data;

namespace Game1.Godot;

/// <summary>Where a skill's assembly is anchored in the world.</summary>
public enum SkillPlacement { Self, Target, Area, Node }

/// <summary>A derived skill effect: the assembly, where it goes, and how long it lives.</summary>
public sealed class SkillVisual
{
    public VisualSpec Spec = new();
    public SkillPlacement Placement = SkillPlacement.Self;
    public float Radius = 1.2f;
    public float LifetimeS = 0.9f;
    public bool Pulses;
    public string Archetype = "structure";
    /// <summary>The element's own motion word, applied as a lifetime drift by the renderer.</summary>
    public string Motion = "out";
    /// <summary>How the payload reaches where it goes. None for anything centred on the caster.</summary>
    public DeliveryKind Delivery = DeliveryKind.None;
    /// <summary>Tiles per second for the journey — distance has to cost time or it means nothing.</summary>
    public float TravelSpeed = 16f;
    /// <summary>The tree sentence, for the SKILLFX_DUMP diagnostic. Presentation only.</summary>
    public string Sentence = "";
}

/// <summary>
/// EVERY SKILL LOOKS LIKE ITSELF — derived, not authored.
///
/// The problem this replaces: `VfxDirector` resolved a skill's look from `combatTags`, looking for
/// "circle" / "beam" / "cone". **Not one of the thirty shipped skills has a combat tag.** So all
/// thirty fell through to the same self-ring, in the same neutral blue. A grammar built to permute
/// forty elements into tens of thousands of effects was, in the actual game, drawing one effect.
///
/// The data was there the whole time; it just was not the combat-geometry vocabulary the director
/// was looking for. A skill ships with an effect TYPE (the verb), a CATEGORY (the domain), a
/// MAGNITUDE, a TARGET, a DURATION, a TIER and a RARITY. Those are closed vocabularies, and they
/// multiply:
///
///   10 verbs x 12 domains x 3 magnitudes x 4 placements x 5 durations x 6 rarities
///
/// which is the rows-as-product principle paying out: about forty rows of table below, no
/// per-skill authoring at all, and adding a skill costs nothing.
///
/// Each axis owns exactly one thing, so they compose instead of fighting:
///
///   VERB       -> the GESTURE. What the magic DOES: generator, deformation, echo signature.
///   DOMAIN     -> the PALETTE, via the shared visual rows (so a new element is still a JSON row).
///   MAGNITUDE  -> amplitude: size, echo count, brightness.
///   TARGET     -> placement and the field's scale.
///   DURATION   -> lifetime, and whether it pulses or snaps.
///   TIER+RARITY-> ornament depth, so a legendary skill visibly IS one.
///
/// And then the part that matters most for "stop looking copy-pasted": a deterministic per-skill
/// SEED perturbs the details. Two skills sharing a verb and a domain still differ in their echo
/// step, their bind counts, their stagger and their spin, because those are drawn from a hash of the
/// skill id. Same skill, same look, every time; different skills, never quite the same. This is the
/// theory's invisibility rule applied across the catalogue rather than within one effect.
/// </summary>
public static class SkillGrammar
{
    // ---- the seed: deterministic micro-variation -------------------------------------------------
    //
    // Every draw comes from StableSeed (FNV-1a over the skill id, then xorshift32). A hash rather than
    // a random source because the same skill must look identical every cast and across sessions - a
    // skill whose shape changed on each use would read as a glitch, not as variety. This class used to
    // carry a private, byte-identical copy of that stream; AttackRig carried another and creature
    // bodies needed a third, so it was extracted (spec D33). The shared struct is bit-identical to the
    // old copy, which is why every skill's derived shape is unchanged by the move.

    // ---- the tables ------------------------------------------------------------------------------

    /// <summary>
    /// DOMAIN -> palette. Keys are rows in Definitions.JSON/visual-rows.json, never literals, so hue
    /// and archetype stay one edit away and a new element remains a JSON row.
    ///
    /// The domain is the FALLBACK, not the last word: a skill that names its own element overrides
    /// this before the row is resolved (see <see cref="DeclaredElement"/>). Do not try to fix a
    /// mis-coloured skill by bending a domain here — a domain serves every skill filed under it, and
    /// `defense` legitimately means the blue ward for battle_stance while meaning green for a heal.
    /// </summary>
    private static string Palette(string category) => category switch
    {
        "mining" => "earth",          // ore-brown
        "forestry" => "heal",         // living green
        "damage" => "fire",
        "defense" => "shield",
        "durability" => "crushing",   // bone/stone, the colour of repair
        "movement" => "air",
        "smithing" => "lightning",    // sparks off the anvil
        "alchemy" => "poison",        // acid
        "engineering" => "energy",
        "refining" => "frost",        // the cold, clean ingot
        "fishing" => "water",
        "enchanting" => "arcane",
        "combat" => "slashing",
        // An unmapped domain is a CONTENT question. Arcane is a legible neutral, and the
        // SKILLFX_DUMP diagnostic lists every category in use so a new one is noticed rather than
        // silently absorbed — which is exactly how thirty skills came to share one look.
        _ => "arcane",
    };

    /// <summary>
    /// The element word this skill paints with - the same answer <see cref="Derive"/> reaches, made
    /// available on its own so a caller that needs only the element does not have to build a whole
    /// assembly to read one string off it.
    ///
    /// It exists because the thing that actually deals an area skill's damage - the expanding
    /// carrier - is spawned by CombatWorld, not by the director, and it was being drawn with a
    /// hardcoded "physical". A fire meteor put up an orange assembly and then swept a plain white
    /// ring through it, which is the same class of lie as drawing an effect in the wrong place: the
    /// picture and the damage disagreeing about what they are.
    /// </summary>
    public static string ElementFor(SkillDefinition def)
        => DeclaredElement(TagList(def.Tags)) ?? Palette(def.EffectCategory);

    /// <summary>MAGNITUDE -> amplitude. Three rows; everything downstream scales off them.</summary>
    private static (float Size, int Echo, float Intensity) Amplitude(string magnitude) => magnitude switch
    {
        "minor" => (0.72f, 0, 0.70f),
        "moderate" => (0.86f, 0, 0.82f),
        "extreme" => (1.28f, 2, 1.10f),
        _ => (1.00f, 1, 0.94f),        // "major"
    };

    /// <summary>DURATION -> time. Instant snaps; long dwells and breathes.</summary>
    private static (float Lifetime, bool Pulses) Timing(string duration) => duration switch
    {
        "instant" => (0.55f, false),
        "brief" => (0.70f, false),
        "moderate" => (1.05f, false),
        "long" => (1.55f, true),
        "extended" => (2.10f, true),
        _ => (0.90f, false),
    };

    /// <summary>TARGET -> where it happens, and how big the field is around that point.</summary>
    private static (SkillPlacement Where, float Radius) Field(string target) => target switch
    {
        "enemy" => (SkillPlacement.Target, 0.95f),
        "area" => (SkillPlacement.Area, 2.60f),
        "resource_node" => (SkillPlacement.Node, 0.80f),
        _ => (SkillPlacement.Self, 1.20f),
    };

    // SHAPE -> silhouette no longer lives here. It was a private switch over eighteen words, one of
    // three hand-written copies of the same table (this one, ImpactBurst's rim, SweptAttack's blade),
    // and between them they left the eight words the rows actually ship but none of them knew --
    // cracked, drag, drooped, droplet, missing, rounded, starburst, tendril -- falling through to a
    // plain circle with no silhouette channel at all. The table is data now: VisualRows.ShapeFor,
    // read in Derive. Do not reintroduce a fourth copy; that drift is the whole defect.

    /// <summary>
    /// The path anchor a generator actually names. Each one produces a differently named curve --
    /// RIM, SPINE, ARC-EDGE -- and a bind whose anchor matches no curve resolves to nothing at all,
    /// SILENTLY: the decoration is simply absent and nobody is told. Hardcoding "RIM" was safe only
    /// while every gesture was a ring, which is exactly what stopped being true below.
    /// </summary>
    private static string RimOf(GenKind gen) => gen switch
    {
        GenKind.Beam => "SPINE",
        GenKind.Arc => "ARC-EDGE",
        _ => "RIM",
    };

    /// <summary>The single anchor at an assembly's heart. A beam has no middle worth decorating, so
    /// its focus goes on the TIP -- that is where a pierce actually lands.</summary>
    private static string CoreOf(GenKind gen) => gen == GenKind.Beam ? "TIP" : "CENTER";

    /// <summary>
    /// Whether a generator's path can carry an ORBITER. An orbiter advances its path parameter
    /// without bound and only a CLOSED curve wraps; an open one clamps, so a mote bound to a beam or
    /// an arc slides to the far end on the first beat and parks there for the rest of the effect.
    /// Asking first turns that into a static decoration rather than a dead one.
    /// </summary>
    private static bool Orbitable(GenKind gen) => gen == GenKind.Circle;

    /// <summary>
    /// DELIVERY: how the payload gets there.
    ///
    /// Derived from the same three things a player would use to guess it — whether the spell is aimed
    /// at all, what verb it is, and how its element moves. A lance extends, a slam falls, a shockwave
    /// races the ground, everything else flies.
    ///
    /// Self-targeted skills get <see cref="DeliveryKind.None"/> and that is not a gap: a buff on your
    /// own body has no journey, and inventing one would put a travelling mote on screen that lands
    /// where nothing happens.
    /// </summary>
    private static (DeliveryKind Kind, float Speed) Delivery(string verb, string target,
                                                             string motion, string shape)
    {
        if (target == "self") return (DeliveryKind.None, 0f);

        // A beam-shaped element or a piercing verb draws a LINE between two points; it does not
        // throw anything. The tip is the contact.
        if (verb == "pierce" || shape == "beam") return (DeliveryKind.Lance, 40f);

        switch (verb)
        {
            case "devastate":
                // A shockwave belongs on the ground unless its element falls, in which case it lands.
                return motion == "down" ? (DeliveryKind.Descend, 0f) : (DeliveryKind.Rush, 13f);
            case "elevate":
            case "transcend":
                return (DeliveryKind.Descend, 0f);
        }

        if (target == "area")
            return motion == "down" ? (DeliveryKind.Descend, 0f) : (DeliveryKind.Lob, 10f);

        // Gentle verbs drift over rather than being fired.
        if (verb is "restore" or "enrich" or "regenerate") return (DeliveryKind.Lob, 8f);

        return (DeliveryKind.Bolt, motion == "out" ? 20f : 15f);
    }

    // The rarity vocabulary lives in Core now (WEAPON_INTEGRATION_SPEC D18): weapon grades rank the same
    // words, and a second private switch here is how "is mythic a rarity?" would get two answers. Rank is
    // this method's old body moved verbatim (exact, case-sensitive, uncommon 1 ... mythic 5, else 0), so
    // every skill ranks as before and SKILLFX_DUMP is byte-identical. Skills still spend the rank on
    // STRUCTURE (the bind layer below); weapons spend it on amplitude only - one vocabulary, two channels.
    private static int RarityRank(string rarity) => Game1.Core.Vfx.Rarity.Rank(rarity);

    // ---- the ten gestures ------------------------------------------------------------------------

    /// <summary>
    /// VERB -> gesture. Ten rows, each a different shape of motion, because the verb is the thing a
    /// player actually reads: fortifying should not look like piercing regardless of what colour
    /// either happens to be.
    ///
    /// Sizes here are relative to 1.0 and get scaled by the field radius afterwards, so a gesture
    /// works identically as a ring round the player or a footprint across an area.
    /// </summary>
    private static VisualSpec Gesture(string verb, ref StableSeed rng, int echoBonus)
    {
        var spin = rng.Range(-18f, 18f);     // every assembly sits at its own angle
        switch (verb)
        {
            // Power flowing INTO the caster: rings that climb and tighten, motes riding them up.
            case "empower":
                return new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 1f,
                    EchoCount = 4 + echoBonus, EchoAxis = Vector3.Up,
                    EchoStepDeg = rng.Range(14f, 26f) + spin,
                    EchoStride = new Vector3(0, rng.Range(0.20f, 0.32f), 0),
                    EchoScaleStep = rng.Range(0.80f, 0.90f),
                    EchoTimeStep = rng.Range(0.06f, 0.12f),
                    Binds =
                    {
                        new BindSpec { Mode = BindMode.Along, Anchor = "RIM", Count = rng.Int(4, 6), Scale = 0.15f },
                    },
                };

            // Speed: sweep segments thrown round the caster in sequence, a stacked shadow climbing
            // with them, and a small counter-running core at the middle.
            //
            // An ARC rather than a ring, because haste is a thing that PASSES -- and because nine of
            // these ten verbs used to return GenKind.Circle, which left the channel a player reads
            // first (the gross gesture) carrying almost none of the differentiation while the echo
            // parameters, the weakest axis, carried all of it. The step closes the ring at 360/n so a
            // caster-centred buff still surrounds the caster: the dashes are partial, the reach is not.
            //
            // The orbiters move to a closed CORE ring because an arc cannot carry one (see Orbitable).
            case "quicken":
            {
                var dashes = 3 + echoBonus;
                return new VisualSpec
                {
                    Gen = GenKind.Arc, Size = 1f,
                    EchoCount = dashes, EchoAxis = Vector3.Up,
                    EchoStepDeg = 360f / dashes + rng.Range(-4f, 4f) + spin * 0.1f,
                    EchoStride = new Vector3(0, rng.Range(0.05f, 0.12f), 0),
                    EchoScaleStep = rng.Range(0.97f, 1.04f),
                    EchoTimeStep = rng.Range(0.05f, 0.10f),
                    Binds =
                    {
                        new BindSpec
                        {
                            Mode = BindMode.At, Anchor = "CENTER", Scale = 0.34f,
                            Child = new VisualSpec
                            {
                                Gen = GenKind.Circle, Size = 1f,
                                Binds =
                                {
                                    new BindSpec
                                    {
                                        Mode = BindMode.Along, Anchor = "RIM",
                                        Count = rng.Int(2, 4), Scale = 0.38f,
                                        Orbit = true, OrbitSpeed = rng.Range(1.1f, 1.8f) * rng.Sign(),
                                    },
                                },
                            },
                        },
                    },
                };
            }

            // A shell: ribs stood on edge and carried round the vertical into a cage.
            //
            // Ribs rather than whole rings -- a shell is MADE of ribs, and a tilted arc is one piece
            // of it, so the same identity now arrives through a different generator instead of through
            // a fifth arrangement of circles. The echo closes the full 360 (the old 180/n was right
            // only because a ring echoed half a turn already covers itself; an arc does not).
            case "fortify":
            {
                var ribs = 4 + echoBonus;
                return new VisualSpec
                {
                    Gen = GenKind.Arc, Size = 1f, TiltDeg = 90f,
                    EchoCount = ribs, EchoAxis = Vector3.Up,
                    EchoStepDeg = 360f / ribs + rng.Range(-5f, 5f),
                    EchoTimeStep = rng.Range(0.04f, 0.09f),
                    Binds =
                    {
                        new BindSpec { Mode = BindMode.At, Anchor = "CENTER", Scale = 0.34f,
                                       Child = new VisualSpec { Gen = GenKind.Point } },
                    },
                };
            }

            // Healing: motes drawn inward onto a bright core.
            case "restore":
                return new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 1f,
                    EchoCount = 2 + echoBonus, EchoStepDeg = spin,
                    EchoStride = new Vector3(0, rng.Range(0.10f, 0.20f), 0),
                    EchoScaleStep = rng.Range(0.72f, 0.84f),
                    EchoTimeStep = rng.Range(0.10f, 0.18f),
                    Binds =
                    {
                        new BindSpec
                        {
                            Mode = BindMode.Along, Anchor = "RIM", Count = rng.Int(6, 9), Scale = 0.12f,
                            Orbit = true, OrbitSpeed = rng.Range(-0.55f, -0.25f),
                        },
                        new BindSpec { Mode = BindMode.At, Anchor = "CENTER", Scale = 0.42f,
                                       Child = new VisualSpec { Gen = GenKind.Point, Colour = "holy" } },
                    },
                };

            // Abundance: a radial echo with a constant offset opens the ring into petals.
            case "enrich":
                return new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 0.42f,
                    EchoCount = 6 + echoBonus, EchoAxis = Vector3.Up,
                    EchoStepDeg = 360f / (6 + echoBonus),
                    EchoOffset = new Vector3(rng.Range(0.66f, 0.82f), 0, 0),
                    EchoTimeStep = rng.Range(0.03f, 0.07f),
                    Binds =
                    {
                        new BindSpec { Mode = BindMode.At, Anchor = "CENTER", Scale = 0.5f,
                                       Child = new VisualSpec { Gen = GenKind.Point, Colour = "holy" } },
                    },
                };

            // A lance: a straight beam with sparks down the shaft and a burst at the point.
            case "pierce":
                return new VisualSpec
                {
                    Gen = GenKind.Beam, Size = 1f,
                    TwistDeg = rng.Range(-25f, 25f),
                    EchoCount = 1 + echoBonus, EchoAxis = Vector3.Forward,
                    EchoStepDeg = rng.Range(20f, 45f),
                    Binds =
                    {
                        new BindSpec { Mode = BindMode.Along, Anchor = "SPINE", Count = rng.Int(5, 8), Scale = 0.14f },
                        new BindSpec { Mode = BindMode.At, Anchor = "TIP", Scale = 0.42f },
                    },
                };

            // Lift: a climbing spiral of ribs, each bowed so it carries rather than merely stacks.
            //
            // The rings this used to stack were whole and closed, which reads as a STACK standing
            // still; a rib is a piece of something on its way somewhere, which is what a lift is. The
            // third generator change, for the same reason as the two above.
            case "elevate":
                return new VisualSpec
                {
                    Gen = GenKind.Arc, Size = 0.62f,
                    Bow = rng.Range(0.10f, 0.20f),
                    EchoCount = 9 + echoBonus * 2, EchoAxis = Vector3.Up,
                    EchoStepDeg = rng.Range(28f, 40f),
                    EchoStride = new Vector3(0, rng.Range(0.16f, 0.24f), 0),
                    EchoScaleStep = rng.Range(0.93f, 0.98f),
                    EchoTimeStep = rng.Range(0.05f, 0.09f),
                };

            // Over time: concentric shells, each a beat behind the last.
            case "regenerate":
                return new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 0.55f,
                    EchoCount = 3 + echoBonus, EchoStepDeg = spin,
                    EchoScaleStep = rng.Range(1.35f, 1.55f),
                    EchoTimeStep = rng.Range(0.26f, 0.40f),
                    Binds =
                    {
                        new BindSpec { Mode = BindMode.Along, Anchor = "RIM", Count = rng.Int(5, 8), Scale = 0.11f },
                    },
                };

            // A shockwave: a rippled rim thrown outward, with a second front behind it.
            case "devastate":
                return new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 0.78f,
                    WaveAmp = rng.Range(0.10f, 0.20f), WaveFreq = rng.Int(5, 9),
                    EchoCount = 2 + echoBonus, EchoStepDeg = rng.Range(10f, 30f) + spin,
                    EchoScaleStep = rng.Range(1.25f, 1.45f),
                    EchoTimeStep = rng.Range(0.12f, 0.22f),
                    Binds =
                    {
                        new BindSpec { Mode = BindMode.Along, Anchor = "RIM", Count = rng.Int(8, 12), Scale = 0.17f },
                    },
                };

            // The ultimate: an orbital cage with a nucleus — the atom the operator layer was built for.
            case "transcend":
                return new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 1f, TiltDeg = 90f,
                    EchoCount = 3 + echoBonus, EchoAxis = Vector3.Up,
                    EchoStepDeg = 60f + rng.Range(-8f, 8f),
                    EchoTimeStep = 0.33f,
                    Binds =
                    {
                        new BindSpec
                        {
                            Mode = BindMode.Along, Anchor = "RIM", Count = 2, Scale = 0.20f,
                            Orbit = true, OrbitSpeed = rng.Range(0.28f, 0.44f),
                        },
                        new BindSpec { Mode = BindMode.At, Anchor = "CENTER", Scale = 0.45f,
                                       Child = new VisualSpec { Gen = GenKind.Point, Colour = "holy" } },
                    },
                };

            // An unrecognised verb is a CONTENT question, not a crash. A plain ring with the right
            // colour is a truthful "something happened here" rather than a wrong claim about what.
            default:
                return new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 1f,
                    EchoCount = 1 + echoBonus, EchoStepDeg = spin,
                    Binds =
                    {
                        new BindSpec { Mode = BindMode.Along, Anchor = "RIM", Count = rng.Int(4, 7), Scale = 0.13f },
                    },
                };
        }
    }

    // ---- the detail layer ------------------------------------------------------------------------

    /// <summary>
    /// Canonical form of a descriptive tag.
    ///
    /// The shipped vocabulary coins suffixed variants freely -- `damage_boost`, `speed_boost`,
    /// `quality_boost`, `yield_boost` -- and a switch over literals matched NONE of them. Seven
    /// skills got no tag layer at all, including all four a new player starts with, so the first
    /// effects anyone ever casts were the least differentiated things in the catalogue. Stripping the
    /// suffix is what makes the map survive the next coinage; adding four more labels would only have
    /// moved the failure one word along.
    ///
    /// The underscore in the suffix is load-bearing: the bare tag `bonus` ships too, and must not be
    /// stripped to nothing.
    /// </summary>
    private static string Normalise(string raw)
    {
        var t = raw.Trim().ToLowerInvariant();
        return t.EndsWith("_boost", StringComparison.Ordinal) || t.EndsWith("_bonus", StringComparison.Ordinal)
            ? t[..^6]
            : t;
    }

    /// <summary>
    /// An element a skill NAMES, which outranks the domain it files under.
    ///
    /// <see cref="Palette"/> keys on effect.category alone, and all four healing skills file under
    /// `defense` -- which maps to the blue `shield` row. So every heal in the game rendered as a ward,
    /// and the green `heal` row was the body of nothing at all. The category says what a skill is FOR;
    /// these words say what it is MADE OF, which is the more specific claim and the one a player reads
    /// off the screen.
    ///
    /// Deliberately three words, and only words that unambiguously name a row. The rest of the shipped
    /// vocabulary -- survival, mana, efficiency, universal, multi_purpose -- names no element, and
    /// guessing one would be the same fabrication as inventing a tag.
    /// </summary>
    private static string? DeclaredElement(IReadOnlyList<string> tags)
    {
        foreach (var raw in tags)
        {
            string? el = Normalise(raw) switch
            {
                "healing" or "recovery" or "regeneration" => "heal",
                _ => null,
            };
            if (el is not null) return el;
        }
        return null;
    }

    /// <summary>
    /// TAGS perturb the STRUCTURE, not just the palette.
    ///
    /// This is the layer that answers "the small details should not be copy-pasted". The verb gives
    /// nine `quicken` skills the same gross gesture, which is right — a player should learn to read
    /// "this is a haste effect" at a glance. But nine identical hastes in nine different colours is
    /// still nine copies, and it is what the catalogue would look like with the tables above alone.
    ///
    /// So the skill's own descriptive tags reach in and change the shape: an AOE skill spreads, a
    /// CRITICAL one sharpens, an OVER_TIME one falls into a slower rhythm, a BURST one snaps
    /// together, a LUCKY one picks up a scatter of motes. These are the words the content author
    /// already wrote to describe the skill, so the effect ends up agreeing with the tooltip for free.
    ///
    /// Deliberately a partial map. Tags like "efficiency" or "universal" have no honest visual
    /// reading, and inventing one would be decoration pretending to be meaning.
    /// </summary>
    /// <param name="lifetime">
    /// How long the effect lives, which is what bounds the rhythm family below -- the renderer can
    /// only show beats that fall inside it.
    /// </param>
    private static void ApplyTagModifiers(VisualSpec spec, IReadOnlyList<string> tags,
                                          ref StableSeed rng, string palette, float lifetime)
    {
        // Five families are DECIDED here and applied once, after the loop. A family is a single claim
        // about a skill, so it earns a single adjustment -- and two of these used to fire per matching
        // tag and compound multiplicatively, which is a different bug from being wrong: `over_time` +
        // `sustain` stretched the stagger twice and pushed it past the renderer's delay clamp, so the
        // late beats of the two skills whose whole identity is a slow pulse landed on the same frame,
        // and `movement` + `speed` + `mobility` cubed sprint's orbit speed.
        //
        // The other families keep their per-tag accumulation on purpose: three ways of saying "wide"
        // really should read wider, and there is no cap being overrun.
        var rhythm = false;
        var hastened = false;
        var warded = false;
        var braced = false;
        var plain = false;

        foreach (var raw in tags)
        {
            switch (Normalise(raw))
            {
                // Reach: one more copy, thrown wider.
                case "aoe":
                case "destruction":
                    spec.EchoCount += 1;
                    spec.EchoScaleStep *= rng.Range(1.10f, 1.22f);
                    break;

                // Focus: wind the assembly tight and give it a hard point at the centre.
                case "critical":
                case "precision":
                case "finisher":
                case "single_target":
                case "single_hit":
                    spec.TwistDeg += rng.Range(18f, 38f) * rng.Sign();
                    spec.Binds.Add(new BindSpec
                    {
                        Mode = BindMode.At, Anchor = CoreOf(spec.Gen), Scale = 0.30f,
                        Child = new VisualSpec { Gen = GenKind.Point, Size = 1.3f, Colour = palette },
                    });
                    break;

                // Rhythm: the echoes should read as separate beats. Decided here, applied once below.
                case "over_time":
                case "sustain":
                case "regeneration":
                case "time":
                    rhythm = true;
                    break;

                // Snap: collapse the stagger so it all arrives at once.
                case "burst":
                case "instant":
                    spec.EchoTimeStep *= rng.Range(0.20f, 0.45f);
                    break;

                // Fortune: a sparse scatter of motes, never a mechanical count.
                case "luck":
                case "rarity":
                case "quality":
                case "yield":
                case "abundance":
                    spec.Binds.Add(new BindSpec
                    {
                        Mode = BindMode.Along, Anchor = RimOf(spec.Gen),
                        Count = rng.Int(3, 6), Scale = 0.09f,
                        Child = new VisualSpec { Gen = GenKind.Point, Size = 0.8f, Colour = "holy" },
                    });
                    break;

                // Motion: whatever is orbiting should orbit harder. Decided here, applied once below.
                case "speed":
                case "mobility":
                case "movement":
                case "attack_speed":
                    hastened = true;
                    break;

                // Ferocity: ripple the rim so it stops being a clean circle.
                case "berserker":
                case "damage":
                    spec.WaveAmp = Mathf.Max(spec.WaveAmp, rng.Range(0.06f, 0.13f));
                    spec.WaveFreq = rng.Int(4, 8);
                    break;

                // Life: a warm core, whatever the domain colour is.
                case "healing":
                case "recovery":
                    spec.Binds.Add(new BindSpec
                    {
                        Mode = BindMode.At, Anchor = "CENTER", Scale = 0.38f,
                        Child = new VisualSpec { Gen = GenKind.Point, Size = 1.2f, Colour = "heal" },
                    });
                    break;

                // The big ones earn something that MOVES -- where the gesture's own path can carry it.
                // On an open path it could not: the mote would slide to the end and park, which reads
                // as a stuck effect rather than a grand one, so there it becomes a static scatter.
                case "ultimate":
                case "transcendence":
                case "mastery":
                    spec.Binds.Add(new BindSpec
                    {
                        Mode = BindMode.Along, Anchor = RimOf(spec.Gen),
                        Count = rng.Int(2, 3), Scale = 0.16f,
                        Orbit = Orbitable(spec.Gen), OrbitSpeed = rng.Range(0.5f, 0.9f) * rng.Sign(),
                    });
                    break;

                // Armour. `defense` and `damage_reduction` matched nothing at all, so battle_stance --
                // the game's one dedicated armour buff -- made no claim on the screen that it was one.
                case "defense":
                case "damage_reduction":
                    warded = true;
                    break;

                // Resilience: repair and preservation. Same silence as armour until now.
                case "durability":
                case "repair":
                    braced = true;
                    break;

                // The floor of the vocabulary, shipped on exactly the four skills a new player casts
                // first. The honest reading of "basic" is restraint, not decoration.
                case "basic":
                    plain = true;
                    break;
            }
        }

        // Restraint FIRST, so what it strips is one of the gesture's own flourishes rather than a
        // claim another family has just made. The same gesture with one fewer beat and no flourish,
        // so that everything a player learns afterwards reads as MORE.
        if (plain)
        {
            if (spec.Binds.Count > 1) spec.Binds.RemoveAt(spec.Binds.Count - 1);
            // Floor of ONE, not two. A gesture that already echoes once would have been pushed
            // UP to two by a floor of two, so the branch whose whole job is restraint would have
            // made the starter skills bigger than the gesture asked for.
            spec.EchoCount = Mathf.Max(1, spec.EchoCount - 1);
            spec.EchoScaleStep = Mathf.Lerp(spec.EchoScaleStep, 1f, 0.5f);
        }

        // Warding: plates stood up around the rim, so armour reads as something INTERPOSED.
        if (warded)
            spec.Binds.Add(new BindSpec
            {
                Mode = BindMode.Along, Anchor = RimOf(spec.Gen), Count = rng.Int(3, 5), Scale = 0.22f,
                Child = new VisualSpec { Gen = GenKind.Circle, Size = 1f, TiltDeg = 90f },
            });

        // Resilience: a cross-brace through the middle, so preservation reads as REINFORCED rather
        // than merely bright.
        if (braced)
            spec.Binds.Add(new BindSpec
            {
                Mode = BindMode.At, Anchor = CoreOf(spec.Gen), Scale = 0.5f,
                Child = new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 1f, TiltDeg = 90f,
                    EchoCount = 2, EchoAxis = Vector3.Up, EchoStepDeg = 90f,
                },
            });

        // Motion, once and bounded -- and recursively, because a gesture may now carry its live parts
        // on a child (quicken's core ring). A root-only walk would silently drop the layer for exactly
        // the skills the word describes.
        if (hastened) Hasten(spec, rng.Range(1.3f, 1.7f));

        // Rhythm, once and bounded by what the renderer can still SHOW as separate. SkillCast clamps a
        // stagger group's delay to 35% of the lifetime, so a step past that span divided by the copies
        // folds the late copies onto one frame: unbounded, the tag meaning "slow pulse" was deleting
        // the pulse. The floor of 0.10 keeps a snappy gesture from ignoring the tag entirely.
        if (rhythm)
        {
            var gaps = Mathf.Clamp(spec.EchoCount - 1, 1, EchoOp.MaxCopies - 1);
            var beat = Mathf.Max(spec.EchoTimeStep, 0.10f) * rng.Range(1.5f, 2.0f);
            spec.EchoTimeStep = Mathf.Min(beat, 0.35f * Mathf.Max(0.3f, lifetime) / gaps);
        }
    }

    /// <summary>Speed up every orbiter in the tree by one factor, bounded. Past a few laps a second an
    /// orbiter stops reading as a travelling mote and becomes a smear on its own path, which says
    /// nothing about the skill.</summary>
    private static void Hasten(VisualSpec spec, float factor)
    {
        foreach (var b in spec.Binds)
        {
            if (b.Orbit) b.OrbitSpeed = Mathf.Clamp(b.OrbitSpeed * factor, -3.5f, 3.5f);
            Hasten(b.Child, factor);
        }
    }

    /// <summary>Read a skill's descriptive tags out of the raw JSON node.</summary>
    private static List<string> TagList(System.Text.Json.Nodes.JsonNode node)
    {
        var list = new List<string>();
        if (node is System.Text.Json.Nodes.JsonArray arr)
            foreach (var n in arr)
            {
                var v = n?.GetValue<string>();
                if (!string.IsNullOrEmpty(v)) list.Add(v);
            }
        return list;
    }

    // ---- the derivation --------------------------------------------------------------------------

    /// <summary>
    /// Turn a skill definition into the effect it implies. No per-skill data anywhere.
    /// </summary>
    /// <param name="authoritativeRadius">
    /// The radius of the effect's real CARRIER, when it has one. It always wins.
    ///
    /// This parameter used to be an "area radius hint" that only applied to area-targeted skills and
    /// was fed from the skill's <c>combatParams.circle_radius</c>. Not one shipped skill defines
    /// combatParams, so that lookup returned its default of 3.0 for every AoE in the game — while the
    /// damage radius came from SkillRuntime as magnitude x (1 + level + affinity). Two numbers for
    /// one footprint: a moderate nova and an extreme one damaged different areas and drew the same
    /// one, and neither drawing matched its damage at any level.
    ///
    /// Now the only caller that supplies this is the authority that owns the carrier, so a supplied
    /// value overrides the derived one unconditionally. Derivation is for skills with no carrier at
    /// all — where there is nothing located to disagree with.
    /// </param>
    public static SkillVisual Derive(SkillDefinition def, float authoritativeRadius = 0f)
    {
        var rng = new StableSeed(def.SkillId);
        var (sizeK, echoBonus, intensity) = Amplitude(def.EffectMagnitude);
        var (lifetime, pulses) = Timing(def.EffectDuration);
        var (where, baseRadius) = Field(def.EffectTarget);
        var tags = TagList(def.Tags);

        // An element the skill NAMES beats the domain it files under, and is resolved BEFORE the row —
        // so the shape and motion channels agree with the hue, instead of being read off the category
        // the hue was just overruled on.
        var palette = DeclaredElement(tags) ?? Palette(def.EffectCategory);

        var spec = Gesture(def.EffectType, ref rng, echoBonus);

        // The element's own silhouette, out of the shared shape table. Applied BEFORE the tag modifiers
        // so a tag that deliberately ripples the rim (berserker, damage) still wins over the element's
        // baseline. Facets of 0 means SMOOTH by the table's own convention, so the >2 guard is what
        // leaves the Assembler's 48-gon default in place rather than asking it to draw a 0-gon.
        var row = VisualTheme.RowFor(new[] { palette });
        var shape = VisualTheme.Rows.ShapeFor(row.Shape);
        if (shape.Facets > 2) spec.Segments = shape.Facets;
        if (shape.Ripple > 0f && Mathf.IsZeroApprox(spec.WaveAmp))
        { spec.WaveAmp = shape.Ripple; spec.WaveFreq = shape.RippleFreq; }

        // The skill's own descriptive words reach in and bend the shape, BEFORE anything is scaled to
        // the field — so a modifier that changes the echo count also changes what gets sized.
        ApplyTagModifiers(spec, tags, ref rng, palette, lifetime);

        // The field's real size. A carrier's radius is the GAMEPLAY radius, so when one is supplied
        // the drawn footprint and the footprint that hits are literally the same number — the
        // dishonesty this whole system exists to remove, closed by construction rather than by care.
        var radius = authoritativeRadius > 0.1f ? authoritativeRadius : baseRadius * sizeK;

        // THE SPEC STAYS IN UNIT SPACE. The radius used to be multiplied into the root's Size, its
        // EchoOffset and its EchoStride right here — which sized the root ring correctly and sized
        // nothing else at all, because a bound child's scale comes from its own BindSpec. So a
        // level-30 extreme AoE drew an eight-tile hoop decorated with seven-centimetre motes: the
        // ornament channel died exactly where the spectacle should have peaked, and it died quietly.
        // The radius is now handed to Assembler.Build as the ROOT SCALE, which multiplies the whole
        // tree — generator sizes, echo offsets and strides, child scales, point radii, orbiter sizes,
        // stroke width AND the deform amplitudes (Bow, WaveAmp) — so an assembly grows as one object.
        // Re-adding these three lines would apply it twice and draw a radius-3 nova at nine.
        //
        // The deform amplitudes are the one genuine BEHAVIOUR change in that list, and it is kept
        // deliberately. They used to be absolute world displacements applied to an already-sized
        // ring, so an element's rim ripple was a fixed fraction of a tile: a 0.16 scallop read as
        // 16% of a small self-buff's ring and as 5% of a large nova's, and the silhouette channel
        // faded out exactly as the effect got big enough to look at. Relative is what the operator
        // layer specifies (16.2, "amplitude relative to the curve's chord by default"), it is what
        // the authored numbers read as (a fraction, not a distance), and it is the only version that
        // means the same thing at every size and every depth.
        spec.Colour = palette;
        spec.Intensity = intensity;
        Recolour(spec, palette);

        // RARITY IS VISIBLE. Epic and above earn a second layer of structure, so the player can see
        // that a legendary is a legendary without reading a tooltip. It is bounded by the Assembler's
        // own depth and curve caps, so "more ornament" can never become "more cost than the budget
        // allows" — the caps degrade the deepest sub-assembly first.
        var rank = RarityRank(def.Rarity);
        if (rank >= 3 || def.Tier >= 4)
        {
            spec.Binds.Add(new BindSpec
            {
                Mode = BindMode.Along,
                Anchor = RimOf(spec.Gen),
                Count = rng.Int(3, 5),
                Scale = 0.24f,
                Child = new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 1f, Colour = palette,
                    TiltDeg = rng.Range(60f, 90f),
                    EchoCount = 2, EchoStepDeg = rng.Range(50f, 90f),
                },
            });
        }

        // A tier-1 common should be modest; strip a decoration so the low end reads as low.
        else if (rank == 0 && def.Tier <= 1 && spec.Binds.Count > 1)
            spec.Binds.RemoveAt(spec.Binds.Count - 1);

        // THE SILHOUETTE GOES DOWN THE TREE LAST, after every stage that can add a bind. It used to run
        // first, before the tag layer and before the block above — the only two stages that add
        // structure — so the nine epic/legendary/tier-4 skills hung smooth 48-gon rings off a faceted
        // or hexagonal parent: precisely the hexagon-wearing-circular-jewellery failure the push below
        // exists to prevent, committed by the push's own call site.
        PushSilhouette(spec, shape.Facets);

        var motion = string.IsNullOrEmpty(row.Motion) ? "out" : row.Motion;
        var (deliveryKind, deliverySpeed) = Delivery(def.EffectType, def.EffectTarget, motion, row.Shape);

        // THE NOVA CORRECTION. A skill whose effect block says "area" does not necessarily damage an
        // area you choose: devastate + instant + damage resolves through SkillManager.InstantAoe,
        // which hits everything within a radius of the CASTER. Taking the effect block at its word
        // put the assembly at the cursor while the damage happened at the player's feet — one attack
        // drawn in a place it did not occur, which is worse than drawing nothing.
        //
        // The condition is predictable from the definition, so predict it here rather than patching
        // the symptom downstream. The runtime still passes a flag as a backstop, because if this
        // rule and SkillRuntime ever drift the flag is the one telling the truth.
        if (def.EffectType == "devastate" && def.EffectDuration == "instant"
            && def.EffectCategory is "damage" or "combat")
        {
            where = SkillPlacement.Self;
            deliveryKind = DeliveryKind.None;   // the swept ring leaving your feet IS the delivery
            deliverySpeed = 0f;
        }

        // THE DECORATOR SPACING SEED, assigned in ONE place rather than at each of the seventeen
        // sites that construct a BindSpec.
        //
        // The ALONG binder used to walk t = j/k exactly, which is the canonical "this was generated"
        // tell — every shipped skill's motes sat at a perfect 360/n. The binder now jitters that
        // parameter by a hash of (bind seed, bind index, sample index), but a seed left at its
        // default of zero makes every skill in the catalogue jitter the SAME way, which trades one
        // uniform look for another. Seeding here from the skill id keeps two things true at once:
        // the same skill is identical on every cast and across reloads, and no two skills scatter
        // alike. Walking the finished tree rather than seeding at construction is what makes it
        // impossible to add a gesture and forget — a new BindSpec is seeded because it is THERE.
        var bindRng = new StableSeed(def.SkillId + ":binds");
        SeedBinds(spec, ref bindRng);

        return new SkillVisual
        {
            Motion = motion,
            Delivery = deliveryKind,
            TravelSpeed = deliverySpeed,
            Spec = spec,
            Placement = where,
            Radius = radius,
            LifetimeS = lifetime,
            Pulses = pulses,
            Archetype = VisualTheme.ArchetypeFor(new[] { palette }),
            Sentence = spec.Describe(),
        };
    }

    /// <summary>
    /// Walk the finished tree in a fixed order and give every bind its own spacing seed. Fixed order
    /// matters as much as the hash does: the seed a bind receives must depend only on where it sits
    /// in the tree, never on the order the stages happened to add it, or a skill's look would shift
    /// the next time a tag modifier is inserted.
    /// </summary>
    private static void SeedBinds(VisualSpec spec, ref StableSeed rng)
    {
        foreach (var b in spec.Binds)
        {
            b.Seed = rng.Int(1, int.MaxValue - 1);
            SeedBinds(b.Child, ref rng);
        }
    }

    /// <summary>Give every ring in the tree the same silhouette, so an assembly is made of one
    /// material rather than a hexagon wearing circular jewellery.</summary>
    private static void PushSilhouette(VisualSpec spec, int segments)
    {
        if (segments <= 2) return;
        foreach (var b in spec.Binds)
        {
            if (b.Child.Gen == GenKind.Circle) b.Child.Segments = segments;
            PushSilhouette(b.Child, segments);
        }
    }

    /// <summary>
    /// Push the palette down the tree, leaving any child that named its own colour alone.
    ///
    /// The default in <see cref="VisualSpec"/> is "arcane", so a child built without an explicit
    /// colour would otherwise render purple inside an earth-brown assembly — every skill acquiring
    /// the same violet speckle, which is precisely the copy-pasted look being removed. Children that
    /// DO name a colour (a holy core, say) are deliberate accents and are preserved.
    /// </summary>
    private static void Recolour(VisualSpec spec, string palette)
    {
        foreach (var b in spec.Binds)
        {
            if (b.Child.Colour == "arcane") b.Child.Colour = palette;
            Recolour(b.Child, palette);
        }
    }
}
