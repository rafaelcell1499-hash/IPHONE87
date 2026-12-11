using iPhonePhotoTransfer.Models;

namespace iPhonePhotoTransfer.Services;

/// <summary>
/// "iCloud for Windows" syncs your library into a normal folder using on-demand placeholders. Copying a
/// placeholder file makes Windows download the original from iCloud, which is how iCloud-only photos are fetched.
/// </summary>
public static class ICloudFolderService
{
    public static string? FindRoot()
    {
        string pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new[]
        {
            Path.Combine(pics, "iCloud Photos", "Photos"),
            Path.Combine(home, "iCloud Photos", "Photos"),
            Path.Combine(pics, "iCloud Photos"),
            Path.Combine(home, "iCloud Photos"),
        };
        return candidates.FirstOrDefault(Directory.Exists);
    }

    private static bool IsPlaceholder(FileAttributes a) =>
        a.HasFlag(FileAttributes.Offline) || a.HasFlag(FileAttributes.RecallOnDataAccess) || a.HasFlag(FileAttributes.RecallOnOpen);

    public static List<MediaItem> Scan(string root)
    {
        var list = new List<MediaItem>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            {
                if (!IPhoneService.IsPhotoOrVideo(path)) continue;
                var fi = new FileInfo(path);
                string name = fi.Name;
                list.Add(new MediaItem
                {
                    Name = name,
                    FullPath = path,
                    Key = "icloud/" + name,
                    Source = MediaSourceKind.ICloudFolder,
                    Size = fi.Length,
                    Date = fi.LastWriteTime,
                    IsVideo = Path.GetExtension(name).Equals(".mov", StringComparison.OrdinalIgnoreCase)
                           || Path.GetExtension(name).Equals(".mp4", StringComparison.OrdinalIgnoreCase),
                    IsICloudOnly = IsPlaceholder(fi.Attributes)
                });
            }
        }
        catch (Exception ex) { Log.Error("Scanning iCloud folder", ex); }
        return list;
    }

    public static string? FindByName(string name)
    {
        var root = FindRoot();
        if (root == null) return null;
        try { return Directory.EnumerateFiles(root, name, SearchOption.AllDirectories).FirstOrDefault(); }
        catch { return null; }
    }
}
