using System.Text.Json;

namespace Nawa.Services;

/// <summary>NASA's image library. Portrait and small images are left out.</summary>
public class Nasa : PhotoService
{
    public override string Name => "NASA";
    public override Topic[] Topics { get; } =
    [
        new("Nebulas", "nebula", Icons.Sparkle),
        new("Galaxies", "galaxy", Icons.Stars),
        new("Earth", "earth from space", Icons.Earth),
        new("Mars", "mars landscape", Icons.Planet),
        new("Moon", "moon surface", Icons.Moon),
        new("Aurora", "aurora", Icons.Haze),
    ];

    private const int PageSize = 60;

    // Search results always come in the same order, so topics start somewhere different each launch.
    public override Task<PhotoPage> GetTopicAsync(string topic, int page) =>
        RotatedAsync(topic, page, p => LoadAsync(topic, p));

    public override async Task<PhotoPage> SearchAsync(string query, int page) => (await LoadAsync(query, page)).Page;

    private async Task<(PhotoPage Page, int Pages)> LoadAsync(string query, int page)
    {
        var collection = (await GetJsonAsync($"https://images-api.nasa.gov/search?media_type=image&page_size={PageSize}"
            + $"&page={page}&q={Uri.EscapeDataString(query)}")).GetProperty("collection");
        var photos = collection.GetProperty("items").EnumerateArray().Select(ToPhoto).OfType<Photo>().ToList();
        var hasMore = collection.TryGetProperty("links", out var links)
            && links.EnumerateArray().Any(l => Text(l, "rel") == "next");
        // The API goes no further than its first 10,000 results.
        var total = collection.TryGetProperty("metadata", out var metadata) ? Number(metadata, "total_hits") : 0;
        var pages = (int)Math.Ceiling(Math.Min(total, 10_000) / (double)PageSize);
        return (new PhotoPage(photos, hasMore), pages);
    }

    private static Photo? ToPhoto(JsonElement item)
    {
        if (!item.TryGetProperty("links", out var links)) return null;
        var sizes = links.EnumerateArray()
            .Where(l => Text(l, "href") is { } href
                && (href.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || href.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                && Number(l, "width") > Number(l, "height") && Number(l, "height") > 0)
            .OrderBy(l => Number(l, "width"))
            .Select(l => (Url: Text(l, "href")!.Replace("http://", "https://"), Width: Number(l, "width"), Height: Number(l, "height")))
            .ToList();
        if (sizes.Count == 0 || sizes[^1].Width < 1920) return null;

        // Originals can be enormous, so take the smallest that still fills a 4K screen.
        var full = sizes.FirstOrDefault(s => s.Width >= 3840, sizes[^1]);
        var data = item.GetProperty("data")[0];
        var id = data.GetProperty("nasa_id").GetString()!;
        return new Photo(id, Text(data, "title") ?? "Untitled image",
            Text(data, "secondary_creator") ?? Text(data, "photographer") ?? "NASA", null,
            $"https://images.nasa.gov/details/{Uri.EscapeDataString(id)}",
            sizes.FirstOrDefault(s => s.Width >= 600, full).Url,
            sizes.FirstOrDefault(s => s.Width >= 1280, full).Url,
            full.Url, full.Width, full.Height);
    }
}
