using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nawa.Services;

/// <summary>A photo from any service. <see cref="Credit"/> is null when the service doesn't say who made it.</summary>
public record Photo(string Id, string Title, string? Credit, string? CreditUrl, string PageUrl,
    string Thumbnail, string Preview, string Full, int Width, int Height)
{
    /// <summary>Address the service wants called when the photo is used, if any.</summary>
    public string? TrackingUrl { get; init; }

    public string? License { get; init; }

    /// <summary>The untouched upload, when <see cref="Full"/> is a smaller copy.</summary>
    public string? Original { get; init; }

    public string Caption => Credit ?? Title;

    // The GridView uses this as each item's screen reader name.
    public override string ToString() => Credit is null ? Title : $"{Title}, by {Credit}";
}

/// <summary>A downloaded file. The extension is ".jpg" or ".png".</summary>
public record Download(byte[] Bytes, string Extension);

public record PhotoPage(List<Photo> Photos, bool HasMore);

/// <summary>A tab, with whatever value the service needs to load it and a path from <see cref="Icons"/>.</summary>
public record Topic(string Name, string Value, string Icon);

/// <summary>To add a service, derive from this and list it in <see cref="All"/>.</summary>
public abstract partial class PhotoService
{
    public static PhotoService[] All { get; } =
    [
        new AllSources(), new Unsplash(), new WallpaperHub(), new BasicAppleGuy(), new Bing(), new Wallhaven(), new Wikimedia(),
        new Nasa(), new Telescopes(), new ClevelandMuseum(),
    ];

    protected static readonly HttpClient Http = CreateClient();

    public abstract string Name { get; }
    public abstract Topic[] Topics { get; }
    public virtual bool CanSearch => true;
    public virtual string SearchHint => CanSearch ? $"Search {Name}" : $"{Name} has no search";

    public abstract Task<PhotoPage> GetTopicAsync(string topic, int page);
    public virtual Task<PhotoPage> SearchAsync(string query, int page) => throw new NotSupportedException();

    protected virtual Task TrackAsync(Photo photo) => Task.CompletedTask;

    // Where each fixed-order topic starts this launch, and how many pages it has.
    private readonly Dictionary<string, (int Start, int Pages)> _rotations = [];

    /// <summary>
    /// For a topic whose photos always come in the same order. It starts at a random page, picked once per launch
    /// from the first few, and wraps round to the pages before it at the end, so each launch opens on different
    /// photos without leaving any out. <paramref name="load"/> gets the real page number and returns that page and
    /// how many pages the topic has.
    /// </summary>
    protected async Task<PhotoPage> RotatedAsync(string topic, int page, Func<int, Task<(PhotoPage Page, int Pages)>> load)
    {
        if (!_rotations.TryGetValue(topic, out var rotation))
        {
            var first = await load(1);
            // Not too far in: further down, the photos match the topic less well.
            _rotations[topic] = rotation = (Random.Shared.Next(Math.Clamp(first.Pages, 1, 6)), Math.Max(1, first.Pages));
            if (rotation.Start == 0 && page == 1) return Shuffled(first.Page with { HasMore = rotation.Pages > 1 });
        }
        var (start, pages) = rotation;
        if (page > pages) return new PhotoPage([], false);
        var result = await load((start + page - 1) % pages + 1);
        return Shuffled(result.Page with { HasMore = page < pages });
    }

    /// <summary>The page's photos in a random order, so a page that's always the same doesn't look it.</summary>
    protected static PhotoPage Shuffled(PhotoPage page)
    {
        var photos = page.Photos.ToArray();
        Random.Shared.Shuffle(photos);
        return page with { Photos = [.. photos] };
    }

    public async Task<Download> DownloadAsync(Photo photo, bool original = false)
    {
        await TrackAsync(photo);
        using var response = await Http.GetAsync(original ? photo.Original ?? photo.Full : photo.Full);
        ThrowIfFailed(response);
        var extension = response.Content.Headers.ContentType?.MediaType switch
        {
            "image/png" => ".png",
            "image/jpeg" or "image/jpg" or "application/octet-stream" or null => ".jpg",
            var type => throw new InvalidDataException($"{Name} sent an unsupported file type ({type})."),
        };
        return new Download(await response.Content.ReadAsByteArrayAsync(), extension);
    }

    /// <summary>Downloads the photo for use as a wallpaper and returns its path.</summary>
    public async Task<string> DownloadToAsync(Photo photo, string folder)
    {
        var download = await DownloadAsync(photo);
        // Ids come from the internet, so keep only characters that are safe in a file name.
        var id = string.Concat(photo.Id.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{Name.ToLowerInvariant().Replace(' ', '-')}-{id}{download.Extension}");
        await File.WriteAllBytesAsync(path, download.Bytes);
        return path;
    }

    public static string Describe(Exception e) => e switch
    {
        HttpRequestException { InnerException: not null } => "Couldn't connect. Check your internet connection.",
        TaskCanceledException => "The connection timed out. Try again.",
        JsonException or KeyNotFoundException or InvalidOperationException => "The service sent something unexpected.",
        _ => e.Message,
    };

    protected async Task<JsonElement> GetJsonAsync(string url)
    {
        using var response = await Http.GetAsync(url);
        ThrowIfFailed(response);
        return await ReadJsonAsync(response);
    }

    protected static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    protected virtual void ThrowIfFailed(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        throw new HttpRequestException(response.StatusCode == HttpStatusCode.TooManyRequests
            ? $"{Name} is limiting requests. Try again in a minute."
            : $"{Name} returned an error ({(int)response.StatusCode}).", null, response.StatusCode);
    }

    protected static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
        && value.GetString() is { Length: > 0 } text ? text : null;

    protected static int Number(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.TryGetInt32(out var number) ? number : 0;

    /// <summary>At least Full HD wide, landscape, and not an extreme panorama.</summary>
    protected static bool IsWallpaperSize(int width, int height) =>
        width >= 1920 && width > height && width <= height * 3L;

    /// <summary>Strips HTML from credits and titles.</summary>
    protected static string? PlainText(string? html)
    {
        if (html is null) return null;
        var text = WebUtility.HtmlDecode(Tags().Replace(html, " "));
        text = Spaces().Replace(text, " ").Trim();
        return text == "" ? null : text;
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("nawa/1.0");
        return client;
    }
}
