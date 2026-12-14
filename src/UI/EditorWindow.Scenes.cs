using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TouchDeck.Core;
using TouchDeck.Services;

namespace TouchDeck.UI
{
    /// <summary>The Scenes tab: scene sets (assigned by hand), linked games and automatic switching settings.</summary>
    public partial class EditorWindow
    {
        string? _setName;
        DispatcherTimer? _statusTimer;

        void InitScenesTab()
        {
            _loading = true;
            AutoSwitchCheck.IsChecked = Cfg.AutoSceneSwitch;
            OnlyLiveCheck.IsChecked = Cfg.AutoSwitchOnlyWhenLive;
            ProtectCheck.IsChecked = Cfg.ProtectBreakScenes;
            GamePagesCheck.IsChecked = Cfg.GamePagesFromSteam;
            CreateScenesCheck.IsChecked = Cfg.CreateScenesForNewGames;
            _loading = false;
            RefreshCloseRoles();
            RefreshRolesText();
            RefreshSetList(Cfg.ActiveSceneSet);
            _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _statusTimer.Tick += (_, _) => UpdateGameStatus();
            _statusTimer.Start();
            UpdateGameStatus();
            Closed += (_, _) => _statusTimer?.Stop();
            AppHost.Obs.StateChanged += OnObsScenesMaybeChanged;
            Closed += (_, _) => AppHost.Obs.StateChanged -= OnObsScenesMaybeChanged;
        }

        string _lastSceneSig = "";
        void OnObsScenesMaybeChanged() => Dispatcher.InvokeAsync(() =>
        {
            var sig = string.Join("|", AppHost.Obs.SceneNames) + AppHost.Obs.Connected;
            if (sig == _lastSceneSig) return;
            _lastSceneSig = sig;
            BuildRoleGrid();
        });

        void UpdateGameStatus()
        {
            var g = AppHost.Games.Current;
            GameStatusText.Text =
                $"Game running: {(g == null ? "none" : g.Name + (g.IsSteam ? " (Steam)" : ""))}\n" +
                $"Active set: {Cfg.ActiveSceneSet}\n" +
                $"OBS scene: {(AppHost.Obs.Connected ? AppHost.Obs.CurrentScene : "OBS not connected")}" +
                (AppHost.Scenes.LastEvent.Length > 0 ? $"\nLast: {AppHost.Scenes.LastEvent}" : "");
        }

        SceneSet? CurrentSet => SceneLogic.FindSet(Cfg, _setName);

        void RefreshSetList(string? select)
        {
            _loading = true;
            SetList.ItemsSource = Cfg.SceneSets.Select(s =>
                s.Name + (s.Name.Equals(Cfg.DefaultSceneSet, StringComparison.OrdinalIgnoreCase) ? "  (default)" : "") +
                (s.Name.Equals(Cfg.ActiveSceneSet, StringComparison.OrdinalIgnoreCase) ? "  ● in use" : "")).ToList();
            int idx = Math.Max(0, Cfg.SceneSets.FindIndex(s => s.Name.Equals(select, StringComparison.OrdinalIgnoreCase)));
            SetList.SelectedIndex = idx;
            _loading = false;
            _setName = Cfg.SceneSets.Count > idx ? Cfg.SceneSets[idx].Name : null;
            ShowSet();
        }

        void SetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || SetList.SelectedIndex < 0 || SetList.SelectedIndex >= Cfg.SceneSets.Count) return;
            _setName = Cfg.SceneSets[SetList.SelectedIndex].Name;
            ShowSet();
        }

        void ShowSet()
        {
            var set = CurrentSet;
            SetPanel.IsEnabled = set != null;
            if (set == null) return;
            bool isDefault = set.Name.Equals(Cfg.DefaultSceneSet, StringComparison.OrdinalIgnoreCase);
            SetTitle.Text = set.Name;
            SetSubtitle.Text = isDefault
                ? "Default set: used when no game set is active, and for any role another set leaves empty."
                : $"Roles left empty use the {Cfg.DefaultSceneSet} set's scene.";
            _loading = true;
            TransitionCombo.ItemsSource = new[] { "" }.Concat(AppHost.Obs.TransitionNames).ToList();
            TransitionCombo.Text = set.Transition;
            SteamGamesList.ItemsSource = null;
            SteamGamesList.ItemsSource = set.SteamGames;
            SetAppsBox.Text = set.Apps;
            SetTwitchTitleBox.Text = set.TwitchTitle;
            SetTwitchCategoryBox.Text = set.TwitchCategory;
            _loading = false;
            BuildRoleGrid();
        }

        void BuildRoleGrid()
        {
            RoleGrid.Children.Clear();
            RoleGrid.RowDefinitions.Clear();
            var set = CurrentSet;
            if (set == null) return;
            bool isDefault = set.Name.Equals(Cfg.DefaultSceneSet, StringComparison.OrdinalIgnoreCase);
            var scenes = AppHost.Obs.SceneNames.ToList();
            ObsScenesHint.Text = AppHost.Obs.Connected
                ? $"{scenes.Count} scenes loaded from OBS. Pick from the list or type a name."
                : "OBS isn't connected, so the scene lists are empty. You can still type scene names exactly as they are in OBS.";
            int row = 0;
            foreach (var role in Cfg.SceneRoles)
            {
                RoleGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = new TextBlock { Text = role, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 8, 4) };
                Grid.SetRow(label, row);
                RoleGrid.Children.Add(label);
                var combo = new ComboBox { IsEditable = true, Margin = new Thickness(0, 4, 0, 4), ItemsSource = new[] { "" }.Concat(scenes).ToList() };
                set.Scenes.TryGetValue(role, out var current);
                combo.Text = current ?? "";
                if (!isDefault && string.IsNullOrWhiteSpace(current))
                    combo.ToolTip = $"Empty: uses {SceneLogic.SceneFor(Cfg, Cfg.DefaultSceneSet, role) ?? "nothing"} from the default set";
                string r = role;
                void Save()
                {
                    if (_loading) return;
                    var s = CurrentSet;
                    if (s == null) return;
                    var text = combo.Text.Trim();
                    if (text.Length == 0) s.Scenes.Remove(r); else s.Scenes[r] = text;
                    AppHost.ConfigChanged();
                }
                combo.SelectionChanged += (_, _) => Dispatcher.InvokeAsync(Save);
                combo.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Save()));
                Grid.SetRow(combo, row);
                Grid.SetColumn(combo, 1);
                RoleGrid.Children.Add(combo);
                row++;
            }
        }

        void AddSet_Click(object sender, RoutedEventArgs e)
        {
            var name = InputDialog.Ask(this, "New scene set", "Name (e.g. Apex, Christmas):", "");
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            if (SceneLogic.FindSet(Cfg, name) != null) { MessageBox.Show(this, "There's already a set with that name.", "TouchDeck"); return; }
            Cfg.SceneSets.Add(new SceneSet { Name = name });
            AppHost.ConfigChanged();
            RefreshSetList(name);
        }

        void RenameSet_Click(object sender, RoutedEventArgs e)
        {
            var set = CurrentSet;
            if (set == null) return;
            var name = InputDialog.Ask(this, "Rename scene set", "Name:", set.Name);
            if (string.IsNullOrWhiteSpace(name) || name.Trim() == set.Name) return;
            name = name.Trim();
            if (SceneLogic.FindSet(Cfg, name) != null) { MessageBox.Show(this, "There's already a set with that name.", "TouchDeck"); return; }
            string old = set.Name;
            set.Name = name;
            if (Cfg.DefaultSceneSet == old) Cfg.DefaultSceneSet = name;
            if (Cfg.ActiveSceneSet == old) Cfg.ActiveSceneSet = name;
            foreach (var b in Cfg.Pages.SelectMany(p => p.Buttons))
                if (b.Action == ActionType.SceneSet && b.Value == old) b.Value = name;
            AppHost.ConfigChanged();
            RefreshSetList(name);
        }

        void DeleteSet_Click(object sender, RoutedEventArgs e)
        {
            var set = CurrentSet;
            if (set == null) return;
            if (Cfg.SceneSets.Count <= 1) { MessageBox.Show(this, "You need at least one scene set.", "TouchDeck"); return; }
            if (MessageBox.Show(this, $"Delete the scene set \"{set.Name}\"? (Your OBS scenes aren't touched.)", "TouchDeck", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            Cfg.SceneSets.Remove(set);
            Cfg.Normalize(); // fixes default/active if they pointed at it
            AppHost.ConfigChanged();
            RefreshSetList(Cfg.DefaultSceneSet);
        }

        void DefaultSet_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentSet == null) return;
            Cfg.DefaultSceneSet = CurrentSet.Name;
            AppHost.ConfigChanged();
            RefreshSetList(CurrentSet.Name);
        }

        void ActivateSet_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentSet == null) return;
            AppHost.Scenes.ActivateSet(CurrentSet.Name);
            RefreshSetList(CurrentSet.Name);
        }

        void SceneSetting_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Cfg.AutoSceneSwitch = AutoSwitchCheck.IsChecked == true;
            Cfg.AutoSwitchOnlyWhenLive = OnlyLiveCheck.IsChecked == true;
            Cfg.ProtectBreakScenes = ProtectCheck.IsChecked == true;
            Cfg.GamePagesFromSteam = GamePagesCheck.IsChecked == true;
            Cfg.CreateScenesForNewGames = CreateScenesCheck.IsChecked == true;
            if (CloseRoleCombo.SelectedItem is Opt o) Cfg.OnGameCloseRole = (string)o.Value;
            AppHost.ScheduleSave();
        }

        void RefreshCloseRoles()
        {
            _loading = true;
            var opts = new List<Opt> { new("", "Stay on the current scene") };
            opts.AddRange(Cfg.SceneRoles.Select(r => new Opt(r, $"Switch to {r} (default set)")));
            CloseRoleCombo.ItemsSource = opts;
            CloseRoleCombo.SelectedItem = opts.FirstOrDefault(o => ((string)o.Value).Equals(Cfg.OnGameCloseRole, StringComparison.OrdinalIgnoreCase)) ?? opts[0];
            _loading = false;
        }

        void RefreshRolesText() => RolesText.Text = string.Join(" · ", Cfg.SceneRoles);

        void AddRole_Click(object sender, RoutedEventArgs e)
        {
            var name = InputDialog.Ask(this, "New role", "Role name (e.g. Lobby, Replay, Intermission):", "");
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();
            if (Cfg.SceneRoles.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
            Cfg.SceneRoles.Add(name);
            AppHost.ConfigChanged();
            RefreshRolesText(); RefreshCloseRoles(); BuildRoleGrid();
        }

        void RemoveRole_Click(object sender, RoutedEventArgs e)
        {
            var custom = Cfg.SceneRoles.Where(r => !SceneLogic.DefaultRoles.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();
            if (custom.Count == 0) { MessageBox.Show(this, "Only roles you added can be removed.", "TouchDeck"); return; }
            var name = InputDialog.Ask(this, "Remove role", "Role to remove (" + string.Join(", ", custom) + "):", custom[^1]);
            if (name == null) return;
            var role = custom.FirstOrDefault(r => r.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (role == null) return;
            Cfg.SceneRoles.Remove(role);
            foreach (var s in Cfg.SceneSets) s.Scenes.Remove(role);
            AppHost.ConfigChanged();
            RefreshRolesText(); RefreshCloseRoles(); BuildRoleGrid();
        }

        void ReloadObsScenes_Click(object sender, RoutedEventArgs e)
        {
            BuildRoleGrid();
            ShowSet();
        }

        void FillFromNames_Click(object sender, RoutedEventArgs e)
        {
            var set = CurrentSet;
            if (set == null) return;
            if (!AppHost.Obs.Connected) { MessageBox.Show(this, "Connect OBS first so the scene names can be read.", "TouchDeck"); return; }
            bool isDefault = set.Name.Equals(Cfg.DefaultSceneSet, StringComparison.OrdinalIgnoreCase);
            var picks = SceneLogic.SuggestScenes(set, AppHost.Obs.SceneNames, isDefault);
            foreach (var kv in picks) set.Scenes[kv.Key] = kv.Value;
            AppHost.ConfigChanged();
            BuildRoleGrid();
            MessageBox.Show(this, picks.Count == 0 ? "Nothing to fill — no scene names matched the empty roles." :
                $"Filled {picks.Count} role(s):\n" + string.Join("\n", picks.Select(p => $"{p.Key} → {p.Value}")) + "\n\nCheck them and change anything that's wrong.", "TouchDeck");
        }

        void Transition_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || CurrentSet == null) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (CurrentSet == null) return;
                CurrentSet.Transition = TransitionCombo.Text.Trim();
                AppHost.ScheduleSave();
            });
        }

        void SteamGameCombo_DropDownOpened(object? sender, EventArgs e)
        {
            var lib = AppHost.Games.Library();
            SteamGameCombo.ItemsSource = lib.Values.Select(v => v.Name).OrderBy(n => n).ToList();
            if (lib.Count == 0) SteamGameCombo.ItemsSource = new List<string> { "(no Steam games found — type the name)" };
        }

        void AddSteamGame_Click(object sender, RoutedEventArgs e)
        {
            var set = CurrentSet;
            var name = SteamGameCombo.Text.Trim();
            if (set == null || name.Length == 0 || name.StartsWith("(")) return;
            // a game belongs to one set: remove it from any other set
            foreach (var s in Cfg.SceneSets) s.SteamGames.RemoveAll(g => g.Equals(name, StringComparison.OrdinalIgnoreCase));
            set.SteamGames.Add(name);
            SteamGameCombo.Text = "";
            AppHost.ConfigChanged();
            ShowSet();
        }

        void RemoveSteamGame_Click(object sender, RoutedEventArgs e)
        {
            var set = CurrentSet;
            if (set == null || SteamGamesList.SelectedItem is not string g) return;
            set.SteamGames.Remove(g);
            AppHost.ConfigChanged();
            ShowSet();
        }

        void SetApps_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || CurrentSet == null) return;
            CurrentSet.Apps = SetAppsBox.Text;
            AppHost.ScheduleSave();
        }

        void SetTwitch_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || CurrentSet == null) return;
            CurrentSet.TwitchTitle = SetTwitchTitleBox.Text.Trim();
            CurrentSet.TwitchCategory = SetTwitchCategoryBox.Text.Trim();
            AppHost.ScheduleSave();
        }

        void SetRunningAppsCombo_DropDownOpened(object? sender, EventArgs e) => SetRunningAppsCombo.ItemsSource = ForegroundWatcher.RunningApps();

        void SetRunningAppsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SetRunningAppsCombo.SelectedItem is not string app) return;
            var list = SceneLogic.SplitApps(SetAppsBox.Text).ToList();
            if (!list.Contains(app, StringComparer.OrdinalIgnoreCase)) list.Add(app);
            SetAppsBox.Text = string.Join(", ", list);
            SetRunningAppsCombo.SelectedIndex = -1;
        }
    }
}
