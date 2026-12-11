using System.Security.Cryptography;
using System.Text;
using System.Windows;
using iPhonePhotoTransfer.Models;

namespace iPhonePhotoTransfer.Services;

public static class ThumbnailService
{
    private static readonly SemaphoreSlim Limit = new(2);
    public static IPhoneService? Device { get; set; }
    /// <summary>Set while a transfer runs so thumbnails do not compete for the USB link.</summary>
    public static volatile bool Paused;

    public static void ClearCache()
    {
        try { foreach (var f in Directory.GetFiles(AppPaths.ThumbCache)) File.Delete(f); } catch { }
    }

    public static long CacheSize()
    {
        try { return Directory.GetFiles(AppPaths.ThumbCache).Sum(f => new FileInfo(f).Length); } catch { return 0; }
    }

    public static async Task LoadAsync(MediaItem item)
    {
        if (!AppSettings.Current.ShowThumbnails || item.IsVideo || item.Source == MediaSourceKind.CloudOnly) return;
        if (item.Source == MediaSourceKind.ICloudFolder && item.IsICloudOnly) return; // do not hydrate while scrolling

        await Limit.WaitAsync();
        try
        {
            while (Paused) await Task.Delay(300);

            var bmp = await Task.Run(async () =>
            {
                string cache = Path.Combine(AppPaths.ThumbCache, Hash(item) + ".jpg");
                if (!File.Exists(cache))
                {
                    string? local = null;
                    bool temp = false;
                    try
                    {
                        if (item.Source == MediaSourceKind.ICloudFolder) local = item.FullPath;
                        else if (Device != null)
                        {
                            local = Path.Combine(AppPaths.Temp, Guid.NewGuid().ToString("N") + Path.GetExtension(item.Name));
                            temp = true;
                            using (var fs = File.Create(local))
                                await Device.DownloadAsync(item.FullPath, fs);
                        }
                        if (local == null) return null;

                        var small = ImageTools.LoadScaled(local, 320);
                        if (small == null) return null;
                        ImageTools.SaveJpeg(small, cache, 80);
                    }
                    catch (Exception ex) { Log.Error("Thumbnail " + item.Name, ex); return null; }
                    finally { if (temp && local != null) try { File.Delete(local); } catch { } }
                }
                return ImageTools.LoadScaled(cache, 320);
            });

            if (bmp != null) Application.Current?.Dispatcher.Invoke(() => { item.Thumbnail = bmp; });
        }
        finally { Limit.Release(); }
    }

    private static string Hash(MediaItem i)
    {
        var bytes = SHA1.HashData(Encoding.UTF8.GetBytes($"{i.FullPath}|{i.Size}|{i.Date?.Ticks}"));
        return Convert.ToHexString(bytes)[..20];
    }
}
