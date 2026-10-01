using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// The grammar is what turns a skill's shipped words into a spec, and its characteristic failure is
/// COLLAPSE: every skill deriving the same assembly while the code reads as though it varies. That
/// has happened here for real - thirty skills once drew the identical effect because the director
/// keyed on a tag family no shipped skill carries - and it is undetectable by inspection, because
/// each individual derivation looks perfectly reasonable.
///
/// So these tests count DISTINCT structures rather than checking any single one, and they do it
/// against the shipped catalogue rather than against fixtures.
/// </summary>
public class SkillGrammarTests
{
    /// <summary>The verbs the gesture table branches on. Held in one place because two tests need
    /// the same list and a drifted copy would silently stop covering a family.</summary>
    private static readonly string[] KnownVerbs =
    {
        "empower", "quicken", "fortify", "restore", "enrich",
        "pierce", "elevate", "regenerate", "devastate", "transcend",
    };

    private static SkillDefinition Def(string verb, string id = "probe_skill") => new()
    {
        SkillId = id, Name = "Probe", Tier = 2, Rarity = "uncommon",
        EffectType = verb, EffectCategory = "offensive", EffectMagnitude = "moderate",
        EffectTarget = "single_enemy", EffectDuration = "instant",
        Tags = new JsonArray("fire"),
    };

    private static SkillDatabase Catalogue()
    {
        var db = new SkillDatabase();
        db.LoadFromFiles(Env.Root);
        Assert.True(db.Loaded, "no skills loaded from the content root");
        Assert.True(db.Skills.Count > 0);
        return db;
    }

    /// <summary>
    /// NO TWO VERBS COLLAPSE TO THE SAME STRUCTURE. Held to one skill id so the per-skill seed is
    /// identical across the ten derivations: anything that separates them is the verb doing work,
    /// not the hash. If two verbs ever produce the same sentence, two families of skill are drawing
    /// the same picture and only the tooltip says otherwise.
    /// </summary>
    [Fact]
    public void EveryVerbDerivesItsOwnStructure()
    {
        Env.Require();
        var seen = new Dictionary<string, string>();
        foreach (var verb in KnownVerbs)
        {
            var sentence = SkillGrammar.Derive(Def(verb)).Spec.Describe();
            var clash = seen.FirstOrDefault(kv => kv.Value == sentence).Key;
            Assert.True(clash is null,
                $"verbs '{verb}' and '{clash}' derive an identical assembly - the gesture channel, which is " +
                "the first thing a player reads, carries no difference between them");
            seen[verb] = sentence;
        }

        // And the gross gesture itself has to vary: if all ten came back as the same generator, they
        // would be distinguishable only by echo parameters, which is the weakest axis there is.
        var gens = KnownVerbs.Select(v => SkillGrammar.Derive(Def(v)).Spec.Gen).Distinct().Count();
        Assert.True(gens >= 3,
            $"all ten verbs resolve to {gens} generator shape(s): the differentiation has fallen into the " +
            "echo parameters again");
    }

    /// <summary>
    /// A verb the table has never heard still has to draw something, and what it draws has to be
    /// BOUND. A fallback that quietly names an anchor its own generator does not publish is the
    /// worst version of this defect: it only fires for content nobody has looked at yet.
    /// </summary>
    [Fact]
    public void AnUnknownVerbStillDerivesAFullyBoundAssembly()
    {
        Env.Require();
        var fallback = SkillGrammar.Derive(Def("sublimate")).Spec;
        Assert.True(fallback.Size > 0f);
        Anchors.AssertAllBindsResolve(fallback, "the fallback gesture");
    }

    /// <summary>
    /// EVERY SHIPPED SKILL BINDS COMPLETELY, checked structurally because the executable check would
    /// kill the host. A grammar rule that names an anchor its own generator does not publish loses a
    /// decorator with nothing on screen to say so - and the grammar picks its anchors through
    /// RimOf / CoreOf, which are exactly the kind of mapping that rots when a new generator lands.
    /// </summary>
    [Fact]
    public void EveryShippedSkillDerivesAFullyBoundAssembly()
    {
        Env.Require();
        var db = Catalogue();
        foreach (var (id, def) in db.Skills)
        {
            var visual = SkillGrammar.Derive(def);
            Anchors.AssertAllBindsResolve(visual.Spec, $"skill '{id}'");
            Assert.True(visual.Radius > 0f, $"skill '{id}' derived a zero radius");
            Assert.False(string.IsNullOrWhiteSpace(visual.Sentence), $"skill '{id}' derived no sentence");
        }
    }

    /// <summary>
    /// The same claim, EXECUTED - every shipped skill actually built, in a process of its own so the
    /// unbound warning cannot take the test host with it. The structural check above proves the
    /// anchor names line up; this proves the assembler agrees, which is a different statement and
    /// the one a player experiences.
    /// </summary>
    [Fact]
    public void EveryShippedSkillBuildsWithNoUnboundBinds()
    {
        var r = Probe.Run("skills");
        Assert.False(r.Crashed,
            $"building the shipped catalogue faulted. A bind that matched nothing ends in GD.PushWarning, " +
            $"which is fatal outside the engine - so this is very likely an unbound decorator.\n{r.Report}");
        Assert.Equal(0, r.ExitCode);
        Assert.True(r.Printed("unbound=0"), $"the catalogue built with unbound decorators.\n{r.Report}");
    }

    /// <summary>
    /// THE CATALOGUE DOES NOT COLLAPSE. Distinct sentences across the shipped skills, counted - the
    /// exact measurement that would have caught thirty skills drawing one effect. A generous floor:
    /// this is a smoke alarm for collapse, not a quota on variety.
    /// </summary>
    [Fact]
    public void TheShippedCatalogueDerivesManyDistinctAssemblies()
    {
        Env.Require();
        var db = Catalogue();
        var sentences = db.Skills.Values.Select(d => SkillGrammar.Derive(d).Spec.Describe()).ToList();
        var distinct = sentences.Distinct().Count();

        Assert.True(distinct >= sentences.Count / 2,
            $"only {distinct} distinct assemblies across {sentences.Count} shipped skills: the grammar is " +
            "collapsing and most skills are drawing somebody else's effect");
    }

    /// <summary>
    /// A DECLARED ELEMENT BEATS THE DOMAIN, AND IT REACHES THE SILHOUETTE. The tag is resolved
    /// before the row is, so the shape and motion channels agree with the hue instead of being read
    /// off the category the hue was just overruled on. Hue alone would be the exact failure the rows
    /// exist to end - one channel doing all the work - reintroduced at the grammar layer.
    ///
    /// Note what this does NOT claim. The declared-element map is deliberately narrow: today it
    /// recognises the healing family and nothing else, so a skill tagged `fire` and filed under an
    /// unmapped category still paints arcane. That is a content question, not a defect, and the test
    /// pins the mechanism rather than a wishful reading of it.
    /// </summary>
    [Fact]
    public void ADeclaredElementBeatsTheDomainAndReachesTheSilhouette()
    {
        Env.Require();

        SkillDefinition Skill(JsonArray tags) => new()
        {
            SkillId = "element_probe", Name = "Probe", Tier = 2, Rarity = "uncommon",
            EffectType = "restore", EffectCategory = "enchanting", EffectMagnitude = "moderate",
            EffectTarget = "self", EffectDuration = "instant", Tags = tags,
        };

        var domain = SkillGrammar.Derive(Skill(new JsonArray())).Spec;
        var declared = SkillGrammar.Derive(Skill(new JsonArray("healing"))).Spec;

        Assert.Equal("arcane", domain.Colour);
        Assert.Equal("heal", declared.Colour);
        Assert.Equal(declared.Colour, SkillGrammar.ElementFor(Skill(new JsonArray("healing"))));

        var domainShape = Env.Rows.ShapeFor(Env.Rows.Resolve(new[] { domain.Colour }).Shape);
        var declaredShape = Env.Rows.ShapeFor(Env.Rows.Resolve(new[] { declared.Colour }).Shape);
        Assert.False(domainShape.IsFallback, $"'{domain.Colour}' has no authored shape profile");
        Assert.False(declaredShape.IsFallback, $"'{declared.Colour}' has no authored shape profile");
        Assert.True(domainShape.Facets != declaredShape.Facets,
            "the two rows now carry the same facet count, so this test can no longer tell whether the " +
            "shape channel moved with the hue");

        Assert.True(domain.Segments != declared.Segments,
            $"both derived a {domain.Segments}-gon although their rows say {domainShape.Facets} and " +
            $"{declaredShape.Facets} facets: the element changed the hue and left the silhouette behind");
    }
}
