using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using TouchDeck.Core;
using WinForms = System.Windows.Forms;

namespace TouchDeck
{
    public partial class App : Application
    {
        Mutex? _single;
        WinForms.NotifyIcon? _tray;
        DispatcherTimer? _displayDebounce;

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Services.Updater.AfterUpdate(e.Args); // after an in-app update: wait for the old version to close

            _single = new Mutex(true, @"Local\TouchDeck.SingleInstance", out bool first);
            if (!first)
            {
                MessageBox.Show("TouchDeck is already running — look for its icon in the system tray.", "TouchDeck");
                Shutdown();
                return;
            }

            DispatcherUnhandledException += (_, ex) =>
            {
                AppHost.Log(ex.Exception);
                AppHost.Deck?.Toast("Something went wrong — details in error.log");
                ex.Handled = true; // keep running
            };
            AppDomain.CurrentDomain.UnhandledException += (_, ex) => { if (ex.ExceptionObject is Exception x) AppHost.Log(x); };

            var cfg = ConfigStore.Load(out bool firstRun, out string? warning);
            AppHost.Init(cfg);
            if (firstRun) AppHost.SaveNow();
            AutoStart.Apply(cfg.StartWithWindows);

            await AppHost.Media.InitAsync();
            AppHost.Games.Start();
            _ = AppHost.Twitch.ResumeAsync();
            AppHost.Remote.Apply();
            CreateTray();
            AppHost.RecreateDeck();

            // Re-detect the touchscreen when monitors are plugged/unplugged or resolution changes.
            _displayDebounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _displayDebounce.Tick += (_, _) => { _displayDebounce.Stop(); AppHost.RecreateDeck(); };
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

            if (warning != null) MessageBox.Show(warning, "TouchDeck");
            _ = CheckForUpdate();
            // Check again every 6 hours while TouchDeck runs, so updates pop up without restarting it.
            var updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(6) };
            updateTimer.Tick += async (_, _) => await CheckForUpdate();
            updateTimer.Start();
            bool autostarted = e.Args.Contains("--autostart");
            if (Services.Updater.JustUpdated(e.Args)) ShowBalloon("TouchDeck updated", $"You're now on {Services.UpdateChecker.Current.ToString(3)}.");
            if (cfg.RecoverTouchscreensOnStartup) _ = RecoverTouchscreensAfterStartup();
            if (firstRun || !cfg.SetupDone)
            {
                new UI.SetupWizard().Show();
                if (AppHost.Deck?.IsPreview == true)
                    ShowBalloon("No second screen found yet", "The deck is showing in a preview window. It moves to the touchscreen automatically when you plug it in.");
            }
            else if (!autostarted && AppHost.Deck?.IsPreview == true)
            {
                ShowBalloon("TouchDeck is running", "Touchscreen not found, so the deck is in a preview window.");
            }
        }

        async System.Threading.Tasks.Task RecoverTouchscreensAfterStartup()
        {
            // Give the plug-and-play stack a few seconds to enumerate devices after login.
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(5));
            if (!AppHost.Config.RecoverTouchscreensOnStartup) return;
            ShowBalloon("Touchscreen recovery", await AppHost.RestartDeckAndTouchscreensAsync());
        }

        async System.Threading.Tasks.Task CheckForUpdate()
        {
            if (string.IsNullOrWhiteSpace(AppHost.Config.UpdateRepo)) return;
            var r = await Services.UpdateChecker.CheckAsync(AppHost.Config.UpdateRepo);
            if (r.Newer)
            {
                AppHost.Deck?.OfferUpdate(r);
                ShowBalloon("TouchDeck update available", r.Message + " — tap Install on the deck, or right-click the tray icon → Check for updates.");
            }
        }

        async System.Threading.Tasks.Task CheckForUpdateFromTray()
        {
            var repo = AppHost.Config.UpdateRepo;
            if (string.IsNullOrWhiteSpace(repo))
            {
                ShowBalloon("TouchDeck updates", "Update checks are disabled in Settings.");
                return;
            }
            ShowBalloon("TouchDeck updates", "Checking for updates...");
            var result = await Services.UpdateChecker.CheckAsync(repo);
            if (!result.Newer) { ShowBalloon("TouchDeck updates", result.Message); return; }
            if (MessageBox.Show(result.Message + "\n\nInstall it now? TouchDeck will restart.", "TouchDeck update", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes) return;
            await InstallUpdate(result);
        }

        /// <summary>Download, swap and restart. Falls back to the release page if it can't install in place.</summary>
        public async System.Threading.Tasks.Task InstallUpdate(Services.UpdateChecker.Result result, IProgress<double>? progress = null)
        {
            ShowBalloon("TouchDeck update", $"Downloading {result.Latest}…");
            var error = await Services.Updater.InstallAsync(result, progress);
            if (error == null) { ExitApp(); return; }
            if (MessageBox.Show(error + "\n\nOpen the release page to download it manually?", "TouchDeck update", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo(result.Url) { UseShellExecute = true }); } catch { }
            }
        }

        void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.InvokeAsync(() =>
        {
            _displayDebounce?.Stop();
            _displayDebounce?.Start();
        });

        void CreateTray()
        {
            System.Drawing.Icon? icon = null;
            try
            {
                var res = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
                if (res != null) icon = new System.Drawing.Icon(res.Stream);
            }
            catch { }

            var menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("Edit keys…", null, (_, _) => Dispatcher.Invoke(() => AppHost.OpenEditor()));
            menu.Items.Add("Settings…", null, (_, _) => Dispatcher.Invoke(() => AppHost.OpenEditor(settings: true)));
            menu.Items.Add("Restart deck (repair touch + re-detect screen)", null, async (_, _) =>
                ShowBalloon("TouchDeck restart", await AppHost.RestartDeckAndTouchscreensAsync()));
            var updateItem = menu.Items.Add("Check for updates", null, null);
            updateItem.Click += async (_, _) =>
            {
                updateItem.Enabled = false;
                try { await CheckForUpdateFromTray(); }
                finally { updateItem.Enabled = true; }
            };
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Open settings folder", null, (_, _) =>
            {
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{ConfigStore.Folder}\"") { UseShellExecute = true }); } catch { }
            });
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("Exit TouchDeck", null, (_, _) => Dispatcher.Invoke(ExitApp));

            _tray = new WinForms.NotifyIcon
            {
                Icon = icon ?? System.Drawing.SystemIcons.Application,
                Text = "TouchDeck",
                Visible = true,
                ContextMenuStrip = menu,
            };
            _tray.DoubleClick += (_, _) => Dispatcher.Invoke(() => AppHost.OpenEditor());
        }

        void ShowBalloon(string title, string text)
        {
            try { _tray?.ShowBalloonTip(5000, title, text, WinForms.ToolTipIcon.Info); } catch { }
        }

        void ExitApp()
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            AppHost.SaveNow();
            AppHost.Obs.Stop();
            AppHost.Twitch.StopAlerts();
            AppHost.Remote.Stop();
            AppHost.Stats.Dispose();
            try { AppHost.Audio.Dispose(); } catch { }
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            try { _single?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }
    }
}
