using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;

namespace iPhonePhotoTransfer.Services;

public sealed record BackupInfo(string Path, string DeviceName, DateTime? Date, bool Encrypted)
{
    public string Display => $"{DeviceName} - {(Date?.ToString("g") ?? "unknown date")}{(Encrypted ? " (encrypted, unsupported)" : "")}";
}

public sealed class PhotoRecord
{
    public string Dir { get; set; } = "";
    public string File { get; set; } = "";
    public bool Hidden { get; set; }
    public bool Trashed { get; set; }
    public bool IsVideo { get; set; }
    public DateTime? Date { get; set; }
    public List<string> Albums { get; } = new();
    public string Key => $"{Dir.Replace('\\', '/').TrimEnd('/').Split('/').Last()}/{File}";
}

public sealed class LibraryIndex
{
    public List<PhotoRecord> Records { get; } = new();
    public int AlbumCount { get; set; }
}

/// <summary>
/// Reads Photos.sqlite from an unencrypted local iPhone backup (Apple Devices / iTunes) to learn which
/// photos are hidden, recently deleted, in which albums, or only in iCloud. The USB (WPD) channel exposes
/// only the DCIM folder, so this metadata is not available any other way without private Apple APIs.
/// </summary>
public static class BackupLibraryReader
{
    public static IEnumerable<string> DefaultRoots()
    {
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Apple Computer", "MobileSync", "Backup");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Apple", "MobileSync", "Backup");
    }

    public static List<BackupInfo> Discover(string? customRoot)
    {
        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(customRoot)) roots.Add(customRoot!);
        roots.AddRange(DefaultRoots());

        var result = new List<BackupInfo>();
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            IEnumerable<string> dirs;
            try { dirs = Directory.GetDirectories(root); } catch { continue; }
            foreach (var dir in dirs)
            {
                if (!File.Exists(Path.Combine(dir, "Manifest.db"))) continue;
                var info = ReadPlist(Path.Combine(dir, "Info.plist"));
                var man = ReadPlist(Path.Combine(dir, "Manifest.plist"));
                DateTime? date = null;
                if (info.TryGetValue("Last Backup Date", out var d) && DateTime.TryParse(d, out var parsed))
                    date = parsed.ToLocalTime();
                info.TryGetValue("Device Name", out var name);
                bool enc = man.TryGetValue("IsEncrypted", out var e) && e == "true";
                result.Add(new BackupInfo(dir, name ?? Path.GetFileName(dir), date, enc));
            }
        }
        return result.OrderByDescending(b => b.Date ?? DateTime.MinValue).ToList();
    }

    /// <summary>Minimal XML plist reader for top-level key/value pairs.</summary>
    private static Dictionary<string, string> ReadPlist(string path)
    {
        var map = new Dictionary<string, string>();
        try
        {
            if (!File.Exists(path)) return map;
            var dict = XDocument.Load(path).Root?.Element("dict");
            if (dict == null) return map;
            var nodes = dict.Elements().ToList();
            for (int i = 0; i + 1 < nodes.Count; i += 2)
            {
                if (nodes[i].Name != "key") continue;
                var v = nodes[i + 1];
                map[nodes[i].Value] = v.Name.LocalName is "true" or "false" ? v.Name.LocalName : v.Value;
            }
        }
        catch (Exception ex) { Log.Error("ReadPlist " + path, ex); }
        return map;
    }

    public static LibraryIndex Read(string backupPath)
    {
        var manifest = Path.Combine(backupPath, "Manifest.db");
        if (!File.Exists(manifest)) throw new FileNotFoundException("Manifest.db not found in the selected backup.");

        string tmpManifest = Path.Combine(AppPaths.Temp, "Manifest.copy.db");
        File.Copy(manifest, tmpManifest, true);

        string? fileId;
        try
        {
            using var mc = new SqliteConnection($"Data Source={tmpManifest};Mode=ReadOnly;Pooling=False");
            mc.Open();
            using var cmd = mc.CreateCommand();
            cmd.CommandText = "SELECT fileID FROM Files WHERE domain='CameraRollDomain' AND relativePath='Media/PhotoData/Photos.sqlite' LIMIT 1";
            fileId = cmd.ExecuteScalar() as string;
        }
        catch (SqliteException)
        {
            throw new InvalidOperationException("The backup is encrypted or unreadable. Create an UNENCRYPTED backup with Apple Devices / iTunes.");
        }

        if (string.IsNullOrEmpty(fileId))
            throw new InvalidOperationException("Photos.sqlite was not found in this backup (iOS may exclude it when iCloud Photos is on).");

        string src = Path.Combine(backupPath, fileId![..2], fileId);
        if (!File.Exists(src)) throw new FileNotFoundException("Photos.sqlite file listed in the manifest is missing.");

        string tmpPhotos = Path.Combine(AppPaths.Temp, "Photos.copy.sqlite");
        File.Copy(src, tmpPhotos, true);

        using var c = new SqliteConnection($"Data Source={tmpPhotos};Mode=ReadOnly;Pooling=False");
        c.Open();

        string assetTable = TableExists(c, "ZASSET") ? "ZASSET" : "ZGENERICASSET";
        var cols = Columns(c, assetTable);
        string Col(string name, string fallback = "0") => cols.Contains(name) ? name : fallback + " AS " + name;

        var index = new LibraryIndex();
        var byPk = new Dictionary<long, PhotoRecord>();

        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText =
                $"SELECT Z_PK, {Col("ZDIRECTORY", "''")}, {Col("ZFILENAME", "''")}, {Col("ZHIDDEN")}, " +
                $"{Col("ZTRASHEDSTATE")}, {Col("ZDATECREATED")}, {Col("ZKIND")} FROM {assetTable}";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                string file = r.IsDBNull(2) ? "" : r.GetString(2);
                if (file.Length == 0) continue;
                var rec = new PhotoRecord
                {
                    Dir = r.IsDBNull(1) ? "" : r.GetString(1),
                    File = file,
                    Hidden = !r.IsDBNull(3) && r.GetInt64(3) != 0,
                    Trashed = !r.IsDBNull(4) && r.GetInt64(4) != 0,
                    IsVideo = !r.IsDBNull(6) && r.GetInt64(6) == 1,
                    Date = r.IsDBNull(5) ? null : new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                        .AddSeconds(r.GetDouble(5)).ToLocalTime()
                };
                byPk[r.GetInt64(0)] = rec;
                index.Records.Add(rec);
            }
        }

        // Albums
        var albums = new Dictionary<long, string>();
        if (TableExists(c, "ZGENERICALBUM"))
        {
            var ac = Columns(c, "ZGENERICALBUM");
            string where = "ZTITLE IS NOT NULL";
            if (ac.Contains("ZTRASHEDSTATE")) where += " AND ZTRASHEDSTATE = 0";
            if (ac.Contains("ZKIND")) where += " AND ZKIND IN (2, 1505)"; // user albums + shared albums
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT Z_PK, ZTITLE FROM ZGENERICALBUM WHERE {where}";
            using var r = cmd.ExecuteReader();
            while (r.Read()) albums[r.GetInt64(0)] = r.GetString(1);
        }

        // Album <-> asset join table, e.g. Z_27ASSETS(Z_3ASSETS, Z_27ALBUMS); numbers vary by iOS version.
        var tables = new List<string>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table'";
            using var r = cmd.ExecuteReader();
            while (r.Read()) tables.Add(r.GetString(0));
        }

        foreach (var t in tables.Where(n => Regex.IsMatch(n, @"^Z_\d+ASSETS$")))
        {
            var jc = Columns(c, t);
            string? assetCol = jc.FirstOrDefault(x => Regex.IsMatch(x, @"^Z_\d+ASSETS$"));
            string? albumCol = jc.FirstOrDefault(x => Regex.IsMatch(x, @"^Z_\d+ALBUMS$"));
            if (assetCol == null || albumCol == null) continue;

            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT {albumCol}, {assetCol} FROM {t}";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (albums.TryGetValue(r.GetInt64(0), out var title) && byPk.TryGetValue(r.GetInt64(1), out var rec)
                    && !rec.Albums.Contains(title))
                    rec.Albums.Add(title);
            }
        }

        index.AlbumCount = albums.Count;
        SqliteConnection.ClearAllPools();
        try { File.Delete(tmpManifest); File.Delete(tmpPhotos); } catch { }
        return index;
    }

    private static bool TableExists(SqliteConnection c, string name)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$n";
        cmd.Parameters.AddWithValue("$n", name);
        return cmd.ExecuteScalar() != null;
    }

    private static HashSet<string> Columns(SqliteConnection c, string table)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table})";
        using var r = cmd.ExecuteReader();
        while (r.Read()) set.Add(r.GetString(1));
        return set;
    }
}
