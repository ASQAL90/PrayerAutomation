using System;
using System.Collections.Generic;

namespace PrayerAutomation.UI;

/// <summary>Pure layout helpers for the eight-column lock-screen history grid.</summary>
internal static class LockScreenHistoryGrid
{
    /// <summary>Fixed number of cells per row in the cleanup dialog.</summary>
    internal const int Columns = 8;

    /// <summary>Pads the items to a full row with non-selectable placeholder cells.</summary>
    /// <typeparam name="T">Grid item type.</typeparam>
    /// <param name="items">Real items in display order.</param>
    /// <param name="columns">Number of cells per row.</param>
    /// <param name="placeholder">Shared cell used for empty positions.</param>
    /// <returns>The original list when already aligned, or a padded copy.</returns>
    internal static IReadOnlyList<T> PadToGrid<T>(IReadOnlyList<T> items, int columns, T placeholder)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(placeholder);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        int padding = (columns - items.Count % columns) % columns;
        if (padding == 0) return items;
        var padded = new List<T>(items.Count + padding);
        padded.AddRange(items);
        for (int index = 0; index < padding; index++) padded.Add(placeholder);
        return padded;
    }

    /// <summary>Returns how many grid rows the given cell count needs.</summary>
    /// <param name="cellCount">Number of cells including placeholders.</param>
    /// <param name="columns">Number of cells per row.</param>
    /// <returns>The row count, at least zero.</returns>
    internal static int Rows(int cellCount, int columns)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cellCount);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        return (cellCount + columns - 1) / columns;
    }
}
