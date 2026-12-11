using System.Windows.Media.Imaging;

namespace iPhonePhotoTransfer.Services;

public sealed record ImageMeta(int Width, int Height, string? DateTaken, string? Location);

public static class ImageTools
{
    public static bool IsHeic(string name)
    {
        var e = Path.GetExtension(name);
        return e.Equals(".heic", StringComparison.OrdinalIgnoreCase) || e.Equals(".heif", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Converts HEIC/HEIF to JPEG through the Windows Imaging Component (needs the HEIF/HEVC extensions).</summary>
    public static bool TryConvertToJpeg(string source, string destination, int quality = 92)
    {
        try
        {
            using var fs = File.OpenRead(source);
            var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            var encoder = new JpegBitmapEncoder { QualityLevel = quality };
            try
            {
                encoder.Frames.Add(BitmapFrame.Create(frame, frame.Thumbnail, frame.Metadata as BitmapMetadata, frame.ColorContexts));
                using var outFs = File.Create(destination);
                encoder.Save(outFs);
            }
            catch
            {
                // Metadata could not be copied: retry without it.
                encoder = new JpegBitmapEncoder { QualityLevel = quality };
                encoder.Frames.Add(BitmapFrame.Create(frame));
                using var outFs = File.Create(destination);
                encoder.Save(outFs);
            }
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("HEIC conversion failed (install 'HEIF Image Extensions' from the Microsoft Store)", ex);
            try { if (File.Exists(destination)) File.Delete(destination); } catch { }
            return false;
        }
    }

    public static BitmapImage? LoadScaled(string path, int decodeWidth)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bi.DecodePixelWidth = decodeWidth;
            bi.UriSource = new Uri(path);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }

    public static void SaveJpeg(BitmapSource source, string path, int quality = 85)
    {
        var enc = new JpegBitmapEncoder { QualityLevel = quality };
        enc.Frames.Add(BitmapFrame.Create(source));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    public static ImageMeta ReadMeta(string path)
    {
        int w = 0, h = 0; string? date = null, loc = null;
        try
        {
            using var fs = File.OpenRead(path);
            var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            w = frame.PixelWidth; h = frame.PixelHeight;
            if (frame.Metadata is BitmapMetadata md)
            {
                date = md.DateTaken;
                loc = ReadGps(md);
            }
        }
        catch { /* metadata is best effort */ }
        return new ImageMeta(w, h, date, loc);
    }

    private static string? ReadGps(BitmapMetadata md)
    {
        try
        {
            if (md.GetQuery("/app1/ifd/gps/{ushort=2}") is not ulong[] lat || md.GetQuery("/app1/ifd/gps/{ushort=4}") is not ulong[] lon)
                return null;
            double la = Dms(lat), lo = Dms(lon);
            if (md.GetQuery("/app1/ifd/gps/{ushort=1}") is string latRef && latRef.StartsWith("S", StringComparison.OrdinalIgnoreCase)) la = -la;
            if (md.GetQuery("/app1/ifd/gps/{ushort=3}") is string lonRef && lonRef.StartsWith("W", StringComparison.OrdinalIgnoreCase)) lo = -lo;
            return $"{la:0.#####}, {lo:0.#####}";
        }
        catch { return null; }
    }

    // Each EXIF rational is packed in a ulong: low 32 bits numerator, high 32 bits denominator.
    private static double Dms(ulong[] v)
    {
        static double R(ulong x) { uint n = (uint)(x & 0xFFFFFFFF), d = (uint)(x >> 32); return d == 0 ? 0 : (double)n / d; }
        return R(v[0]) + R(v[1]) / 60.0 + R(v[2]) / 3600.0;
    }
}
