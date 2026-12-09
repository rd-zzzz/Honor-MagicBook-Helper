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

    internal static bool Exists
    {
        get { lock (Gate) return File.Exists(Path); }
    }

    /// <summary>Remembers the current state of the block, once per application run.</summary>
    internal static void Capture()
    {
        lock (Gate)
        {
            if (File.Exists(Path))
                return;

            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                var current = PixelTransformation.Read();
                if (current is null)
                {
                    File.WriteAllBytes(Path, [NativeMarker]);
                    return;
                }

                using var stream = File.Create(Path);
                stream.WriteByte(CustomMarker);
                using var writer = new BinaryWriter(stream);
                foreach (var value in current)
                    writer.Write(value);
            }
            catch (Exception exception)
            {
                AppLog.Error("Could not capture the colour pipeline state", exception);
            }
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
}
