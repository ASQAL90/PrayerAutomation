using System.Globalization;
using System.Text;
using System.Windows;

namespace PrayerAutomation.UI;

/// <summary>Technical descriptor of one UI Automation element near a taskbar slot.</summary>
/// <param name="Type">Control type programmatic name without its prefix.</param>
/// <param name="ClassName">Automation class name.</param>
/// <param name="AutomationId">Automation identifier.</param>
/// <param name="NameLength">Length of the accessible name; the name text itself is never logged.</param>
/// <param name="Bounds">Element bounds in taskbar client coordinates.</param>
internal readonly record struct AutomationElementDescriptor(string Type, string ClassName,
    string AutomationId, int NameLength, Rect Bounds);

/// <summary>Technical descriptor of one native child window of the taskbar host.</summary>
/// <param name="ClassName">Window class name.</param>
/// <param name="Bounds">Window bounds in taskbar client coordinates.</param>
/// <param name="Visible">Whether the child window reports visible.</param>
internal readonly record struct NativeChildDescriptor(string ClassName, Rect Bounds, bool Visible);

/// <summary>Formats privacy-safe diagnostic tokens for the unmasked probe around the panel slot.</summary>
internal static class TaskbarSlotProbeFormatter
{
    private const int MaxEntries = 8;
    private const double NearMargin = 240;

    /// <summary>Formats the slot, unmasked drawn runs, UIA outcome, and nearby element descriptors.</summary>
    /// <param name="slot">Installed panel bounds in taskbar client coordinates, or null.</param>
    /// <param name="unmaskedRuns">Runs drawn with the panel hidden, or null when sampling failed.</param>
    /// <param name="uiaStatus">Outcome of the coordinated UI Automation probe.</param>
    /// <param name="uiaControls">Number of controls reported by UI Automation when completed.</param>
    /// <param name="elements">Automation elements captured near the taskbar ends.</param>
    /// <param name="children">Native taskbar child windows captured during the same capture.</param>
    /// <returns>A single-line technical diagnostic detail.</returns>
    internal static string Format(Rect? slot, IReadOnlyList<Rect>? unmaskedRuns,
        TaskbarAutomationProbeStatus uiaStatus, int uiaControls,
        IReadOnlyList<AutomationElementDescriptor> elements,
        IReadOnlyList<NativeChildDescriptor> children)
    {
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(children);
        Rect slotRect = slot is Rect value && !value.IsEmpty ? value : Rect.Empty;
        bool hasSlot = !slotRect.IsEmpty;
        bool horizontal = !hasSlot || slotRect.Width >= slotRect.Height;
        var slotRuns = new List<string>();
        bool slotInk = false;
        if (hasSlot && unmaskedRuns is not null)
        {
            foreach (Rect run in unmaskedRuns)
            {
                if (run.IsEmpty || run.Width <= 0 || run.Height <= 0) continue;
                bool overlaps = horizontal
                    ? run.Right > slotRect.Left && run.Left < slotRect.Right
                    : run.Bottom > slotRect.Top && run.Top < slotRect.Bottom;
                if (!overlaps) continue;
                slotInk = true;
                if (slotRuns.Count < MaxEntries) slotRuns.Add(RangeToken(run, horizontal));
            }
        }

        int uiaNear = 0;
        var elementTokens = new List<string>();
        foreach (AutomationElementDescriptor element in elements)
        {
            if (!hasSlot || !NearSlot(element.Bounds, slotRect, horizontal)) continue;
            uiaNear++;
            if (elementTokens.Count >= MaxEntries) continue;
            elementTokens.Add(string.Join("~",
                Sanitize(element.Type), Sanitize(element.ClassName), Sanitize(element.AutomationId),
                Math.Max(0, element.NameLength).ToString(CultureInfo.InvariantCulture),
                RectToken(element.Bounds)));
        }

        var childTokens = new List<string>();
        foreach (NativeChildDescriptor child in children)
        {
            if (hasSlot && !NearSlot(child.Bounds, slotRect, horizontal)) continue;
            if (childTokens.Count >= MaxEntries) continue;
            childTokens.Add($"{Sanitize(child.ClassName)}~{(child.Visible ? "true" : "false")}~{RectToken(child.Bounds)}");
        }

        string uiaToken = uiaStatus switch
        {
            TaskbarAutomationProbeStatus.Completed => "completed",
            TaskbarAutomationProbeStatus.TimedOut => "timedOut",
            _ => "failed"
        };
        var builder = new StringBuilder();
        builder.Append("slot=").Append(hasSlot ? RectToken(slotRect) : "none");
        builder.Append(" probe=").Append(unmaskedRuns is null ? "failed" : "ok");
        builder.Append(" slotInk=").Append(slotInk ? "true" : "false");
        builder.Append(" slotRuns=").Append(slotRuns.Count == 0 ? "none" : string.Join("|", slotRuns));
        builder.Append(" unmaskedRuns=")
            .Append(unmaskedRuns is null ? "none" : unmaskedRuns.Count.ToString(CultureInfo.InvariantCulture));
        builder.Append(" uia=").Append(uiaToken);
        builder.Append(" uiaControls=").Append(Math.Max(0, uiaControls).ToString(CultureInfo.InvariantCulture));
        builder.Append(" uiaNear=").Append(uiaNear.ToString(CultureInfo.InvariantCulture));
        builder.Append(" uiaElements=").Append(elementTokens.Count == 0 ? "none" : $"[{string.Join(";", elementTokens)}]");
        builder.Append(" children=").Append(childTokens.Count == 0 ? "none" : $"[{string.Join(";", childTokens)}]");
        return builder.ToString();
    }

    private static bool NearSlot(Rect bounds, Rect slot, bool horizontal)
    {
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return false;
        return horizontal
            ? bounds.Right >= slot.Left - NearMargin && bounds.Left <= slot.Right + NearMargin
            : bounds.Bottom >= slot.Top - NearMargin && bounds.Top <= slot.Bottom + NearMargin;
    }

    private static string RangeToken(Rect run, bool horizontal)
    {
        int start = Round(horizontal ? run.Left : run.Top);
        int end = Round(horizontal ? run.Right : run.Bottom);
        return $"{start.ToString(CultureInfo.InvariantCulture)}-{end.ToString(CultureInfo.InvariantCulture)}";
    }

    private static string RectToken(Rect rectangle) =>
        string.Join(",", Round(rectangle.Left).ToString(CultureInfo.InvariantCulture),
            Round(rectangle.Top).ToString(CultureInfo.InvariantCulture),
            Round(rectangle.Width).ToString(CultureInfo.InvariantCulture),
            Round(rectangle.Height).ToString(CultureInfo.InvariantCulture));

    private static int Round(double value) =>
        (int)Math.Round(double.IsFinite(value) ? value : 0, MidpointRounding.AwayFromZero);

    private static string Sanitize(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "-";
        var builder = new StringBuilder(Math.Min(value.Length, 96));
        foreach (char character in value)
        {
            if (builder.Length >= 96) break;
            bool plain = character < 128 &&
                (char.IsLetterOrDigit(character) || character is '.' or '_' or '-' or '@');
            builder.Append(plain ? character : '_');
        }
        return builder.Length == 0 ? "-" : builder.ToString();
    }
}
