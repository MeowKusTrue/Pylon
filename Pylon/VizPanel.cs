using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pylon;

/// <summary>The "Visualization" card: a picture of every full-screen style, the cover, the bars under it, and fine tuning. Everything applies at once.</summary>
public static class VizPanel
{
    static readonly string[] Keys = ["ui.scene", "ui.spectrumstyle", "ui.sceneopacity", "ui.scenegain", "ui.scenefps", "ui.scenequality", "ui.scenecolors", "ui.scenecover"];
    static readonly Dictionary<string, string> About = new()
    {
        ["Off"] = "Only the cover",
        ["Plasma"] = "A soft glow to the beat",
        ["Sphere"] = "A glass sphere with ribbons",
        ["Cloud"] = "Thick smoke inside a ball",
        ["Vibe"] = "Waves of color around the cover",
        ["Rays"] = "Light from above and dust",
        ["Aura"] = "Soft layers of the cover's colors",
        ["Bio"] = "A living outline",
        ["Wave"] = "Thin lines",
        ["Bloom"] = "Petals around the cover",
    };
    static readonly Dictionary<string, string> StyleNames = new()
    {
        ["legacy"] = "Original colors", ["cover"] = "Whole cover", ["vivid"] = "Vivid", ["soft"] = "Pastel", ["deep"] = "Deep", ["near"] = "Neighbors",
        ["duo"] = "Contrast", ["main"] = "Main color", ["second"] = "Second color", ["white"] = "White", ["black"] = "Black",
    };
    static readonly Dictionary<string, BitmapImage> Shots = new();
    static Popup? _open;
    static bool _more;

    static Brush Shot(string style)
    {
        if (style == "Off" || !About.ContainsKey(style)) return new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0D));
        if (!Shots.TryGetValue(style, out var image)) image = Shots[style] = new BitmapImage(new Uri($"pack://application:,,,/Assets/Viz/{style}.jpg"));
        return new ImageBrush(image) { Stretch = Stretch.UniformToFill };
    }

    public static void Show(FrameworkElement anchor, PlacementMode placement)
    {
        if (_open is { IsOpen: true }) _open.IsOpen = false;
        static Style St(string key) => (Style)Application.Current.FindResource(key);
        static SolidColorBrush White(byte a) => new(Color.FromArgb(a, 255, 255, 255));
        var accent = (Brush)Application.Current.FindResource("Accent");
        var win = Window.GetWindow(anchor);
        var panel = new StackPanel();
        var card = new Border
        {
            Width = 440, CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 4, 16, 14), Margin = new Thickness(16, 0, 16, 20),
            Background = new SolidColorBrush(Color.FromArgb(0xF7, 0x16, 0x16, 0x18)), BorderBrush = White(30), BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 6, Direction = 270, Opacity = 0.5 },
            Child = new ScrollViewer { MaxHeight = Math.Max(240, (win?.ActualHeight ?? 700) - 40), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel },
        };
        (card.Resources["FgA0"], card.Resources["FgA1"], card.Resources["FgA2"], card.Resources["FgA3"], card.Resources["Hover"]) = (White(245), White(204), White(179), White(128), White(36));
        (card.Resources["BgB1"], card.Resources["BgB2"]) = (new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)), new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3E)));
        System.Windows.Documents.TextElement.SetForeground(card, White(230));
        if (win != null) System.Windows.Documents.TextElement.SetFontFamily(card, win.FontFamily);
        System.Windows.Documents.TextElement.SetFontSize(card, 13);
        var popup = _open = new Popup { AllowsTransparency = true, StaysOpen = false, Child = card, PlacementTarget = anchor, Placement = placement };
        if (placement == PlacementMode.Bottom) popup.HorizontalOffset = anchor.ActualWidth - 472;

        var tiles = new List<(string Style, Border Frame, TextBlock Label)>();
        var hero = new Border { Height = 160, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 10, 0, 8) };
        var heroName = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold };
        var heroAbout = new TextBlock { FontSize = 12, Foreground = White(204) };
        var coverBox = new StackPanel();
        var paletteBox = new StackPanel();

        TextBlock Head(string text) => new() { Text = L.T(text), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = White(150), Margin = new Thickness(0, 12, 0, 6) };

        UniformGrid Segments((string Label, string Value)[] options, string current, Action<string> pick)
        {
            var grid = new UniformGrid { Rows = 1 };
            foreach (var (label, value) in options)
            {
                var rb = new RadioButton { Content = L.T(label), Style = St("Segment"), FontSize = 13, Tag = value, IsChecked = value == current };
                rb.Checked += (_, _) => pick(value);
                grid.Children.Add(rb);
            }
            return grid;
        }

        Grid Row(string text, FrameworkElement control)
        {
            var row = new Grid { Margin = new Thickness(0, 8, 0, 0), ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(130) }, new ColumnDefinition() } };
            row.Children.Add(new TextBlock { Text = L.T(text), VerticalAlignment = VerticalAlignment.Center, Foreground = White(179) });
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            return row;
        }

        Slider Knob(string key, double min, double max, double step)
        {
            var s = new Slider { Style = St("SettingsSlider"), Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 4, IsSnapToTickEnabled = true, TickFrequency = step, Value = Math.Clamp(Settings.Num(key), min, max), VerticalAlignment = VerticalAlignment.Center };
            s.ValueChanged += (_, e) => Settings.Set(key, Math.Round(e.NewValue / step) * step);
            return s;
        }

        StackPanel Tile(string style)
        {
            var frame = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(12), Padding = new Thickness(1), Child = new Border { Height = 64, CornerRadius = new CornerRadius(9), Background = Shot(style) } };
            var label = new TextBlock { Text = L.T(style), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
            var tile = new StackPanel { Margin = new Thickness(3, 0, 3, 8), Cursor = System.Windows.Input.Cursors.Hand, Background = Brushes.Transparent, Children = { frame, label } };
            tile.MouseLeftButtonUp += (_, _) => Settings.Set("ui.scene", style);
            tiles.Add((style, frame, label));
            return tile;
        }

        Brush Dot(string id)
        {
            if (id == "legacy") return new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2E));
            var colors = VizStyles.Current.FirstOrDefault(s => s.Id == id)?.Colors ?? [Colors.Gray];
            if (colors.Length == 1) return new SolidColorBrush(colors[0]);
            var fill = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            for (var i = 0; i < colors.Length; i++) fill.GradientStops.Add(new GradientStop(colors[i], i / (double)(colors.Length - 1)));
            return fill;
        }

        void FillPalette()
        {
            paletteBox.Children.Clear();
            var now = SceneView.Style;
            if (now == "Off" || !VizSurface.Looks.ContainsKey(now) || VizStyles.Current.Length == 0) return;
            var ids = new[] { "legacy" }.Concat(VizStyles.Current.Select(s => s.Id)).ToList();
            var stored = Settings.Str("ui.scenepalette") is { Length: > 0 } s0 ? s0 : "legacy";
            var shown = ids.Contains(stored) ? stored : ids[1];
            var name = new TextBlock { Text = L.T(StyleNames[shown]), FontSize = 12, Foreground = White(204), Margin = new Thickness(0, 6, 0, 0) };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var frame = new Border { Focusable = true, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(14), Padding = new Thickness(3), BorderBrush = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, Child = row };
            frame.GotKeyboardFocus += (_, _) => frame.BorderBrush = White(120);
            frame.LostKeyboardFocus += (_, _) => frame.BorderBrush = Brushes.Transparent;
            void Pick(string id) => Settings.Set("ui.scenepalette", id == "legacy" ? "" : id);
            foreach (var id in ids)
            {
                var dot = new Border
                {
                    Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(3, 0, 3, 0), Cursor = System.Windows.Input.Cursors.Hand,
                    Background = Dot(id), BorderThickness = new Thickness(2), BorderBrush = id == shown ? accent : White((byte)(id == "black" || id == "legacy" ? 90 : 0)),
                    ToolTip = L.T(StyleNames[id]),
                    Child = id == "legacy" ? new TextBlock { Text = "↺", FontSize = 13, Foreground = White(200), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null,
                };
                dot.MouseLeftButtonUp += (_, _) => { frame.Focus(); Pick(id); };
                row.Children.Add(dot);
            }
            frame.KeyDown += (_, e) =>
            {
                var step = e.Key == System.Windows.Input.Key.Right ? 1 : e.Key == System.Windows.Input.Key.Left ? -1 : 0;
                if (step == 0) return;
                e.Handled = true;
                Pick(ids[(ids.IndexOf(shown) + step + ids.Count) % ids.Count]);
            };
            paletteBox.Children.Add(Head("Color style"));
            paletteBox.Children.Add(frame);
            paletteBox.Children.Add(name);
        }

        void Mark()
        {
            var now = SceneView.Style;
            foreach (var (style, frame, label) in tiles)
            {
                frame.BorderBrush = style == now ? accent : Brushes.Transparent;
                label.Foreground = style == now ? White(255) : White(160);
            }
            FillPalette();
            hero.Background = Shot(now);
            heroName.Text = L.T(now);
            heroAbout.Text = L.T(About.GetValueOrDefault(now, ""));
            coverBox.Children.Clear();
            if (now == "Off") return;
            coverBox.Children.Add(Head("Cover"));
            coverBox.Children.Add(VizSurface.Looks.TryGetValue(now, out var look) && look.CoverInside
                ? Segments([("In the effect", "inside"), ("Separate", "square")], Settings.Str("ui.scenecover"), v => Settings.Set("ui.scenecover", v))
                : new TextBlock { Text = L.T("In this style the cover is always separate."), Foreground = White(150), TextWrapping = TextWrapping.Wrap });
        }

        void Build()
        {
            tiles.Clear();
            panel.Children.Clear();
            var top = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var reset = new Button { Style = St("FlatButton"), Content = L.T("Reset"), Padding = new Thickness(8, 4, 8, 4) };
            reset.Click += (_, _) =>
            {
                foreach (var k in Keys) Settings.Set(k, Settings.Find(k)!.Default);
                Settings.Set("ui.scenepalette", "");
                Build();
            };
            DockPanel.SetDock(reset, Dock.Right);
            top.Children.Add(reset);
            top.Children.Add(new TextBlock { Text = L.T("Visualization"), FontSize = 17, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(top);

            (heroName.Parent as Panel)?.Children.Clear();
            hero.Child = new Border { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12), Padding = new Thickness(12, 7, 12, 8), CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(Color.FromArgb(0xB8, 0, 0, 0)), Child = new StackPanel { Children = { heroName, heroAbout } } };
            panel.Children.Add(hero);

            var grid = new UniformGrid { Columns = 3, Margin = new Thickness(-3, 0, -3, 0) };
            foreach (var style in Settings.Find("ui.scene")!.Options) grid.Children.Add(Tile(style));
            panel.Children.Add(grid);
            panel.Children.Add(coverBox);
            panel.Children.Add(paletteBox);

            panel.Children.Add(Head("Under the cover"));
            panel.Children.Add(Segments([.. new[] { "Off", "Bars", "Mirror", "Wave", "Pulse" }.Select(v => (v, v))], Spectrum.Style, v => Settings.Set("ui.spectrumstyle", v)));

            var fine = new StackPanel
            {
                Visibility = _more ? Visibility.Visible : Visibility.Collapsed,
                Children =
                {
                    Row("Brightness", Knob("ui.sceneopacity", 0.2, 1, 0.05)),
                    Row("Sensitivity", Knob("ui.scenegain", 0.5, 2, 0.1)),
                    Row("Frames per second", Segments([("30", "30"), ("60", "60"), ("120", "120")], Settings.Str("ui.scenefps"), v => Settings.Set("ui.scenefps", v))),
                    Row("Quality", Segments([("Fast", "Fast"), ("Sharp", "Sharp")], Settings.Str("ui.scenequality"), v => Settings.Set("ui.scenequality", v))),
                    Row("Colors", Segments([("From cover", "cover"), ("Accent", "accent")], Settings.Str("ui.scenecolors"), v => Settings.Set("ui.scenecolors", v))),
                },
            };
            var more = new Button { Style = St("FlatButton"), Content = L.T("Fine tuning") + (_more ? "  ▴" : "  ▾"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(0, 6, 8, 6), Margin = new Thickness(0, 10, 0, 0) };
            more.Click += (_, _) =>
            {
                _more = !_more;
                fine.Visibility = _more ? Visibility.Visible : Visibility.Collapsed;
                more.Content = L.T("Fine tuning") + (_more ? "  ▴" : "  ▾");
            };
            panel.Children.Add(more);
            panel.Children.Add(fine);
            Mark();
        }

        void Changed(string key)
        {
            if (key is "ui.scene" or "ui.scenepalette" or "*") Mark();
        }

        Build();
        Settings.Changed += Changed;
        VizStyles.Changed += FillPalette;
        popup.Closed += (_, _) =>
        {
            Settings.Changed -= Changed;
            VizStyles.Changed -= FillPalette;
            if (_open == popup) _open = null;
        };
        popup.Opened += (_, _) => { if (Motion.ByPointer) Motion.Pop(card, dy: -6, scale: 0.97, origin: new Point(0.5, 0)); };
        popup.IsOpen = true;
    }
}
