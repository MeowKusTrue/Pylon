using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Notes = System.Collections.Generic.List<(System.Version Version, System.Collections.Generic.List<string> Items)>;

namespace Pylon;

/// <summary>The update card in the bottom right corner of the window: offer, download, ready, error, "updated" and short notes. Never takes focus.</summary>
public sealed class UpdateToast
{
    enum State { Available, Downloading, Ready, Installing, Error, Updated, Info }

    const double Room = 40;

    static UpdateToast? _cur;
    static string _closedTag = "";

    public static bool Active => _cur is { _state: not (State.Updated or State.Info) };

    readonly Window _win;
    readonly Func<bool> _blocked;
    readonly Action _quit;
    readonly Corner _popup = new();
    readonly Border _card;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };
    Updater.Release? _r;
    Notes _notes = [];
    State _state;
    bool _expanded, _hidden, _force, _silent, _inPlace, _disposed, _auto;
    CancellationTokenSource? _cts;
    string _title = "", _sub = "", _reason = "", _ver = "";
    double _ttl;
    DateTime _until;
    Updater.Progress? _p;
    TextBlock? _doneText, _pctText;
    ScaleTransform? _fill;

    static SolidColorBrush R(string key) => (SolidColorBrush)Application.Current.FindResource(key);
    static SolidColorBrush Tint(string key, double opacity) => new(R(key).Color) { Opacity = opacity };

    UpdateToast(Window win, Func<bool> blocked, Action quit)
    {
        (_win, _blocked, _quit) = (win, blocked, quit);
        _card = new Border
        {
            Width = 352, CornerRadius = new CornerRadius(16), Padding = new Thickness(16), Margin = new Thickness(Room),
            Background = R("MenuBg"), BorderBrush = Tint("FgA0", 0.12), BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 14, Direction = 270, Opacity = 0.5 },
        };
        TextElement.SetFontFamily(_card, win.FontFamily);
        TextElement.SetFontSize(_card, 13);
        TextElement.SetForeground(_card, R("FgA0"));
        _popup.Content = _card;
        _popup.Opened += (_, _) => Motion.Pop(_card, dy: 8, scale: 0.97, origin: new Point(1, 1));
        _tick.Tick += (_, _) =>
        {
            if (_until != default && DateTime.UtcNow > _until) Close();
            else Refresh();
        };
    }

    void Start()
    {
        _cur = this;
        _tick.Start();
        Refresh();
    }

    void Nudge() => _popup.Place();

    void Refresh()
    {
        if (_disposed) return;
        var show = !_hidden && (_force || (!_blocked() && !Corner.Busy()));
        if (show && _ttl > 0 && _until == default) _until = DateTime.UtcNow.AddSeconds(_ttl);
        if (_popup.IsOpen != show) _popup.IsOpen = show;
    }

    void Close()
    {
        if (_disposed) return;
        _disposed = true;
        _tick.Stop();
        _cts?.Cancel();
        _popup.IsOpen = false;
        _popup.Close();
        if (_cur == this) _cur = null;
    }

    public static void Reveal()
    {
        if (_cur == null) return;
        _cur._hidden = false;
        _cur._silent = false;
        _cur.Refresh();
    }

    public static bool Muted(Updater.Release r) =>
        r.Tag == _closedTag || Settings.Str("app.skipversion") == r.Tag
        || (DateTime.TryParse(Settings.Str("app.updatelater"), null, DateTimeStyles.RoundtripKind, out var t)
            && DateTime.UtcNow - t.ToUniversalTime() is { } d && d >= TimeSpan.Zero && d < TimeSpan.FromDays(1));

    public static void Offer(Window win, Updater.Release r, Notes notes, bool inPlace, bool ahead, Func<bool> blocked, Action quit)
    {
        _cur?.Close();
        var t = new UpdateToast(win, blocked, quit) { _r = r, _notes = notes, _inPlace = inPlace, _ver = r.Version.ToString(3), _state = State.Available };
        if (ahead) t._hidden = true;
        t.Start();
        if (ahead) t.Download(true);
        else t.Render();
    }

    public static void ShowInfo(Window win, string title, string sub)
    {
        _cur?.Close();
        var t = new UpdateToast(win, () => false, () => { }) { _title = title, _sub = sub, _state = State.Info, _ttl = 5 };
        t.Render();
        t.Start();
    }

#if DEBUG
    public static FrameworkElement? DebugCard => _cur?._card;

    public static void Demo(Window win, string arg)
    {
        _cur?.Close();
        var all = arg.EndsWith("-all");
        var v = Updater.Current;
        var t = new UpdateToast(win, () => false, () => { })
        {
            _force = true, _expanded = all, _inPlace = true, _ver = v.ToString(3), _notes = Updater.Installed(new Version(2, 3, 9)),
            _r = new Updater.Release(v, $"v{v.ToString(3)}", "", "velopack", "https://github.com/MeowKusTrue/Pylon/releases"),
            _p = new Updater.Progress(Updater.Stage.Downloading, 0.42, 4_700_000, 11_200_000, 2_400_000),
        };
        t._state = arg.Replace("-all", "") switch
        {
            "downloading" => State.Downloading,
            "ready" => State.Ready,
            "error" => State.Error,
            "updated" => State.Updated,
            _ => State.Available,
        };
        t._reason = L.T("No connection to GitHub. Check your internet.");
        t.Render();
        t.Start();
    }
#endif

    static string Reason(Exception e) =>
        e is IOException ? "Not enough disk space or no access to the folder."
        : e is System.Net.Http.HttpRequestException or TimeoutException ? "No connection to GitHub. Check your internet."
        : "Something went wrong while downloading.";

    async void Download(bool silent, bool auto = false)
    {
        if (_r == null) return;
        _silent = silent;
        _auto = auto;
        _cts = new CancellationTokenSource();
        _p = null;
        _state = State.Downloading;
        _expanded = false;
        Render();
        var stage = Updater.CanStage;
        try
        {
            await Updater.DownloadAndRunAsync(_r, new Progress<Updater.Progress>(p => { _p = p; ShowProgress(); }), _cts.Token, apply: !stage);
        }
        catch (OperationCanceledException)
        {
            if (_disposed) return;
            _state = State.Available;
            _hidden = false;
            Render();
            Refresh();
            return;
        }
        catch (Exception e)
        {
            ErrorLog.Note("update download", e.ToString());
            if (_disposed) return;
            if (_silent) { Close(); return; }
            _reason = L.T(Reason(e));
            _state = State.Error;
            Render();
            Refresh();
            return;
        }
        if (_disposed) return;
        if (!stage) { _quit(); return; }
        if (_auto && !_hidden) { RestartNow(); return; }
        _state = State.Ready;
        _silent = false;
        _hidden = false;
        Render();
        Refresh();
    }

    void ShowProgress()
    {
        if (_disposed || _doneText == null || _pctText == null || _fill == null) return;
        if (_p is not { } p)
        {
            _doneText.Text = L.T("Downloading the update…");
            _pctText.Text = "0%";
            _fill.ScaleX = 0;
            return;
        }
        if (p.Stage != Updater.Stage.Downloading)
        {
            _doneText.Text = L.T(p.Stage == Updater.Stage.Assembling ? "Assembling…" : "Installing…");
            _pctText.Text = "";
            _fill.ScaleX = 1;
            return;
        }
        _doneText.Text = p.Total > 0 ? L.F("Downloaded {0} of {1}", DialogWindow.Mb(p.Done), DialogWindow.Mb(p.Total)) : L.T("Downloading the update…");
        _pctText.Text = $"{(int)(p.Fraction * 100)}%";
        _fill.ScaleX = Math.Clamp(p.Fraction, 0, 1);
    }

    void Later() { Settings.Set("app.updatelater", DateTime.UtcNow.ToString("o")); Close(); }
    void Skip() { Settings.Set("app.skipversion", _r!.Tag); Close(); }

    void RestartNow()
    {
        _state = State.Installing;
        Render();
        Refresh();
        _card.Dispatcher.BeginInvoke(new Action(async () =>
        {
            var ok = await Task.Run(() => Updater.Apply(true));
            if (_disposed) return;
            if (ok) { _quit(); return; }
            _reason = L.T("Couldn't start the update");
            _state = State.Error;
            Render();
            Refresh();
        }), DispatcherPriority.Background);
    }

    void Dismiss()
    {
        if (_state == State.Installing) return;
        if (_state is State.Downloading or State.Ready) { _hidden = true; Refresh(); return; }
        if (_r != null) _closedTag = _r.Tag;
        Close();
    }

    void Render()
    {
        var (glyph, tint) = _state switch { State.Updated or State.Info => ("check", "@Accent"), State.Error => ("x", "@FgA0"), _ => ("arrow-circle-up-duotone", "@Accent") };
        var cur = Updater.Current.ToString(3);
        var (title, sub) = _state switch
        {
            State.Available => (L.F("Version {0} is out", _ver), Updater.DownloadSize > 0 ? L.F("You have {0}, download {1}", cur, DialogWindow.Mb(Updater.DownloadSize)) : L.F("You have version {0}.", cur)),
            State.Downloading => (L.F("Downloading {0}", _ver), L.T("You can keep working")),
            State.Ready => (L.F("Version {0} is ready", _ver), L.T("Restart takes about 10 seconds")),
            State.Installing => (L.T("Restarting…"), L.T("Pylon closes and opens again by itself")),
            State.Error => (L.T("Couldn't download"), _reason),
            State.Updated => (L.F("Pylon updated to {0}", _ver), L.T("Your settings and library are in place")),
            _ => (_title, _sub),
        };

        var texts = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.Medium, Foreground = R("FgA0"), TextWrapping = TextWrapping.Wrap });
        if (sub.Length > 0) texts.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = R("FgA2"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        var close = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Top,
            Child = new Icon { Glyph = "x", Tint = "@FgA2", Width = 14, Height = 14 },
        };
        close.MouseEnter += (_, _) => close.Background = Tint("FgA0", 0.08);
        close.MouseLeave += (_, _) => close.Background = Brushes.Transparent;
        close.MouseLeftButtonUp += (_, e) => { e.Handled = true; Dismiss(); };
        var tile = new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Top, Background = Tint("Accent", 0.14),
            Child = new Icon { Glyph = glyph, Tint = tint, Width = 20, Height = 20 },
        };
        var head = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        Grid.SetColumn(texts, 1);
        Grid.SetColumn(close, 2);
        head.Children.Add(tile);
        head.Children.Add(texts);
        head.Children.Add(close);

        var body = new StackPanel { Children = { head } };
        _doneText = _pctText = null;
        _fill = null;
        var total = _notes.Sum(n => n.Items.Count);
        if (_state is State.Available or State.Ready or State.Updated && total > 0) body.Children.Add(NotesView(total));
        var row = new WrapPanel { Margin = new Thickness(0, 8, 0, -8) };
        switch (_state)
        {
            case State.Available:
                row.Children.Add(_inPlace ? Btn("Update", 0, () => Download(false, true)) : Btn("Download", 0, () => { Updater.OpenPage(_r!); Close(); }));
                row.Children.Add(Btn("Later", 1, Later));
                row.Children.Add(Btn("Skip", 2, Skip));
                break;
            case State.Downloading:
                body.Children.Add(ProgressView());
                row.Children.Add(Btn("Cancel download", 1, () => _cts?.Cancel()));
                break;
            case State.Ready:
                row.Children.Add(Btn("Restart", 0, RestartNow));
                row.Children.Add(Btn("On exit", 1, () => { Updater.Apply(false); _closedTag = _r!.Tag; Close(); }));
                row.Children.Add(Btn("Skip", 2, Skip));
                break;
            case State.Error:
                if (_p is { Total: > 0 } p) body.Children.Add(new TextBlock { Text = L.F("Downloaded {0} of {1}", DialogWindow.Mb(p.Done), DialogWindow.Mb(p.Total)), FontSize = 12, Foreground = R("FgA2"), Margin = new Thickness(0, 12, 0, 0) });
                row.Children.Add(Btn("Retry", 0, () => Download(false, true)));
                row.Children.Add(Btn("Release page", 1, () => Updater.OpenPage(_r!)));
                break;
            case State.Updated:
                if (total > 3 && !_expanded) row.Children.Add(Btn("What's new", 0, () => { _expanded = true; Render(); }));
                row.Children.Add(Btn("Close", total > 3 && !_expanded ? 1 : 0, Close));
                break;
        }
        if (row.Children.Count > 0) body.Children.Add(row);
        _card.Child = body;
        if (_popup.IsOpen) _card.Dispatcher.BeginInvoke(new Action(Nudge), DispatcherPriority.Loaded);
        ShowProgress();
    }

    static UIElement Item(string text)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 6), ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
        g.Children.Add(new Ellipse { Width = 5, Height = 5, Fill = R("Accent"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 7, 10, 0) });
        var t = new TextBlock { Text = text, FontSize = 13, Foreground = R("FgA1"), TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        return g;
    }

    UIElement NotesView(int total)
    {
        var box = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        if (!_expanded)
        {
            foreach (var t in _notes.SelectMany(n => n.Items).Take(3)) box.Children.Add(Item(t));
            if (total > 3)
            {
                var more = new TextBlock { Text = L.F("More changes: {0}", total - 3), FontSize = 12, Foreground = R("Accent"), Cursor = Cursors.Hand, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
                more.MouseLeftButtonUp += (_, e) => { e.Handled = true; _expanded = true; Render(); };
                box.Children.Add(more);
            }
            return box;
        }
        var list = new StackPanel();
        foreach (var (v, items) in _notes)
        {
            if (_notes.Count > 1) list.Children.Add(new TextBlock { Text = L.F("Version {0}", v.ToString(3)), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = R("FgA2"), Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 8, 0, 6) });
            foreach (var t in items) list.Children.Add(Item(t));
        }
        box.Children.Add(new ScrollViewer { MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });
        return box;
    }

    UIElement ProgressView()
    {
        _doneText = new TextBlock { FontSize = 12, Foreground = R("FgA2"), VerticalAlignment = VerticalAlignment.Center };
        _pctText = new TextBlock { FontSize = 12, FontFamily = new FontFamily("Consolas"), Foreground = R("FgA0"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        _fill = new ScaleTransform(0, 1);
        var bar = new Grid { Height = 4, Margin = new Thickness(0, 8, 0, 0), Children =
        {
            new Border { Background = Tint("FgA0", 0.1), CornerRadius = new CornerRadius(2) },
            new Border { Background = R("Accent"), CornerRadius = new CornerRadius(2), RenderTransform = _fill, RenderTransformOrigin = new Point(0, 0.5) },
        } };
        return new StackPanel { Margin = new Thickness(0, 14, 0, 0), Children = { new Grid { Children = { _doneText, _pctText } }, bar } };
    }

    static Border Btn(string text, int kind, Action click)
    {
        var (bg, over, fg) = kind switch
        {
            0 => (R("Accent"), R("Accent"), R("OnAccent")),
            1 => (Tint("FgA0", 0.08), Tint("FgA0", 0.14), R("FgA0")),
            _ => ((SolidColorBrush)Brushes.Transparent, Tint("FgA0", 0.06), R("FgA2")),
        };
        var b = new Border
        {
            Height = 34, CornerRadius = new CornerRadius(9), Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 8, 8), Background = bg, Cursor = Cursors.Hand,
            Child = new TextBlock { Text = L.T(text), FontSize = 13, FontWeight = FontWeights.Medium, Foreground = fg, VerticalAlignment = VerticalAlignment.Center },
        };
        b.MouseEnter += (_, _) => { if (kind == 0) b.Opacity = 0.88; else b.Background = over; };
        b.MouseLeave += (_, _) => { b.Opacity = 1; b.Background = bg; };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }
}

sealed class Corner : Window
{
    const double Room = 40;
    bool _open;

    public Corner()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        SizeChanged += (_, _) => Place();
        SourceInitialized += (_, _) =>
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x00000080);
        };
    }

    public bool IsOpen
    {
        get => _open;
        set
        {
            if (_open == value) return;
            _open = value;
            if (value) { Place(); Show(); Place(); Opened?.Invoke(this, EventArgs.Empty); }
            else Hide();
        }
    }

    public event EventHandler? Opened;

    public void Place()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - ActualWidth + Room - 12;
        Top = wa.Bottom - ActualHeight + Room - 12;
    }

    public static bool Busy() => SHQueryUserNotificationState(out var s) == 0 && s is 2 or 3 or 4 or 6;

    [System.Runtime.InteropServices.DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr h, int i);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr h, int i, int v);
}
