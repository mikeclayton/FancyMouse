using System.Runtime.InteropServices;

using FancyMouse.Drawing.Spotlight;
using FancyMouse.Windows.Win32Gen;

using SkiaSharp;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace FancyMouse.Windows.Spotlight;

/// <summary>
/// Reads the user's current system arrow pointer into a <see cref="SpotlightCursor"/>.
/// </summary>
/// <remarks>
/// Deliberately the arrow (<c>IDC_ARROW</c>) rather than whatever cursor happens to be showing
/// right now - when the preview is activated by hotkey the pointer is often still an I-beam,
/// resize arrow etc. from the app underneath, which wouldn't mean anything in the spotlight.
/// <c>IDC_ARROW</c> still follows the user's pointer scheme, and Windows' pointer size and
/// colour accessibility settings, since those replace the system cursors themselves.
///
/// The spotlight draws the pointer several times larger than normal, so where possible the
/// arrow is loaded from the scheme's own <c>.cur</c> file at that size instead - Windows' cursor
/// files carry images up to 128px, so <c>LoadImage</c> picks a genuinely larger image rather
/// than us scaling up the 32px one. <c>LoadCursor</c> is the fallback when the scheme has no
/// file for the arrow (e.g. it's the built-in default) or it can't be loaded.
/// </remarks>
internal static class SpotlightCursorReader
{
    /// <summary>
    /// Returns <see langword="null"/> if the cursor can't be read for any reason - the caller
    /// falls back to the renderer's own arrow, which is good enough to not be worth failing over.
    /// </summary>
    /// <param name="preferredSize">
    /// The size (in pixels, square) the cursor will be drawn at, so it can be loaded at - or
    /// as close as possible to - that size.
    /// </param>
    public static unsafe SpotlightCursor? TryReadArrowCursor(int preferredSize)
    {
        var schemeCursor = SpotlightCursorReader.TryLoadSchemeArrow(preferredSize);
        try
        {
            if (schemeCursor is { } loaded)
            {
                return SpotlightCursorReader.TryCapture(new HICON(loaded.Value));
            }

            // a shared cursor - owned by the system, so never destroyed here
            var sharedCursor = User32.LoadCursor(HINSTANCE.Null, PInvoke.IDC_ARROW)
                .IgnoreFailure();
            return sharedCursor.Failure
                ? null
                : SpotlightCursorReader.TryCapture(new HICON(sharedCursor.GetValue().Value));
        }
        finally
        {
            if (schemeCursor is { } loaded)
            {
                _ = User32.DestroyCursor(loaded).IgnoreFailure();
            }
        }
    }

    /// <summary>
    /// Loads the arrow from the user's pointer scheme file (the <c>Arrow</c> value under
    /// <c>HKCU\Control Panel\Cursors</c>) at <paramref name="size"/>. The caller owns the result
    /// and must destroy it. <see langword="null"/> if there's no file or it can't be loaded.
    /// </summary>
    private static unsafe HCURSOR? TryLoadSchemeArrow(int size)
    {
        string? path;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors");
            path = key?.GetValue("Arrow") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            // an empty value means the scheme uses the built-in arrow, which has no file
            return null;
        }

        path = Environment.ExpandEnvironmentVariables(path);
        if (!File.Exists(path))
        {
            return null;
        }

        // not LR_SHARED - that would ignore the requested size
        var result = User32.LoadImage(HINSTANCE.Null, path, GDI_IMAGE_TYPE.IMAGE_CURSOR, size, size, IMAGE_FLAGS.LR_LOADFROMFILE)
            .IgnoreFailure();
        return result.Failure ? null : new HCURSOR(result.GetValue().Value);
    }

    private static unsafe SpotlightCursor? TryCapture(HICON icon)
    {
        var iconInfo = default(ICONINFO);
        if (User32.GetIconInfo(icon, &iconInfo).IgnoreFailure().Failure)
        {
            return null;
        }

        try
        {
            // a colour cursor's size is its colour bitmap's; a monochrome cursor has no colour
            // bitmap, and its mask is the AND mask stacked on top of the XOR mask - double height
            var size = SpotlightCursorReader.GetBitmapSize(iconInfo.hbmColor.IsNull ? iconInfo.hbmMask : iconInfo.hbmColor);
            if (size is not { } bitmapSize)
            {
                return null;
            }

            var width = bitmapSize.Width;
            var height = iconInfo.hbmColor.IsNull ? bitmapSize.Height / 2 : bitmapSize.Height;
            if ((width <= 0) || (height <= 0))
            {
                return null;
            }

            // DrawIconEx doesn't reliably write an alpha channel (and monochrome cursors don't
            // have one at all), so draw the cursor over black and over white and work the alpha
            // out from the difference - see ToPremultiplied
            var onBlack = SpotlightCursorReader.DrawCursor(icon, width, height, background: 0x00);
            var onWhite = SpotlightCursorReader.DrawCursor(icon, width, height, background: 0xFF);
            if ((onBlack is null) || (onWhite is null))
            {
                return null;
            }

            var image = SpotlightCursorReader.ToPremultiplied(onBlack, onWhite, width, height);
            return new SpotlightCursor(image, new SKPointI((int)iconInfo.xHotspot, (int)iconInfo.yHotspot));
        }
        finally
        {
            // GetIconInfo makes copies of the bitmaps for us, which we have to delete
            if (!iconInfo.hbmMask.IsNull)
            {
                _ = Gdi32.DeleteObject((HGDIOBJ)iconInfo.hbmMask).IgnoreFailure();
            }

            if (!iconInfo.hbmColor.IsNull)
            {
                _ = Gdi32.DeleteObject((HGDIOBJ)iconInfo.hbmColor).IgnoreFailure();
            }
        }
    }

    private static unsafe SKSizeI? GetBitmapSize(HBITMAP bitmap)
    {
        var info = default(BITMAP);
        var result = Gdi32.GetObject((HGDIOBJ)bitmap, sizeof(BITMAP), &info)
            .IgnoreFailure();
        return result.Failure ? null : new SKSizeI(info.bmWidth, info.bmHeight);
    }

    /// <summary>
    /// Draws the cursor onto a solid <paramref name="background"/> (each BGR byte set to that
    /// value) and returns the resulting top-down 32bpp BGRx pixels.
    /// </summary>
    private static unsafe byte[]? DrawCursor(HICON icon, int width, int height, byte background)
    {
        var dcResult = Gdi32.CreateCompatibleDC(HDC.Null).IgnoreFailure();
        if (dcResult.Failure)
        {
            return null;
        }

        var dc = dcResult.GetValue();
        try
        {
            var bitmapInfo = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // top-down
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0, // BI_RGB
                },
            };
            void* bits = null;
            var bitmapResult = Gdi32.CreateDIBSection(dc, &bitmapInfo, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0)
                .IgnoreFailure();
            if (bitmapResult.Failure)
            {
                return null;
            }

            var bitmap = bitmapResult.GetValue();
            try
            {
                var previous = Gdi32.SelectObject(dc, (HGDIOBJ)bitmap).IgnoreFailure();
                if (previous.Failure)
                {
                    return null;
                }

                try
                {
                    var pixels = new Span<byte>(bits, width * height * 4);
                    pixels.Fill(background);

                    var drawn = User32.DrawIconEx(dc, 0, 0, icon, width, height, 0, HBRUSH.Null, DI_FLAGS.DI_NORMAL)
                        .IgnoreFailure();
                    return drawn.Failure ? null : pixels.ToArray();
                }
                finally
                {
                    _ = Gdi32.SelectObject(dc, previous.GetValue()).IgnoreFailure();
                }
            }
            finally
            {
                _ = Gdi32.DeleteObject((HGDIOBJ)bitmap).IgnoreFailure();
            }
        }
        finally
        {
            _ = Gdi32.DeleteDC(dc).IgnoreFailure();
        }
    }

    /// <summary>
    /// Recovers a premultiplied BGRA image from the cursor drawn over black and over white.
    /// </summary>
    /// <remarks>
    /// Over black, each channel is <c>colour * alpha</c> (i.e. already premultiplied); over
    /// white it's <c>colour * alpha + (1 - alpha)</c>. The difference between the two is
    /// therefore <c>1 - alpha</c>. Pixels a monochrome cursor inverts (white over black, black
    /// over white) come out as negative alpha, so they're clamped - they just become opaque.
    /// </remarks>
    private static SKImage ToPremultiplied(byte[] onBlack, byte[] onWhite, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            // average the three channels' differences, to soften any per-channel rounding
            var difference = (onWhite[i] - onBlack[i]) + (onWhite[i + 1] - onBlack[i + 1]) + (onWhite[i + 2] - onBlack[i + 2]);
            var alpha = (byte)Math.Clamp(255 - (difference / 3), 0, 255);

            pixels[i] = Math.Min(onBlack[i], alpha);
            pixels[i + 1] = Math.Min(onBlack[i + 1], alpha);
            pixels[i + 2] = Math.Min(onBlack[i + 2], alpha);
            pixels[i + 3] = alpha;
        }

        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var data = SKData.CreateCopy(pixels);
        return SKImage.FromPixels(info, data, width * 4)
            ?? throw new InvalidOperationException("failed to create the cursor image");
    }
}
