using System.Runtime.InteropServices;

using FancyMouse.Drawing.Spotlight;
using FancyMouse.Models.Drawing;
using FancyMouse.Windows.Interop;
using FancyMouse.Windows.Win32Gen;

using SkiaSharp;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace FancyMouse.Windows.Spotlight;

/// <summary>
/// One monitor's share of the <see cref="SpotlightOverlay"/> - a borderless, click-through,
/// never-activated layered window covering exactly that monitor, whose pixels come from a
/// premultiplied BGRA DIB that <see cref="SpotlightRenderer"/> draws into directly.
/// </summary>
/// <remarks>
/// Must only be used from the thread that created it (the UI thread), since that thread's
/// message loop owns the window.
/// </remarks>
internal sealed class SpotlightWindow : IDisposable
{
    private readonly HWND hWnd;
    private readonly HDC memoryDc;
    private readonly HBITMAP bitmap;
    private readonly HGDIOBJ previousBitmap;
    private readonly SKSurface surface;
    private readonly SKSizeI size;

    private bool disposed;

    /// <summary>
    /// The area the spotlight currently occupies (screen-relative), or <see langword="null"/>
    /// if there isn't one - i.e. what has to be put back to plain dim when it next moves.
    /// </summary>
    private SKRectI? spotlightBounds;

    public unsafe SpotlightWindow(Win32WindowClass windowClass, RectangleInfo displayArea)
    {
        ArgumentNullException.ThrowIfNull(windowClass);
        this.DisplayArea = displayArea ?? throw new ArgumentNullException(nameof(displayArea));
        this.size = new SKSizeI((int)displayArea.Width, (int)displayArea.Height);

        // LAYERED     - per-pixel alpha via UpdateLayeredWindowIndirect
        // TRANSPARENT - clicks fall through to whatever's underneath, so clicking outside the
        //               preview still deactivates (and closes) it exactly as it does without us
        // NOACTIVATE  - the preview closes on deactivation, so we must never take focus
        // TOOLWINDOW  - no taskbar button
        this.hWnd = User32.CreateWindowEx(
                dwExStyle: WINDOW_EX_STYLE.WS_EX_LAYERED
                    | WINDOW_EX_STYLE.WS_EX_TRANSPARENT
                    | WINDOW_EX_STYLE.WS_EX_NOACTIVATE
                    | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW
                    | WINDOW_EX_STYLE.WS_EX_TOPMOST,
                lpClassName: windowClass.ClassName,
                lpWindowName: nameof(SpotlightWindow),
                dwStyle: WINDOW_STYLE.WS_POPUP,
                X: (int)displayArea.X,
                Y: (int)displayArea.Y,
                nWidth: this.size.Width,
                nHeight: this.size.Height,
                hWndParent: HWND.Null,
                hMenu: HMENU.Null,
                hInstance: windowClass.HInstance,
                lpParam: null)
            .ThrowIfFailed()
            .GetValue();

        this.memoryDc = Gdi32.CreateCompatibleDC(HDC.Null)
            .ThrowIfFailed()
            .GetValue();

        var bitmapInfo = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = this.size.Width,
                biHeight = -this.size.Height, // negative = top-down rows, matching Skia
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB
            },
        };
        void* bits = null;
        this.bitmap = Gdi32.CreateDIBSection(this.memoryDc, &bitmapInfo, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0)
            .ThrowIfFailed()
            .GetValue();
        this.previousBitmap = Gdi32.SelectObject(this.memoryDc, (HGDIOBJ)this.bitmap)
            .ThrowIfFailed()
            .GetValue();

        // draw straight into the DIB's memory - no copy between Skia and GDI
        this.surface = SKSurface.Create(
                new SKImageInfo(this.size.Width, this.size.Height, SKColorType.Bgra8888, SKAlphaType.Premul),
                (nint)bits,
                this.size.Width * 4)
            ?? throw new InvalidOperationException("failed to wrap the DIB section in an SKSurface");
    }

    public RectangleInfo DisplayArea
    {
        get;
    }

    /// <summary>
    /// Gets a value indicating whether the window is currently showing a spotlight - lets the
    /// overlay skip screens that were, and still are, just the plain dim layer.
    /// </summary>
    public bool HasSpotlight => this.spotlightBounds is not null;

    /// <summary>
    /// Redraws the whole window - used when (re)showing it, since there's no guarantee what's
    /// in the bitmap from last time is still what should be on screen.
    /// </summary>
    /// <param name="location">
    /// The spotlight's position in desktop coordinates, or <see langword="null"/> for none.
    /// </param>
    /// <param name="cursor">The cursor image to draw, or <see langword="null"/> for a built-in arrow.</param>
    public void RenderAll(PointInfo? location, SpotlightCursor? cursor)
        => this.Render(location, cursor, fullRedraw: true);

    /// <summary>
    /// Moves (or adds/removes) the spotlight, redrawing and re-sending only the part of the
    /// window it covered before plus the part it covers now - pushing a whole 4K bitmap to DWM
    /// on every pointer move is too much work for what's usually a few hundred pixels of change.
    /// </summary>
    /// <param name="location">
    /// The spotlight's position in desktop coordinates, or <see langword="null"/> for none.
    /// </param>
    /// <param name="cursor">
    /// The cursor image to draw, or <see langword="null"/> for a built-in arrow - must be the
    /// same as the previous call's, since the area it covered there is worked out from it.
    /// </param>
    public void MoveSpotlight(PointInfo? location, SpotlightCursor? cursor)
        => this.Render(location, cursor, fullRedraw: false);

    private unsafe void Render(PointInfo? location, SpotlightCursor? cursor, bool fullRedraw)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        SKPoint? local = location is null
            ? null
            : new SKPoint((float)(location.X - this.DisplayArea.X), (float)(location.Y - this.DisplayArea.Y));
        SKRectI? newBounds = local is { } centre
            ? SpotlightRenderer.GetSpotlightBounds(this.size, centre, cursor)
            : null;

        // everything that changes: wherever the spotlight was (now back to plain dim) plus
        // wherever it is now. null means "the whole window".
        SKRectI? dirty = null;
        if (!fullRedraw)
        {
            dirty = (this.spotlightBounds, newBounds) switch
            {
                (null, null) => SKRectI.Empty, // no spotlight before or after - nothing to do
                ({ } before, null) => before,
                (null, { } after) => after,
                ({ } before, { } after) => SKRectI.Union(before, after),
            };
            if (dirty.Value.IsEmpty)
            {
                this.spotlightBounds = newBounds;
                return;
            }
        }

        var canvas = this.surface.Canvas;
        canvas.Save();
        if (dirty is { } clip)
        {
            canvas.ClipRect(clip);
        }

        SpotlightRenderer.Render(canvas, this.size, local, cursor);
        canvas.Restore();
        this.surface.Flush();
        this.spotlightBounds = newBounds;

        var destination = new System.Drawing.Point((int)this.DisplayArea.X, (int)this.DisplayArea.Y);
        var source = new System.Drawing.Point(0, 0);
        var size = new SIZE { cx = this.size.Width, cy = this.size.Height };
        var blend = new BLENDFUNCTION
        {
            BlendOp = (byte)PInvoke.AC_SRC_OVER,
            BlendFlags = 0,
            SourceConstantAlpha = 255,
            AlphaFormat = (byte)PInvoke.AC_SRC_ALPHA,
        };
        var dirtyRect = dirty is { } d
            ? new RECT { left = d.Left, top = d.Top, right = d.Right, bottom = d.Bottom }
            : default;

        // with a dirty rectangle the window still needs its full position and size (they
        // must match what it already has), but DWM only re-reads that part of the bitmap
        var info = new UPDATELAYEREDWINDOWINFO
        {
            cbSize = (uint)sizeof(UPDATELAYEREDWINDOWINFO),
            hdcDst = HDC.Null,
            pptDst = &destination,
            psize = &size,
            hdcSrc = this.memoryDc,
            pptSrc = &source,
            crKey = default,
            pblend = &blend,
            dwFlags = UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA,
            prcDirty = dirty is null ? null : &dirtyRect,
        };

        _ = User32.UpdateLayeredWindowIndirect(this.hWnd, &info)
            .ThrowIfFailed();
    }

    /// <summary>
    /// Shows the window without activating it, directly below <paramref name="insertAfter"/>
    /// in the z-order (both are topmost, so this keeps the preview above the dim layer).
    /// </summary>
    public void Show(HWND insertAfter)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        const SET_WINDOW_POS_FLAGS flags = SET_WINDOW_POS_FLAGS.SWP_NOMOVE
            | SET_WINDOW_POS_FLAGS.SWP_NOSIZE
            | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
            | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW;
        _ = User32.SetWindowPos(this.hWnd, insertAfter, 0, 0, 0, 0, flags)
            .ThrowIfFailed();
    }

    /// <summary>
    /// Hides the window from (or reveals it to) every screen capture api - <c>BitBlt</c>,
    /// Desktop Duplication, Windows.Graphics.Capture - which is how the overlay can be shown
    /// straight away without ending up in the preview's own screenshots that are still being
    /// captured, while still becoming visible to screen recorders once those have finished.
    /// </summary>
    /// <returns>
    /// <see langword="false"/> if the setting couldn't be changed - e.g. before Windows 10
    /// 2004, which doesn't support <c>WDA_EXCLUDEFROMCAPTURE</c>.
    /// </returns>
    public bool SetExcludedFromCapture(bool excluded)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        var affinity = excluded
            ? WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE
            : WINDOW_DISPLAY_AFFINITY.WDA_NONE;
        return User32.SetWindowDisplayAffinity(this.hWnd, affinity)
            .IgnoreFailure()
            .Success;
    }

    public void Hide()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        // returns the previous visibility rather than success/failure
        _ = User32.ShowWindow(this.hWnd, SHOW_WINDOW_CMD.SW_HIDE)
            .IgnoreFailure();
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        this.surface.Dispose();
        _ = Gdi32.SelectObject(this.memoryDc, this.previousBitmap).IgnoreFailure();
        _ = Gdi32.DeleteObject((HGDIOBJ)this.bitmap).IgnoreFailure();
        _ = Gdi32.DeleteDC(this.memoryDc).IgnoreFailure();
        _ = User32.DestroyWindow(this.hWnd).IgnoreFailure();
    }
}
