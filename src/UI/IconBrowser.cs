using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TouchDeck.UI
{
    /// <summary>Browse every icon in the Windows icon font (Segoe Fluent Icons / Segoe MDL2 Assets).</summary>
    public sealed class IconBrowser : Window
    {
        public string? Picked { get; private set; }
        readonly WrapPanel _panel = new();
        readonly List<int> _codes;
        readonly TextBox _search = new() { Margin = new Thickness(0, 0, 0, 10) };
        readonly FontFamily _font;

        public IconBrowser(Window owner)
        {
            Owner = owner;
            Title = "All icons";
            Width = 760; Height = 620;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = (Brush)Application.Current.FindResource("WindowBg");
            (_font, _codes) = LoadGlyphs();
            var info = new TextBlock
            {
                Text = $"{_codes.Count} icons. Click one to use it. Search by code (e.g. E7) — hover an icon to see its code.",
                Foreground = (Brush)Application.Current.FindResource("FgMuted"), Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap,
            };
            _search.TextChanged += (_, _) => Fill();
            var dock = new DockPanel { Margin = new Thickness(16) };
            DockPanel.SetDock(info, Dock.Top);
            DockPanel.SetDock(_search, Dock.Top);
            dock.Children.Add(info);
            dock.Children.Add(_search);
            dock.Children.Add(new ScrollViewer { Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = dock;
            Fill();
        }

        static (FontFamily, List<int>)? _cache;
        internal static (FontFamily, List<int>) LoadGlyphs() => _cache ??= LoadGlyphsUncached();

        static (FontFamily, List<int>) LoadGlyphsUncached()
        {
            foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            {
                var ff = new FontFamily(name);
                foreach (var tf in ff.GetTypefaces())
                {
                    if (!tf.TryGetGlyphTypeface(out var gt)) continue;
                    var codes = gt.CharacterToGlyphMap.Keys.Where(c => c >= 0xE700 && c <= 0xF8FF).OrderBy(c => c).ToList();
                    if (codes.Count > 0) return (ff, codes);
                }
            }
            return (new FontFamily("Segoe MDL2 Assets"), new List<int>());
        }

        void Fill()
        {
            _panel.Children.Clear();
            var q = _search.Text.Trim().TrimStart('#').Replace("glyph:", "", StringComparison.OrdinalIgnoreCase).ToUpperInvariant();
            foreach (var code in _codes)
            {
                var hex = code.ToString("X4");
                if (q.Length > 0 && !hex.Contains(q)) continue;
                var b = new Border
                {
                    Width = 52, Height = 52, Margin = new Thickness(2), CornerRadius = new CornerRadius(6), Cursor = Cursors.Hand,
                    Background = (Brush)Application.Current.FindResource("FieldBg"), ToolTip = "glyph:" + hex,
                    Child = new TextBlock { Text = char.ConvertFromUtf32(code), FontFamily = _font, FontSize = 22, Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
                b.MouseLeftButtonUp += (_, _) => { Picked = "glyph:" + hex; DialogResult = true; };
                _panel.Children.Add(b);
            }
        }
    }
}
