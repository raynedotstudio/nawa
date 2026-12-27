using System.Text.Json;
using System.Text.Json.Serialization;
using Nawa.Services;

namespace Nawa;

public enum HistoryAction { Viewed, Saved, Desktop, LockScreen }

/// <summary>A photo the user opened, saved or set as a wallpaper.</summary>
public sealed class HistoryEntry
{
    public required HistoryAction Action { get; init; }
    public required DateTimeOffset Time { get; init; }
    public required string Service { get; init; }
    public required Photo Photo { get; init; }

    /// <summary>The file the photo went to.</summary>
    public string? Path { get; init; }

    [JsonIgnore]
    public string Label => $"{Action switch
    {
        HistoryAction.Viewed => "Viewed",
        HistoryAction.Saved => "Saved",
        HistoryAction.Desktop => "Desktop",
        _ => "Lock screen",
    }}  ·  {When}";

    private string When
    {
        get
        {
            var local = Time.ToLocalTime();
            return (DateTime.Today - local.Date).Days switch
            {
                0 => $"Today {local:t}",
                1 => $"Yesterday {local:t}",
                < 7 => $"{local:dddd} {local:t}",
                _ => $"{local:d}",
            };
        }
    }

    // The GridView uses this as each item's screen reader name.
    public override string ToString() => $"{Photo}. {Label}";
}

/// <summary>
/// What the user has opened, saved or set as a wallpaper, newest first, kept in history.json in the app's data folder.
/// </summary>
public static class History
{
    // Per action, so viewing lots of photos never pushes out the ones that were saved.
    private const int Limit = 500;
    private static readonly string FilePath = Path.Combine(Settings.Folder, "history.json");
    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };
    private static List<HistoryEntry>? _entries;

    public static event Action? Changed;

    public static IReadOnlyList<HistoryEntry> Entries => _entries ??= Load();

    /// <summary>Records an action. Doing the same thing to the same photo again moves it back to the top.</summary>
    public static void Add(HistoryAction action, PhotoService service, Photo photo, string? path)
    {
        var entries = _entries ??= Load();
        entries.RemoveAll(e => e.Action == action && e.Service == service.Name && e.Photo.Id == photo.Id);
        entries.Insert(0, new HistoryEntry
        {
            Action = action, Time = DateTimeOffset.Now, Service = service.Name, Photo = photo, Path = path,
        });
        if (entries.Count(e => e.Action == action) > Limit)
            entries.RemoveAt(entries.FindLastIndex(e => e.Action == action));
        Save();
    }

    public static void Remove(HistoryEntry entry)
    {
        if ((_entries ??= Load()).Remove(entry)) Save();
    }

    public static void Clear()
    {
        (_entries ??= Load()).Clear();
        Save();
    }

    private static List<HistoryEntry> Load()
    {
        try
        {
            return File.Exists(FilePath)
                ? JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(FilePath), Options) ?? []
                : [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return []; // an unreadable history starts over rather than stopping the app
        }
    }

    private static void Save()
    {
        try
        {
            // Written beside the old file and swapped in, so a crash can't leave half a file.
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_entries, Options));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // History is a convenience: failing to record it mustn't fail the save or wallpaper change.
        }
        Changed?.Invoke();
    }
}
