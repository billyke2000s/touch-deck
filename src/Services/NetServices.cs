using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace TouchDeck.Services
{
    public static class Net
    {
        public static readonly HttpClient Http = CreateClient(false);

        public static HttpClient CreateClient(bool acceptAnyCert)
        {
            var handler = new HttpClientHandler();
            if (acceptAnyCert) handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true; // only for clients the user opted in (self-signed homelab)
            var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("TouchDeck/0.2 (+https://github.com)");
            return c;
        }
    }

    // ===================================================================== weather
    public sealed class WeatherInfo
    {
        public string Place = "";
        public double Temp, Wind;
        public int Code, Humidity;
        public bool IsDay = true;
        public List<(DateTime Day, int Code, double Max, double Min)> Days = new();
        public string Unit = "°C", WindUnit = "km/h";
    }

    /// <summary>Open-Meteo (free, no key). Cached 15 minutes per city.</summary>
    public static class WeatherService
    {
        static readonly Dictionary<string, (WeatherInfo? info, DateTime at)> Cache = new(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Task<WeatherInfo?>> InFlight = new(StringComparer.OrdinalIgnoreCase);

        public static WeatherInfo? Cached(string city, bool f) =>
            Cache.TryGetValue(city + "|" + f, out var c) ? c.info : null;

        public static Task<WeatherInfo?> GetAsync(string city, bool fahrenheit)
        {
            city = city.Trim();
            if (city.Length == 0) return Task.FromResult<WeatherInfo?>(null);
            string key = city + "|" + fahrenheit;
            if (Cache.TryGetValue(key, out var c) && (DateTime.Now - c.at).TotalMinutes < (c.info == null ? 2 : 15)) return Task.FromResult(c.info);
            if (InFlight.TryGetValue(key, out var t)) return t;
            var task = Fetch(city, fahrenheit).ContinueWith(r =>
            {
                var info = r.IsCompletedSuccessfully ? r.Result : null;
                Cache[key] = (info ?? (Cache.TryGetValue(key, out var old) ? old.info : null), DateTime.Now);
                InFlight.Remove(key);
                return Cache[key].info;
            }, TaskScheduler.FromCurrentSynchronizationContext());
            InFlight[key] = task;
            return task;
        }

        static async Task<WeatherInfo?> Fetch(string city, bool f)
        {
            var geo = JsonNode.Parse(await Net.Http.GetStringAsync($"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=1&format=json"));
            var r = geo?["results"]?[0];
            if (r == null) return null;
            double lat = r["latitude"]!.GetValue<double>(), lon = r["longitude"]!.GetValue<double>();
            string url = "https://api.open-meteo.com/v1/forecast?latitude=" + lat.ToString(CultureInfo.InvariantCulture) + "&longitude=" + lon.ToString(CultureInfo.InvariantCulture) +
                         "&current=temperature_2m,relative_humidity_2m,weather_code,wind_speed_10m,is_day" +
                         "&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=6" +
                         (f ? "&temperature_unit=fahrenheit&wind_speed_unit=mph" : "");
            var j = JsonNode.Parse(await Net.Http.GetStringAsync(url));
            var cur = j?["current"];
            if (cur == null) return null;
            var w = new WeatherInfo
            {
                Place = r["name"]?.GetValue<string>() ?? city,
                Temp = cur["temperature_2m"]?.GetValue<double>() ?? 0,
                Wind = cur["wind_speed_10m"]?.GetValue<double>() ?? 0,
                Code = cur["weather_code"]?.GetValue<int>() ?? 0,
                Humidity = (int)(cur["relative_humidity_2m"]?.GetValue<double>() ?? 0),
                IsDay = (cur["is_day"]?.GetValue<int>() ?? 1) == 1,
                Unit = f ? "°F" : "°C",
                WindUnit = f ? "mph" : "km/h",
            };
            var d = j?["daily"];
            var times = d?["time"]?.AsArray();
            if (times != null)
                for (int i = 0; i < times.Count; i++)
                {
                    DateTime.TryParse(times[i]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var day);
                    w.Days.Add((day, d!["weather_code"]![i]!.GetValue<int>(), d["temperature_2m_max"]![i]!.GetValue<double>(), d["temperature_2m_min"]![i]!.GetValue<double>()));
                }
            return w;
        }

        /// <summary>WMO weather code → (symbol, words).</summary>
        public static (string Symbol, string Text) Describe(int code, bool day = true) => code switch
        {
            0 => (day ? "☀" : "☾", "Clear"),
            1 => (day ? "🌤" : "☾", "Mostly clear"),
            2 => ("⛅", "Partly cloudy"),
            3 => ("☁", "Overcast"),
            45 or 48 => ("🌫", "Fog"),
            >= 51 and <= 57 => ("🌦", "Drizzle"),
            >= 61 and <= 67 => ("🌧", "Rain"),
            >= 71 and <= 77 => ("🌨", "Snow"),
            >= 80 and <= 82 => ("🌦", "Showers"),
            85 or 86 => ("🌨", "Snow showers"),
            >= 95 => ("⛈", "Thunderstorm"),
            _ => ("☁", "—"),
        };
    }

    // ===================================================================== minecraft
    public sealed class McStatus
    {
        public int Online, Max, PingMs;
        public string Motd = "", Version = "";
        public List<string> Players = new();
        public byte[]? Favicon;
    }

    /// <summary>Java Edition "Server List Ping" — what the multiplayer screen uses. No plugin or login needed.</summary>
    public static class MinecraftPing
    {
        public static async Task<McStatus> PingAsync(string host, int port, CancellationToken ct = default)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(5000);
            using var tcp = new TcpClient();
            var sw = Stopwatch.StartNew();
            await tcp.ConnectAsync(host, port, cts.Token);
            var stream = tcp.GetStream();

            var hs = new MemoryStream();
            WriteVarInt(hs, 0x00);
            WriteVarInt(hs, 767); // protocol version (any value works for status)
            var hb = Encoding.UTF8.GetBytes(host);
            WriteVarInt(hs, hb.Length); hs.Write(hb);
            hs.WriteByte((byte)(port >> 8)); hs.WriteByte((byte)port);
            WriteVarInt(hs, 1); // next state: status
            await SendPacket(stream, hs.ToArray(), cts.Token);
            await SendPacket(stream, new byte[] { 0x00 }, cts.Token); // status request

            await ReadVarInt(stream, cts.Token);              // packet length
            int id = await ReadVarInt(stream, cts.Token);     // packet id
            if (id != 0) throw new IOException("Unexpected packet");
            int len = await ReadVarInt(stream, cts.Token);
            if (len <= 0 || len > 1 << 21) throw new IOException("Bad length");
            var buf = new byte[len];
            int read = 0;
            while (read < len) { int n = await stream.ReadAsync(buf.AsMemory(read, len - read), cts.Token); if (n <= 0) throw new IOException("Closed"); read += n; }
            sw.Stop();

            var j = JsonNode.Parse(Encoding.UTF8.GetString(buf));
            var st = new McStatus
            {
                PingMs = (int)sw.ElapsedMilliseconds,
                Online = j?["players"]?["online"]?.GetValue<int>() ?? 0,
                Max = j?["players"]?["max"]?.GetValue<int>() ?? 0,
                Version = j?["version"]?["name"]?.GetValue<string>() ?? "",
                Motd = StripCodes(Flatten(j?["description"])),
            };
            if (j?["players"]?["sample"] is JsonArray sample)
                st.Players = sample.Select(p => p?["name"]?.GetValue<string>() ?? "").Where(n => n != "").ToList();
            var fav = j?["favicon"]?.GetValue<string>();
            if (fav != null && fav.Contains(",")) { try { st.Favicon = Convert.FromBase64String(fav[(fav.IndexOf(',') + 1)..]); } catch { } }
            return st;
        }

        static string Flatten(JsonNode? n)
        {
            if (n == null) return "";
            if (n is JsonValue v) return v.TryGetValue<string>(out var s) ? s : "";
            var sb = new StringBuilder(n["text"]?.GetValue<string>() ?? "");
            if (n["extra"] is JsonArray extra) foreach (var e in extra) sb.Append(Flatten(e));
            return sb.ToString();
        }

        static string StripCodes(string s) => Regex.Replace(s, "§.", "").Trim();

        static async Task SendPacket(NetworkStream s, byte[] payload, CancellationToken ct)
        {
            var ms = new MemoryStream();
            WriteVarInt(ms, payload.Length);
            ms.Write(payload);
            await s.WriteAsync(ms.ToArray(), ct);
        }

        static void WriteVarInt(Stream s, int value)
        {
            uint v = (uint)value;
            do
            {
                byte b = (byte)(v & 0x7F);
                v >>= 7;
                if (v != 0) b |= 0x80;
                s.WriteByte(b);
            } while (v != 0);
        }

        static async Task<int> ReadVarInt(NetworkStream s, CancellationToken ct)
        {
            int result = 0, shift = 0;
            var one = new byte[1];
            while (true)
            {
                if (await s.ReadAsync(one, ct) <= 0) throw new IOException("Closed");
                result |= (one[0] & 0x7F) << shift;
                if ((one[0] & 0x80) == 0) return result;
                shift += 7;
                if (shift > 35) throw new IOException("VarInt too big");
            }
        }
    }

    // ===================================================================== proxmox
    public sealed class PveStatus
    {
        public double Cpu;          // 0..1
        public double MemUsed, MemTotal;
        public TimeSpan Uptime;
        public List<(string Name, bool Running, string Kind)> Guests = new();
    }

    public sealed class ProxmoxClient
    {
        readonly HttpClient _http;
        readonly string _base, _node, _auth;

        public ProxmoxClient(string url, string node, string tokenId, string secret, bool acceptAnyCert)
        {
            _http = Net.CreateClient(acceptAnyCert);
            _base = url.TrimEnd('/');
            _node = Uri.EscapeDataString(node.Trim());
            _auth = $"PVEAPIToken={tokenId.Trim()}={secret.Trim()}";
        }

        async Task<JsonNode?> Get(string path)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, _base + "/api2/json" + path);
            req.Headers.TryAddWithoutValidation("Authorization", _auth);
            using var resp = await _http.SendAsync(req);
            if ((int)resp.StatusCode == 401) throw new UnauthorizedAccessException("Proxmox rejected the API token");
            resp.EnsureSuccessStatusCode();
            return JsonNode.Parse(await resp.Content.ReadAsStringAsync())?["data"];
        }

        public async Task<PveStatus> GetAsync(bool guests)
        {
            var d = await Get($"/nodes/{_node}/status");
            var st = new PveStatus
            {
                Cpu = d?["cpu"]?.GetValue<double>() ?? 0,
                MemUsed = d?["memory"]?["used"]?.GetValue<double>() ?? 0,
                MemTotal = d?["memory"]?["total"]?.GetValue<double>() ?? 0,
                Uptime = TimeSpan.FromSeconds(d?["uptime"]?.GetValue<double>() ?? 0),
            };
            if (guests)
            {
                foreach (var kind in new[] { "qemu", "lxc" })
                {
                    try
                    {
                        if (await Get($"/nodes/{_node}/{kind}") is JsonArray arr)
                            foreach (var g in arr)
                                st.Guests.Add((g?["name"]?.GetValue<string>() ?? g?["vmid"]?.ToString() ?? "?", g?["status"]?.GetValue<string>() == "running", kind == "qemu" ? "VM" : "CT"));
                    }
                    catch { }
                }
                st.Guests = st.Guests.OrderByDescending(g => g.Running).ThenBy(g => g.Name).ToList();
            }
            return st;
        }
    }

    // ===================================================================== twitch (DecAPI)
    public sealed class TwitchStatus
    {
        public bool Live;
        public string Viewers = "", Uptime = "", Title = "", Game = "";
    }

    public static class TwitchService
    {
        public static async Task<TwitchStatus> GetAsync(string channel)
        {
            channel = channel.Trim().TrimStart('@').ToLowerInvariant();
            string Get(string what) => $"https://decapi.me/twitch/{what}/{Uri.EscapeDataString(channel)}";
            var uptimeTask = Net.Http.GetStringAsync(Get("uptime"));
            var viewersTask = Net.Http.GetStringAsync(Get("viewercount"));
            var titleTask = Net.Http.GetStringAsync(Get("title"));
            var gameTask = Net.Http.GetStringAsync(Get("game"));
            await Task.WhenAll(uptimeTask, viewersTask, titleTask, gameTask).ContinueWith(_ => { });
            string R(Task<string> t) => t.IsCompletedSuccessfully ? t.Result.Trim() : "";
            var uptime = R(uptimeTask);
            bool live = uptime.Length > 0 && !uptime.Contains("offline", StringComparison.OrdinalIgnoreCase) && !uptime.Contains("not found", StringComparison.OrdinalIgnoreCase);
            return new TwitchStatus { Live = live, Uptime = live ? uptime : "", Viewers = live ? R(viewersTask) : "", Title = R(titleTask), Game = R(gameTask) };
        }
    }
}
