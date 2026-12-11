using iPhonePhotoTransfer.Models;
using MediaDevices;

namespace iPhonePhotoTransfer.Services;

public enum DeviceState { NotConnected, Locked, Ready, Error }

public sealed class DeviceSnapshot
{
    public string Name { get; set; } = "iPhone";
    public string Model { get; set; } = "";
    public string Firmware { get; set; } = "";
    public long Total { get; set; }
    public long Free { get; set; }
}

/// <summary>
/// Talks to the iPhone through the Windows Portable Devices (WPD) API - the same channel Windows Explorer
/// uses. Requires the Apple USB driver (installed with "Apple Devices" from the Microsoft Store or iTunes).
/// All COM calls are serialized through a gate.
/// </summary>
public sealed class IPhoneService : IDisposable
{
    private static readonly HashSet<string> PhotoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".heic", ".heif", ".jpg", ".jpeg", ".png", ".gif", ".tif", ".tiff", ".dng", ".webp" };
    private static readonly HashSet<string> VideoExt = new(StringComparer.OrdinalIgnoreCase)
        { ".mov", ".mp4", ".m4v" };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private MediaDevice? _dev;
    private string? _dcim;

    public DeviceState State { get; private set; } = DeviceState.NotConnected;
    public DeviceSnapshot Info { get; private set; } = new();

    public static bool IsPhotoOrVideo(string name) =>
        PhotoExt.Contains(Path.GetExtension(name)) || VideoExt.Contains(Path.GetExtension(name));

    private static bool IsApple(MediaDevice d)
    {
        try
        {
            string all = $"{d.Manufacturer} {d.Description} {d.FriendlyName}";
            return all.Contains("Apple", StringComparison.OrdinalIgnoreCase)
                || all.Contains("iPhone", StringComparison.OrdinalIgnoreCase)
                || all.Contains("iPad", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>Detects the device and (re)connects when needed. Cheap when already connected.</summary>
    public Task<DeviceState> RefreshAsync() => Task.Run(async () =>
    {
        await _gate.WaitAsync();
        try
        {
            var found = MediaDevice.GetDevices().Where(IsApple).ToList();
            var dev = found.FirstOrDefault();
            if (dev == null)
            {
                CloseUnsafe();
                return State = DeviceState.NotConnected;
            }

            if (_dev != null && State == DeviceState.Ready && _dev.DeviceId == dev.DeviceId)
            {
                foreach (var f in found) f.Dispose();
                return State;
            }

            CloseUnsafe();
            try { dev.Connect(); }
            catch (Exception ex)
            {
                Log.Info($"Connect failed (device locked / not trusted?): {ex.Message}");
                dev.Dispose();
                return State = DeviceState.Locked;
            }

            _dev = dev;
            _dcim = FindDcim(dev);
            if (_dcim == null)
            {
                // Connected but no storage exposed: the phone is locked or "Trust" was not accepted.
                CloseUnsafe();
                return State = DeviceState.Locked;
            }

            ReadInfo(dev);
            return State = DeviceState.Ready;
        }
        catch (Exception ex)
        {
            Log.Error("RefreshAsync", ex);
            CloseUnsafe();
            return State = DeviceState.Error;
        }
        finally { _gate.Release(); }
    });

    private static string? FindDcim(MediaDevice dev)
    {
        foreach (var p in new[] { @"\Internal Storage\DCIM", @"\DCIM" })
            if (dev.DirectoryExists(p)) return p;

        try
        {
            foreach (var d in dev.GetDirectoryInfo(@"\").EnumerateDirectories())
            {
                var p = d.FullName.TrimEnd('\\') + @"\DCIM";
                if (dev.DirectoryExists(p)) return p;
            }
        }
        catch (Exception ex) { Log.Error("FindDcim", ex); }
        return null;
    }

    private void ReadInfo(MediaDevice dev)
    {
        var s = new DeviceSnapshot();
        try { s.Name = string.IsNullOrWhiteSpace(dev.FriendlyName) ? "iPhone" : dev.FriendlyName; } catch { }
        try { s.Model = dev.Model ?? ""; } catch { }
        try { s.Firmware = dev.FirmwareVersion ?? ""; } catch { }
        try
        {
            var drive = dev.GetDrives()?.FirstOrDefault();
            if (drive != null) { s.Total = (long)drive.TotalSize; s.Free = (long)drive.AvailableFreeSpace; }
        }
        catch (Exception ex) { Log.Error("Reading drive info", ex); }
        Info = s;
    }

    public Task<List<MediaItem>> ScanAsync(IProgress<int>? progress, CancellationToken ct = default) => Task.Run(async () =>
    {
        await _gate.WaitAsync(ct);
        try
        {
            var list = new List<MediaItem>();
            var dev = _dev ?? throw new InvalidOperationException("No device");
            foreach (var dir in dev.GetDirectoryInfo(_dcim!).EnumerateDirectories())
            {
                foreach (var f in dir.EnumerateFiles())
                {
                    ct.ThrowIfCancellationRequested();
                    if (!IsPhotoOrVideo(f.Name)) continue;
                    list.Add(new MediaItem
                    {
                        Name = f.Name,
                        FullPath = f.FullName,
                        Key = $"{dir.Name}/{f.Name}",
                        Source = MediaSourceKind.Device,
                        Size = (long)f.Length,
                        Date = f.LastWriteTime ?? f.CreationTime,
                        IsVideo = VideoExt.Contains(Path.GetExtension(f.Name))
                    });
                    if (list.Count % 50 == 0) progress?.Report(list.Count);
                }
            }
            progress?.Report(list.Count);
            return list;
        }
        finally { _gate.Release(); }
    });

    public Task DownloadAsync(string devicePath, Stream destination, CancellationToken ct = default) => Task.Run(async () =>
    {
        await _gate.WaitAsync(ct);
        try { (_dev ?? throw new InvalidOperationException("No device")).DownloadFile(devicePath, destination); }
        finally { _gate.Release(); }
    });

    public Task DeleteAsync(string devicePath) => Task.Run(async () =>
    {
        await _gate.WaitAsync();
        try { (_dev ?? throw new InvalidOperationException("No device")).DeleteFile(devicePath); }
        finally { _gate.Release(); }
    });

    private void CloseUnsafe()
    {
        try { if (_dev != null && _dev.IsConnected) _dev.Disconnect(); } catch { }
        try { _dev?.Dispose(); } catch { }
        _dev = null;
        _dcim = null;
    }

    public void Dispose()
    {
        _gate.Wait();
        try { CloseUnsafe(); }
        finally { _gate.Release(); }
    }
}
