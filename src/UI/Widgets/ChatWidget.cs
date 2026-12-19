using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TouchDeck.Core;
using TouchDeck.Services;

namespace TouchDeck.UI.Widgets
{
    /// <summary>Read-only Twitch chat, newest at the bottom. Hold a message to shout out its sender.</summary>
    public sealed class ChatWidget : TileView
    {
        TwitchChat? _chat;
        StackPanel _list = null!;
        Grid _canvas = null!;
        TextBlock _status = null!;
        Border? _confirm;
        string? _target; // login being shouted out
        bool _dirty;
        readonly DispatcherTimer _redraw = new() { Interval = TimeSpan.FromMilliseconds(250) };

        public ChatWidget(int row, int col) : base(row, col)
        {
            _redraw.Tick += (_, _) => { if (_dirty) { _dirty = false; Draw(); } };
        }

        string ChannelName => Config == null ? "" :
            (WidgetSchemas.Get(Config, "channel") is { Length: > 0 } c ? c : Cfg.TwitchLogin ?? "");

        double FontSize => Config == null ? 18 : WidgetSchemas.Get(Config, "size") switch { "small" => 14, "large" => 23, _ => 18 };

        public override void Apply(ButtonConfig? b, AppConfig cfg)
        {
            Config = b; Cfg = cfg;
            FaceContent.Children.Clear();
            SetWidgetFace(Theme.Parse(b?.Color, Color.FromRgb(0x91, 0x46, 0xFF)));
            if (b == null) return;
            _list = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 10, 14, 10) };
            _status = Text(15, FontWeights.Normal, 150); _status.Margin = new Thickness(14, 10, 14, 0); _status.VerticalAlignment = VerticalAlignment.Top;
            var root = new Grid { ClipToBounds = true };
            root.Children.Add(_list);
            root.Children.Add(_status);
            FaceContent.Children.Add(Design(root, out _canvas, hitTest: true));
            FaceContent.Children.Add(Ripples);
            Draw();
        }

        public override void SetActive(bool active)
        {
            if (active)
            {
                var ch = ChannelName;
                if (_chat == null && ch.Length > 0)
                {
                    _chat = TwitchChat.Join(ch);
                    _chat.Changed += OnChanged;
                }
                _redraw.Start();
                _dirty = true;
            }
            else
            {
                _redraw.Stop();
                if (_chat != null) { _chat.Changed -= OnChanged; _chat.Leave(); _chat = null; }
            }
        }

        void OnChanged() => _dirty = true;

        void Draw()
        {
            if (_list == null) return;
            _list.Children.Clear();
            if (_chat == null)
            {
                _status.Text = ChannelName.Length == 0 ? "Set a channel in this tile's settings, or sign in to Twitch" : "Connecting…";
                return;
            }
            var lines = _chat.Snapshot();
            _status.Text = _chat.Connected ? (lines.Count == 0 ? $"#{_chat.Channel} · waiting for messages" : "") : _chat.Status;
            // Newest at the bottom; older lines scroll off the top (the grid clips them).
            int start = Math.Max(0, lines.Count - 30);
            for (int i = start; i < lines.Count; i++)
            {
                var l = lines[i];
                var name = new System.Windows.Documents.Run(l.Display + "  ")
                {
                    FontWeight = FontWeights.Bold,
                    Foreground = Theme.Brush(Theme.Parse(string.IsNullOrEmpty(l.Color) ? null : l.Color, Color.FromRgb(0xB9, 0xA3, 0xFF))),
                };
                var tb = new TextBlock { FontFamily = Theme.UiFont, FontSize = FontSize, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false };
                tb.Inlines.Add(name);
                tb.Inlines.Add(new System.Windows.Documents.Run(l.Text));
                _list.Children.Add(new Border { Child = tb, Padding = new Thickness(4, 3, 4, 3), Background = Brushes.Transparent, Tag = "region:msg:" + l.User + ":" + l.Display });
            }
            if (_target != null) ShowConfirm();
        }

        public override bool HandlesLongPress => true;

        public override bool LongPress(Point local)
        {
            var r = RegionAt(local);
            if (r == null || !r.StartsWith("msg:")) return false;
            var parts = r.Split(':', 3);
            _target = parts[1];
            ShowConfirm(parts.Length > 2 ? parts[2] : parts[1]);
            return true;
        }

        void ShowConfirm(string? display = null)
        {
            if (_confirm != null) ((Grid)_list.Parent).Children.Remove(_confirm);
            Border Btn(string text, string region, Color c) => new()
            {
                Tag = "region:" + region, CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(6, 0, 6, 0), Background = Theme.Brush(c),
                Child = new TextBlock { Text = text, FontFamily = Theme.UiFont, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, IsHitTestVisible = false },
            };
            var q = new TextBlock { Text = $"Shout out {display ?? _target}?", FontFamily = Theme.UiFont, FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Center };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            row.Children.Add(Btn("Shout out", "so", Color.FromRgb(0x91, 0x46, 0xFF)));
            row.Children.Add(Btn("Cancel", "cancel", Color.FromArgb(80, 255, 255, 255)));
            _confirm = new Border
            {
                Background = Theme.Brush(Color.FromArgb(230, 0x12, 0x12, 0x1A)), Tag = "region:confirm",
                Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { q, row } },
            };
            ((Grid)_list.Parent).Children.Add(_confirm);
        }

        public override bool Tap(Point local)
        {
            var r = RegionAt(local);
            if (_target == null) return true; // chat itself does nothing on tap
            if (r == "so")
            {
                var who = _target;
                _ = ShoutOut(who);
            }
            if (r == "so" || r == "cancel")
            {
                _target = null;
                if (_confirm != null) { ((Grid)_list.Parent).Children.Remove(_confirm); _confirm = null; }
            }
            return true;
        }

        async System.Threading.Tasks.Task ShoutOut(string login)
        {
            if (!AppHost.Twitch.SignedIn) { AppHost.Deck?.Toast("Sign in to Twitch in Settings to shout out"); return; }
            try { await AppHost.Twitch.ShoutoutAsync(login); AppHost.Deck?.Toast($"Shouted out {login}"); }
            catch (Exception ex) { AppHost.Deck?.Toast(ex.Message); }
        }
    }
}
