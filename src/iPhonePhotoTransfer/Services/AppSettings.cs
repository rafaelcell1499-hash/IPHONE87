using System.Text.Json;

namespace iPhonePhotoTransfer.Services;

public sealed class AppSettings
{
    public string DestinationFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "iPhone Import");
    public bool DateSubfolder { get; set; } = true;
    public bool KeepOriginals { get; set; } = false;
    public bool ConvertHeicToJpg { get; set; } = true;
    public bool DeleteFromIPhoneAfterCopy { get; set; } = false;
    public bool IncludeICloudItems { get; set; } = true;
    public bool AutoImport { get; set; } = false;
    public bool ShowThumbnails { get; set; } = true;
    public string IndexBackupPath { get; set; } = "";
    public string CustomBackupRoot { get; set; } = "";

    public string ResolvedDestination() =>
        DateSubfolder ? Path.Combine(DestinationFolder, DateTime.Now.ToString("yyyy-MM-dd")) : DestinationFolder;

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    private static AppSettings? _current;
    public static AppSettings Current
    {
        get => _current ??= Load();
        set { _current = value; Save(value); }
    }

    private static string FilePath => Path.Combine(AppPaths.Ensure(AppPaths.Data), "settings.json");

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception ex) { Log.Error("Loading settings", ex); }
        return new AppSettings();
    }

    private static void Save(AppSettings s)
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception ex) { Log.Error("Saving settings", ex); }
    }
}

/// <summary>Remembers which items were already imported so "Import new" skips them.</summary>
public sealed class ImportHistory
{
    private readonly HashSet<string> _keys;
    private static string FilePath => Path.Combine(AppPaths.Ensure(AppPaths.Data), "history.json");

    private ImportHistory(HashSet<string> keys) => _keys = keys;

    public static ImportHistory Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath));
                if (list != null) return new ImportHistory(new HashSet<string>(list, StringComparer.OrdinalIgnoreCase));
            }
        }
        catch (Exception ex) { Log.Error("Loading history", ex); }
        return new ImportHistory(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    public bool Contains(string key) => _keys.Contains(key);
    public void Add(string key) => _keys.Add(key);

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(_keys.ToList())); }
        catch (Exception ex) { Log.Error("Saving history", ex); }
    }
}
