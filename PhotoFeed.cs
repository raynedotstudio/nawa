using System.Collections.ObjectModel;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Data;
using Nawa.Services;
using Windows.Foundation;

namespace Nawa;

/// <summary>Endless photo list. The GridView asks for the next page as the user scrolls.</summary>
public partial class PhotoFeed(Func<int, Task<PhotoPage>> loadPage)
    : ObservableCollection<Photo>, ISupportIncrementalLoading
{
    private readonly HashSet<string> _ids = [];
    private int _page;
    private bool _loading;

    public event Action<PhotoFeed>? Changed;

    public bool HasMoreItems { get; private set; } = true;
    public string? Error { get; private set; }

    public IAsyncOperation<LoadMoreItemsResult> LoadMoreItemsAsync(uint count) =>
        AsyncInfo.Run(async _ => new LoadMoreItemsResult(await LoadAsync()));

    private async Task<uint> LoadAsync()
    {
        if (_loading || !HasMoreItems) return 0;
        _loading = true;
        uint added = 0;
        try
        {
            // Some services filter their pages, so one can come back empty with more still to come.
            for (var tries = 0; added == 0 && HasMoreItems && tries < 5; tries++)
            {
                var result = await loadPage(_page + 1);
                _page++;
                HasMoreItems = result.HasMore;
                // Pages shift as new photos arrive, so the same photo can come back twice. Ids are only unique
                // within a service, so the page address tells photos from different services apart.
                foreach (var photo in result.Photos.Where(p => _ids.Add($"{p.PageUrl}#{p.Id}")))
                {
                    Add(photo);
                    added++;
                }
            }
            if (added == 0) HasMoreItems = false;
        }
        catch (Exception e)
        {
            HasMoreItems = false;
            Error = PhotoService.Describe(e);
        }
        finally
        {
            _loading = false;
        }
        Changed?.Invoke(this);
        return added;
    }
}
