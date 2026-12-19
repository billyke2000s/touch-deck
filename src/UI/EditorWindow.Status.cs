using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TouchDeck.Core;
using TouchDeck.Services;
using Screen = System.Windows.Forms.Screen;

namespace TouchDeck.UI
{
    /// <summary>Status tab: one place to see whether each part of TouchDeck is working, plus layout backups.</summary>
    public partial class EditorWindow
    {
        string _statusText = "";

        void InitStatusTab()
        {
            Tabs.SelectionChanged += (s, e) => { if (e.Source == Tabs && Tabs.SelectedItem == StatusTab) RefreshStatus(); };
        }

        void RefreshStatus()
        {
            StatusList.Children.Clear();
            var sb = new StringBuilder();
            sb.AppendLine($"TouchDeck {UpdateChecker.Current.ToString(3)} · Windows {Environment.OSVersion.Version} · {DateTime.Now:yyyy-MM-dd HH:mm}");

            void Row(string name, bool? ok, string detail)
            {
                var color = ok == null ? Color.FromRgb(0x8A, 0x90, 0xA0) : ok.Value ? Color.FromRgb(0x2E, 0xD4, 0x7A) : Color.FromRgb(0xFF, 0x5C, 0x5C);
                var mark = ok == null ? "–" : ok.Value ? "✓" : "✗";
                var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var m = new TextBlock { Text = mark, FontSize = 18, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(color) };
                var n = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                var d = new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("FgMuted"), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(n, 1); Grid.SetColumn(d, 2);
                g.Children.Add(m); g.Children.Add(n); g.Children.Add(d);
                StatusList.Children.Add(g);
                sb.AppendLine($"[{(ok == null ? "-" : ok.Value ? "OK" : "PROBLEM")}] {name}: {detail}");
            }

            Safe(() =>
            {
                var screens = Screen.AllScreens;
                var deck = DeckWindow.FindScreen(Cfg);
                Row("Screens", screens.Length > 1, string.Join(" · ", screens.Select(s => $"{s.DeviceName.Replace(@"\\.\", "")} {s.Bounds.Width}×{s.Bounds.Height} at {s.Bounds.X},{s.Bounds.Y}{(s.Primary ? " (main)" : "")}")));
                Row("Deck screen", deck != null && !Cfg.PreviewWindow,
                    deck == null ? "No screen for the deck: showing a preview window" : $"{deck.DeviceName.Replace(@"\\.\", "")} — {DeckWindow.ScreenReason(Cfg)}{(Cfg.PreviewWindow ? " (preview window forced on in Settings)" : "")}");
            });
            Safe(() =>
            {
                var touch = TouchMonitor.Find();
                var warn = DeckWindow.TouchMappingWarning();
                Row("Touchscreen", touch.Count > 0 && warn == null,
                    touch.Count == 0 ? "Windows doesn't report a touchscreen (check the USB cable is the data one)"
                    : string.Join(" · ", touch.Select(t => $"{(t.Product.Length > 0 ? t.Product : "touchscreen")} → {t.MonitorDevice.Replace(@"\\.\", "")}")) + (warn != null ? " — " + warn : ""));
            });
            Safe(() =>
            {
                if (CursorWall.Active is { } wall) { var (ok, text) = wall.Describe(); Row("Mouse kept off deck", ok, text); }
                else Row("Mouse kept off deck", Screen.AllScreens.Length > 1 ? false : null, Screen.AllScreens.Length > 1 ? "Not running (deck in preview window?)" : "Only one screen: nothing to keep the mouse off");
                Row("Windows kept off deck", WindowKeeper.HooksActive > 0 ? true : Screen.AllScreens.Length > 1 ? false : null,
                    WindowKeeper.HooksActive > 0 ? $"Watching windows ({WindowKeeper.HooksActive} hooks)" : "Not running");
            });
            Safe(() =>
            {
                var obs = AppHost.Obs;
                Row("OBS", Cfg.ObsEnabled ? obs.Connected : null,
                    !Cfg.ObsEnabled ? "Off in Settings" : obs.Connected ? $"Connected · {obs.SceneNames.Count} scenes · current \"{obs.CurrentScene}\"{(obs.Streaming ? " · LIVE" : "")}{(obs.Recording ? " · REC" : "")}" : obs.Status);
            });
            Safe(() =>
            {
                var tw = AppHost.Twitch;
                Row("Twitch", string.IsNullOrEmpty(Cfg.TwitchClientId) ? null : tw.SignedIn,
                    string.IsNullOrEmpty(Cfg.TwitchClientId) ? "Not set up (optional)" : tw.SignedIn ? $"Signed in as {Cfg.TwitchLogin}" : "Client ID set but not signed in");
            });
            Safe(() =>
            {
                var r = UpdateChecker.LastResult;
                Row("Updates", r == null ? null : !r.Message.StartsWith("Couldn't"),
                    r == null ? $"Not checked yet (repo {Cfg.UpdateRepo})" : $"{r.Message} · checked {UpdateChecker.LastChecked:HH:mm}");
            });
            Safe(() =>
            {
                var b = ConfigStore.ListBackups();
                Row("Layout backups", b.Count > 0 ? true : null, b.Count == 0 ? "None yet (made automatically as you change things)" : $"{b.Count} kept · newest {b[0].Time:ddd HH:mm}");
                BackupCombo.ItemsSource = b.Select(x => new Opt(x.Path, $"{x.Time:ddd d MMM HH:mm} — {x.Pages} pages, {x.Tiles} tiles")).ToList();
                if (b.Count > 0) BackupCombo.SelectedIndex = 0;
            });

            string log = "";
            Safe(() =>
            {
                var path = Path.Combine(ConfigStore.Folder, "error.log");
                if (File.Exists(path))
                {
                    var lines = File.ReadAllLines(path);
                    log = string.Join("\r\n", lines.Skip(Math.Max(0, lines.Length - 80)));
                }
            });
            StatusLog.Text = log.Length == 0 ? "(no errors logged)" : log;
            StatusLog.ScrollToEnd();
            _statusText = sb.ToString() + "\r\n--- error.log (last 80 lines) ---\r\n" + log;

            void Safe(Action a) { try { a(); } catch (Exception ex) { Row("(status check)", false, ex.Message); } }
        }

        void StatusRefresh_Click(object sender, RoutedEventArgs e) => RefreshStatus();

        void StatusCopy_Click(object sender, RoutedEventArgs e)
        {
            RefreshStatus();
            try { Clipboard.SetText(_statusText); MessageBox.Show(this, "Copied. Paste it into a message.", "TouchDeck"); }
            catch (Exception ex) { MessageBox.Show(this, "Couldn't copy: " + ex.Message, "TouchDeck"); }
        }

        void StatusFolder_Click(object sender, RoutedEventArgs e)
        {
            try { Process.Start(new ProcessStartInfo(ConfigStore.Folder) { UseShellExecute = true }); } catch { }
        }

        void RestoreBackup_Click(object sender, RoutedEventArgs e)
        {
            if (BackupCombo.SelectedValue is not string path) return;
            AppConfig restored;
            try { restored = ConfigStore.LoadFrom(path); }
            catch (Exception ex) { MessageBox.Show(this, "That backup couldn't be read: " + ex.Message, "TouchDeck"); return; }
            if (MessageBox.Show(this, $"Restore the backup from {File.GetLastWriteTime(path):ddd d MMM HH:mm}? Your current setup is saved first.", "TouchDeck",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            ApplyLayout(restored, "restore");
            RefreshStatus();
        }
    }
}
