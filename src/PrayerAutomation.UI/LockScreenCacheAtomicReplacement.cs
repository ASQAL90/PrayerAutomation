using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

namespace PrayerAutomation.UI;

/// <summary>Provides rollback-safe replacement for an application-owned derived cache file.</summary>
internal static class LockScreenCacheAtomicReplacement
{
    /// <summary>Replaces a target and keeps the previous generation available until the commit is proven.</summary>
    /// <param name="staged">The verified replacement file.</param>
    /// <param name="target">The existing cache file to replace.</param>
    /// <param name="originalAttributes">Attributes restored after the transaction.</param>
    /// <param name="ownerToken">A token used only for the temporary displaced-generation name.</param>
    /// <param name="expectedHash">Expected SHA-256 of the replacement after replacement.</param>
    /// <param name="expectedReplacedHash">Expected SHA-256 of the generation displaced by the replacement.</param>
    /// <param name="cancellationToken">Token used to cancel before the replacement.</param>
    /// <param name="commitGuard">Optional final evidence check run after the replacement.</param>
    internal static void ReplaceVerified(string staged, string target, FileAttributes originalAttributes,
        string ownerToken, string expectedHash, string expectedReplacedHash,
        CancellationToken cancellationToken, Func<bool>? commitGuard = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        FileAttributes before = File.GetAttributes(target);
        string owner = ownerToken.Length == 0 ? "unowned" : ownerToken;
        string replaced = Path.Combine(Path.GetDirectoryName(target)!,
            "." + Path.GetFileName(target) + "." + owner + "." + Guid.NewGuid().ToString("N") +
            ".ayojamaah-replaced.tmp");
        bool committed = false;
        try
        {
            if ((before & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(target, before & ~FileAttributes.ReadOnly);
            File.Replace(staged, target, replaced);
            if (!string.Equals(ComputeSha256(replaced), expectedReplacedHash, StringComparison.OrdinalIgnoreCase))
                throw new IOException("A newer external cache generation was replaced unexpectedly; rollback is required.");
            if (!string.Equals(ComputeSha256(target), expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new IOException("A derived lock-screen cache replacement failed verification.");
            if (commitGuard is not null && !commitGuard())
                throw new IOException("The derived lock-screen cache changed before its replacement could be committed.");
            committed = true;
        }
        finally
        {
            if (!committed && File.Exists(replaced))
            {
                // Restore only the exact displaced generation, and only while the target
                // still contains the replacement that this transaction wrote.
                try
                {
                    if (File.Exists(target) &&
                        string.Equals(ComputeSha256(target), expectedHash, StringComparison.OrdinalIgnoreCase))
                        File.Replace(replaced, target, destinationBackupFileName: null);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (committed || !File.Exists(replaced)) TryDelete(replaced);
            try
            {
                if (File.Exists(target)) File.SetAttributes(target, originalAttributes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string ComputeSha256(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
