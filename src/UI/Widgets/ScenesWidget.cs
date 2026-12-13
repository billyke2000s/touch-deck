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

        string Mode => Config == null ? "roles" : WidgetSchemas.Get(Config, "mode");

        List<string> VisibleScenes()
        {
            var obs = AppHost.Obs;
            var hide = Config == null ? new HashSet<string>() : WidgetSchemas.Get(Config, "hide").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool helpers = Config != null && WidgetSchemas.GetBool(Config, "helpers");
            return obs.SceneNames.Where(s => !hide.Contains(s) && !(helpers && (s.TrimStart().StartsWith("[") || s.Contains("nested", StringComparison.OrdinalIgnoreCase)))).ToList();
        }

        string Signature() => Mode + "|" + AppHost.Obs.Connected + "|" + Cfg.ActiveSceneSet + "|" + string.Join(",", Cfg.SceneSets.Select(s => s.Name)) + "|" +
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
            else Highlight();
        }

        public override bool Tap(Point local)
        {
            var r = RegionAt(local);
            if (r == null) return true;
            if (r.StartsWith("role:")) _ = AppHost.Scenes.ShowRole(r[5..]);
            else if (r.StartsWith("scene:")) _ = AppHost.Obs.SetScene(r[6..]);
            else if (r.StartsWith("set:")) { AppHost.Scenes.ActivateSet(r[4..]); Rebuild(); }
            return true;
        }
    }
}
