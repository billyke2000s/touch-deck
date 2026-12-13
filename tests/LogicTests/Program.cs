using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using TouchDeck.Core;
using TouchDeck.Services;

int fails = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }

// ---- config, migration, layout ----
var cfg = new AppConfig(); cfg.Normalize();
Check(cfg.Pages.Count == 4 && cfg.Version == 3, "fresh config has 4 default pages, version 3");
var tmp = Path.GetTempFileName();
File.WriteAllText(tmp, ConfigStore.Serialize(cfg));
var back = ConfigStore.LoadFrom(tmp);
Check(back.Pages.Count == 4 && back.Pages[2].Buttons.Any(b => b.Widget == WidgetType.Mixer), "JSON round trip keeps widgets");
Check(back.Pages[2].Buttons.First(b => b.Widget == WidgetType.Visualizer).Prop("style") == "mirror", "widget props survive round trip");

var v1 = new AppConfig { Version = 1 };
v1.Pages.Add(new PageConfig { Name = "Mine" });
v1.Pages[0].Set(new ButtonConfig { Label = "X", Action = ActionType.Hotkey, Value = "F13" }, 0, 0);
File.WriteAllText(tmp, ConfigStore.Serialize(v1).Replace("\"Version\": 3", "\"Version\": 1"));
var mig = ConfigStore.LoadFrom(tmp);
Check(mig.Version == 3 && mig.Pages.Select(p => p.Name).SequenceEqual(new[] { "Mine", "Widgets", "Stream" }), "v0.1 config migrates, keeping user pages");
mig.Normalize();
Check(mig.Pages.Count == 3, "migration doesn't run twice");

// v0.2 → v0.3: default OBS-only "Mute mic" keys become Windows-wide mic mute; custom OBS mutes untouched
var v2 = new AppConfig { Version = 2 };
v2.Pages.Add(new PageConfig { Name = "P" });
v2.Pages[0].Set(new ButtonConfig { Label = "Mute mic", Action = ActionType.ObsToggleMute, Value = "Mic/Aux" }, 0, 0);
v2.Pages[0].Set(new ButtonConfig { Label = "Mute game", Action = ActionType.ObsToggleMute, Value = "Game Audio" }, 0, 1);
File.WriteAllText(tmp, ConfigStore.Serialize(v2).Replace("\"Version\": 3", "\"Version\": 2"));
var m3 = ConfigStore.LoadFrom(tmp);
Check(m3.Pages[0].Get(0, 0)!.Action == ActionType.MicMute && m3.Pages[0].Get(0, 1)!.Action == ActionType.ObsToggleMute, "v0.2 'Mute mic' key becomes system-wide mic mute; other OBS mutes kept");
Check(cfg.Pages.SelectMany(p => p.Buttons).Where(b => b.Label == "Mute mic").All(b => b.Action == ActionType.MicMute), "default Mute mic keys use system-wide mute");

var page = new PageConfig();
var w = new ButtonConfig { Widget = WidgetType.Mixer, Row = 0, Col = 2, RowSpan = 2, ColSpan = 2 };
page.Buttons.Add(w);
Check(page.ItemAt(1, 3) == w && page.ItemAt(2, 3) == null && page.ItemAt(0, 1) == null, "ItemAt finds spanned widget");
Check(page.Overlaps(1, 1, 1, 2, null) && !page.Overlaps(1, 0, 1, 2, null), "Overlaps detects collisions");
Check(!page.Overlaps(0, 2, 2, 2, w), "Overlaps ignores self");
foreach (var p in cfg.Pages)
    Check(p.Buttons.All(b => !p.Overlaps(b.Row, b.Col, b.RowSpan, b.ColSpan, b)) && p.Buttons.All(b => b.Row + b.RowSpan <= 3 && b.Col + b.ColSpan <= 6),
          $"default page '{p.Name}' has no overlaps and fits 6x3");

var mixer = new ButtonConfig { Widget = WidgetType.Mixer };
Check(WidgetSchemas.GetBool(mixer, "master") && WidgetSchemas.GetNumber(mixer, "max", 0) == 5, "schema defaults resolve");
Check(WidgetSchemas.All.Count == Enum.GetValues<WidgetType>().Length, "every widget type has a schema");

File.WriteAllText(tmp, "{ not json");
try { ConfigStore.LoadFrom(tmp); Check(false, "corrupt import rejected"); } catch { Check(true, "corrupt import rejected"); }

// ---- Minecraft server list ping against a fake local server ----
var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
int port = ((IPEndPoint)listener.LocalEndpoint).Port;
var serverTask = Task.Run(async () =>
{
    using var c = await listener.AcceptTcpClientAsync();
    var s = c.GetStream();
    async Task<int> ReadVar() { int r = 0, sh = 0; var b = new byte[1]; while (true) { await s.ReadAsync(b); r |= (b[0] & 0x7F) << sh; if ((b[0] & 0x80) == 0) return r; sh += 7; } }
    byte[] Var(int v) { var o = new MemoryStream(); uint u = (uint)v; do { byte x = (byte)(u & 0x7F); u >>= 7; if (u != 0) x |= 0x80; o.WriteByte(x); } while (u != 0); return o.ToArray(); }
    for (int i = 0; i < 2; i++) { int len = await ReadVar(); var skip = new byte[len]; int got = 0; while (got < len) got += await s.ReadAsync(skip.AsMemory(got)); }
    var json = Encoding.UTF8.GetBytes("{\"version\":{\"name\":\"1.21.1\"},\"players\":{\"max\":20,\"online\":2,\"sample\":[{\"name\":\"Billy\"},{\"name\":\"Steve\"}]},\"description\":{\"text\":\"§aMy \",\"extra\":[{\"text\":\"§lSurvival\"},{\"text\":\" server\"}]}}");
    var payload = Var(0).Concat(Var(json.Length)).Concat(json).ToArray();
    await s.WriteAsync(Var(payload.Length).Concat(payload).ToArray());
});
var st = await MinecraftPing.PingAsync("127.0.0.1", port);
await serverTask;
Check(st.Online == 2 && st.Max == 20 && st.Version == "1.21.1" && st.Motd == "My Survival server" && st.Players.SequenceEqual(new[] { "Billy", "Steve" }),
      $"Minecraft ping parses status (motd='{st.Motd}')");
Check(WeatherService.Describe(61).Text == "Rain" && WeatherService.Describe(0, false).Symbol == "☾", "weather codes map to text/symbols");

Console.WriteLine(fails == 0 ? "ALL PASSED" : $"{fails} FAILED");
return fails;
