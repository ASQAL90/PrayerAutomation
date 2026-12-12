using System;
using System.IO;
using System.Reflection;

namespace PrayerAutomation.UI;

/// <summary>Provides the embedded artwork for the prayer image renderer.</summary>
internal static class LockScreenBundledAssets
{
    private const string PrayerArtworkResourceName = "PrayerAutomation.UI.Assets.sedang_sholat.png";
    private const string LogoResourceName = "PrayerAutomation.UI.Assets.AyoJamaah-logo-white.png";
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Opens the embedded prayer artwork as a seekable PNG stream.</summary>
    /// <returns>A stream owned by the caller.</returns>
    internal static Stream OpenPrayerArtwork() => OpenEmbedded(PrayerArtworkResourceName, PngSignature);

    /// <summary>Opens the embedded app logo as a seekable PNG stream.</summary>
    /// <returns>A stream owned by the caller.</returns>
    internal static Stream OpenLogo() => OpenEmbedded(LogoResourceName, PngSignature);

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

}
