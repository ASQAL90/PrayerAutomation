using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace PrayerAutomation.UI;

/// <summary>Numeric text input with paste filtering, overlay errors, and range validation.</summary>
internal sealed class NumericInputBehavior
{
    private readonly TextBox _input;
    private readonly TextBlock _error;
    private readonly Popup? _errorPopup;
    private readonly double _minimum;
    private readonly double _maximum;
    private readonly bool _allowDecimal;
    private readonly bool _allowNegative;
    private readonly string _rangeHint;
    private readonly Brush? _originalBorderBrush;
    private bool _isValid = true;

    internal NumericInputBehavior(TextBox input, TextBlock error, double minimum, double maximum,
        bool allowDecimal, bool allowNegative, string rangeHint, Popup? errorPopup = null)
    {
        _input = input;
        _error = error;
        _errorPopup = errorPopup;
        _minimum = minimum;
        _maximum = maximum;
        _allowDecimal = allowDecimal;
        _allowNegative = allowNegative;
        _rangeHint = rangeHint;
        _originalBorderBrush = input.BorderBrush;
        _input.PreviewTextInput += OnPreviewTextInput;
        _input.PreviewKeyDown += OnPreviewKeyDown;
        DataObject.AddPastingHandler(_input, OnPaste);
        _input.TextChanged += (_, _) => Validate();
        _input.GotFocus += (_, _) =>
        {
            if (!_isValid) ShowInvalid(_rangeHint);
        };
        _input.LostFocus += (_, _) =>
        {
            Validate();
            DismissOverlay();
        };
        // ScrollChanged bubbles *up* from the ScrollViewer, so listening on the
        // TextBox never fires. Attach to the real ancestor and keep the popup
        // anchored to the field instead of letting it drift across the page.
        _input.Loaded += (_, _) => AttachScrollTracking();
    }

    /// <summary>Repositions the overlay when the owning ScrollViewer scrolls.</summary>
    private void AttachScrollTracking()
    {
        if (_errorPopup is null) return;
        for (DependencyObject? parent = VisualTreeHelper.GetParent(_input);
             parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is ScrollViewer viewer)
            {
                viewer.ScrollChanged += (_, _) => UpdateOverlayForScroll(viewer);
                return;
            }
        }
    }

    /// <summary>Raised after the full value's validity changes.</summary>
    internal event Action? ValidationChanged;
    internal bool IsValid => _isValid;

    /// <summary>Moves keyboard focus to the invalid field without changing its value.</summary>
    internal void FocusInput() => _input.Focus();

    /// <summary>Rejects unsupported characters while preserving minus, decimal separators, and navigation.</summary>
    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text)) return;
        foreach (char c in e.Text)
        {
            bool valid = char.IsDigit(c) || (_allowDecimal && c is '.' or ',') || (_allowNegative && c is '-' or '+');
            if (valid) continue;
            e.Handled = true;
            ShowWarning("Karakter tidak didukung. " + _rangeHint);
            return;
        }
    }

    /// <summary>Prevents spaces from being inserted into a numeric value.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space) e.Handled = true;
    }

    /// <summary>Validates pasted content as a whole rather than silently truncating it.</summary>
    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetData(DataFormats.Text) is not string text)
        {
            e.CancelCommand();
            return;
        }
        foreach (char c in text)
        {
            bool valid = char.IsDigit(c) || char.IsWhiteSpace(c) || (_allowDecimal && c is '.' or ',') ||
                (_allowNegative && c is '-' or '+');
            if (valid) continue;
            e.CancelCommand();
            ShowWarning("Tempel hanya angka yang valid. " + _rangeHint);
            return;
        }
        Validate();
    }

    /// <summary>Validates the complete value using current and invariant numeric formats.</summary>
    private void Validate()
    {
        string text = _input.Text.Trim();
        bool valid;
        if (_allowDecimal)
        {
            valid = double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) ||
                double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
            valid = valid && double.IsFinite(value) && value >= _minimum && value <= _maximum;
        }
        else
        {
            valid = int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int value) ||
                int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
            valid = valid && value >= _minimum && value <= _maximum;
        }
        _isValid = valid;
        if (valid)
        {
            HideError();
            _input.ToolTip = _rangeHint;
        }
        else
        {
            ShowInvalid(_rangeHint);
        }
        ValidationChanged?.Invoke();
    }

    /// <summary>Shows a warning without changing the validity of the current text.</summary>
    private void ShowWarning(string message)
    {
        _error.Text = message;
        _error.Visibility = Visibility.Visible;
        if (_errorPopup is not null) _errorPopup.IsOpen = true;
        _input.BorderBrush = ThemeManager.ToBrush(ThemeManager.Current.ErrorText);
        _input.ToolTip = message;
    }

    /// <summary>Displays the error for an invalid complete value.</summary>
    private void ShowInvalid(string message)
    {
        _isValid = false;
        ShowWarning(message);
    }

    /// <summary>Anchors the overlay while the field is visible and dismisses it offscreen.</summary>
    private void UpdateOverlayForScroll(ScrollViewer viewer)
    {
        if (_errorPopup is not { IsOpen: true }) return;
        try
        {
            GeneralTransform transform = _input.TransformToAncestor(viewer);
            Rect bounds = transform.TransformBounds(
                new Rect(0, 0, _input.ActualWidth, _input.ActualHeight));
            if (bounds.Bottom < 0 || bounds.Top > viewer.ViewportHeight ||
                bounds.Right < 0 || bounds.Left > viewer.ViewportWidth)
                DismissOverlay();
            else
                RepositionOverlay();
        }
        catch (InvalidOperationException)
        {
            DismissOverlay();
        }
    }

    /// <summary>Keeps the open overlay aligned with its input after a layout/scroll change.</summary>
    internal void RepositionOverlay()
    {
        if (_errorPopup is not { IsOpen: true }) return;
        try
        {
            // WPF has no public Popup.Reposition() on this target. Nudging the
            // offset and restoring it forces placement to be recalculated from
            // the PlacementTarget's new position after scrolling.
            double offset = _errorPopup.HorizontalOffset;
            _errorPopup.HorizontalOffset = offset + 0.001;
            _errorPopup.HorizontalOffset = offset;
        }
        catch (InvalidOperationException) { DismissOverlay(); }
    }

    /// <summary>Closes only the overlay; the red border and tooltip stay until the value is valid.</summary>
    internal void DismissOverlay()
    {
        if (_errorPopup is not null) _errorPopup.IsOpen = false;
    }

    /// <summary>Clears the warning, overlay, and border.</summary>
    private void HideError()
    {
        _error.Visibility = Visibility.Collapsed;
        _error.Text = "";
        if (_errorPopup is not null) _errorPopup.IsOpen = false;
        _input.BorderBrush = _originalBorderBrush;
    }
}
