using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using TouchDeck.Core;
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
            _loading = true;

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
                new Opt(ActionType.TypeText, "Type text"),
                new Opt(ActionType.Launch, "Open a program or file"),
                new Opt(ActionType.OpenUrl, "Open a website"),
                new Opt(ActionType.Media, "Media / volume"),
                new Opt(ActionType.ObsScene, "OBS: switch scene"),
                new Opt(ActionType.ObsToggleStream, "OBS: start / stop stream"),
                new Opt(ActionType.ObsToggleRecord, "OBS: start / stop recording"),
                new Opt(ActionType.ObsToggleMute, "OBS: mute / unmute a source"),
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
                new Opt(AnimationLevel.Full, "Full (ripples, swipes, moving background)"),
                new Opt(AnimationLevel.Reduced, "Reduced (quick, lighter)"),
                new Opt(AnimationLevel.Off, "Off"),
            };
            AmbientCombo.ItemsSource = new[]
            {
                new Opt(AmbientStyle.Auto, "Auto (now playing when music is on, else dashboard)"),
                new Opt(AmbientStyle.Dashboard, "Dashboard (clock, music, CPU/GPU/RAM)"),
                new Opt(AmbientStyle.NowPlaying, "Now playing"),
                new Opt(AmbientStyle.Clock, "Big clock"),
            };
            IdleCombo.ItemsSource = new[]
            {
                new Opt(0, "Never"), new Opt(15, "15 seconds"), new Opt(30, "30 seconds"), new Opt(60, "1 minute"),
                new Opt(120, "2 minutes"), new Opt(300, "5 minutes"), new Opt(600, "10 minutes"), new Opt(1800, "30 minutes"),
            };
            ColsCombo.ItemsSource = Enumerable.Range(1, 10).ToList();
            RowsCombo.ItemsSource = Enumerable.Range(1, 8).ToList();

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
        }

        void OnObsState() => Dispatcher.InvokeAsync(UpdateObsStatus);

        void UpdateObsStatus()
        {
            var obs = AppHost.Obs;
            string text = !Cfg.ObsEnabled ? "OBS: off" : obs.Connected ? $"OBS: connected{(obs.CurrentScene != "" ? " · " + obs.CurrentScene : "")}" : "OBS: " + obs.Status;
            ObsStatusHeader.Text = text;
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

        public void ShowSettingsTab() => Tabs.SelectedIndex = 1;

        // ================================================================ pages
        PageConfig CurrentPage => Cfg.Pages[Math.Clamp(_page, 0, Cfg.Pages.Count - 1)];

        void RefreshPages()
        {
            bool old = _loading; _loading = true;
            _page = Math.Clamp(_page, 0, Cfg.Pages.Count - 1);
            PageCombo.ItemsSource = Cfg.Pages.Select((p, i) => $"{i + 1}. {p.Name}").ToList();
            PageCombo.SelectedIndex = _page;
            TargetPageCombo.ItemsSource = Cfg.Pages.Select((p, i) => $"{i + 1}. {p.Name}").ToList();
            _loading = old;
        }

        void PageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || PageCombo.SelectedIndex < 0) return;
            _page = PageCombo.SelectedIndex;
            RenderPreview();
            SelectCell(_sel);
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
            _page = j;
            Changed();
        }

        void DeletePage_Click(object sender, RoutedEventArgs e)
        {
            if (Cfg.Pages.Count <= 1) { MessageBox.Show(this, "You need at least one page.", "TouchDeck"); return; }
            if (MessageBox.Show(this, $"Delete page \"{CurrentPage.Name}\" and all its keys?", "TouchDeck", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            Cfg.Pages.RemoveAt(_page);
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
            PreviewGrid.Columns = Cfg.Cols;
            PreviewGrid.Rows = Cfg.Rows;
            PreviewGrid.Width = 1080;
            PreviewGrid.Height = 1080.0 * Cfg.Rows / Cfg.Cols;
            for (int r = 0; r < Cfg.Rows; r++)
                for (int c = 0; c < Cfg.Cols; c++)
                    PreviewGrid.Children.Add(BuildPreviewTile(r, c));
        }

        FrameworkElement BuildPreviewTile(int r, int c)
        {
            var b = CurrentPage.Get(r, c);
            bool selected = _sel.HasValue && _sel.Value.Row == r && _sel.Value.Col == c;
            var color = b != null ? Theme.Parse(b.Color, Theme.Accent(Cfg)) : Color.FromRgb(0x30, 0x33, 0x44);
            var content = new Grid { Width = 200, Height = 200 };
            if (b == null)
            {
                content.Children.Add(new TextBlock { Text = "+", FontSize = 60, Foreground = Theme.Brush(Color.FromArgb(60, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            }
            else
            {
                string? icon = b.Tile switch
                {
                    TileKind.Clock => "glyph:E823",
                    TileKind.Cpu or TileKind.Gpu or TileKind.Ram => "glyph:E9D9",
                    TileKind.NowPlaying => "glyph:E8D6",
                    _ => b.Icon,
                };
                string label = b.Tile switch
                {
                    TileKind.Clock => "Clock",
                    TileKind.Cpu => "CPU",
                    TileKind.Gpu => "GPU",
                    TileKind.Ram => "RAM",
                    TileKind.NowPlaying => "Now playing",
                    _ => b.Label,
                };
                var ic = Theme.BuildIcon(icon, Colors.White, string.IsNullOrWhiteSpace(label) ? 90 : 70);
                if (ic != null) { ic.Margin = new Thickness(10, 20, 10, string.IsNullOrWhiteSpace(label) ? 20 : 64); content.Children.Add(ic); }
                if (!string.IsNullOrWhiteSpace(label))
                    content.Children.Add(new TextBlock
                    {
                        Text = label, FontSize = ic != null ? 24 : 32, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                        TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 64,
                        Margin = new Thickness(10, 0, 10, ic != null ? 16 : 0), VerticalAlignment = ic != null ? VerticalAlignment.Bottom : VerticalAlignment.Center,
                    });
            }
            var tile = new Border
            {
                Margin = new Thickness(6), CornerRadius = new CornerRadius(22), Cursor = Cursors.Hand, AllowDrop = true,
                Background = b != null
                    ? new LinearGradientBrush(Theme.Mix(color, Theme.Bg, 0.45), Theme.Mix(color, Theme.Bg, 0.78), 90)
                    : Theme.Brush(Color.FromArgb(10, 255, 255, 255)),
                BorderBrush = selected ? Theme.Brush(Theme.Accent(Cfg)) : Theme.Brush(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(selected ? 4 : 1),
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
                    SwapCells(fr, fc, r, c);
            };
            return tile;
        }

        void SwapCells(int r1, int c1, int r2, int c2)
        {
            if (r1 == r2 && c1 == c2) return;
            var p = CurrentPage;
            var a = p.Get(r1, c1);
            var b = p.Get(r2, c2);
            p.Buttons.Remove(a!); p.Buttons.Remove(b!);
            if (a != null) { a.Row = r2; a.Col = c2; p.Buttons.Add(a); }
            if (b != null) { b.Row = r1; b.Col = c1; p.Buttons.Add(b); }
            _sel = (r2, c2);
            RenderPreview();
            SelectCell(_sel);
            AppHost.ConfigChanged();
        }

        // ================================================================ selection / property panel
        void SelectCell((int Row, int Col)? cell)
        {
            if (cell.HasValue && (cell.Value.Row >= Cfg.Rows || cell.Value.Col >= Cfg.Cols)) cell = null;
            _sel = cell;
            _loading = true;
            try
            {
                PropsPanel.IsEnabled = cell.HasValue;
                var b = cell.HasValue ? CurrentPage.Get(cell.Value.Row, cell.Value.Col) : null;
                SelectedTitle.Text = cell.HasValue ? $"Key — row {cell.Value.Row + 1}, column {cell.Value.Col + 1}" : "Select a key on the left";
                b ??= new ButtonConfig { Color = Cfg.Accent };
                LabelBox.Text = b.Label;
                IconBox.Text = b.Icon;
                ColorBox.Text = b.Color;
                TileCombo.SelectedValue = b.Tile;
                ActionCombo.SelectedValue = b.Action;
                HotkeyBox.Text = b.Action == ActionType.Hotkey ? b.Value : "";
                ValueBox.Text = b.Action is ActionType.TypeText or ActionType.Launch or ActionType.OpenUrl ? b.Value : "";
                ArgsBox.Text = b.Args;
                MediaCombo.SelectedValue = b.Media;
                ObsNameCombo.Text = b.Action is ActionType.ObsScene or ActionType.ObsToggleMute ? b.Value : "";
                TargetPageCombo.SelectedIndex = Math.Clamp(b.TargetPage, 0, Cfg.Pages.Count - 1);
            }
            finally { _loading = false; }
            UpdateActionPanels();
            // refresh selection outline
            foreach (var child in PreviewGrid.Children.OfType<Border>())
            {
                var (r, c) = ((int, int))child.Tag;
                bool sel = _sel.HasValue && _sel.Value.Row == r && _sel.Value.Col == c;
                child.BorderBrush = sel ? Theme.Brush(Theme.Accent(Cfg)) : Theme.Brush(Color.FromArgb(40, 255, 255, 255));
                child.BorderThickness = new Thickness(sel ? 4 : 1);
            }
        }

        ActionType SelectedAction => ActionCombo.SelectedValue is ActionType a ? a : ActionType.None;

        void UpdateActionPanels()
        {
            var a = SelectedAction;
            HotkeyPanel.Visibility = a == ActionType.Hotkey ? Visibility.Visible : Visibility.Collapsed;
            ValuePanel.Visibility = a is ActionType.TypeText or ActionType.Launch or ActionType.OpenUrl ? Visibility.Visible : Visibility.Collapsed;
            ArgsPanel.Visibility = a == ActionType.Launch ? Visibility.Visible : Visibility.Collapsed;
            BrowseButton.Visibility = a == ActionType.Launch ? Visibility.Visible : Visibility.Collapsed;
            ValueCaption.Text = a switch
            {
                ActionType.TypeText => "Text to type",
                ActionType.Launch => "Program, file or shortcut",
                ActionType.OpenUrl => "Web address",
                _ => "Value",
            };
            MediaPanel.Visibility = a == ActionType.Media ? Visibility.Visible : Visibility.Collapsed;
            ObsPanel.Visibility = a is ActionType.ObsScene or ActionType.ObsToggleMute ? Visibility.Visible : Visibility.Collapsed;
            ObsCaption.Text = a == ActionType.ObsScene ? "Scene name" : "Audio source name (e.g. Mic/Aux, Desktop Audio)";
            ObsHint.Text = AppHost.Obs.Connected ? "Press ↻ to load names from OBS." : "OBS isn't connected — you can still type the exact name.";
            PagePanel.Visibility = a == ActionType.PageGoTo ? Visibility.Visible : Visibility.Collapsed;
            HotkeyError.Text = a == ActionType.Hotkey && HotkeyBox.Text.Length > 0 && !Hotkey.TryParse(HotkeyBox.Text, out _) ? "Can't read that key combo." : "";
        }

        ButtonConfig ReadFields()
        {
            var a = SelectedAction;
            return new ButtonConfig
            {
                Label = LabelBox.Text,
                Icon = IconBox.Text.Trim(),
                Color = ColorBox.Text.Trim(),
                Tile = TileCombo.SelectedValue is TileKind t ? t : TileKind.Normal,
                Action = a,
                Value = a switch
                {
                    ActionType.Hotkey => HotkeyBox.Text.Trim(),
                    ActionType.TypeText => ValueBox.Text,
                    ActionType.Launch or ActionType.OpenUrl => ValueBox.Text.Trim(),
                    ActionType.ObsScene or ActionType.ObsToggleMute => ObsNameCombo.Text.Trim(),
                    _ => "",
                },
                Args = a == ActionType.Launch ? ArgsBox.Text : "",
                Media = MediaCombo.SelectedValue is MediaCommand m ? m : MediaCommand.PlayPause,
                TargetPage = Math.Max(0, TargetPageCombo.SelectedIndex),
            };
        }

        void Field_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || !_sel.HasValue) return;
            UpdateActionPanels();
            var b = ReadFields();
            CurrentPage.Set(b, _sel.Value.Row, _sel.Value.Col);
            ReplacePreviewTile(_sel.Value.Row, _sel.Value.Col);
            AppHost.ConfigChanged();
        }

        void ReplacePreviewTile(int r, int c)
        {
            int idx = r * Cfg.Cols + c;
            if (idx < 0 || idx >= PreviewGrid.Children.Count) { RenderPreview(); return; }
            PreviewGrid.Children.RemoveAt(idx);
            PreviewGrid.Children.Insert(idx, BuildPreviewTile(r, c));
        }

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
            var dlg = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico|All files|*.*" };
            if (dlg.ShowDialog(this) == true) IconBox.Text = dlg.FileName;
        }

        void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd;*.url|All files|*.*", DereferenceLinks = false };
            if (dlg.ShowDialog(this) != true) return;
            ValueBox.Text = dlg.FileName;
            if (string.IsNullOrWhiteSpace(LabelBox.Text)) LabelBox.Text = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
        }

        async void ObsRefresh_Click(object sender, RoutedEventArgs e)
        {
            if (!AppHost.Obs.Connected) { ObsHint.Text = "OBS isn't connected. Check the Settings tab."; return; }
            var names = SelectedAction == ActionType.ObsScene ? await AppHost.Obs.GetSceneNames() : await AppHost.Obs.GetInputNames();
            var text = ObsNameCombo.Text;
            ObsNameCombo.ItemsSource = names;
            ObsNameCombo.Text = text;
            ObsNameCombo.IsDropDownOpen = names.Count > 0;
        }

        async void Test_Click(object sender, RoutedEventArgs e)
        {
            if (!_sel.HasValue) return;
            var b = ReadFields();
            if (b.Action is ActionType.Hotkey or ActionType.TypeText)
            {
                // give you a moment to click into the target window
                SelectedTitle.Text = "Sending in 3 s — click the window you want it to go to…";
                await System.Threading.Tasks.Task.Delay(3000);
                SelectCell(_sel);
            }
            await AppHost.Runner.RunAsync(b);
        }

        void Copy_Click(object sender, RoutedEventArgs e)
        {
            if (_sel.HasValue) _clipboard = CurrentPage.Get(_sel.Value.Row, _sel.Value.Col)?.Clone();
        }

        void Paste_Click(object sender, RoutedEventArgs e)
        {
            if (!_sel.HasValue || _clipboard == null) return;
            CurrentPage.Set(_clipboard.Clone(), _sel.Value.Row, _sel.Value.Col);
            Changed();
        }

        void Clear_Click(object sender, RoutedEventArgs e)
        {
            if (!_sel.HasValue) return;
            CurrentPage.Set(null, _sel.Value.Row, _sel.Value.Col);
            Changed();
        }

        // ================================================================ settings tab
        void LoadSettings()
        {
            _loading = true;
            try
            {
                var screens = new List<Opt> { new("", "Auto-detect (the 2:1 / smallest extra screen)") };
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
                AnimCombo.SelectedValue = Cfg.Animations;
                AccentBox.Text = Cfg.Accent;
                Clock24Check.IsChecked = Cfg.Clock24h;
                AutostartCheck.IsChecked = Cfg.StartWithWindows;
                IdleCombo.SelectedValue = Cfg.IdleSeconds;
                if (IdleCombo.SelectedIndex < 0) IdleCombo.SelectedValue = 60;
                AmbientCombo.SelectedValue = Cfg.AmbientStyle;
                DimSlider.Value = Cfg.AmbientDim;
                DimLabel.Text = $"Dim screensaver ({Cfg.AmbientDim * 100:0}%)";
                ObsEnabledCheck.IsChecked = Cfg.ObsEnabled;
                ObsHostBox.Text = Cfg.ObsHost;
                ObsPortBox.Text = Cfg.ObsPort.ToString();
                ObsPasswordBox.Password = Cfg.ObsPassword;
            }
            finally { _loading = false; }
            UpdateScreenInfo();
        }

        void UpdateScreenInfo()
        {
            var s = DeckWindow.FindScreen(Cfg);
            ScreenInfo.Text = Cfg.PreviewWindow || s == null
                ? (s == null ? "· touchscreen not found — showing a preview window" : "· preview window")
                : $"· deck on {s.DeviceName.Replace(@"\\.\", "")} ({s.Bounds.Width}×{s.Bounds.Height})";
        }

        void Setting_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            string oldScreen = Cfg.MonitorDevice, oldAccent = Cfg.Accent;
            bool oldPreview = Cfg.PreviewWindow, oldAuto = Cfg.StartWithWindows, oldObs = Cfg.ObsEnabled;
            int oldRows = Cfg.Rows, oldCols = Cfg.Cols;

            Cfg.MonitorDevice = ScreenCombo.SelectedValue as string ?? "";
            Cfg.PreviewWindow = PreviewCheck.IsChecked == true;
            if (ColsCombo.SelectedItem is int cols) Cfg.Cols = cols;
            if (RowsCombo.SelectedItem is int rows) Cfg.Rows = rows;
            Cfg.LongPressToEdit = LongPressCheck.IsChecked == true;
            if (AnimCombo.SelectedValue is AnimationLevel al) Cfg.Animations = al;
            var accentText = AccentBox.Text.Trim();
            if (Theme.Parse(accentText, Colors.Transparent) != Colors.Transparent) Cfg.Accent = accentText.StartsWith('#') ? accentText : "#" + accentText;
            Cfg.Clock24h = Clock24Check.IsChecked == true;
            Cfg.StartWithWindows = AutostartCheck.IsChecked == true;
            if (IdleCombo.SelectedValue is int idle) Cfg.IdleSeconds = idle;
            if (AmbientCombo.SelectedValue is AmbientStyle st) Cfg.AmbientStyle = st;
            Cfg.AmbientDim = Math.Round(DimSlider.Value, 2);
            DimLabel.Text = $"Dim screensaver ({Cfg.AmbientDim * 100:0}%)";
            Cfg.ObsEnabled = ObsEnabledCheck.IsChecked == true;

            if (oldAuto != Cfg.StartWithWindows) AutoStart.Apply(Cfg.StartWithWindows);
            if (oldObs != Cfg.ObsEnabled) { AppHost.ApplyObsSettings(); UpdateObsStatus(); }
            bool recreate = oldScreen != Cfg.MonitorDevice || oldPreview != Cfg.PreviewWindow || oldAccent != Cfg.Accent;
            AppHost.ConfigChanged(recreate);
            if (oldRows != Cfg.Rows || oldCols != Cfg.Cols) { RenderPreview(); SelectCell(_sel); }
            UpdateScreenInfo();
        }

        void RefreshScreens_Click(object sender, RoutedEventArgs e) { LoadSettings(); AppHost.RecreateDeck(); }

        void ObsField_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Cfg.ObsHost = ObsHostBox.Text.Trim();
            if (int.TryParse(ObsPortBox.Text.Trim(), out var port) && port > 0 && port < 65536) Cfg.ObsPort = port;
            Cfg.ObsPassword = ObsPasswordBox.Password;
            AppHost.ConfigChanged();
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

        void ResetKeys_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(this, "Replace ALL your pages and keys with the default set? This can't be undone.", "TouchDeck",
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
