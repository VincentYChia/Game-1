using Game1.Core.Content;
using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests;

/// <summary>
/// The modifier stack's segment of a look's canonical text (FOLD_IN 3.3 item 4, task VS2m): <see cref="LookRecipe.ModsHash"/>
/// is written into <see cref="LookRecipe.MeshText"/> as <c>|mods=&lt;16 hex digits&gt;</c> ONLY when some resolution of the
/// look moved a value, so an identity look (every look until the armor adapter, VS3a, sets it) keeps its MeshText, MeshKey
/// and Hash byte for byte, and the game's context may carry the shipped catalog with every <c>[peoplehash]</c> line equal
/// to JC4's. Red on: a segment written at identity (AnIdentityLookWritesNoSegment); a segment left out of MeshText or
/// written in FullText only (AMovedValueMovesTheMeshKeyAndTheHash); a stream without the position or the length
/// (TheModsHashIsTheDocumentedStream).
/// </summary>
public class LookRecipeModsTests
{
    /// <summary>One fixture row that moves the wolf's mane at tier 3 and nothing below it (IdentityTests' ladder).</summary>
    private const string MovingRow = """
        "ladder": { "when": { "category": "beast" }, "strength": "atTier:3", "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 1 } ] }
        """;

    /// <summary>A real resolution of the stack: identity at tier 1 (the row's strength is 0), moved at tier 3.</summary>
    private static Resolution Wolf(int tier) => Resolve(Clean(MovingRow), "wolf", Facts(tier: tier));

    /// <summary>A copy of <paramref name="r"/> with the given segment and every other member carried.</summary>
    private static LookRecipe With(LookRecipe r, ulong? mods) => new()
    {
        KitVersion = r.KitVersion, Race = r.Race, Build = r.Build, Head = r.Head, SkinTone = r.SkinTone,
        AccentTone = r.AccentTone, WingOutDeg = r.WingOutDeg, WingBackDeg = r.WingBackDeg, HairTone = r.HairTone,
        UnderlayerTint = r.UnderlayerTint, Muted = r.Muted, ArmSplayDeg = r.ArmSplayDeg, Pieces = r.Pieces, Held = r.Held,
        Flair = r.Flair, Mark = r.Mark, DevMarker = r.DevMarker, Notices = r.Notices, ModsHash = mods,
    };

    private static LookRecipe Helmed(LookContext ctx)
        => PlayerLook.For(LookTestKit.Equipped(("helmet", LookTestKit.Item("steel_helm"))), new PlayerLookState(null), ctx);

    [Fact]
    public void AnIdentityLookWritesNoSegment()
    {
        // The empty catalog, and the moving row at tier 1 (strength 0), resolve the fixture wolf to identity: no segment.
        var empty = ModifierCatalog.Parse(Designs, Array.Empty<ModifierSource>(), Rows, Registries());
        var id = Resolve(empty, "wolf", Facts(tier: 1));
        Assert.True(id.Identity);
        Assert.Null(LookRecipe.ModsHashOf(new[] { id, id }));
        Assert.Null(LookRecipe.ModsHashOf(new[] { Wolf(1) }));
        Assert.Null(LookRecipe.ModsHashOf(Array.Empty<Resolution>()));

        // A shipped look made through a context that carries the shipped catalog equals the one made without it, byte
        // for byte: carrying the catalog (VS2m) is inert, the engine-free half of the [peoplehash] check.
        var plain = LookTestKit.Shipped.Value;
        var (mods, notices) = LookContext.LoadMods(ContentPaths.TryGetContentRoot()!, plain.Rows);
        Assert.Empty(notices);
        var carried = plain.WithMods(mods);
        foreach (var make in new Func<LookContext, LookRecipe>[] { Helmed, c => Helmed(c.AsPlayer) })
        {
            var (a, b) = (make(plain), make(carried));
            Assert.Null(a.ModsHash);
            Assert.Null(b.ModsHash);
            Assert.DoesNotContain("|mods=", b.FullText(), StringComparison.Ordinal);
            Assert.Equal(a.FullText(), b.FullText());
            Assert.Equal((a.MeshKey, a.Hash), (b.MeshKey, b.Hash));
            // A copy with a null segment is the same look (the init default is the identity).
            Assert.Equal(a.FullText(), With(a, null).FullText());
        }
    }

    [Fact]
    public void AMovedValueMovesTheMeshKeyAndTheHash()
    {
        var moved = Wolf(3);
        Assert.False(moved.Identity);
        var hash = LookRecipe.ModsHashOf(new[] { moved });
        Assert.NotNull(hash);
        var look = Helmed(LookTestKit.Shipped.Value);
        var withMods = With(look, hash);
        // The segment closes MeshText (after the pieces), with ModifierHash.Segment's text, and FullText follows it.
        var segment = "|mods=" + hash!.Value.ToString("x16");
        Assert.Equal(look.MeshText() + segment, withMods.MeshText());
        Assert.StartsWith(withMods.MeshText() + "|splay=", withMods.FullText(), StringComparison.Ordinal);
        Assert.NotEqual(look.MeshKey, withMods.MeshKey);
        Assert.NotEqual(look.Hash, withMods.Hash);
        // Deterministic: the same resolution gives the same segment, from a second resolve of the same facts.
        Assert.Equal(hash, LookRecipe.ModsHashOf(new[] { Wolf(3) }));
    }

    [Fact]
    public void TheModsHashIsTheDocumentedStream()
    {
        // Each non-identity resolution as "<position>:<length>:<canonical text>;", identity ones skipped but counted.
        Resolution R(string text) => new() { CanonicalText = text, Identity = false };
        var id = new Resolution { Identity = true };
        Assert.Equal(LookHash.Fnv1a64("0:2:ab;1:1:c;"), LookRecipe.ModsHashOf(new[] { R("ab"), R("c") }));
        Assert.Equal(LookHash.Fnv1a64("1:2:ab;"), LookRecipe.ModsHashOf(new[] { id, R("ab") }));
        // The same moved text on another piece is another key, and a character moved across the boundary is too.
        Assert.NotEqual(LookRecipe.ModsHashOf(new[] { R("ab"), id }), LookRecipe.ModsHashOf(new[] { id, R("ab") }));
        Assert.NotEqual(LookRecipe.ModsHashOf(new[] { R("ab"), R("c") }), LookRecipe.ModsHashOf(new[] { R("a"), R("bc") }));
    }
}
