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

    /// <summary>
    /// FNV-1a over the skill id. A hash rather than a random source because the same skill must look
    /// identical every cast and across sessions — a skill whose shape changed on each use would read
    /// as a glitch, not as variety.
    /// </summary>
    private struct Seed
    {
        private uint _h;

        public Seed(string key)
        {
            _h = 2166136261u;
            foreach (var ch in key) { _h ^= ch; _h *= 16777619u; }
            if (_h == 0) _h = 0x9E3779B9u;
        }

        /// <summary>xorshift step — next value in [0,1).</summary>
        public float Next()
        {
            _h ^= _h << 13; _h ^= _h >> 17; _h ^= _h << 5;
            return (_h & 0xFFFFFF) / (float)0x1000000;
        }

        public float Range(float lo, float hi) => lo + (hi - lo) * Next();
        public int Int(int lo, int hiInclusive) => lo + (int)(Next() * (hiInclusive - lo + 1)) % (hiInclusive - lo + 1);
        public bool Chance(float p) => Next() < p;
        public int Sign() => Next() < 0.5f ? -1 : 1;
    }

    // ---- the tables ------------------------------------------------------------------------------

    /// <summary>
    /// DOMAIN -> palette. Keys are rows in Definitions.JSON/visual-rows.json, never literals, so hue
    /// and archetype stay one edit away and a new element remains a JSON row.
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

    /// <summary>
    /// SHAPE -> silhouette. The elements ship a shape word each (hex, faceted, chunked, jagged,
    /// wisp...) and until now nothing read it, so frost, shield and earth all drew the same smooth
    /// circle in different colours. Segment count and rim ripple between them cover the whole
    /// vocabulary: a shield is a hexagon, frost is faceted, earth is chunked, fire is jagged.
    /// </summary>
    private static (int Segments, float Wave, int Freq) Silhouette(string shape) => shape switch
    {
        "hex" => (6, 0f, 0),
        "faceted" => (8, 0f, 0),
        "chunked" => (7, 0.07f, 3),
        "runic" => (9, 0f, 0),
        "shattered" => (5, 0.16f, 5),
        "crescent" => (24, 0.22f, 1),      // one deep lobe reads as a crescent
        "wedge" => (3, 0f, 0),
        "spike" => (12, 0.20f, 12),
        "forked" => (10, 0.18f, 5),
        "jagged" => (16, 0.14f, 9),
        "bubbled" => (18, 0.11f, 6),
        "wave" => (28, 0.13f, 4),
        "streaked" => (32, 0.06f, 8),
        "beam" => (36, 0.04f, 3),
        "blunt" => (14, 0f, 0),
        "hollow" => (20, 0.05f, 2),
        "wisp" => (22, 0.15f, 3),
        "radiant" => (24, 0.08f, 12),
        _ => (0, 0f, 0),                   // "rounded" and anything unknown: a true circle
    };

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

    private static int RarityRank(string rarity) => rarity switch
    {
        "uncommon" => 1, "rare" => 2, "epic" => 3, "legendary" => 4, "mythic" => 5, _ => 0,
    };

    // ---- the ten gestures ------------------------------------------------------------------------

    /// <summary>
    /// VERB -> gesture. Ten rows, each a different shape of motion, because the verb is the thing a
    /// player actually reads: fortifying should not look like piercing regardless of what colour
    /// either happens to be.
    ///
    /// Sizes here are relative to 1.0 and get scaled by the field radius afterwards, so a gesture
    /// works identically as a ring round the player or a footprint across an area.
    /// </summary>
    private static VisualSpec Gesture(string verb, ref Seed rng, int echoBonus)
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

            // Speed: a low ring with fast counter-running orbiters and a stacked shadow above it.
            case "quicken":
                return new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 1f,
                    EchoCount = 2 + echoBonus, EchoStepDeg = spin,
                    EchoStride = new Vector3(0, rng.Range(0.08f, 0.18f), 0),
                    EchoScaleStep = rng.Range(1.08f, 1.20f),
                    EchoTimeStep = rng.Range(0.05f, 0.10f),
                    Binds =
                    {
                        new BindSpec
                        {
                            Mode = BindMode.Along, Anchor = "RIM", Count = rng.Int(2, 4), Scale = 0.13f,
                            Orbit = true, OrbitSpeed = rng.Range(1.1f, 1.8f) * rng.Sign(),
                        },
                    },
                };

            // A shell: rings stood on edge and rotated about the vertical into a cage.
            case "fortify":
                return new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 1f, TiltDeg = 90f,
                    EchoCount = 4 + echoBonus, EchoAxis = Vector3.Up,
                    EchoStepDeg = 180f / (4 + echoBonus) + rng.Range(-5f, 5f),
                    EchoTimeStep = rng.Range(0.04f, 0.09f),
                    Binds =
                    {
                        new BindSpec { Mode = BindMode.At, Anchor = "CENTER", Scale = 0.34f,
                                       Child = new VisualSpec { Gen = GenKind.Point } },
                    },
                };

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

            // Lift: a rising helix.
            case "elevate":
                return new VisualSpec
                {
                    Gen = GenKind.Circle, Size = 0.62f,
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
    private static void ApplyTagModifiers(VisualSpec spec, IReadOnlyList<string> tags,
                                          ref Seed rng, string palette)
    {
        foreach (var raw in tags)
        {
            var tag = raw.ToLowerInvariant();
            switch (tag)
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
                        Mode = BindMode.At, Anchor = spec.Gen == GenKind.Beam ? "TIP" : "CENTER",
                        Scale = 0.30f,
                        Child = new VisualSpec { Gen = GenKind.Point, Size = 1.3f, Colour = palette },
                    });
                    break;

                // Rhythm: stretch the stagger so the echoes read as separate beats.
                case "over_time":
                case "sustain":
                case "regeneration":
                case "time":
                    spec.EchoTimeStep = Mathf.Max(spec.EchoTimeStep, 0.10f) * rng.Range(1.5f, 2.0f);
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
                        Mode = BindMode.Along, Anchor = spec.Gen == GenKind.Beam ? "SPINE" : "RIM",
                        Count = rng.Int(3, 6), Scale = 0.09f,
                        Child = new VisualSpec { Gen = GenKind.Point, Size = 0.8f, Colour = "holy" },
                    });
                    break;

                // Motion: whatever is orbiting, orbit it harder.
                case "speed":
                case "mobility":
                case "movement":
                case "attack_speed":
                    foreach (var b in spec.Binds)
                        if (b.Orbit) b.OrbitSpeed *= rng.Range(1.3f, 1.7f);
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

                // The big ones earn something that MOVES.
                case "ultimate":
                case "transcendence":
                case "mastery":
                    spec.Binds.Add(new BindSpec
                    {
                        Mode = BindMode.Along, Anchor = spec.Gen == GenKind.Beam ? "SPINE" : "RIM",
                        Count = rng.Int(2, 3), Scale = 0.16f,
                        Orbit = true, OrbitSpeed = rng.Range(0.5f, 0.9f) * rng.Sign(),
                    });
                    break;
            }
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
        var rng = new Seed(def.SkillId);
        var (sizeK, echoBonus, intensity) = Amplitude(def.EffectMagnitude);
        var (lifetime, pulses) = Timing(def.EffectDuration);
        var (where, baseRadius) = Field(def.EffectTarget);
        var palette = Palette(def.EffectCategory);

        var spec = Gesture(def.EffectType, ref rng, echoBonus);

        // The element's own silhouette. Applied BEFORE the tag modifiers so a tag that deliberately
        // ripples the rim (berserker, damage) still wins over the element's baseline.
        var row = VisualTheme.RowFor(new[] { palette });
        var (segments, wave, freq) = Silhouette(row.Shape);
        if (segments > 2) spec.Segments = segments;
        if (wave > 0f && Mathf.IsZeroApprox(spec.WaveAmp)) { spec.WaveAmp = wave; spec.WaveFreq = freq; }
        PushSilhouette(spec, segments);

        // The skill's own descriptive words reach in and bend the shape, BEFORE anything is scaled to
        // the field — so a modifier that changes the echo count also changes what gets sized.
        ApplyTagModifiers(spec, TagList(def.Tags), ref rng, palette);

        // The field's real size. A carrier's radius is the GAMEPLAY radius, so when one is supplied
        // the drawn footprint and the footprint that hits are literally the same number — the
        // dishonesty this whole system exists to remove, closed by construction rather than by care.
        var radius = authoritativeRadius > 0.1f ? authoritativeRadius : baseRadius * sizeK;

        spec.Size *= radius;
        spec.EchoOffset *= radius;
        spec.EchoStride *= radius;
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
                Anchor = spec.Gen == GenKind.Beam ? "SPINE" : "RIM",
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
