using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Pylon;

/// <summary>A list row in the library panel.</summary>
public class Row : INotifyPropertyChanged
{
    public bool IsHeader { get; init; }
    public string Title { get; set; } = "";
    public string? Glyph { get; init; }        // icon rows: folders, playlists, actions
    public string? GlyphTint { get; init; }
    public string? Path { get; init; }         // media rows: thumbnail + progress
    public string? Image { get; init; }        // custom cover (playlists)
    public double Progress { get; set; }
    public bool Dim { get; set; }
    public bool Active { get; set; }
    public bool Sortable { get; init; } = true; // actions ("Add") and fixed entries stay on top
    public bool IsAction { get; init; }
    public int QueuePos { get; init; } = -1; // Now Playing rows: drag to reorder
    public Action? Click { get; init; }
    public Func<IEnumerable<object>>? Menu { get; init; }

    public bool IsMedia => Path != null;
    public bool HasThumbBox => Path != null || Image != null;
    public bool ShowChevron => IsHeader && Click != null;
    public double ProgressWidth => 32 * Progress;
    public string? Tip => Path;
    public string? Placeholder { get; init; }
    public string PlaceholderGlyph => Placeholder ?? (Path == null ? "playlist" : Library.IsAudio(Path) ? "music-note" : "film-strip");

    ImageSource? _thumb;
    bool _thumbRequested;
    public ImageSource? Thumb { get => _thumb; private set { _thumb = value; PropertyChanged?.Invoke(this, new(nameof(Thumb))); } }

    static readonly SemaphoreSlim ImageGate = new(6);

    public async void RequestThumb()
    {
        if (_thumbRequested || !HasThumbBox) return;
        _thumbRequested = true;
        if (Image == null) { Thumb = await Library.ThumbnailAsync(Path!); return; }
        if (Image.Length == 0) return;
        await ImageGate.WaitAsync(); // a radio page asked for 200 web icons at once, each blocking a pool thread
        try { Thumb = await Task.Run(() => Library.LoadImage(Image)); }
        finally { ImageGate.Release(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Left sidebar: icon rail + browsable library (Home, Videos, Music, Network, Playlists, History, queue).</summary>
public partial class LibraryPanel : UserControl
{
    public enum Section { Home, Videos, Music, Network, Playlists, History, Queue }

    record Crumb(string Title, Func<Page>? Go);
    record Page(Section Section, Crumb[] Crumbs, Func<List<Row>> Build, string? Folder = null, Func<IEnumerable<object>>? More = null, bool Sortable = false, Playlist? List = null);

    // regular glyph, filled glyph when active (spelled out so tools/sync-icons.py finds both)
    static readonly (Section Section, string Glyph, string Active, string Tip)[] RailItems =
    [
        (Section.Home, "house", "house-fill", "Home"),
        (Section.Videos, "monitor-play", "monitor-play-fill", "Videos"),
        (Section.Music, "music-notes", "music-notes-fill", "Music"),
        (Section.Network, "broadcast", "broadcast-fill", "Network"),
        (Section.Playlists, "playlist", "playlist-fill", "Playlists"),
        (Section.History, "clock-counter-clockwise", "clock-counter-clockwise-fill", "History"),
    ];

    readonly List<Page> _nav = [];
    int _pos = -1;
    bool _descending;
    MainWindow Player => (MainWindow)Window.GetWindow(this)!;

    public LibraryPanel()
    {
        InitializeComponent();
        foreach (var (section, glyph, _, tip) in RailItems)
        {
            var b = new ToggleButton { Style = (Style)FindResource("IconButton"), Tag = glyph, ToolTip = L.T(tip), Width = 30, Margin = new Thickness(0, 0, 0, 14), DataContext = section };
            b.Click += (_, _) => Show(section);
            Rail.Children.Add(b);
        }
        var add = new Button { Style = (Style)FindResource("IconButton"), Tag = "plus", ToolTip = L.T("Open media"), Width = 30 };
        add.Click += (_, _) => Player.ShowOpenMenu(add);
        Rail.Children.Add(add);
        RenderPins();
        Library.Changed += () => { _groupVersion++; _groupLoading.Clear();if (!Library.Data.Pinned.SequenceEqual(_pinsShown)) RenderPins(); if (IsVisible) Render(); };
        Library.FoldersScanned += () => Dispatcher.BeginInvoke(() => { if (IsVisible && _pos >= 0 && _nav[_pos].Folder != null) Render(); });
        IsVisibleChanged += (_, _) => { if (IsVisible) { RenderPins(); Render(); } }; // the library may load after this panel is built
    }

    List<string> _pinsShown = [];

    /// <summary>Pinned folders as rail buttons between the sections and "+".</summary>
    void RenderPins()
    {
        foreach (var old in Rail.Children.OfType<FrameworkElement>().Where(c => c.Tag is "pin" || c.DataContext is string).ToList()) Rail.Children.Remove(old);
        var at = Rail.Children.Count - 1; // before "+"
        _pinsShown = [.. Library.Data.Pinned]; // every library change used to check each pin on disk (a pinned drive gone offline hung the window)
        var pins = Library.Data.Pinned.Where(Directory.Exists).ToList();
        if (pins.Count == 0) return;
        var line = new Border { Height = 1, Width = 22, Margin = new Thickness(0, 0, 0, 14), Tag = "pin" };
        line.SetResourceReference(Border.BackgroundProperty, "DividerDim");
        Rail.Children.Insert(at++, line);
        for (var k = 0; k < pins.Count; k++)
        {
            var dir = pins[k];
            var name = Library.DisplayName(dir);
            // a tile with the folder's first letter in its own color, so pins tell apart at a glance
            var hue = (uint)name.ToLowerInvariant().Aggregate(17, (h, c) => h * 31 + c) % 360;
            var tile = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(FromHue(hue)),
                Child = new TextBlock { Text = name[..1].ToUpperInvariant(), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            var b = new Button { Content = tile, ToolTip = name, Width = 30, Height = 30, Margin = new Thickness(0, 0, 0, 14), DataContext = dir,
                                 Cursor = Cursors.Hand, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Template = PlainButton };
            b.Click += (_, _) => ShowFolder(dir);
            var index = k;
            b.MouseRightButtonUp += (_, e) =>
            {
                var up = Item("Move up", "arrow-up", () => SwapPins(dir, pins[index - 1]));
                var down = Item("Move down", "arrow-down", () => SwapPins(dir, pins[index + 1]));
                up.IsEnabled = index > 0;
                down.IsEnabled = index < pins.Count - 1;
                ShowMenu(b, [Item("Open", "folder-open", () => ShowFolder(dir)), Item("Play all", "play", () => PlayFolder(dir)),
                             Item("Show in Explorer", "arrow-square-out", () => Reveal(dir)), new Separator(),
                             up, down, PinItem(dir)], PlacementMode.Right);
                e.Handled = true;
            };
            Rail.Children.Insert(at++, b);
        }
    }

    static readonly ControlTemplate PlainButton = new(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };

    static Color FromHue(double h)
    {
        // soft, readable under white text: saturation 45 %, lightness 42 %
        double c = (1 - Math.Abs(2 * 0.42 - 1)) * 0.45, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = 0.42 - c / 2;
        var (r, g, b) = h < 60 ? (c, x, 0d) : h < 120 ? (x, c, 0d) : h < 180 ? (0d, c, x) : h < 240 ? (0d, x, c) : h < 300 ? (x, 0d, c) : (c, 0d, x);
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    static void SwapPins(string a, string b)
    {
        var pins = Library.Data.Pinned;
        int i = pins.IndexOf(a), j = pins.IndexOf(b);
        if (i < 0 || j < 0) return;
        (pins[i], pins[j]) = (b, a);
        Library.Touch();
    }

    static MenuItem PinItem(string dir)
    {
        var pinned = Library.Data.Pinned.Contains(dir, StringComparer.OrdinalIgnoreCase);
        return Item(pinned ? "Unpin from sidebar" : "Pin to sidebar", "push-pin", () =>
        {
            if (pinned) Library.Data.Pinned.RemoveAll(p => string.Equals(p, dir, StringComparison.OrdinalIgnoreCase));
            else Library.Data.Pinned.Add(dir);
            Library.Touch();
        });
    }

    // ───────── navigation ─────────

    public void Show(Section s) => Navigate(s switch
    {
        Section.Videos => Videos(),
        Section.Music => Music(),
        Section.Network => Network(),
        Section.Playlists => Playlists(),
        Section.History => History(),
        Section.Queue => Queue(),
        _ => Home(),
    });

    /// <summary>Opens a folder page, rooted at the library folder that contains it (or the folder itself).</summary>
    public void ShowFolder(string dir)
    {
        var root = Library.Data.VideoFolders.Concat(Library.Data.MusicFolders)
            .FirstOrDefault(r => (dir.TrimEnd('\\') + '\\').StartsWith(r.TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase)) ?? dir;
        var isMusic = Library.Data.MusicFolders.Contains(root, StringComparer.OrdinalIgnoreCase);
        Navigate(Folder(dir, root, isMusic ? Section.Music : Section.Videos));
    }

    public Section Current => _pos >= 0 ? _nav[_pos].Section : Section.Home;

    void Navigate(Page p)
    {
        _nav.RemoveRange(_pos + 1, _nav.Count - _pos - 1);
        _nav.Add(p);
        _pos = _nav.Count - 1;
        CloseSearch();
        Render();
        Slide(1);
        Navigated?.Invoke();
    }

    public event Action? Navigated;

    void Back_Click(object sender, RoutedEventArgs e) { if (_pos > 0) { _pos--; Render(); Slide(-1); Navigated?.Invoke(); } }
    void Forward_Click(object sender, RoutedEventArgs e) { if (_pos < _nav.Count - 1) { _pos++; Render(); Slide(1); Navigated?.Invoke(); } }

    /// <summary>New pages come in from the side they live on: deeper from the right, back from the left.</summary>
    void Slide(int direction)
    {
        if (IsVisible && Motion.ByPointer) Motion.Pop(List, scale: 1, dx: 28 * direction, spring: Spring.Smooth);
    }

    public void Render() => Render(reuse: false);

    public void RenderPlayback()
    {
        if (_pos < 0 || _builtRows == null || !ReferenceEquals(_builtPage, _nav[_pos])) { Render(); return; }
        foreach (var r in _builtRows)
        {
            if (r.Path == null || r.QueuePos >= 0) continue;
            var h = Library.HistoryOf(r.Path);
            r.Title = Library.TitleOf(r.Path);
            r.Active = string.Equals(r.Path, Player.CurrentPath, StringComparison.OrdinalIgnoreCase);
            r.Dim = h != null && !r.Active;
            r.Progress = h?.Progress ?? 0;
        }
        Render(reuse: true);
        if (_builtPage!.Folder == null)
        {
            _rebuild ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.ApplicationIdle, (_, _) => { _rebuild!.Stop(); Render(); }, Dispatcher);
            _rebuild.Stop();
            _rebuild.Start();
        }
    }

    DispatcherTimer? _rebuild;
    Page? _builtPage;
    List<Row>? _builtRows;

    /// <summary><paramref name="reuse"/>: the page's rows as last built (typing in the search only filters them; building
    /// a page can list folders and check every file on disk).</summary>
    void Render(bool reuse)
    {
        if (!IsVisible) return; // re-rendered by IsVisibleChanged when shown
        if (_pos < 0) { Navigate(Home()); return; }
        var page = _nav[_pos];
        var buildClock = Stopwatch.StartNew();
        var rows = reuse && ReferenceEquals(_builtPage, page) && _builtRows != null ? _builtRows : page.Build();
        if (!reuse) Perf.Mark($"library build {page.Section} {buildClock.ElapsedMilliseconds} ms");
        (_builtPage, _builtRows) = (page, rows);

        var q = SearchBox.Text.Trim();
        if (q.Length > 0) rows = rows.Where(r => !r.IsHeader && r.Sortable && r.Title.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        var web = WebRows(q);
        if (page.Sortable)
        {
            var fixedRows = rows.Where(r => !r.Sortable);
            var sorted = rows.Where(r => r.Sortable);
            // folders before files, then by name
            sorted = _descending
                ? sorted.OrderBy(r => r.IsMedia).ThenByDescending(r => r.Title, StringComparer.CurrentCultureIgnoreCase)
                : sorted.OrderBy(r => r.IsMedia).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase);
            rows = fixedRows.Concat(sorted).ToList();
        }
        if (web.Count > 0) rows = [.. rows, .. web];
        List.ItemsSource = rows;

        var count = rows.Count(r => !r.IsHeader && r.Sortable);
        CountText.Text = count > 0 || !rows.Any(r => !r.Sortable && !r.IsAction) ? L.Items(count) : "";
        SortBtn.IsEnabled = page.Sortable;
        BackBtn.IsEnabled = _pos > 0;
        ForwardBtn.IsEnabled = _pos < _nav.Count - 1;
        PopoutBtn.Visibility = page.Folder != null ? Visibility.Visible : Visibility.Collapsed;
        MoreBtn.Visibility = page.More != null ? Visibility.Visible : Visibility.Collapsed;
        SortBtn.Tag = _descending ? "sort-descending" : "sort-ascending";

        // breadcrumbs: "… ▶ Parent ▶ Current" (last three)
        Crumbs.Children.Clear();
        var crumbs = page.Crumbs.TakeLast(3).ToList();
        if (page.Crumbs.Length > 3) AddCrumb(new Crumb("…", page.Crumbs[^4].Go), true);
        for (int i = 0; i < crumbs.Count; i++) AddCrumb(crumbs[i], i < crumbs.Count - 1);

        // active rail item: filled glyph, accent tint (IconButton's IsChecked trigger)
        foreach (var b in Rail.Children.OfType<ToggleButton>())
        {
            var (section, glyph, activeGlyph, _) = RailItems.First(r => Equals(r.Section, b.DataContext));
            b.IsChecked = section == page.Section;
            b.Tag = b.IsChecked == true ? activeGlyph : glyph;
        }
    }

    void AddCrumb(Crumb c, bool separatorAfter)
    {
        var t = new TextBlock { Text = c.Title, FontSize = 16, Foreground = (Brush)FindResource("FgA2"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 140 };
        if (c.Go != null)
        {
            t.Cursor = Cursors.Hand;
            t.MouseLeftButtonUp += (_, _) => Navigate(c.Go());
        }
        Crumbs.Children.Add(t);
        if (separatorAfter)
            Crumbs.Children.Add(new TextBlock { Text = "▶", FontSize = 8, Foreground = (Brush)FindResource("FgA4"), Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
    }

    // ───────── pages ─────────

    static Crumb[] Crumbs1(string title) => [new(L.T(title), null)];

    Page Home() => new(Section.Home, Crumbs1("Home"), () =>
    {
        var rows = new List<Row>();
        var recent = Library.Data.History.OrderByDescending(h => h.Value.LastPlayed).ToList();
        void Block(string header, Func<Page> more, IEnumerable<Row> items)
        {
            var list = items.Take(3).ToList();
            if (list.Count == 0) return;
            rows.Add(new Row { IsHeader = true, Title = L.T(header), Click = () => Navigate(more()) });
            rows.AddRange(list);
        }
        Block("Continue watching", History,
            recent.Where(h => !h.Value.IsAudio && h.Value.Progress is > 0.01 and < 0.95).Select(h => MediaRow(h.Key, [h.Key], 0)));
        Block("Listen again", History, recent.Where(h => h.Value.IsAudio).Select(h => MediaRow(h.Key, [h.Key], 0)));
        IEnumerable<Row> Folders() => Library.Data.VideoFolders.Concat(Library.Data.MusicFolders).Select(f => FolderRow(f, f, Library.Data.MusicFolders.Contains(f) ? Section.Music : Section.Videos));
        Block("Folders", () => new Page(Section.Home, [new(L.T("Home"), Home), new(L.T("Folders"), null)], () => Folders().ToList(), Sortable: true), Folders());
        Block("Playlists", Playlists, Library.Data.Playlists.Select(PlaylistRow));
        if (rows.Count == 0)
        {
            rows.Add(ActionRow("Add a video folder", AddVideoFolder));
            rows.Add(ActionRow("Add a music folder", AddMusicFolder));
        }
        return rows;
    });

    Page Videos() => new(Section.Videos, Crumbs1("Videos"), () =>
        [ActionRow("Add", AddVideoFolder), .. Library.Data.VideoFolders.Select(f => FolderRow(f, f, Section.Videos))], Sortable: true);

    Page Music() => new(Section.Music, Crumbs1("Music"), () =>
    [
        ActionRow("Add", AddMusicFolder),
        ActionRow("Find music on this computer", FindMusic),
        IconRow(L.T("Songs"), "music-note", () => Navigate(Songs()), sortable: false,
            menu: () => FilesMenu([.. Library.Data.MusicFolders.SelectMany(f => Library.MediaFiles(f, true))])),
        IconRow(L.T("Albums"), "vinyl-record", () => Navigate(Group("Albums", m => m.Album)), sortable: false),
        IconRow(L.T("Artists"), "user", () => Navigate(Group("Artists", m => m.Artist)), sortable: false),
        IconRow(L.T("Genres"), "tag", () => Navigate(Group("Genres", m => m.Genre)), sortable: false),
    ]);

    Page Songs() => new(Section.Music, [new(L.T("Music"), Music), new(L.T("Songs"), null)], () =>
        Library.Data.MusicFolders.Select(f => FolderRow(f, f, Section.Music)).ToList(), Sortable: true);

    /// <summary>Albums / Artists / Genres, from the tag index.</summary>
    readonly Dictionary<string, List<Row>> _groups = [];
    readonly HashSet<string> _groupLoading = [];
    int _groupVersion;

    Page Group(string title, Func<TrackMeta, string?> key)
    {
        _groupVersion++;
        _groups.Clear();
        _groupLoading.Clear();
        return new(Section.Music,
        [new(L.T("Music"), Music), new(L.T(title), null)], () =>
        {
            if (_groupLoading.Add(title)) BuildGroups(title, key);
            return _groups.GetValueOrDefault(title) ?? [Info("Loading…")];
        }, Sortable: true);
    }

    async void BuildGroups(string title, Func<TrackMeta, string?> key)
    {
        var version = _groupVersion;
        var snapshot = Library.Data.Meta.Select(m => (Path: m.Key, Name: key(m.Value))).ToArray();
        var groups = await Task.Run(() => snapshot.Where(m => File.Exists(m.Path))
            .GroupBy(m => m.Name ?? "").Select(g => (Name: g.Key,
                Files: g.Select(m => m.Path).Order(StringComparer.OrdinalIgnoreCase).ToList())).ToArray());
        if (version != _groupVersion) return;
        _groups[title] = groups.Select(g =>
        {
            var name = g.Name.Length > 0 ? g.Name : L.T("Unknown");
            return IconRow(name, title == "Artists" ? "user" : title == "Genres" ? "tag" : "vinyl-record", () =>
                Navigate(new Page(Section.Music, [new(L.T("Music"), Music), new(L.T(title), () => Group(title, key)), new(name, null)],
                    () => g.Files.Select((f, i) => MediaRow(f, g.Files, i)).ToList())), menu: () => FilesMenu(g.Files));
        }).ToList();
        if (IsVisible) Render();
    }

    Page Folder(string dir, string root, Section section)
    {
        var crumbs = new List<Crumb> { new(L.T(section.ToString()), section == Section.Music ? Songs : Videos) };
        var parent = Path.GetDirectoryName(root.TrimEnd('\\'));
        var rel = Path.GetRelativePath(parent ?? root, dir).Split('\\');
        if (parent == null) rel = [root, .. rel.Where(x => x != ".")];
        var acc = parent ?? "";
        for (int i = 0; i < rel.Length; i++)
        {
            acc = Path.Combine(acc, rel[i]);
            var target = acc;
            crumbs.Add(new(rel[i], i == rel.Length - 1 ? null : () => Folder(target, root, section)));
        }
        return new(section, crumbs.ToArray(), () =>
        {
            var files = Library.MediaFiles(dir).OrderBy(Library.TitleOf, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (_descending) files.Reverse();
            return [
                .. Library.MediaFolders(dir).Select(d => FolderRow(d, root, section)),
                .. files.Select((f, i) => MediaRow(f, files, i)),
            ];
        }, Folder: dir, More: () => [Item("Play all", "play", () => PlayFolder(dir)), Item("Refresh", "arrow-clockwise", () => { Library.ForgetFolders(); Render(); })], Sortable: true);
    }

    Page Network() => new(Section.Network, Crumbs1("Network"), () =>
    [
        ActionRow("Add network stream", AddStream),
        IconRow(L.T("Local network"), "hard-drives", () => Navigate(Discovered(L.T("Local network"), ref _lan, "upnp", "microdns")), sortable: false),
        IconRow(L.T("Podcasts"), "rss", () => Navigate(Podcasts()), sortable: false),
        IconRow(L.T("Radio"), "radio", () => Navigate(Radio()), sortable: false),
        .. Library.Data.Streams.Select(s => new Row
        {
            Title = s.Name, Glyph = "broadcast",
            Click = () => Player.PlayList([s.Url], 0),
            Menu = () => [Item("Play", "play", () => Player.PlayList([s.Url], 0)), Item("Add to queue", "queue", () => Player.Enqueue([s.Url])),
                          new Separator(), Item("Remove", "trash", () => { Library.Data.Streams.Remove(s); Library.Touch(); })],
        }),
    ], Sortable: true);

    DiscoveredList? _lan;
    List<NetItem>? _radioWorld, _radioLocal;
    bool _radioLoading, _radioFailed;
    readonly Dictionary<string, List<NetItem>?> _browsed = new();

    /// <summary>Stops service discovery before libVLC goes away.</summary>
    public void Shutdown()
    {
        _lan?.Dispose();
        _lan = null;
    }

    Page Discovered(string title, ref DiscoveredList? list, params string[] services)
    {
        if (list == null)
        {
            list = new DiscoveredList(Player.Vlc, Dispatcher, services);
            list.Changed += () => { if (_pos >= 0 && _nav[_pos].Crumbs[^1].Title == title) Render(); };
        }
        return DiscoveredPage(title, list);
    }

    Page DiscoveredPage(string title, DiscoveredList l) => new(Section.Network, [new(L.T("Network"), Network), new(title, null)], () =>
        !l.Available ? [Info("Not supported by this libVLC build")]
        : l.Items.Count == 0 ? [Info("Searching…")]
        : NetRows(l.Items, [new(L.T("Network"), Network), new(title, () => DiscoveredPage(title, l))]));

    /// <summary>Server folder or podcast feed, listed asynchronously.</summary>
    Page Browse(NetItem dir, Crumb[] parent) => new(Section.Network, [.. parent, new(dir.Title, null)], () =>
    {
        if (!_browsed.TryGetValue(dir.Mrl, out var items))
        {
            _browsed[dir.Mrl] = null;
            _ = Net.Browse(Player.Vlc, dir.Mrl).ContinueWith(t =>
            {
                _browsed[dir.Mrl] = t.IsCompletedSuccessfully ? t.Result : [];
                Render();
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
        return items == null ? [Info("Loading…")] : items.Count == 0 ? [Info("Nothing here")] : NetRows(items, [.. parent, new(dir.Title, () => Browse(dir, parent))]);
    }, More: () => [Item("Refresh", "arrow-clockwise", () => { _browsed.Remove(dir.Mrl); Render(); })]);

    List<Row> NetRows(List<NetItem> items, Crumb[] crumbs)
    {
        var playable = items.Where(x => !x.IsFolder).Select(x => x.Mrl).ToList();
        return items.Select(x => x.IsFolder
            ? IconRow(x.Title, "folder", () => Navigate(Browse(x, crumbs)))
            : new Row
            {
                Title = x.Title, Glyph = "play-circle",
                Click = () => Player.PlayList(playable, playable.IndexOf(x.Mrl)),
                Menu = () => [Item("Play", "play", () => Player.PlayList([x.Mrl], 0)), Item("Add to queue", "queue", () => Player.Enqueue([x.Mrl])),
                              Item("Save to network", "floppy-disk", () => { Library.Data.Streams.Add(new SavedStream { Name = x.Title, Url = x.Mrl }); Library.Touch(); })],
            }).ToList();
    }

    Page Podcasts() => new(Section.Network, [new(L.T("Network"), Network), new(L.T("Podcasts"), null)], () =>
    [
        ActionRow("Add podcast", () =>
        {
            if (DialogWindow.AskName(Player, "Add podcast", "Feed URL", "Paste the RSS address of the podcast.", "e.g., https://example.com/feed.xml") is { } url
                && Uri.TryCreate(url, UriKind.Absolute, out _))
            {
                Library.Data.Podcasts.Add(new SavedStream { Name = url, Url = url });
                Library.Touch();
            }
        }),
        .. Library.Data.Podcasts.Select(f => new Row
        {
            Title = f.Name, Glyph = "rss",
            Click = () => Navigate(Browse(new NetItem(f.Url, f.Name, true), [new(L.T("Network"), Network), new(L.T("Podcasts"), Podcasts)])),
            Menu = () => [Item("Rename…", "pencil-simple", () =>
                          {
                              if (DialogWindow.AskName(Player, "Rename podcast", "Name", "How this feed is shown in the list.", "Podcast name", f.Name) is { } n) { f.Name = n; Library.Touch(); }
                          }),
                          Item("Remove", "trash", () => { Library.Data.Podcasts.Remove(f); Library.Touch(); })],
        }),
    ], Sortable: true);

    Page Radio() => new(Section.Network, [new(L.T("Network"), Network), new(L.T("Radio"), null)], () =>
    {
        var country = Net.HomeCountry();
        if (_radioWorld == null && !_radioLoading && !_radioFailed)
        {
            _radioLoading = true;
            _ = LoadRadio(country);
        }
        if (_radioWorld == null) return [Info(_radioLoading ? "Loading stations…" : "Couldn't reach the radio directory")];
        var crumbs = new Crumb[] { new(L.T("Network"), Network), new(L.T("Radio"), Radio) };
        var rows = new List<Row>();
        if (_radioLocal is { Count: > 0 })
        {
            rows.Add(new Row { IsHeader = true, Title = L.F("Popular in {0}", new RegionInfo(country!).NativeName) });
            rows.AddRange(StationRows(_radioLocal));
        }
        rows.Add(new Row { IsHeader = true, Title = L.T("Popular worldwide") });
        rows.AddRange(StationRows(_radioWorld));
        return rows;
    }, More: () => [Item("Refresh", "arrow-clockwise", () => { _radioWorld = _radioLocal = null; _radioFailed = false; Render(); })]);

    async Task LoadRadio(string? country)
    {
        try
        {
            var world = Net.RadioStations(null);
            var local = country != null ? Net.RadioStations(country) : Task.FromResult(new List<NetItem>());
            _radioWorld = await world;
            _radioLocal = await local;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { _radioFailed = true; }
        _radioLoading = false;
        Render();
    }

    IEnumerable<Row> StationRows(List<NetItem> stations) => stations.Select(x => new Row
    {
        Title = x.Title, Image = x.Image ?? "", Placeholder = "radio",
        Click = () => PlayStation(x),
        Menu = () => [Item("Play", "play", () => PlayStation(x)),
                      Item("Save to network", "floppy-disk", () => { Library.Data.Streams.Add(new SavedStream { Name = x.Title, Url = x.Mrl }); Library.Touch(); })],
    });

    void PlayStation(NetItem station)
    {
        if (station.Title.Length > 0) Library.Titles[station.Mrl] = station.Title;
        Player.PlayList([station.Mrl], 0);
    }

    static Row Info(string text) => new() { Title = L.T(text), Glyph = "info", GlyphTint = "#6B6B6B", Dim = true, Sortable = false, IsAction = true };

    Page Playlists() => new(Section.Playlists, Crumbs1("Playlists"), () =>
    [
        ActionRow("Create playlist", () => CreatePlaylist()),
        ActionRow("Import playlist", () => Player.ImportPlaylist()),
        .. Smart.Select(s => IconRow(L.T(s.Title), s.Glyph, () => Navigate(SmartPage(s.Title, s.Files)), sortable: false, menu: () => FilesMenu(s.Files()))),
        .. Library.Data.Playlists.Select(PlaylistRow),
    ], Sortable: true);

    /// <summary>
    /// Playlists that fill themselves from what you play and add (music only, 50 at most). Songs from Spotify imports and
    /// the radio count too: they used to be left out (only files on disk), and they're most of what some people play.
    /// </summary>
    static readonly (string Title, string Glyph, Func<List<string>> Files)[] Smart =
    [
        ("Most played", "fire", () => [.. PlayedSongs().Where(h => h.Value.Plays > 0)
            .OrderByDescending(h => h.Value.Plays).ThenByDescending(h => h.Value.LastPlayed).Take(50).Select(h => h.Key)]),
        ("Recently played", "clock-counter-clockwise", () => [.. PlayedSongs().OrderByDescending(h => h.Value.LastPlayed).Take(50).Select(h => h.Key)]),
        ("Forgotten favorites", "music-notes", () => [.. PlayedSongs().Where(h => h.Value.Plays >= 3 && DateTime.Now - h.Value.LastPlayed > TimeSpan.FromDays(30))
            .OrderByDescending(h => h.Value.Plays).Take(50).Select(h => h.Key)]),
        ("Recently added", "sparkle", () => [.. Library.Data.Meta.Keys.Where(File.Exists)
            .OrderByDescending(File.GetCreationTimeUtc).Take(50)]),
    ];

    /// <summary>Songs in the history that can still play: files that exist, and songs found on the web when they play.</summary>
    static IEnumerable<KeyValuePair<string, HistoryEntry>> PlayedSongs() =>
        Library.Data.History.Where(h => h.Value.IsAudio && (h.Key.StartsWith("ytsearch://") || h.Key.StartsWith("http") || File.Exists(h.Key)));

    Page SmartPage(string title, Func<List<string>> files) => new(Section.Playlists, [new(L.T("Playlists"), Playlists), new(L.T(title), null)], () =>
    {
        var list = files();
        return list.Count == 0 ? [Info("Nothing here yet")] : [.. list.Select((f, i) => MediaRow(f, list, i))];
    }, More: () => [Item("Play all", "play", () => Player.PlayList(files(), 0)), Item("Save as playlist…", "playlist", () => CreatePlaylist(files()))]);

    Page PlaylistPage(Playlist p) => new(Section.Playlists, [new(L.T("Playlists"), Playlists), new(p.Name, null)], () =>
        p.Items.Select((f, i) => MediaRow(f, p.Items, i, extra: () => [new Separator(), Item("Remove from playlist", "minus-circle", () => { p.Items.RemoveAt(i); Library.Touch(); })])).ToList(),
        More: () => PlaylistMenu(p), List: p);

    Page History() => new(Section.History, Crumbs1("History"), () =>
        Library.Data.History.OrderByDescending(h => h.Value.LastPlayed)
            .Select(h => MediaRow(h.Key, [h.Key], 0, extra: () => [new Separator(), Item("Remove from history", "trash", () => { Library.Data.History.Remove(h.Key); Library.Touch(); })]))
            .ToList(),
        More: () => [Item("Clear history", "trash", () => { Library.Data.History.Clear(); Library.Touch(); })]);

    Page Queue() => new(Section.Queue, Crumbs1("Queue"), () =>
        Player.Queue.Select((f, i) => MediaRow(f, Array.Empty<string>(), i, queueIndex: i,
            extra: () => [new Separator(), Item("Remove from queue", "minus-circle", () => { Player.RemoveFromQueue(i); Render(); })])).ToList(),
        More: () => [Item("Save as playlist…", "playlist", () => CreatePlaylist(Player.Queue)), Item("Clear queue", "trash", () => { Player.ClearQueue(); Render(); })]);

    // ───────── rows ─────────

    Row MediaRow(string path, IList<string> context, int index, int queueIndex = -1, Func<IEnumerable<object>>? extra = null)
    {
        var h = Library.HistoryOf(path);
        var title = Library.TitleOf(path);
        var active = queueIndex >= 0 ? queueIndex == Player.QueueIndex : string.Equals(path, Player.CurrentPath, StringComparison.OrdinalIgnoreCase);
        return new Row
        {
            Title = title, Path = path, Progress = h?.Progress ?? 0, Dim = h != null && !active, Active = active, QueuePos = queueIndex,
            Click = () => { if (queueIndex >= 0) Player.PlayQueueAt(queueIndex); else Player.PlayList(context.ToList(), index); },
            Menu = () => [.. FilesMenu([path], single: true, queueIndex: queueIndex), .. extra?.Invoke() ?? []],
        };
    }

    Row FolderRow(string dir, string root, Section section)
    {
        var isRoot = string.Equals(dir, root, StringComparison.OrdinalIgnoreCase);
        return new Row
        {
            Title = Library.DisplayName(dir), Glyph = "folder",
            Click = () => Navigate(Folder(dir, root, section)),
            Menu = () =>
            [
                .. FilesMenu(null, folder: dir),
                PinItem(dir),
                .. isRoot ? new object[] { new Separator(), Item("Remove from library", "minus-circle", () =>
                {
                    Library.Data.VideoFolders.Remove(dir);
                    Library.Data.MusicFolders.Remove(dir);
                    Library.Touch();
                }) } : [],
            ],
        };
    }

    Row PlaylistRow(Playlist p) => new()
    {
        Title = p.Name, Glyph = "playlist",
        // no cover of its own (made by hand, or imported before covers were saved): its first song's cover
        Image = p.Thumb ?? p.Items.Take(50).Select(i => Library.Data.Meta.GetValueOrDefault(i)?.Art).FirstOrDefault(a => a != null),
        Click = () => Navigate(PlaylistPage(p)),
        Menu = () => PlaylistMenu(p),
    };

    static Row IconRow(string title, string glyph, Action click, bool sortable = true, Func<IEnumerable<object>>? menu = null) =>
        new() { Title = title, Glyph = glyph, Click = click, Sortable = sortable, Menu = menu };

    static Row ActionRow(string title, Action click) =>
        new() { Title = L.T(title), Glyph = "plus", GlyphTint = "#6B6B6B", Dim = true, Click = click, Sortable = false, IsAction = true };

    // ───────── menus & actions ─────────

    /// <summary>Context menu for files, or for a folder (resolved lazily so big folders aren't scanned until used).</summary>
    IEnumerable<object> FilesMenu(List<string>? files, string? folder = null, bool single = false, int queueIndex = -1)
    {
        if (files is { Count: 0 }) return [];
        List<string> Resolve() => files ?? Library.MediaFiles(folder!, true).ToList();
        var add = Item("Add to playlist", "list-plus", () => { });
        foreach (var p in Library.Data.Playlists)
            add.Items.Add(Item(p.Name, "playlist", () => { p.Items.AddRange(Resolve()); Library.Touch(); }));
        if (add.Items.Count > 0) add.Items.Add(new Separator());
        add.Items.Add(Item("New playlist…", "plus", () => CreatePlaylist(Resolve())));

        var music = Item("Add to music", "music-notes", () => { });
        foreach (var d in Library.MusicTargets())
            music.Items.Add(Item(d, "folder", () => Player.AddToMusic([.. Resolve().Where(Library.IsAudio)], d)));

        var target = folder ?? files![0];
        return
        [
            Item(single ? "Play" : "Play all", "play", () => { if (queueIndex >= 0) Player.PlayQueueAt(queueIndex); else Player.PlayList(Resolve(), 0); }),
            .. queueIndex >= 0 ? [] : new object[] { Item("Play next", "skip-forward", () => Player.PlayNext(Resolve())), Item("Add to queue", "queue", () => Player.Enqueue(Resolve())) },
            .. single && files![0] is var song && (Library.IsAudio(song) || song.StartsWith("ytsearch://")) ? new object[] { Item("Radio by this song", "radio", () => Player.StartRadio(song)) } : [],
            add,
            .. folder != null || files!.Any(Library.IsAudio) ? new object[] { music } : [],
            .. target.Contains("://") ? [] : new object[] { new Separator() },
            .. single && CanEditTags(target) ? new object[] { Item("Edit tags…", "tag", () => Player.EditTags(target)) } : [],
            .. target.Contains("://") ? [] : new object[] { Item("Show in Explorer", "folder-open", () => Reveal(target)) },
        ];
    }

    internal static bool CanEditTags(string path) =>
        !path.Contains("://") && (Library.IsAudio(path) || Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".m4v" or ".mkv" or ".webm");

    IEnumerable<object> PlaylistMenu(Playlist p) =>
    [
        Item("Export playlist", "floppy-disk", () => Player.ExportPlaylist(p.Items)),
        Item("Play", "play", () => Player.PlayList(p.Items.ToList(), 0)),
        Item("Add to queue", "queue", () => Player.Enqueue(p.Items)),
        .. Player.IsDownloading(p) ? new object[] { Item("Stop downloading", "x", () =>
            {
                p.Offline = false;
                BackgroundJobs.All.FirstOrDefault(j => j.State == JobState.Running && j.Name == L.F("Download: {0}", p.Name))?.Cancel();
                Library.Touch();
            }) }
            : p.Items.Any(i => i.Contains("://")) ? [Item("Download for offline", "arrow-down", () => Player.DownloadPlaylist(p))] : [],
        new Separator(),
        Item("Rename…", "pencil-simple", () =>
        {
            if (DialogWindow.AskName(Player, "Rename playlist", "Playlist name", "Choose a new title for this playlist.", "e.g., Favorite Videos", p.Name) is { } n)
            {
                p.Name = n;
                for (var i = 0; i < _nav.Count; i++) if (_nav[i].List == p) _nav[i] = PlaylistPage(p);
                Library.Touch();
            }
        }),
        Item("Change thumbnail…", "image", () =>
        {
            if (DialogWindow.PickImage(Player) is { } img) { p.Thumb = img; Library.Touch(); }
        }),
        Item("Delete", "trash", () =>
        {
            Library.Data.Playlists.Remove(p);
            var before = _nav.Take(_pos + 1).Count(x => x.List == p);
            _nav.RemoveAll(x => x.List == p);
            _pos = Math.Max(_pos - before, _nav.Count > 0 ? 0 : -1);
            Library.Touch();
            if (before > 0) Navigated?.Invoke();
        }),
    ];

    static MenuItem Item(string header, string glyph, Action click)
    {
        var mi = new MenuItem { Header = L.T(header), Icon = new Icon { Glyph = glyph } };
        mi.Click += (_, e) => { if (e.OriginalSource == mi) click(); };
        return mi;
    }

    void ShowMenu(FrameworkElement anchor, IEnumerable<object> items, PlacementMode placement = PlacementMode.MousePoint)
    {
        var cm = new ContextMenu { PlacementTarget = anchor, Placement = placement };
        foreach (var i in items) cm.Items.Add(i);
        cm.IsOpen = cm.Items.Count > 0;
    }

    void AddVideoFolder() => AddFolder(Library.Data.VideoFolders);

    void AddMusicFolder()
    {
        AddFolder(Library.Data.MusicFolders);
        Library.IndexMusic(Dispatcher);
    }

    void FindMusic()
    {
        if (DialogWindow.FindMusic(Player) is not { Count: > 0 } found) return;
        Library.Data.MusicFolders.AddRange(found.Where(f => !Library.Data.MusicFolders.Contains(f, StringComparer.OrdinalIgnoreCase)));
        Library.Touch();
        Library.IndexMusic(Dispatcher);
    }

    void AddFolder(List<string> into)
    {
        var dlg = new OpenFolderDialog { Multiselect = true };
        if (dlg.ShowDialog(Player) != true) return;
        into.AddRange(dlg.FolderNames.Where(f => !into.Contains(f, StringComparer.OrdinalIgnoreCase)));
        Library.Touch();
    }

    void AddStream()
    {
        if (DialogWindow.NetworkStream(Player) is not { } r) return;
        if (r.Playlist != null) Library.Data.Playlists.Add(new Playlist { Name = r.Playlist, Items = r.Urls });
        else Library.Data.Streams.AddRange(r.Urls.Where(u => Library.Data.Streams.All(s => s.Url != u)).Select(u => new SavedStream { Name = u, Url = u }));
        Library.Touch();
        Player.PlayList(r.Urls, 0);
    }

    void CreatePlaylist(IEnumerable<string>? preset = null)
    {
        if (DialogWindow.NewPlaylist(Player, preset) is not { } r) return;
        var p = new Playlist { Name = r.Name, Items = r.Files, Thumb = r.Thumb };
        Library.Data.Playlists.Add(p);
        Library.Touch();
        Navigate(PlaylistPage(p));
    }

    void PlayFolder(string dir) => Player.PlayList(Library.MediaFiles(dir, true).ToList(), 0);

    static void Reveal(string path)
    {
        if (path.Contains("://")) return;
        Process.Start("explorer.exe", Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"");
    }

    // ───────── header buttons & list events ─────────

    void More_Click(object sender, RoutedEventArgs e) { if (_nav[_pos].More is { } m) ShowMenu(MoreBtn, m(), PlacementMode.Bottom); }
    void Popout_Click(object sender, RoutedEventArgs e) { if (_nav[_pos].Folder is { } f) Reveal(f); }
    void Sort_Click(object sender, RoutedEventArgs e) { _descending = !_descending; Render(); }

    void Search_Click(object sender, RoutedEventArgs e)
    {
        if (SearchBtn.IsChecked == true) OpenSearch();
        else CloseSearch();
    }

    public void ShowArtist(string artist)
    {
        var files = Library.Data.Meta.Where(m => string.Equals(m.Value.Artist, artist, StringComparison.OrdinalIgnoreCase) && File.Exists(m.Key)).Select(m => m.Key).Order(StringComparer.OrdinalIgnoreCase).ToList();
        Navigate(new Page(Section.Music, [new(L.T("Music"), Music), new(artist, null)], () => files.Select((f, i) => MediaRow(f, files, i)).ToList()));
    }

    public void Find(string text)
    {
        Navigate(new Page(Section.Music, [new(L.T("Music"), Music), new(L.T("Songs"), null)], () =>
        {
            var roots = Library.Data.MusicFolders.Select(f => f.TrimEnd('\\') + "\\").ToArray();
            var files = Library.Data.Meta.Keys.Where(k => roots.Any(r => k.StartsWith(r, StringComparison.OrdinalIgnoreCase))).ToList();
            return files.Select((f, i) => MediaRow(f, files, i)).ToList();
        }));
        OpenSearch();
        SearchBox.Text = text;
    }

    public void OpenSearch()
    {
        SearchBtn.IsChecked = true;
        SearchBox.Visibility = Visibility.Visible;
        CountText.Visibility = Visibility.Collapsed;
        SearchBox.Focus();
    }

    void CloseSearch()
    {
        SearchBtn.IsChecked = false;
        SearchBox.Visibility = Visibility.Collapsed;
        CountText.Visibility = Visibility.Visible;
        if (SearchBox.Text.Length > 0) SearchBox.Text = "";
    }

    void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Render(reuse: true);

    // ───────── YouTube Music in the search ─────────

    string _webQuery = "";
    List<YtMusic.Hit> _webHits = [];
    CancellationTokenSource? _webSearch;

    /// <summary>
    /// Under the library's own matches: songs from YouTube Music (from 3 letters, 0.4 s after typing stops). A click plays
    /// one; its menu queues it or starts a radio from it.
    /// </summary>
    List<Row> WebRows(string q)
    {
        if (q.Length < 3 || !Settings.Bool("library.websearch")) { _webQuery = ""; _webHits = []; _webSearch?.Cancel(); return []; }
        if (q != _webQuery)
        {
            _webQuery = q;
            _webSearch?.Cancel();
            var cancel = _webSearch = new CancellationTokenSource();
            _ = Find();
            async Task Find()
            {
                try
                {
                    await Task.Delay(400, cancel.Token);
                    var hits = await YtMusic.SearchSongsAsync(q);
                    if (cancel.IsCancellationRequested || q != _webQuery) return;
                    _webHits = [.. hits.Take(8)];
                    Render();
                }
                catch (Exception e) when (e is OperationCanceledException or System.Net.Http.HttpRequestException or System.Text.Json.JsonException) { }
            }
        }
        if (_webHits.Count == 0) return [];
        return
        [
            new Row { IsHeader = true, Title = "YouTube Music", Sortable = false },
            .. _webHits.Select(h => new Row
            {
                Title = $"{h.Title} - {h.Artist}", Image = h.Art ?? "", Sortable = false, Placeholder = "music-note",
                Click = () => Player.PlayList([MainWindow.WebSong(h)], 0),
                Menu = () =>
                [
                    Item("Play", "play", () => Player.PlayList([MainWindow.WebSong(h)], 0)),
                    Item("Play next", "skip-forward", () => Player.PlayNext([MainWindow.WebSong(h)])),
                    Item("Add to queue", "queue", () => Player.Enqueue([MainWindow.WebSong(h)])),
                    Item("Radio by this song", "radio", () => Player.StartRadio(MainWindow.WebSong(h))),
                ],
            }),
        ];
    }

    void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { CloseSearch(); Render(); e.Handled = true; }
        else if (e.Key == Key.Enter && List.Items.OfType<Row>().FirstOrDefault(r => r.Click != null) is { } first) { first.Click!(); e.Handled = true; }    }

#if DEBUG
    public void DebugClick(string title) => List.Items.OfType<Row>().FirstOrDefault(r => r.Title == title)?.Click?.Invoke();
#endif

    void Row_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        fe.DataContextChanged -= Row_DataContextChanged;
        fe.DataContextChanged += Row_DataContextChanged;
        (fe.DataContext as Row)?.RequestThumb();
    }

    static void Row_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e) => (e.NewValue as Row)?.RequestThumb();

    void Item_Click(object sender, MouseButtonEventArgs e) => ((sender as FrameworkElement)?.DataContext as Row)?.Click?.Invoke();

    // ───────── Now Playing: drag rows to reorder ─────────

    Point _dragFrom;
    Row? _dragRow;

    void Item_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragRow = (sender as FrameworkElement)?.DataContext is Row { QueuePos: >= 0 } r ? r : null;
        _dragFrom = e.GetPosition(List);
    }

    void Item_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragRow == null || e.LeftButton != MouseButtonState.Pressed || sender is not FrameworkElement item) return;
        var d = e.GetPosition(List) - _dragFrom;
        if (Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var row = _dragRow;
        _dragRow = null;
        item.Opacity = 0.5;
        DragDrop.DoDragDrop(item, row, DragDropEffects.Move); // blocks until dropped; the click that started it doesn't play
        item.Opacity = 1;
    }

    void Item_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(Row)) is Row { QueuePos: >= 0 } from && (sender as FrameworkElement)?.DataContext is Row { QueuePos: >= 0 } to)
            Player.MoveInQueue(from.QueuePos, to.QueuePos);
        e.Handled = true;
    }

    void Item_RightClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Row { Menu: { } menu } row && sender is FrameworkElement fe)
            ShowMenu(fe, row is { Active: true, QueuePos: >= 0 } ? Player.NowPlayingItems(row.QueuePos) : menu());
    }
}
