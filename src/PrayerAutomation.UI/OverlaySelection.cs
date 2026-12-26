// Attached selection state for color-overlay segmented buttons and swatches.
using System.Windows;

namespace PrayerAutomation.UI;

/// <summary>Carries the selected state of overlay choice buttons so their style can bind it to theme brushes.</summary>
internal static class OverlaySelection
{
    /// <summary>Attached property marking a button as the active overlay choice.</summary>
    internal static readonly DependencyProperty IsSelectedProperty = DependencyProperty.RegisterAttached(
        "IsSelected", typeof(bool), typeof(OverlaySelection), new PropertyMetadata(false));

    /// <summary>Gets whether the target is the active overlay choice.</summary>
    /// <param name="target">The dependency object to read.</param>
    /// <returns>True when the target is selected.</returns>
    public static bool GetIsSelected(DependencyObject target) => (bool)target.GetValue(IsSelectedProperty);

    /// <summary>Sets whether the target is the active overlay choice.</summary>
    /// <param name="target">The dependency object to update.</param>
    /// <param name="value">True to mark the target as selected.</param>
    public static void SetIsSelected(DependencyObject target, bool value) => target.SetValue(IsSelectedProperty, value);
}
