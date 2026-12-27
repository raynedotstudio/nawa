using Nawa.Services;

namespace Nawa;

/// <summary>A page of the photo viewer's FlipView: the photo, where it's from, and the grid item it came from.</summary>
/// <remarks>A class rather than a record, so two pages are never equal just because they hold the same photo.</remarks>
public sealed class ViewerItem(Photo photo, PhotoService service, object source)
{
    public Photo Photo { get; } = photo;
    public PhotoService Service { get; } = service;

    /// <summary>The <see cref="Photo"/> or <see cref="HistoryEntry"/> in the grid the viewer was opened from.</summary>
    public object Source { get; } = source;

    // The FlipView uses this as each page's screen reader name.
    public override string ToString() => Photo.ToString();
}
