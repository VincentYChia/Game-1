using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Content;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// The guard on the two questions: is a weapon class CLAIMED, and is the claimed word MAPPED.
///
/// Both failures answer "unarmed", and telling them apart is the entire design. A quiet unarmed for
/// bare hands is correct. A quiet unarmed for a shipped greatsword is the defect class this project
/// keeps paying for - a tag family spelled damage_boost matched against the literal damage, a
/// decorator channel shipped in data and read by nothing, three drifted copies of one table.
/// </summary>
public class WeaponClassTests
{
    // ---- the map and its codomain ----------------------------------------------------------------

    /// <summary>
    /// THE DRIFT GUARD, in both directions.
    ///
    /// The word map's codomain is the key set of CombatGen.WeaponProfiles, and those two halves live
    /// in different files. That arrangement is exactly what produced three divergent copies of the
    /// shape table, one of which nothing read. So: every word must name a real profile, and every
    /// profile but one must be nameable by a word. Adding an eleventh profile without a word that
    /// reaches it fails here rather than shipping a rig row no item can ever select.
    ///
    /// "unarmed" is the deliberate exception. It is never reached BY A WORD - it is the quiet answer
    /// when nothing is claimed and the gameplay fall-through when a claim does not resolve - so it is
    /// asserted to be the only profile with no word rather than being quietly excluded.
    /// </summary>
    [Fact]
    public void EveryWordNamesAProfileAndEveryProfileButUnarmedHasAWord()
    {
        var profiles = CombatGen.WeaponProfiles.Keys.ToHashSet();
        var reachable = WeaponClass.WordMap.Values.ToHashSet();

        Assert.Equal(10, profiles.Count);

        var invented = reachable.Except(profiles).OrderBy(w => w, StringComparer.Ordinal).ToList();
        Assert.True(invented.Count == 0,
            "the word map points at profiles that do not exist: " + string.Join(", ", invented));

        var unreachable = profiles.Except(reachable).OrderBy(w => w, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { WeaponClass.Unarmed }, unreachable);
    }

    // ---- question one: is anything claimed -------------------------------------------------------

    /// <summary>
    /// Bare hands, an empty slot and a torch claim nothing. The answer is unarmed and it is QUIET:
    /// no marked failure, no warning. Absence is not a miss, and painting a failure figure over a
    /// working feature is how a team learns to ignore failure figures.
    ///
    /// Resolved comes back TRUE on this branch on purpose. Nothing failed to resolve because nothing
    /// was asked, and a caller that tested only Resolved would otherwise draw its miss rig over empty
    /// hands - which is the conflation this type exists to prevent, arriving through the back door.
    /// </summary>
    [Theory]
    [InlineData("", "", "bare hands")]
    [InlineData("tool", "", "a held implement with no subtype")]
    [InlineData("accessory", "", "an accessory in the hand slot")]
    public void NothingClaimedIsQuietNotAMiss(string itemType, string subtype, string why)
    {
        var (cls, claimed, resolved) = WeaponClass.Resolve(itemType, subtype, new List<string>());
        Assert.Equal(WeaponClass.Unarmed, cls);
        Assert.False(claimed, why + " must not claim a weapon class");
        Assert.True(resolved, why + " must not read as a failed lookup");
    }

    /// <summary>Nulls are the same case as empties, because a caller reading fields off an item it
    /// does not have should not get a different answer from one reading blanks off an item it does.</summary>
    [Fact]
    public void NullsAreTreatedAsEmpty()
    {
        var (cls, claimed, resolved) = WeaponClass.Resolve(null, null, null);
        Assert.Equal(WeaponClass.Unarmed, cls);
        Assert.False(claimed);
        Assert.True(resolved);
    }

    // ---- question two: is the claimed word mapped ------------------------------------------------

    /// <summary>
    /// A claimed word with no profile is a CONTENT GAP and must be loud - and it must still hand back
    /// a usable profile, because a rendering decision that could take a weapon out of a player's hands
    /// would invert the whole architecture.
    ///
    /// whip and buckler are the two day-one gaps that actually ship (lightning_chain_whip and
    /// iron_round_shield). Pinning them here means the gap cannot drift closed by accident either -
    /// somebody adding a whip gesture has to come and delete this line, which is where they will read
    /// why it was left open.
    /// </summary>
    [Theory]
    [InlineData("weapon", "whip", "lightning_chain_whip ships and has no profile")]
    [InlineData("shield", "buckler", "iron_round_shield ships and has no profile")]
    [InlineData("weapon", "cutlass", "a coinage nobody has authored a profile for")]
    [InlineData("weapon", "", "a melee weapon with no noun at all")]
    public void ClaimedButUnmappedIsLoudAndStillArmed(string itemType, string subtype, string why)
    {
        var (cls, claimed, resolved) = WeaponClass.Resolve(
            itemType, subtype, new List<string> { "melee", "epic" });

        Assert.True(claimed, why);
        Assert.False(resolved, why + " must not be papered over as unarmed");
        Assert.Equal(WeaponClass.Unarmed, cls);
        Assert.True(CombatGen.WeaponProfiles.ContainsKey(cls),
            "an unresolved claim must still name a real profile, or the renderer just disarmed the player");
    }

    /// <summary>
    /// An unmapped subtype does NOT cascade to itemType.
    ///
    /// A "cutlass" on an itemType "sword" would otherwise resolve to sword_1h and the content gap
    /// would never be seen by anybody. That is a plausible default wearing a fallback's clothes, and
    /// it is precisely how a whole named vocabulary dies unnoticed.
    /// </summary>
    [Fact]
    public void UnmappedSubtypeDoesNotCascadeToItemType()
    {
        var (cls, claimed, resolved) = WeaponClass.Resolve(
            "sword", "cutlass", new List<string> { "melee" });
        Assert.True(claimed);
        Assert.False(resolved);
        Assert.Equal(WeaponClass.Unarmed, cls);
    }

    /// <summary>The itemType fallback exists for callers holding a raw content record, where the type
    /// really is a weapon word. It is only consulted when there is no subtype at all.</summary>
    [Theory]
    [InlineData("dagger", "dagger")]
    [InlineData("bow", "bow")]
    [InlineData("mace", "mace")]
    [InlineData("hammer", "hammer_2h")]
    public void EmptySubtypeFallsBackToItemType(string itemType, string expected)
    {
        var (cls, claimed, resolved) = WeaponClass.Resolve(
            itemType, "", new List<string> { "melee" });
        Assert.True(claimed);
        Assert.True(resolved);
        Assert.Equal(expected, cls);
    }

    /// <summary>
    /// A subtype is enough on its own: the hand-type and weapon tags a tag-keyed resolver would need
    /// appear in ZERO shipped items, and two of the items that ship carry no metadata tags at all.
    /// Keying on tags answers "unarmed" for a real greatsword, silently, which is why the subtype is
    /// the key and the tags are only the claim gate.
    /// </summary>
    [Fact]
    public void ASubtypeAloneClaimsAClassEvenWithNoTags()
    {
        var (cls, claimed, resolved) = WeaponClass.Resolve("weapon", "war_hammer", new List<string>());
        Assert.True(claimed);
        Assert.True(resolved);
        Assert.Equal("hammer_2h", cls);
    }

    /// <summary>
    /// Case and surrounding whitespace are normalised because "Greatsword" is the same authored word.
    /// Nothing else is: guessing at spacing is how a resolver starts inventing content nobody wrote.
    /// </summary>
    [Fact]
    public void CaseAndSurroundingSpaceAreTheOnlyNormalisations()
    {
        Assert.Equal("sword_2h", WeaponClass.Resolve("weapon", "  GreatSword ", null).Class);
        Assert.False(WeaponClass.Resolve("weapon", "great sword", null).Resolved);
        Assert.False(WeaponClass.Resolve("weapon", "greatswords", null).Resolved);

        // The claim tags are matched through the same normalisation, so a shouted tag still claims.
        Assert.True(WeaponClass.Resolve("", "", new List<string> { "MELEE" }).Claimed);
    }

    // ---- the shipped content --------------------------------------------------------------------

    private sealed record ShippedItem(string ItemId, string Type, string Subtype, List<string> Tags);

    private static string Str(JsonObject o, string key)
        => o.TryGetPropertyValue(key, out var v) && v is JsonValue jv
           && jv.TryGetValue<string>(out var s) ? s : "";

    /// <summary>
    /// Every item in the shipped content that DECLARES itself a weapon, by carrying melee or ranged
    /// in its metadata tags. That declaration is the content's own claim gate, which makes this a
    /// test about what designers authored rather than about how the equipment loader maps slots.
    /// </summary>
    private static List<ShippedItem> ShippedWeapons()
    {
        var root = ContentPaths.TryGetContentRoot();
        Assert.True(root is not null, "Game-1-modular content root not found");
        var dir = Path.Combine(root!, "items.JSON");
        Assert.True(Directory.Exists(dir), "items.JSON not found under " + root);

        var found = new List<ShippedItem>();
        foreach (var path in Directory.GetFiles(dir, "*.JSON").OrderBy(p => p, StringComparer.Ordinal))
        {
            var data = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            foreach (var (section, node) in data)
            {
                if (section == "metadata" || node is not JsonArray items) continue;
                foreach (var entry in items)
                {
                    if (entry is not JsonObject item) continue;
                    var itemId = Str(item, "itemId");
                    if (itemId.Length == 0) continue;

                    var tags = new List<string>();
                    if (item.TryGetPropertyValue("metadata", out var meta) && meta is JsonObject mo
                        && mo.TryGetPropertyValue("tags", out var tg) && tg is JsonArray tga)
                        foreach (var t in tga)
                            if (t is JsonValue tv && tv.TryGetValue<string>(out var ts))
                                tags.Add(ts);

                    if (!tags.Contains("melee") && !tags.Contains("ranged")) continue;
                    found.Add(new ShippedItem(itemId, Str(item, "type"), Str(item, "subtype"), tags));
                }
            }
        }
        return found;
    }

    /// <summary>
    /// THE TEST THAT WOULD HAVE CAUGHT THE SILENT DEFAULT.
    ///
    /// Every weapon-shaped item that ships resolves to one of the ten profiles, EXCEPT the two known
    /// day-one gaps, which are named. Both halves matter and neither is enough alone: without the
    /// first, a resolver that answered unarmed for everything would pass; without the second, the two
    /// real gaps would be papered over by whoever made the first half go green.
    /// </summary>
    [Fact]
    public void EveryShippedWeaponResolvesOrIsANamedGap()
    {
        var weapons = ShippedWeapons();
        Assert.True(weapons.Count >= 15,
            $"only {weapons.Count} weapon-shaped items found; the content root is probably wrong");

        var gaps = new List<string>();
        foreach (var w in weapons)
        {
            var (cls, claimed, resolved) = WeaponClass.Resolve(w.Type, w.Subtype, w.Tags);

            Assert.True(claimed,
                $"{w.ItemId} (type '{w.Type}', subtype '{w.Subtype}') declares itself melee or ranged "
                + "and still came back as claiming nothing - the quiet unarmed answer on a real weapon "
                + "is the exact failure this resolver exists to make impossible");

            if (resolved)
            {
                Assert.True(CombatGen.WeaponProfiles.ContainsKey(cls),
                    $"{w.ItemId} resolved to '{cls}', which is not a profile");
                Assert.NotEqual(WeaponClass.Unarmed, cls);
            }
            else
            {
                gaps.Add(w.ItemId + ":" + w.Subtype);
            }
        }

        gaps.Sort(StringComparer.Ordinal);
        Assert.Equal(
            new[] { "iron_round_shield:buckler", "lightning_chain_whip:whip" },
            gaps.ToArray());
    }

    /// <summary>
    /// A held TOOL is claimed and unresolved too, and that is worth knowing before anything draws.
    ///
    /// Fishing rods and sickles sit in the main hand and carry a subtype, so the claim gate as
    /// designed treats them as weapon claims with no profile. That is five more shipped items in the
    /// loud bucket than the two the design named, and whoever wires the marked-failure figure has to
    /// decide deliberately whether a fishing rod should draw one. Pinned here so the decision is made
    /// rather than discovered on screen.
    /// </summary>
    [Theory]
    [InlineData("tool", "fishing_rod")]
    [InlineData("tool", "sickle")]
    [InlineData("tool", "pickaxe")]
    public void HeldToolsAreClaimedAndUnresolved(string itemType, string subtype)
    {
        var (cls, claimed, resolved) = WeaponClass.Resolve(
            itemType, subtype, new List<string> { "tool", "starter" });
        Assert.True(claimed);
        Assert.False(resolved);
        Assert.Equal(WeaponClass.Unarmed, cls);
    }

    /// <summary>A woodcutting axe is the one tool whose subtype IS a weapon word, and it resolves.
    /// The gap above is about words with no profile, not about the item being a tool.</summary>
    [Fact]
    public void AToolWhoseSubtypeIsAWeaponWordStillResolves()
    {
        var (cls, claimed, resolved) = WeaponClass.Resolve(
            "tool", "axe", new List<string> { "tool", "starter" });
        Assert.True(claimed);
        Assert.True(resolved);
        Assert.Equal("axe", cls);
    }

    /// <summary>
    /// The parsed EquipmentItem.ItemType is folded to weapon/tool/armor/accessory/shield/station by
    /// the database before any caller sees it, and none of those is a weapon WORD. So for that caller
    /// the itemType arm answers "there is no word here" - which is honest, and must stay honest: a
    /// map entry for "weapon" would turn every subtype-less weapon in the game into a silent sword.
    /// </summary>
    [Fact]
    public void ParsedItemTypesAreNeverWeaponWords()
    {
        foreach (var parsed in new[] { "weapon", "tool", "armor", "accessory", "shield", "station" })
            Assert.False(WeaponClass.WordMap.ContainsKey(parsed),
                $"'{parsed}' is a parsed EquipmentItem.ItemType, not a weapon word; mapping it would "
                + "resolve every item of that kind to one class without anyone choosing it");
    }

    /// <summary>Resolution is pure and order-independent - the same item answers the same way every
    /// time, in a replay and in a headless run.</summary>
    [Fact]
    public void ResolutionIsPure()
    {
        var tags = new List<string> { "melee", "sword", "fire" };
        Assert.Equal(WeaponClass.Resolve("weapon", "greatsword", tags),
                     WeaponClass.Resolve("weapon", "greatsword", tags));
    }
}
