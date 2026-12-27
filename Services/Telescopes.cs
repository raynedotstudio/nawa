using System.Text.Json;

namespace Nawa.Services;

/// <summary>
/// Pictures of the week or month from observatories that all publish the same "Data2Dome" JSON feed.
/// The rest of each feed is skipped, as it's full of charts, report covers and press photos.
/// </summary>
public class Telescopes : PhotoService
{
    private const long MaxBytes = 25_000_000; // some mosaics are hundreds of megabytes

    private static readonly string[] Series = ["potw", "potm"];

    public override string Name => "Telescopes";
    public override Topic[] Topics { get; } =
    [
        new("Hubble", "https://esahubble.org/images/d2d/", Icons.Stars),
        new("Webb", "https://esawebb.org/images/d2d/", Icons.Hexagons),
        new("ESO", "https://www.eso.org/public/images/d2d/", Icons.Earth),
    ];
    public override bool CanSearch => false;

    public override async Task<PhotoPage> GetTopicAsync(string topic, int page)
    {
        var result = await GetJsonAsync($"{topic}?page={page}");
        var photos = result.GetProperty("Collections").EnumerateArray().Select(ToPhoto).OfType<Photo>().ToList();
        return new PhotoPage(photos, Text(result, "Next") is not null);
    }

    private static Photo? ToPhoto(JsonElement item)
    {
        if (Text(item, "ID") is not { } id || !Series.Any(id.StartsWith)) return null;
        if (!item.TryGetProperty("Assets", out var assets) || assets.GetArrayLength() == 0) return null;
        var files = assets[0].GetProperty("Resources").EnumerateArray().ToList();
        var large = files.FirstOrDefault(f => Text(f, "ResourceType") == "Large");
        var small = files.FirstOrDefault(f => Text(f, "ResourceType") == "Small");
        if (large.ValueKind == JsonValueKind.Undefined || Text(large, "URL") is not { } full
            || !large.TryGetProperty("Dimensions", out var size) || size.ValueKind != JsonValueKind.Array
            || size.GetArrayLength() < 2) return null;

        int width = (int)size[0].GetDouble(), height = (int)size[1].GetDouble();
        var tooBig = large.TryGetProperty("FileSize", out var bytes) && bytes.ValueKind == JsonValueKind.Number
            && bytes.GetDouble() > MaxBytes;
        if (tooBig || !IsWallpaperSize(width, height)) return null;

        var screen = small.ValueKind == JsonValueKind.Undefined ? full : Text(small, "URL") ?? full; // 1280 wide
        return new Photo(id, PlainText(Text(item, "Title")) ?? "Untitled image",
            PlainText(Text(item, "Credit")), null, Text(item, "ReferenceURL")!, screen, screen, full, width, height)
        { License = Text(item, "Rights")?.Replace("Creative Commons Attribution 4.0 International License", "CC BY 4.0") };
    }
}
