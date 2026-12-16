using SkiaSharp;

namespace FancyMouse.Drawing.Spotlight;

/// <summary>
/// A cursor image for <see cref="SpotlightRenderer"/> to draw in the spotlight in place of its
/// built-in arrow - e.g. the user's actual system pointer, so the spotlight matches whatever
/// pointer scheme, size and colour they've chosen.
/// </summary>
public sealed class SpotlightCursor : IDisposable
{
    /// <param name="image">
    /// The cursor at its native size, premultiplied BGRA. Ownership passes to this instance.
    /// </param>
    /// <param name="hotspot">The pixel within <paramref name="image"/> that marks the click point.</param>
    public SpotlightCursor(SKImage image, SKPointI hotspot)
    {
        this.Image = image ?? throw new ArgumentNullException(nameof(image));
        this.Hotspot = hotspot;
    }

    public SKImage Image
    {
        get;
    }

    public SKPointI Hotspot
    {
        get;
    }

    public void Dispose()
        => this.Image.Dispose();
}
