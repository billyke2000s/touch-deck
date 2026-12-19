using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using TouchDeck.Core;

namespace TouchDeck.UI.Widgets
{
    /// <summary>
    /// Scene buttons loaded live from OBS. "roles" mode shows Gameplay / BRB / … for the active scene set
    /// (plus a set switcher); "all" mode shows every OBS scene and updates when you add/rename scenes in OBS.
    /// </summary>
    public sealed class ScenesWidget : TileView
    {
        static readonly Dictionary<string, Color> RoleColors = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Gameplay"] = Color.FromRgb(0x7C, 0x5C, 0xFF),
            ["Starting Soon"] = Color.FromRgb(0xFF, 0xB0, 0x20),
            ["BRB"] = Color.FromRgb(0xFF, 0x4F, 0x8B),
            ["Ending"] = Color.FromRgb(0xFF, 0x3B, 0x4E),
            ["Just Chatting"] = Color.FromRgb(0x00, 0xB4, 0xFF),
        };

        string _signature = "";
        readonly List<(Border box, string? scene, string? set)> _buttons = new();
        Grid _root = null!;
        double _W, _H;

        public ScenesWidget(int row, int col) : base(row, col) { }

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Theme.Accent(cfg)));
            if (b == null) return;
            _signature = "";
            _root = new Grid();
            FaceContent.Children.Add(Design(_root, out var canvas, hitTest: true));
            _W = canvas.Width; _H = canvas.Height;
            FaceContent.Children.Add(Ripples);
            Rebuild();
        }

        string Mode => Config == null ? "all" : WidgetSchemas.Get(Config, "mode");

        // ---- per-scene icons (hold a scene to pick one) ----
        /// <summary>Icons that suit stream scenes come first (Segoe Fluent / MDL2 glyph codes), then every other icon in the font.</summary>
        static readonly string[] Favourites =
        {
            // stream & media
            "E7FC", "E720", "E714", "E722", "E7C8", "E768", "E769", "E71A", "E892", "E893", "E8D6", "E767", "E74F", "E7F6", "E8B2", "E7F4", "E7F8", "E8EA", "E8B1", "E8EE",
            // people & chat
            "E716", "E77B", "E8BD", "E8F2", "E715", "E72D", "E8E1", "E8E0", "EB51", "EB52", "E734", "E735", "E76E", "E899",
            // time & mood
            "E823", "E916", "E787", "E708", "E706", "E945",
            // places & things
            "E80F", "E909", "E774", "E707", "E81D", "E804", "E709", "E8B9", "E790", "E70F", "EA86", "E7BE", "E8F1", "E8A5", "E8B7", "E719", "E8EF",
            // status
            "E946", "E7BA", "E783", "E73E", "E711", "E8FB", "E710", "E738", "E718", "E890", "E7B3",
            // tech
            "E713", "E895", "E72C", "E896", "E898", "E753", "E701", "E702", "E7E8", "E72E", "E785", "E9D9", "E8A9", "E80A", "E71D",
        };

        static List<string>? _allGlyphs;
        /// <summary>Favourites that exist in the installed icon font, then all the font's other icons.</summary>
        static List<string> PickerGlyphs()
        {
            if (_allGlyphs != null) return _allGlyphs;
            var (_, codes) = IconBrowser.LoadGlyphs();
            var have = new HashSet<int>(codes);
            var list = new List<string>();
            var seen = new HashSet<int>();
            foreach (var g in Favourites)
            {
                int c = int.Parse(g, System.Globalization.NumberStyles.HexNumber);
                if ((have.Count == 0 || have.Contains(c)) && seen.Add(c)) list.Add(g);
            }
            foreach (var c in codes) if (seen.Add(c)) list.Add(c.ToString("X4"));
            return _allGlyphs = list;
        }

        // picker scrolling (design units)
        Canvas? _pickView;
        FrameworkElement? _pickContent;
        double _pickScroll, _pickMax, _dragFrom = double.NaN;

        string? _picking; // scene/role currently choosing an icon for

        static string IconKey(string region) => "icon:" + region;
        string? IconFor(string region) => Config?.Props != null && Config.Props.TryGetValue(IconKey(region), out var g) && g.Length > 0 ? g : null;

        public override bool HandlesLongPress => true;

        public override bool LongPress(Point local)
        {
            var r = RegionAt(local);
            if (r == null || !(r.StartsWith("scene:") || r.StartsWith("role:"))) return false; // elsewhere: normal edit behaviour
            _picking = r;
            _pickScroll = 0;
            Rebuild();
            return true;
        }

        // Dragging inside the picker scrolls it (instead of swiping pages).
        public override bool CapturesDrag(Point local) => _picking != null;

        public override void DragMove(Point start, Point local)
        {
            if (_pickView == null || _pickContent == null || ActualHeight <= 0) return;
            if (double.IsNaN(_dragFrom)) _dragFrom = _pickScroll;
            double scale = _H / ActualHeight; // screen px -> design units
            _pickScroll = Math.Clamp(_dragFrom - (local.Y - start.Y) * scale, 0, _pickMax);
            Canvas.SetTop(_pickContent, -_pickScroll);
        }

        public override void DragEnd(Point local) => _dragFrom = double.NaN;

        List<string> VisibleScenes()
        {
            var obs = AppHost.Obs;
            var hide = Config == null ? new HashSet<string>() : WidgetSchemas.Get(Config, "hide").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool helpers = Config != null && WidgetSchemas.GetBool(Config, "helpers");
            return obs.SceneNames.Where(s => !hide.Contains(s) && !(helpers && (s.TrimStart().StartsWith("[") || s.Contains("nested", StringComparison.OrdinalIgnoreCase)))).ToList();
        }

        string Signature() => Mode + "|" + _picking + "|" + string.Join(",", (Config?.Props ?? new()).Where(kv => kv.Key.StartsWith("icon:")).Select(kv => kv.Key + kv.Value)) + "|" + AppHost.Obs.Connected + "|" + Cfg.ActiveSceneSet + "|" + string.Join(",", Cfg.SceneSets.Select(s => s.Name)) + "|" +
                              string.Join(",", Cfg.SceneRoles) + "|" + string.Join(",", AppHost.Obs.SceneNames) + "|" +
                              string.Join(";", Cfg.SceneSets.SelectMany(s => s.Scenes.Select(kv => kv.Key + "=" + kv.Value)));

        void Rebuild()
        {
            if (Config == null) return;
            _signature = Signature();
            _root.Children.Clear();
            _root.RowDefinitions.Clear();
            _buttons.Clear();
            var obs = AppHost.Obs;
            bool showSets = WidgetSchemas.GetBool(Config, "sets") && Mode == "roles" && Cfg.SceneSets.Count > 1;
            double pad = 12;

            if (!obs.Connected)
            {
                var t = Text(Math.Min(_H * 0.1, 24), FontWeights.Normal, 170);
                t.Text = Cfg.ObsEnabled ? "OBS isn't connected — " + obs.Status : "Turn on OBS in Settings to load your scenes";
                t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; t.TextWrapping = TextWrapping.Wrap; t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(20);
                _root.Children.Add(t);
                return;
            }

            if (_picking != null) { BuildPicker(pad); return; }

            var body = new Grid { Margin = new Thickness(pad) };
            if (showSets)
            {
                _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Math.Min(64, _H * 0.22)) });
                _root.RowDefinitions.Add(new RowDefinition());
                var chips = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(pad, pad, pad, 0), VerticalAlignment = VerticalAlignment.Center };
                var lbl = Text(16, FontWeights.SemiBold, 150); lbl.Text = "SET"; lbl.VerticalAlignment = VerticalAlignment.Center; lbl.Margin = new Thickness(4, 0, 10, 0);
                chips.Children.Add(lbl);
                foreach (var set in Cfg.SceneSets)
                {
                    bool active = set.Name.Equals(Cfg.ActiveSceneSet, StringComparison.OrdinalIgnoreCase);
                    var chip = new Border
                    {
                        CornerRadius = new CornerRadius(18), Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0), Tag = "region:set:" + set.Name,
                        Background = Theme.Brush(active ? Theme.Accent(Cfg) : Color.FromArgb(40, 255, 255, 255)),
                        Child = new TextBlock { Text = set.Name, FontFamily = Theme.UiFont, FontSize = 18, FontWeight = active ? FontWeights.Bold : FontWeights.Normal, Foreground = Brushes.White },
                    };
                    chips.Children.Add(chip);
                }
                _root.Children.Add(new ScrollViewer { Content = chips, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });
                Grid.SetRow(body, 1);
            }
            _root.Children.Add(body);

            var items = new List<(string title, string sub, string region, string? scene, Color color, bool missing)>();
            if (Mode == "all")
            {
                foreach (var s in VisibleScenes())
                {
                    var role = SceneLogic.RoleOf(Cfg, s);
                    items.Add((s, role ?? "", "scene:" + s, s, role != null && RoleColors.TryGetValue(role, out var c) ? c : Color.FromRgb(0x4A, 0x52, 0x6A), false));
                }
            }
            else
            {
                foreach (var role in Cfg.SceneRoles)
                {
                    var scene = SceneLogic.SceneFor(Cfg, Cfg.ActiveSceneSet, role);
                    items.Add((role, scene ?? "not set", "role:" + role, scene, RoleColors.TryGetValue(role, out var c) ? c : Color.FromRgb(0x4A, 0x52, 0x6A), scene == null));
                }
            }
            if (items.Count == 0)
            {
                var t = Text(22, FontWeights.Normal, 160); t.Text = "No scenes"; t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
                body.Children.Add(t);
                return;
            }
            double areaW = _W - pad * 2, areaH = (showSets ? _H - Math.Min(64, _H * 0.22) : _H) - pad * 2;
            int cols = Math.Clamp((int)Math.Round(Math.Sqrt(items.Count * areaW / Math.Max(1, areaH))), 1, items.Count);
            int rows = (int)Math.Ceiling(items.Count / (double)cols);
            var grid = new UniformGrid { Columns = cols, Rows = rows };
            double cellH = areaH / rows, cellW = areaW / cols;
            double fs = Math.Clamp(Math.Min(cellH * 0.24, cellW * 0.13), 14, 40);
            foreach (var (title, sub, region, scene, color, missing) in items)
            {
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                if (IconFor(region) is string glyph && int.TryParse(glyph, System.Globalization.NumberStyles.HexNumber, null, out int code))
                {
                    sp.Children.Add(new TextBlock
                    {
                        Text = char.ConvertFromUtf32(code), FontFamily = Theme.IconFont, FontSize = Math.Clamp(Math.Min(cellH * 0.34, cellW * 0.3), 16, 64),
                        Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4),
                    });
                }
                var t1 = Text(fs, FontWeights.Bold); t1.Text = title; t1.HorizontalAlignment = HorizontalAlignment.Center; t1.TextAlignment = TextAlignment.Center;
                sp.Children.Add(t1);
                if (sub.Length > 0 && cellH > 70)
                {
                    var t2 = Text(fs * 0.48, FontWeights.Normal, missing ? (byte)110 : (byte)170); t2.Text = sub; t2.HorizontalAlignment = HorizontalAlignment.Center;
                    sp.Children.Add(t2);
                }
                var box = new Border
                {
                    Margin = new Thickness(5), CornerRadius = new CornerRadius(Math.Min(cellH, cellW) * 0.14), Tag = "region:" + region, Child = sp,
                    Background = new LinearGradientBrush(Theme.Mix(color, Theme.Bg, missing ? 0.85 : 0.5), Theme.Mix(color, Theme.Bg, missing ? 0.92 : 0.78), 90),
                    BorderBrush = Theme.Brush(Theme.WithAlpha(color, 90)), BorderThickness = new Thickness(1.5), Opacity = missing ? 0.6 : 1,
                };
                grid.Children.Add(box);
                _buttons.Add((box, scene, null));
            }
            body.Children.Add(grid);
            Highlight();
        }

        void BuildPicker(double pad)
        {
            string name = _picking!.Substring(_picking.IndexOf(':') + 1);
            var dock = new DockPanel { Margin = new Thickness(pad) };
            var head = new DockPanel { Margin = new Thickness(4, 0, 4, 8) };
            DockPanel.SetDock(head, Dock.Top);
            var title = Text(Math.Min(_H * 0.09, 26), FontWeights.SemiBold, 220); title.Text = $"Icon for \"{name}\""; title.VerticalAlignment = VerticalAlignment.Center;
            Border Btn(string text, string region, Color c) => new()
            {
                Tag = "region:" + region, CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 6, 18, 6), Margin = new Thickness(8, 0, 0, 0),
                Background = Theme.Brush(c), Child = new TextBlock { Text = text, FontFamily = Theme.UiFont, FontSize = Math.Min(_H * 0.08, 22), Foreground = Brushes.White },
            };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(Btn("No icon", "pick:none", Color.FromArgb(60, 255, 255, 255)));
            buttons.Children.Add(Btn("Cancel", "cancel", Color.FromArgb(60, 255, 255, 255)));
            DockPanel.SetDock(buttons, Dock.Right);
            head.Children.Add(buttons); head.Children.Add(title);
            dock.Children.Add(head);

            double areaW = _W - pad * 2, areaH = _H - pad * 2 - Math.Min(_H * 0.09, 26) * 2.2;
            var glyphs = PickerGlyphs();
            // Size cells so a whole number of rows fits plus ~10% of the next one peeking in at the bottom,
            // which shows there's more to scroll.
            int fullRows = Math.Max(1, (int)Math.Floor(areaH / 120.0));
            double cell = areaH / (fullRows + 0.1);
            int cols = Math.Max(1, (int)Math.Floor(areaW / cell));
            int rows = (int)Math.Ceiling(glyphs.Count / (double)cols);
            var grid = new UniformGrid { Columns = cols, Rows = rows, Width = cols * cell, Height = rows * cell };
            var current = IconFor(_picking);
            foreach (var g in glyphs)
            {
                bool sel = g.Equals(current, StringComparison.OrdinalIgnoreCase);
                grid.Children.Add(new Border
                {
                    Tag = "region:pick:" + g, Margin = new Thickness(3), CornerRadius = new CornerRadius(cell * 0.18),
                    Background = Theme.Brush(sel ? Theme.Accent(Cfg) : Color.FromArgb(35, 255, 255, 255)),
                    Child = new TextBlock
                    {
                        Text = char.ConvertFromUtf32(int.Parse(g, System.Globalization.NumberStyles.HexNumber)), FontFamily = Theme.IconFont, FontSize = cell * 0.46,
                        Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
                    },
                });
            }
            var view = new Canvas { ClipToBounds = true, Height = areaH, Width = areaW, Background = Brushes.Transparent };
            Canvas.SetLeft(grid, (areaW - cols * cell) / 2);
            _pickMax = Math.Max(0, rows * cell - areaH);
            _pickScroll = Math.Clamp(_pickScroll, 0, _pickMax);
            Canvas.SetTop(grid, -_pickScroll);
            view.Children.Add(grid);
            _pickView = view; _pickContent = grid;
            title.Text = $"Icon for \"{name}\"  ·  drag to scroll ({glyphs.Count})";
            dock.Children.Add(view);
            _root.Children.Add(dock);
        }

        void Highlight()
        {
            var current = AppHost.Obs.CurrentScene;
            foreach (var (box, scene, _) in _buttons)
            {
                bool on = scene != null && scene == current;
                box.BorderBrush = on ? Brushes.White : Theme.Brush(Color.FromArgb(70, 255, 255, 255));
                box.BorderThickness = new Thickness(on ? 4 : 1.5);
                box.Effect = on ? new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.7, Color = Colors.White } : null;
            }
        }

        public override void UpdateLive(LiveContext c)
        {
            if (Config == null) return;
            if (Signature() != _signature) Rebuild();
            else if (_picking == null) Highlight();
        }

        public override bool Tap(Point local)
        {
            var r = RegionAt(local);
            if (_picking != null)
            {
                if (r != null && r.StartsWith("pick:") && Config != null)
                {
                    var g = r[5..];
                    if (g == "none") Config.Props.Remove(IconKey(_picking)); else Config.Props[IconKey(_picking)] = g;
                    AppHost.ScheduleSave();
                }
                if (r != null && (r.StartsWith("pick:") || r == "cancel")) { _picking = null; _pickView = null; _pickContent = null; Rebuild(); }
                return true;
            }
            if (r == null) return true;
            if (r.StartsWith("role:")) _ = AppHost.Scenes.ShowRole(r[5..]);
            else if (r.StartsWith("scene:")) _ = AppHost.Obs.SetScene(r[6..]);
            else if (r.StartsWith("set:")) { AppHost.Scenes.ActivateSet(r[4..]); Rebuild(); }
            return true;
        }
    }
}
