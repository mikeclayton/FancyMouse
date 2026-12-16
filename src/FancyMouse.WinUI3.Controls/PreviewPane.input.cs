using FancyMouse.Models.Display;
using FancyMouse.Models.Drawing;
using FancyMouse.Models.Layout;

using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;

using Windows.System;

namespace FancyMouse.WinUI3.Controls;

public sealed partial class PreviewPane
{
    private void PreviewPane_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.Pointer.PointerDeviceType.Equals(PointerDeviceType.Mouse))
        {
            // not a mouse click
            return;
        }

        var pointerPoint = e.GetCurrentPoint(this);
        if (pointerPoint.Properties.IsRightButtonPressed)
        {
            this.Cancel?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!pointerPoint.Properties.IsLeftButtonPressed)
        {
            return;
        }

        var target = this.GetPointerTarget(pointerPoint);
        if (target is not { } clicked)
        {
            return;
        }

        this.NavigateTo?.Invoke(this, new NavigateToEventArgs(clicked.Device, clicked.Location));
    }

    private void PreviewPane_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!e.Pointer.PointerDeviceType.Equals(PointerDeviceType.Mouse))
        {
            return;
        }

        this.SetHoverTarget(this.GetPointerTarget(e.GetCurrentPoint(this)));
    }

    private void PreviewPane_PointerExited(object sender, PointerRoutedEventArgs e)
        => this.SetHoverTarget(null);

    /// <summary>
    /// Raises <see cref="HoverTargetChanged"/>, but only when the target actually changes -
    /// pointer moves within the same physical pixel (common when the preview is scaled down a
    /// long way) aren't worth a redraw on the host's side.
    /// </summary>
    private void SetHoverTarget((DeviceInfo Device, PointInfo Location)? target)
    {
        var previous = this.hoverTarget;
        var unchanged = (previous, target) switch
        {
            (null, null) => true,
            ({ } a, { } b) => ReferenceEquals(a.Device, b.Device)
                && a.Location.X == b.Location.X
                && a.Location.Y == b.Location.Y,
            _ => false,
        };
        if (unchanged)
        {
            return;
        }

        this.hoverTarget = target;
        this.HoverTargetChanged?.Invoke(
            this, new HoverTargetChangedEventArgs(target?.Device, target?.Location));
    }

    /// <summary>
    /// Works out which device/screen the pointer is over, and the physical desktop location on
    /// that screen it corresponds to - shared by clicking and hovering so the spotlight shows
    /// exactly where a click would land. <see langword="null"/> when it isn't over a screenshot.
    /// </summary>
    private (DeviceInfo Device, PointInfo Location)? GetPointerTarget(PointerPoint pointerPoint)
    {
        var layout = this.Layout;
        if (layout is null)
        {
            return null;
        }

        // the pointer position is in DIPs, relative to this control - scale it up to the
        // same physical-pixel space that Layout's bounds are expressed in
        var scale = this.GetRasterizationScale();
        var pointerLocation = new PointInfo((decimal)pointerPoint.Position.X, (decimal)pointerPoint.Position.Y)
            .Scale((decimal)scale);

        // work out which screenshot the pointer is over, keeping the owning device too
        var targetEntry = layout.CanvasLayout.DeviceLayouts
            .SelectMany(deviceLayout => deviceLayout.ScreenLayouts.Select(
                screenLayout => (DeviceLayout: deviceLayout, ScreenLayout: screenLayout)))
            .SingleOrDefault(
                entry => entry.ScreenLayout.ScreenBounds.OuterBounds.Contains(pointerLocation));
        if (targetEntry.ScreenLayout is null)
        {
            return null;
        }

        // scale up the pointer position onto the physical screen - the aspect ratio of the screenshot
        // might be distorted compared to the physical screen due to the borders around the
        // screenshot, so we need to work out the target location on the physical screen first
        var targetDisplayArea = targetEntry.ScreenLayout.ScreenInfo.DisplayArea;
        var targetLocation = pointerLocation
            .Stretch(
                source: targetEntry.ScreenLayout.ScreenBounds.ContentBounds,
                target: targetDisplayArea)
            .Clamp(
                new(
                    x: targetDisplayArea.X + 1,
                    y: targetDisplayArea.Y + 1,
                    width: targetDisplayArea.Width - 1,
                    height: targetDisplayArea.Height - 1))
            .Truncate();

        return (targetEntry.DeviceLayout.DeviceInfo, targetLocation);
    }

    /// <summary>
    /// Maps 1-9/numpad/P/Left/Right/Home/End to <see cref="NavigateTo"/> and Escape to
    /// <see cref="Cancel"/>, entirely from <see cref="Layout"/> and <see cref="ActiveScreen"/> -
    /// no live desktop/cursor state needed. Screen numbering and Home/End use the flattened
    /// device/screen order (<see cref="GetOrderedScreens"/>), which matches
    /// <c>ScreenHelper.GetAllScreens()</c>'s order since <c>LayoutHelper.GetPreviewLayout</c>
    /// builds <see cref="Layout"/> from that same list via order-preserving projections.
    /// </summary>
    private void PreviewPane_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            this.Cancel?.Invoke(this, EventArgs.Empty);
            return;
        }

        var layout = this.Layout;
        var activeScreen = this.ActiveScreen;
        if (layout is null || activeScreen is null)
        {
            return;
        }

        var orderedScreens = this.GetOrderedScreens(layout);
        if (orderedScreens.Count == 0)
        {
            return;
        }

        var currentIndex = orderedScreens.FindIndex(
            entry => entry.ScreenLayout.ScreenInfo.Equals(activeScreen));

        var target = e.Key switch
        {
            >= VirtualKey.Number1 and <= VirtualKey.Number9 =>
                PreviewPane.ElementAtOrDefault(orderedScreens, (e.Key - VirtualKey.Number0) - 1),
            >= VirtualKey.NumberPad1 and <= VirtualKey.NumberPad9 =>
                PreviewPane.ElementAtOrDefault(orderedScreens, (e.Key - VirtualKey.NumberPad0) - 1),
            VirtualKey.P =>
                orderedScreens.SingleOrDefault(entry => entry.ScreenLayout.ScreenInfo.Primary),
            VirtualKey.Left when currentIndex >= 0 =>
                orderedScreens[(currentIndex - 1 + orderedScreens.Count) % orderedScreens.Count],
            VirtualKey.Right when currentIndex >= 0 =>
                orderedScreens[(currentIndex + 1) % orderedScreens.Count],
            VirtualKey.Home => orderedScreens[0],
            VirtualKey.End => orderedScreens[^1],
            _ => default,
        };

        if (target.ScreenLayout is null)
        {
            return;
        }

        this.NavigateTo?.Invoke(
            this,
            new NavigateToEventArgs(
                target.DeviceLayout.DeviceInfo, target.ScreenLayout.ScreenInfo.DisplayArea.Midpoint));
    }

    private List<(DeviceLayout DeviceLayout, ScreenLayout ScreenLayout)> GetOrderedScreens(PreviewLayout layout)
        => layout.CanvasLayout.DeviceLayouts
            .SelectMany(deviceLayout => deviceLayout.ScreenLayouts.Select(
                screenLayout => (DeviceLayout: deviceLayout, ScreenLayout: screenLayout)))
            .ToList();

    private static (DeviceLayout DeviceLayout, ScreenLayout ScreenLayout) ElementAtOrDefault(
        List<(DeviceLayout DeviceLayout, ScreenLayout ScreenLayout)> screens, int index)
        => (index >= 0 && index < screens.Count) ? screens[index] : default;
}
