using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Storage;
using Windows.System.UserProfile;

namespace Nawa;

public static class Wallpaper
{
    private const uint SetDesktopWallpaper = 0x0014;
    private const uint UpdateIniFile = 0x01, SendChange = 0x02;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, string value, uint flags);

    public static async Task SetLockScreenAsync(string path) =>
        await LockScreen.SetImageFileAsync(await StorageFile.GetFileFromPathAsync(path));

    /// <summary>Sets the desktop wallpaper, placed the way <see cref="Settings.WallpaperFit"/> says.</summary>
    public static void SetDesktop(string path)
    {
        // The same values Settings > Personalization > Background writes. Windows reads them when the wallpaper changes.
        var (style, tile) = Settings.WallpaperFit switch
        {
            "fit" => ("6", "0"),
            "stretch" => ("2", "0"),
            "center" => ("0", "0"),
            "tile" => ("0", "1"),
            "span" => ("22", "0"),
            _ => ("10", "0"), // fill
        };
        using (var desktop = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: true))
        {
            desktop?.SetValue("WallpaperStyle", style);
            desktop?.SetValue("TileWallpaper", tile);
        }
        if (!SystemParametersInfo(SetDesktopWallpaper, 0, path, UpdateIniFile | SendChange))
            throw new Win32Exception();
    }
}
