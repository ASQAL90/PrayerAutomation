namespace PrayerAutomation.UI;

/// <summary>Recovery state relevant to the guided lock-screen repair window.</summary>
internal enum LockScreenRepairRecoveryState
{
    /// <summary>No restore journal is waiting for attention.</summary>
    None,

    /// <summary>A normal transaction is still active and must complete first.</summary>
    Active,

    /// <summary>The last restore stopped because no user-owned source could be proven.</summary>
    Blocked
}

/// <summary>
/// Keeps an active transaction separate from a blocked recovery. A blocked journal is
/// inert and needs the guided Picture repair; an active transaction must not be
/// overwritten or closed by a repair-window action.
/// </summary>
internal static class LockScreenRepairRecoveryPolicy
{
    /// <summary>Resolves the journal state from the scheduler and restore-journal evidence.</summary>
    internal static LockScreenRepairRecoveryState Resolve(bool hasPendingRecovery, bool restoreBlocked)
    {
        if (!hasPendingRecovery) return LockScreenRepairRecoveryState.None;
        return restoreBlocked ? LockScreenRepairRecoveryState.Blocked : LockScreenRepairRecoveryState.Active;
    }

    /// <summary>True when an unrestricted repair action may change Windows state.</summary>
    internal static bool AllowsRepairActions(LockScreenRepairRecoveryState state) =>
        state == LockScreenRepairRecoveryState.None;

    /// <summary>
    /// True when a read-only verification may run. An active transaction owns the
    /// current state until it finishes; a blocked journal is safe to inspect.
    /// </summary>
    internal static bool AllowsVerification(LockScreenRepairRecoveryState state) =>
        state != LockScreenRepairRecoveryState.Active;

    /// <summary>
    /// True when a mode switch may change Windows state. A blocked journal may only
    /// prepare Picture mode; the target is verified here rather than trusted from a caller flag.
    /// </summary>
    internal static bool AllowsModeSwitch(LockScreenRepairRecoveryState state,
        LockScreenBackgroundMode target, bool managedByPolicy)
    {
        if (managedByPolicy) return false;
        return state == LockScreenRepairRecoveryState.None ||
            state == LockScreenRepairRecoveryState.Blocked && target == LockScreenBackgroundMode.Picture;
    }

    /// <summary>True only when one specific action is allowed under the current recovery and policy state.</summary>
    internal static bool AllowsRepairAction(LockScreenRepairRecoveryState state, bool isPictureRecoveryPath,
        bool managedByPolicy)
    {
        if (managedByPolicy) return false;
        return state == LockScreenRepairRecoveryState.None ||
            state == LockScreenRepairRecoveryState.Blocked && isPictureRecoveryPath;
    }
}
