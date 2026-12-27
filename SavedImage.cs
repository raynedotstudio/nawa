using System.Runtime.InteropServices.WindowsRuntime;
using Nawa.Services;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Nawa;

/// <summary>A size offered in the save menu. A null width means the default, up to 4K.</summary>
public record SaveSize(string Name, int? Width, bool IsOriginal = false);

/// <summary>Names, resizes and writes the photos people save.</summary>
public static class SavedImage
{
    public static SaveSize Default { get; } = new("Default", null);

    public static List<SaveSize> SizesFor(Photo photo)
    {
        List<SaveSize> sizes = [new($"Original  ·  {photo.Width} × {photo.Height}", null, IsOriginal: true)];
        foreach (var (name, width) in new[] { ("4K", 3840), ("1440p", 2560), ("1080p", 1920), ("720p", 1280) })
            if (width < photo.Width)
                sizes.Add(new($"{name}  ·  {width} × {HeightAt(width, photo.Width, photo.Height)}", width));
        return sizes;
    }

    /// <summary>"Title by Artist", plus the width when it isn't the default size. No extension.</summary>
    public static string NameFor(Photo photo, PhotoService service, SaveSize size)
    {
        var name = Clean(photo.Title, 90) is { Length: > 0 } title ? title : "Wallpaper";
        name += Clean(photo.Credit ?? "", 50) is { Length: > 0 } artist ? $" by {artist}" : $" from {service.Name}";
        return size.IsOriginal ? $"{name} (original)" : size.Width is { } width ? $"{name} ({width}px)" : name;
    }

    /// <summary>Saves without ever replacing a different file, and returns the path used.</summary>
    public static async Task<string> SaveToFolderAsync(string folder, string name, Download download, SaveSize size)
    {
        var bytes = await ConvertAsync(download, download.Extension, size.Width);
        Directory.CreateDirectory(folder);
        for (var copy = 1; ; copy++)
        {
            var path = Path.Combine(folder, $"{name}{(copy == 1 ? "" : $" ({copy})")}{download.Extension}");
            if (File.Exists(path))
            {
                var existing = await File.ReadAllBytesAsync(path);
                if (bytes.AsSpan().SequenceEqual(existing)) return path; // already saved
                continue;
            }
            await File.WriteAllBytesAsync(path, bytes);
            return path;
        }
    }

    public static async Task SaveAsAsync(string path, Download download, SaveSize size) =>
        await File.WriteAllBytesAsync(path,
            await ConvertAsync(download, Path.GetExtension(path).ToLowerInvariant(), size.Width));

    private static async Task<byte[]> ConvertAsync(Download download, string extension, int? width)
    {
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(download.Bytes.AsBuffer());
        input.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(input);
        var resize = width is { } target && target < decoder.OrientedPixelWidth;
        var sameType = extension == download.Extension || (extension == ".jpeg" && download.Extension == ".jpg");
        if (!resize && sameType) return download.Bytes; // untouched, so nothing is lost

        var transform = new BitmapTransform { InterpolationMode = BitmapInterpolationMode.Fant };
        uint outWidth = decoder.OrientedPixelWidth, outHeight = decoder.OrientedPixelHeight;
        if (resize)
        {
            (outWidth, outHeight) = ((uint)width!.Value,
                (uint)HeightAt(width.Value, (int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight));
            // The transform works on the unrotated image.
            var turned = decoder.OrientedPixelWidth != decoder.PixelWidth;
            transform.ScaledWidth = turned ? outHeight : outWidth;
            transform.ScaledHeight = turned ? outWidth : outHeight;
        }
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);

        using var output = new InMemoryRandomAccessStream();
        var encoder = extension == ".png"
            ? await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output)
            : await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, new BitmapPropertySet
            {
                ["ImageQuality"] = new BitmapTypedValue(0.92f, Windows.Foundation.PropertyType.Single),
            });
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, outWidth, outHeight, 96, 96,
            pixels.DetachPixelData());
        await encoder.FlushAsync();

        var result = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(result.AsBuffer(), (uint)result.Length, InputStreamOptions.None);
        return result;
    }

    private static int HeightAt(int width, int fullWidth, int fullHeight) =>
        Math.Max(1, (int)Math.Round((double)fullHeight * width / fullWidth));

    // Titles come from the internet, so drop anything Windows doesn't allow in a file name.
    private static string Clean(string text, int maxLength)
    {
        var invalid = Path.GetInvalidFileNameChars();
        text = string.Concat(text.Select(c => invalid.Contains(c) ? ' ' : c));
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > maxLength)
        {
            // Prefer to stop after a whole name in a list, then after a whole word.
            var cut = text.LastIndexOf(',', maxLength);
            if (cut < maxLength / 2) cut = text.LastIndexOf(' ', maxLength);
            text = text[..(cut >= maxLength / 2 ? cut : maxLength)];
        }
        return text.Trim(' ', '.', ',', '-');
    }
}
