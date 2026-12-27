using System.Net;
using System.Text.Json;

namespace Nawa.Services;

/// <summary>wallpaperhub.app, using the same public JSON API as its website.</summary>
public class WallpaperHub : PhotoService
{
    private const string Site = "https://www.wallpaperhub.app";

    public override string Name => "WallpaperHub";
    public override Topic[] Topics { get; } =
    [
        new("Latest", "", Icons.Clock),
        new("Windows", "windows", Icons.Window),
        new("Surface", "surface", Icons.Laptop),
        new("Photography", "photography", Icons.Camera),
        new("Digital", "digital", Icons.Brush),
        new("Fluent design", "fluentdesign", Icons.Design),
    ];

    public override Task<PhotoPage> GetTopicAsync(string topic, int page) => LoadAsync($"tags={topic}", page);

    public override Task<PhotoPage> SearchAsync(string query, int page) =>
        LoadAsync($"query={Uri.EscapeDataString(query)}", page);

    private async Task<PhotoPage> LoadAsync(string filter, int page)
    {
        JsonElement result;
        try
        {
            result = await GetJsonAsync($"https://wallpaperhub.app/api/v1/wallpapers/?limit=30&page={page}&{filter}");
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return new PhotoPage([], false); // how the API says "no results"
        }

        var pages = Number(result, "totalPages");
        var photos = result.GetProperty("entities").EnumerateArray()
            .Select(e => ToPhoto(e.GetProperty("entity"))).OfType<Photo>().ToList();
        return new PhotoPage(photos, page < pages);
    }

    private static Photo? ToPhoto(JsonElement item)
    {
        var sizes = item.GetProperty("variations").EnumerateArray().Take(1)
            .SelectMany(v => v.GetProperty("resolutions").EnumerateArray())
            .Where(r => Number(r, "width") > Number(r, "height") && Text(r, "url") is not null)
            .OrderBy(r => Text(r, "resolutionLabel") == "Original" ? 0 : 1) // the others are crops of it
            .ThenByDescending(r => Number(r, "width")).ToList();
        if (sizes.Count == 0 || Text(item, "thumbnail") is not { } thumbnail) return null; // phone-only

        var full = sizes[0];
        var preview = sizes.Where(r => Number(r, "width") is >= 1280 and <= 1920)
            .Select(r => Text(r, "url")).FirstOrDefault() ?? Text(full, "url")!;
        var creator = item.GetProperty("creators").EnumerateArray().FirstOrDefault();
        var hasCreator = creator.ValueKind == JsonValueKind.Object;
        var id = item.GetProperty("id").GetString()!;
        return new Photo(id, Text(item, "title") ?? "Untitled wallpaper",
            hasCreator ? Text(creator.GetProperty("additionalProps"), "name") : null,
            hasCreator ? $"{Site}/creators/{Text(creator, "entityId")}" : null,
            $"{Site}/wallpapers/{id}", thumbnail, preview, Text(full, "url")!,
            Number(full, "width"), Number(full, "height"));
    }
}
