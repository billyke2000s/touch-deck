using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TouchDeck.Core;

namespace TouchDeck.Services
{
    /// <summary>
    /// Read-only Twitch chat over Twitch's IRC WebSocket, logged in anonymously (justinfan), which Twitch allows
    /// for reading public chat. Keeps the last 100 lines; reconnects with back-off. One connection per channel,
    /// shared by every chat tile showing that channel.
    /// </summary>
    public sealed class TwitchChat
    {
        public const int Keep = 100;
        static readonly Dictionary<string, TwitchChat> Channels = new(StringComparer.OrdinalIgnoreCase);

        public string Channel { get; }
        public string Status { get; private set; } = "Connecting…";
        public bool Connected { get; private set; }
        readonly List<ChatLine> _lines = new();
        public event Action? Changed;
        int _users;
        CancellationTokenSource? _cts;

        TwitchChat(string channel) { Channel = channel; }

        public static TwitchChat Join(string channel)
        {
            channel = channel.Trim().TrimStart('#').ToLowerInvariant();
            lock (Channels)
            {
                if (!Channels.TryGetValue(channel, out var c)) Channels[channel] = c = new TwitchChat(channel);
                if (c._users++ == 0) c.Start();
                return c;
            }
        }

        public void Leave()
        {
            lock (Channels)
            {
                if (--_users > 0) return;
                _cts?.Cancel(); _cts = null;
                Channels.Remove(Channel);
            }
        }

        public List<ChatLine> Snapshot() { lock (_lines) return new List<ChatLine>(_lines); }

        void Start()
        {
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(async () =>
            {
                int delay = 2;
                while (!ct.IsCancellationRequested)
                {
                    try { await RunOnce(ct); delay = 2; }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                    catch (Exception ex) { Status = "Chat disconnected: " + ex.Message; }
                    Connected = false; Changed?.Invoke();
                    try { await Task.Delay(TimeSpan.FromSeconds(delay), ct); } catch { break; }
                    delay = Math.Min(delay * 2, 60);
                }
            });
        }

        async Task RunOnce(CancellationToken ct)
        {
            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri("wss://irc-ws.chat.twitch.tv:443"), ct);
            async Task Send(string s) => await ws.SendAsync(Encoding.UTF8.GetBytes(s + "\r\n"), WebSocketMessageType.Text, true, ct);
            await Send("CAP REQ :twitch.tv/tags twitch.tv/commands");
            await Send("PASS SCHMOOPIIE");
            await Send("NICK justinfan" + Random.Shared.Next(10000, 99999));
            await Send("JOIN #" + Channel);
            Connected = true; Status = "Connected to #" + Channel; Changed?.Invoke();

            var buf = new byte[16384];
            var sb = new StringBuilder();
            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var r = await ws.ReceiveAsync(buf, ct);
                if (r.MessageType == WebSocketMessageType.Close) break;
                sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                if (!r.EndOfMessage) continue;
                var text = sb.ToString(); sb.Clear();
                bool changed = false;
                foreach (var raw in text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
                {
                    if (raw.StartsWith("PING")) { await Send("PONG" + raw[4..]); continue; }
                    if (raw.Contains(" RECONNECT")) return; // Twitch asks us to reconnect
                    var line = TwitchIrc.Parse(raw);
                    if (line == null) continue;
                    lock (_lines)
                    {
                        switch (line.Kind)
                        {
                            case "msg": _lines.Add(line); if (_lines.Count > Keep) _lines.RemoveRange(0, _lines.Count - Keep); break;
                            case "delete": _lines.RemoveAll(l => l.Id == line.Id); break;
                            case "clear": if (line.User.Length == 0) _lines.Clear(); else _lines.RemoveAll(l => l.User.Equals(line.User, StringComparison.OrdinalIgnoreCase)); break;
                        }
                    }
                    changed = true;
                }
                if (changed) Changed?.Invoke();
            }
        }
    }
}
