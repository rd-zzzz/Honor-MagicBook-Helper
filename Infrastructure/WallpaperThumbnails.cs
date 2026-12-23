using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace HonorMagicBookHelper;

/// <summary>
/// One small picture per desktop picture, decoded once and kept for the rest of the session.
///
/// Decoding is the cost: a 3840x2400 wallpaper takes 66-123 ms to open and 54-62 ms to scale,
/// so five of them are about 0.65 s on a background task. The shell's own thumbnail cache
/// answers faster (0.5 s cold, 0.06 s warm) but refuses some files - a picture in a OneDrive
/// folder failed while GDI+ read it fine - and comes through COM, which wants a single-threaded
/// apartment. One method that always works is worth 0.6 s once per session.
///
/// Everything is cached at one size: the tile of 80x45 and the row of 40x23 both draw from it,
/// which halves the decodes when the panel shows the chosen picture in its row and the same
/// picture again among the recent ones.
/// </summary>
internal static class WallpaperThumbnails
{
    /// <summary>The cached size: 16:9, twice the tile, so downscaling never needs the original.</summary>
    internal static readonly Size Size = new(160, 90);

    // Every picture the panel can show at once is five recent ones plus the two chosen, so a
    // handful of entries covers the whole panel; the cap only bounds a long session that keeps
    // switching wallpapers.
    private const int MaxEntries = 16;

    private static readonly Lock Gate = new();
    private static readonly List<string> Order = [];
    private static readonly Dictionary<string, Entry> Cache = new(StringComparer.OrdinalIgnoreCase);

    private sealed record Entry(long Stamp, Bitmap? Picture);

    /// <summary>
    /// The thumbnail of a picture, or null when the file cannot be read as an image. Blocks
    /// for a tenth of a second per uncached file, so the panel calls it off the UI thread.
    /// </summary>
    internal static Bitmap? Get(string path)
    {
        long stamp;
        try
        {
            stamp = File.GetLastWriteTimeUtc(path).Ticks;
        }
        catch (Exception)
        {
            return null;
        }

        lock (Gate)
        {
            if (Cache.TryGetValue(path, out var cached) && cached.Stamp == stamp)
                return cached.Picture;
        }

        var picture = Load(path);
        Bitmap? duplicate = null;
        Bitmap? result;
        lock (Gate)
        {
            if (Cache.TryGetValue(path, out var existing) && existing.Stamp == stamp)
            {
                // Another thread finished decoding the same file first: keep its entry and
                // dispose the redundant bitmap that was never handed to any control.
                duplicate = picture;
                result = existing.Picture;
            }
            else
            {
                if (!Cache.ContainsKey(path))
                {
                    Order.Add(path);
                    if (Order.Count > MaxEntries)
                    {
                        Cache.Remove(Order[0]);
                        Order.RemoveAt(0);
                    }
                }

                // Evicted/replaced bitmaps may still be referenced by a live picker tile until
                // the popup closes, so we intentionally avoid disposing them here.
                Cache[path] = new Entry(stamp, picture);
                result = picture;
            }
        }

        duplicate?.Dispose();
        return result;
    }

    private static Bitmap? Load(string path)
    {
        try
        {
            // The shell may be holding the file it is drawing as the desktop, so the read has
            // to share: opening it exclusively failed on the picture in use.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var source = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);

            // Filled rather than fitted: a tile with bands of surface around a 16:10 picture
            // reads as a smaller picture, while a crop still says what the picture is.
            var ratio = Math.Max((float)Size.Width / source.Width, (float)Size.Height / source.Height);
            var width = Math.Max(1, (int)Math.Round(source.Width * ratio));
            var height = Math.Max(1, (int)Math.Round(source.Height * ratio));

            var bitmap = new Bitmap(Size.Width, Size.Height, PixelFormat.Format32bppPArgb);
            try
            {
                using (var graphics = Graphics.FromImage(bitmap))
                {
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.DrawImage(
                        source,
                        new Rectangle((Size.Width - width) / 2, (Size.Height - height) / 2, width, height));
                }

                return bitmap;
            }
            catch
            {
                bitmap.Dispose();
                throw;
            }
        }
        catch (Exception exception)
        {
            // A file the shell listed but cannot decode is not an error to report: the tile is
            // left blank and everything else keeps working.
            AppLog.Info($"Could not read the picture {Path.GetFileName(path)}: {exception.Message}");
            return null;
        }
    }
}
