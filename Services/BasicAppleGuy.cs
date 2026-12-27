using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nawa.Services;

/// <summary>
/// Wallpapers from basicappleguy.com, read from its blog's Wallpaper category as JSON (a Squarespace feature). Each post
/// holds several wallpapers, each a mock-up image followed by download links per device; this uses the Mac version.
/// Those are full-size uploads the server can't resize, so tiles show the mock-up and the large view loads the real file.
/// Mac versions in HEIC are skipped, since Windows needs an extension to read them.
/// </summary>
public partial class BasicAppleGuy : PhotoService
{
    private const string Site = "https://basicappleguy.com";
    private const string Feed = Site + "/basicappleblog/category/Wallpaper?format=json";

    // The feed doesn't give sizes, so they're read from the start of each file: slowly, so remembered and a few at once.
    private static readonly ConcurrentDictionary<string, (int Width, int Height)> Sizes = new();
    private static readonly SemaphoreSlim Probes = new(8);

    // Squarespace pages by the publish time of the last post on the page before.
    private readonly Dictionary<int, string> _offsets = new() { [1] = "" };

    public override string Name => "Basic Apple Guy";
    public override Topic[] Topics { get; } = [new("Latest", "", Icons.Clock)];
    public override bool CanSearch => false;

    public override async Task<PhotoPage> GetTopicAsync(string topic, int page)
    {
        // The feed asks for pages in order, so this only walks if one was skipped.
        while (!_offsets.ContainsKey(page))
        {
            var last = _offsets.Keys.Max();
            if ((await GetPostsAsync(_offsets[last])).Next is not { } skipped) return new PhotoPage([], false);
            _offsets[last + 1] = skipped;
        }
        var (posts, next) = await GetPostsAsync(_offsets[page]);
        if (next is not null) _offsets[page + 1] = next;
        return new PhotoPage(await ToPhotosAsync(posts), next is not null);
    }

    private async Task<(List<JsonElement> Posts, string? Next)> GetPostsAsync(string offset)
    {
        var json = await GetJsonAsync(offset == "" ? Feed : $"{Feed}&offset={offset}");
        List<JsonElement> posts = json.TryGetProperty("items", out var items) ? [.. items.EnumerateArray()] : [];
        string? next = null;
        if (json.TryGetProperty("pagination", out var pages) && pages.TryGetProperty("nextPage", out var more)
            && more.ValueKind == JsonValueKind.True && pages.TryGetProperty("nextPageOffset", out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
            next = number.ToString();
        return (posts, next);
    }

    private static async Task<List<Photo>> ToPhotosAsync(List<JsonElement> posts)
    {
        var found = posts.SelectMany(Wallpapers).DistinctBy(w => w.File).ToList();
        var sizes = await Task.WhenAll(found.Select(w => SizeOfAsync(w.File)));
        return [.. found.Zip(sizes)
            .Where(pair => pair.Second is { Width: >= 1920 } size && size.Width >= size.Height)
            .Select(pair => pair.First.ToPhoto(pair.Second!.Value))];
    }

    private record Wallpaper(string Id, string Title, string PostUrl, string Mockup, string File)
    {
        public Photo ToPhoto((int Width, int Height) size) => new(Id, Title, "Basic Apple Guy", Site, PostUrl,
            $"{Mockup}?format=500w", File, File, size.Width, size.Height);
    }

    private static IEnumerable<Wallpaper> Wallpapers(JsonElement post)
    {
        if (Text(post, "body") is not { } body || Text(post, "fullUrl") is not { } path || !path.StartsWith('/')) yield break;
        var postTitle = WebUtility.HtmlDecode(Text(post, "title") ?? "Wallpaper");
        string? mockup = null; // the image shown just above each set of links
        foreach (Match match in Links().Matches(body))
        {
            if (match.Groups["image"].Success)
            {
                mockup = match.Groups["image"].Value;
                continue;
            }
            var file = match.Groups["file"].Value;
            if (mockup is null || MacFile().Match(file) is not { Success: true } mac) continue;
            var name = NameFrom(mac.Groups["name"].Value);
            yield return new Wallpaper(Uri.UnescapeDataString(file[3..]), name == "" ? postTitle : $"{postTitle} · {name}",
                Site + path, mockup, Site + file);
        }
    }

    /// <summary>"CiderGum_Mac" becomes "Cider Gum", "Green_Mac_Light" "Green Light".</summary>
    private static string NameFrom(string file)
    {
        var name = Uri.UnescapeDataString(file.Replace('+', ' '));
        name = MacWord().Replace(name, "");
        name = WordBreak().Replace(name, " ");
        return string.Join(' ', name.Split([' ', '_', '-'], StringSplitOptions.RemoveEmptyEntries));
    }

    private static async Task<(int Width, int Height)?> SizeOfAsync(string url)
    {
        if (Sizes.TryGetValue(url, out var known)) return known;
        await Probes.WaitAsync();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(0, 65535);
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode) return null;
            // Reads no further than the header, even if the server ignored the range.
            await using var stream = await response.Content.ReadAsStreamAsync();
            var buffer = new byte[65536];
            int read = 0, count;
            while (read < buffer.Length && (count = await stream.ReadAsync(buffer.AsMemory(read))) > 0) read += count;
            if (ImageSize(buffer.AsSpan(0, read)) is not { } size) return null;
            return Sizes[url] = size;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            return null; // left out, like a file of the wrong kind
        }
        finally
        {
            Probes.Release();
        }
    }

    /// <summary>Width and height from the start of a PNG or JPEG file.</summary>
    private static (int Width, int Height)? ImageSize(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (data.Length >= 24 && data[..8].SequenceEqual(png))
            return ((int)BinaryPrimitives.ReadUInt32BigEndian(data[16..]), (int)BinaryPrimitives.ReadUInt32BigEndian(data[20..]));

        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return null;
        var i = 2;
        while (i + 9 < data.Length)
        {
            if (data[i] != 0xFF) return null;
            var marker = data[i + 1];
            if (marker == 0xFF) { i++; continue; } // padding
            if (marker is 0x01 or >= 0xD0 and <= 0xD7) { i += 2; continue; } // no length
            // Start-of-frame markers hold the size; C4, C8 and CC share the range but aren't frames.
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                return (BinaryPrimitives.ReadUInt16BigEndian(data[(i + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(data[(i + 5)..]));
            i += 2 + BinaryPrimitives.ReadUInt16BigEndian(data[(i + 2)..]);
        }
        return null;
    }

    [GeneratedRegex("""data-src="(?<image>https://images\.squarespace-cdn\.com/[^"?]+)"|href="(?<file>/s/[^"?#]+)"[^>]*>""")]
    private static partial Regex Links();

    [GeneratedRegex(@"^/s/(?<name>[^/]+[_-]Mac(?:[_-][^/.]*)?)\.(?:png|jpe?g)$", RegexOptions.IgnoreCase)]
    private static partial Regex MacFile();

    // With the suffix Squarespace adds when a file name is reused: "Blue_Mac-hftl", "GoldenGate_Mac-2".
    [GeneratedRegex(@"[_-]Mac(?:-(?:[a-z0-9]{4}|\d{1,2}))?(?=$|[_-])", RegexOptions.IgnoreCase)]
    private static partial Regex MacWord();

    [GeneratedRegex(@"(?<=[a-z])(?=[A-Z0-9])")]
    private static partial Regex WordBreak();
}
