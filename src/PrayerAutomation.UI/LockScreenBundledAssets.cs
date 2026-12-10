using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace PrayerAutomation.UI;

/// <summary>Provides the embedded mosque artwork used as a bridge-image fallback.</summary>
internal static class LockScreenBundledAssets
{
    private const string MosquePrefix = "PrayerAutomation.UI.Assets.Mosques.";
    private const string JpegExtension = ".jpg";
    private const string PrayerArtworkResourceName = "PrayerAutomation.UI.Assets.sedang_sholat.png";
    private const string LogoResourceName = "PrayerAutomation.UI.Assets.AyoJamaah-logo-white.png";
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Opens the embedded prayer artwork as a seekable PNG stream.</summary>
    /// <returns>A stream owned by the caller.</returns>
    internal static Stream OpenPrayerArtwork() => OpenEmbedded(PrayerArtworkResourceName, PngSignature);

    /// <summary>Opens the embedded app logo as a seekable PNG stream.</summary>
    /// <returns>A stream owned by the caller.</returns>
    internal static Stream OpenLogo() => OpenEmbedded(LogoResourceName, PngSignature);

    /// <summary>Embedded mosque JPEG resource names, ordered deterministically.</summary>
    internal static IReadOnlyList<string> MosqueResourceNames { get; } = typeof(LockScreenBundledAssets)
        .GetTypeInfo().Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(MosquePrefix, StringComparison.Ordinal) &&
                       name.EndsWith(JpegExtension, StringComparison.OrdinalIgnoreCase))
        .OrderBy(name => name, StringComparer.Ordinal)
        .ToArray();

    /// <summary>Extracts one deterministic embedded mosque image into a managed bridge file.</summary>
    /// <param name="destinationPath">Destination file that must not exist.</param>
    /// <param name="selectionKey">Stable key used to choose one of the embedded images.</param>
    /// <returns>Uppercase SHA-256 of the extracted bytes.</returns>
    internal static string ExtractBridgeImage(string destinationPath, string selectionKey)
    {
        if (MosqueResourceNames.Count == 0)
            throw new InvalidOperationException("No embedded mosque bridge images are available.");
        string resourceName = MosqueResourceNames[SelectIndex(selectionKey, MosqueResourceNames.Count)];
        using Stream source = typeof(LockScreenBundledAssets).GetTypeInfo().Assembly
            .GetManifestResourceStream(resourceName) ??
            throw new InvalidOperationException("The embedded bridge image is missing: " + resourceName);

        string result;
        try
        {
            using (FileStream destination = new(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                byte[] buffer = new byte[64 * 1024];
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    destination.Write(buffer, 0, read);
                    hash.AppendData(buffer, 0, read);
                }
                destination.Flush(flushToDisk: true);
                result = Convert.ToHexString(hash.GetHashAndReset());
            }
            if (!HasJpegSignature(destinationPath))
                throw new InvalidDataException("An embedded bridge image is not a JPEG.");
        }
        catch
        {
            TryDelete(destinationPath);
            throw;
        }
        return result;
    }

    /// <summary>Opens an embedded resource and verifies its file signature.</summary>
    /// <param name="resourceName">Stable manifest resource name.</param>
    /// <param name="signature">Expected leading bytes.</param>
    /// <returns>A seekable stream positioned at the start.</returns>
    private static Stream OpenEmbedded(string resourceName, byte[] signature)
    {
        Stream? stream = typeof(LockScreenBundledAssets).GetTypeInfo().Assembly
            .GetManifestResourceStream(resourceName);
        if (stream is null)
            throw new InvalidOperationException("The embedded image is missing: " + resourceName);
        try
        {
            byte[] header = new byte[signature.Length];
            int read = stream.Read(header, 0, header.Length);
            if (read != header.Length || !header.AsSpan().SequenceEqual(signature))
                throw new InvalidDataException("An embedded image has an unexpected file signature.");
            stream.Position = 0;
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Chooses a stable image index for a transaction or prayer image.</summary>
    /// <param name="selectionKey">Stable selection key.</param>
    /// <param name="count">Number of available images.</param>
    /// <returns>A zero-based image index.</returns>
    private static int SelectIndex(string selectionKey, int count)
    {
        byte[] hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(selectionKey ?? string.Empty));
        return (int)(BitConverter.ToUInt32(hash, 0) % (uint)count);
    }

    /// <summary>Returns true when the file starts with a JPEG SOI marker.</summary>
    /// <param name="path">File to inspect.</param>
    /// <returns>True when the file starts with <c>FF D8 FF</c>.</returns>
    private static bool HasJpegSignature(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[3];
        return stream.Read(header) == 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
    }

    /// <summary>Best-effort removal of a partial extraction.</summary>
    /// <param name="path">File to delete.</param>
    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
