using Godot;
using Game1.Core.Looks;

namespace Game1.Godot;

// PeopleLab's bases and races sets (people spec 12, W1d and S6; moved out of PeopleLab.cs by F1b, spec 14.1.2.5, with
// every line of the sets unchanged). Lane C's race tuning (LC1) owns this file in the tracks. The sets reach the lab
// only through the registry: RegisterRacesSets adds them, with the view sets the races figures are captured in, and
// PeopleLab.cs's capture loops, stage and cameras draw them; nothing in PeopleLab.cs names a race set.
public partial class PeopleLab
{
    /// <summary>The bases set (W1d: the bare base bodies through the raw-recipe path) and the races set (S6: every race
    /// through PersonBody), both in "all"; the races figures' view sets, of which the six T37, T38, T40 and T41 read are
    /// recorded in metrics_raw.json's raceViews (the lineup's two are not, as before the registry).</summary>
    partial void RegisterRacesSets(LabSets sets)
    {
        const string owner = "PeopleLab.Races.cs";
        sets.Add(new LabSet { Name = "bases", Owner = owner + " (W1d)", InAll = true, Bases = BasesSet });
        sets.Add(new LabSet
        {
            Name = "races", Owner = owner + " (S6)", InAll = true, UsesLibrary = true, Figures = RacesSet,
            // The viewer (S6): every layer, the lineup and the wings, and each race's reference figure at the preview build.
            Viewer = () => RacesSet().Where(f => f.Group is "layer" or "lineup" or "wings"
                                                 || (f.Group == "tone" && f.Tone == RefTone(f.Race) && f.Build == PreviewIdentity(f.Race).Build)).ToList(),
        });
        // LC6b: the LOD figures alone (D109's rows and the up-close outlines), so a change to the far outlines is looked at
        // in minutes instead of a full races capture. Not in "all": the races set already holds every one of its figures.
        sets.Add(new LabSet
        {
            Name = "racesnear", Owner = owner + " (LC6b)", InAll = false, UsesLibrary = true,
            Figures = () => RacesSet().Where(f => f.Group is "lod" or "lodnear").ToList(),
        });
        // LC10 (the owner, 2026-10-16: "the wings shouldn't unfurl like an insect but like an angel"): the unfurl as a
        // frame strip. Each winged race's preview figure at WingSpread01 = k / UnfurlFrames for every k, so the sequence
        // the kit's motion.wingUnfurl stages write (shoulder, then elbow, then the trailing tips, with anticipation,
        // overshoot and settle) is looked at frame by frame from four sides at eye, near and game distance. Not in "all"
        // and not recorded: no test reads these views (the poses are proved by PeopleWingPoseTests' unfurl rows); the
        // owner runs PEOPLE_SHOT_SET=wingunfurl to judge the motion, and the sheet tiles the frames side by side.
        sets.Add(new LabSet
        {
            Name = "wingunfurl", Owner = owner + " (LC10)", InAll = false, UsesLibrary = true,
            Figures = () => WingUnfurlSet(),
        });
        foreach (var (name, record) in new[]
                 {
                     ("t37", true), ("contrast", true), ("lod0", true), ("lod1", true), ("lod2", true), ("wing", true),
                     ("lineup", false), ("lineupSide", false), ("lodNear", false), ("unfurl", false),
                 })
            sets.ViewSet(name, owner + " (S6)", (height, turnDist) => RacesViews(name, height, turnDist), record);
    }

    /// <summary>
    /// The bases set (spec 12): 3 builds x 3 heads x 5 skin tones, in the kit's canonical orders, wearing only the
    /// painted underlayer. The underlayer tint is the player's (<c>player.underlayer</c>): roles bring their own tints in
    /// W5e, and the bare figure is the player's body until then. The shoe is <c>material-palette.json leather</c>, the
    /// leather spec 5.5 substitutes for a bare foot.
    /// </summary>
    private List<FigureSpec> BasesSet()
    {
        var list = new List<FigureSpec>();
        var under = _kitCatalog.Player.Underlayer;
        var shoe = _palette.Materials.TryGetValue("leather", out var leather) ? leather.Hex : null;
        if (shoe is null)
        {
            // A missing leather is a visible miss (D21), never a plausible stand-in colour.
            Warn("[peoplelab] material-palette.json has no 'leather'; the shoe is drawn in the MISS magenta");
            shoe = _palette.Flair.Miss;
        }
        foreach (var build in PeopleKit.Builds)
            foreach (var head in PeopleKit.Heads)
                for (var t = 0; t < _kitCatalog.SkinTones.Count; t++)
                    list.Add(new FigureSpec($"{build}.{head}.t{t}", "bases", build, head, t, _kitCatalog.SkinTones[t], under, shoe));
        return list;
    }

    /// <summary>The camera distances at which spec 12 (D109) reads the name features at LOD0, LOD1 and LOD2.</summary>
    private static readonly int[] LodDistances = { 14, 28, 56 };

    /// <summary>
    /// T36's list (spec 11.2): per race, the detail layers whose rung is game14 or eye14 (spec 3.1.11's "first reads at"
    /// column, which no data key carries, so it is typed here from the spec, as RaceSilhouetteTests types it), whether
    /// Planoman's hair varies, and the look STATES that read at play distance besides the layers (the Nerrus visor, D105).
    /// Every race's head shapes vary too (the Versyn muzzle is a head). Planoman 12 x 3 builds = 36, Versyn 18 x 3 = 54,
    /// Arval 2 x 3 = 6, Nerrus 3 x 3 = 9, Solteria 8 x 3 = 24 (T37's counts).
    /// </summary>
    private static readonly Dictionary<string, (string[] Layers, bool Hair, string[] States)> Rungs = new(StringComparer.Ordinal)
    {
        ["planoman"] = (Array.Empty<string>(), true, Array.Empty<string>()),
        ["versyn"] = (new[] { "trailers", "crest" }, false, Array.Empty<string>()),
        ["arval"] = (new[] { "ears" }, false, Array.Empty<string>()),
        ["nerrus"] = (new[] { "crown" }, false, new[] { "nerrus.visor" }),
        ["solteria"] = (new[] { "head", "ears", "veil" }, false, Array.Empty<string>()),
    };

    /// <summary>The owner's lineup order (`Line up v3.png`, left to right), so the lab's lineup sits beside the art figure
    /// for figure.</summary>
    private static readonly string[] LineupOrder = { "versyn", "arval", "planoman", "solteria", "nerrus" };

    /// <summary>The races the set draws (D93, spec 3.6 revision 3): unset PEOPLE_RACE draws every race the kit holds and
    /// did not refuse (Planoman first, then the races block's order); a race draws that race alone; "mix" every race the
    /// mix can land on (positive weight). Read through PeopleRace, the one parser, never the variable.</summary>
    private static List<string> RacesDrawn(KitCatalog kit)
    {
        if (PeopleRace.Current is { } mode) return PeopleRace.RacesOf(mode, kit).ToList();
        var races = kit.Races.Where(kv => kv.Value.InvalidReason is null).Select(kv => kv.Key).ToList();
        if (!races.Contains(KitCatalog.Planoman)) races.Insert(0, KitCatalog.Planoman);
        return races;
    }

    /// <summary>
    /// Spec 12's races set, in the order it is captured:
    /// <list type="number">
    /// <item><b>tone</b>: every race x build x head x skin tone, bare (the painted underlayer only) with its default
    ///   features, its accent paired as a villager's (the turntable, game8, game14, high14, eye8, eye14 and masks): T38's
    ///   figures and the build and head strips;</item>
    /// <item><b>layer</b>: every detail layer option at the standard build (each other layer at its default), every head
    ///   shape and every state (the Nerrus visor), and Planoman's hair forms;</item>
    /// <item><b>combo</b>: T36's list on every build (T37's figures: Versyn 54, Nerrus 9, Solteria 24, Arval 6, Planoman
    ///   36), masks at game14 and eye14 from the front, three-quarter, side and back; colour at the standard build;</item>
    /// <item><b>accent</b>: every accent tone on the default features (game8, game14, high14), and one figure with no
    ///   detail layer, whose mask is subtracted to find where the features are (T38's accent rows);</item>
    /// <item><b>lod</b>: each race's default figure with and without its piece-borne name features, posed at LOD0, LOD1
    ///   and LOD2 and seen at 14, 28 and 56 tiles from four sides (D109, T40);</item>
    /// <item><b>wings</b>: the Solteria at WingSpread01 0 and 1, front and side (D94, T41);</item>
    /// <item><b>lineup</b>: the five side by side in the owner's order (eye14, game14 and the turntable).</item>
    /// </list>
    /// </summary>
    private List<RaceFig> RacesSet()
    {
        var kit = _ctx!.Kit;
        var races = RacesDrawn(kit);
        var list = new List<RaceFig>();

        foreach (var race in races)
            foreach (var build in RaceTree.BuildsOf(kit, race).Keys)
                foreach (var head in RaceTree.HeadsOf(kit, race))
                    for (var t = 0; t < SkinRamp(kit, race).Count; t++)
                        list.Add(Fig($"tone.{race}.{build}.{head}.t{t}", "tone", race, build, head, t));

        foreach (var race in races)
        {
            var block = BlockOf(kit, race);
            if (block is null)
            {
                foreach (var hair in kit.Hair.Keys) list.Add(Fig($"layer.{race}.hair={hair}", "layer", race, hair: hair));
                continue;
            }
            foreach (var (name, layer) in block.Features)
                foreach (var option in layer.Options.Keys)
                    list.Add(Fig($"layer.{race}.{name}={option}", "layer", race,
                                 features: new Dictionary<string, string>(StringComparer.Ordinal) { [name] = option }));
            var heads = RaceTree.HeadsOf(kit, race);
            if (heads.Count > 1)
                foreach (var head in heads) list.Add(Fig($"layer.{race}.head={head}", "layer", race, head: head));
            foreach (var state in Rungs.GetValueOrDefault(race).States ?? Array.Empty<string>())
                list.Add(Fig($"layer.{race}.state={state}", "layer", race, states: new[] { state }));
        }

        foreach (var race in races)
        {
            if (!Rungs.TryGetValue(race, out var rung)) rung = (Array.Empty<string>(), false, Array.Empty<string>());
            var block = BlockOf(kit, race);
            var axes = rung.Layers.Where(l => block is not null && block.Features.ContainsKey(l))
                                  .Select(l => (Name: l, Options: block!.Features[l].Options.Keys.ToArray())).ToList();
            foreach (var missing in rung.Layers.Where(l => block is null || !block.Features.ContainsKey(l)))
                Warn($"[peoplelab] races: race '{race}' has no detail layer '{missing}' (T36's list); its combinations leave it out");
            var hairs = rung.Hair ? kit.Hair.Keys.ToArray() : new[] { "none" };
            foreach (var build in RaceTree.BuildsOf(kit, race).Keys)
                foreach (var head in RaceTree.HeadsOf(kit, race))
                {
                    var colour = build == PreviewIdentity(race).Build;
                    foreach (var choice in Product(axes, 0))
                        foreach (var hair in hairs)
                        {
                            var label = $"combo.{race}.{build}.{head}" + string.Concat(choice.Select(c => $".{c.Key}={c.Value}"))
                                        + (rung.Hair ? $".hair={hair}" : "");
                            list.Add(Fig(label, "combo", race, build, head, features: choice, hair: hair, views: "t37", colour: colour));
                        }
                    foreach (var state in rung.States)
                        list.Add(Fig($"combo.{race}.{build}.{head}.state={state}", "combo", race, build, head,
                                     states: new[] { state }, views: "t37", colour: colour));
                }
        }

        foreach (var race in races)
        {
            var block = BlockOf(kit, race);
            if (block?.Tones is not { } tones || tones.Accent.Count == 0) continue;
            for (var a = 0; a < tones.Accent.Count; a++)
            {
                var skin = tones.AccentFrom == "skin" ? Math.Min(a, tones.Skin.Count - 1) : RefTone(race);
                list.Add(Fig($"accent.{race}.a{a}", "accent", race, tone: skin, accent: a, views: "contrast"));
            }
            list.Add(Fig($"accent.{race}.bare", "accent", race, noLayers: true, views: "contrast", colour: false));
        }

        foreach (var race in races.Where(r => BlockOf(kit, r) is not null))
        {
            var block = BlockOf(kit, race)!;
            var groups = block.NameFeature.SelectMany(set => set).Where(m => m.StartsWith("group:", StringComparison.Ordinal))
                                          .Select(m => m["group:".Length..]).Distinct(StringComparer.Ordinal).ToArray();
            for (var lod = 0; lod < 3; lod++)
            {
                list.Add(Fig($"lod.{race}.with.L{lod}", "lod", race, lod: lod, views: "lod" + lod));
                // A name feature that is base anatomy (the Arval teardrop, the Solteria blades: "part:" members) cannot be
                // taken off a shipped body (T40 removes it from a test-only row, never here), so only piece-borne name
                // features get a "without" figure; the sheet says which.
                if (groups.Length > 0)
                    list.Add(Fig($"lod.{race}.without.L{lod}", "lod", race, omit: groups, lod: lod, views: "lod" + lod, colour: false));
            }
        }

        // LC6b: the far outlines up close (FeatureOutline). Each race's default figure at LOD0, LOD1 and LOD2, and every other
        // option of its detail layers and every look state at LOD0 and LOD2, seen at the eye camera and at 4 tiles, so the
        // LOD2 meshes the game only draws from 40 tiles are judged where a fault shows: a point lost, an outline off its
        // roots. Not recorded (no test reads these views); the sheet's "up close by LOD" section stacks them.
        foreach (var race in races.Where(r => BlockOf(kit, r) is not null))
        {
            var block = BlockOf(kit, race)!;
            for (var lod = 0; lod < 3; lod++)
                list.Add(Fig($"lodnear.{race}.default.L{lod}", "lodnear", race, lod: lod, views: "lodNear"));
            foreach (var (name, layer) in block.Features)
                foreach (var option in layer.Options.Keys.Where(o => o != layer.Default))
                    foreach (var lod in new[] { 0, 2 })
                        list.Add(Fig($"lodnear.{race}.{name}={option}.L{lod}", "lodnear", race, lod: lod, views: "lodNear",
                                     features: new Dictionary<string, string>(StringComparer.Ordinal) { [name] = option }));
            foreach (var state in Rungs.GetValueOrDefault(race).States ?? Array.Empty<string>())
                foreach (var lod in new[] { 0, 2 })
                    list.Add(Fig($"lodnear.{race}.state={state}.L{lod}", "lodnear", race, lod: lod, views: "lodNear", states: new[] { state }));
        }

        if (races.Contains("solteria") && BlockOf(kit, "solteria") is not null)
            foreach (var s in new[] { 0f, 1f })
                list.Add(Fig($"wings.solteria.s{s:0}", "wings", "solteria", spread: s, views: "wing"));

        var lined = LineupOrder.Where(races.Contains).Concat(races.Where(r => !LineupOrder.Contains(r))).ToList();
        if (lined.Count > 1)
        {
            // Two group shots. Front: the members along z, every body facing +x; a camera on +x looking back at them has
            // -z on its right (its basis x is up x back = -z), so the first in the owner's order stands at the largest z
            // and reads leftmost, as in the art. Side: the members along x, every one in profile to a camera on +z, whose
            // right is +x, so the first stands at the smallest x. One body width and a little apart, never overlapping.
            const float gap = 1.25f;
            float At(int i) => gap * (i - 0.5f * (lined.Count - 1));
            var front = lined.Select((r, i) => (Fig($"lineup.{r}", "lineup", r), new Vector3(0f, 0f, -At(i)))).ToList();
            var side = lined.Select((r, i) => (Fig($"lineup.{r}", "lineup", r), new Vector3(At(i), 0f, 0f))).ToList();
            list.Add(new RaceFig("lineup", "lineup", "lineup", "", "", 0, -1, null, Array.Empty<string>(), false, "none",
                                 Array.Empty<string>(), 0f, 0, "lineup", true, front));
            list.Add(new RaceFig("lineup.side", "lineup", "lineup", "", "", 0, -1, null, Array.Empty<string>(), false, "none",
                                 Array.Empty<string>(), 0f, 0, "lineupSide", true, side));
        }
        return list;
    }

    /// <summary>LC10's frame count: WingSpread01 sampled at 0, 0.1, ..., 1, fine enough that the shoulder's lead, the
    /// elbow's follow and the tips' overshoot each land on at least two frames (the stages' keys are 0.1 or more apart).</summary>
    private const int UnfurlFrames = 10;

    /// <summary>LC10's wingunfurl set: every drawable winged race (a race whose kit block writes motion.wings.spread),
    /// its preview figure with its default features, one figure per unfurl frame; then (LC10-fix, the review: the read
    /// ladder was shown for the folded wing only) the same figure folded and spread at each LOD's own distances (LOD0 at
    /// 14, 28 and 56 tiles, LOD1 at 28, LOD2 at 56, the game camera from four sides, D109's rows), so the far rung of the
    /// opened wing is judged on the mesh that is drawn there: it must still say "winged, spread", not noise.</summary>
    private List<RaceFig> WingUnfurlSet()
    {
        var kit = _ctx!.Kit;
        var list = new List<RaceFig>();
        foreach (var race in RacesDrawn(kit).Where(r => RaceTree.WingsFor(kit, r).Count > 0))
        {
            for (var k = 0; k <= UnfurlFrames; k++)
                list.Add(Fig($"unfurl.{race}.f{k:00}", "unfurl", race, spread: k / (float)UnfurlFrames, views: "unfurl"));
            for (var lod = 0; lod <= 2; lod++)
                foreach (var (name, spread) in new[] { ("rest", 0f), ("spread", 1f) })
                    list.Add(Fig($"unfurl.{race}.{name}.L{lod}", "unfurl", race, spread: spread, lod: lod, views: "lod" + lod));
        }
        return list;
    }

    private static IEnumerable<Dictionary<string, string>> Product(List<(string Name, string[] Options)> axes, int i)
    {
        if (i == axes.Count) { yield return new Dictionary<string, string>(StringComparer.Ordinal); yield break; }
        foreach (var o in axes[i].Options)
            foreach (var rest in Product(axes, i + 1))
            {
                var d = new Dictionary<string, string>(StringComparer.Ordinal) { [axes[i].Name] = o };
                foreach (var kv in rest) d[kv.Key] = kv.Value;
                yield return d;
            }
    }

    /// <summary>
    /// The races figures' cameras (spec 12's table and T37's eight views; the cases of PeopleLab's RaceViews before F1b,
    /// unchanged). t37: game14 (FOV 72, pitch -18.3) and eye14 (90 h, level, 1.55 up), each from the front (yaw 0, the
    /// figure's face), three-quarter (45), side (90) and back (180); contrast: T5's game8, game14 and high14; lodN: the game
    /// camera from the four sides at LOD N's distances (LOD0 at 14, 28 and 56, so LOD1 and LOD2 compare against LOD0 at
    /// their own scale, D109); wing: the turntable front and side and game14 and eye14 front and side; lineup: eye14 front,
    /// game14 (yaw 20) and front, and the turntable about the group; lineupSide: eye14 and game14 from the side, the
    /// members standing in a row across that camera; lodNear (LC6b): the game camera at 4 tiles from the four sides and
    /// eye14 front and side, so a LOD's mesh is judged up close.
    /// </summary>
    private static List<View> RacesViews(string set, float height, float turnDist)
    {
        var eye = VerticalFov(EyeFovH);
        (string Name, float Yaw)[] sides = { ("front", 0f), ("tq", 45f), ("side", 90f), ("back", 180f) };
        switch (set)
        {
            case "t37":
                return sides.Select(s => new View($"game14_{s.Name}", s.Yaw, -18.3f, 72f, 14f, false))
                            .Concat(sides.Select(s => new View($"eye14_{s.Name}", s.Yaw, 0f, eye, 14f, true))).ToList();
            case "contrast":
                return new List<View> { new("game8", 20f, -18.3f, 72f, 8f, false), new("game14", 20f, -18.3f, 72f, 14f, false),
                                        new("high14", 20f, -55f, 72f, 14f, false) };
            case "lod0": case "lod1": case "lod2":
            {
                var lod = set[3] - '0';
                var dists = lod == 0 ? LodDistances : new[] { LodDistances[lod] };
                return dists.SelectMany(d => sides.Select(s => new View($"lod{lod}_d{d}_{s.Name}", s.Yaw, -18.3f, 72f, d, false))).ToList();
            }
            case "lodNear":
                return sides.Select(s => new View($"near4_{s.Name}", s.Yaw, -18.3f, 72f, 4f, false))
                            .Concat(new[] { new View("eye14_front", 0f, 0f, eye, 14f, true), new View("eye14_side", 90f, 0f, eye, 14f, true) })
                            .ToList();
            case "wing":
                return new List<View>
                {
                    new("turn_000", 0f, -8f, 60f, turnDist, false), new("turn_090", 90f, -8f, 60f, turnDist, false),
                    new("game14_front", 0f, -18.3f, 72f, 14f, false), new("game14_side", 90f, -18.3f, 72f, 14f, false),
                    new("eye14_front", 0f, 0f, eye, 14f, true), new("eye14_side", 90f, 0f, eye, 14f, true),
                };
            case "lineup":
                // CR6: the hero rows (eye14_front, game14, game14_front) read at the lineup's OWN width-fitted
                // turnDist, the same distance its turntable already uses, instead of the hardcoded single-body
                // Dist=14 that left the five-wide group reading tiny and far away in every non-turntable row.
                return TurnYaws.Select(y => new View($"turn_{y:000}", y, -8f, 60f, turnDist, false))
                               .Concat(new View[]
                               {
                                   new("eye14_front", 0f, 0f, eye, turnDist, true), new("game14", 20f, -18.3f, 72f, turnDist, false),
                                   new("game14_front", 0f, -18.3f, 72f, turnDist, false),
                               }).ToList();
            case "lineupSide":
                // CR6: as "lineup" above -- the side hero rows read at the same width-fitted turnDist the side
                // turntable (if any) and the front lineup already use, never the single-body Dist=14.
                return new List<View> { new("eye14_side", 90f, 0f, eye, turnDist, true), new("game14_side", 90f, -18.3f, 72f, turnDist, false) };
            case "unfurl":
                // LC10: eye (eye14, level), near (the game camera at 4 tiles) and game (game14) from the four sides.
                return sides.Select(s => new View($"eye14_{s.Name}", s.Yaw, 0f, eye, 14f, true))
                            .Concat(sides.Select(s => new View($"near4_{s.Name}", s.Yaw, -18.3f, 72f, 4f, false)))
                            .Concat(sides.Select(s => new View($"game14_{s.Name}", s.Yaw, -18.3f, 72f, 14f, false))).ToList();
            default: throw new ArgumentException($"no races view set '{set}'");
        }
    }
}
