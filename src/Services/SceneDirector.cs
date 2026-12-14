using System;
using System.Linq;
using System.Threading.Tasks;
using TouchDeck.Core;

namespace TouchDeck.Services
{
    /// <summary>
    /// Runs the scene-set rules: which set is active, switching to a role's scene, and reacting to games
    /// starting/closing (see SceneLogic for the decisions themselves).
    /// </summary>
    public sealed class SceneDirector
    {
        readonly ObsClient _obs;
        readonly GameWatcher _games;
        public event Action? Changed;
        public event Action<string>? Message;

        /// <summary>Last thing the director did, for the status line in the Scenes tab.</summary>
        public string LastEvent { get; private set; } = "";

        public SceneDirector(ObsClient obs, GameWatcher games)
        {
            _obs = obs;
            _games = games;
            games.Started += g => _ = OnStarted(g);
            games.Stopped += g => _ = OnStopped(g);
        }

        static AppConfig Cfg => AppHost.Config;
        public string ActiveSet => Cfg.ActiveSceneSet;
        bool Live => _obs.Connected && (_obs.Streaming || _obs.Recording);

        public void ActivateSet(string name)
        {
            var set = SceneLogic.FindSet(Cfg, name);
            if (set == null) return;
            if (Cfg.ActiveSceneSet != set.Name)
            {
                Cfg.ActiveSceneSet = set.Name;
                AppHost.ScheduleSave();
            }
            if (!string.IsNullOrWhiteSpace(set.Transition) && _obs.Connected) _ = _obs.SetTransition(set.Transition);
            Changed?.Invoke();
        }

        /// <summary>Show the active set's scene for a role (e.g. "BRB").</summary>
        public async Task ShowRole(string role)
        {
            var scene = SceneLogic.SceneFor(Cfg, Cfg.ActiveSceneSet, role);
            if (scene == null) { Message?.Invoke($"No {role} scene in set \"{Cfg.ActiveSceneSet}\" — set it in the Scenes tab"); return; }
            if (!_obs.Connected) { Message?.Invoke(_obs.Status); return; }
            await _obs.SetScene(scene);
        }

        /// <summary>Scene the role points to in the active set (for highlighting keys), or null.</summary>
        public string? SceneForRole(string role) => SceneLogic.SceneFor(Cfg, Cfg.ActiveSceneSet, role);

        async Task OnStarted(GameInfo game)
        {
            if (SceneLogic.SetForGame(Cfg, game) == null && Cfg.CreateScenesForNewGames && game.IsSteam && _obs.Connected)
                await CreateSetForGame(game);
            var d = SceneLogic.OnGameStarted(Cfg, game, _obs.CurrentScene, Live);
            Apply(d);
            if (d.ActivateSet != null) await UpdateTwitch(SceneLogic.FindSet(Cfg, d.ActivateSet), game);
        }

        /// <summary>When a set becomes active because of a game, update the Twitch title/category too (if enabled).</summary>
        async Task UpdateTwitch(SceneSet? set, GameInfo? game)
        {
            if (set == null || !Cfg.TwitchAutoChannel || !AppHost.Twitch.SignedIn) return;
            string category = set.TwitchCategory.Length > 0 ? set.TwitchCategory : (game != null && Cfg.TwitchCategoryFromGame ? game.Name : "");
            if (set.TwitchTitle.Length == 0 && category.Length == 0) return;
            try
            {
                await AppHost.Twitch.UpdateChannelAsync(set.TwitchTitle, category);
                Message?.Invoke($"Twitch: {(category.Length > 0 ? category : "")}{(set.TwitchTitle.Length > 0 ? " · " + set.TwitchTitle : "")}");
            }
            catch (Exception ex) { Message?.Invoke(ex.Message); }
        }

        async Task OnStopped(GameInfo game)
        {
            await Task.Yield();
            // only react if this game's set is the one in use
            var set = SceneLogic.SetForGame(Cfg, game);
            if (set == null || !set.Name.Equals(Cfg.ActiveSceneSet, StringComparison.OrdinalIgnoreCase)) return;
            var d = SceneLogic.OnGameStopped(Cfg, game, _obs.CurrentScene, Live);
            Apply(d);
            if (d.ActivateSet != null) await UpdateTwitch(SceneLogic.FindSet(Cfg, d.ActivateSet), null);
        }

        void Apply(SceneDecision d)
        {
            LastEvent = $"{DateTime.Now:HH:mm} · {d.Reason}";
            if (d.ActivateSet != null) ActivateSet(d.ActivateSet);
            if (d.SwitchToScene != null && _obs.Connected) _ = _obs.SetScene(d.SwitchToScene);
            if (d.SwitchToScene != null) Message?.Invoke("🎮 " + d.Reason);
            Changed?.Invoke();
        }

        async Task CreateSetForGame(GameInfo game)
        {
            string scene = $"{game.Name} Gameplay";
            if (!await _obs.CreateGameScene(scene, $"{game.Name} Capture")) { Message?.Invoke($"Couldn't create a scene for {game.Name}"); return; }
            var set = new SceneSet { Name = game.Name, SteamGames = { game.Name } };
            set.Scenes["Gameplay"] = scene;
            Cfg.SceneSets.Add(set);
            AppHost.ScheduleSave();
            Message?.Invoke($"Made a new OBS scene \"{scene}\" for {game.Name}");
        }
    }
}
