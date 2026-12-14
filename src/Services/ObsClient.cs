using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace TouchDeck.Services
{
    /// <summary>Minimal obs-websocket v5 client (built into OBS 28+; enable it in
    /// OBS → Tools → WebSocket Server Settings). Reconnects automatically.</summary>
    public sealed class ObsClient : IDisposable
    {
        public string Status { get; private set; } = "Not connected";
        public bool Connected { get; private set; }
        public string CurrentScene { get; private set; } = "";
        public bool Streaming { get; private set; }
        public bool Recording { get; private set; }
        public bool ReplayActive { get; private set; }
        public bool VirtualCamActive { get; private set; }
        public bool StudioMode { get; private set; }
        /// <summary>Latest audio level per OBS input, 0..1 (peak across channels). Updated ~20×/s.</summary>
        public IReadOnlyDictionary<string, float> InputLevels => _levels;
        /// <summary>Last known on/off state of sources/filters toggled from the deck ("scene|source" or "source|filter").</summary>
        public IReadOnlyDictionary<string, bool> ToggleStates => _toggles;
        public event Action<string>? Notice;
        public IReadOnlyDictionary<string, bool> InputMuted => _muted;
        /// <summary>All scenes in OBS, in the order OBS shows them. Kept up to date while connected.</summary>
        public IReadOnlyList<string> SceneNames { get; private set; } = Array.Empty<string>();
        public IReadOnlyList<string> TransitionNames { get; private set; } = Array.Empty<string>();

        /// <summary>Raised (on a background thread) whenever any state above changes.</summary>
        public event Action? StateChanged;

        readonly ConcurrentDictionary<string, bool> _muted = new(StringComparer.Ordinal);
        readonly ConcurrentDictionary<string, float> _levels = new(StringComparer.Ordinal);
        readonly ConcurrentDictionary<string, bool> _toggles = new(StringComparer.Ordinal);
        readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _pending = new();
        readonly SemaphoreSlim _sendLock = new(1, 1);
        CancellationTokenSource? _cts;
        ClientWebSocket? _ws;
        string _host = "localhost", _password = "";
        int _port = 4455;

        public void Start(string host, int port, string password)
        {
            Stop();
            _host = string.IsNullOrWhiteSpace(host) ? "localhost" : host.Trim();
            _port = port;
            _password = password ?? "";
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(() => RunLoop(ct));
        }

        public void Stop()
        {
            try { _cts?.Cancel(); } catch { }
            _cts = null;
            try { _ws?.Abort(); } catch { }
            SetDisconnected("Not connected");
        }

        async Task RunLoop(CancellationToken ct)
        {
            int delayMs = 2000;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await ConnectOnce(ct);
                    delayMs = 2000;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (AuthException) { SetDisconnected("Wrong OBS websocket password"); delayMs = 30000; }
                catch (Exception) when (ct.IsCancellationRequested) { break; }
                catch (Exception) { SetDisconnected(Status.StartsWith("Wrong") ? Status : "OBS not running (retrying)"); }
                try { await Task.Delay(delayMs, ct); } catch { break; }
                delayMs = Math.Min(delayMs * 2, 15000);
            }
        }

        sealed class AuthException : Exception { }

        async Task ConnectOnce(CancellationToken ct)
        {
            using var ws = new ClientWebSocket();
            _ws = ws;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(4000);
                await ws.ConnectAsync(new Uri($"ws://{_host}:{_port}"), timeout.Token);
            }

            // op 0 Hello
            var hello = await ReceiveJson(ws, ct) ?? throw new IOException("No hello");
            var auth = hello["d"]?["authentication"];
            // All normal events (bits 0-10) plus InputVolumeMeters (bit 16) for the mic meter widget
            var identify = new JsonObject { ["rpcVersion"] = 1, ["eventSubscriptions"] = 0x7FF | (1 << 16) };
            if (auth != null)
            {
                string challenge = auth["challenge"]!.GetValue<string>();
                string salt = auth["salt"]!.GetValue<string>();
                string secret = B64Sha(_password + salt);
                identify["authentication"] = B64Sha(secret + challenge);
            }
            await SendJson(ws, new JsonObject { ["op"] = 1, ["d"] = identify }, ct);

            // op 2 Identified (or close 4009 = auth failed)
            var identified = await ReceiveJson(ws, ct);
            if (identified == null)
            {
                if ((int?)ws.CloseStatus == 4009) throw new AuthException();
                throw new IOException("OBS closed the connection");
            }
            if (identified["op"]?.GetValue<int>() != 2) throw new IOException("Unexpected handshake");

            Connected = true;
            Status = "Connected";
            Raise();

            var receive = ReceiveLoop(ws, ct);
            _ = RefreshState(); // initial state; runs alongside the receive loop
            await receive;
        }

        async Task ReceiveLoop(ClientWebSocket ws, CancellationToken ct)
        {
            try
            {
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var msg = await ReceiveJson(ws, ct);
                    if (msg == null) break;
                    int op = msg["op"]?.GetValue<int>() ?? -1;
                    var d = msg["d"];
                    if (op == 7 && d != null) // RequestResponse
                    {
                        var id = d["requestId"]?.GetValue<string>();
                        if (id != null && _pending.TryRemove(id, out var tcs)) tcs.TrySetResult(d);
                    }
                    else if (op == 5 && d != null) // Event
                    {
                        HandleEvent(d["eventType"]?.GetValue<string>() ?? "", d["eventData"]);
                    }
                }
            }
            finally
            {
                foreach (var kv in _pending) kv.Value.TrySetResult(null);
                _pending.Clear();
                SetDisconnected("OBS disconnected (retrying)");
            }
        }

        void HandleEvent(string type, JsonNode? data)
        {
            switch (type)
            {
                case "CurrentProgramSceneChanged":
                    CurrentScene = data?["sceneName"]?.GetValue<string>() ?? CurrentScene; Raise(); break;
                case "StreamStateChanged":
                    Streaming = data?["outputActive"]?.GetValue<bool>() ?? Streaming; Raise(); break;
                case "RecordStateChanged":
                    Recording = data?["outputActive"]?.GetValue<bool>() ?? Recording; Raise(); break;
                case "ReplayBufferStateChanged":
                    ReplayActive = data?["outputActive"]?.GetValue<bool>() ?? ReplayActive; Raise(); break;
                case "ReplayBufferSaved":
                    try { Notice?.Invoke("Replay saved"); } catch { }
                    break;
                case "VirtualcamStateChanged":
                    VirtualCamActive = data?["outputActive"]?.GetValue<bool>() ?? VirtualCamActive; Raise(); break;
                case "StudioModeStateChanged":
                    StudioMode = data?["studioModeEnabled"]?.GetValue<bool>() ?? StudioMode; Raise(); break;
                case "InputVolumeMeters":
                    if (data?["inputs"] is JsonArray inputs)
                        foreach (var inp in inputs)
                        {
                            var n = inp?["inputName"]?.GetValue<string>();
                            if (n == null) continue;
                            float peak = 0;
                            if (inp?["inputLevelsMul"] is JsonArray chans)
                                foreach (var ch in chans)
                                    if (ch is JsonArray vals && vals.Count > 1) peak = Math.Max(peak, (float)vals[1]!.GetValue<double>());
                            _levels[n] = peak;
                        }
                    break; // no Raise(): far too frequent, widgets poll InputLevels
                case "SceneListChanged":
                case "SceneCreated":
                case "SceneRemoved":
                case "SceneNameChanged":
                    _ = RefreshScenes();
                    break;
                case "InputMuteStateChanged":
                    var name = data?["inputName"]?.GetValue<string>();
                    if (name != null) { _muted[name] = data?["inputMuted"]?.GetValue<bool>() ?? false; Raise(); }
                    break;
            }
        }

        async Task RefreshState()
        {
            try
            {
                var scene = await Request("GetCurrentProgramScene");
                CurrentScene = scene?["currentProgramSceneName"]?.GetValue<string>() ?? scene?["sceneName"]?.GetValue<string>() ?? "";
                var stream = await Request("GetStreamStatus");
                Streaming = stream?["outputActive"]?.GetValue<bool>() ?? false;
                var rec = await Request("GetRecordStatus");
                Recording = rec?["outputActive"]?.GetValue<bool>() ?? false;
                await RefreshScenes();
                ReplayActive = (await Request("GetReplayBufferStatus"))?["outputActive"]?.GetValue<bool>() ?? false;
                VirtualCamActive = (await Request("GetVirtualCamStatus"))?["outputActive"]?.GetValue<bool>() ?? false;
                StudioMode = (await Request("GetStudioModeEnabled"))?["studioModeEnabled"]?.GetValue<bool>() ?? false;
                var tr = await Request("GetSceneTransitionList");
                TransitionNames = tr?["transitions"]?.AsArray().Select(t => t?["transitionName"]?.GetValue<string>() ?? "").Where(t => t != "").ToList() ?? new List<string>();
                Raise();
            }
            catch { }
        }

        /// <summary>Ask OBS for the mute state of the named inputs (used by mute buttons).</summary>
        public async Task RefreshMutes(IEnumerable<string> inputNames)
        {
            foreach (var name in inputNames.Distinct())
            {
                var r = await Request("GetInputMute", new JsonObject { ["inputName"] = name });
                if (r?["inputMuted"] is JsonNode n) _muted[name] = n.GetValue<bool>();
            }
            Raise();
        }

        /// <summary>Send a request; returns responseData, or null if not connected / failed.</summary>
        public async Task<JsonNode?> Request(string type, JsonObject? data = null)
        {
            var ws = _ws;
            if (!Connected || ws == null || ws.State != WebSocketState.Open) return null;
            var id = Guid.NewGuid().ToString("N");
            var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;
            var d = new JsonObject { ["requestType"] = type, ["requestId"] = id };
            if (data != null) d["requestData"] = data;
            try { await SendJson(ws, new JsonObject { ["op"] = 6, ["d"] = d }, CancellationToken.None); }
            catch { _pending.TryRemove(id, out _); return null; }

            var done = await Task.WhenAny(tcs.Task, Task.Delay(5000));
            if (done != tcs.Task) { _pending.TryRemove(id, out _); return null; }
            var resp = tcs.Task.Result;
            if (resp?["requestStatus"]?["result"]?.GetValue<bool>() != true) return null;
            return resp["responseData"] ?? new JsonObject();
        }

        async Task RefreshScenes()
        {
            try { SceneNames = await GetSceneNames(); Raise(); } catch { }
        }

        public Task SaveReplay() => Request("SaveReplayBuffer");
        public Task ToggleReplay() => Request("ToggleReplayBuffer");
        public Task ToggleVirtualCam() => Request("ToggleVirtualCam");
        public Task SetStudioMode(bool on) => Request("SetStudioModeEnabled", new JsonObject { ["studioModeEnabled"] = on });

        /// <summary>Show/hide a source in a scene (empty scene = the current program scene). Returns the new state.</summary>
        public async Task<bool?> ToggleSource(string source, string scene)
        {
            if (string.IsNullOrWhiteSpace(scene)) scene = CurrentScene;
            var idr = await Request("GetSceneItemId", new JsonObject { ["sceneName"] = scene, ["sourceName"] = source });
            if (idr?["sceneItemId"] is not JsonNode idNode) { Notice?.Invoke($"No source \"{source}\" in scene \"{scene}\""); return null; }
            int id = idNode.GetValue<int>();
            var cur = await Request("GetSceneItemEnabled", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = id });
            bool now = !(cur?["sceneItemEnabled"]?.GetValue<bool>() ?? false);
            await Request("SetSceneItemEnabled", new JsonObject { ["sceneName"] = scene, ["sceneItemId"] = id, ["sceneItemEnabled"] = now });
            _toggles[source + "|" + scene] = now;
            Raise();
            return now;
        }

        /// <summary>Turn a filter on/off. Returns the new state.</summary>
        public async Task<bool?> ToggleFilter(string source, string filter)
        {
            var cur = await Request("GetSourceFilter", new JsonObject { ["sourceName"] = source, ["filterName"] = filter });
            if (cur == null) { Notice?.Invoke($"No filter \"{filter}\" on \"{source}\""); return null; }
            bool now = !(cur["filterEnabled"]?.GetValue<bool>() ?? false);
            await Request("SetSourceFilterEnabled", new JsonObject { ["sourceName"] = source, ["filterName"] = filter, ["filterEnabled"] = now });
            _toggles[source + "|" + filter] = now;
            Raise();
            return now;
        }

        /// <summary>OBS performance + stream output numbers for the stream-health widget.</summary>
        public async Task<(JsonNode? stats, JsonNode? stream)> GetHealth() => (await Request("GetStats"), await Request("GetStreamStatus"));

        public Task SetTransition(string name) => Request("SetCurrentSceneTransition", new JsonObject { ["transitionName"] = name });

        /// <summary>Create a scene with a Game Capture source (capturing any fullscreen game) for a new game.
        /// [The game_capture settings follow OBS's source settings names; not verified against every OBS version.]</summary>
        public async Task<bool> CreateGameScene(string sceneName, string captureName)
        {
            if (SceneNames.Contains(sceneName)) return true;
            if (await Request("CreateScene", new JsonObject { ["sceneName"] = sceneName }) == null) return false;
            await Request("CreateInput", new JsonObject
            {
                ["sceneName"] = sceneName,
                ["inputName"] = captureName,
                ["inputKind"] = "game_capture",
                ["inputSettings"] = new JsonObject { ["capture_mode"] = "any_fullscreen" },
                ["sceneItemEnabled"] = true,
            });
            await RefreshScenes();
            return true;
        }

        public Task SetScene(string name) => Request("SetCurrentProgramScene", new JsonObject { ["sceneName"] = name });
        public Task ToggleStream() => Request("ToggleStream");
        public Task ToggleRecord() => Request("ToggleRecord");
        public Task ToggleMute(string input) => Request("ToggleInputMute", new JsonObject { ["inputName"] = input });

        public async Task<List<string>> GetSceneNames()
        {
            var r = await Request("GetSceneList");
            var list = r?["scenes"]?.AsArray().Select(s => s?["sceneName"]?.GetValue<string>() ?? "").Where(s => s != "").ToList() ?? new();
            list.Reverse(); // OBS lists scenes bottom-up
            return list;
        }

        public async Task<List<string>> GetInputNames()
        {
            var r = await Request("GetInputList");
            return r?["inputs"]?.AsArray().Select(s => s?["inputName"]?.GetValue<string>() ?? "").Where(s => s != "").ToList() ?? new();
        }

        // ---- helpers ----
        static string B64Sha(string s) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

        async Task SendJson(ClientWebSocket ws, JsonNode node, CancellationToken ct)
        {
            var bytes = Encoding.UTF8.GetBytes(node.ToJsonString());
            await _sendLock.WaitAsync(ct);
            try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct); }
            finally { _sendLock.Release(); }
        }

        static async Task<JsonNode?> ReceiveJson(ClientWebSocket ws, CancellationToken ct)
        {
            var buffer = new byte[16 * 1024];
            using var ms = new MemoryStream();
            while (true)
            {
                var result = await ws.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close) return null;
                ms.Write(buffer, 0, result.Count);
                if (result.EndOfMessage) break;
                if (ms.Length > 16 * 1024 * 1024) throw new IOException("Message too large");
            }
            return JsonNode.Parse(ms.ToArray());
        }

        void SetDisconnected(string status)
        {
            bool changed = Connected || Status != status;
            Connected = false;
            Status = status;
            if (changed) Raise();
        }

        void Raise() { try { StateChanged?.Invoke(); } catch { } }

        public void Dispose() => Stop();
    }
}
