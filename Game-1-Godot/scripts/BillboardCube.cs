using Godot;

namespace Game1.Godot;

/// <summary>
/// Builds a "billboard cube" visual: a colored body box whose TOP and BOTTOM
/// stay plain, plus four full-texture quads on the side faces so the sprite
/// is recognizable from every horizontal direction (a BoxMesh alone unwraps
/// the texture across faces as a net, which looks wrapped/sliced). Returns
/// the body material and the four side materials for tinting (hit-flash,
/// telegraph, corpse graying).
///
/// RETIRED FOR STATIONS (IT7, PLAN row IT7): the crafting stations were built from this cube, sized and collided by
/// 1.1 + 0.12 x tier, which wrote tier as bulk; they are now templates on the held grammar's placed chassis
/// (WorldBootstrap.BuildStations, station-looks.json). The enemies' sprite path and BodyLab's controls still use it,
/// unchanged.
/// </summary>
public static class BillboardCube
{
    /// <summary>
    /// How much of the body box survives behind the figure. The box used to be full size, which is
    /// what made the silhouette square no matter what the art did: fading the quads alone would only
    /// have revealed a coloured box of exactly the same outline. Shrunk to a core it reads as the
    /// mass inside the creature instead of as the frame around it, and it keeps doing its other job
    /// - it is the surface the hit flash, the telegraph tint and the corpse graying are applied to.
    /// </summary>
    private const float CoreFraction = 0.52f;

    /// <summary>A body with no shadow floats. This is the cheapest thing that puts one on the ground.</summary>
    private const float ShadowFraction = 0.78f;

    public static (StandardMaterial3D Body, List<StandardMaterial3D> Sides) Build(
        Node3D parent, float size, Color color, Texture2D? tex)
    {
        var core = size * CoreFraction;
        var body = new StandardMaterial3D { AlbedoColor = color };
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(core, core, core) },
            MaterialOverride = body,
            Position = new Vector3(0, 0.5f * size, 0),
        });

        // Ground contact. Unshaded and depth-tested so it darkens the terrain it lies on without
        // lighting or z-fighting it, and never casts or receives anything itself.
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(size * ShadowFraction, size * ShadowFraction) },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = new Color(0f, 0f, 0f, 0.34f),
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                NoDepthTest = false,
            },
            RotationDegrees = new Vector3(-90, 0, 0),
            Position = new Vector3(0, 0.02f, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });

        var sides = new List<StandardMaterial3D>();
        if (tex is not null)
        {
            var half = size / 2f + 0.01f;
            var faces = new (Vector3 Pos, float YawDeg)[]
            {
                (new Vector3(0, 0.5f * size, half), 0f),     // +Z front
                (new Vector3(0, 0.5f * size, -half), 180f),  // -Z back
                (new Vector3(half, 0.5f * size, 0), 90f),    // +X right
                (new Vector3(-half, 0.5f * size, 0), -90f),  // -X left
            };
            foreach (var (fpos, yaw) in faces)
            {
                // AlphaDepthPrePass, not plain Alpha. Four transparent quads meet at right angles
                // through the middle of the body, and straight alpha blending gives them no stable
                // draw order - they flicker against each other as the camera swings. A depth
                // prepass writes the opaque part first so the sort is settled before anything
                // blends. Culling stays on: only the outward face of each quad is ever wanted.
                var m = new StandardMaterial3D
                {
                    AlbedoTexture = tex,
                    AlbedoColor = Colors.White,
                    TextureFilter = BaseMaterial3D.TextureFilterEnum.Linear,
                    Transparency = BaseMaterial3D.TransparencyEnum.AlphaDepthPrePass,
                    // Emission on, and black. The hit flash cannot live in the albedo of a textured
                    // face: albedo MULTIPLIES the art, so the flash colour - white - is exactly the
                    // resting colour, and the flash was invisible on every creature with a sprite.
                    // Brightening past the art means adding light, which is what emission is. Black
                    // adds nothing, so a face at rest looks exactly as it did; the enemy tint block
                    // lifts it for the flash window.
                    EmissionEnabled = true,
                    Emission = Colors.Black,
                };
                parent.AddChild(new MeshInstance3D
                {
                    Mesh = new QuadMesh { Size = new Vector2(size, size) },
                    MaterialOverride = m,
                    Position = fpos,
                    RotationDegrees = new Vector3(0, yaw, 0),
                });
                sides.Add(m);
            }
        }
        return (body, sides);
    }
}
