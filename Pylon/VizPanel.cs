using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pylon;

/// <summary>The "Visualization" card: live previews of every full-screen style, the bars under the cover, brightness, sensitivity, frame rate, colors. Everything applies at once; previews run only while it is open.</summary>
public static class VizPanel
{
    static readonly string[] Keys = ["ui.scene", "ui.spectrumstyle", "ui.sceneopacity", "ui.scenegain", "ui.scenefps", "ui.scenequality", "ui.scenecolors", "ui.scenecover"];
    static Popup? _open;

    public static void Show(FrameworkElement anchor, PlacementMode placement, BitmapSource? cover, bool playing)
    {
        if (_open is { IsOpen: true }) _open.IsOpen = false;
        static Style St(string key) => (Style)Application.Current.FindResource(key);
        static SolidColorBrush White(byte a) => new(Color.FromArgb(a, 255, 255, 255));
        var accent = (Brush)Application.Current.FindResource("Accent");
        var win = Window.GetWindow(anchor);
        var panel = new StackPanel();
        var card = new Border
        {
            Width = 400, CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 4, 16, 14), Margin = new Thickness(16, 0, 16, 20),
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x1E, 0x1E, 0x22)), BorderBrush = White(30), BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 6, Direction = 270, Opacity = 0.5 },
            Child = new ScrollViewer { MaxHeight = Math.Max(240, (win?.ActualHeight ?? 700) - 40), VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = panel },
        };
        (card.Resources["FgA0"], card.Resources["FgA1"], card.Resources["FgA2"], card.Resources["FgA3"], card.Resources["Hover"]) = (White(245), White(204), White(179), White(128), White(36));
        (card.Resources["BgB1"], card.Resources["BgB2"]) = (new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)), new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3E)));
        System.Windows.Documents.TextElement.SetForeground(card, White(230));
        if (win != null) System.Windows.Documents.TextElement.SetFontFamily(card, win.FontFamily);
        System.Windows.Documents.TextElement.SetFontSize(card, 13);
        var popup = _open = new Popup { AllowsTransparency = true, StaysOpen = false, Child = card, PlacementTarget = anchor, Placement = placement };
        if (placement == PlacementMode.Bottom) popup.HorizontalOffset = anchor.ActualWidth - 432;

        var views = new List<SceneView>();
        var tiles = new List<(string Style, Border Frame)>();

        var scroll = (ScrollViewer)card.Child;
        void Cull()
        {
            var port = new Rect(0, 0, scroll.ViewportWidth, scroll.ViewportHeight);
            foreach (var v in views)
                v.Visibility = v.RenderSize.Height <= 0 || !v.IsDescendantOf(scroll) || port.IntersectsWith(v.TransformToAncestor(scroll).TransformBounds(new Rect(v.RenderSize))) ? Visibility.Visible : Visibility.Hidden;
        }
        scroll.ScrollChanged += (_, _) => Cull();

        void Stop()
        {
            foreach (var v in views) v.Detach();
            views.Clear();
            tiles.Clear();
        }

        void Head(string text) => panel.Children.Add(new TextBlock { Text = L.T(text), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = White(128), Margin = new Thickness(0, 12, 0, 6) });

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

        void Row(string text, FrameworkElement control)
        {
            var row = new Grid { Margin = new Thickness(0, 8, 0, 0), ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(120) }, new ColumnDefinition() } };
            row.Children.Add(new TextBlock { Text = L.T(text), VerticalAlignment = VerticalAlignment.Center, Foreground = White(179) });
            Grid.SetColumn(control, 1);
            row.Children.Add(control);
            panel.Children.Add(row);
        }

        Slider Knob(string key, double min, double max, double step)
        {
            var s = new Slider { Style = St("SettingsSlider"), Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 4, IsSnapToTickEnabled = true, TickFrequency = step, Value = Math.Clamp(Settings.Num(key), min, max), VerticalAlignment = VerticalAlignment.Center };
            s.ValueChanged += (_, e) => Settings.Set(key, Math.Round(e.NewValue / step) * step);
            return s;
        }

        StackPanel Tile(string style)
        {
            var host = new Grid();
            var box = new Border { Width = 86, Height = 70, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x18)), Clip = new RectangleGeometry(new Rect(0, 0, 86, 70), 8, 8), Child = host };
            if (VizSurface.Looks.TryGetValue(style, out var look))
            {
                var ac = (accent as SolidColorBrush)?.Color ?? Colors.Orange;
                var (a, b) = cover != null ? SceneView.Palette(cover, ac) : (ac, ac);
                var stops = new GradientStopCollection { new(a, 0), new(Color.FromArgb(150, b.R, b.G, b.B), 0.5), new(Color.FromArgb(0, b.R, b.G, b.B), 1) };
                host.Background = style == "Rays" ? new LinearGradientBrush(stops, 90) : new RadialGradientBrush(stops);
                if (cover != null) host.Children.Add(new Image { Source = cover, Width = 18, Height = 18, Opacity = look.CoverInside ? 0.6 : 1, Clip = look.CoverInside ? new EllipseGeometry(new Point(9, 9), 9, 9) : new RectangleGeometry(new Rect(0, 0, 18, 18), 3, 3), IsHitTestVisible = false });
            }
            else if (style != "Off")
            {
                var view = new SceneView { ForceStyle = style, MaxFps = 20, Cover = () => new Rect(34, 26, 18, 18) };
                view.SetCover(cover);
                host.Children.Add(view);
                if (cover != null) host.Children.Add(new Image { Source = cover, Width = 18, Height = 18, Clip = new RectangleGeometry(new Rect(0, 0, 18, 18), 3, 3), IsHitTestVisible = false });
                views.Add(view);
                if (playing) view.Active = true; else view.Idle = true;
            }
            var frame = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), Cursor = System.Windows.Input.Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Center, Child = box,
                BorderBrush = SceneView.Style == style ? accent : Brushes.Transparent };
            frame.MouseLeftButtonUp += (_, _) => Settings.Set("ui.scene", style);
            tiles.Add((style, frame));
            return new StackPanel { Children = { frame, new TextBlock { Text = L.T(style), FontSize = 11, Foreground = White(179), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 8) } } };
        }

        void Build()
        {
            Stop();
            panel.Children.Clear();
            var top = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var reset = new Button { Style = St("FlatButton"), Content = L.T("Reset"), Padding = new Thickness(8, 4, 8, 4) };
            reset.Click += (_, _) =>
            {
                foreach (var k in Keys) Settings.Set(k, Settings.Find(k)!.Default);
                Build();
            };
            DockPanel.SetDock(reset, Dock.Right);
            top.Children.Add(reset);
            top.Children.Add(new TextBlock { Text = L.T("Visualization"), FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            panel.Children.Add(top);

            Head("Behind the cover");
            var grid = new UniformGrid { Columns = 4 };
            foreach (var style in Settings.Find("ui.scene")!.Options) grid.Children.Add(Tile(style));
            panel.Children.Add(grid);

            Head("Under the cover");
            panel.Children.Add(Segments([.. new[] { "Off", "Bars", "Mirror", "Wave", "Pulse" }.Select(v => (v, v))], Spectrum.On ? Spectrum.Style : "Off", v =>
            {
                if (v != "Off" && Settings.Str("ui.spectrum") == "Off") Settings.Set("ui.spectrum", "Music");
                Settings.Set("ui.spectrumstyle", v);
            }));

            Head("Fine tuning");
            Row("Cover", Segments([("In the effect", "inside"), ("Separate", "square")], Settings.Str("ui.scenecover"), v => Settings.Set("ui.scenecover", v)));
            Row("Brightness", Knob("ui.sceneopacity", 0.2, 1, 0.05));
            Row("Sensitivity", Knob("ui.scenegain", 0.5, 2, 0.1));
            Row("Frames per second", Segments([("30", "30"), ("60", "60"), ("120", "120")], Settings.Str("ui.scenefps"), v => Settings.Set("ui.scenefps", v)));
            Row("Quality", Segments([("Fast", "Fast"), ("Sharp", "Sharp")], Settings.Str("ui.scenequality"), v => Settings.Set("ui.scenequality", v)));
            Row("Colors", Segments([("From cover", "cover"), ("Accent", "accent")], Settings.Str("ui.scenecolors"), v => Settings.Set("ui.scenecolors", v)));
        }

        void Changed(string key)
        {
            if (key is "ui.scene" or "*") foreach (var (style, frame) in tiles) frame.BorderBrush = style == SceneView.Style ? accent : Brushes.Transparent;
            if (key is "ui.scenefps" or "ui.scenegain" or "ui.scenecolors" or "*") foreach (var v in views) v.Restyle();
        }

        Build();
        Settings.Changed += Changed;
        popup.Closed += (_, _) =>
        {
            Settings.Changed -= Changed;
            Stop();
            if (_open == popup) _open = null;
        };
        popup.Opened += (_, _) => { if (Motion.ByPointer) Motion.Pop(card, dy: -6, scale: 0.97, origin: new Point(0.5, 0)); };
        popup.IsOpen = true;
    }
}
