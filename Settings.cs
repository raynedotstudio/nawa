namespace Nawa;

/// <summary>
/// App data in %LOCALAPPDATA%\nawa: one small text file per setting. Windows ignores case in paths, so a
/// folder an earlier version made as "Nawa" is the same folder.
/// </summary>
public static class Settings
{
    public static string Folder { get; } = Directory.CreateDirectory(GetFolder()).FullName;

    private static string GetFolder()
    {
#if DEBUG
        // Keeps test runs away from real settings.
        if (Environment.GetEnvironmentVariable("NAWA_DATA") is { Length: > 0 } folder) return folder;
#endif
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nawa");
    }

    /// <summary>Where the Save button puts photos: the folder picked in settings, or Pictures\nawa.</summary>
    public static string SaveFolder
    {
        get
        {
            if (Read("save-folder.txt") is { Length: > 0 } picked) return picked;
#if DEBUG
            if (Environment.GetEnvironmentVariable("NAWA_DATA") is { Length: > 0 }) return Path.Combine(Folder, "Saved");
#endif
            return DefaultSaveFolder;
        }
        set => Write("save-folder.txt", value == DefaultSaveFolder ? "" : value);
    }

    public static string DefaultSaveFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "nawa");

    /// <summary>Whether the Save button saves the original upload rather than the default size (up to 4K).</summary>
    public static bool SaveOriginal
    {
        get => Read("save-size.txt") == "original";
        set => Write("save-size.txt", value ? "original" : "default");
    }

    /// <summary>The Unsplash access key, or an empty string to use Unsplash without one.</summary>
    public static string AccessKey
    {
        get => Read("access-key.txt");
        set
        {
            if (value.Trim() is { Length: > 0 } key) Write("access-key.txt", key);
            else File.Delete(Path.Combine(Folder, "access-key.txt"));
        }
    }

    /// <summary>"system", "light" or "dark".</summary>
    public static string Theme
    {
        get => Read("theme.txt") is "light" or "dark" ? Read("theme.txt") : "system";
        set => Write("theme.txt", value);
    }

    /// <summary>How Windows places the desktop wallpaper: "fill", "fit", "stretch", "center", "tile" or "span".</summary>
    /// <summary>What the Set as wallpaper button sets: "desktop", "lock" or "both".</summary>
    public static string SetTarget
    {
        get => Read("set-target.txt") is "lock" or "both" ? Read("set-target.txt") : "desktop";
        set => Write("set-target.txt", value);
    }

    public static string WallpaperFit
    {
        get => Read("wallpaper-fit.txt") is { Length: > 0 } fit ? fit : "fill";
        set => Write("wallpaper-fit.txt", value);
    }

    /// <summary>Whether photos opened in the viewer are added to History as Viewed.</summary>
    public static bool RememberViewed
    {
        get => Read("remember-viewed.txt") != "off";
        set => Write("remember-viewed.txt", value ? "on" : "off");
    }

    /// <summary>Whether the photo viewer goes through photos in a random order.</summary>
    public static bool Shuffle
    {
        get => Read("shuffle.txt") == "on";
        set => Write("shuffle.txt", value ? "on" : "off");
    }

    public static string Service
    {
        get => Read("service.txt");
        set => Write("service.txt", value);
    }

    private static string Read(string file)
    {
        var path = Path.Combine(Folder, file);
        return File.Exists(path) ? File.ReadAllText(path).Trim() : "";
    }

    private static void Write(string file, string value) => File.WriteAllText(Path.Combine(Folder, file), value);
}
