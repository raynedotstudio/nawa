using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Nawa.Services;

/// <summary>
/// With an access key set in settings this uses the official Unsplash API. Otherwise it uses the keyless
/// endpoints the unsplash.com site itself calls (unsplash.com/napi), which take the same paths and return the same JSON
/// (the approach of github.com/tytydraco/unsplash_api). They are unofficial: if they ever turn the app away, it falls back to
/// the Unsplash photos Lorem Picsum (picsum.photos) offers openly. The site's bot check challenges browser-like user agents,
/// so these requests must keep the app's own one.
/// </summary>
public class Unsplash : PhotoService
{
    private const string Referral = "?utm_source=nawa&utm_medium=referral";
    private const int PageSize = 30;

    private static readonly Uri Api = GetApi();
    private static readonly Uri SiteApi = new("https://unsplash.com/napi/");
    private static readonly Topic[] AllTopics =
    [
        new("Wallpapers", "wallpapers", Icons.Wallpaper),
        new("Latest", "", Icons.Clock),
        new("Nature", "nature", Icons.Leaf),
        new("Textures", "textures-patterns", Icons.Grid),
        new("3D", "3d-renders", Icons.Cube),
        new("Architecture", "architecture-interior", Icons.Building),
        new("Travel", "travel", Icons.Airplane),
    ];

    private static bool HasKey => Settings.AccessKey != "";

    public override string Name => "Unsplash";
    public override Topic[] Topics => AllTopics;

    private static Uri GetApi()
    {
#if DEBUG
        // Lets debug builds run against a local fake server.
        if (Environment.GetEnvironmentVariable("NAWA_API") is { Length: > 0 } url) return new Uri(url);
#endif
        return new Uri("https://api.unsplash.com/");
    }

    public override async Task<PhotoPage> GetTopicAsync(string topic, int page)
    {
        var path = topic == ""
            ? $"photos?per_page={PageSize}&page={page}"
            : $"topics/{topic}/photos?orientation=landscape&per_page={PageSize}&page={page}";
        return await WithFallbackAsync(async () => ToPage(await GetApiAsync(path)), () => GetPicsumAsync(page));
    }

    public override async Task<PhotoPage> SearchAsync(string query, int page) => ToPage((await GetApiAsync(
        $"search/photos?query={Uri.EscapeDataString(query)}&orientation=landscape&per_page={PageSize}&page={page}"))
        .GetProperty("results"));

    // Without a key, a refusal from the site's endpoints (its bot check answers 403) falls back to Picsum.
    private static async Task<T> WithFallbackAsync<T>(Func<Task<T>> unsplash, Func<Task<T>> picsum)
    {
        if (HasKey) return await unsplash();
        try { return await unsplash(); }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
        {
            return await picsum();
        }
    }

    // Unsplash requires this call whenever a photo is used, so the photographer gets credit for it.
    protected override async Task TrackAsync(Photo photo)
    {
        if (photo.TrackingUrl is not null && HasKey) await GetApiAsync(photo.TrackingUrl);
    }

    private async Task<JsonElement> GetApiAsync(string url)
    {
        var api = HasKey ? Api : SiteApi;
        var uri = new Uri(api, url);
        if (uri.Host != api.Host) throw new InvalidOperationException("Unexpected API address.");

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (HasKey) request.Headers.Authorization = new AuthenticationHeaderValue("Client-ID", Settings.AccessKey);
        if (HasKey) request.Headers.Add("Accept-Version", "v1");
        using var response = await Http.SendAsync(request);
        if (!HasKey && response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Unsplash turned the app away. Try again later.", null, response.StatusCode);
        ThrowIfFailed(response);
        return await ReadJsonAsync(response);
    }

    protected override void ThrowIfFailed(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new HttpRequestException("Unsplash didn't accept that access key. Fix or remove it in settings.");
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("You've reached Unsplash's hourly request limit. Try again later.");
        base.ThrowIfFailed(response);
    }

    private static PhotoPage ToPage(JsonElement items)
    {
        var all = items.EnumerateArray().ToList();
        // Unsplash+ photos come watermarked unless you subscribe.
        var photos = all.Where(item => !Flag(item, "premium") && !Flag(item, "plus")).Select(item =>
        {
            var urls = item.GetProperty("urls");
            var links = item.GetProperty("links");
            var user = item.GetProperty("user");
            var raw = urls.GetProperty("raw").GetString()!;
            return new Photo(
                item.GetProperty("id").GetString()!,
                Text(item, "description") ?? Text(item, "alt_description") ?? "Untitled photo",
                Text(user, "name"),
                user.GetProperty("links").GetProperty("html").GetString() + Referral,
                links.GetProperty("html").GetString() + Referral,
                urls.GetProperty("small").GetString()!,
                urls.GetProperty("regular").GetString()!,
                $"{raw}{(raw.Contains('?') ? '&' : '?')}w=3840&fit=max&fm=jpg&q=90",
                Number(item, "width"), Number(item, "height"))
            { TrackingUrl = Text(links, "download_location"), Original = raw };
        }).ToList();
        return new PhotoPage(photos, all.Count > 0);
    }

    private static bool Flag(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private async Task<PhotoPage> GetPicsumAsync(int page)
    {
        var items = await GetJsonAsync($"https://picsum.photos/v2/list?page={page}&limit={PageSize}");
        var photos = items.EnumerateArray().Select(item =>
        {
            var id = item.GetProperty("id").GetString()!;
            int width = Number(item, "width"), height = Number(item, "height");
            var link = item.GetProperty("url").GetString() + Referral;
            string Sized(int target)
            {
                var w = Math.Min(target, width);
                return $"https://picsum.photos/id/{id}/{w}/{(int)((long)w * height / width)}";
            }
            return new Photo($"picsum-{id}", $"Photo {item.GetProperty("url").GetString()!.Split('/')[^1]}", Text(item, "author"), link, link,
                Sized(600), Sized(1600), Sized(3840), width, height) { Original = Sized(width) };
        }).ToList();
        return new PhotoPage([.. photos.Where(p => p.Width > p.Height)], photos.Count > 0);
    }
}
