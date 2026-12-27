namespace Nawa.Services;

/// <summary>Bing's daily photos. Only about the last two weeks are available.</summary>
public class Bing : PhotoService
{
    private const string Site = "https://www.bing.com";

    public override string Name => "Bing";
    public override Topic[] Topics { get; } = [new("Daily photos", "", Icons.Calendar)];
    public override bool CanSearch => false;

    public override async Task<PhotoPage> GetTopicAsync(string topic, int page)
    {
        // Two pages of eight, the furthest back Bing goes. They share a day, which the feed drops.
        var result = await GetJsonAsync($"{Site}/HPImageArchive.aspx?format=js&idx={(page - 1) * 7}&n=8&mkt=en-US");
        var photos = result.GetProperty("images").EnumerateArray().Select(item =>
        {
            var image = Site + item.GetProperty("urlbase").GetString() + "_UHD.jpg";
            // "Place, country (© Photographer/Agency)"
            var text = Text(item, "copyright") ?? "";
            var split = text.LastIndexOf(" (©", StringComparison.Ordinal);
            return new Photo(item.GetProperty("startdate").GetString()!,
                split > 0 ? text[..split] : Text(item, "title") ?? "Bing photo",
                split > 0 ? text[(split + 3)..].TrimEnd(')').Trim() : null, null,
                Text(item, "copyrightlink") is { } link && link.StartsWith("https://") ? link : Site,
                image + "&w=640", image + "&w=1920", image, 3840, 2160);
        }).ToList();
        return new PhotoPage(photos, page < 2);
    }
}
