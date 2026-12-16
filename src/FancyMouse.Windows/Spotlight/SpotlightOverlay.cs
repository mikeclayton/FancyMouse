using FancyMouse.Drawing.Spotlight;
using FancyMouse.Models.Drawing;
using FancyMouse.Windows.Helpers;
using FancyMouse.Windows.Interop;
using FancyMouse.Windows.Win32Gen;

using SkiaSharp;

using Windows.Win32;
using Windows.Win32.Foundation;

namespace FancyMouse.Windows.Spotlight;

/// <summary>
/// Dims the real desktop while the preview is open, and shows a "spotlight" - a hole in the
/// dim layer with a large cursor in it - wherever the cursor would land if the user clicked
/// the point they're hovering over on the preview.
/// </summary>
/// <remarks>
/// One <see cref="SpotlightWindow"/> per screen rather than one spanning the whole virtual
/// desktop, which sidesteps mixed-DPI layouts and means moving the spotlight only redraws the
/// screen(s) it's on or has just left. Windows are kept between activations and only rebuilt
/// when the screen layout changes.
///
/// UI thread only - see <see cref="SpotlightWindow"/>.
/// </remarks>
public sealed class SpotlightOverlay : IDisposable
{
    private static readonly Lazy<Win32WindowClass> WindowClass = new(
        () => Win32Helper.RegisterWindowClass($"{typeof(SpotlightOverlay).FullName}", SpotlightOverlay.WindowProc));

    private readonly List<SpotlightWindow> windows = [];

    /// <summary>
    /// The user's arrow pointer, re-read on every <see cref="Show"/> so pointer scheme / size
    /// changes are picked up - or <see langword="null"/> to use the renderer's built-in arrow
    /// if it couldn't be read.
    /// </summary>
    private SpotlightCursor? cursor;

    /// <summary>
    /// The last location passed to <see cref="SetSpotlight"/> - the pointer can already be over
    /// the preview by the time the overlay is shown (see <see cref="Show"/>), so remember where
    /// it was rather than waiting for the next pointer move.
    /// </summary>
    private PointInfo? spotlightLocation;

    private bool disposed;

    /// <summary>
    /// Covers each of <paramref name="displayAreas"/> with the dim layer, plus the spotlight if
    /// <see cref="SetSpotlight"/> has already been given a location, directly below
    /// <paramref name="insertAfter"/> in the z-order.
    /// </summary>
    /// <remarks>
    /// The overlay starts out hidden from screen capture, so it doesn't end up in screenshots
    /// the host is still taking - call <see cref="IncludeInCapture"/> once those are done to
    /// make it visible to screen recorders too.
    /// </remarks>
    /// <param name="insertAfter">The preview window's handle, so it stays above the overlay.</param>
    /// <returns>
    /// <see langword="false"/> if the overlay couldn't be hidden from capture, in which case
    /// the caller shouldn't take any more screenshots while it's showing.
    /// </returns>
    public bool Show(IEnumerable<RectangleInfo> displayAreas, nint insertAfter)
    {
        ArgumentNullException.ThrowIfNull(displayAreas);
        ObjectDisposedException.ThrowIf(this.disposed, this);

        var areas = displayAreas.ToList();
        if (!this.MatchesExistingWindows(areas))
        {
            this.DisposeWindows();
            this.windows.AddRange(
                areas.Select(area => new SpotlightWindow(SpotlightOverlay.WindowClass.Value, area)));
        }

        this.cursor?.Dispose();

        // load it at the size the largest screen draws it at - smaller screens scale it down,
        // which looks fine, whereas scaling up would blur it
        var cursorSize = areas.Count == 0
            ? 0
            : areas.Max(area => SpotlightRenderer.GetCursorPixelSize(new SKSizeI((int)area.Width, (int)area.Height)));
        this.cursor = cursorSize > 0 ? SpotlightCursorReader.TryReadArrowCursor(cursorSize) : null;

        var excluded = true;
        foreach (var window in this.windows)
        {
            excluded &= window.SetExcludedFromCapture(true);
            window.RenderAll(this.GetSpotlightFor(window), this.cursor);
            window.Show((HWND)insertAfter);
        }

        return excluded;
    }

    /// <summary>
    /// Makes the overlay visible to screen capture (and so to screen recorders) - see
    /// <see cref="Show"/>.
    /// </summary>
    public void IncludeInCapture()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        foreach (var window in this.windows)
        {
            _ = window.SetExcludedFromCapture(false);
        }
    }

    /// <param name="location">
    /// Where to show the spotlight in desktop coordinates, or <see langword="null"/> to remove it.
    /// </param>
    public void SetSpotlight(PointInfo? location)
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        this.spotlightLocation = location;
        foreach (var window in this.windows)
        {
            var target = this.GetSpotlightFor(window);

            // a screen that had no spotlight and still doesn't is already correct
            if (target is null && !window.HasSpotlight)
            {
                continue;
            }

            window.MoveSpotlight(target, this.cursor);
        }
    }

    public void Hide()
    {
        ObjectDisposedException.ThrowIf(this.disposed, this);

        this.spotlightLocation = null;
        foreach (var window in this.windows)
        {
            window.Hide();
        }
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        this.DisposeWindows();
        this.cursor?.Dispose();
        this.cursor = null;
    }

    private PointInfo? GetSpotlightFor(SpotlightWindow window)
        => (this.spotlightLocation is { } location && window.DisplayArea.Contains(location)) ? location : null;

    private bool MatchesExistingWindows(List<RectangleInfo> areas)
        => areas.Count == this.windows.Count
            && areas.Zip(this.windows).All(pair =>
                pair.First.X == pair.Second.DisplayArea.X
                && pair.First.Y == pair.Second.DisplayArea.Y
                && pair.First.Width == pair.Second.DisplayArea.Width
                && pair.First.Height == pair.Second.DisplayArea.Height);

    private void DisposeWindows()
    {
        foreach (var window in this.windows)
        {
            window.Dispose();
        }

        this.windows.Clear();
    }

    private static nint WindowProc(nint hWnd, uint msg, nuint wParam, nint lParam)
    {
        // belt and braces alongside WS_EX_NOACTIVATE / WS_EX_TRANSPARENT - never let a click
        // activate the overlay, since that would deactivate (and so close) the preview
        if (msg == PInvoke.WM_MOUSEACTIVATE)
        {
            return (nint)PInvoke.MA_NOACTIVATE;
        }

        return User32.DefWindowProc((HWND)hWnd, msg, wParam, lParam)
            .IgnoreFailure()
            .GetValue();
    }
}
