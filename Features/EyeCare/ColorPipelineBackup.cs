namespace HonorMagicBookHelper;

/// <summary>
/// Keeps the LUT that was in the driver before the application replaced it, so that "off" and
/// a normal exit both put the panel back. A crash cannot wipe it: the file is what the next
/// start reads before it touches the block again.
///
/// The panel may hold the driver's factory default, and that state cannot be read back (the
/// driver answers INVALID_DATA). It is stored as a single marker byte and restored by asking
/// the driver to drop the block instead of writing values into it.
/// </summary>
internal static class ColorPipelineBackup
{
    private const byte NativeMarker = 0;
    private const byte CustomMarker = 1;

    private static readonly Lock Gate = new();

    private static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorMagicBookHelper",
        "pixel-transformation.bin");

    private static string OneDLutMarkerPath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorMagicBookHelper",
        "onedlut-active.flag");

    private static string ProfileBackupPath { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HonorMagicBookHelper",
        "icc-profile.txt");

    internal static bool Exists
    {
        get { lock (Gate) return File.Exists(Path); }
    }

    /// <summary>Remembers the current state of the block, once per application run.</summary>
    internal static bool Capture()
    {
        lock (Gate)
        {
            var temp = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                if (File.Exists(Path))
                {
                    var existing = File.ReadAllBytes(Path);
                    if (IsComplete(existing))
                        return true;

                    // Older builds wrote the final path directly, so a crash could leave a
                    // truncated marker. That file cannot restore anything; put the block
                    // back to native before accepting a new "original" state.
                    AppLog.Error("Incomplete colour pipeline backup found; restoring native before recapturing");
                    if (!PixelTransformation.RestoreNative() || !QuarantineCorruptBackupLocked())
                        return false;
                }

                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                var current = PixelTransformation.Read();
                if (current.Status == PixelTransformation.LutReadStatus.Failed)
                    return false;
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new BinaryWriter(stream))
                {
                    if (current.Status == PixelTransformation.LutReadStatus.Default)
                        writer.Write(NativeMarker);
                    else if (current.Values is { } values && values.Length == PixelTransformation.ValueCount)
                    {
                        writer.Write(CustomMarker);
                        foreach (var value in values)
                            writer.Write(value);
                    }
                    else
                        return false;
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, Path);
                return true;
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not capture the colour pipeline state", exception);
                return false;
            }
            finally
            {
                try { File.Delete(temp); }
                catch (Exception error) { AppLog.Error("Could not clean up temporary LUT backup", error); }
            }
        }
    }

    internal static bool IsComplete(ReadOnlySpan<byte> data)
    {
        if (data.Length == 1 && data[0] == NativeMarker)
            return true;
        if (data.Length != 1 + PixelTransformation.ValueCount * sizeof(double) || data[0] != CustomMarker)
            return false;
        for (var offset = 1; offset < data.Length; offset += sizeof(double))
        {
            var value = BitConverter.ToDouble(data.Slice(offset, sizeof(double)));
            if (!double.IsFinite(value) || value < 0.0 || value > 1.0)
                return false;
        }
        return true;
    }

    private static bool QuarantineCorruptBackupLocked()
    {
        try
        {
            File.Move(Path, Path + ".corrupt", overwrite: true);
            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error("Could not quarantine incomplete colour pipeline backup", exception);
            return false;
        }
    }

    /// <summary>Puts back what was captured and forgets it. Returns false if nothing was saved.</summary>
    internal static bool Restore()
    {
        lock (Gate)
        {
            if (!File.Exists(Path))
                return false;

            try
            {
                var bytes = File.ReadAllBytes(Path);
                if (!IsComplete(bytes))
                {
                    // An unreadable legacy capture cannot be replayed. Restore native so the
                    // screen is not left tinted, keep the bad record aside for diagnosis and
                    // let later writes capture a fresh original.
                    AppLog.Error("Incomplete colour pipeline backup found; restoring native");
                    if (!PixelTransformation.RestoreNative() || !QuarantineCorruptBackupLocked())
                        return false;
                    return true;
                }
                if (bytes.Length == 1 && bytes[0] == NativeMarker)
                {
                    if (!PixelTransformation.RestoreNative())
                        return false;
                }
                else if (bytes.Length > 1 && bytes[0] == CustomMarker)
                {
                    var values = new double[(bytes.Length - 1) / sizeof(double)];
                    Buffer.BlockCopy(bytes, 1, values, 0, values.Length * sizeof(double));
                    if (PixelTransformation.Apply(values).Outcome != PixelTransformationOutcome.Applied)
                        return false;
                }
                else
                {
                    throw new InvalidDataException("The saved colour pipeline state is not recognised.");
                }

                File.Delete(Path);
                return true;
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not restore the colour pipeline state", exception);
                return false;
            }
        }
    }

    internal static void Forget()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(Path))
                    File.Delete(Path);
            }
            catch (IOException)
            {
            }
        }
    }

    internal static bool HasOneDLutBackup
    {
        get { lock (Gate) return File.Exists(OneDLutMarkerPath); }
    }

    internal static void MarkOneDLutActive()
    {
        lock (Gate)
        {
            if (File.Exists(OneDLutMarkerPath))
                return;

            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(OneDLutMarkerPath)!);
                File.WriteAllBytes(OneDLutMarkerPath, [1]);
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not persist 1D-LUT crash marker", exception);
            }
        }
    }

    internal static void ClearOneDLutActive()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(OneDLutMarkerPath))
                    File.Delete(OneDLutMarkerPath);
            }
            catch (IOException)
            {
            }
        }
    }

    internal static bool HasProfileBackup
    {
        get { lock (Gate) return File.Exists(ProfileBackupPath); }
    }

    internal static void CaptureProfile(string? previousProfile)
    {
        lock (Gate)
        {
            if (string.IsNullOrWhiteSpace(previousProfile) || File.Exists(ProfileBackupPath))
                return;

            var temp = ProfileBackupPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ProfileBackupPath)!);
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream))
                {
                    writer.Write(previousProfile);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, ProfileBackupPath);
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not persist the previous ICC profile name", exception);
            }
            finally
            {
                try { File.Delete(temp); }
                catch (Exception error) { AppLog.Error("Could not clean up temporary ICC profile backup", error); }
            }
        }
    }

    internal static bool TryReadProfileBackup(out string? value)
    {
        lock (Gate)
        {
            value = null;
            try
            {
                if (!File.Exists(ProfileBackupPath))
                    return true;
                var text = File.ReadAllText(ProfileBackupPath).Trim();
                value = string.IsNullOrEmpty(text) ? null : text;
                return true;
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not read the ICC profile backup", exception);
                return false;
            }
        }
    }

    internal static string? ReadProfileBackup()
    {
        lock (Gate)
            return TryReadProfileBackup(out var value) ? value : null;
    }

    internal static void ForgetProfileBackup()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(ProfileBackupPath))
                    File.Delete(ProfileBackupPath);
            }
            catch (IOException)
            {
            }
        }
    }
}
