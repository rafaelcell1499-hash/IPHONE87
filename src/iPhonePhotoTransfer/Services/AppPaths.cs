namespace iPhonePhotoTransfer.Services;

public static class AppPaths
{
    public static readonly string Data = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "iPhonePhotoTransfer");

    public static string Temp => Ensure(Path.Combine(Path.GetTempPath(), "iPhonePhotoTransfer"));
    public static string ThumbCache => Ensure(Path.Combine(Data, "thumbs"));
    public static string Logs => Ensure(Path.Combine(Data, "logs"));

    public static string Ensure(string path)
    {
        Directory.CreateDirectory(path);
        return path;
    }

    public static void CleanTemp()
    {
        try { foreach (var f in Directory.GetFiles(Temp)) File.Delete(f); } catch { /* ignore */ }
    }
}

public static class Fmt
{
    public static string Bytes(long b) => Bytes((double)b);
    public static string Bytes(ulong b) => Bytes((double)b);

    public static string Bytes(double b)
    {
        string[] u = { "B", "KB", "MB", "GB", "TB" };
        int i = 0;
        while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
        return i == 0 ? $"{b:0} {u[i]}" : $"{b:0.#} {u[i]}";
    }
}
