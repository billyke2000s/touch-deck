using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TouchDeck.Core;
using TouchDeck.Services;
using Screen = System.Windows.Forms.Screen;

namespace TouchDeck.UI
{
    /// <summary>First-run setup: touchscreen, OBS, Twitch, phone, startup. Every step can be skipped.</summary>
    public sealed class SetupWizard : Window
    {
        static AppConfig Cfg => AppHost.Config;
        readonly ContentControl _body = new();
        readonly TextBlock _stepText = new() { Foreground = Brush("FgMuted"), VerticalAlignment = VerticalAlignment.Center };
        readonly Button _back = new() { Content = "Back", Width = 100 };
        readonly Button _next = new() { Content = "Next", Width = 120, Margin = new Thickness(8, 0, 0, 0) };
        int _step;
        const int Steps = 5;
        CancellationTokenSource? _twitchCts;

        static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

        public SetupWizard()
        {
            Title = "Set up TouchDeck";
            Width = 640; Height = 560; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brush("WindowBg");
            FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
            FontSize = 14;
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico"));
            _next.Style = (Style)Application.Current.FindResource("AccentButton");
            _back.Click += (_, _) => { if (_step > 0) { _step--; Render(); } };
            _next.Click += (_, _) => { if (_step < Steps - 1) { _step++; Render(); } else Finish(); };
            var bar = new DockPanel { Margin = new Thickness(24, 0, 24, 20), LastChildFill = false };
            DockPanel.SetDock(_stepText, Dock.Left);
            bar.Children.Add(_stepText);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(buttons, Dock.Right);
            buttons.Children.Add(_back); buttons.Children.Add(_next);
            bar.Children.Add(buttons);
            var root = new DockPanel();
            DockPanel.SetDock(bar, Dock.Bottom);
            root.Children.Add(bar);
            _body.Margin = new Thickness(28, 24, 28, 10);
            root.Children.Add(_body);
            Content = root;
            Closed += (_, _) => { _twitchCts?.Cancel(); };
            Render();
        }

        void Render()
        {
            _stepText.Text = $"Step {_step + 1} of {Steps}";
            _back.IsEnabled = _step > 0;
            _next.Content = _step == Steps - 1 ? "Finish" : "Next";
            _body.Content = _step switch
            {
                0 => ScreenStep(),
                1 => ObsStep(),
                2 => TwitchStep(),
                3 => PhoneStep(),
                _ => DoneStep(),
            };
        }

        static TextBlock H(string t) => new() { Text = t, FontSize = 24, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 10) };
        static TextBlock P(string t) => new() { Text = t, TextWrapping = TextWrapping.Wrap, Foreground = Brush("FgMuted"), Margin = new Thickness(0, 0, 0, 12) };

        UIElement ScreenStep()
        {
            var sp = new StackPanel();
            sp.Children.Add(H("👋 Welcome — your touchscreen"));
            var found = DeckWindow.FindScreen(Cfg);
            sp.Children.Add(P(found == null
                ? "No second screen found yet. That's fine — the deck shows in a preview window until you plug the touchscreen in, then moves there automatically."
                : $"Found a screen for the deck: {found.DeviceName.Replace(@"\\.\", "")} ({found.Bounds.Width}×{found.Bounds.Height}) — {DeckWindow.ScreenReason(Cfg)}."));
            if (DeckWindow.TouchMappingWarning() is string warn) sp.Children.Add(P("⚠ " + warn));
            var combo = new ComboBox { DisplayMemberPath = "Text", SelectedValuePath = "Value" };
            var opts = new[] { new Opt("", "Auto-detect") }.Concat(Screen.AllScreens.Select(s =>
                new Opt(s.DeviceName, $"{s.DeviceName.Replace(@"\\.\", "")} — {s.Bounds.Width}×{s.Bounds.Height}{(s.Primary ? " (main)" : "")}"))).ToList();
            combo.ItemsSource = opts;
            combo.SelectedValue = Cfg.MonitorDevice;
            combo.SelectionChanged += (_, _) => { Cfg.MonitorDevice = combo.SelectedValue as string ?? ""; AppHost.ConfigChanged(recreateDeck: true); };
            sp.Children.Add(new TextBlock { Text = "Show the deck on", Style = (Style)Application.Current.FindResource("Caption") });
            sp.Children.Add(combo);
            sp.Children.Add(P("\nWhen the screen arrives: plug its USB into the PC (data cable), then run \"Calibrate the screen for pen or touch input\" → Setup from the Start menu so touches land on the small screen."));
            return sp;
        }

        UIElement ObsStep()
        {
            var sp = new StackPanel();
            sp.Children.Add(H("🎥 OBS Studio"));
            sp.Children.Add(P("In OBS: Tools → WebSocket Server Settings → tick \"Enable WebSocket server\". Copy the port and password (Show Connect Info) here. Skip if you don't use OBS."));
            var host = new TextBox { Text = Cfg.ObsHost, Width = 300 };
            var port = new TextBox { Text = Cfg.ObsPort.ToString(), Width = 90, Margin = new Thickness(8, 0, 0, 0) };
            var pass = new PasswordBox { Password = Cfg.ObsPassword };
            var status = new TextBlock { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("FgMuted") };
            var connect = new Button { Content = "Connect", Style = (Style)Application.Current.FindResource("AccentButton") };
            connect.Click += (_, _) =>
            {
                Cfg.ObsHost = host.Text.Trim();
                if (int.TryParse(port.Text, out var p)) Cfg.ObsPort = p;
                Cfg.ObsPassword = pass.Password;
                Cfg.ObsEnabled = true;
                AppHost.SaveNow();
                AppHost.ApplyObsSettings();
                status.Text = "Connecting…";
            };
            void Update() => Dispatcher.InvokeAsync(() => status.Text = AppHost.Obs.Connected ? "Connected ✓" : AppHost.Obs.Status);
            AppHost.Obs.StateChanged += Update;
            Unloaded += (_, _) => AppHost.Obs.StateChanged -= Update;
            sp.Children.Add(new TextBlock { Text = "Host and port", Style = (Style)Application.Current.FindResource("Caption") });
            sp.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { host, port } });
            sp.Children.Add(new TextBlock { Text = "Password", Style = (Style)Application.Current.FindResource("Caption") });
            sp.Children.Add(pass);
            sp.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Children = { connect, status } });
            sp.Children.Add(P("\nAfter this, set up your scene sets (Gameplay / BRB / … per game) in the editor's Scenes tab."));
            return sp;
        }

        UIElement TwitchStep()
        {
            var sp = new StackPanel();
            sp.Children.Add(H("💜 Twitch (optional)"));
            sp.Children.Add(P("For clip / marker / ad / shoutout keys, alerts on the deck, and changing your title + category when a game starts.\n\n" +
                              "One-time: dev.twitch.tv/console → Register Your Application → any name, OAuth Redirect URL: Twitch makes you fill this in, but TouchDeck never uses it (you sign in with a code at twitch.tv/activate, nothing is redirected). Enter https://localhost, or any https address such as your own website, " +
                              "Category Application Integration, Client Type Public. Paste its Client ID:"));
            var id = new TextBox { Text = Cfg.TwitchClientId };
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), Foreground = Brush("FgMuted"),
                Text = AppHost.Twitch.SignedIn ? AppHost.Twitch.Status : "" };
            var code = new TextBlock { FontSize = 30, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 0) };
            var signIn = new Button { Content = "Sign in with Twitch", Style = (Style)Application.Current.FindResource("AccentButton"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            signIn.Click += async (_, _) =>
            {
                Cfg.TwitchClientId = id.Text.Trim();
                AppHost.SaveNow();
                try
                {
                    var login = await AppHost.Twitch.StartLoginAsync();
                    code.Text = login.UserCode;
                    status.Text = "Your browser opened twitch.tv/activate — check the code matches and approve.";
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(login.VerificationUri) { UseShellExecute = true }); } catch { }
                    _twitchCts?.Cancel();
                    _twitchCts = new CancellationTokenSource();
                    bool ok = await AppHost.Twitch.FinishLoginAsync(login, _twitchCts.Token);
                    status.Text = ok ? AppHost.Twitch.Status + " ✓" : "Sign-in didn't finish. " + AppHost.Twitch.Status;
                    code.Text = "";
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            sp.Children.Add(id); sp.Children.Add(signIn); sp.Children.Add(code); sp.Children.Add(status);
            return sp;
        }

        UIElement PhoneStep()
        {
            var sp = new StackPanel();
            sp.Children.Add(H("📱 Phone as a second deck (optional)"));
            sp.Children.Add(P("Open your deck in your phone's browser on the same Wi-Fi. Protected by a PIN. Windows will ask once to allow TouchDeck through the firewall — allow it on Private networks."));
            var check = new CheckBox { Content = "Turn on the phone remote", IsChecked = Cfg.RemoteEnabled };
            var info = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), FontSize = 16 };
            void Refresh() => info.Text = Cfg.RemoteEnabled
                ? (AppHost.Remote.Running ? $"On your phone open:\n{string.Join("\n", RemoteServer.Addresses())}\nPIN: {Cfg.RemotePin}" : AppHost.Remote.Status)
                : "";
            check.Click += (_, _) => { Cfg.RemoteEnabled = check.IsChecked == true; AppHost.SaveNow(); AppHost.Remote.Apply(); Refresh(); };
            Refresh();
            sp.Children.Add(check); sp.Children.Add(info);
            return sp;
        }

        UIElement DoneStep()
        {
            var sp = new StackPanel();
            sp.Children.Add(H("✅ All set"));
            var auto = new CheckBox { Content = "Start TouchDeck with Windows", IsChecked = Cfg.StartWithWindows };
            auto.Click += (_, _) => { Cfg.StartWithWindows = auto.IsChecked == true; AutoStart.Apply(Cfg.StartWithWindows); AppHost.ScheduleSave(); };
            sp.Children.Add(auto);
            sp.Children.Add(P("\nTips:\n• Long-press anything on the deck to edit it (or right-click with a mouse).\n" +
                              "• Swipe left/right to change page.\n• Make scene sets per game in the editor's Scenes tab.\n" +
                              "• Everything here can be changed later in Settings."));
            return sp;
        }

        void Finish()
        {
            Cfg.SetupDone = true;
            AppHost.SaveNow();
            Close();
            AppHost.OpenEditor();
        }
    }
}
