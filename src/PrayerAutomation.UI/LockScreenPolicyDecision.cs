using System;
using System.IO;
using System.Security;

namespace PrayerAutomation.UI;

/// <summary>Known state of the device lock-screen policy.</summary>
internal enum LockScreenPolicyState
{
    /// <summary>Policy locations were readable and no enforced lock-screen policy was found.</summary>
    Unmanaged,
    /// <summary>An organisation or device policy owns the lock screen.</summary>
    Managed,
    /// <summary>Policy status could not be read and must be treated as unknown.</summary>
    Unreadable
}

/// <summary>Result of inspecting device lock-screen policies.</summary>
internal sealed record LockScreenPolicyInfo(LockScreenPolicyState State, string? PolicySource)
{
    /// <summary>Whether an enforced organisation or device policy owns the lock screen.</summary>
    internal bool ManagedByPolicy => State == LockScreenPolicyState.Managed;

    /// <summary>Whether the policy inspection completed without an operational failure.</summary>
    internal bool StatusReadable => State != LockScreenPolicyState.Unreadable;
}

/// <summary>Reader-facing and diagnostic text for the three policy states.</summary>
internal static class LockScreenPolicyDescriptions
{
    /// <summary>Returns the diagnostic label for the policy state.</summary>
    /// <param name="managedByPolicy">Whether an enforced organisation policy owns the lock screen.</param>
    /// <param name="statusReadable">Whether the policy inspection completed.</param>
    /// <returns>Indonesian label for the diagnostic export.</returns>
    internal static string DiagnosticState(bool managedByPolicy, bool statusReadable) =>
        !statusReadable ? "tidak dapat dipastikan"
        : managedByPolicy ? "dikelola perangkat"
        : "tidak terdeteksi";

    /// <summary>Returns the diagnostic label for the policy source.</summary>
    /// <param name="policySource">First enforced policy source, if any.</param>
    /// <param name="statusReadable">Whether the policy inspection completed.</param>
    /// <returns>Policy source, or a label that explains why it is unavailable.</returns>
    internal static string DiagnosticSource(string? policySource, bool statusReadable) =>
        !statusReadable ? "tidak dapat dibaca"
        : string.IsNullOrWhiteSpace(policySource) ? "tidak ada"
        : policySource;

    /// <summary>Returns the stable log token for a policy state.</summary>
    /// <param name="state">Current policy state.</param>
    /// <returns>Stable token used in log lines.</returns>
    internal static string LogState(LockScreenPolicyState state) => state switch
    {
        LockScreenPolicyState.Managed => "managed",
        LockScreenPolicyState.Unreadable => "unreadable",
        _ => "unmanaged"
    };
}

/// <summary>Turns a policy-source lookup into a readable, managed, or unreadable decision.</summary>
internal static class LockScreenPolicyEvaluator
{
    /// <summary>Evaluates a policy-source lookup without treating an access failure as unmanaged.</summary>
    /// <param name="discoverPolicySource">Lookup that returns the first enforced policy source, if any.</param>
    /// <returns>The policy decision.</returns>
    internal static LockScreenPolicyInfo Evaluate(Func<string?> discoverPolicySource)
    {
        ArgumentNullException.ThrowIfNull(discoverPolicySource);

        try
        {
            string? source = discoverPolicySource();
            return string.IsNullOrWhiteSpace(source)
                ? new LockScreenPolicyInfo(LockScreenPolicyState.Unmanaged, null)
                : new LockScreenPolicyInfo(LockScreenPolicyState.Managed, source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            SecurityException or ArgumentException)
        {
            return new LockScreenPolicyInfo(LockScreenPolicyState.Unreadable, null);
        }
    }
}

/// <summary>Safety decision derived from the device policy state.</summary>
internal sealed record LockScreenPolicySafety(
    bool ManagedByPolicy,
    bool StatusReadable,
    bool CanChangeTemporarily,
    string Message,
    string Detail);

/// <summary>Maps policy state to the lock-screen safety decision shown by the application.</summary>
internal static class LockScreenPolicySafetyMapper
{
    /// <summary>Maps policy and Windows mode state to a conservative safety decision.</summary>
    /// <param name="policy">Policy inspection result.</param>
    /// <param name="profileApiSupported">Whether the Windows personalization API is available.</param>
    /// <param name="mode">Current lock-screen background mode.</param>
    /// <param name="isAppTemporaryImage">Whether Windows reports an application-owned temporary image.</param>
    /// <returns>The mapped safety decision.</returns>
    internal static LockScreenPolicySafety Map(
        LockScreenPolicyInfo policy,
        bool profileApiSupported,
        LockScreenBackgroundMode mode,
        bool isAppTemporaryImage)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (!policy.StatusReadable)
        {
            return new LockScreenPolicySafety(
                ManagedByPolicy: false,
                StatusReadable: false,
                CanChangeTemporarily: false,
                Message: "Status kebijakan Windows belum dapat dipastikan, jadi aplikasi tidak mengubah gambar atau mode.",
                Detail: "Status kebijakan Windows belum dapat dipastikan. Aplikasi tidak mengubah gambar atau mode.");
        }

        if (policy.ManagedByPolicy)
        {
            return new LockScreenPolicySafety(
                ManagedByPolicy: true,
                StatusReadable: true,
                CanChangeTemporarily: false,
                Message: "Pengaturan layar kunci dikelola organisasi (" +
                    (policy.PolicySource ?? "kebijakan perangkat") +
                    "). Aplikasi tidak dapat mengganti gambar.",
                Detail: "Gambar layar kunci dikelola organisasi; aplikasi tidak mengganti gambar atau mode.");
        }

        bool canChangeTemporarily = profileApiSupported && mode is
            (LockScreenBackgroundMode.Picture or
             LockScreenBackgroundMode.Spotlight or
             LockScreenBackgroundMode.Slideshow);

        string message = !profileApiSupported
            ? "Windows tidak menyediakan akses untuk mengganti gambar layar kunci."
            : mode switch
            {
                LockScreenBackgroundMode.Spotlight => "Mode Windows saat ini: Spotlight.",
                LockScreenBackgroundMode.Slideshow => "Mode Windows saat ini: Slideshow (tayangan slide).",
                LockScreenBackgroundMode.Picture when isAppTemporaryImage =>
                    "Mode Windows saat ini: Picture (gambar). Windows melaporkan gambar sementara aplikasi.",
                LockScreenBackgroundMode.Picture => "Mode Windows saat ini: Picture (gambar).",
                _ => "Mode layar kunci Windows belum bisa dipastikan."
            };

        string detail = !profileApiSupported
            ? "Windows tidak menyediakan akses untuk mengganti gambar layar kunci."
            : mode switch
            {
                LockScreenBackgroundMode.Spotlight => "Windows memutar gambar Spotlight.",
                LockScreenBackgroundMode.Slideshow => "Windows memakai album tayangan slide Anda.",
                LockScreenBackgroundMode.Picture when isAppTemporaryImage =>
                    "Windows melaporkan gambar sementara aplikasi.",
                LockScreenBackgroundMode.Picture => "Windows memakai gambar Picture pilihan Anda.",
                _ => "Periksa lagi setelah layar kunci dibuka."
            };

        return new LockScreenPolicySafety(
            ManagedByPolicy: false,
            StatusReadable: true,
            CanChangeTemporarily: canChangeTemporarily,
            Message: message,
            Detail: detail);
    }
}
