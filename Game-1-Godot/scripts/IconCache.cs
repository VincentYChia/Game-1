using Godot;

namespace Game1.Godot;

/// <summary>
/// Runtime loader for the game's icon PNGs (rendering/image_cache.py port).
/// Item paths ("materials/copper_ore.png", "armor/iron_boots.png") get the
/// "items/" prefix; entity paths ("skills/…", "enemies/…", "npcs/…",
/// "titles/…", "resources/…", "quests/…", "classes/…") are direct under
/// assets/. Loaded from the Game-1-modular content root at runtime (the
/// PNGs live outside the Godot project), cached by path, null on miss so
/// callers fall back to text.
/// </summary>
public static class IconCache
{
    private static readonly string[] DirectPrefixes =
    {
        "enemies/", "resources/", "skills/", "titles/",
        "npcs/", "quests/", "classes/",
    };

    private static string? _assetsRoot;
    private static readonly Dictionary<string, Texture2D?> _cache = new();
    private static readonly Dictionary<string, Texture2D?> _figureCache = new();

    /// <summary>
    /// Where the figure mask starts and finishes falling off, as a fraction of the half-extent.
    /// Deliberately generous: these illustrations put the creature in the middle of a painted SCENE,
    /// and clipping the subject would be a worse failure than showing some of its background.
    /// </summary>
    private const float FigureInner = 0.66f;
    private const float FigureOuter = 1.00f;

    /// <summary>
    /// Longest edge a masked figure is stored at. The source art is 1024x1024 and is drawn on a
    /// billboard about a metre and a half tall, so a second full-size RGBA copy of every creature
    /// and station bought nothing but roughly 144 MB and a synchronous per-pixel pass inside the
    /// world-build loop. A quarter of the edge is a sixteenth of both.
    /// </summary>
    private const int FigureMaxEdge = 256;

    public static void Init(string contentRoot) =>
        _assetsRoot = System.IO.Path.Combine(contentRoot, "assets");

    public static Texture2D? Get(string? iconPath)
    {
        if (string.IsNullOrEmpty(iconPath) || _assetsRoot is null) return null;
        if (_cache.TryGetValue(iconPath, out var cached)) return cached;

        var direct = DirectPrefixes.Any(p =>
            iconPath.StartsWith(p, StringComparison.Ordinal));
        var full = direct
            ? System.IO.Path.Combine(_assetsRoot, iconPath)
            : System.IO.Path.Combine(_assetsRoot, "items", iconPath);

        Texture2D? tex = null;
        // The asset files carry a .png extension but are actually a mix of
        // PNG and JPEG (many are JPEG: header FF D8 FF). Dispatch by the real
        // magic number so both load; unknown/corrupt → null → text fallback.
        if (File.Exists(full))
        {
            try
            {
                var bytes = File.ReadAllBytes(full);
                var img = new Image();
                var err = Error.Failed;
                if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8
                    && bytes[2] == 0xFF)
                    err = img.LoadJpgFromBuffer(bytes);
                else if (bytes.Length >= 4 && bytes[0] == 0x89 && bytes[1] == 0x50
                    && bytes[2] == 0x4E && bytes[3] == 0x47)
                    err = img.LoadPngFromBuffer(bytes);
                else if (bytes.Length >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49
                    && bytes[8] == 0x57 && bytes[9] == 0x45)   // RIFF…WEBP
                    err = img.LoadWebpFromBuffer(bytes);
                if (err == Error.Ok && img.GetWidth() > 0)
                    tex = ImageTexture.CreateFromImage(img);
            }
            catch { /* fall back to text */ }
        }
        _cache[iconPath] = tex;   // cache misses too (avoid re-stat every frame)
        return tex;
    }

    /// <summary>
    /// The same art, masked into a FIGURE: a soft elliptical alpha falloff that dissolves the edges
    /// of the frame so a creature reads as a body standing in the world rather than as a poster of
    /// one.
    ///
    /// Why a mask and not a cut-out. I sampled the shipped entity art before writing this: it is
    /// 1024x1024, and the corner pixels differ strongly top-to-bottom (golem_stone reads (35,35,59)
    /// at the top and (151,127,141) at the bottom). These are complete SCENES - each one painted
    /// with its own sky and its own ground - not subjects on a flat backdrop. Chroma-keying or
    /// flood-filling from the border, the usual ways to manufacture an alpha channel, would cut into
    /// the creature on half of them and leave the other half untouched. A radial mask cannot do that:
    /// it removes the frame, which is what makes every enemy in the game share one perfect square
    /// silhouette, and it never touches the middle, which is where the creature is.
    ///
    /// This is a FLOOR, not a finish. A true silhouette needs art with a real alpha channel, and
    /// that is a content task rather than a code one.
    /// </summary>
    public static Texture2D? Figure(string? iconPath)
    {
        if (string.IsNullOrEmpty(iconPath)) return null;
        if (_figureCache.TryGetValue(iconPath, out var cached)) return cached;

        Texture2D? masked = null;
        if (Get(iconPath) is { } src)
        {
            var img = src.GetImage();
            if (img is not null && img.GetWidth() > 0 && img.GetHeight() > 0)
            {
                // Work on the raw buffer rather than SetPixel: a 1024x1024 sprite is a million
                // pixels and this runs on the frame an enemy first appears.
                // If the art already carries a silhouette, it needs no mask and MUST not get one:
                // the whole point of the radial falloff is to manufacture an alpha channel for art
                // that has none, and running it over real transparency would clip a correctly cut-out
                // creature into a circle. This is the path the eventual content fix arrives on.
                if (img.DetectAlpha() != Image.AlphaMode.None)
                {
                    _figureCache[iconPath] = src;
                    return src;
                }

                img.Convert(Image.Format.Rgba8);
                var longest = Mathf.Max(img.GetWidth(), img.GetHeight());
                if (longest > FigureMaxEdge)
                {
                    var k = (float)FigureMaxEdge / longest;
                    img.Resize(Mathf.Max(1, Mathf.RoundToInt(img.GetWidth() * k)),
                               Mathf.Max(1, Mathf.RoundToInt(img.GetHeight() * k)),
                               Image.Interpolation.Lanczos);
                }
                var w = img.GetWidth();
                var h = img.GetHeight();
                var data = img.GetData();
                for (var y = 0; y < h; y++)
                {
                    var ny = (y + 0.5f) / h * 2f - 1f;
                    for (var x = 0; x < w; x++)
                    {
                        var nx = (x + 0.5f) / w * 2f - 1f;
                        var d = Mathf.Sqrt(nx * nx + ny * ny);
                        var k = Mathf.Clamp((d - FigureInner) / (FigureOuter - FigureInner), 0f, 1f);
                        // smoothstep, so the edge has no visible banding ring
                        var a = 1f - k * k * (3f - 2f * k);
                        // MULTIPLY, never assign: whatever alpha the source had is a fact about the
                        // art and the mask is only a frame around it. Assigning was fine for the
                        // JPEG scenes that motivated this and silently wrong for anything else.
                        var i3 = (y * w + x) * 4 + 3;
                        data[i3] = (byte)Mathf.RoundToInt(data[i3] * a);
                    }
                }
                masked = ImageTexture.CreateFromImage(
                    Image.CreateFromData(w, h, false, Image.Format.Rgba8, data));
            }
        }
        _figureCache[iconPath] = masked;
        return masked;
    }
}
