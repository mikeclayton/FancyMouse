using SkiaSharp;

namespace FancyMouse.Drawing.Spotlight;

/// <summary>
/// Draws one screen's worth of the "spotlight" overlay - a dimmed layer over the whole screen
/// with a soft-edged hole punched through it, and an oversized cursor in the middle of the
/// hole, showing where the cursor would land if the user clicked the matching point on the
/// preview.
/// </summary>
/// <remarks>
/// Pure drawing only - no windows, no Win32 - so the host decides where the pixels end up
/// (e.g. a layered window per monitor). The canvas is expected to be premultiplied BGRA,
/// which is what <c>UpdateLayeredWindow</c> wants for per-pixel alpha.
///
/// SPIKE: sizes are relative to the screen height (1080p = 1x) rather than its DPI, which
/// keeps the overlay free of any DPI lookups for now, and the style is hard-coded.
/// </remarks>
public static class SpotlightRenderer
{
    /// <summary>
    /// How much of the desktop the dim layer hides - 0 = no dimming, 255 = solid black.
    /// </summary>
    private const byte DimAlpha = 153; // 60%

    private const float ReferenceScreenHeight = 1080f;

    private const float SpotlightRadius = 140f;

    /// <summary>
    /// Fraction of the hole's radius that's fully clear - the rest fades back into the dim
    /// layer, so the hole has a soft edge rather than a hard ring.
    /// </summary>
    private const float SpotlightClearFraction = 0.7f;

    private const float CursorScale = 4f;

    /// <summary>
    /// The nominal size of a system cursor image at 100% scaling - a <see cref="SpotlightCursor"/>
    /// is scaled so it comes out the same size whatever resolution it was read at, so a larger
    /// source image (high DPI, accessibility pointer sizes) just gives a sharper result.
    /// </summary>
    private const float ReferenceCursorSize = 32f;

    /// <summary>
    /// The outline of a standard arrow cursor, tip at (0, 0), in 1x cursor units.
    /// </summary>
    private static readonly SKPoint[] ArrowOutline =
    [
        new(0, 0),
        new(0, 16),
        new(4, 12),
        new(7, 19),
        new(9, 18),
        new(6, 11),
        new(11, 11),
    ];

    /// <summary>
    /// Redraws the whole overlay for a screen of <paramref name="screenSize"/> pixels.
    /// </summary>
    /// <param name="spotlight">
    /// The cursor's target position relative to the screen's top-left corner, or
    /// <see langword="null"/> to draw just the dim layer with no spotlight.
    /// </param>
    /// <param name="cursor">
    /// The cursor image to show in the spotlight, or <see langword="null"/> for a built-in arrow.
    /// </param>
    public static void Render(SKCanvas canvas, SKSizeI screenSize, SKPoint? spotlight, SpotlightCursor? cursor)
    {
        ArgumentNullException.ThrowIfNull(canvas);

        canvas.Clear(new SKColor(0, 0, 0, SpotlightRenderer.DimAlpha));

        if (spotlight is not { } centre)
        {
            return;
        }

        var unit = screenSize.Height / SpotlightRenderer.ReferenceScreenHeight;

        SpotlightRenderer.PunchHole(canvas, centre, SpotlightRenderer.SpotlightRadius * unit);
        if (cursor is null)
        {
            SpotlightRenderer.DrawArrow(canvas, centre, SpotlightRenderer.CursorScale * unit);
        }
        else
        {
            canvas.DrawImage(
                cursor.Image,
                SpotlightRenderer.GetCursorRect(centre, unit, cursor),
                new SKSamplingOptions(SKCubicResampler.Mitchell));
        }
    }

    /// <summary>
    /// Gets the area <see cref="Render"/> draws differently from the plain dim layer for a
    /// spotlight at <paramref name="spotlight"/> - i.e. everything that needs redrawing when
    /// the spotlight appears, moves or disappears. Clipped to the screen.
    /// </summary>
    public static SKRectI GetSpotlightBounds(SKSizeI screenSize, SKPoint spotlight, SpotlightCursor? cursor)
    {
        var unit = screenSize.Height / SpotlightRenderer.ReferenceScreenHeight;
        var radius = SpotlightRenderer.SpotlightRadius * unit;

        var hole = new SKRect(
            spotlight.X - radius, spotlight.Y - radius, spotlight.X + radius, spotlight.Y + radius);

        SKRect cursorRect;
        if (cursor is null)
        {
            // the arrow's outline stroke is centred on its path, so half of it sits outside
            var arrowScale = SpotlightRenderer.CursorScale * unit;
            cursorRect = new SKRect(
                spotlight.X,
                spotlight.Y,
                spotlight.X + (SpotlightRenderer.ArrowOutline.Max(point => point.X) * arrowScale),
                spotlight.Y + (SpotlightRenderer.ArrowOutline.Max(point => point.Y) * arrowScale));
            cursorRect.Inflate(arrowScale / 2, arrowScale / 2);
        }
        else
        {
            cursorRect = SpotlightRenderer.GetCursorRect(spotlight, unit, cursor);
        }

        var bounds = SKRect.Union(hole, cursorRect);

        // a pixel of slack for antialiasing at the edges, then whole pixels covering the lot
        bounds.Inflate(1, 1);
        var pixels = SKRectI.Ceiling(bounds);
        pixels.Intersect(SKRectI.Create(screenSize));
        return pixels;
    }

    /// <summary>
    /// Gets the size (in pixels, square) a <see cref="SpotlightCursor"/> is drawn at on a
    /// screen of <paramref name="screenSize"/> - load the cursor at this size and it's drawn
    /// 1:1, with no resampling.
    /// </summary>
    public static int GetCursorPixelSize(SKSizeI screenSize)
    {
        var unit = screenSize.Height / SpotlightRenderer.ReferenceScreenHeight;
        return (int)MathF.Ceiling(SpotlightRenderer.CursorScale * unit * SpotlightRenderer.ReferenceCursorSize);
    }

    /// <summary>
    /// Where to draw <paramref name="cursor"/> so its hotspot lands on <paramref name="tip"/>.
    /// </summary>
    private static SKRect GetCursorRect(SKPoint tip, float unit, SpotlightCursor cursor)
    {
        var scale = SpotlightRenderer.CursorScale * unit * SpotlightRenderer.ReferenceCursorSize / cursor.Image.Width;
        return SKRect.Create(
            tip.X - (cursor.Hotspot.X * scale),
            tip.Y - (cursor.Hotspot.Y * scale),
            cursor.Image.Width * scale,
            cursor.Image.Height * scale);
    }

    private static void PunchHole(SKCanvas canvas, SKPoint centre, float radius)
    {
        // DstOut keeps the destination only where the source *isn't* - so an opaque-centred
        // radial gradient erases the dim layer completely in the middle and progressively less
        // towards the edge.
        using var shader = SKShader.CreateRadialGradient(
            centre,
            radius,
            [SKColors.Black, SKColors.Black, SKColors.Transparent],
            [0f, SpotlightRenderer.SpotlightClearFraction, 1f],
            SKShaderTileMode.Clamp);
        using var paint = new SKPaint
        {
            Shader = shader,
            BlendMode = SKBlendMode.DstOut,
            IsAntialias = true,
        };
        canvas.DrawCircle(centre, radius, paint);
    }

    private static void DrawArrow(SKCanvas canvas, SKPoint tip, float scale)
    {
        using var path = new SKPath();
        path.AddPoly(
            SpotlightRenderer.ArrowOutline
                .Select(point => new SKPoint(tip.X + (point.X * scale), tip.Y + (point.Y * scale)))
                .ToArray(),
            close: true);

        using var fill = new SKPaint
        {
            Color = SKColors.White,
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
        };
        using var outline = new SKPaint
        {
            Color = SKColors.Black,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = scale,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true,
        };

        canvas.DrawPath(path, fill);
        canvas.DrawPath(path, outline);
    }
}
