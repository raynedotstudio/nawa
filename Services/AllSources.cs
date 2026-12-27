using System.Runtime.CompilerServices;

namespace Nawa.Services;

/// <summary>
/// Every other service at once. Each category gathers the matching topics of the services that have one, and search
/// asks every service that can search. Their pages are fetched side by side and mixed, so one slow or broken service
/// only leaves its photos out instead of holding the rest up.
/// </summary>
public sealed class AllSources : PhotoService
{
    // Which service each photo came from, so saving or setting it as a wallpaper goes to the right place.
    private static readonly ConditionalWeakTable<Photo, PhotoService> Owners = new();

    // A service that hasn't answered by then is left out of this page and asked again for the next.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(12);

    // Per category, the services and topics (by topic name) it gathers. "Latest" takes each service's own latest.
    private static readonly (Topic Topic, (Type Service, string Topic)[] Parts)[] Categories =
    [
        (new("Latest", "latest", Icons.Clock), []),
        (new("Nature", "nature", Icons.Leaf),
        [
            (typeof(Unsplash), "Nature"), (typeof(Wallhaven), "Nature"), (typeof(Wikimedia), "Landscapes"),
            (typeof(Wikimedia), "Forests"), (typeof(WallpaperHub), "Photography"), (typeof(Bing), "Daily photos"),
        ]),
        (new("Mountains & water", "water", Icons.Mountain),
        [
            (typeof(Wikimedia), "Mountains"), (typeof(Wikimedia), "Lakes"), (typeof(Wikimedia), "Waterfalls"),
            (typeof(ClevelandMuseum), "Mountains"), (typeof(ClevelandMuseum), "Sea"),
        ]),
        (new("Space", "space", Icons.Rocket),
        [
            (typeof(Wallhaven), "Space"), (typeof(Nasa), "Nebulas"), (typeof(Nasa), "Galaxies"), (typeof(Nasa), "Earth"),
            (typeof(Telescopes), "Hubble"), (typeof(Telescopes), "Webb"), (typeof(Telescopes), "ESO"),
        ]),
        (new("Cities", "cities", Icons.City),
        [
            (typeof(Unsplash), "Architecture"), (typeof(Unsplash), "Travel"), (typeof(Wallhaven), "City"),
            (typeof(Wikimedia), "Cityscapes"), (typeof(Wikimedia), "Bridges"),
        ]),
        (new("Abstract", "abstract", Icons.Shapes),
        [
            (typeof(Unsplash), "3D"), (typeof(Unsplash), "Textures"), (typeof(Wallhaven), "Abstract"), (typeof(Wallhaven), "Minimal"),
            (typeof(WallpaperHub), "Digital"), (typeof(WallpaperHub), "Fluent design"), (typeof(BasicAppleGuy), "Latest"),
        ]),
        (new("Art", "art", Icons.Brush),
        [
            (typeof(ClevelandMuseum), "Impressionism"), (typeof(ClevelandMuseum), "Landscapes"),
            (typeof(ClevelandMuseum), "Japan"), (typeof(ClevelandMuseum), "Flowers"),
        ]),
    ];

    // Where each source of the feed being loaded is up to, by category or search, and the titles it has shown.
    // Page 1 starts over.
    private readonly Dictionary<string, (List<Source> Sources, HashSet<string> Titles)> _feeds = [];

    public override string Name => "All sources";
    public override Topic[] Topics { get; } = [.. Categories.Select(c => c.Topic)];
    public override string SearchHint => "Search all sources";

    /// <summary>The service a photo shown by this one came from, or null for a photo from elsewhere.</summary>
    public static PhotoService? OwnerOf(Photo photo) => Owners.TryGetValue(photo, out var owner) ? owner : null;

    private static IEnumerable<PhotoService> Others => All.Where(s => s is not AllSources);

    public override Task<PhotoPage> GetTopicAsync(string topic, int page) => LoadAsync($"topic:{topic}", page, () =>
    {
        if (topic == "latest")
            return Others.Select(s => new Source(s,
                (s.Topics.FirstOrDefault(t => t.Name == "Latest") ?? s.Topics[0]).Value, null));
        var parts = Categories.FirstOrDefault(c => c.Topic.Value == topic).Parts ?? [];
        return parts.SelectMany(part => Others
            .Where(s => s.GetType() == part.Service)
            .SelectMany(s => s.Topics.Where(t => t.Name == part.Topic).Select(t => new Source(s, t.Value, null))));
    });

    public override Task<PhotoPage> SearchAsync(string query, int page) => LoadAsync($"search:{query}", page,
        () => Others.Where(s => s.CanSearch).Select(s => new Source(s, null, query)));

    private async Task<PhotoPage> LoadAsync(string key, int page, Func<IEnumerable<Source>> sources)
    {
        if (page == 1 || !_feeds.TryGetValue(key, out var feed)) _feeds[key] = feed = ([.. sources()], []);
        var asking = feed.Sources.Where(s => !s.Done).ToList();
        var results = await Task.WhenAll(asking.Select(s => s.NextAsync()));

        if (results.All(r => r is null) && asking.FirstOrDefault(s => s.Error is not null)?.Error is { } error
            && asking.All(s => s.Done))
            throw error; // every one failed: say why rather than showing nothing

        // Mixed in turn, one from each, so the grid isn't one service after another; which goes first changes too.
        var lists = results.Where(r => r is not null).Select(r => r!).ToArray();
        Random.Shared.Shuffle(lists);
        var mixed = new List<Photo>();
        for (var i = 0; lists.Any(l => i < l.Count); i++)
            mixed.AddRange(lists.Where(l => i < l.Count).Select(l => l[i]).Where(p => IsNew(p, feed.Titles)));
        return new PhotoPage(mixed, feed.Sources.Any(s => !s.Done));
    }

    /// <summary>
    /// Bing and WallpaperHub both carry Microsoft's photos, under the same descriptive titles. Short titles like
    /// "Untitled" or "Wallpaper 1a2b" don't say enough to call two photos the same, so they always count as new.
    /// </summary>
    private static bool IsNew(Photo photo, HashSet<string> titles)
    {
        var title = photo.Title.Split(',')[0].Trim().ToLowerInvariant();
        return title.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 3 || titles.Add(title);
    }

    /// <summary>One service's topic or search within the feed, and the page of it to fetch next.</summary>
    private sealed class Source(PhotoService service, string? topic, string? query)
    {
        private int _page = 1;
        private int _failures;

        public bool Done { get; private set; }
        public Exception? Error { get; private set; }

        public async Task<List<Photo>?> NextAsync()
        {
            try
            {
                var load = query is null ? service.GetTopicAsync(topic!, _page) : service.SearchAsync(query, _page);
                var result = await load.WaitAsync(Patience);
                _page++;
                _failures = 0;
                Done = !result.HasMore;
                foreach (var photo in result.Photos) Owners.AddOrUpdate(photo, service);
                return result.Photos;
            }
            catch (TimeoutException)
            {
                return null; // still loading: the same page is asked for next time
            }
            catch (Exception e)
            {
                // Some services turn away a burst of requests, so one failure isn't the end of it.
                Error = e;
                Done = ++_failures >= 2;
                return null;
            }
        }
    }
}
