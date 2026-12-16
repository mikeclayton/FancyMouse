using FancyMouse.Models.Display;
using FancyMouse.Models.Drawing;

namespace FancyMouse.WinUI3.Controls;

/// <summary>
/// Implements the HoverTargetChanged event the PreviewPane uses to tell the hosting
/// application where the cursor would land if the user clicked right now - e.g. so it can
/// show that location on the real desktop.
/// </summary>
public sealed class HoverTargetChangedEventArgs : EventArgs
{
    public HoverTargetChangedEventArgs(DeviceInfo? device, PointInfo? location)
    {
        if ((device is null) != (location is null))
        {
            throw new ArgumentException($"{nameof(device)} and {nameof(location)} must both be set, or both be null.");
        }

        this.Device = device;
        this.Location = location;
    }

    /// <summary>
    /// Gets the device the hovered screen belongs to, or <see langword="null"/> if the pointer
    /// isn't over any screen.
    /// </summary>
    public DeviceInfo? Device
    {
        get;
    }

    /// <summary>
    /// Gets the physical desktop location the pointer maps onto - the same location a click
    /// would pass in <see cref="NavigateToEventArgs.Location"/> - or <see langword="null"/> if
    /// the pointer isn't over any screen.
    /// </summary>
    public PointInfo? Location
    {
        get;
    }
}
