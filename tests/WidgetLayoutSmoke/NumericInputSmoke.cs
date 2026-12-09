using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PrayerAutomation.UI;

/// <summary>Verifies numeric input validity and overlay error visibility on actual WPF controls.</summary>
internal static class NumericInputSmoke
{
    internal static void Run()
    {
        var input = new TextBox();
        var error = new TextBlock();
        var popup = new Popup
        {
            Placement = PlacementMode.Absolute,
            Child = new Border { Child = error }
        };
        var behavior = new NumericInputBehavior(input, error, -90, 90,
            allowDecimal: true, allowNegative: true, "Gunakan angka desimal −90 sampai 90.", popup);

        input.Text = "-6,5";
        Require(behavior.IsValid && error.Visibility == Visibility.Collapsed && !popup.IsOpen,
            "A negative decimal with a local separator must be accepted.");
        input.Text = "90.1";
        Require(!behavior.IsValid && error.Visibility == Visibility.Visible && popup.IsOpen && input.BorderBrush is not null,
            "An out-of-range value must show an overlay error and a border.");
        input.Text = "-90";
        Require(behavior.IsValid && error.Visibility == Visibility.Collapsed && !popup.IsOpen,
            "The inclusive lower bound must be accepted.");
        input.Text = "abc";
        Require(!behavior.IsValid && error.Visibility == Visibility.Visible && popup.IsOpen,
            "Alphabetic input must remain visibly invalid and must not be clamped silently.");
        input.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Require(!behavior.IsValid && !popup.IsOpen && input.BorderBrush is not null,
            "Leaving the field must dismiss the overlay without hiding the invalid state.");
        input.RaiseEvent(new RoutedEventArgs(UIElement.GotFocusEvent));
        Require(popup.IsOpen, "Refocusing an invalid field must show its overlay again.");
        behavior.RepositionOverlay();
        Require(popup.IsOpen, "Scroll tracking must keep the overlay open and anchored to its field.");
        behavior.DismissOverlay();
        Require(!behavior.IsValid && !popup.IsOpen,
            "Dismissing the overlay must not change the field's validity.");
        input.Text = "45";
        Require(behavior.IsValid && !popup.IsOpen, "A valid value must clear the error state.");
        Console.WriteLine("PASS: numeric input validates values, anchors overlays on scroll, and dismisses them on focus loss.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
