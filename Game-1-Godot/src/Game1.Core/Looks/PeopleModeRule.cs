namespace Game1.Core.Looks;

/// <summary>
/// What one resolution of the people mode decided (people spec D61).
/// <see cref="Requested"/> is what the variable asked for (mesh or not), <see cref="Enabled"/> is what will
/// actually run, and <see cref="Name"/> is <see cref="Enabled"/> as the word the trace header prints.
/// <see cref="Warning"/> is the one line an unreadable value earns, or null.
/// </summary>
public readonly record struct PeopleModeResolution(bool Requested, bool Enabled, string Name, string? Warning);

/// <summary>
/// PEOPLE_MODE=capsule|mesh, resolved (people spec D61). Pure and engine-free, so the one rule every
/// mesh-mode consumer depends on is tested in Core rather than trusted to a static in the engine assembly.
///
/// TWO INPUTS, AND THE SECOND ONE WINS. The variable says what was asked; <paramref name="available"/> says
/// whether the people configs loaded. Mesh runs only when both agree. A strict geometry file that fails to
/// load (D54) must not leave the game half-converted - capturing the mouse and hiding the capsule with no
/// body to show - so a refused request is capsule mode, and <see cref="PeopleModeResolution.Name"/> says
/// capsule. That is the lesson of weapon spec fact 40: a trace header that printed the REQUEST read "mesh"
/// over a run that drew something else, and a baseline is only worth its header. Here the header can only
/// name the mode that ran, because the name is derived from <see cref="PeopleModeResolution.Enabled"/> and
/// from nothing else.
///
/// NO WARNING FOR THE REFUSAL. D54 and D61 allow exactly one warning when a strict file fails to load, and
/// the configs' own loader prints it, naming the file; a second line here would say the same thing. An
/// unreadable VALUE is different: nothing else can see it, so it gets its one line, and it runs capsule,
/// which is today's game, rather than guessing which mode a typo meant.
///
/// THE UNSET DEFAULT IS NOT DECIDED HERE. A blank value is capsule to this rule; the engine-side holder
/// (<c>PeopleMode</c>) substitutes its own unset default before calling, so the day the default becomes mesh
/// (task W5g) is one line in that file and this rule, and its tests, do not move.
/// </summary>
public static class PeopleModeRule
{
    /// <summary>Today's game: capsules, box hands, the cursor in every view (D61).</summary>
    public const string Capsule = "capsule";

    /// <summary>Everything the people build adds (D61).</summary>
    public const string Mesh = "mesh";

    /// <summary>
    /// Resolves one value of PEOPLE_MODE. Trimmed and case-folded as BODY_MODE is, so " Mesh " asks for mesh.
    /// Null, blank and "capsule" are capsule with no warning; "mesh" is mesh only when
    /// <paramref name="available"/>; anything else is capsule with one warning that names the value.
    /// </summary>
    public static PeopleModeResolution Resolve(string? env, bool available)
    {
        var asked = (env ?? "").Trim();
        var word = asked.ToLowerInvariant();
        var requested = word == Mesh;
        string? warning = null;
        if (!requested && word.Length > 0 && word != Capsule)
            warning = $"[people] PEOPLE_MODE='{asked}' is not {Capsule} or {Mesh} - running {Capsule}";
        var enabled = requested && available;
        return new PeopleModeResolution(requested, enabled, enabled ? Mesh : Capsule, warning);
    }
}
