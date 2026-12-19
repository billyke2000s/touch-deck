using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using TouchDeck.Core;
using TouchDeck.Services;

namespace TouchDeck.UI
{
    /// <summary>Settings for Twitch, the phone remote and updates.</summary>
    public partial class EditorWindow
    {
        CancellationTokenSource? _twitchLogin;
        Services.UpdateChecker.Result? _update;

        void InitServicesSettings()
        {
            _loading = true;
            TwitchClientIdBox.Text = Cfg.TwitchClientId;
            TwitchAlertsCheck.IsChecked = Cfg.TwitchAlerts;
            TwitchAlertSoundCheck.IsChecked = Cfg.TwitchAlertSound;
            TwitchAutoChannelCheck.IsChecked = Cfg.TwitchAutoChannel;
            TwitchCategoryFromGameCheck.IsChecked = Cfg.TwitchCategoryFromGame;
            AlertKindsPanel.Children.Clear();
            var kinds = Cfg.TwitchAlertKinds.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            foreach (var (k, label) in new[] { ("follow", "Follows"), ("sub", "Subs & gifts"), ("cheer", "Bits"), ("raid", "Raids") })
            {
                var cb = new CheckBox { Content = label, Tag = k, IsChecked = kinds.Contains(k), Margin = new Thickness(0, 6, 14, 0) };
                cb.Click += TwitchSetting_Changed;
                AlertKindsPanel.Children.Add(cb);
            }
            RemoteCheck.IsChecked = Cfg.RemoteEnabled;
            UpdateRepoBox.Text = Cfg.UpdateRepo;
            _loading = false;
            UpdateTwitchStatus();
            UpdateRemoteInfo();
            AppHost.Twitch.Changed += OnTwitchChanged;
            Closed += (_, _) => { AppHost.Twitch.Changed -= OnTwitchChanged; _twitchLogin?.Cancel(); };
        }

        void OnTwitchChanged() => Dispatcher.InvokeAsync(UpdateTwitchStatus);

        void UpdateTwitchStatus()
        {
            var t = AppHost.Twitch;
            TwitchStatusText.Text = t.SignedIn
                ? $"{t.Status} · alerts {(Cfg.TwitchAlerts ? (t.AlertsConnected ? "connected" : "connecting…") : "off")}"
                : t.Status;
        }

        void TwitchSetting_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            bool alertsBefore = Cfg.TwitchAlerts;
            Cfg.TwitchClientId = TwitchClientIdBox.Text.Trim();
            Cfg.TwitchAlerts = TwitchAlertsCheck.IsChecked == true;
            Cfg.TwitchAlertSound = TwitchAlertSoundCheck.IsChecked == true;
            Cfg.TwitchAutoChannel = TwitchAutoChannelCheck.IsChecked == true;
            Cfg.TwitchCategoryFromGame = TwitchCategoryFromGameCheck.IsChecked == true;
            Cfg.TwitchAlertKinds = string.Join(",", AlertKindsPanel.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag));
            AppHost.ScheduleSave();
            if (alertsBefore != Cfg.TwitchAlerts) { if (Cfg.TwitchAlerts) AppHost.Twitch.StartAlerts(); else AppHost.Twitch.StopAlerts(); UpdateTwitchStatus(); }
        }

        async void TwitchSignIn_Click(object sender, RoutedEventArgs e)
        {
            Cfg.TwitchClientId = TwitchClientIdBox.Text.Trim();
            AppHost.SaveNow();
            try
            {
                var login = await AppHost.Twitch.StartLoginAsync();
                TwitchStatusText.Text = $"Your browser opened twitch.tv/activate. Check it shows the code  {login.UserCode}  and approve.";
                try { Process.Start(new ProcessStartInfo(login.VerificationUri) { UseShellExecute = true }); } catch { }
                _twitchLogin?.Cancel();
                _twitchLogin = new CancellationTokenSource();
                TwitchSignInButton.IsEnabled = false;
                bool ok = await AppHost.Twitch.FinishLoginAsync(login, _twitchLogin.Token);
                if (!ok) TwitchStatusText.Text = "Sign-in didn't finish. " + AppHost.Twitch.Status;
                else UpdateTwitchStatus();
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { TwitchStatusText.Text = ex.Message; }
            finally { TwitchSignInButton.IsEnabled = true; }
        }

        void TwitchSignOut_Click(object sender, RoutedEventArgs e)
        {
            _twitchLogin?.Cancel();
            AppHost.Twitch.SignOut();
            UpdateTwitchStatus();
        }

        void TwitchTestAlert_Click(object sender, RoutedEventArgs e) => AppHost.Twitch.TestAlert();

        // ---------------------------------------------------------------- phone remote
        void UpdateRemoteInfo()
        {
            if (!Cfg.RemoteEnabled) { RemoteInfoText.Text = "Off."; return; }
            RemoteInfoText.Text = AppHost.Remote.Running
                ? $"On your phone (same Wi-Fi) open:\n{string.Join("\n", RemoteServer.Addresses())}\nPIN: {Cfg.RemotePin}\nIf it doesn't load, allow TouchDeck through Windows Firewall (Private networks)."
                : AppHost.Remote.Status;
        }

        void RemoteSetting_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Cfg.RemoteEnabled = RemoteCheck.IsChecked == true;
            AppHost.SaveNow();
            AppHost.Remote.Apply();
            UpdateRemoteInfo();
        }

        void RemoteNewPin_Click(object sender, RoutedEventArgs e)
        {
            Cfg.RemotePin = Random.Shared.Next(100000, 1000000).ToString();
            AppHost.SaveNow();
            UpdateRemoteInfo();
        }

        // ---------------------------------------------------------------- updates
        void UpdateRepo_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Cfg.UpdateRepo = UpdateRepoBox.Text.Trim();
            AppHost.ScheduleSave();
        }

        async void CheckUpdates_Click(object sender, RoutedEventArgs e)
        {
            var btn = (Button)sender;
            if (_update != null)
            {
                btn.IsEnabled = false;
                var progress = new Progress<double>(f => UpdateStatusText.Text = $"Downloading {_update.Latest}… {f:P0}");
                try { await ((App)Application.Current).InstallUpdate(_update, progress); }
                finally { btn.IsEnabled = true; }
                return;
            }
            if (string.IsNullOrWhiteSpace(Cfg.UpdateRepo)) { UpdateStatusText.Text = "Enter the GitHub repo first (owner/repo)."; return; }
            UpdateStatusText.Text = "Checking…";
            var r = await UpdateChecker.CheckAsync(Cfg.UpdateRepo);
            UpdateStatusText.Text = r.Message;
            if (r.Newer) { _update = r; btn.Content = "Install update"; }
        }

        void RunWizard_Click(object sender, RoutedEventArgs e) => new SetupWizard { Owner = this }.Show();
    }
}
