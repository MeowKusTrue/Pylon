using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Shapes;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace Pylon;

/// <summary>Dialog shell from the mockup (header + body + Cancel/Save). The static helpers build the concrete dialogs.</summary>
public partial class DialogWindow : Window
{
    Func<bool> _canSave = () => true;

    DialogWindow(Window owner, string title, UIElement body)
    {
        InitializeComponent();
        if (Motion.ByPointer) Loaded += (_, _) => Motion.Pop((UIElement)Content);
        Owner = owner;
        TitleText.Text = L.T(title);
        CancelBtn.Content = L.T("Cancel");
        SaveBtn.Content = L.T("Save");
        Body.Content = body;
        Loaded += (_, _) => (FindFirst<TextBox>(body))?.Focus();
    }

    void Revalidate() => SaveBtn.IsEnabled = _canSave();
    void Header_MouseDown(object sender, MouseButtonEventArgs e) => DragMove();
    void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!_canSave()) return;
        if (_work != null) await _work(); // dialogs that do their job in place (Convert) and close themselves
        else DialogResult = true;
    }

    bool Run(Func<bool> canSave, params TextBox[] watch)
    {
        _canSave = canSave;
        foreach (var t in watch) t.TextChanged += (_, _) => Revalidate();
        Revalidate();
        return ShowDialog() == true;
    }

    // ───────── concrete dialogs ─────────

    public static string? AskName(Window owner, string title, string heading, string hint, string placeholder, string initial = "")
    {
        var name = Input(placeholder, initial);
        var dlg = new DialogWindow(owner, title, Stack(Section(heading, hint), name, Spacer(20)));
        dlg.Width = 560;
        return dlg.Run(() => name.Text.Trim().Length > 0, name) ? name.Text.Trim() : null;
    }

    public static string? PickImage(Window owner)
    {
        var ofd = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|All files|*.*" };
        return ofd.ShowDialog(owner) == true ? ofd.FileName : null;
    }

    public static (string Name, List<string> Files, string? Thumb)? NewPlaylist(Window owner, IEnumerable<string>? preset = null)
    {
        var files = preset?.ToList() ?? [];
        string? thumb = null;
        var name = Input("e.g., Favorite Videos");

        // 112px thumbnail picker next to the title field (mockup)
        var thumbImage = new Image { Stretch = Stretch.UniformToFill };
        var thumbBox = new Border
        {
            Width = 112, Height = 112, CornerRadius = new CornerRadius(6), Background = R("BgB2"), BorderBrush = R("BgA4"), BorderThickness = new Thickness(2),
            Cursor = Cursors.Hand, Margin = new Thickness(20, 0, 0, 0), ClipToBounds = true, ToolTip = L.T("Choose a thumbnail"),
            Child = new Grid { Children = { new Border { Background = R("FgB1"), CornerRadius = new CornerRadius(5), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new Icon { Glyph = "plus" } }, thumbImage } },
        };
        DialogWindow? dlg = null;
        thumbBox.MouseLeftButtonUp += (_, _) =>
        {
            if (PickImage(dlg!) is { } img && Library.LoadImage(img) is { } src) { thumb = img; thumbImage.Source = src; }
        };

        var dropText = new TextBlock { Foreground = R("FgA4"), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center };
        var addBtn = new Border { Background = R("FgB1"), CornerRadius = new CornerRadius(5), Padding = new Thickness(30, 3, 30, 3), Child = new Icon { Glyph = "plus" } };
        var drop = new Border
        {
            Height = 186, CornerRadius = new CornerRadius(6), Background = R("BgB2"), Cursor = Cursors.Hand, AllowDrop = true,
            BorderBrush = new VisualBrush(new Rectangle { Stroke = R("DividerBright"), StrokeThickness = 2, StrokeDashArray = [3, 2], Width = 676, Height = 186, RadiusX = 6, RadiusY = 6 }),
            BorderThickness = new Thickness(2),
            Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { dropText, Spacer(20), new Border { HorizontalAlignment = HorizontalAlignment.Center, Child = addBtn } } },
        };
        void Refresh() => dropText.Text = files.Count == 0 ? L.T("Drag files into the box or click here to select files.") : L.F("{0} file(s) selected — click to add more.", files.Count);
        Refresh();
        drop.MouseLeftButtonUp += (_, _) =>
        {
            var ofd = new OpenFileDialog { Multiselect = true, Filter = MainWindow.MediaFilter };
            if (ofd.ShowDialog(dlg) == true) { files.AddRange(ofd.FileNames); Refresh(); }
        };
        drop.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] dropped)
            {
                files.AddRange(dropped.SelectMany(p => Directory.Exists(p) ? Library.MediaFiles(p, true) : [p]));
                Refresh();
            }
        };

        var details = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(thumbBox, Dock.Right);
        details.Children.Add(thumbBox);
        details.Children.Add(Stack(Section("Playlist details", "The playlist will be saved and displayed with this title and thumbnail."), name));

        var body = Stack(details, Spacer(20), Divider(), Spacer(20), Section("Select files", "These files will be added to the playlist."), drop);
        dlg = new DialogWindow(owner, "New playlist", body);
        return dlg.Run(() => name.Text.Trim().Length > 0, name) ? (name.Text.Trim(), files, thumb) : null;
    }

    public static (List<string> Urls, string? Playlist)? NetworkStream(Window owner)
    {
        var urls = Input("e.g., https://www.example.com/stream.avi");
        urls.AcceptsReturn = true;
        urls.Height = 160;
        urls.VerticalContentAlignment = VerticalAlignment.Top;
        urls.TextWrapping = TextWrapping.NoWrap;
        var name = Input("e.g., Favorite TV Channels");
        var optional = Section("Playlist name", "The playlist will be saved and displayed with this title.");
        ((TextBlock)optional.Children[0]).Inlines.Add(new System.Windows.Documents.Run(" " + L.T("(optional)")) { Foreground = Brush("#6B6B6B") });

        var body = Stack(Section("Network URL", "You can enter multiple links to load."), urls, Spacer(20), Divider(), Spacer(20), optional, name, Spacer(40));
        var dlg = new DialogWindow(owner, "Open network stream", body) { Width = 1078 };
        dlg.SaveBtn.Content = L.T("Open");
        List<string> Links() => urls.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var x) && !x.IsFile).ToList();
        return dlg.Run(() => Links().Count > 0, urls) ? (Links(), string.IsNullOrWhiteSpace(name.Text) ? null : name.Text.Trim()) : null;
    }

    // ───────── Keyboard Shortcuts (mockup 1048x800: search, Action | Hotkey | Global Hotkey) ─────────

    public static void EditHotkeys(Window owner)
    {
        var local = Hotkeys.Actions.ToDictionary(a => a.Id, a => Hotkeys.Gesture(a.Id));
        var global = Hotkeys.Actions.ToDictionary(a => a.Id, a => Hotkeys.GlobalGesture(a.Id));
        Button? capturing = null;
        Action<string>? capture = null;
        Action? restore = null;

        var search = Input("Search keyboard shortcuts...");
        var field = new ComboBox { Style = (Style)Application.Current.FindResource("Dropdown"), Width = 160, Margin = new Thickness(12, 0, 0, 0), ItemsSource = new[] { L.T("All fields"), L.T("Action"), L.T("Hotkey") }, SelectedIndex = 0 };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(field, Dock.Right);
        top.Children.Add(field);
        top.Children.Add(search);

        var header = Columns(Label("Action"), Label("Hotkey"), Label("Global hotkey"));
        header.Margin = new Thickness(0, 0, 0, 8);
        var list = new StackPanel();
        var scroll = new ScrollViewer { Height = 470, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list, Padding = new Thickness(0, 0, 8, 0) };

        Button KeyButton(string id, Dictionary<string, string> map)
        {
            var b = new Button { Style = (Style)Application.Current.FindResource("SecondaryButton"), Background = R("BgRaised"), HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 140, Height = 30, FontWeight = FontWeights.Normal };
            string Shown() => map[id] is { Length: > 0 } g ? Hotkeys.Display(g) : "—";
            b.Content = Shown();
            b.Click += (_, _) =>
            {
                restore?.Invoke();
                restore = () => b.Content = Shown();
                capturing = b;
                b.Content = L.T("Press keys… (Backspace clears)");
                capture = g =>
                {
                    if (g.Length > 0)
                        foreach (var other in map.Keys.Where(k => k != id && map[k].Split('|').Contains(g)).ToList())
                            map[other] = string.Join("|", map[other].Split('|').Where(x => x != g));
                    map[id] = g;
                    Fill();
                };
            };
            return b;
        }

        void Fill()
        {
            list.Children.Clear();
            var q = search.Text.Trim();
            foreach (var group in Hotkeys.Actions.GroupBy(a => a.Group))
            {
                var rows = group.Where(a => q.Length == 0 || field.SelectedIndex switch
                {
                    1 => (a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || L.T(a.Name).Contains(q, StringComparison.OrdinalIgnoreCase)),
                    2 => Hotkeys.Display(local[a.Id]).Contains(q, StringComparison.OrdinalIgnoreCase),
                    _ => (a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || L.T(a.Name).Contains(q, StringComparison.OrdinalIgnoreCase)) || Hotkeys.Display(local[a.Id]).Contains(q, StringComparison.OrdinalIgnoreCase),
                }).ToList();
                if (rows.Count == 0) continue;
                list.Children.Add(new TextBlock { Text = L.T(group.Key), FontSize = 16, Foreground = R("FgA0"), Margin = new Thickness(0, list.Children.Count == 0 ? 4 : 18, 0, 8) });
                foreach (var a in rows)
                {
                    var row = Columns(new TextBlock { Text = L.T(a.Name), FontSize = 14, Foreground = R("FgA2"), VerticalAlignment = VerticalAlignment.Center }, KeyButton(a.Id, local), KeyButton(a.Id, global));
                    row.Margin = new Thickness(0, 0, 0, 6);
                    list.Children.Add(row);
                }
            }
        }
        search.TextChanged += (_, _) => Fill();
        field.SelectionChanged += (_, _) => Fill();
        Fill();

        var dlg = new DialogWindow(owner, "Keyboard shortcuts", Stack(top, header, Divider(), Spacer(8), scroll, Spacer(10))) { Width = 1080 };
        dlg.PreviewKeyDown += (_, e) =>
        {
            if (capturing == null) return;
            e.Handled = true; // swallow Esc / Enter so they can be bound too
            var g = e.Key == Key.Back ? "" : Hotkeys.FromEvent(e);
            if (e.Key != Key.Back && g.Length == 0) return; // lone modifier: keep waiting
            capture?.Invoke(g);
            capturing = null;
        };
        if (!dlg.Run(() => true)) return;
        foreach (var a in Hotkeys.Actions)
        {
            Settings.Set("hotkey." + a.Id, local[a.Id] == Hotkeys.Base(a.Id) ? "" : local[a.Id] is "" ? "none" : local[a.Id]);
            Settings.Set("ghotkey." + a.Id, global[a.Id]);
        }
    }

    static TextBlock Label(string text) => new() { Text = L.T(text), FontSize = 13, Foreground = R("FgA3") };

    static Grid Columns(params UIElement[] cells)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < cells.Length; i++) { Grid.SetColumn(cells[i], i); g.Children.Add(cells[i]); }
        return g;
    }

    // ───────── Update available ─────────

    /// <summary>
    /// "Pylon x.y.z is available" with the release notes. True = install (or download, for portable copies). With
    /// <paramref name="download"/>, Update runs it right here with a progress bar, and true means it finished.
    /// </summary>
    internal static string Mb(long bytes) => bytes >= 1 << 20 ? $"{bytes / 1048576.0:0.0} {L.T("MB")}" : $"{bytes / 1024.0:0} {L.T("KB")}";

    public static bool UpdateAvailable(Window owner, Updater.Release r, bool installed, Func<IProgress<Updater.Progress>, CancellationToken, Task>? download = null)
    {
        var notes = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(r.Notes) ? L.T("No release notes.") : PlainNotes(LocalNotes(r.Notes)),
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
            Foreground = R("FgA2"), FontSize = 14, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 270,
            Padding = new Thickness(0),
        };
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var badge = new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(14), Background = R("BgB2"),
            Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top,
            Child = new Icon { Glyph = "arrow-circle-up-duotone", Tint = "@Accent", Width = 32, Height = 32 },
        };
        DockPanel.SetDock(badge, Dock.Left);
        heading.Children.Add(badge);
        heading.Children.Add(Stack(
            new TextBlock { Text = L.F("Pylon {0} is available", r.Version.ToString(3)), FontSize = 23, FontWeight = FontWeights.SemiBold, Foreground = R("FgA0"), TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = L.F("You have version {0}.", Updater.Current.ToString(3)), FontSize = 13, Foreground = R("FgA3"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap }));
        var body = Stack(
            heading,
            new Border { Background = R("BgB2"), CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 16, 18, 16), Child = Stack(
                new TextBlock { Text = L.T("What's new"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = R("FgA0"), Margin = new Thickness(0, 0, 0, 10) }, notes) },
            new TextBlock { Text = L.T(download != null ? "Pylon will restart after the update. Your settings will be kept." : "The release page will open in your browser."), FontSize = 12, Foreground = R("FgA3"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 8) });
        var dlg = new DialogWindow(owner, "Update available", body) { Width = 660 };
        dlg.CancelBtn.Content = L.T("Later");
        dlg.SaveBtn.Content = L.T(download != null ? "Update and restart" : installed && r.SetupUrl != null ? "Update now" : "Download");
        dlg.SaveBtn.MinWidth = 168;
        dlg.SaveBtn.Height = dlg.CancelBtn.Height = 40;
        dlg.Loaded += (_, _) => dlg.SaveBtn.Focus();
        if (download != null)
        {
            // stages, sizes, speed and time left; while the new version is assembled from the downloaded changes (no
            // numbers to show) a band runs along the bar and the seconds count, so it never looks stuck
            var fill = new ScaleTransform(0, 1);
            var run = new TranslateTransform();
            var band = new Border { Background = R("Accent"), CornerRadius = new CornerRadius(3), Width = 120, HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = run, Visibility = Visibility.Collapsed };
            var bar = new Grid { Height = 6, Margin = new Thickness(0, 4, 0, 0), ClipToBounds = true };
            bar.Children.Add(new Border { Background = R("BgB2"), CornerRadius = new CornerRadius(3) });
            bar.Children.Add(new Border { Background = R("Accent"), CornerRadius = new CornerRadius(3), RenderTransform = fill });
            bar.Children.Add(band);
            var status = new TextBlock { FontSize = 13, Foreground = R("FgA1"), TextWrapping = TextWrapping.Wrap };
            var detail = new TextBlock { FontSize = 12, Foreground = R("FgA3"), Margin = new Thickness(0, 2, 0, 8), TextWrapping = TextWrapping.Wrap };
            var progress = new StackPanel { Visibility = Visibility.Collapsed, Children = { status, detail, bar } };
            body.Children.Add(progress);
            var cancel = new CancellationTokenSource();
            var closed = false;
            var assembling = System.Diagnostics.Stopwatch.StartNew();
            var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            dlg.Closed += (_, _) =>
            {
                closed = true;
                cancel.Cancel();
                tick.Stop();
                run.BeginAnimation(TranslateTransform.XProperty, null);
            };
            tick.Tick += (_, _) => detail.Text = L.F("{0} s · this can take up to a minute", (int)assembling.Elapsed.TotalSeconds);
            void Show(Updater.Progress p)
            {
                if (closed) return;
                if (p.Stage == Updater.Stage.Assembling)
                {
                    if (band.Visibility == Visibility.Visible) return;
                    status.Text = L.T("Preparing the update…");
                    fill.ScaleX = 0;
                    band.Visibility = Visibility.Visible;
                    if (Motion.Enabled) run.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-120, Math.Max(200, bar.ActualWidth), TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever });
                    assembling.Restart();
                    tick.Start();
                    return;
                }
                band.Visibility = Visibility.Collapsed;
                run.BeginAnimation(TranslateTransform.XProperty, null);
                tick.Stop();
                if (p.Stage == Updater.Stage.Installing)
                {
                    fill.ScaleX = 1;
                    status.Text = L.T("Installing, Pylon will restart…");
                    detail.Text = "";
                    return;
                }
                fill.ScaleX = Math.Clamp(p.Fraction, 0, 1);
                status.Text = L.F("Downloading the update… {0}%", (int)(p.Fraction * 100));
                var left = p.BytesPerSecond > 1 ? (p.Total - p.Done) / p.BytesPerSecond : -1;
                detail.Text = p.Total <= 0 ? "" : $"{Mb(p.Done)} / {Mb(p.Total)}" +
                    (p.BytesPerSecond > 1 ? $" · {Mb((long)p.BytesPerSecond)}/{L.T("s")}" : "") +
                    (left >= 0 ? " · " + L.F("about {0} left", left < 60 ? L.F("{0} s", (int)left + 1) : L.F("{0} min", (int)(left / 60) + 1)) : "");
            }
            dlg._work = async () =>
            {
                if (!dlg.SaveBtn.IsEnabled || closed) return;
                dlg.SaveBtn.IsEnabled = false;
                dlg.CancelBtn.Content = L.T("Cancel");
                progress.Visibility = Visibility.Visible;
                status.Text = L.T("Downloading the update…");
                detail.Text = "";
                fill.ScaleX = 0;
                try
                {
                    await download(new Progress<Updater.Progress>(Show), cancel.Token);
                    if (!closed && !cancel.IsCancellationRequested) dlg.DialogResult = true;
                }
                catch (OperationCanceledException) when (closed) { }
                catch (Exception e)
                {
                    if (closed) return;
                    tick.Stop();
                    band.Visibility = Visibility.Collapsed;
                    status.Text = L.T("The update couldn't be downloaded. Try again later.");
                    run.BeginAnimation(TranslateTransform.XProperty, null);
                    detail.Text = "";
                    ErrorLog.Note("update download", e.ToString());
                    dlg.SaveBtn.IsEnabled = true;
                    dlg.CancelBtn.Content = L.T("Later");
                    dlg.SaveBtn.Focus();
                }
            };
        }
        return dlg.Run(() => true);
    }

    /// <summary>The first web page played: may Pylon fetch yt-dlp?</summary>
    public static bool OfferYtDlp(Window owner) => OfferTool(owner, "yt-dlp", "Play videos from websites",
        "YouTube, Twitch, VK, Rutube, SoundCloud and about 1,800 other sites play through yt-dlp, a free open-source tool. Pylon can download it now (about 18 MB from github.com/yt-dlp) and keep it up to date.");

    /// <summary>Pick one of several lines (a button each); -1 when cancelled.</summary>
    public static int Choose(Window owner, string title, string heading, IReadOnlyList<string> options, string text = "")
    {
        var chosen = -1;
        DialogWindow? dlg = null;
        var list = new StackPanel();
        for (var i = 0; i < options.Count; i++)
        {
            var k = i;
            var b = new Button
            {
                Content = new TextBlock { Text = options[i], TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 560 },
                Style = (Style)Application.Current.FindResource("SecondaryButton"), HorizontalAlignment = HorizontalAlignment.Stretch,
                Height = 36, Margin = new Thickness(0, 0, 0, 6),
            };
            b.Click += (_, _) => { chosen = k; dlg!.DialogResult = true; };
            list.Children.Add(b);
        }
        dlg = new DialogWindow(owner, title, Stack(Section(L.T(heading), text.Length > 0 ? L.T(text) : ""), new ScrollViewer { Content = list, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Spacer(8))) { Width = 640 };
        dlg.SaveBtn.Visibility = Visibility.Collapsed;
        dlg.Run(() => true);
        return chosen;
    }

    /// <summary>
    /// "Find music on this computer": the drives are searched while the dialog is open (closing it stops the search), the
    /// folders found are listed with a switch each; returns the ones left on, or null.
    /// </summary>
    public static List<string>? FindMusic(Window owner)
    {
        var status = new TextBlock { Text = L.T("Looking through your drives…"), FontSize = 13, Foreground = R("FgA3"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 10) };
        var list = new StackPanel();
        var picks = new List<(CheckBox Box, string Folder)>();
        var dlg = new DialogWindow(owner, "Find music", Stack(
            Section(L.T("Music on this computer"), L.T("Folders with songs on your drives (programs, games and Windows are skipped). The ones left on are added to Music.")),
            status, new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, Spacer(10))) { Width = 680 };
        dlg.SaveBtn.Content = L.T("Add");
        var cts = new CancellationTokenSource();
        dlg.Closed += (_, _) => cts.Cancel();
        dlg.Loaded += async (_, _) =>
        {
            List<(string Folder, int Songs)> found;
            try { found = await Task.Run(() => Library.FindMusicFolders(new Progress<string>(d => status.Text = d), cts.Token)); }
            catch (OperationCanceledException) { return; }
            status.Text = found.Count == 0 ? L.T("No new folders with music found.") : L.F("Found {0} folders with music.", found.Count);
            foreach (var (folder, songs) in found)
            {
                var box = new CheckBox { Style = (Style)Application.Current.FindResource("ToggleSwitch"), IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
                box.Checked += (_, _) => dlg.Revalidate();
                box.Unchecked += (_, _) => dlg.Revalidate();
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children =
                {
                    new TextBlock { Text = folder, FontSize = 14, Foreground = R("FgA0"), TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = L.F("{0} songs", songs), FontSize = 12, Foreground = R("FgA3") },
                } };
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                DockPanel.SetDock(box, Dock.Right);
                row.Children.Add(box);
                row.Children.Add(text);
                list.Children.Add(row);
                picks.Add((box, folder));
            }
            dlg.Revalidate();
        };
        return dlg.Run(() => picks.Any(p => p.Box.IsChecked == true)) ? [.. picks.Where(p => p.Box.IsChecked == true).Select(p => p.Folder)] : null;
    }

    /// <summary>"Pylon needs X for this: download it?" True = yes.</summary>
    public static bool OfferTool(Window owner, string tool, string heading, string text)
    {
        var dlg = new DialogWindow(owner, tool, Stack(Section(L.T(heading), L.T(text)), Spacer(10))) { Width = 560 };
        dlg.CancelBtn.Content = L.T("Not now");
        dlg.SaveBtn.Content = L.T("Download");
        return dlg.Run(() => true);
    }

    /// <summary>Release notes carry both languages, marked "&lt;!-- ru --&gt;" and "&lt;!-- en --&gt;": keep the one the interface uses.</summary>
    static string LocalNotes(string md)
    {
        var ru = md.IndexOf("<!-- ru -->", StringComparison.Ordinal);
        var en = md.IndexOf("<!-- en -->", StringComparison.Ordinal);
        if (ru < 0 || en < 0) return md;
        var (from, to) = L.Ru ? (ru, en > ru ? en : md.Length) : (en, ru > en ? ru : md.Length);
        return md[(from + 11)..to].Trim();
    }

    /// <summary>GitHub release notes are Markdown: drop heading marks and emphasis, turn list items into bullets.</summary>
    static string PlainNotes(string md) => string.Join("\n", md.Replace("\r\n", "\n").Split('\n')
        .Select(l => System.Text.RegularExpressions.Regex.Replace(l.TrimEnd(), @"^#+\s*", ""))
        .Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"^\s*[*-]\s+", "• "))
        .Select(l => l.Replace("**", "").Replace("`", ""))).Trim();

    // ───────── About ─────────

    public static void About(Window owner, string libVlcVersion)
    {
        var logo = new Icon { Glyph = "logo", Tint = "@FgA0", Width = 72, Height = 72, Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Top };
        var text = Stack(
            new TextBlock { Text = "Pylon", FontSize = 22, Foreground = R("FgA0") },
            new TextBlock { Text = L.T("A VLC redesign built on libVLC"), FontSize = 14, Foreground = R("Accent"), Margin = new Thickness(0, 4, 0, 14) },
            new TextBlock { Text = $"{L.T("Player")} {typeof(DialogWindow).Assembly.GetName().Version?.ToString(3)}  ·  libVLC {libVlcVersion.Split(' ')[0]}", FontSize = 14, Foreground = R("FgA2") },
            new TextBlock
            {
                Text = L.T("Free software under the GPL-3.0. Playback by libVLC from VideoLAN (LGPL-2.1); VLC is a trademark of VideoLAN and Pylon is not affiliated with it. Interface based on Juxtopposed's \"VLC Redesign\" (Figma Community) — thank you! Icons: Phosphor (MIT). Radio directory: radio-browser.info."),
                FontSize = 13, Foreground = R("FgA3"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), LineHeight = 21,
            });
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(logo, Dock.Left);
        row.Children.Add(logo);
        row.Children.Add(text);
        var dlg = new DialogWindow(owner, "About Pylon", row) { Width = 620 };
        dlg.CancelBtn.Visibility = Visibility.Collapsed;
        dlg.SaveBtn.Content = L.T("Close");
        dlg.Run(() => true);
    }

    // ───────── Add Subtitles (mockup: target "to this file / folder", origin, file list) ─────────

    public static Dictionary<string, List<string>>? AddSubtitles(Window owner, string video)
    {
        var subs = new List<string>();
        var dir = Path.GetDirectoryName(video) ?? "";
        var videos = Directory.Exists(dir) ? Library.MediaFiles(dir).Where(Library.IsVideo).ToList() : [video];
        var target = new ComboBox { Style = (Style)Application.Current.FindResource("Dropdown"), Width = 240, ItemsSource = new[] { L.T("To this file"), L.T("To this folder") }, SelectedIndex = 0 };

        var mapping = new StackPanel();
        var dropText = new TextBlock { Foreground = R("FgA4"), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center };
        var drop = new Border
        {
            Height = 110, CornerRadius = new CornerRadius(6), Background = R("BgB2"), Cursor = Cursors.Hand, AllowDrop = true, Margin = new Thickness(0, 16, 0, 16),
            BorderBrush = new VisualBrush(new Rectangle { Stroke = R("DividerBright"), StrokeThickness = 2, StrokeDashArray = [3, 2], Width = 676, Height = 110, RadiusX = 6, RadiusY = 6 }),
            BorderThickness = new Thickness(2), Child = dropText,
        };

        Dictionary<string, List<string>> Map()
        {
            if (target.SelectedIndex == 0) return new() { [video] = subs.ToList() };
            // folder: pair each subtitle with the video sharing its episode tag (S01E02 / 1x02 / trailing number) or name
            var map = new Dictionary<string, List<string>>();
            foreach (var s in subs)
            {
                var v = videos.FirstOrDefault(x => Tag(x) is { } t && t == Tag(s))
                        ?? videos.FirstOrDefault(x => Path.GetFileNameWithoutExtension(s).StartsWith(Path.GetFileNameWithoutExtension(x), StringComparison.OrdinalIgnoreCase));
                if (v != null) (map.TryGetValue(v, out var l) ? l : map[v] = []).Add(s);
            }
            return map;
        }

        var section = Section("Add subtitles", "");

        void Refresh()
        {
            ((TextBlock)section.Children[1]).Text = target.SelectedIndex == 0 ? Path.GetFileName(video) : dir;
            dropText.Text = subs.Count == 0 ? L.T("Drag subtitle files here or click to select them.") : L.F("{0} subtitle file(s) — click to add more.", subs.Count);
            mapping.Children.Clear();
            var map = Map();
            foreach (var v in target.SelectedIndex == 0 ? [video] : videos)
            {
                var row = Columns(new TextBlock { Text = Path.GetFileName(v), FontSize = 14, Foreground = R("FgA2"), TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = "←", FontSize = 14, Foreground = R("FgA4"), HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = map.TryGetValue(v, out var l) ? string.Join(", ", l.Select(Path.GetFileName)) : "—", FontSize = 14, Foreground = map.ContainsKey(v) ? R("Accent") : R("FgA4"), TextTrimming = TextTrimming.CharacterEllipsis });
                row.Margin = new Thickness(0, 0, 0, 6);
                mapping.Children.Add(row);
            }
        }

        DialogWindow? dlg = null;
        drop.MouseLeftButtonUp += (_, _) =>
        {
            var ofd = new OpenFileDialog { Multiselect = true, InitialDirectory = dir, Filter = "Subtitles|*.srt;*.ass;*.ssa;*.vtt;*.sub;*.idx;*.smi|All files|*.*" };
            if (ofd.ShowDialog(dlg) == true) { subs.AddRange(ofd.FileNames); Refresh(); }
        };
        drop.Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) { subs.AddRange(f); Refresh(); } };
        target.SelectionChanged += (_, _) => Refresh();
        Refresh();

        var options = new StackPanel { Orientation = Orientation.Horizontal, Children = { target } };
        var body = Stack(section, options, drop,
            new ScrollViewer { MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = mapping }, Spacer(10));
        dlg = new DialogWindow(owner, "Add subtitles", body) { Width = 1080 };
        return dlg.Run(() => subs.Count > 0) ? Map() : null;

        static string? Tag(string path)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var m = System.Text.RegularExpressions.Regex.Match(name, @"[Ss](\d{1,2})[Ee](\d{1,3})|(\d{1,2})x(\d{2,3})");
            if (m.Success) return m.Groups[1].Success ? $"{int.Parse(m.Groups[1].Value)}-{int.Parse(m.Groups[2].Value)}" : $"{int.Parse(m.Groups[3].Value)}-{int.Parse(m.Groups[4].Value)}";
            var n = System.Text.RegularExpressions.Regex.Match(name, @"(\d+)\D*$");
            return n.Success ? "n" + int.Parse(n.Groups[1].Value) : null;
        }
    }

    // ───────── building blocks ─────────

    static SolidColorBrush Brush(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    static Brush R(string key) => (Brush)Application.Current.FindResource(key); // current theme brush

    static TextBox Input(string placeholder, string text = "") =>
        new() { Style = (Style)Application.Current.FindResource("Input"), Tag = L.T(placeholder), Text = text, Height = 41 };

    static StackPanel Section(string heading, string hint) => new()
    {
        Margin = new Thickness(0, 0, 0, 20),
        Children =
        {
            new TextBlock { Text = L.T(heading), FontSize = 16, Foreground = Brush("#C6C6C6"), LineHeight = 28 },
            new TextBlock { Text = L.T(hint), FontSize = 14, Foreground = Brush("#6B6B6B"), LineHeight = 24.5, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap },
        },
    };

    static Border Divider() => new() { Height = 1, Background = Brush("#222222") };
    static FrameworkElement Spacer(double h) => new Border { Height = h };

    static StackPanel Stack(params UIElement[] children)
    {
        var s = new StackPanel();
        foreach (var c in children) s.Children.Add(c);
        return s;
    }

    static T? FindFirst<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) return t;
            if (FindFirst<T>(c) is { } found) return found;
        }
        return null;
    }
}
