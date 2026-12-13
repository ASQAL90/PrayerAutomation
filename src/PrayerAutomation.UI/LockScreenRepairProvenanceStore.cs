using System;
using System.IO;
using System.Text.Json;

namespace PrayerAutomation.UI;

/// <summary>Persisted proof that a managed repair copy came from a user-selected image.</summary>
internal sealed record LockScreenRepairImageProvenance(
    string Path,
    string Sha256,
    LockScreenRepairSource Source);

/// <summary>
/// Stores the path, content hash, and source role for a successfully installed repair copy.
/// A managed file name alone is never accepted as user provenance.
/// </summary>
internal sealed class LockScreenRepairProvenanceStore
{
    internal const string FileName = "lock-screen-repair-provenance.json";
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = false };
    private readonly string _directory;
    private readonly string _path;

    internal LockScreenRepairProvenanceStore(string? directory = null)
    {
        _directory = Path.GetFullPath(directory ?? LockScreenStatePaths.DefaultDirectory);
        _path = Path.Combine(_directory, FileName);
    }

    /// <summary>Loads a valid user-provenance record, or null when none exists.</summary>
    internal LockScreenRepairImageProvenance? Load()
    {
        if (!File.Exists(_path)) return null;
        try
        {
            using FileStream stream = new(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
            LockScreenRepairImageProvenance? provenance =
                JsonSerializer.Deserialize<LockScreenRepairImageProvenance>(stream, SerializerOptions);
            return Validate(provenance);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Atomically stores a user-provenance record for the managed repair copy.</summary>
    internal void Save(LockScreenRepairImageProvenance provenance)
    {
        LockScreenRepairImageProvenance valid = Validate(provenance) ??
            throw new InvalidDataException("The repair image provenance is invalid.");
        Directory.CreateDirectory(_directory);
        if ((File.GetAttributes(_directory) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("The repair provenance directory must not be a reparse point.");

        string temporaryPath = _path + ".writing-" + Guid.NewGuid().ToString("N");
        try
        {
            using (FileStream stream = new(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, valid, SerializerOptions);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, _path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Deletes the persisted repair provenance, if any.</summary>
    internal void Delete()
    {
        try { if (File.Exists(_path)) File.Delete(_path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private LockScreenRepairImageProvenance? Validate(LockScreenRepairImageProvenance? provenance)
    {
        if (provenance is null || provenance.Source != LockScreenRepairSource.User ||
            !LockScreenStatePaths.IsManagedFile(
                provenance.Path, LockScreenStatePaths.RepairImagePrefix, _directory) ||
            !IsSha256(provenance.Sha256))
            return null;
        return provenance with { Path = Path.GetFullPath(provenance.Path) };
    }

    private static bool IsSha256(string value)
    {
        if (value.Length != 64) return false;
        foreach (char character in value)
            if (!Uri.IsHexDigit(character)) return false;
        return true;
    }
}
