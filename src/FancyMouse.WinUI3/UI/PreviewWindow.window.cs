using System.Runtime.InteropServices.WindowsRuntime;

using FancyMouse.Drawing.Capture;
using FancyMouse.Drawing.Helpers;
using FancyMouse.Models.Display;
using FancyMouse.Models.Drawing;
using FancyMouse.Models.Layout;
using FancyMouse.Windows.Capture;
using FancyMouse.Windows.Helpers;
using FancyMouse.WinUI3.Controls;

using Microsoft.UI.Windowing;

using SkiaSharp;

using Windows.Graphics;

namespace FancyMouse.WinUI3.UI;

internal sealed partial class PreviewWindow
{
    public async Task ShowPreviewAsync(CancellationToken cancellationToken)
    {
        var logger = this.Logger;

        logger.Info(string.Join(
            '\n',
            "-----------",
            nameof(PreviewWindow.ShowPreviewAsync),
            "-----------"));

        // claim the foreground window as early as possible - see SetAsForegroundWindow
        // remarks for why this needs to happen now, before any of the capture/layout work
        // below, rather than later when we actually show the window
        this.SetAsForegroundWindow();

        using var activationTimer = this.Telemetry.BeginTimer(new { }, nameof(PreviewWindow.ShowPreviewAsync));

        // hide the form while we redraw it... (also cancels whatever the *previous* activation's
        // own activationCancellation was, via ClearPreview - harmless if the caller already
        // cancelled and awaited it before calling this method, since cancelling an
        // already-cancelled source is a no-op)
        using (this.Telemetry.BeginTimer(new { }, "HideWindowAsync"))
        {
            await this.HideWindowAsync()
                .ConfigureAwait(false);
        }

        // capture this first so we get an accurate current mouse location
        // (in case the user moves it a few pixels while the form is rendered)
        var activatedLocation = MouseHelper.GetCursorPosition();

        var appSettings = this.ConfigHelper.AppSettings ?? throw new InvalidOperationException();

        DisplayInfo displayInfo;
        using (this.Telemetry.BeginTimer(new { }, "GetDisplayInfo"))
        {
            displayInfo = DeviceHelper.GetDisplayInfo();
        }

        // only local screens get a spotlight overlay - see PreviewPane_HoverTargetChanged
        var spotlightAreas = displayInfo.Devices
            .Where(device => device.Localhost)
            .SelectMany(device => device.Screens)
            .Select(screen => screen.DisplayArea)
            .ToList();

        var activatedScreen = displayInfo.Devices[0].GetScreenFromPoint(activatedLocation);
        if (activatedScreen is null)
        {
            // e.g. the monitor layout changed between reading the cursor and the screens -
            // there's nowhere to show the preview, so leave the window hidden
            logger.Warn($"no screen contains the activated location {activatedLocation}");
            return;
        }

        // appSettings.PreviewStyle is a raw settings file representation - it contains the custom
        // style settings regardless of PreviewType ("compact", "bezelled", "custom") so
        // we need to derive the visual representation to use whwn rendering - e.g. expand out
        // the "compact" or "bezelled" style, or clone the "custom" style settings.
        var previewStyle = appSettings.GetStyleForRendering();
        PreviewLayout previewLayout;
        using (this.Telemetry.BeginTimer(new { }, "GetPreviewLayout"))
        {
            previewLayout = LayoutHelper.GetPreviewLayout(
                previewStyle,
                displayInfo,
                maximumSize: activatedScreen.DisplayArea.Size);
        }

        // the preview pane draws the whole canvas style itself (margin and outer border
        // included), so this window is exactly the pane's size. PreviewLayout itself has no
        // desktop position (only a size - see PreviewLayout), so positioning the window on the
        // desktop - centered on the activated location, clamped to the activated screen - is
        // entirely this window's own job.
        var positionedHostOuterBounds = LayoutHelper.PositionOnScreen(new RectangleInfo(previewLayout.PreviewSize), activatedScreen, activatedLocation);

        // a newer activation superseding this one is the common, expected case under rapid
        // repeat activation - check here, before paying for the border render below, rather
        // than only ever noticing via a later awaited call
        cancellationToken.ThrowIfCancellationRequested();

        using (this.Telemetry.BeginTimer(new { }, "PositionWindowAsync"))
        {
            await this.PositionWindowAsync(positionedHostOuterBounds)
                .ConfigureAwait(false);
        }

        var windowRegion = PreviewWindow.GetWindowRegion(previewLayout);

        cancellationToken.ThrowIfCancellationRequested();

        // builds every screen's bezel + placeholder fill immediately, so there's something to
        // show as soon as the window becomes visible - screenshots backfill afterwards
        using (this.Telemetry.BeginTimer(new { }, "SetPreviewPaneLayoutAsync"))
        {
            await this.SetPreviewPaneLayoutAsync(previewLayout, activatedScreen)
                .ConfigureAwait(false);
        }

        // start a fresh cancellation scope right before it's first needed, rather than earlier
        // in the method - the gap between creating this and using it is exactly the window in
        // which a spurious PreviewWindow_Activated Deactivated event (e.g. from moving/hiding
        // the window above) could call ClearPreview and dispose it out from under us, so keep
        // that gap as small as possible. Linked to the caller's token, so either the caller
        // superseding this activation *or* the preview being cleared for any other reason (see
        // ClearPreview) stops the capture pipeline below.
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        this.activationCancellation = cancellation;

        var pipeline = new ScreenshotCapturePipeline(new PreviewPaneScreenshotSink(this.PreviewPane), cancellation.Token);

        // create one capture provider per device - see IScreenshotCaptureProvider/
        // DesktopScreenshotCaptureProvider remarks for why a single instance is safe (and
        // necessary) to share across all of that device's screens. Ownership of each provider
        // transfers to the pipeline - see ScreenshotCapturePipeline.DisposeAsync.
        var captureTasks = new List<(ScreenLayout ScreenLayout, Task<SKBitmap> CaptureTask)>();
        using (this.Telemetry.BeginTimer(new { }, "kickOffCaptureRequests"))
        {
            foreach (var deviceLayout in previewLayout.CanvasLayout.DeviceLayouts)
            {
                captureTasks.AddRange(pipeline.AddCaptureTasks(
                    deviceLayout, new DesktopScreenshotCaptureProvider()));
            }
        }

        // the activated screen's capture must complete before the window is shown,
        // otherwise a *later* capture of that screen would risk capturing the preview window
        // itself, since it's positioned on top of the activated screen. We only need the
        // capture itself to be done here, not the full initialisation of that screen's controls.
        var activatedCaptureTask = captureTasks
            .Single(entry => object.ReferenceEquals(entry.ScreenLayout.ScreenInfo, activatedScreen))
            .CaptureTask;

        try
        {
            // give every screen up to ScreenshotGracePeriod to finish capturing before
            // showing the window - a typical (fast, local) activation finishes well within
            // that and shows fully populated, and a screen whose capture is still executing
            // will have either a blank background image or a blurred version of the previous
            // screenshot shown instead until the capture is ready, at which point the screen's
            // image is automatically updated.
            var allCaptureTasks = captureTasks.Select(entry => entry.CaptureTask).ToArray();
            using (this.Telemetry.BeginTimer(new { }, "gracePeriodRace"))
            {
                await Task.WhenAny(Task.WhenAll(allCaptureTasks), Task.Delay(PreviewWindow.ScreenshotGracePeriod, cancellation.Token))
                    .ConfigureAwait(false);
            }

            using (this.Telemetry.BeginTimer(new { }, "activatedScreenCapture"))
            {
                await activatedCaptureTask
                    .ConfigureAwait(false);
            }

            using (this.Telemetry.BeginTimer(new { }, "ShowWindowAsync"))
            {
                await this.ShowWindowAsync(windowRegion.X, windowRegion.Y, windowRegion.Width, windowRegion.Height, windowRegion.CornerRadius, spotlightAreas, cancellation.Token)
                    .ConfigureAwait(false);
            }

            // not awaited - see IncludeSpotlightOverlayInCaptureAsync
            _ = this.IncludeSpotlightOverlayInCaptureAsync(allCaptureTasks, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // a newer activation superseded this one while we were still waiting on captures
            // - let it own showing the window instead of us doing so with what's now stale
            // layout/position state
        }
        catch (Exception ex)
        {
            // a genuine (non-cancellation) failure capturing the activated screen - unlike a
            // backfill screen's failure (see ObserveAndDisposeAsync), this one has to stop us
            // from showing the window at all, since we can't guarantee it's safe to reveal
            // without knowing that screen was actually captured
            logger.Error(ex, $"failed to capture the activated screen ({activatedScreen}); not showing the preview window");
        }
        finally
        {
            // don't hold ShowPreviewAsync open waiting for every screen to finish
            // backfilling - ObserveAndDisposeAsync logs any backfill capture failure and
            // disposes the pipeline's providers once everything's settled, whether or not we
            // ended up showing the window above
            _ = this.ObserveAndDisposeAsync(pipeline);
        }
    }

    private void ClearPreview()
    {
        this.activationCancellation?.Cancel();
        this.activationCancellation?.Dispose();
        this.activationCancellation = null;

        if (this.PreviewPane.Layout is null)
        {
            return;
        }

        this.PreviewPane.Layout = null;
        this.PreviewPane.ActiveScreen = null;
    }

    private void HideWindow()
    {
        // clip to an empty region rather than AppWindow.Hide() - see ApplyEmptyRectRegion's remarks
        this.ApplyEmptyRectRegion();
        this.HideSpotlightOverlay();
        this.ClearPreview();
    }

    private async Task HideWindowAsync()
    {
        await this.InvokeOnUiThreadAsync(
            () =>
            {
                this.HideWindow();
            }).ConfigureAwait(false);
    }

    /// <summary>
    /// Shows the window by swapping its clip region from empty (see <see cref="HideWindow"/>) to
    /// <paramref name="width"/> x <paramref name="height"/> at (<paramref name="x"/>, <paramref name="y"/>)
    /// with a curved corner mask.
    /// </summary>
    private async Task ShowWindowAsync(int x, int y, int width, int height, int cornerRadius, IReadOnlyList<RectangleInfo> spotlightAreas, CancellationToken cancellationToken)
    {
        await this.InvokeOnUiThreadAsync(
            () =>
            {
                // the activation can be cancelled (e.g. a right-click) in the gap between
                // this callback being queued via DispatcherQueue.TryEnqueue and it actually
                // running - that queuing is asynchronous even when called from the UI thread,
                // while HideWindow/ClearPreview run synchronously the moment a right-click is
                // handled, so without this check a queued reveal could still run *after* the
                // content it's about to reveal has already been wiped, showing an empty,
                // unstyled window instead of leaving it hidden
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                var presenter = this.AppWindow.Presenter as OverlappedPresenter
                    ?? throw new InvalidOperationException();
                if (!this.Visible)
                {
                    // we seem to need to turn off topmost and then re-enable it again
                    // when we show the form - otherwise it doesn't always get shown topmost...
                    presenter.IsAlwaysOnTop = false;
                    presenter.IsAlwaysOnTop = true;
                }

                this.ApplyRoundRectRegion(x, y, width, height, cornerRadius);

                // we have to activate the window to make sure the deactivate event fires
                this.Activate();
                this.FocusPreviewPane();

                // in the same dispatch as the reveal above, so the dim layer and the preview
                // appear together rather than a frame apart
                this.ShowSpotlightOverlay(spotlightAreas);
            }).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes the spotlight overlay visible to screen recorders once every screen's capture has
    /// finished.
    /// </summary>
    /// <remarks>
    /// The overlay is shown straight away alongside the preview, but some screens' captures can
    /// still be running at that point - so it starts out excluded from screen capture (see
    /// <see cref="SpotlightOverlay.Show"/>), keeping the dim layer out of our own screenshots.
    /// That exclusion applies to every capture api though, screen recorders included, so as
    /// soon as our captures are done it's lifted again.
    ///
    /// Not awaited by <see cref="ShowPreviewAsync"/>, for the same reason it doesn't wait on
    /// backfill captures itself - and capture failures are logged by
    /// <see cref="ObserveAndDisposeAsync"/>, so this only cares that they've finished.
    /// </remarks>
    private async Task IncludeSpotlightOverlayInCaptureAsync(IEnumerable<Task> captureTasks, CancellationToken cancellationToken)
    {
        try
        {
            await Task.WhenAll(captureTasks)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

            await this.InvokeOnUiThreadAsync(
                () =>
                {
                    // the preview may have been closed (or superseded) while we waited - the
                    // next activation's Show excludes it from capture again anyway, but there's
                    // no point touching windows that are hidden
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    this.spotlightOverlay.IncludeInCapture();
                }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.Logger.Error(ex, "failed to make the spotlight overlay visible to screen capture");
        }
    }

    private void ShowSpotlightOverlay(IReadOnlyList<RectangleInfo> spotlightAreas)
    {
        try
        {
            // directly below this window, so the preview stays on top of the dim layer
            if (!this.spotlightOverlay.Show(spotlightAreas, (nint)this.hWnd))
            {
                // SPIKE: e.g. pre-2004 Windows - screens still being captured will pick up the
                // dim layer. Not worth handling until we know it matters.
                this.Logger.Warn("couldn't exclude the spotlight overlay from screen capture");
            }
        }
        catch (Exception ex)
        {
            // SPIKE: never let the overlay stop the preview itself from showing
            this.Logger.Error(ex, "failed to show the spotlight overlay");
        }
    }

    private void HideSpotlightOverlay()
    {
        try
        {
            this.spotlightOverlay.Hide();
        }
        catch (Exception ex)
        {
            this.Logger.Error(ex, "failed to hide the spotlight overlay");
        }
    }

    /// <summary>
    /// Resize and position the form.
    /// </summary>
    private async Task PositionWindowAsync(RectangleInfo bounds)
    {
        await this.InvokeOnUiThreadAsync(
            () =>
            {
                // note - do this with two calls to MoveAndResize rather than one as there appears to
                // be an issue with dpi scaling even when using PerMonitorV2, where if the window is
                // resized *and* moved in one call the resize uses the scaling of the *current*
                // monitor before it's moved.
                //
                // If the move then happens to be to a different monitor, *and* the monitor has a
                // different dpi scaling configured, the window size is then wrong for the dpi scaling
                // of the new monitor.
                //
                // the workaround seems to be to call MoveAndResize twice - the first call might
                // resize it incorrectly, but it moves the window to the correct monitor, and the
                // second call then resizes it correctly.
                //
                // see https://github.com/mikeclayton/FancyMouse/issues/2 for more details
                var windowBounds = new RectInt32((int)bounds.X, (int)bounds.Y, (int)bounds.Width, (int)bounds.Height);
                this.AppWindow.MoveAndResize(windowBounds);
                this.AppWindow.MoveAndResize(windowBounds);
            }).ConfigureAwait(false);
    }
}
