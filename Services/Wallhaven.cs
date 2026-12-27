namespace Nawa.Services;

/// <summary>wallhaven.cc's public API, limited to its "general" category and safe-for-work images.</summary>
public class Wallhaven : PhotoService
{
    public override string Name => "Wallhaven";
    public override Topic[] Topics { get; } =
    [
        new("Top", "sorting=toplist", Icons.Trophy),
        new("Latest", "sorting=date_added", Icons.Clock),
        new("Nature", "sorting=favorites&q=nature", Icons.Leaf),
        new("Minimal", "sorting=favorites&q=minimalism", Icons.Circle),
        new("Space", "sorting=favorites&q=space", Icons.Rocket),
        new("City", "sorting=favorites&q=cityscape", Icons.City),
        new("Abstract", "sorting=favorites&q=abstract", Icons.Shapes),
    ];

    public override async Task<PhotoPage> GetTopicAsync(string topic, int page)
    {
        var result = await GetJsonAsync("https://wallhaven.cc/api/v1/search?categories=100&purity=100"
            + $"&atleast=1920x1080&ratios=landscape&page={page}&{topic}");
        var photos = result.GetProperty("data").EnumerateArray()
            .Where(item => Text(item, "purity") == "sfw")
            .Select(item =>
            {
                var id = item.GetProperty("id").GetString()!;
                var full = item.GetProperty("path").GetString()!;
                return new Photo(id, $"Wallpaper {id}", null, null, item.GetProperty("url").GetString()!,
                    item.GetProperty("thumbs").GetProperty("large").GetString()!, full, full,
                    Number(item, "dimension_x"), Number(item, "dimension_y"));
            }).ToList();
        return new PhotoPage(photos, page < Number(result.GetProperty("meta"), "last_page"));
    }

    public override Task<PhotoPage> SearchAsync(string query, int page) =>
        GetTopicAsync($"sorting=relevance&q={Uri.EscapeDataString(query)}", page);
}
