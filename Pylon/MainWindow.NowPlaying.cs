using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Pylon;

/// <summary>The right-click menu of what plays now: a card with the song, quick tiles, then its own actions.</summary>
public partial class MainWindow
{
    static TextBlock Line(string text, string brush, double size, FontWeight? weight = null)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    static UIElement NowCard(ImageSource? cover, string title, string sub)
    {
        var art = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(0, 0, 12, 0), Child = new Image { Source = cover, Stretch = Stretch.UniformToFill } };
        art.SetResourceReference(Border.BackgroundProperty, "BgB2");
        var card = new DockPanel { Width = 300, Margin = new Thickness(8, 6, 8, 8) };
        DockPanel.SetDock(art, Dock.Left);
        card.Children.Add(art);
        card.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Line(title, "FgA0", 15, FontWeights.SemiBold), Line(sub, "FgA3", 12) } });
        return card;
    }

    UIElement NowTiles(params (string Glyph, string Label, string Tip, Action Act)[] tiles)
    {
        var grid = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 4) };
        foreach (var (glyph, label, tip, act) in tiles)
        {
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            panel.Children.Add(new Icon { Glyph = glyph, HorizontalAlignment = HorizontalAlignment.Center });
            panel.Children.Add(new TextBlock { Text = L.T(label), FontSize = 11, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            var b = MenuButton(panel, L.T(tip), act, true, 6);
            b.Margin = new Thickness(2, 0, 2, 0);
            grid.Children.Add(b);
        }
        return grid;
    }

    /// <summary>"Lyrics offset  +0.25 s   [−0.5] [0] [+0.5]": the row's buttons close the menu and nudge the song's lyrics.</summary>
    UIElement OffsetRow(string? key)
    {
        var offset = key != null ? Library.Data.LyricOffsets.GetValueOrDefault(key) : 0;
        var row = new DockPanel { Width = 300, Height = 36, Margin = new Thickness(8, 0, 8, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(buttons, Dock.Right);
        foreach (var (text, by) in new[] { ("−0.5", -0.5), ("0", 0.0), ("+0.5", 0.5) })
        {
            var b = MenuButton(new TextBlock { Text = text, FontSize = 12, MinWidth = 26, TextAlignment = TextAlignment.Center }, L.F("Lyrics timing {0} s", text), () => NudgeLyrics(by, key), key != null, 3);
            b.Margin = new Thickness(2, 0, 0, 0);
            buttons.Children.Add(b);
        }
        row.Children.Add(buttons);
        var label = Line(offset == 0 ? L.T("Lyrics offset") : $"{L.T("Lyrics offset")}  {offset:+0.##;-0.##} s", "FgA1", 14);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(label);
        return row;
    }

    static void CopyText(string text)
    {
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { } // another program holds the clipboard
    }

    List<object> PlaylistTargets(string? path)
    {
        List<object> playlists = [.. Library.Data.Playlists.Select(p => (object)Item(p.Name, "playlist", null, () => { p.Items.Add(path!); Library.Touch(); }))];
        if (playlists.Count > 0) playlists.Add(new Separator());
        playlists.Add(Item("New playlist…", "plus", null, () =>
        {
            if (DialogWindow.NewPlaylist(this, [path!]) is not { } r) return;
            Library.Data.Playlists.Add(new Playlist { Name = r.Name, Items = r.Files, Thumb = r.Thumb });
            Library.Touch();
        }));
        return playlists;
    }

    static void ShowAtMouse(IEnumerable<object> items)
    {
        var cm = new ContextMenu { Placement = PlacementMode.MousePoint };
        foreach (var i in items) cm.Items.Add(i);
        cm.IsOpen = true;
    }

    /// <summary>The song's card and the quick tiles (what the video menu gets on top; the music menu continues below).</summary>
    List<object> NowPlayingTop()
    {
        if (CurrentPath is not { } path) return [];
        var host = (Style)FindResource("MenuHost");
        var local = !path.Contains("://");
        var sub = new List<string>();
        if (!string.IsNullOrWhiteSpace(_track.Artist)) sub.Add(_track.Artist!);
        if (_track.Duration > 0) sub.Add(Fmt((long)(_track.Duration * 1000)));
        sub.Add(local ? Path.GetExtension(path).TrimStart('.').ToUpperInvariant() : L.T("Stream"));
        var title = string.IsNullOrWhiteSpace(_track.Title) ? Library.TitleOf(path) : _track.Title;
        var tiles = new List<(string, string, string, Action)>();
        if (_isAudio) tiles.Add(("bookmark", "Like", "Add to Liked songs", LikeSong));
        tiles.Add(("skip-forward", "Next", "Play next", () => PlayNext([path])));
        tiles.Add(("list-plus", "Playlist", "Add to playlist", () => ShowAtMouse(PlaylistTargets(path))));
        tiles.Add(("copy", "Copy", "Copy title", () => CopyText(string.IsNullOrWhiteSpace(_track.Artist) ? title : $"{_track.Artist} — {title}")));
        if (local) tiles.Add(("folder-open", "Folder", "Show in Explorer", () => Process.Start("explorer.exe", $"/select,\"{path}\"")));
        return [MenuHost(NowCard(_isAudio ? ArtImage.Source : null, title, string.Join(" · ", sub)), host), MenuHost(NowTiles([.. tiles]), host)];
    }

    /// <summary>Right-click on the playing song (music view, or its row in the queue): <paramref name="queueIndex"/> adds "Remove from queue".</summary>
    internal List<object> NowPlayingItems(int queueIndex = -1)
    {
        if (CurrentPath is not { } path) return [];
        var host = (Style)FindResource("MenuHost");
        var local = !path.Contains("://");
        var items = NowPlayingTop();
        var artist = _track.Artist;
        if (_isAudio)
        {
            items.Add(Item("Repeat this track", "repeat-once", null, () => Settings.Set("playback.repeat", Settings.Str("playback.repeat") == "One" ? "Off" : "One"), check: Settings.Str("playback.repeat") == "One"));
            items.Add(Item("Radio by this song", "radio", KeyOf("radio"), () => StartRadio()));
            if (!string.IsNullOrWhiteSpace(artist) && Library.Data.Meta.Values.Any(m => string.Equals(m.Artist, artist, StringComparison.OrdinalIgnoreCase)))
                items.Add(Item(L.F("All tracks by {0}", artist!), "user", null, () => ShowArtist(artist!)));
            items.Add(new Separator());
            items.Add(Item("Show lyrics", "microphone-stage", null, () => Settings.Set("ui.lyrics", !Settings.Bool("ui.lyrics")), check: Settings.Bool("ui.lyrics")));
            items.Add(MenuHost(OffsetRow(path), host));
            items.Add(Item("Find other lyrics…", null, null, FindLyrics));
            items.Add(Item("Visualization…", "waveform", null, () => VizPanel.Show(this, System.Windows.Controls.Primitives.PlacementMode.Center, ArtImage.Source as System.Windows.Media.Imaging.BitmapSource, _mp.IsPlaying)));
            items.Add(new Separator());
        }
        if (local) items.Add(Item("Edit tags…", "tag", null, () => EditTags(path)));
        if (local) items.Add(Item("Convert…", "arrows-left-right-duotone", KeyOf("convert"), OpenConverter));
        if (queueIndex >= 0)
        {
            items.Add(new Separator());
            var queued = queueIndex < _queue.Count ? _queue[queueIndex] : null;
            var remove = Item("Remove from queue", "minus-circle", null, () =>
            {
                var at = queueIndex < _queue.Count && _queue[queueIndex] == queued ? queueIndex : _queue.IndexOf(queued!);
                if (queued == null || at < 0) return;
                RemoveFromQueue(at);
                Sidebar.Render();
            });
            remove.Foreground = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
            items.Add(remove);
        }
        return items;
    }

    void ShowArtist(string artist)
    {
        if (!Motion.IsShown(Sidebar)) ToggleSidebar();
        Sidebar.ShowArtist(artist);
    }

    void FindInLibrary(string text)
    {
        if (!Motion.IsShown(Sidebar)) ToggleSidebar();
        Sidebar.Find(text);
    }

    /// <summary>Right-click in the other-player view: the song of the other app, its lyrics, its app.</summary>
    internal void ShowRemoteMenu(RemoteView r)
    {
        var host = (Style)FindResource("MenuHost");
        var title = r.TitleText;
        var artist = r.ArtistText;
        var tiles = new List<(string, string, string, Action)>();
        if (r.SpotifyId is { } id) tiles.Add(("arrow-square-out", "Link", "Copy link", () => CopyText("https://open.spotify.com/track/" + id)));
        tiles.Add(("copy", "Copy", "Copy title", () => CopyText(string.IsNullOrWhiteSpace(artist) ? title : $"{artist} — {title}")));
        if (r.Proc != null) tiles.Add(("app-window", "App", "Open in app", r.OpenInApp));
        tiles.Add(("microphone-stage", "Lyrics", "Lyrics only", OpenLyricsWindow));
        var items = new List<object>
        {
            MenuHost(NowCard(r.CoverImage, title, $"{artist} · {r.AppText}"), host),
            MenuHost(NowTiles([.. tiles]), host),
            MenuHost(OffsetRow(r.LyricsKey), host),
            Item("Find other lyrics…", null, null, r.FindOtherLyrics),
            Item("Reload lyrics", "arrow-clockwise", null, r.ReloadLyrics),
            new Separator(),
            Item("Visualizer", "waveform", null, () =>
            {
                var style = Settings.Str("ui.spectrumstyle");
                if (style != "Off") Settings.Set("ui.spectrumstyle.last", style);
                if (Spectrum.On) Settings.Set("ui.spectrumstyle", "Off");
                else
                {
                    if (Settings.Str("ui.spectrum") == "Off") Settings.Set("ui.spectrum", "Music");
                    Settings.Set("ui.spectrumstyle", style != "Off" ? style : Settings.Str("ui.spectrumstyle.last") is { Length: > 0 } last ? last : "Bars");
                }
                r.RefreshAudio();
            }, check: Spectrum.On),
        };
        if (r.LineAtMouse is { } line) items.Insert(3, Item("Copy line", "copy", null, () => CopyText(line)));
        if (r.VolumePercent is { } volume) items.Add(Item(L.F("Volume {0}%", volume), "speaker-high", null, () => { }, enabled: false));
        items.Add(Item("Find in my library", "magnifying-glass", null, () => FindInLibrary(title)));
        ShowAtMouse(items);
    }
}
