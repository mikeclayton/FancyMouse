using FancyMouse.Windows.Helpers;
using FancyMouse.WinUI3.Controls;

using Microsoft.UI.Xaml;

namespace FancyMouse.WinUI3.UI;

internal sealed partial class PreviewWindow
{
    /// <summary>
    /// Wires up every event handler this window subscribes to.
    /// Called from <see cref="InitializeWindow"/>.
    /// </summary>
    private void InitializeEvents()
    {
        this.Activated += this.PreviewWindow_Activated;
        this.Closed += (_, _) => this.spotlightOverlay.Dispose();
        this.PreviewPane.NavigateTo += this.PreviewPane_NavigateTo;
        this.PreviewPane.Cancel += this.PreviewPane_Cancel;
        this.PreviewPane.HoverTargetChanged += this.PreviewPane_HoverTargetChanged;
    }

    private void PreviewWindow_Activated(object sender, WindowActivatedEventArgs e)
    {
        switch (e.WindowActivationState)
        {
            case WindowActivationState.CodeActivated:
                this.FocusPreviewPane();
                break;
            case WindowActivationState.Deactivated:
                this.HideWindow();
                break;
            default:
                throw new InvalidOperationException();
        }
    }

    /// <summary>
    /// Handles a navigation signal from <see cref="PreviewPane"/> - a screenshot click or the
    /// equivalent keyboard shortcut (see <see cref="PreviewPane.NavigateTo"/>).
    /// </summary>
    private void PreviewPane_NavigateTo(object? sender, NavigateToEventArgs e)
    {
        var logger = this.Logger;

        logger.Info(string.Join(
            '\n',
            "-----------",
            nameof(PreviewWindow.PreviewPane_NavigateTo),
            "-----------",
            $"device   = {e.Device.Hostname}",
            $"location = {e.Location}"));

        MouseHelper.SetCursorPosition(e.Location);
        this.HideWindow();
    }

    /// <summary>
    /// Moves the desktop spotlight to wherever the pointer is aimed on the preview. Only local
    /// screens have an overlay - a remote device's screens have nothing here to light up.
    /// </summary>
    private void PreviewPane_HoverTargetChanged(object? sender, HoverTargetChangedEventArgs e)
    {
        var location = (e.Device?.Localhost == true) ? e.Location : null;
        try
        {
            this.spotlightOverlay.SetSpotlight(location);
        }
        catch (Exception ex)
        {
            // SPIKE: never let the overlay break the preview itself
            this.Logger.Error(ex, "failed to update the spotlight overlay");
        }
    }

    private void PreviewPane_Cancel(object? sender, EventArgs e)
    {
        this.HideWindow();
    }
}
