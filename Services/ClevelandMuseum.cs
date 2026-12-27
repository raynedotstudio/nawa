using System.Text.Json;

namespace Nawa.Services;

/// <summary>Public-domain paintings from the Cleveland Museum of Art's open access API.</summary>
public class ClevelandMuseum : PhotoService
{
    private const int PageSize = 60;

    public override string Name => "Cleveland Museum";
    public override Topic[] Topics { get; } =
    [
        new("Landscapes", "landscape", Icons.Horizon),
        new("Sea", "sea", Icons.Beach),
        new("Rivers", "river", Icons.Water),
        new("Mountains", "mountains", Icons.Mountain),
        new("Flowers", "flowers", Icons.Plant),
        new("Impressionism", "impressionism", Icons.Brush),
        new("Japan", "japan", Icons.Pen),
    ];

    // Search results always come in the same order, so topics start somewhere different each launch.
    public override Task<PhotoPage> GetTopicAsync(string topic, int page) =>
        RotatedAsync(topic, page, p => LoadAsync(topic, p));

    public override async Task<PhotoPage> SearchAsync(string query, int page) => (await LoadAsync(query, page)).Page;

    private async Task<(PhotoPage Page, int Pages)> LoadAsync(string query, int page)
    {
        var skip = (page - 1) * PageSize;
        var result = await GetJsonAsync("https://openaccess-api.clevelandart.org/api/artworks/?cc0&has_image=1"
            + $"&type=Painting&fields=id,title,creators,images,url&limit={PageSize}&skip={skip}&q={Uri.EscapeDataString(query)}");
        var photos = result.GetProperty("data").EnumerateArray().Select(ToPhoto).OfType<Photo>().ToList();
        var total = Number(result.GetProperty("info"), "total");
        return (new PhotoPage(photos, skip + PageSize < total), (int)Math.Ceiling(total / (double)PageSize));
    }

    private static Photo? ToPhoto(JsonElement item)
    {
        if (!item.TryGetProperty("images", out var images) || images.ValueKind != JsonValueKind.Object
            || !images.TryGetProperty("web", out var web) || web.ValueKind != JsonValueKind.Object
            || !images.TryGetProperty("print", out var print) || print.ValueKind != JsonValueKind.Object
            || !int.TryParse(Text(print, "width"), out var width)
            || !int.TryParse(Text(print, "height"), out var height)
            || !IsWallpaperSize(width, height)) return null;

        // "Name (Nationality, dates)"
        var creator = item.TryGetProperty("creators", out var creators) && creators.GetArrayLength() > 0
            ? Text(creators[0], "description")?.Split(" (")[0] : null;
        var full = Text(print, "url")!;
        return new Photo(Number(item, "id").ToString(), Text(item, "title") ?? "Untitled painting", creator, null,
            Text(item, "url")!, Text(web, "url")!, full, full, width, height)
        { License = "Public domain" };
    }
}
