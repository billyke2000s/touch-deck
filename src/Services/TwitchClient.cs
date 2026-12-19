using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using TouchDeck.Core;

namespace TouchDeck.Services
{
    public sealed record TwitchAlert(string Kind, string User, string Detail);

    /// <summary>
    /// Twitch: sign-in with the Device Code flow (you type a code at twitch.tv/activate — no password ever
    /// touches TouchDeck), Helix API actions, and EventSub over WebSocket for follow/sub/raid/cheer alerts.
    /// Needs a Twitch "Public" app Client ID (free, from dev.twitch.tv/console).
    /// </summary>
    public sealed class TwitchClient
    {
        const string Scopes = "clips:edit channel:manage:broadcast channel:edit:commercial moderator:manage:shoutouts " +
                              "moderator:read:followers channel:read:subscriptions bits:read";

        readonly HttpClient _http = Net.CreateClient(false);
        CancellationTokenSource? _eventsCts;

        public string Status { get; private set; } = "Not signed in";
        public bool SignedIn => !string.IsNullOrEmpty(AppHost.Config.TwitchUserId) && !string.IsNullOrEmpty(AccessToken);
        public bool AlertsConnected { get; private set; }
        public event Action? Changed;
        public event Action<TwitchAlert>? Alert;

        static AppConfig Cfg => AppHost.Config;
        static string AccessToken => Secrets.Unprotect(Cfg.TwitchAccessProtected);
        static string RefreshToken => Secrets.Unprotect(Cfg.TwitchRefreshProtected);

        // ------------------------------------------------------------------ sign-in
        public sealed record DeviceLogin(string DeviceCode, string UserCode, string VerificationUri, int Interval, int ExpiresIn);

        public async Task<DeviceLogin> StartLoginAsync()
        {
            if (string.IsNullOrWhiteSpace(Cfg.TwitchClientId)) throw new InvalidOperationException("Enter your Twitch Client ID first.");
            var resp = await _http.PostAsync("https://id.twitch.tv/oauth2/device", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = Cfg.TwitchClientId.Trim(), ["scopes"] = Scopes,
            }));
            var j = JsonNode.Parse(await resp.Content.ReadAsStringAsync());
            if (!resp.IsSuccessStatusCode) throw new InvalidOperationException("Twitch said: " + (j?["message"]?.GetValue<string>() ?? resp.StatusCode.ToString()));
            return new DeviceLogin(j!["device_code"]!.GetValue<string>(), j["user_code"]!.GetValue<string>(), j["verification_uri"]!.GetValue<string>(),
                j["interval"]?.GetValue<int>() ?? 5, j["expires_in"]?.GetValue<int>() ?? 1800);
        }

        /// <summary>Waits until you've entered the code on Twitch (or it expires / you decline).</summary>
        public async Task<bool> FinishLoginAsync(DeviceLogin login, CancellationToken ct)
        {
            var until = DateTime.Now.AddSeconds(login.ExpiresIn);
            while (DateTime.Now < until && !ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(2, login.Interval)), ct);
                var resp = await _http.PostAsync("https://id.twitch.tv/oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = Cfg.TwitchClientId.Trim(), ["scopes"] = Scopes, ["device_code"] = login.DeviceCode,
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                }), ct);
                var j = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct));
                if (resp.IsSuccessStatusCode)
                {
                    StoreTokens(j);
                    await LoadUserAsync();
                    StartAlerts();
                    return true;
                }
                var msg = j?["message"]?.GetValue<string>() ?? "";
                if (msg.Contains("authorization_pending")) continue;
                if (msg.Contains("slow_down")) { await Task.Delay(5000, ct); continue; }
                Status = "Sign-in failed: " + msg;
                Changed?.Invoke();
                return false;
            }
            return false;
        }

        void StoreTokens(JsonNode? j)
        {
            Cfg.TwitchAccessProtected = Secrets.Protect(j?["access_token"]?.GetValue<string>() ?? "");
            var refresh = j?["refresh_token"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(refresh)) Cfg.TwitchRefreshProtected = Secrets.Protect(refresh);
            AppHost.ScheduleSave();
        }

        public void SignOut()
        {
            StopAlerts();
            Cfg.TwitchAccessProtected = Cfg.TwitchRefreshProtected = "";
            Cfg.TwitchUserId = Cfg.TwitchLogin = "";
            AppHost.ScheduleSave();
            Status = "Not signed in";
            Changed?.Invoke();
        }

        async Task<bool> RefreshAsync()
        {
            if (string.IsNullOrEmpty(RefreshToken)) return false;
            // public clients refresh without a client secret
            var resp = await _http.PostAsync("https://id.twitch.tv/oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = Cfg.TwitchClientId.Trim(), ["grant_type"] = "refresh_token", ["refresh_token"] = RefreshToken,
            }));
            if (!resp.IsSuccessStatusCode) { Status = "Twitch sign-in expired — sign in again"; Changed?.Invoke(); return false; }
            StoreTokens(JsonNode.Parse(await resp.Content.ReadAsStringAsync()));
            return true;
        }

        /// <summary>Call at startup: checks the saved sign-in still works and starts alerts.</summary>
        public async Task ResumeAsync()
        {
            if (string.IsNullOrEmpty(Cfg.TwitchClientId) || string.IsNullOrEmpty(RefreshToken)) return;
            try
            {
                await LoadUserAsync();
                StartAlerts();
            }
            catch (Exception ex) { Status = "Twitch: " + ex.Message; Changed?.Invoke(); }
        }

        async Task LoadUserAsync()
        {
            var me = await Api(HttpMethod.Get, "users");
            var u = me?["data"]?[0];
            if (u == null) throw new InvalidOperationException("Couldn't read your Twitch account");
            Cfg.TwitchUserId = u["id"]!.GetValue<string>();
            Cfg.TwitchLogin = u["display_name"]?.GetValue<string>() ?? u["login"]?.GetValue<string>() ?? "";
            AppHost.ScheduleSave();
            Status = "Signed in as " + Cfg.TwitchLogin;
            Changed?.Invoke();
        }

        // ------------------------------------------------------------------ Helix API
        async Task<JsonNode?> Api(HttpMethod method, string path, JsonObject? body = null, bool retry = true)
        {
            if (string.IsNullOrEmpty(AccessToken)) throw new InvalidOperationException("Sign in to Twitch first (Settings → Twitch)");
            using var req = new HttpRequestMessage(method, "https://api.twitch.tv/helix/" + path);
            req.Headers.Add("Client-Id", Cfg.TwitchClientId.Trim());
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", AccessToken);
            if (body != null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var resp = await _http.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            if (resp.StatusCode == HttpStatusCode.Unauthorized && retry && await RefreshAsync())
                return await Api(method, path, body, retry: false);
            if (!resp.IsSuccessStatusCode)
            {
                string msg = "";
                try { msg = JsonNode.Parse(text)?["message"]?.GetValue<string>() ?? ""; } catch { }
                throw new InvalidOperationException($"Twitch: {(msg.Length > 0 ? msg : resp.StatusCode.ToString())}");
            }
            return text.Length > 0 ? JsonNode.Parse(text) : null;
        }

        string Me => Cfg.TwitchUserId;

        /// <summary>Current viewer count, or null if Twitch doesn't show you as live (or you're not signed in).</summary>
        public async Task<int?> GetViewerCountAsync()
        {
            if (!SignedIn) return null;
            var r = await Api(HttpMethod.Get, $"streams?user_id={Me}");
            if (r?["data"] is not JsonArray d || d.Count == 0) return null;
            return d[0]?["viewer_count"]?.GetValue<int>();
        }

        public async Task<string> CreateClipAsync()
        {
            var r = await Api(HttpMethod.Post, $"clips?broadcaster_id={Me}");
            return r?["data"]?[0]?["edit_url"]?.GetValue<string>() ?? "";
        }

        public Task MarkerAsync(string description) =>
            Api(HttpMethod.Post, "streams/markers", new JsonObject { ["user_id"] = Me, ["description"] = description.Length > 140 ? description[..140] : description });

        public Task RunAdAsync(int seconds) =>
            Api(HttpMethod.Post, "channels/commercial", new JsonObject { ["broadcaster_id"] = Me, ["length"] = Math.Clamp(seconds, 30, 180) });

        public async Task ShoutoutAsync(string login)
        {
            login = login.Trim().TrimStart('@');
            var u = await Api(HttpMethod.Get, "users?login=" + Uri.EscapeDataString(login));
            var id = u?["data"]?[0]?["id"]?.GetValue<string>() ?? throw new InvalidOperationException($"No Twitch user called {login}");
            await Api(HttpMethod.Post, $"chat/shoutouts?from_broadcaster_id={Me}&to_broadcaster_id={id}&moderator_id={Me}");
        }

        /// <summary>Change stream title and/or category. Empty values are left unchanged.</summary>
        public async Task UpdateChannelAsync(string? title, string? category)
        {
            var body = new JsonObject();
            if (!string.IsNullOrWhiteSpace(title)) body["title"] = title.Trim();
            if (!string.IsNullOrWhiteSpace(category))
            {
                var id = await FindCategoryAsync(category.Trim());
                if (id != null) body["game_id"] = id;
            }
            if (body.Count == 0) return;
            await Api(HttpMethod.Patch, $"channels?broadcaster_id={Me}", body);
        }

        async Task<string?> FindCategoryAsync(string name)
        {
            var exact = await Api(HttpMethod.Get, "games?name=" + Uri.EscapeDataString(name));
            var id = exact?["data"]?[0]?["id"]?.GetValue<string>();
            if (id != null) return id;
            var search = await Api(HttpMethod.Get, "search/categories?first=1&query=" + Uri.EscapeDataString(name));
            return search?["data"]?[0]?["id"]?.GetValue<string>();
        }

        // ------------------------------------------------------------------ EventSub alerts
        public void StartAlerts()
        {
            StopAlerts();
            if (!Cfg.TwitchAlerts || !SignedIn) return;
            _eventsCts = new CancellationTokenSource();
            var ct = _eventsCts.Token;
            _ = Task.Run(() => EventLoop(ct));
        }

        public void StopAlerts()
        {
            try { _eventsCts?.Cancel(); } catch { }
            _eventsCts = null;
            AlertsConnected = false;
        }

        async Task EventLoop(CancellationToken ct)
        {
            string url = "wss://eventsub.wss.twitch.tv/ws";
            int backoff = 2000;
            bool needSubscribe = true;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var ws = new ClientWebSocket();
                    await ws.ConnectAsync(new Uri(url), ct);
                    string? reconnectUrl = null;
                    while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                    {
                        var msg = await Receive(ws, ct);
                        if (msg == null) break;
                        var type = msg["metadata"]?["message_type"]?.GetValue<string>();
                        var payload = msg["payload"];
                        switch (type)
                        {
                            case "session_welcome":
                                var sessionId = payload?["session"]?["id"]?.GetValue<string>() ?? "";
                                // after a session_reconnect, existing subscriptions move over by themselves
                                if (needSubscribe) await Subscribe(sessionId);
                                needSubscribe = false;
                                AlertsConnected = true;
                                backoff = 2000;
                                Changed?.Invoke();
                                break;
                            case "session_reconnect":
                                reconnectUrl = payload?["session"]?["reconnect_url"]?.GetValue<string>();
                                break;
                            case "notification":
                                HandleEvent(msg["metadata"]?["subscription_type"]?.GetValue<string>() ?? "", payload?["event"]);
                                break;
                            case "revocation":
                                Status = "Twitch revoked an alert subscription — sign in again";
                                Changed?.Invoke();
                                break;
                        }
                        if (reconnectUrl != null) break;
                    }
                    if (reconnectUrl != null) { url = reconnectUrl; continue; }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch { } // dropped / silent connection: reconnect below
                AlertsConnected = false;
                Changed?.Invoke();
                url = "wss://eventsub.wss.twitch.tv/ws";
                needSubscribe = true;
                try { await Task.Delay(backoff, ct); } catch { break; }
                backoff = Math.Min(backoff * 2, 60000);
            }
        }

        async Task Subscribe(string sessionId)
        {
            var subs = new List<(string type, string version, JsonObject condition)>
            {
                ("channel.follow", "2", new JsonObject { ["broadcaster_user_id"] = Me, ["moderator_user_id"] = Me }),
                ("channel.subscribe", "1", new JsonObject { ["broadcaster_user_id"] = Me }),
                ("channel.subscription.gift", "1", new JsonObject { ["broadcaster_user_id"] = Me }),
                ("channel.subscription.message", "1", new JsonObject { ["broadcaster_user_id"] = Me }),
                ("channel.cheer", "1", new JsonObject { ["broadcaster_user_id"] = Me }),
                ("channel.raid", "1", new JsonObject { ["to_broadcaster_user_id"] = Me }),
            };
            foreach (var (type, version, condition) in subs)
            {
                try
                {
                    await Api(HttpMethod.Post, "eventsub/subscriptions", new JsonObject
                    {
                        ["type"] = type, ["version"] = version, ["condition"] = condition,
                        ["transport"] = new JsonObject { ["method"] = "websocket", ["session_id"] = sessionId },
                    });
                }
                catch (Exception ex) { AppHost.Log(new Exception($"EventSub {type}: {ex.Message}")); }
            }
        }

        void HandleEvent(string type, JsonNode? e)
        {
            string S(string k) => e?[k]?.ToString() ?? "";
            TwitchAlert? a = type switch
            {
                "channel.follow" => new("follow", S("user_name"), "followed"),
                "channel.subscribe" when S("is_gift") != "true" => new("sub", S("user_name"), $"subscribed (tier {TierName(S("tier"))})"),
                "channel.subscription.gift" => new("gift", S("is_anonymous") == "true" ? "Anonymous" : S("user_name"), $"gifted {S("total")} subs"),
                "channel.subscription.message" => new("sub", S("user_name"), $"resubscribed · {S("cumulative_months")} months"),
                "channel.cheer" => new("cheer", S("is_anonymous") == "true" ? "Anonymous" : S("user_name"), $"cheered {S("bits")} bits"),
                "channel.raid" => new("raid", S("from_broadcaster_user_name"), $"is raiding with {S("viewers")} viewers"),
                _ => null,
            };
            if (a == null) return;
            if (!Cfg.TwitchAlertKinds.Split(',', StringSplitOptions.TrimEntries).Contains(a.Kind == "gift" ? "sub" : a.Kind)) return;
            Alert?.Invoke(a);
        }

        static string TierName(string t) => t switch { "1000" => "1", "2000" => "2", "3000" => "3", _ => t };

        static async Task<JsonNode?> Receive(ClientWebSocket ws, CancellationToken ct)
        {
            var buf = new byte[8192];
            using var ms = new MemoryStream();
            while (true)
            {
                // Twitch sends a keepalive at least every ~10 s; treat 30 s of silence as a dead connection
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(30000);
                var r = await ws.ReceiveAsync(buf, timeout.Token);
                if (r.MessageType == WebSocketMessageType.Close) return null;
                ms.Write(buf, 0, r.Count);
                if (r.EndOfMessage) break;
            }
            return JsonNode.Parse(ms.ToArray());
        }

        /// <summary>A fake alert so you can see what it looks like.</summary>
        public void TestAlert() => Alert?.Invoke(new TwitchAlert("follow", "TestViewer", "followed"));
    }
}
