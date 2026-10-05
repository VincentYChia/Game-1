using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

/// <summary>
/// PEOPLE_MODE=capsule|mesh for this process (people spec D61): the A/B every visual build has kept (creature
/// spec D24, weapon spec D31), and the degrade path when the people configs fail to load.
///
/// READ <see cref="Enabled"/>, NEVER THE VARIABLE. <see cref="Requested"/> is what PEOPLE_MODE asked for;
/// <see cref="Enabled"/> is what runs: requested AND the people configs available. Every mesh-mode consumer
/// (the swing ribbon, the camera, the bodies, the inventory preview) reads <see cref="Enabled"/>, so a kit that
/// fails to load turns ALL of them off together instead of leaving a captured mouse with no body to show.
/// <see cref="Name"/> is <see cref="Enabled"/> as a word, and it is what the parity trace's header prints: the
/// mode that ran, never the one that was asked for (weapon spec fact 40).
///
/// CAPSULE IS TODAY'S GAME. Capsules, the box hands, the cursor in every view, FirstFov 92, the ribbon at 0.45
/// and the arrow at 0.9. It is the default until the W5 gate; then one line below (<see cref="UnsetMeans"/>)
/// makes an unset PEOPLE_MODE mean mesh, and every check is re-run in the new default.
///
/// Resolved once, lazily, on first read, by the pure <see cref="PeopleModeRule"/>, which Core tests. Lazily so
/// that the read order of the consumers never matters and a process that never asks (a lab scene, a probe)
/// never resolves at all; once so that an unreadable value prints its one warning one time.
/// </summary>
public static class PeopleMode
{
    /// <summary>What an unset or blank PEOPLE_MODE means. Capsule until the W5 gate (D61).</summary>
    private const string UnsetMeans = PeopleModeRule.Capsule;

    private static readonly Lazy<PeopleModeResolution> Resolved = new(Resolve);

    /// <summary>PEOPLE_MODE asked for mesh (or, once the default flips, was unset).</summary>
    public static bool Requested => Resolved.Value.Requested;

    /// <summary>The effective mode: mesh was asked for AND the people configs are available.</summary>
    public static bool Enabled => Resolved.Value.Enabled;

    /// <summary>"mesh" or "capsule", from <see cref="Enabled"/>: the word the trace header prints.</summary>
    public static string Name => Resolved.Value.Name;

    private static PeopleModeResolution Resolve()
    {
        var raw = global::System.Environment.GetEnvironmentVariable("PEOPLE_MODE");
        var env = string.IsNullOrWhiteSpace(raw) ? UnsetMeans : raw;
        // Availability is asked only when mesh is: the probe will load the people configs (W2b), and a capsule
        // run - today's game - must not load six files it never reads, nor print a warning about one of them.
        var asked = PeopleModeRule.Resolve(env, available: true);
        var resolved = asked.Requested ? PeopleModeRule.Resolve(env, ConfigsAvailable()) : asked;
        if (resolved.Warning is { } warning) GD.PushWarning(warning);
        return resolved;
    }

    /// <summary>
    /// Whether the people configs loaded. True while there are none to load: no people config exists before
    /// wave 2, so nothing can fail. Task W2b replaces the body with PeopleConfigs.Available, which loads the six
    /// files once and is false when a strict one (humanoid-kit.json, weapon-models.json) fails (D54).
    /// </summary>
    private static bool ConfigsAvailable() => true;
}
