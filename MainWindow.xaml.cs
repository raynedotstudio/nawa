using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using CommunityToolkit.WinUI.Behaviors;
using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.Storage.Pickers;
using Nawa.Services;
using Windows.Graphics;
using Windows.System;

namespace Nawa;

public sealed partial class MainWindow : Window
{
    private const double MinTileWidth = 240;
    private const string OpenAnimation = "open", CloseAnimation = "close";

    // The three pages under the title bar. The photo viewer opens over Browse or History.
    private enum Page { Browse, History, Settings }

    private Page _page;
    private PhotoFeed? _feed;
    private Func<int, Task<PhotoPage>>? _source;
    private PhotoService _service = PhotoService.All[0];
    private Photo? _photo;        // shown large right now
    private PhotoService _photoService = PhotoService.All[0]; // where _photo is from
    private string? _topic;       // loaded in the grid, null for a search
    private bool _settingTopics;  // while the topic tokens are changed in code
    private bool _loadingSettings; // while the settings page is filled in

    // The viewer's FlipView holds the photos it was opened from (a feed or the history), in order or shuffled.
    private IList? _viewerSource;
    private PhotoService _viewerService = PhotoService.All[0];
    private ObservableCollection<ViewerItem> _viewerItems = [];
    private bool _shuffle;
    private bool _settingViewer; // while the viewer sets the FlipView or pager itself

    // The right-click menu shared by every tile and the large photo, and the photo it was opened on.
    private readonly MenuFlyout _tileMenu = new();
    private readonly MenuFlyoutSubItem _menuSaveAs = new() { Text = "Save as" };
    private readonly MenuFlyoutSubItem _menuSaveTo = new() { Text = "Save to folder" };
    private readonly MenuFlyoutItem _menuView = new() { Icon = new FontIcon { Glyph = "\uE774" } };
    private readonly MenuFlyoutSeparator _menuHistorySeparator = new();
    private readonly MenuFlyoutItem _menuShowFile = new() { Text = "Show in folder", Icon = new FontIcon { Glyph = "\uE838" } };
    private readonly MenuFlyoutItem _menuRemove = new() { Text = "Remove from history", Icon = new FontIcon { Glyph = "\uE74D" } };
    private (Photo Photo, PhotoService Service, HistoryEntry? Entry)? _menuTarget;

    public MainWindow()
    {
        InitializeComponent();
        AppTitleBar.Window = this;
        // The taskbar button and its thumbnail use the taskbar icon; Alt+Tab and the window's menu the title bar one.
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Nawa.ico");
        AppWindow.SetTaskbarIcon(icon);
        AppWindow.SetTitleBarIcon(icon);
        ApplyTheme(Settings.Theme);

        // Pages slide in, but leave at once so two are never on screen together. The viewer has no animation of its
        // own: its photo flies out of the tile instead.
        Motion.AnimateEntrance(BrowseView);
        Motion.AnimateEntrance(HistoryView);
        Motion.AnimateEntrance(SettingsView);
        Motion.AnimateEntrance(Message);

        BuildTileMenu();
        PreviewArea.ContextFlyout = _tileMenu;
        History.Changed += () =>
        {
            if (_page == Page.History) ShowHistoryEntries();
        };
    }

    private void Root_Loaded(object sender, RoutedEventArgs e)
    {
        var scale = Root.XamlRoot.RasterizationScale;
        AppWindow.Resize(new SizeInt32((int)(1180 * scale), (int)(780 * scale)));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(720 * scale); // room for the viewer's buttons
            presenter.PreferredMinimumHeight = (int)(480 * scale);
        }

        StyleTitle();
        ShuffleToggle.IsChecked = _shuffle = Settings.Shuffle;
        ShowSetTarget();
        ServicePicker.ItemsSource = PhotoService.All;
        ServicePicker.SelectedItem = PhotoService.All.FirstOrDefault(s => s.Name == Settings.Service) ?? _service;
    }

    /// <summary>
    /// Gives the title bar's "nawa" the title font and the wordmark's bold italic "w". The title bar only takes plain text for its title,
    /// and anything else put there sits apart from the icon, so the text it shows is styled once it's on screen.
    /// </summary>
    private void StyleTitle()
    {
        if (Descendants(AppTitleBar).OfType<TextBlock>().FirstOrDefault(t => t.Text == "nawa") is not { } title) return;
        title.FontFamily = (FontFamily)Application.Current.Resources["TitleFontFamily"];
        title.FontWeight = Microsoft.UI.Text.FontWeights.ExtraLight;
        title.Inlines.Clear();
        title.Inlines.Add(new Run { Text = "na" });
        title.Inlines.Add(new Run
        {
            Text = "w",
            FontFamily = (FontFamily)Application.Current.Resources["WordmarkFontFamily"],
            FontStyle = Windows.UI.Text.FontStyle.Italic,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
        });
        title.Inlines.Add(new Run { Text = "a" });
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    // Services and topics

    private void ServicePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ServicePicker.SelectedItem is not PhotoService service) return;
        Settings.Service = service.Name;
        UseService(service);
    }

    private void UseService(PhotoService service)
    {
        _service = service;
        if (Preview.Visibility == Visibility.Visible && _viewerSource is PhotoFeed) CloseViewer(); // its feed is going
        _feed = null;
        _topic = null;
        SetSearchText("");
        SearchBox.PlaceholderText = SearchFlyoutBox.PlaceholderText = service.SearchHint;

        _settingTopics = true;
        TopicFilter.Items.Clear();
        foreach (var topic in service.Topics)
            TopicFilter.Items.Add(new TokenItem { Content = topic.Name, Tag = topic.Value, Icon = Icons.Create(topic.Icon) });
        TopicFilter.SelectedIndex = 0;
        _settingTopics = false;
        UpdateSearchLayout();
        OpenTopic(service.Topics[0].Value);
    }

    private void TopicFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        MarkSelected(TopicFilter);
        // Nothing selected means a search is showing, or Ctrl+click unselected the token: either way, stay put.
        if (_settingTopics || TopicFilter.SelectedItem is not TokenItem { Tag: string topic }) return;
        SetSearchText("");
        OpenTopic(topic);
    }

    /// <summary>
    /// Tells screen readers which token is on. Tokens don't report being selected themselves, so their item
    /// status says it instead, and the change is announced.
    /// </summary>
    private static void MarkSelected(TokenView tokens)
    {
        foreach (var token in tokens.Items.OfType<TokenItem>())
            AutomationProperties.SetItemStatus(token, ReferenceEquals(token, tokens.SelectedItem) ? "Selected" : "");
        if (tokens.SelectedItem is TokenItem { Content: string name }
            && FrameworkElementAutomationPeer.FromElement(tokens) is { } peer)
            peer.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted,
                AutomationNotificationProcessing.ImportantMostRecent, $"{name} selected", "token-selected");
    }

    private void OpenTopic(string topic)
    {
        if (topic == _topic && _feed is { Count: > 0 }) return; // already showing, keep the scroll position
        _topic = topic;
        var service = _service;
        Show(page => service.GetTopicAsync(topic, page));
    }

    private void Search_Submitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var query = args.QueryText.Trim();
        if (query == "" || !_service.CanSearch) return;
        SetSearchText(query);
        SearchFlyout.Hide();
        ShowPage(Page.Browse);
        _settingTopics = true;
        TopicFilter.SelectedItem = null;
        _settingTopics = false;
        _topic = null;
        var service = _service;
        Show(page => service.SearchAsync(query, page));
    }

    // Search sits beside the topics while they both fit on one line, and becomes a button that opens it when not.

    private void BrowseHeader_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateSearchLayout();

    private void TopicFilter_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateSearchLayout();

    private void UpdateSearchLayout()
    {
        // The tokens' own widths, which stay the same however the row wraps them, so this can't flip back and forth.
        var tokens = TopicFilter.Items.OfType<TokenItem>().Sum(t => t.ActualWidth + t.Margin.Left + t.Margin.Right + 8);
        var room = BrowseHeader.ActualWidth - ServicePicker.ActualWidth - BrowseHeader.ColumnSpacing;
        var compact = room < tokens + SearchBox.Width + BrowseHeader.ColumnSpacing;
        SearchBox.Visibility = _service.CanSearch && !compact ? Visibility.Visible : Visibility.Collapsed;
        SearchButton.Visibility = _service.CanSearch && compact ? Visibility.Visible : Visibility.Collapsed;
        if (!compact) SearchFlyout.Hide();
    }

    private void SearchFlyout_Opened(object? sender, object e) => SearchFlyoutBox.Focus(FocusState.Programmatic);

    /// <summary>Keeps the search box and the one in the button's flyout the same, so switching between them loses nothing.</summary>
    private void SetSearchText(string text) => SearchBox.Text = SearchFlyoutBox.Text = text;

    // Pages

    private void HistoryButton_Click(object sender, RoutedEventArgs e) => ShowPage(Page.History);

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => ShowPage(Page.Settings);

    private void ShowPage(Page page)
    {
        if (Preview.Visibility == Visibility.Visible) CloseViewer();
        _page = page;
        BrowseView.Visibility = page == Page.Browse ? Visibility.Visible : Visibility.Collapsed;
        HistoryView.Visibility = page == Page.History ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = page == Page.Settings ? Visibility.Visible : Visibility.Collapsed;
        // No button for the page that's already open; back returns from it.
        HistoryButton.Visibility = page == Page.History ? Visibility.Collapsed : Visibility.Visible;
        SettingsButton.Visibility = page == Page.Settings ? Visibility.Collapsed : Visibility.Visible;
        Notifications.Clear();
        if (page == Page.History)
        {
            // Added once the page is on screen. Tokens added while it's hidden come out garbled for screen readers.
            if (HistoryFilter.Items.Count == 0)
            {
                foreach (var (name, tag, glyph) in HistoryFilters)
                    HistoryFilter.Items.Add(new TokenItem { Content = name, Tag = tag, Icon = new FontIcon { Glyph = glyph } });
                HistoryFilter.SelectedIndex = 0;
            }
            ShowHistoryEntries();
        }
        if (page == Page.Settings) LoadSettings();
        UpdateBackButton();
    }

    private void UpdateBackButton() =>
        AppTitleBar.IsBackButtonVisible = Preview.Visibility == Visibility.Visible || _page != Page.Browse;

    private async void AppTitleBar_BackButtonClick(object? sender, RoutedEventArgs e) => await GoBackAsync();

    private async void Escape_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await GoBackAsync();
    }

    private async Task GoBackAsync()
    {
        if (Preview.Visibility == Visibility.Visible) await ClosePhotoAsync();
        else if (_page != Page.Browse) ShowPage(Page.Browse);
    }

    /// <summary>Hides what's under the viewer while a single photo fills the window.</summary>
    private void SetFullView(bool on)
    {
        // The photo has no background of its own, so the grid must not show through. It stays laid out
        // to keep its scroll position.
        BrowseView.Opacity = HistoryView.Opacity = on ? 0 : 1;
        BrowseView.IsHitTestVisible = HistoryView.IsHitTestVisible = !on;
        UpdateBackButton();
    }

    /// <summary>Closes the viewer straight away, without the animation back to its tile.</summary>
    private void CloseViewer()
    {
        Preview.Visibility = Visibility.Collapsed;
        _viewerSource = null;
        SetFullView(false);
    }

    // Browsing

    private void Reload()
    {
        if (_source is not null) Show(_source);
    }

    private void Show(Func<int, Task<PhotoPage>> source)
    {
        _source = source;
        Message.Visibility = Visibility.Collapsed;
        if (_page == Page.Browse) Notifications.Clear();
        if (_feed is not null)
        {
            _feed.Changed -= Feed_Changed;
            _feed.CollectionChanged -= ViewerSource_Changed;
        }
        _feed = new PhotoFeed(source);
        _feed.Changed += Feed_Changed;
        _feed.CollectionChanged += ViewerSource_Changed;
        Loading.IsActive = true;
        PhotoGrid.ItemsSource = _feed;
    }

    private void Feed_Changed(PhotoFeed feed)
    {
        if (feed != _feed) return; // a feed that was replaced while it loaded
        Loading.IsActive = false;
        if (feed.Count == 0) ShowMessage(feed.Error ?? "No photos found.", feed.Error is null ? null : "Try again");
        else if (feed.Error is not null && _page == Page.Browse) Notify(feed.Error, InfoBarSeverity.Error);
    }

    private void Grid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var grid = (GridView)sender;
        if (grid.ItemsPanelRoot is not ItemsWrapGrid panel) return;
        var width = e.NewSize.Width - grid.Padding.Left - grid.Padding.Right;
        if (width <= 0) return;
        var columns = Math.Max(1, Math.Floor(width / MinTileWidth));
        panel.ItemWidth = Math.Floor(width / columns);
        panel.ItemHeight = Math.Floor(panel.ItemWidth * 0.66);
    }

    // Tiles

    private void Grid_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue) return;
        // On the container rather than the tile, so the menu key and Shift+F10 open it too.
        args.ItemContainer.ContextFlyout = _tileMenu;
        if (args.ItemContainer.ContentTemplateRoot is Grid tile) SetLoading(tile, true);
    }

    private void TileImage_Opened(object sender, RoutedEventArgs e)
    {
        var image = (Image)sender;
        if (image.Parent is not Grid tile) return; // the tile was removed while its image loaded
        SetLoading(tile, false);
        if (image.Source is BitmapImage { UriSource: { } uri } && _fadedTiles.Add(uri)) Motion.FadeIn(image);
    }

    // Thumbnails already shown once. Scrolling back to them, they appear at once instead of fading in again.
    private readonly HashSet<Uri> _fadedTiles = [];

    private void TileImage_Failed(object sender, ExceptionRoutedEventArgs e)
    {
        if (((Image)sender).Parent is Grid tile) SetLoading(tile, false);
    }

    private static void SetLoading(Grid tile, bool active)
    {
        if (tile.Children.OfType<Shimmer>().FirstOrDefault() is { } shimmer) shimmer.IsActive = active && Motion.Enabled;
        if (tile.Children.OfType<ProgressRing>().FirstOrDefault() is { } ring) ring.IsActive = active;
    }

    private void Tile_PointerEntered(object sender, PointerRoutedEventArgs e) => ZoomTile(sender, 1.06);

    private void Tile_PointerExited(object sender, PointerRoutedEventArgs e) => ZoomTile(sender, 1);

    private static void ZoomTile(object tile, double scale)
    {
        if (((Grid)tile).Children.OfType<Image>().FirstOrDefault() is { } image) Motion.Zoom(image, scale);
    }

    // Large photo

    private void Photo_Click(object sender, ItemClickEventArgs e)
    {
        if (Motion.Enabled) PhotoGrid.PrepareConnectedAnimation(OpenAnimation, e.ClickedItem, "TileImage");
        if (_feed is not null) OpenViewer(_feed, e.ClickedItem);
    }

    private void OpenViewer(IList source, object clicked)
    {
        Notifications.Clear();
        _viewerSource = source;
        _viewerService = _service;
        var item = ToViewerItem(clicked);
        FillViewer(InViewerOrder(source.Cast<object>().Select(ToViewerItem), item), item);
        Preview.Visibility = Visibility.Visible;
        SetFullView(true);
        Motion.FadeIn(Pager);
        Motion.FadeIn(ViewerBar);
        ShowCurrent();
        SetButton.Focus(FocusState.Programmatic);
    }

    private ViewerItem ToViewerItem(object item) => item is HistoryEntry entry
        ? new ViewerItem(entry.Photo, ServiceFor(entry), entry)
        : new ViewerItem((Photo)item, AllSources.OwnerOf((Photo)item) ?? _viewerService, item);

    /// <summary>The photos in order, or shuffled with the current one first.</summary>
    private List<ViewerItem> InViewerOrder(IEnumerable<ViewerItem> items, ViewerItem current)
    {
        // Matched by grid item, since the viewer items are made afresh.
        var list = items.Select(i => i.Source == current.Source ? current : i).ToList();
        if (!_shuffle) return list;
        list.Remove(current);
        var rest = list.ToArray();
        Random.Shared.Shuffle(rest);
        return [current, .. rest];
    }

    private void FillViewer(List<ViewerItem> items, ViewerItem current)
    {
        _settingViewer = true;
        _viewerItems = new ObservableCollection<ViewerItem>(items);
        Flip.ItemsSource = _viewerItems;
        Flip.SelectedItem = current;
        _settingViewer = false;
    }

    private void Flip_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_settingViewer) ShowCurrent();
    }

    /// <summary>Shows the details of the FlipView's photo and moves the pager to it.</summary>
    private void ShowCurrent()
    {
        if (Flip.SelectedItem is not ViewerItem item) return;
        ShowPhoto(item.Photo, item.Service);
        UpdatePager();
        // Near the end of a feed, fetch more so the viewer can go on.
        if (Flip.SelectedIndex >= _viewerItems.Count - 3 && _viewerSource is PhotoFeed { HasMoreItems: true } feed)
            _ = feed.LoadMoreItemsAsync(30);
    }

    private void UpdatePager()
    {
        _settingViewer = true;
        Pager.NumberOfPages = _viewerItems.Count;
        Pager.SelectedPageIndex = Math.Max(0, Flip.SelectedIndex);
        Pager.Visibility = _viewerItems.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _settingViewer = false;
    }

    private void Pager_SelectedIndexChanged(PipsPager sender, PipsPagerSelectedIndexChangedEventArgs args)
    {
        if (!_settingViewer && sender.SelectedPageIndex != Flip.SelectedIndex) Flip.SelectedIndex = sender.SelectedPageIndex;
    }

    // The FlipView handles the arrows itself when it has focus. This covers the rest of the window, like after
    // using the title bar; controls that use arrows themselves, like the service picker, handle them first.
    private void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Left or VirtualKey.Right) || Preview.Visibility != Visibility.Visible) return;
        e.Handled = true;
        var index = Flip.SelectedIndex + (e.Key == VirtualKey.Right ? 1 : -1);
        if (index >= 0 && index < _viewerItems.Count) Flip.SelectedIndex = index;
    }

    // New photos join the viewer as the feed loads them: at the end, or anywhere still to come when shuffling.
    private void ViewerSource_Changed(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (sender != _viewerSource || e.Action != NotifyCollectionChangedAction.Add || e.NewItems is null) return;
        foreach (var item in e.NewItems)
        {
            var page = ToViewerItem(item!);
            if (_shuffle) _viewerItems.Insert(Random.Shared.Next(Flip.SelectedIndex + 1, _viewerItems.Count + 1), page);
            else _viewerItems.Add(page);
        }
        UpdatePager();
    }

    private void ShuffleToggle_Click(object sender, RoutedEventArgs e) => SetShuffle(ShuffleToggle.IsChecked == true);

    /// <summary>From the title bar or settings, which are kept in step.</summary>
    private void SetShuffle(bool on)
    {
        Settings.Shuffle = _shuffle = on;
        ShuffleToggle.IsChecked = on;
        if (ShuffleSwitch.IsOn != on)
        {
            _loadingSettings = true;
            ShuffleSwitch.IsOn = on;
            _loadingSettings = false;
        }
        if (Preview.Visibility != Visibility.Visible || _viewerSource is null || Flip.SelectedItem is not ViewerItem current) return;
        FillViewer(InViewerOrder(_viewerItems, current), current);
        UpdatePager();
    }

    /// <summary>Fills in the details and buttons below the viewer for its current photo.</summary>
    private void ShowPhoto(Photo photo, PhotoService service)
    {
        _photo = photo;
        _photoService = service;
        if (Settings.RememberViewed) History.Add(HistoryAction.Viewed, service, photo, null);
        FillSizeMenus(SaveAsMenu, SaveSizeMenu, photo, service);
        PreviewBy.Text = photo.Credit is null ? "" : "By";
        PhotographerName.Text = photo.Credit ?? "";
        PhotographerLink.NavigateUri = new Uri(photo.CreditUrl ?? photo.PageUrl);
        PreviewOn.Text = photo.Credit is null ? "From" : "on";
        ServiceName.Text = service.Name;
        PhotoLink.NavigateUri = new Uri(photo.PageUrl);
        PreviewDetails.Text = $"{photo.Width} × {photo.Height}  ·  "
            + (photo.License is null ? "" : $"{photo.License}  ·  ") + photo.Title;
    }

    // Each FlipView page loads its own photo: a shimmer, then the tile's small image enlarged, then the real one.
    // Pages are reused as the FlipView moves, so each new photo starts over.

    private void ViewerPage_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        var page = (Grid)sender;
        if (page.FindName("FullImage") is Image full) full.Opacity = 0;
        SetPageLoading(page, true);
    }

    // Unlike a tile's, a page's photo doesn't cover all of it, so the shimmer is hidden rather than only stopped.
    private static void SetPageLoading(Grid page, bool active)
    {
        if (page.Children.OfType<Shimmer>().FirstOrDefault() is { } shimmer)
            shimmer.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        SetLoading(page, active);
    }

    private void ViewerThumb_Opened(object sender, RoutedEventArgs e)
    {
        var thumb = (Image)sender;
        if (thumb.Parent is not Grid page || page.FindName("FullImage") is Image { Opacity: 1 }) return; // the real one got here first
        if (page.Children.OfType<Shimmer>().FirstOrDefault() is { } shimmer)
        {
            shimmer.IsActive = false;
            shimmer.Visibility = Visibility.Collapsed;
        }
        Reveal(thumb);
    }

    private async void ViewerImage_Opened(object sender, RoutedEventArgs e)
    {
        var image = (Image)sender;
        var item = image.DataContext;
        await _opening; // the thumbnail is still flying out of its tile: let it land first
        if (image.DataContext != item) return; // the page moved on to another photo meanwhile
        if (image.Parent is Grid page) SetPageLoading(page, false);
        Reveal(image);
    }

    private Task _opening = Task.CompletedTask;

    private void ViewerImage_Failed(object sender, ExceptionRoutedEventArgs e)
    {
        var image = (Image)sender;
        if (image.Parent is Grid page) SetPageLoading(page, false);
        if (image.DataContext != Flip.SelectedItem) return;
        ConnectedAnimationService.GetForCurrentView().GetAnimation(OpenAnimation)?.Cancel();
        Notify("Couldn't load the photo.", InfoBarSeverity.Error);
    }

    /// <summary>The photo just opened grows out of its tile; the others, and any without one, fade in.</summary>
    private void Reveal(Image image)
    {
        image.Opacity = 1;
        var open = image.DataContext == Flip.SelectedItem
            ? ConnectedAnimationService.GetForCurrentView().GetAnimation(OpenAnimation) : null;
        if (open is not null && open.TryStart(image))
        {
            var landed = new TaskCompletionSource();
            open.Completed += (_, _) => landed.TrySetResult();
            _opening = landed.Task;
            return;
        }
        Motion.FadeIn(image);
    }

    private async Task ClosePhotoAsync()
    {
        if (Flip.SelectedItem is not ViewerItem item) return;
        // Back to the tile the photo came from. A history tile can have been replaced meanwhile by doing it again.
        var history = _page == Page.History;
        ListViewBase grid = history ? HistoryGrid : PhotoGrid;
        object? tile = history ? HistoryGrid.Items.OfType<HistoryEntry>().FirstOrDefault(e => e.Photo == item.Photo) : item.Source;
        var image = (Flip.ContainerFromItem(item) as FlipViewItem)?.ContentTemplateRoot is Grid page
            && page.FindName("FullImage") is Image { Opacity: 1 } full ? full : null;
        var close = Motion.Enabled && image is not null && tile is not null
            ? ConnectedAnimationService.GetForCurrentView().PrepareToAnimate(CloseAnimation, image) : null;
        Notifications.Clear();
        CloseViewer();
        if (tile is null) return;
        grid.ScrollIntoView(tile);
        grid.UpdateLayout();
        (grid.ContainerFromItem(tile) as Control)?.Focus(FocusState.Programmatic);
        if (close is null) return;
        close.Configuration = new DirectConnectedAnimationConfiguration();
        await grid.TryStartConnectedAnimationAsync(close, tile, "TileImage");
    }

    private static string AppImages => Path.Combine(Settings.Folder, "Wallpapers");

    private async void Set_Click(SplitButton sender, SplitButtonClickEventArgs args)
    {
        if (_photo is { } photo) await SetAsync(Settings.SetTarget, photo, _photoService);
    }

    private async void SetTarget_Click(object sender, RoutedEventArgs e)
    {
        if (_photo is { } photo && sender is MenuFlyoutItem { Tag: string target }) await SetAsync(target, photo, _photoService);
    }

    private Task SetAsync(string target, Photo photo, PhotoService service) => target switch
    {
        "lock" => SetLockScreenAsync(photo, service),
        "both" => SetBothAsync(photo, service),
        _ => SetDesktopAsync(photo, service),
    };

    /// <summary>The button's label says what it'll set.</summary>
    private void ShowSetTarget() => SetButton.Content = Settings.SetTarget switch
    {
        "lock" => "Set as lock screen",
        "both" => "Set desktop and lock screen",
        _ => "Set as wallpaper",
    };

    private async void Save_Click(SplitButton sender, SplitButtonClickEventArgs args)
    {
        if (_photo is { } photo) await SaveAsync(photo, _photoService, DefaultSize(photo));
    }

    /// <summary>The size the Save button saves, as picked in settings.</summary>
    private static SaveSize DefaultSize(Photo photo) => Settings.SaveOriginal ? SavedImage.SizesFor(photo)[0] : SavedImage.Default;

    /// <summary>Fills a "Save as" and a "Save to folder" menu with the sizes the photo comes in.</summary>
    private void FillSizeMenus(MenuFlyoutSubItem saveAsMenu, MenuFlyoutSubItem saveToMenu, Photo photo, PhotoService service)
    {
        saveAsMenu.Items.Clear();
        saveToMenu.Items.Clear();
        foreach (var size in SavedImage.SizesFor(photo))
        {
            var saveAs = new MenuFlyoutItem { Text = size.Name };
            saveAs.Click += async (_, _) => await SaveAsAsync(photo, service, size);
            saveAsMenu.Items.Add(saveAs);

            var save = new MenuFlyoutItem { Text = size.Name };
            save.Click += async (_, _) => await SaveAsync(photo, service, size);
            saveToMenu.Items.Add(save);
        }
    }

    private Task SetDesktopAsync(Photo photo, PhotoService service) => RunAsync(async () =>
    {
        var path = await service.DownloadToAsync(photo, AppImages);
        Wallpaper.SetDesktop(path);
        History.Add(HistoryAction.Desktop, service, photo, path);
        return "Wallpaper set.";
    });

    private Task SetLockScreenAsync(Photo photo, PhotoService service) => RunAsync(async () =>
    {
        var path = await service.DownloadToAsync(photo, AppImages);
        await Wallpaper.SetLockScreenAsync(path);
        History.Add(HistoryAction.LockScreen, service, photo, path);
        return "Lock screen set.";
    });

    // Downloaded once for both.
    private Task SetBothAsync(Photo photo, PhotoService service) => RunAsync(async () =>
    {
        var path = await service.DownloadToAsync(photo, AppImages);
        Wallpaper.SetDesktop(path);
        await Wallpaper.SetLockScreenAsync(path);
        History.Add(HistoryAction.Desktop, service, photo, path);
        History.Add(HistoryAction.LockScreen, service, photo, path);
        return "Wallpaper and lock screen set.";
    });

    private Task SaveAsync(Photo photo, PhotoService service, SaveSize size) => RunAsync(async () =>
    {
        var download = await service.DownloadAsync(photo, size.IsOriginal);
        var name = SavedImage.NameFor(photo, service, size);
        var path = await SavedImage.SaveToFolderAsync(Settings.SaveFolder, name, download, size);
        History.Add(HistoryAction.Saved, service, photo, path);
        return $"Saved to {path}";
    });

    private async Task SaveAsAsync(Photo photo, PhotoService service, SaveSize size)
    {
        var picker = new FileSavePicker(AppWindow.Id)
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            SuggestedFileName = SavedImage.NameFor(photo, service, size),
            DefaultFileExtension = ".jpg",
        };
        picker.FileTypeChoices.Add("JPEG image", [".jpg"]);
        picker.FileTypeChoices.Add("PNG image", [".png"]);
        if (await picker.PickSaveFileAsync() is not { Path: var path }) return;

        await RunAsync(async () =>
        {
            await SavedImage.SaveAsAsync(path, await service.DownloadAsync(photo, size.IsOriginal), size);
            History.Add(HistoryAction.Saved, service, photo, path);
            return $"Saved to {path}";
        });
    }

    private async Task RunAsync(Func<Task<string>> action)
    {
        SetButton.IsEnabled = SaveButton.IsEnabled = false;
        Notify("Downloading…", InfoBarSeverity.Informational);
        try
        {
            Notify(await action(), InfoBarSeverity.Success);
        }
        catch (Exception e)
        {
            Notify(PhotoService.Describe(e), InfoBarSeverity.Error);
        }
        finally
        {
            SetButton.IsEnabled = SaveButton.IsEnabled = true;
        }
    }

    // Right-click menu

    private void BuildTileMenu()
    {
        MenuFlyoutItem Item(string text, string glyph, Func<Photo, PhotoService, Task> action)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += async (_, _) =>
            {
                if (_menuTarget is { } target) await action(target.Photo, target.Service);
            };
            return item;
        }

        _menuView.Click += async (_, _) =>
        {
            if (_menuTarget is { } target) await Launcher.LaunchUriAsync(new Uri(target.Photo.PageUrl));
        };
        _menuShowFile.Click += (_, _) =>
        {
            if (_menuTarget?.Entry?.Path is { } path && File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
        };
        _menuRemove.Click += (_, _) =>
        {
            if (_menuTarget?.Entry is { } entry) History.Remove(entry);
        };

        foreach (var item in new MenuFlyoutItemBase[]
        {
            Item("Set as wallpaper", "\uE7F4", SetDesktopAsync),
            Item("Set as lock screen", "\uE72E", SetLockScreenAsync),
            Item("Set as desktop and lock screen", "\uE8A9", SetBothAsync),
            new MenuFlyoutSeparator(),
            Item("Save", "\uE74E", (photo, service) => SaveAsync(photo, service, DefaultSize(photo))),
            _menuSaveAs,
            _menuSaveTo,
            new MenuFlyoutSeparator(),
            _menuView,
            _menuHistorySeparator,
            _menuShowFile,
            _menuRemove,
        })
            _tileMenu.Items.Add(item);
        _tileMenu.Opening += TileMenu_Opening;
    }

    private void TileMenu_Opening(object? sender, object e)
    {
        HistoryEntry? entry = null;
        if (_tileMenu.Target == PreviewArea)
            _menuTarget = _photo is { } shown ? (shown, _photoService, null) : null;
        else
        {
            var container = _tileMenu.Target as SelectorItem;
            var item = container is null ? null : (ItemsControl.ItemsControlFromItemContainer(container) as ListViewBase)?.ItemFromContainer(container);
            entry = item as HistoryEntry;
            _menuTarget = (entry?.Photo ?? item as Photo) is { } photo ? (photo, entry is null ? AllSources.OwnerOf(photo) ?? _service : ServiceFor(entry), entry) : null;
        }
        foreach (var menuItem in _tileMenu.Items) menuItem.IsEnabled = _menuTarget is not null;
        if (_menuTarget is not { } target) return;

        FillSizeMenus(_menuSaveAs, _menuSaveTo, target.Photo, target.Service);
        _menuView.Text = $"View on {target.Service.Name}";
        _menuHistorySeparator.Visibility = _menuShowFile.Visibility = _menuRemove.Visibility =
            entry is null ? Visibility.Collapsed : Visibility.Visible;
        _menuShowFile.IsEnabled = entry?.Path is { } path && File.Exists(path);
    }

    // History

    private static PhotoService ServiceFor(HistoryEntry entry) =>
        PhotoService.All.FirstOrDefault(s => s.Name == entry.Service) ?? PhotoService.All.First(s => s is Unsplash);

    private static readonly (string Name, string Tag, string Glyph)[] HistoryFilters =
    [
        ("All", "All", "\uE71D"),
        ("Viewed", nameof(HistoryAction.Viewed), "\uE890"),
        ("Saved", nameof(HistoryAction.Saved), "\uE74E"),
        ("Desktop", nameof(HistoryAction.Desktop), "\uE7F4"),
        ("Lock screen", nameof(HistoryAction.LockScreen), "\uE72E"),
    ];

    private void ShowHistoryEntries()
    {
        // "All", or one kind of action. The "All" token's tag isn't an action.
        HistoryAction? kind = HistoryFilter.SelectedItem is TokenItem { Tag: string tag }
            && Enum.TryParse<HistoryAction>(tag, out var action) ? action : null;
        var entries = History.Entries.Where(e => kind is null || e.Action == kind).ToList();
        HistoryGrid.ItemsSource = entries;
        ClearHistoryButton.IsEnabled = History.Entries.Count > 0;
        HistoryEmpty.Text = History.Entries.Count == 0
            ? "Photos you open, save, or set as your wallpaper or lock screen show up here."
            : "Nothing here yet.";
        HistoryEmpty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HistoryFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        MarkSelected(HistoryFilter);
        // A token can be unselected with Ctrl+click, which would leave none: go back to "All".
        if (HistoryFilter.SelectedItem is null)
        {
            HistoryFilter.SelectedIndex = 0;
            return; // that selection runs this again
        }
        ShowHistoryEntries();
    }

    private void History_Click(object sender, ItemClickEventArgs e)
    {
        if (Motion.Enabled) HistoryGrid.PrepareConnectedAnimation(OpenAnimation, e.ClickedItem, "TileImage");
        OpenViewer((IList)HistoryGrid.ItemsSource, e.ClickedItem);
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        ClearHistoryFlyout.Hide();
        SettingsClearHistoryFlyout.Hide();
        History.Clear();
        SettingsClearHistoryButton.IsEnabled = false;
        if (_page == Page.Settings) Notify("History cleared.", InfoBarSeverity.Success);
    }

    // Settings

    private void LoadSettings()
    {
        _loadingSettings = true;
        SelectTag(ThemePicker, Settings.Theme);
        SelectTag(FitPicker, Settings.WallpaperFit);
        SelectTag(SetTargetPicker, Settings.SetTarget);
        SelectTag(SaveSizePicker, Settings.SaveOriginal ? "original" : "default");
        ShuffleSwitch.IsOn = _shuffle;
        RememberViewedSwitch.IsOn = Settings.RememberViewed;
        AccessKeyBox.Password = Settings.AccessKey;
        SettingsClearHistoryButton.IsEnabled = History.Entries.Count > 0;
        AboutCard.Description = $"Version {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";
        ShowSaveFolder();
        _loadingSettings = false;
    }

    private static void SelectTag(ComboBox box, string tag) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag) ?? box.Items[0];

    private static string? TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;

    private void ApplyTheme(string theme) => Root.RequestedTheme = theme switch
    {
        "light" => ElementTheme.Light,
        "dark" => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    private void ThemePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || TagOf(ThemePicker) is not { } theme) return;
        Settings.Theme = theme;
        ApplyTheme(theme);
    }

    private void FitPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingSettings && TagOf(FitPicker) is { } fit) Settings.WallpaperFit = fit;
    }

    private void SetTargetPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || TagOf(SetTargetPicker) is not { } target) return;
        Settings.SetTarget = target;
        ShowSetTarget();
    }

    private void SaveSizePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loadingSettings && TagOf(SaveSizePicker) is { } size) Settings.SaveOriginal = size == "original";
    }

    private void ShuffleSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loadingSettings) SetShuffle(ShuffleSwitch.IsOn);
    }

    private void RememberViewedSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loadingSettings) Settings.RememberViewed = RememberViewedSwitch.IsOn;
    }

    private void ShowSaveFolder()
    {
        SaveFolderCard.Description = Settings.SaveFolder;
        ResetSaveFolderButton.IsEnabled = Settings.SaveFolder != Settings.DefaultSaveFolder;
    }

    private void OpenSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        var folder = Directory.CreateDirectory(Settings.SaveFolder).FullName;
        Process.Start("explorer.exe", $"\"{folder}\"");
    }

    private async void ChangeSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker(AppWindow.Id) { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        if (await picker.PickSingleFolderAsync() is not { Path: var path }) return;
        Settings.SaveFolder = path;
        ShowSaveFolder();
    }

    private void ResetSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        Settings.SaveFolder = Settings.DefaultSaveFolder;
        ShowSaveFolder();
    }

    private void SaveAccessKey_Click(object sender, RoutedEventArgs e)
    {
        Settings.AccessKey = AccessKeyBox.Password;
        Notify(Settings.AccessKey == "" ? "Access key removed." : "Access key saved.", InfoBarSeverity.Success);
        if (_service is Unsplash) UseService(_service); // reload with or without the key
    }

    private void Notices_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt"))
        {
            UseShellExecute = true,
        });

    // Messages

    private void Notify(string text, InfoBarSeverity severity)
    {
        Notifications.Clear();
        Notifications.Show(new Notification
        {
            Message = text,
            Severity = severity,
            Duration = severity == InfoBarSeverity.Success ? TimeSpan.FromSeconds(5) : null,
        });
    }

    private void ShowMessage(string text, string? button)
    {
        MessageText.Text = text;
        MessageButton.Content = button;
        MessageButton.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
        Message.Visibility = Visibility.Visible;
    }

    private void MessageButton_Click(object sender, RoutedEventArgs e)
    {
        Reload();
    }
}
