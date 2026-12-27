using System.Text.Json;

namespace Nawa.Services;

/// <summary>Wikimedia Commons "featured pictures", the ones its community voted the best.</summary>
public class Wikimedia : PhotoService
{
    private const string Api = "https://commons.wikimedia.org/w/api.php?action=query&format=json&formatversion=2"
        + "&prop=imageinfo&iiprop=url|size|mime|extmetadata&iiextmetadatafilter=Artist|LicenseShortName&iiurlwidth=960";
    private const int PageSize = 30;

    // Categories are paged with a token from the previous page rather than a page number.
    private readonly Dictionary<(string Topic, int Page), string> _tokens = [];

    public override string Name => "Wikimedia";
    public override Topic[] Topics { get; } =
    [
        new("Landscapes", "landscapes", Icons.Horizon),
        new("Cityscapes", "cityscapes", Icons.City),
        new("Mountains", "mountains", Icons.Mountain),
        new("Lakes", "lakes", Icons.Water),
        new("Waterfalls", "waterfalls", Icons.Drop),
        new("Forests", "forests", Icons.Tree),
        new("Flowers", "flowers", Icons.Plant),
        new("Bridges", "bridges", Icons.Road),
    ];

    public override async Task<PhotoPage> GetTopicAsync(string topic, int page)
    {
        var token = "";
        if (page > 1 && !_tokens.TryGetValue((topic, page), out token)) return new PhotoPage([], false);

        var result = await QueryAsync(InCategory(topic)
            + (token == "" ? "" : $"&gcmcontinue={Uri.EscapeDataString(token!)}"));
        var next = result.TryGetProperty("continue", out var more) ? Text(more, "gcmcontinue") : null;
        if (next is not null) _tokens[(topic, page + 1)] = next;
        return new PhotoPage(ToPhotos(result), next is not null);
    }

    public override async Task<PhotoPage> SearchAsync(string query, int page)
    {
        var search = $"{query} incategory:\"Featured pictures on Wikimedia Commons\"";
        var result = await QueryAsync($"&generator=search&gsrnamespace=6&gsrlimit={PageSize}"
            + $"&gsroffset={(page - 1) * PageSize}&gsrsearch={Uri.EscapeDataString(search)}");
        return new PhotoPage(ToPhotos(result), result.TryGetProperty("continue", out _));
    }

    private static string InCategory(string topic) =>
        $"&generator=categorymembers&gcmtype=file&gcmlimit={PageSize}&gcmtitle=Category:Featured_pictures_of_{topic}"
        + "&gcmsort=timestamp&gcmdir=desc"; // the newest featured pictures first

    private async Task<JsonElement> QueryAsync(string query)
    {
        var result = await GetJsonAsync(Api + query);
        if (result.TryGetProperty("error", out var error)) // sent with a normal 200 status
            throw new HttpRequestException(Text(error, "code") == "cirrussearch-too-busy-error"
                ? "Wikimedia's search is busy right now. Try again in a moment."
                : Text(error, "info") ?? "Wikimedia returned an error.");
        return result;
    }

    private static List<Photo> ToPhotos(JsonElement result) =>
        result.TryGetProperty("query", out var query) && query.TryGetProperty("pages", out var pages)
            ? pages.EnumerateArray().Select(ToPhoto).OfType<Photo>().ToList() : [];

    private static Photo? ToPhoto(JsonElement page)
    {
        if (!page.TryGetProperty("imageinfo", out var infos)) return null;
        var info = infos[0];
        int width = Number(info, "width"), height = Number(info, "height");
        if (!IsWallpaperSize(width, height) || Text(info, "mime") is not ("image/jpeg" or "image/png")
            || Text(info, "thumburl") is not { } thumbnail) return null;

        // Wikimedia makes copies in a few fixed widths, which only differ in this part of the address.
        var original = Text(info, "url")!;
        string Sized(int target) => width > target ? thumbnail.Replace("/960px-", $"/{target}px-") : original;

        var details = info.GetProperty("extmetadata");
        string? Detail(string name) =>
            details.TryGetProperty(name, out var detail) ? PlainText(Text(detail, "value")) : null;

        var link = Text(info, "descriptionurl")!;
        return new Photo(Number(page, "pageid").ToString(),
            Path.GetFileNameWithoutExtension(Text(page, "title")!["File:".Length..]),
            Detail("Artist"), null, link, thumbnail, Sized(1920), Sized(3840), width, height)
        { License = Detail("LicenseShortName"), Original = original };
    }
}
