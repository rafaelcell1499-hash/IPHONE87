using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using iPhonePhotoTransfer.Models;

namespace iPhonePhotoTransfer.Services;

public sealed class TransferOptions
{
    public bool ConvertHeicToJpg { get; set; }
    public bool KeepOriginals { get; set; }
    public bool DeleteFromIPhone { get; set; }

    public static TransferOptions From(AppSettings s) => new()
    {
        ConvertHeicToJpg = s.ConvertHeicToJpg,
        KeepOriginals = s.KeepOriginals,
        DeleteFromIPhone = s.DeleteFromIPhoneAfterCopy
    };
}

public partial class TransferEntry : ObservableObject
{
    public string Name { get; init; } = "";
    [ObservableProperty] private double percent;
    [ObservableProperty] private string status = "Waiting...";
    [ObservableProperty] private string speed = "";
    [ObservableProperty] private bool isActive;
}

public sealed class TransferResult
{
    public List<MediaItem> Succeeded { get; } = new();
    public List<MediaItem> DeletedFromDevice { get; } = new();
    public int Failed { get; set; }
    public int Skipped { get; set; }
    public bool Cancelled { get; set; }
    public string? LastError { get; set; }
}

public sealed class TransferService
{
    private readonly IPhoneService _device;
    private volatile bool _paused;

    public TransferService(IPhoneService device) => _device = device;

    public bool IsPaused => _paused;
    public void SetPaused(bool paused) => _paused = paused;

    public async Task<TransferResult> RunAsync(
        IReadOnlyList<MediaItem> items, IReadOnlyList<TransferEntry> entries, string destFolder,
        TransferOptions opt, Action<int> onItemFinished, CancellationToken ct)
    {
        var result = new TransferResult();
        Directory.CreateDirectory(destFolder);

        for (int i = 0; i < items.Count; i++)
        {
            while (_paused && !ct.IsCancellationRequested) await Task.Delay(200);
            if (ct.IsCancellationRequested) { result.Cancelled = true; break; }

            var item = items[i];
            var entry = entries[i];
            entry.IsActive = true;
            entry.Status = "Copying...";
            string temp = Path.Combine(AppPaths.Temp, Guid.NewGuid().ToString("N") + ".part");

            try
            {
                var sw = Stopwatch.StartNew();
                long lastBytes = 0; long lastTick = 0;

                void Report(long bytes)
                {
                    if (sw.ElapsedMilliseconds - lastTick < 250) return;
                    double secs = Math.Max(0.001, (sw.ElapsedMilliseconds - lastTick) / 1000.0);
                    entry.Speed = $"{(bytes - lastBytes) / 1048576.0 / secs:0.0} MB/s";
                    if (item.Size > 0) entry.Percent = Math.Min(99, bytes * 100.0 / item.Size);
                    lastBytes = bytes; lastTick = sw.ElapsedMilliseconds;
                }

                switch (item.Source)
                {
                    case MediaSourceKind.Device:
                        using (var fs = File.Create(temp))
                        using (var ps = new ProgressStream(fs, Report))
                            await _device.DownloadAsync(item.FullPath, ps, ct);
                        break;

                    case MediaSourceKind.ICloudFolder:
                        entry.Status = item.IsICloudOnly ? "Downloading from iCloud..." : "Copying...";
                        await Task.Run(() => File.Copy(item.FullPath, temp, true), ct);
                        break;

                    default: // CloudOnly: try to find it in the iCloud for Windows folder
                        var alt = ICloudFolderService.FindByName(item.Name)
                            ?? throw new InvalidOperationException("Only in iCloud. Install and sign in to iCloud for Windows to download it.");
                        entry.Status = "Downloading from iCloud...";
                        await Task.Run(() => File.Copy(alt, temp, true), ct);
                        break;
                }

                bool skipped = await Task.Run(() => Finalize(item, temp, destFolder, opt));
                entry.Percent = 100;
                entry.Speed = "";
                entry.Status = skipped ? "Already exists" : "Done";
                if (skipped) result.Skipped++;
                result.Succeeded.Add(item);

                if (opt.DeleteFromIPhone && item.Source == MediaSourceKind.Device)
                {
                    await _device.DeleteAsync(item.FullPath);
                    result.DeletedFromDevice.Add(item);
                }
            }
            catch (OperationCanceledException) { result.Cancelled = true; entry.Status = "Cancelled"; break; }
            catch (Exception ex)
            {
                result.Failed++;
                result.LastError = ex.Message;
                entry.Status = "Failed: " + ex.Message;
                Log.Error("Transfer " + item.Name, ex);
            }
            finally
            {
                entry.IsActive = false;
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                onItemFinished(i + 1);
            }
        }
        return result;
    }

    /// <summary>Moves the temp file into place, converting HEIC if requested. Returns true when it already existed.</summary>
    private static bool Finalize(MediaItem item, string temp, string destFolder, TransferOptions opt)
    {
        string name = item.Name;
        string original = Path.Combine(destFolder, name);

        if (opt.ConvertHeicToJpg && ImageTools.IsHeic(name))
        {
            string jpg = Path.Combine(destFolder, Path.ChangeExtension(name, ".jpg"));
            if (File.Exists(jpg)) return true;
            if (ImageTools.TryConvertToJpeg(temp, jpg))
            {
                Stamp(jpg, item.Date);
                if (opt.KeepOriginals && !File.Exists(original)) { File.Move(temp, original); Stamp(original, item.Date); }
                return false;
            }
            // conversion unavailable: fall through and keep the original
        }

        if (File.Exists(original))
        {
            if (new FileInfo(original).Length == new FileInfo(temp).Length) return true;
            original = UniquePath(original);
        }
        File.Move(temp, original);
        Stamp(original, item.Date);
        return false;
    }

    private static void Stamp(string path, DateTime? date)
    {
        if (date == null) return;
        try { File.SetCreationTime(path, date.Value); File.SetLastWriteTime(path, date.Value); } catch { }
    }

    private static string UniquePath(string path)
    {
        string dir = Path.GetDirectoryName(path)!, name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (int n = 1; ; n++)
        {
            string p = Path.Combine(dir, $"{name} ({n}){ext}");
            if (!File.Exists(p)) return p;
        }
    }
}
