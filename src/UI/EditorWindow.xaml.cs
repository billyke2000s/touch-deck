using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using TouchDeck.Core;
using TouchDeck.Services;
using Screen = System.Windows.Forms.Screen;

namespace TouchDeck.UI
{
    public sealed record Opt(object Value, string Text)
    {
        public override string ToString() => Text;
    }

    public partial class EditorWindow : Window
    {
        static AppConfig Cfg => AppHost.Config;
        static ButtonConfig? _clipboard;

        int _page;
        (int Row, int Col)? _sel;
        bool _loading;
        Point _dragStart;

        static readonly (string Code, string Name)[] Glyphs =
        {
            ("E768","Play"),("E769","Pause"),("E71A","Stop"),("E892","Previous"),("E893","Next"),("E8B1","Shuffle"),("E8EE","Repeat"),
            ("E767","Volume"),("E993","Volume low"),("E995","Volume high"),("E74F","Mute"),("E720","Microphone"),("E8D6","Music"),
            ("E714","Video"),("E722","Camera"),("E7C8","Record"),("E7FC","Game"),("E7F4","Monitor"),("E823","Clock"),
            ("E774","Globe"),("E71B","Link"),("E8B7","Folder"),("E8A5","Document"),("E80F","Home"),("E713","Settings"),
            ("E72E","Lock"),("E7E8","Power"),("E72C","Refresh"),("E896","Download"),("E898","Upload"),("E8BD","Chat"),
            ("E715","Mail"),("E716","People"),("E717","Phone"),("E787","Calendar"),("E734","Star"),("EB51","Heart"),
            ("E945","Lightning"),("E706","Brightness"),("EA80","Lightbulb"),("E765","Keyboard"),("E962","Mouse"),
            ("E710","Add"),("E711","Close"),("E72B","Back"),("E72A","Forward"),("E9D9","Diagnostics"),("E76E","Emoji"),
        };

        static readonly string[] Swatches =
        {
            "#7C5CFF","#00B4FF","#00D1C1","#2ED47A","#A3E635","#FFB020","#FF7A1A","#FF3B4E","#FF4F8B","#C04BFF","#3A4256","#9097AD",
        };

        public EditorWindow()
        {
            InitializeComponent();
            InitStatusTab();
            _loading = true;

            WidgetCombo.ItemsSource = WidgetSchemas.All.Values.Select(s => new Opt(s.Type, s.Name)).ToList();
            TileCombo.ItemsSource = new[]
            {
                new Opt(TileKind.Normal, "Icon + label"),
                new Opt(TileKind.NowPlaying, "Live: now playing (tap = play/pause)"),
                new Opt(TileKind.Clock, "Live: clock"),
                new Opt(TileKind.Cpu, "Live: CPU usage"),
                new Opt(TileKind.Gpu, "Live: GPU usage + temperature"),
                new Opt(TileKind.Ram, "Live: RAM usage"),
            };
            ActionCombo.ItemsSource = new[]
            {
                new Opt(ActionType.None, "Nothing"),
                new Opt(ActionType.Hotkey, "Press keys (hotkey)"),
                new Opt(ActionType.Macro, "Macro (several steps)"),
                new Opt(ActionType.TypeText, "Type text"),
                new Opt(ActionType.Launch, "Open a program or file"),
                new Opt(ActionType.OpenUrl, "Open a website"),
                new Opt(ActionType.Media, "Media / volume"),
                new Opt(ActionType.MicMute, "Mute microphone (everywhere: Discord, OBS, games…)"),
                new Opt(ActionType.SceneRole, "OBS: show a role (Gameplay, BRB…) from the active scene set"),
                new Opt(ActionType.SceneSet, "OBS: switch scene set (Apex, Christmas…)"),
                new Opt(ActionType.ObsScene, "OBS: switch to one exact scene"),
                new Opt(ActionType.ObsToggleStream, "OBS: start / stop stream"),
                new Opt(ActionType.ObsToggleRecord, "OBS: start / stop recording"),
                new Opt(ActionType.ObsToggleMute, "OBS only: mute / unmute a source"),
                new Opt(ActionType.ObsSaveReplay, "OBS: save replay (instant replay)"),
                new Opt(ActionType.ObsToggleReplay, "OBS: start / stop replay buffer"),
                new Opt(ActionType.ObsToggleSource, "OBS: show / hide a source"),
                new Opt(ActionType.ObsToggleFilter, "OBS: turn a filter on / off"),
                new Opt(ActionType.ObsToggleVirtualCam, "OBS: virtual camera on / off"),
                new Opt(ActionType.ObsToggleStudioMode, "OBS: studio mode on / off"),
                new Opt(ActionType.ClipBookmark, "Clip Bookmark: local timestamp log"),
                new Opt(ActionType.ClipBookmarkScreenshot, "Clip Bookmark: timestamp + OBS screenshot"),
                new Opt(ActionType.TwitchClip, "Twitch: clip that"),
                new Opt(ActionType.TwitchMarker, "Twitch: add stream marker"),
                new Opt(ActionType.TwitchAd, "Twitch: run an ad"),
                new Opt(ActionType.TwitchShoutout, "Twitch: shoutout"),
                new Opt(ActionType.TwitchChannel, "Twitch: set title / category"),
                new Opt(ActionType.Cycle, "Cycle key (several states, next on each press)"),
                new Opt(ActionType.OpenFolder, "Open a folder page"),
                new Opt(ActionType.Back, "Back (leave folder)"),
                new Opt(ActionType.PageNext, "Next page"),
                new Opt(ActionType.PagePrevious, "Previous page"),
                new Opt(ActionType.PageGoTo, "Go to page…"),
                new Opt(ActionType.ShowAmbient, "Show screensaver"),
            };
            MediaCombo.ItemsSource = new[]
            {
                new Opt(MediaCommand.PlayPause, "Play / pause"), new Opt(MediaCommand.Next, "Next track"),
                new Opt(MediaCommand.Previous, "Previous track"), new Opt(MediaCommand.Stop, "Stop"),
                new Opt(MediaCommand.VolumeUp, "Volume up"), new Opt(MediaCommand.VolumeDown, "Volume down"),
                new Opt(MediaCommand.Mute, "Mute / unmute PC"),
            };
            var special = new List<string> { "Insert a special key…" };
            special.AddRange(Enumerable.Range(13, 12).Select(i => "F" + i));
            special.AddRange(new[] { "Insert", "Pause", "Scroll", "NumPad0", "NumPad1", "NumPad2", "NumPad3", "NumPad4", "NumPad5", "NumPad6", "NumPad7", "NumPad8", "NumPad9" });
            SpecialKeyCombo.ItemsSource = special;
            SpecialKeyCombo.SelectedIndex = 0;

            AnimCombo.ItemsSource = new[]
            {
                new Opt(AnimationLevel.Full, "Full (ripples, swipes, moving backgrounds)"),
                new Opt(AnimationLevel.Reduced, "Reduced (quick, lighter)"),
                new Opt(AnimationLevel.Off, "Off"),
            };
            AmbientCombo.ItemsSource = new[]
            {
                new Opt(AmbientStyle.Auto, "Auto (now playing when music is on, else dashboard)"),
                new Opt(AmbientStyle.Cycle, "Cycle through all of them"),
                new Opt(AmbientStyle.Dashboard, "Dashboard (clock, music, weather, gauges)"),
                new Opt(AmbientStyle.NowPlaying, "Now playing"),
                new Opt(AmbientStyle.Visualizer, "Audio visualiser"),
                new Opt(AmbientStyle.Sensors, "Sensor panel (CPU, GPU, temps, FPS)"),
                new Opt(AmbientStyle.Photos, "Photo frame"),
                new Opt(AmbientStyle.Clock, "Big clock"),
            };
            var hours = Enumerable.Range(0, 24).Select(h => new Opt(h, $"{h:00}:00")).ToList();
            NightFromCombo.ItemsSource = hours; NightFromCombo.DisplayMemberPath = "Text"; NightFromCombo.SelectedValuePath = "Value";
            NightToCombo.ItemsSource = hours; NightToCombo.DisplayMemberPath = "Text"; NightToCombo.SelectedValuePath = "Value";
            IdleCombo.ItemsSource = new[]
            {
                new Opt(0, "Never"), new Opt(15, "15 seconds"), new Opt(30, "30 seconds"), new Opt(60, "1 minute"),
                new Opt(120, "2 minutes"), new Opt(300, "5 minutes"), new Opt(600, "10 minutes"), new Opt(1800, "30 minutes"),
            };
            CycleCombo.ItemsSource = new List<int> { 10, 15, 20, 30, 60, 120, 300 };
            PanelMouseCombo.ItemsSource = new[]
            {
                new Opt(PanelMouseMode.Auto, "Protect the cursor during touch (recommended)"),
                new Opt(PanelMouseMode.On, "Always restore cursor after deck input"),
                new Opt(PanelMouseMode.Off, "Do nothing"),
            };
            BackgroundCombo.ItemsSource = new[]
            {
                new Opt(BackgroundStyle.Glow, "Dark with accent glow"),
                new Opt(BackgroundStyle.Aurora, "Animated aurora"),
                new Opt(BackgroundStyle.Solid, "Solid colour"),
                new Opt(BackgroundStyle.Image, "Image / wallpaper"),
            };
            SoundCombo.ItemsSource = new[]
            {
                new Opt(PressSound.Off, "Off"), new Opt(PressSound.Click, "Soft click"), new Opt(PressSound.Custom, "My own sound file"),
            };
            ColsCombo.ItemsSource = Enumerable.Range(1, 10).ToList();
            RowsCombo.ItemsSource = Enumerable.Range(1, 8).ToList();
            MacroHelp.Text = MacroRunner.Help;

            foreach (var hex in Swatches)
            {
                var c = Theme.Parse(hex, Colors.Gray);
                var sw = new Border
                {
                    Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 6, 6),
                    Background = Theme.Brush(c), Cursor = Cursors.Hand, ToolTip = hex,
                };
                sw.MouseLeftButtonUp += (_, _) => ColorBox.Text = hex;
                SwatchPanel.Children.Add(sw);
            }
            var all = new Button { Content = "All icons…", Width = 100, Height = 48, Margin = new Thickness(2) };
            all.Click += (_, _) =>
            {
                GlyphPopup.IsOpen = false;
                var browser = new IconBrowser(this);
                if (browser.ShowDialog() == true && browser.Picked != null) IconBox.Text = browser.Picked;
            };
            GlyphPanel.Children.Add(all);
            foreach (var (code, name) in Glyphs)
            {
                var b = new Button
                {
                    Width = 48, Height = 48, Margin = new Thickness(2), ToolTip = name, Padding = new Thickness(0),
                    Content = new TextBlock { Text = char.ConvertFromUtf32(Convert.ToInt32(code, 16)), FontFamily = Theme.IconFont, FontSize = 20 },
                };
                b.Click += (_, _) => { IconBox.Text = "glyph:" + code; GlyphPopup.IsOpen = false; };
                GlyphPanel.Children.Add(b);
            }

            VersionText.Text = $"TouchDeck {typeof(EditorWindow).Assembly.GetName().Version?.ToString(3)} · settings: {ConfigStore.FilePath}";
            _loading = false;

            LoadSettings();
            RefreshPages();
            RenderPreview();
            SelectCell(null);
            UpdateObsStatus();
            AppHost.Obs.StateChanged += OnObsState;
            Closed += (_, _) => AppHost.Obs.StateChanged -= OnObsState;
            InitScenesTab();
            InitServicesSettings();
        }

        void OnObsState() => Dispatcher.InvokeAsync(UpdateObsStatus);

        void UpdateObsStatus()
        {
            var obs = AppHost.Obs;
            ObsStatusHeader.Text = !Cfg.ObsEnabled ? "OBS: off" : obs.Connected ? $"OBS: connected{(obs.CurrentScene != "" ? " · " + obs.CurrentScene : "")}" : "OBS: " + obs.Status;
            ObsStatusText.Text = obs.Connected ? "Connected ✓" : obs.Status;
            ObsDot.Fill = Theme.Brush(obs.Connected ? Color.FromRgb(0x2E, 0xD4, 0x7A) : Cfg.ObsEnabled ? Color.FromRgb(0xFF, 0xB0, 0x20) : Color.FromRgb(0x66, 0x66, 0x66));
        }

        // ================================================================ public entry points
        public void SelectButton(int page, int row, int col)
        {
            Tabs.SelectedIndex = 0;
            if (page >= 0 && page < Cfg.Pages.Count) { _page = page; RefreshPages(); RenderPreview(); }
            SelectCell((row, col));
        }

        public void ShowSettingsTab() => Tabs.SelectedItem = Tabs.Items.OfType<TabItem>().First(t => (string)t.Header == "Settings");

        // ================================================================ pages
        PageConfig CurrentPage => Cfg.Pages[Math.Clamp(_page, 0, Cfg.Pages.Count - 1)];

        static string PageLabel(PageConfig p, int i) => $"{i + 1}. {p.Name}{(p.IsFolder ? "  (folder)" : "")}";

        void RefreshPages()
        {
            bool old = _loading; _loading = true;
            _page = Math.Clamp(_page, 0, Cfg.Pages.Count - 1);
            PageCombo.ItemsSource = Cfg.Pages.Select(PageLabel).ToList();
            PageCombo.SelectedIndex = _page;
            TargetPageCombo.ItemsSource = Cfg.Pages.Select(PageLabel).ToList();
            FolderCheck.IsChecked = CurrentPage.IsFolder;
            AutoAppsBox.Text = CurrentPage.AutoApps;
            _loading = old;
        }

        void PageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || PageCombo.SelectedIndex < 0) return;
            _page = PageCombo.SelectedIndex;
            RefreshPages();
            RenderPreview();
            SelectCell(_sel);
        }

        void PageOptions_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            bool folderChanged = CurrentPage.IsFolder != (FolderCheck.IsChecked == true);
            CurrentPage.IsFolder = FolderCheck.IsChecked == true;
            CurrentPage.AutoApps = AutoAppsBox.Text;
            if (folderChanged)
            {
                if (CurrentPage.IsFolder && Cfg.Pages.All(p => p.IsFolder)) { CurrentPage.IsFolder = false; FolderCheck.IsChecked = false; MessageBox.Show(this, "At least one page must be a normal page.", "TouchDeck"); return; }
                if (CurrentPage.IsFolder && CurrentPage.Get(0, 0) == null)
                    CurrentPage.Set(new ButtonConfig { Label = "Back", Icon = "glyph:E72B", Color = "#3A4256", Action = ActionType.Back }, 0, 0);
                RefreshPages();
                RenderPreview();
            }
            AppHost.ConfigChanged();
        }

        void RunningAppsCombo_DropDownOpened(object? sender, EventArgs e)
        {
            RunningAppsCombo.ItemsSource = ForegroundWatcher.RunningApps();
        }

        void RunningAppsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RunningAppsCombo.SelectedItem is not string app) return;
            var list = AutoAppsBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (!list.Contains(app, StringComparer.OrdinalIgnoreCase)) list.Add(app);
            AutoAppsBox.Text = string.Join(", ", list);
            RunningAppsCombo.SelectedIndex = -1;
        }

        void AddPage_Click(object sender, RoutedEventArgs e)
        {
            var name = InputDialog.Ask(this, "New page", "Page name:", $"Page {Cfg.Pages.Count + 1}");
            if (name == null) return;
            Cfg.Pages.Add(new PageConfig { Name = name.Trim().Length > 0 ? name.Trim() : $"Page {Cfg.Pages.Count + 1}" });
            _page = Cfg.Pages.Count - 1;
            Changed();
        }

        void RenamePage_Click(object sender, RoutedEventArgs e)
        {
            var name = InputDialog.Ask(this, "Rename page", "Page name:", CurrentPage.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            CurrentPage.Name = name.Trim();
            Changed();
        }

        void MovePageLeft_Click(object sender, RoutedEventArgs e) => MovePage(-1);
        void MovePageRight_Click(object sender, RoutedEventArgs e) => MovePage(+1);

        void MovePage(int dir)
        {
            int j = _page + dir;
            if (j < 0 || j >= Cfg.Pages.Count) return;
            (Cfg.Pages[_page], Cfg.Pages[j]) = (Cfg.Pages[j], Cfg.Pages[_page]);
            // keep "go to page" / "open folder" keys pointing at the same pages
            foreach (var b in Cfg.Pages.SelectMany(p => p.Buttons))
                if (b.Action is ActionType.PageGoTo or ActionType.OpenFolder)
                    b.TargetPage = b.TargetPage == _page ? j : b.TargetPage == j ? _page : b.TargetPage;
            _page = j;
            Changed();
        }

        void DeletePage_Click(object sender, RoutedEventArgs e)
        {
            if (Cfg.Pages.Count(p => !p.IsFolder) <= 1 && !CurrentPage.IsFolder) { MessageBox.Show(this, "You need at least one normal page.", "TouchDeck"); return; }
            if (MessageBox.Show(this, $"Delete page \"{CurrentPage.Name}\" and everything on it?", "TouchDeck", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            int removed = _page;
            Cfg.Pages.RemoveAt(removed);
            foreach (var b in Cfg.Pages.SelectMany(p => p.Buttons))
                if (b.Action is ActionType.PageGoTo or ActionType.OpenFolder && b.TargetPage > removed) b.TargetPage--;
            _page = Math.Max(0, _page - 1);
            Changed();
        }

        void Changed()
        {
            RefreshPages();
            RenderPreview();
            SelectCell(_sel);
            AppHost.ConfigChanged();
        }

        // ================================================================ preview grid
        void RenderPreview()
        {
            PreviewGrid.Children.Clear();
            PreviewGrid.RowDefinitions.Clear();
            PreviewGrid.ColumnDefinitions.Clear();
            int rows = Cfg.Rows, cols = Cfg.Cols;
            for (int r = 0; r < rows; r++) PreviewGrid.RowDefinitions.Add(new RowDefinition());
            for (int c = 0; c < cols; c++) PreviewGrid.ColumnDefinitions.Add(new ColumnDefinition());
            PreviewGrid.Width = 1080;
            PreviewGrid.Height = 1080.0 * rows / cols;
            var covered = new bool[rows, cols];
            foreach (var b in CurrentPage.Buttons.Where(b => b.Row < rows && b.Col < cols).OrderByDescending(b => b.RowSpan * b.ColSpan))
            {
                int rs = Math.Min(b.RowSpan, rows - b.Row), cs = Math.Min(b.ColSpan, cols - b.Col);
                bool clash = false;
                for (int r = b.Row; r < b.Row + rs; r++) for (int c = b.Col; c < b.Col + cs; c++) clash |= covered[r, c];
                if (clash) continue;
                for (int r = b.Row; r < b.Row + rs; r++) for (int c = b.Col; c < b.Col + cs; c++) covered[r, c] = true;
                var tile = BuildPreviewTile(b, b.Row, b.Col, rs, cs);
                Grid.SetRow(tile, b.Row); Grid.SetColumn(tile, b.Col); Grid.SetRowSpan(tile, rs); Grid.SetColumnSpan(tile, cs);
                PreviewGrid.Children.Add(tile);
            }
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    if (covered[r, c]) continue;
                    var tile = BuildPreviewTile(null, r, c, 1, 1);
                    Grid.SetRow(tile, r); Grid.SetColumn(tile, c);
                    PreviewGrid.Children.Add(tile);
                }
            UpdateSelectionOutline();
        }

        FrameworkElement BuildPreviewTile(ButtonConfig? b, int r, int c, int rs, int cs)
        {
            var color = b != null ? Theme.Parse(b.Color, Theme.Accent(Cfg)) : Color.FromRgb(0x30, 0x33, 0x44);
            var content = new Grid { Width = 200 * cs, Height = 200 * rs };
            if (b == null)
            {
                content.Children.Add(new TextBlock { Text = "+", FontSize = 60, Foreground = Theme.Brush(Color.FromArgb(60, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            }
            else
            {
                string? icon; string label;
                if (b.IsWidget)
                {
                    var schema = WidgetSchemas.All[b.Widget];
                    icon = "glyph:" + schema.Glyph;
                    label = schema.Name;
                }
                else
                {
                    icon = b.Tile switch
                    {
                        TileKind.Clock => "glyph:E823",
                        TileKind.Cpu or TileKind.Gpu or TileKind.Ram => "glyph:E9D9",
                        TileKind.NowPlaying => "glyph:E8D6",
                        _ => b.Icon,
                    };
                    label = b.Tile switch
                    {
                        TileKind.Clock => "Clock", TileKind.Cpu => "CPU", TileKind.Gpu => "GPU", TileKind.Ram => "RAM", TileKind.NowPlaying => "Now playing",
                        _ => b.Label,
                    };
                }
                bool hasLabel = !string.IsNullOrWhiteSpace(label);
                FrameworkElement? ic = Theme.BuildIcon(icon, Colors.White, hasLabel ? 70 : 90);
                if (ic == null && !b.IsWidget && string.IsNullOrWhiteSpace(b.Icon) && b.Action == ActionType.Launch)
                {
                    var img = IconCache.Get(b.Value);
                    if (img != null) ic = new Image { Source = img, Width = 84, Height = 84 };
                }
                var inner = new Grid { Width = 200, Height = 200, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (ic != null) { ic.Margin = new Thickness(10, 20, 10, hasLabel ? 64 : 20); ic.HorizontalAlignment = HorizontalAlignment.Center; ic.VerticalAlignment = VerticalAlignment.Center; inner.Children.Add(ic); }
                if (hasLabel)
                    inner.Children.Add(new TextBlock
                    {
                        Text = label, FontSize = ic != null ? 24 : 32, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                        TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 64,
                        Margin = new Thickness(10, 0, 10, ic != null ? 16 : 0), VerticalAlignment = ic != null ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                    });
                content.Children.Add(inner);
                if (b.IsWidget && (rs > 1 || cs > 1))
                    content.Children.Add(new TextBlock { Text = $"{cs}×{rs}", FontSize = 22, Foreground = Theme.Brush(Color.FromArgb(120, 255, 255, 255)), Margin = new Thickness(18, 12, 0, 0) });
            }
            var tile = new Border
            {
                Margin = new Thickness(6), CornerRadius = new CornerRadius(22), Cursor = Cursors.Hand, AllowDrop = true,
                Background = b == null ? Theme.Brush(Color.FromArgb(10, 255, 255, 255))
                    : b.IsWidget ? new LinearGradientBrush(Theme.Mix(color, Theme.Bg, 0.7), Theme.Mix(color, Theme.Bg, 0.88), 90)
                    : new LinearGradientBrush(Theme.Mix(color, Theme.Bg, 0.45), Theme.Mix(color, Theme.Bg, 0.78), 90),
                BorderBrush = Theme.Brush(Color.FromArgb(40, 255, 255, 255)), BorderThickness = new Thickness(1),
                Child = new Viewbox { Child = content },
                Tag = (r, c),
            };
            tile.MouseLeftButtonDown += (_, e) => { _dragStart = e.GetPosition(this); SelectCell((r, c)); };
            tile.MouseMove += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || CurrentPage.Get(r, c) == null) return;
                var d = e.GetPosition(this) - _dragStart;
                if (Math.Abs(d.X) < 8 && Math.Abs(d.Y) < 8) return;
                DragDrop.DoDragDrop((DependencyObject)s, new DataObject("TouchDeckCell", $"{r},{c}"), DragDropEffects.Move);
            };
            tile.Drop += (_, e) =>
            {
                if (e.Data.GetData("TouchDeckCell") is not string from) return;
                var parts = from.Split(',');
                if (parts.Length == 2 && int.TryParse(parts[0], out var fr) && int.TryParse(parts[1], out var fc))
                    MoveOrSwap(fr, fc, r, c);
            };
            return tile;
        }

        void MoveOrSwap(int fr, int fc, int tr, int tc)
        {
            var p = CurrentPage;
            var item = p.Get(fr, fc);
            if (item == null || (fr == tr && fc == tc)) return;
            var target = p.ItemAt(tr, tc);
            if (target == null || target == item)
            {
                if (tr + item.RowSpan > Cfg.Rows || tc + item.ColSpan > Cfg.Cols || p.Overlaps(tr, tc, item.RowSpan, item.ColSpan, item))
                { MessageBox.Show(this, "Not enough free space there for that tile.", "TouchDeck"); return; }
                item.Row = tr; item.Col = tc;
            }
            else if (item.RowSpan == 1 && item.ColSpan == 1 && target.RowSpan == 1 && target.ColSpan == 1)
            {
                (item.Row, item.Col, target.Row, target.Col) = (target.Row, target.Col, item.Row, item.Col);
            }
            else { MessageBox.Show(this, "Big tiles can only be moved onto free space.", "TouchDeck"); return; }
            _sel = (item.Row, item.Col);
            RenderPreview();
            SelectCell(_sel);
            AppHost.ConfigChanged();
        }

        void UpdateSelectionOutline()
        {
            foreach (var child in PreviewGrid.Children.OfType<Border>())
            {
                var (r, c) = ((int, int))child.Tag;
                bool sel = _sel.HasValue && _sel.Value.Row == r && _sel.Value.Col == c;
                child.BorderBrush = sel ? Theme.Brush(Theme.Accent(Cfg)) : Theme.Brush(Color.FromArgb(40, 255, 255, 255));
                child.BorderThickness = new Thickness(sel ? 4 : 1);
            }
        }

        // ================================================================ selection / property panel
        ButtonConfig? Selected => _sel.HasValue ? CurrentPage.Get(_sel.Value.Row, _sel.Value.Col) : null;

        void SelectCell((int Row, int Col)? cell)
        {
            if (cell.HasValue && (cell.Value.Row >= Cfg.Rows || cell.Value.Col >= Cfg.Cols)) cell = null;
            if (cell.HasValue && CurrentPage.ItemAt(cell.Value.Row, cell.Value.Col) is { } covering) cell = (covering.Row, covering.Col);
            _sel = cell;
            _loading = true;
            try
            {
                PropsPanel.IsEnabled = cell.HasValue;
                var b = Selected;
                SelectedTitle.Text = !cell.HasValue ? "Select a cell on the left" : b == null ? $"Empty cell — row {cell!.Value.Row + 1}, column {cell.Value.Col + 1}" : $"{WidgetSchemas.All[b.Widget].Name} — row {b.Row + 1}, column {b.Col + 1}";
                b ??= new ButtonConfig { Color = Cfg.Accent };
                WidgetCombo.SelectedValue = b.Widget;
                WidgetDescription.Text = WidgetSchemas.All[b.Widget].Description;
                int maxC = cell.HasValue ? Cfg.Cols - cell.Value.Col : 1, maxR = cell.HasValue ? Cfg.Rows - cell.Value.Row : 1;
                ColSpanCombo.ItemsSource = Enumerable.Range(1, Math.Max(1, maxC)).ToList();
                RowSpanCombo.ItemsSource = Enumerable.Range(1, Math.Max(1, maxR)).ToList();
                ColSpanCombo.SelectedItem = Math.Min(b.ColSpan, Math.Max(1, maxC));
                RowSpanCombo.SelectedItem = Math.Min(b.RowSpan, Math.Max(1, maxR));
                SpanError.Text = "";
                ColorBox.Text = b.Color;

                LabelBox.Text = b.Label;
                IconBox.Text = b.Icon;
                TileCombo.SelectedValue = b.Tile;
                ActionCombo.SelectedValue = b.Action;
                HotkeyBox.Text = b.Action == ActionType.Hotkey ? b.Value : "";
                ValueBox.Text = UsesValueBox(b.Action) ? b.Value : "";
                Obs2Box.Text = b.Action is ActionType.ObsToggleSource or ActionType.ObsToggleFilter ? b.Args : "";
                CycleBox.Text = Core.KeyStates.ToText(b.States);
                HoldBox.Text = b.HoldScript;
                ArgsBox.Text = b.Args;
                MediaCombo.SelectedValue = b.Media;
                ObsNameCombo.Text = UsesObsCombo(b.Action) ? b.Value : "";
                TargetPageCombo.SelectedIndex = Math.Clamp(b.TargetPage, 0, Cfg.Pages.Count - 1);
                SwipeVolumeCheck.IsChecked = b.SwipeVolume;
                ToggleCheck.IsChecked = b.IsToggle;
                OnLabelBox.Text = b.OnLabel;
                OnIconBox.Text = b.OnIcon;
                OnColorBox.Text = b.OnColor;
                OffScriptBox.Text = b.OffScript;
            }
            finally { _loading = false; }
            UpdatePanels();
            BuildWidgetProps();
            UpdateSelectionOutline();
        }

        static bool UsesValueBox(ActionType a) => a is ActionType.TypeText or ActionType.Launch or ActionType.OpenUrl or ActionType.Macro
            or ActionType.TwitchMarker or ActionType.TwitchAd or ActionType.TwitchShoutout or ActionType.TwitchChannel;

        static bool UsesObsCombo(ActionType a) => a is ActionType.ObsScene or ActionType.ObsToggleMute or ActionType.SceneRole or ActionType.SceneSet
            or ActionType.ObsToggleSource or ActionType.ObsToggleFilter;

        WidgetType SelectedWidget => WidgetCombo.SelectedValue is WidgetType w ? w : WidgetType.Key;
        ActionType SelectedAction => ActionCombo.SelectedValue is ActionType a ? a : ActionType.None;

        void UpdatePanels()
        {
            bool isKey = SelectedWidget == WidgetType.Key;
            KeyPanel.Visibility = isKey ? Visibility.Visible : Visibility.Collapsed;
            TestButton.Visibility = isKey ? Visibility.Visible : Visibility.Collapsed;
            var a = SelectedAction;
            HotkeyPanel.Visibility = a == ActionType.Hotkey ? Visibility.Visible : Visibility.Collapsed;
            ValuePanel.Visibility = UsesValueBox(a) ? Visibility.Visible : Visibility.Collapsed;
            ArgsPanel.Visibility = a is ActionType.Launch or ActionType.TwitchChannel ? Visibility.Visible : Visibility.Collapsed;
            ArgsCaption.Text = a == ActionType.TwitchChannel ? "Category (empty = don't change), e.g. Apex Legends, Just Chatting" : "Arguments (optional)";
            Obs2Panel.Visibility = a is ActionType.ObsToggleSource or ActionType.ObsToggleFilter ? Visibility.Visible : Visibility.Collapsed;
            Obs2Caption.Text = a == ActionType.ObsToggleSource ? "Scene it's in (empty = whatever scene is live)" : "Filter name";
            CyclePanel.Visibility = a == ActionType.Cycle ? Visibility.Visible : Visibility.Collapsed;
            BrowseButton.Visibility = a == ActionType.Launch ? Visibility.Visible : Visibility.Collapsed;
            MacroHelp.Visibility = a == ActionType.Macro ? Visibility.Visible : Visibility.Collapsed;
            bool multi = a is ActionType.Macro or ActionType.TypeText;
            ValueBox.AcceptsReturn = multi;
            ValueBox.TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap;
            ValueBox.MinHeight = a == ActionType.Macro ? 120 : 0;
            ValueBox.FontFamily = a == ActionType.Macro ? new FontFamily("Consolas") : (FontFamily)FindResource("UiFont");
            ValueCaption.Text = a switch
            {
                ActionType.TypeText => "Text to type",
                ActionType.Launch => "Program, file or shortcut",
                ActionType.OpenUrl => "Web address",
                ActionType.Macro => "Macro steps",
                ActionType.TwitchMarker => "Marker description (optional)",
                ActionType.TwitchAd => "Ad length in seconds (30–180)",
                ActionType.TwitchShoutout => "Channel to shout out",
                ActionType.TwitchChannel => "Stream title (empty = don't change)",
                _ => "Value",
            };
            MediaPanel.Visibility = a == ActionType.Media ? Visibility.Visible : Visibility.Collapsed;
            ObsPanel.Visibility = UsesObsCombo(a) ? Visibility.Visible : Visibility.Collapsed;
            ObsCaption.Text = a switch
            {
                ActionType.ObsScene => "Scene name",
                ActionType.ObsToggleSource => "Source name",
                ActionType.ObsToggleFilter => "Source the filter is on",
                ActionType.SceneRole => "Role (uses whichever scene set is active)",
                ActionType.SceneSet => "Scene set",
                _ => "Audio source name (e.g. Mic/Aux, Desktop Audio)",
            };
            if (a is ActionType.SceneRole or ActionType.SceneSet)
            {
                var keep = ObsNameCombo.Text;
                bool was = _loading; _loading = true;
                ObsNameCombo.ItemsSource = a == ActionType.SceneRole ? Cfg.SceneRoles.ToList() : Cfg.SceneSets.Select(x => x.Name).ToList();
                ObsNameCombo.Text = keep;
                _loading = was;
                ObsHint.Text = "Set up scene sets in the Scenes tab.";
            }
            else ObsHint.Text = AppHost.Obs.Connected ? "Press ↻ to load names from OBS." : "OBS isn't connected — you can still type the exact name.";
            PagePanel.Visibility = a is ActionType.PageGoTo or ActionType.OpenFolder ? Visibility.Visible : Visibility.Collapsed;
            PageCaption.Text = a == ActionType.OpenFolder ? "Folder page to open (tick \"Folder page\" on that page)" : "Go to page";
            TogglePanel.Visibility = ToggleCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            HotkeyError.Text = a == ActionType.Hotkey && HotkeyBox.Text.Length > 0 && !Hotkey.TryParse(HotkeyBox.Text, out _) ? "Can't read that key combo." : "";
        }

        /// <summary>Change the selected item (creating it for an empty cell), then refresh preview + deck.</summary>
        void Commit(Action<ButtonConfig> change, bool rerender = true)
        {
            if (!_sel.HasValue) return;
            var (r, c) = _sel.Value;
            var page = CurrentPage;
            var b = page.Get(r, c);
            bool isNew = b == null;
            b ??= new ButtonConfig { Row = r, Col = c, Color = Cfg.Accent };
            change(b);
            if (b.IsEmpty) page.Buttons.Remove(b);
            else if (isNew) page.Buttons.Add(b);
            if (rerender) RenderPreview();
            AppHost.ConfigChanged();
        }

        void Field_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || !_sel.HasValue) return;
            UpdatePanels();
            Commit(b =>
            {
                b.Color = ColorBox.Text.Trim();
                if (b.Widget != WidgetType.Key) return;
                var a = SelectedAction;
                b.Label = LabelBox.Text;
                b.Icon = IconBox.Text.Trim();
                b.Tile = TileCombo.SelectedValue is TileKind t ? t : TileKind.Normal;
                b.Action = a;
                b.Value = a switch
                {
                    ActionType.Hotkey => HotkeyBox.Text.Trim(),
                    ActionType.TypeText or ActionType.Macro => ValueBox.Text,
                    _ when UsesValueBox(a) => ValueBox.Text.Trim(),
                    _ when UsesObsCombo(a) => ObsNameCombo.Text.Trim(),
                    _ => "",
                };
                b.Args = a switch
                {
                    ActionType.Launch or ActionType.TwitchChannel => ArgsBox.Text.Trim(),
                    ActionType.ObsToggleSource or ActionType.ObsToggleFilter => Obs2Box.Text.Trim(),
                    _ => "",
                };
                if (a == ActionType.Cycle)
                {
                    b.States = Core.KeyStates.Parse(CycleBox.Text);
                    b.StateIndex = Math.Clamp(b.StateIndex, 0, Math.Max(0, b.States.Count - 1));
                }
                b.HoldScript = HoldBox.Text;
                b.Media = MediaCombo.SelectedValue is MediaCommand m ? m : MediaCommand.PlayPause;
                b.TargetPage = Math.Max(0, TargetPageCombo.SelectedIndex);
                b.SwipeVolume = SwipeVolumeCheck.IsChecked == true;
                b.IsToggle = ToggleCheck.IsChecked == true;
                if (!b.IsToggle) b.ToggleOn = false;
                b.OnLabel = OnLabelBox.Text;
                b.OnIcon = OnIconBox.Text.Trim();
                b.OnColor = OnColorBox.Text.Trim();
                b.OffScript = OffScriptBox.Text;
            });
            if (Selected != null && SelectedTitle.Text.StartsWith("Empty")) SelectedTitle.Text = $"Key — row {_sel.Value.Row + 1}, column {_sel.Value.Col + 1}";
        }

        void WidgetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !_sel.HasValue) return;
            var type = SelectedWidget;
            var schema = WidgetSchemas.All[type];
            var (r, c) = _sel.Value;
            Commit(b =>
            {
                b.Widget = type;
                if (type == WidgetType.Key) { b.RowSpan = b.ColSpan = 1; return; }
                b.Color = "";
                // default size if it fits, otherwise shrink until it does
                int cs = Math.Min(schema.Cols, Cfg.Cols - c), rs = Math.Min(schema.Rows, Cfg.Rows - r);
                while (cs > 1 || rs > 1)
                {
                    if (!CurrentPage.Overlaps(r, c, rs, cs, b)) break;
                    if (cs >= rs && cs > 1) cs--; else rs--;
                }
                b.ColSpan = Math.Max(1, cs); b.RowSpan = Math.Max(1, rs);
                if (CurrentPage.Overlaps(r, c, b.RowSpan, b.ColSpan, b)) { b.ColSpan = b.RowSpan = 1; }
            });
            SelectCell(_sel);
        }

        void Span_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !_sel.HasValue) return;
            if (ColSpanCombo.SelectedItem is not int cs || RowSpanCombo.SelectedItem is not int rs) return;
            var b = Selected;
            var (r, c) = _sel.Value;
            if (CurrentPage.Overlaps(r, c, rs, cs, b))
            {
                SpanError.Text = "Something's in the way. Clear or move the tiles there first.";
                _loading = true;
                ColSpanCombo.SelectedItem = b?.ColSpan ?? 1;
                RowSpanCombo.SelectedItem = b?.RowSpan ?? 1;
                _loading = false;
                return;
            }
            SpanError.Text = "";
            Commit(x => { x.ColSpan = cs; x.RowSpan = rs; });
        }

        // ---------------------------------------------------------------- widget options (built from WidgetSchemas)
        void BuildWidgetProps()
        {
            WidgetPropsPanel.Children.Clear();
            var b = Selected;
            if (b == null || !b.IsWidget) return;
            var schema = WidgetSchemas.All[b.Widget];
            foreach (var def in schema.Props)
            {
                string current = WidgetSchemas.Get(b, def.Key);
                void Set(string v) { if (!_loading) Commit(x => x.Props[def.Key] = v, rerender: false); }

                if (def.Kind != PropKind.Bool)
                    WidgetPropsPanel.Children.Add(new TextBlock { Text = def.Label, Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap });

                switch (def.Kind)
                {
                    case PropKind.Bool:
                        var cb = new CheckBox { Content = def.Label, IsChecked = bool.TryParse(current, out var bv) && bv, Margin = new Thickness(0, 10, 0, 0) };
                        cb.Click += (_, _) => Set((cb.IsChecked == true).ToString().ToLowerInvariant());
                        WidgetPropsPanel.Children.Add(cb);
                        break;
                    case PropKind.Choice:
                        var combo = new ComboBox { ItemsSource = def.Choices, SelectedItem = current };
                        combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string s) Set(s); };
                        WidgetPropsPanel.Children.Add(combo);
                        break;
                    case PropKind.Multi:
                        var wrap = new WrapPanel();
                        var selected = current.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();
                        foreach (var choice in def.Choices ?? Array.Empty<string>())
                        {
                            var ch = new CheckBox { Content = choice, IsChecked = selected.Contains(choice), Margin = new Thickness(0, 4, 14, 0), Tag = choice };
                            ch.Click += (_, _) => Set(string.Join(",", wrap.Children.OfType<CheckBox>().Where(x => x.IsChecked == true).Select(x => (string)x.Tag)));
                            wrap.Children.Add(ch);
                        }
                        WidgetPropsPanel.Children.Add(wrap);
                        break;
                    case PropKind.Secret:
                        var pb = new PasswordBox { Password = Secrets.Unprotect(current) };
                        pb.PasswordChanged += (_, _) => Set(Secrets.Protect(pb.Password));
                        WidgetPropsPanel.Children.Add(pb);
                        break;
                    case PropKind.File:
                    case PropKind.Folder:
                        var dock = new DockPanel();
                        var browse = new Button { Content = "Browse…", Margin = new Thickness(6, 0, 0, 0) };
                        DockPanel.SetDock(browse, Dock.Right);
                        var tbf = new TextBox { Text = current };
                        tbf.TextChanged += (_, _) => Set(tbf.Text.Trim());
                        browse.Click += (_, _) =>
                        {
                            if (def.Kind == PropKind.Folder)
                            {
                                var d = new OpenFolderDialog();
                                if (d.ShowDialog(this) == true) tbf.Text = d.FolderName;
                            }
                            else
                            {
                                var d = new OpenFileDialog();
                                if (d.ShowDialog(this) == true) tbf.Text = d.FileName;
                            }
                        };
                        dock.Children.Add(browse);
                        dock.Children.Add(tbf);
                        WidgetPropsPanel.Children.Add(dock);
                        break;
                    default: // Text / Number
                        var tb = new TextBox { Text = current };
                        tb.TextChanged += (_, _) =>
                        {
                            if (def.Kind == PropKind.Number && !double.TryParse(tb.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return;
                            Set(tb.Text.Trim());
                        };
                        WidgetPropsPanel.Children.Add(tb);
                        if (b.Widget == WidgetType.Webcam && def.Key == "camera")
                        {
                            var find = new Button { Content = "Find cameras", Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
                            find.Click += async (_, _) =>
                            {
                                var names = await Widgets.WebcamWidget.CameraNamesAsync();
                                if (names.Count == 0) { MessageBox.Show(this, "No cameras found.", "TouchDeck"); return; }
                                var pick = new ContextMenu();
                                foreach (var n in names) { var mi = new MenuItem { Header = n }; mi.Click += (_, _) => tb.Text = n; pick.Items.Add(mi); }
                                pick.PlacementTarget = find; pick.IsOpen = true;
                            };
                            WidgetPropsPanel.Children.Add(find);
                        }
                        break;
                }
                if (def.Help.Length > 0)
                    WidgetPropsPanel.Children.Add(new TextBlock { Text = def.Help, Foreground = (Brush)FindResource("FgMuted"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            }
            WidgetPropsPanel.Children.Add(new TextBlock { Text = "Changes apply to the deck straight away.", Foreground = (Brush)FindResource("FgMuted"), FontSize = 12, Margin = new Thickness(0, 14, 0, 0) });
        }

        // ---------------------------------------------------------------- key helpers
        void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None) return; // let Tab move focus
            e.Handled = true;
            if (key is Key.Back or Key.Delete && Keyboard.Modifiers == ModifierKeys.None) { HotkeyBox.Text = ""; return; }
            var mods = Keyboard.Modifiers;
            bool isModifier = key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;
            HotkeyBox.Text = Hotkey.Format(mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Shift), mods.HasFlag(ModifierKeys.Alt),
                mods.HasFlag(ModifierKeys.Windows), isModifier ? Key.None : key);
            HotkeyBox.CaretIndex = HotkeyBox.Text.Length;
        }

        void SpecialKeyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SpecialKeyCombo.SelectedIndex <= 0 || SpecialKeyCombo.SelectedItem is not string keyName) return;
            Hotkey.TryParse(HotkeyBox.Text, out var hk);
            Enum.TryParse(keyName, out Key k);
            HotkeyBox.Text = Hotkey.Format(hk.Ctrl, hk.Shift, hk.Alt, hk.Win, k);
            SpecialKeyCombo.SelectedIndex = 0;
        }

        void IconPicker_Click(object sender, RoutedEventArgs e) => GlyphPopup.IsOpen = true;

        void IconImage_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "Images and GIFs|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico|All files|*.*" };
            if (dlg.ShowDialog(this) == true) IconBox.Text = dlg.FileName;
        }

        void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd;*.url|All files|*.*", DereferenceLinks = false };
            if (dlg.ShowDialog(this) != true) return;
            ValueBox.Text = dlg.FileName;
            if (string.IsNullOrWhiteSpace(LabelBox.Text)) LabelBox.Text = Path.GetFileNameWithoutExtension(dlg.FileName);
        }

        async void ObsRefresh_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedAction is ActionType.SceneRole or ActionType.SceneSet) { UpdatePanels(); ObsNameCombo.IsDropDownOpen = true; return; }
            if (!AppHost.Obs.Connected) { ObsHint.Text = "OBS isn't connected. Check the Settings tab."; return; }
            var names = SelectedAction == ActionType.ObsScene ? await AppHost.Obs.GetSceneNames() : await AppHost.Obs.GetInputNames();
            if (SelectedAction == ActionType.ObsToggleSource) names = names.Concat(await AppHost.Obs.GetSceneNames()).Distinct().ToList();
            var text = ObsNameCombo.Text;
            ObsNameCombo.ItemsSource = names;
            ObsNameCombo.Text = text;
            ObsNameCombo.IsDropDownOpen = names.Count > 0;
        }

        async void Test_Click(object sender, RoutedEventArgs e)
        {
            var b = Selected;
            if (b == null) return;
            if (b.Action is ActionType.Hotkey or ActionType.TypeText or ActionType.Macro or ActionType.Cycle)
            {
                SelectedTitle.Text = "Running in 3 s — click the window you want it to go to…";
                await System.Threading.Tasks.Task.Delay(3000);
                SelectCell(_sel);
            }
            if (b.Action == ActionType.Cycle && b.States.Count > 0)
            {
                b.StateIndex = (b.StateIndex + 1) % b.States.Count;
                await MacroRunner.RunAsync(b.States[b.StateIndex].Script, AppHost.Runner);
                AppHost.ConfigChanged();
                return;
            }
            await AppHost.Runner.RunAsync(b);
        }

        void Copy_Click(object sender, RoutedEventArgs e) => _clipboard = Selected?.Clone();

        void Paste_Click(object sender, RoutedEventArgs e)
        {
            if (!_sel.HasValue || _clipboard == null) return;
            var (r, c) = _sel.Value;
            var copy = _clipboard.Clone();
            var existing = Selected;
            if (r + copy.RowSpan > Cfg.Rows || c + copy.ColSpan > Cfg.Cols || CurrentPage.Overlaps(r, c, copy.RowSpan, copy.ColSpan, existing))
            { MessageBox.Show(this, "Not enough free space here for that tile.", "TouchDeck"); return; }
            if (existing != null) CurrentPage.Buttons.Remove(existing);
            copy.Row = r; copy.Col = c;
            CurrentPage.Buttons.Add(copy);
            Changed();
        }

        void Clear_Click(object sender, RoutedEventArgs e)
        {
            var b = Selected;
            if (b == null) return;
            CurrentPage.Buttons.Remove(b);
            Changed();
        }

        // ================================================================ settings tab
        void LoadSettings()
        {
            _loading = true;
            try
            {
                var screens = new List<Opt> { new("", "Auto-detect (the screen your touchscreen is on)") };
                foreach (var s in Screen.AllScreens)
                    screens.Add(new Opt(s.DeviceName, $"{s.DeviceName.Replace(@"\\.\", "")} — {s.Bounds.Width}×{s.Bounds.Height}{(s.Primary ? " (main screen)" : "")}"));
                if (Cfg.MonitorDevice != "" && screens.All(o => (string)o.Value != Cfg.MonitorDevice))
                    screens.Add(new Opt(Cfg.MonitorDevice, $"{Cfg.MonitorDevice} (not connected)"));
                ScreenCombo.ItemsSource = screens;
                ScreenCombo.SelectedValue = Cfg.MonitorDevice;
                PreviewCheck.IsChecked = Cfg.PreviewWindow;
                ColsCombo.SelectedItem = Cfg.Cols;
                RowsCombo.SelectedItem = Cfg.Rows;
                LongPressCheck.IsChecked = Cfg.LongPressToEdit;
                AutoPagesCheck.IsChecked = Cfg.AutoPages;
                PanelMouseCombo.SelectedValue = Cfg.PanelMouse;
                AnimCombo.SelectedValue = Cfg.Animations;
                AccentBox.Text = Cfg.Accent;
                BackgroundCombo.SelectedValue = Cfg.Background;
                BgColorBox.Text = Cfg.BackgroundColor;
                BgImageBox.Text = Cfg.BackgroundImage;
                BgDimSlider.Value = Cfg.BackgroundDim;
                SoundCombo.SelectedValue = Cfg.PressSound;
                SoundFileBox.Text = Cfg.PressSoundFile;
                SoundVolSlider.Value = Cfg.PressVolume;
                Clock24Check.IsChecked = Cfg.Clock24h;
                AutostartCheck.IsChecked = Cfg.StartWithWindows;
                TouchRecoveryCheck.IsChecked = Cfg.RecoverTouchscreensOnStartup;
                LiveStripCheck.IsChecked = Cfg.LiveStrip;
                NightDimCheck.IsChecked = Cfg.NightDim;
                NightFromCombo.SelectedValue = Cfg.NightFrom; NightToCombo.SelectedValue = Cfg.NightTo;
                NightLevelSlider.Value = Cfg.NightLevel;
                IdleCombo.SelectedValue = Cfg.IdleSeconds;
                if (IdleCombo.SelectedIndex < 0) IdleCombo.SelectedValue = 60;
                AmbientCombo.SelectedValue = Cfg.AmbientStyle;
                CycleCombo.SelectedItem = Cfg.CycleSeconds;
                if (CycleCombo.SelectedIndex < 0) CycleCombo.SelectedItem = 20;
                DimSlider.Value = Cfg.AmbientDim;
                PhotosFolderBox.Text = Cfg.PhotosFolder;
                WeatherCityBox.Text = Cfg.WeatherCity;
                FahrenheitCheck.IsChecked = Cfg.Fahrenheit;
                ObsEnabledCheck.IsChecked = Cfg.ObsEnabled;
                ObsHostBox.Text = Cfg.ObsHost;
                ObsPortBox.Text = Cfg.ObsPort.ToString();
                ObsPasswordBox.Password = Cfg.ObsPassword;
            }
            finally { _loading = false; }
            UpdateSettingsVisibility();
            UpdateScreenInfo();
        }

        void UpdateSettingsVisibility()
        {
            BgColorPanel.Visibility = Cfg.Background == BackgroundStyle.Solid ? Visibility.Visible : Visibility.Collapsed;
            BgImagePanel.Visibility = Cfg.Background == BackgroundStyle.Image ? Visibility.Visible : Visibility.Collapsed;
            SoundFilePanel.Visibility = Cfg.PressSound == PressSound.Custom ? Visibility.Visible : Visibility.Collapsed;
            DimLabel.Text = $"Dim screensaver ({Cfg.AmbientDim * 100:0}%)";
            BgDimLabel.Text = $"Darken image ({Cfg.BackgroundDim * 100:0}%)";
            SoundVolLabel.Text = $"Sound volume ({Cfg.PressVolume * 100:0}%)";
        }

        void UpdateScreenInfo()
        {
            var s = DeckWindow.FindScreen(Cfg);
            ScreenInfo.Text = Cfg.PreviewWindow || s == null
                ? (s == null ? "· touchscreen not found — showing a preview window" : "· preview window")
                : $"· deck on {s.DeviceName.Replace(@"\\.\", "")} ({s.Bounds.Width}×{s.Bounds.Height}) — {DeckWindow.ScreenReason(Cfg)}";
            var warn = DeckWindow.TouchMappingWarning();
            TouchWarnText.Text = warn ?? "";
            TouchWarnBorder.Visibility = warn == null ? Visibility.Collapsed : Visibility.Visible;
        }

        void Setting_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            string oldScreen = Cfg.MonitorDevice, oldAccent = Cfg.Accent, oldBgColor = Cfg.BackgroundColor, oldBgImage = Cfg.BackgroundImage;
            bool oldPreview = Cfg.PreviewWindow, oldAuto = Cfg.StartWithWindows, oldObs = Cfg.ObsEnabled;
            var oldBg = Cfg.Background; var oldPanel = Cfg.PanelMouse; var oldAnim = Cfg.Animations;
            double oldDim = Cfg.BackgroundDim;
            int oldRows = Cfg.Rows, oldCols = Cfg.Cols;

            Cfg.MonitorDevice = ScreenCombo.SelectedValue as string ?? "";
            Cfg.PreviewWindow = PreviewCheck.IsChecked == true;
            if (ColsCombo.SelectedItem is int cols) Cfg.Cols = cols;
            if (RowsCombo.SelectedItem is int rows) Cfg.Rows = rows;
            Cfg.LongPressToEdit = LongPressCheck.IsChecked == true;
            Cfg.AutoPages = AutoPagesCheck.IsChecked == true;
            if (PanelMouseCombo.SelectedValue is PanelMouseMode pm) Cfg.PanelMouse = pm;
            if (AnimCombo.SelectedValue is AnimationLevel al) Cfg.Animations = al;
            var accentText = AccentBox.Text.Trim();
            if (accentText.Length >= 4 && Theme.Parse(accentText, Colors.Transparent) != Colors.Transparent) Cfg.Accent = accentText.StartsWith('#') ? accentText : "#" + accentText;
            if (BackgroundCombo.SelectedValue is BackgroundStyle bs) Cfg.Background = bs;
            var bgText = BgColorBox.Text.Trim();
            if (bgText.Length >= 4 && Theme.Parse(bgText, Colors.Transparent) != Colors.Transparent) Cfg.BackgroundColor = bgText;
            Cfg.BackgroundImage = BgImageBox.Text.Trim();
            Cfg.BackgroundDim = Math.Round(BgDimSlider.Value, 2);
            if (SoundCombo.SelectedValue is PressSound ps) Cfg.PressSound = ps;
            Cfg.PressSoundFile = SoundFileBox.Text.Trim();
            Cfg.PressVolume = Math.Round(SoundVolSlider.Value, 2);
            Cfg.Clock24h = Clock24Check.IsChecked == true;
            Cfg.StartWithWindows = AutostartCheck.IsChecked == true;
            Cfg.RecoverTouchscreensOnStartup = TouchRecoveryCheck.IsChecked == true;
            Cfg.LiveStrip = LiveStripCheck.IsChecked == true;
            Cfg.NightDim = NightDimCheck.IsChecked == true;
            if (NightFromCombo.SelectedValue is int nf) Cfg.NightFrom = nf;
            if (NightToCombo.SelectedValue is int nt) Cfg.NightTo = nt;
            Cfg.NightLevel = Math.Round(NightLevelSlider.Value, 2);
            if (IdleCombo.SelectedValue is int idle) Cfg.IdleSeconds = idle;
            if (AmbientCombo.SelectedValue is AmbientStyle st) Cfg.AmbientStyle = st;
            if (CycleCombo.SelectedItem is int cyc) Cfg.CycleSeconds = cyc;
            Cfg.AmbientDim = Math.Round(DimSlider.Value, 2);
            Cfg.PhotosFolder = PhotosFolderBox.Text.Trim();
            Cfg.WeatherCity = WeatherCityBox.Text.Trim();
            Cfg.Fahrenheit = FahrenheitCheck.IsChecked == true;
            Cfg.ObsEnabled = ObsEnabledCheck.IsChecked == true;

            if (sender == SoundCombo && Cfg.PressSound == PressSound.Click) ClickSound.Play(Cfg); // preview the sound
            if (oldAuto != Cfg.StartWithWindows) AutoStart.Apply(Cfg.StartWithWindows);
            if (oldObs != Cfg.ObsEnabled) { AppHost.ApplyObsSettings(); UpdateObsStatus(); }
            bool recreate = oldScreen != Cfg.MonitorDevice || oldPreview != Cfg.PreviewWindow || oldAccent != Cfg.Accent || oldBg != Cfg.Background
                            || oldBgColor != Cfg.BackgroundColor || oldBgImage != Cfg.BackgroundImage || Math.Abs(oldDim - Cfg.BackgroundDim) > 0.001
                            || oldPanel != Cfg.PanelMouse || oldAnim != Cfg.Animations;
            AppHost.ConfigChanged(recreate);
            if (oldRows != Cfg.Rows || oldCols != Cfg.Cols) { RenderPreview(); SelectCell(_sel); }
            UpdateSettingsVisibility();
            UpdateScreenInfo();
        }

        async void TouchRecovery_Click(object sender, RoutedEventArgs e)
        {
            TouchRecoveryButton.IsEnabled = false;
            TouchRecoveryStatus.Text = "Waiting for Windows touchscreen recovery...";
            try { TouchRecoveryStatus.Text = await AppHost.RestartDeckAndTouchscreensAsync(); }
            finally { TouchRecoveryButton.IsEnabled = true; }
        }

        void RefreshScreens_Click(object sender, RoutedEventArgs e) { LoadSettings(); AppHost.RecreateDeck(); }

        void BgImage_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*" };
            if (dlg.ShowDialog(this) == true) BgImageBox.Text = dlg.FileName;
        }

        void SoundFile_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "Sounds|*.wav;*.mp3;*.wma;*.m4a|All files|*.*" };
            if (dlg.ShowDialog(this) == true) SoundFileBox.Text = dlg.FileName;
        }

        void PhotosFolder_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFolderDialog();
            if (dlg.ShowDialog(this) == true) PhotosFolderBox.Text = dlg.FolderName;
        }

        void ObsField_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Cfg.ObsHost = ObsHostBox.Text.Trim();
            if (int.TryParse(ObsPortBox.Text.Trim(), out var port) && port > 0 && port < 65536) Cfg.ObsPort = port;
            Cfg.ObsPassword = ObsPasswordBox.Password;
            AppHost.ScheduleSave();
        }

        void ObsConnect_Click(object sender, RoutedEventArgs e)
        {
            Cfg.ObsEnabled = true;
            ObsEnabledCheck.IsChecked = true;
            AppHost.SaveNow();
            AppHost.ApplyObsSettings();
            ObsStatusText.Text = "Connecting…";
        }

        void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{ConfigStore.Folder}\"") { UseShellExecute = true }); } catch { }
        }

        void Export_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog { Filter = "TouchDeck layout|*.json", FileName = $"TouchDeck layout {DateTime.Now:yyyy-MM-dd}.json" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                File.WriteAllText(dlg.FileName, ConfigStore.Serialize(Cfg));
                MessageBox.Show(this, "Exported. Note: passwords/tokens in it only work on this Windows account.", "TouchDeck");
            }
            catch (Exception ex) { MessageBox.Show(this, "Couldn't export: " + ex.Message, "TouchDeck"); }
        }

        void Import_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "TouchDeck layout|*.json|All files|*.*" };
            if (dlg.ShowDialog(this) != true) return;
            AppConfig imported;
            try { imported = ConfigStore.LoadFrom(dlg.FileName); }
            catch (Exception ex) { MessageBox.Show(this, "That file couldn't be read: " + ex.Message, "TouchDeck"); return; }
            if (MessageBox.Show(this, "Replace your current layout and settings with this file? Your current setup is backed up first.", "TouchDeck",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            ApplyLayout(imported, "import");
        }

        /// <summary>Replace the whole config (import / restore), keeping a copy of the current one first.</summary>
        internal void ApplyLayout(AppConfig imported, string why)
        {
            try { File.WriteAllText(Path.Combine(ConfigStore.Folder, $"config.before-{why}-{DateTime.Now:yyyyMMdd-HHmmss}.json"), ConfigStore.Serialize(Cfg)); } catch { }
            AppHost.Config = imported;
            AppHost.SaveNow();
            AppHost.ApplyObsSettings();
            AutoStart.Apply(imported.StartWithWindows);
            _page = 0; _sel = null;
            LoadSettings();
            RefreshPages();
            RenderPreview();
            SelectCell(null);
            AppHost.RecreateDeck();
        }

        void ResetKeys_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(this, "Replace ALL your pages and tiles with the default set? This can't be undone (use Export first if unsure).", "TouchDeck",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            Cfg.Pages = Defaults.CreatePages();
            _page = 0;
            Changed();
        }
    }

    /// <summary>Tiny text prompt (WPF has no built-in InputBox).</summary>
    public static class InputDialog
    {
        public static string? Ask(Window owner, string title, string prompt, string initial)
        {
            var box = new TextBox { Text = initial, Margin = new Thickness(0, 8, 0, 14), MinWidth = 300 };
            var ok = new Button { Content = "OK", IsDefault = true, Width = 90, Style = (Style)Application.Current.FindResource("AccentButton") };
            var cancel = new Button { Content = "Cancel", IsCancel = true, Width = 90, Margin = new Thickness(8, 0, 0, 0) };
            var w = new Window
            {
                Title = title, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = (Brush)Application.Current.FindResource("WindowBg"),
                Content = new StackPanel
                {
                    Margin = new Thickness(20),
                    Children =
                    {
                        new TextBlock { Text = prompt },
                        box,
                        new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
                    },
                },
            };
            ok.Click += (_, _) => w.DialogResult = true;
            w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
            return w.ShowDialog() == true ? box.Text : null;
        }
    }
}
