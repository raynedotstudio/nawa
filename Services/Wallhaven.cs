namespace Nawa.Services;

/// <summary>wallhaven.cc's public API, limited to its "general" category and safe-for-work images.</summary>
public class Wallhaven : PhotoService
{
    public override string Name => "Wallhaven";
    public override Topic[] Topics { get; } =
    [
        // The past week's best, so it changes from week to week; shuffled within each page as well.
        new("Top", "sorting=toplist&topRange=1w", Icons.Trophy),
        new("Latest", "sorting=date_added", Icons.Clock),
        // A new random order each launch, kept while scrolling by the seed Wallhaven hands back.
        new("Nature", "sorting=random&q=nature", Icons.Leaf),
        new("Minimal", "sorting=random&q=minimalism", Icons.Circle),
        new("Space", "sorting=random&q=space", Icons.Rocket),
        new("City", "sorting=random&q=cityscape", Icons.City),
        new("Abstract", "sorting=random&q=abstract", Icons.Shapes),
    ];

    // The seed of each random topic this launch, so its later pages follow on from the first.
    private readonly Dictionary<string, string> _seeds = [];

    public override async Task<PhotoPage> GetTopicAsync(string topic, int page)
    {
        var seed = _seeds.TryGetValue(topic, out var known) ? $"&seed={known}" : "";
        var result = await GetJsonAsync("https://wallhaven.cc/api/v1/search?categories=100&purity=100"
            + $"&atleast=1920x1080&ratios=landscape&page={page}&{topic}{seed}");
        var meta = result.GetProperty("meta");
        if (topic.Contains("sorting=random") && !_seeds.ContainsKey(topic) && Text(meta, "seed") is { } given)
            _seeds[topic] = given;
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
        var found = new PhotoPage(photos, page < Number(meta, "last_page"));
        return topic.Contains("sorting=toplist") ? Shuffled(found) : found;
    }

    public override Task<PhotoPage> SearchAsync(string query, int page) =>
        GetTopicAsync($"sorting=relevance&q={Uri.EscapeDataString(query)}", page);
}
