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

// ---- cursor recovery policy ----
var cursor = new CursorRestoreTracker();
Check(!cursor.CanProtect(PanelMouseMode.Auto, true, 0), "cursor protection needs a saved position on another monitor");
cursor.Observe(new CursorPoint(-1200, 50), false, 10);
Check(cursor.CanProtect(PanelMouseMode.Auto, true, 11), "native touch protects cursor before Windows moves it");
cursor.Observe(new CursorPoint(100, 100), true, 20);
Check(cursor.CanProtect(PanelMouseMode.Auto, true, 22), "native touch protects cursor after Windows moves it");
Check(cursor.CanProtect(PanelMouseMode.Auto, false, 40), "mouse-emulating touch handles jumps observed before click");
Check(cursor.LastOutside == new CursorPoint(-1200, 50), "on-deck samples do not overwrite previous monitor position");
Check(!cursor.CanProtect(PanelMouseMode.Auto, false, 500), "normal mouse hover does not trigger auto repair");
Check(!cursor.CanProtect(PanelMouseMode.Off, true, 30), "cursor protection can be disabled");
cursor.Observe(new CursorPoint(-1, 70), false, 600);
cursor.Observe(new CursorPoint(2, 70), true, 610);
Check(!cursor.CanProtect(PanelMouseMode.Auto, false, 615), "ordinary mouse crossing display boundary does not restore");
Check(cursor.CanProtect(PanelMouseMode.On, false, 800), "always mode restores regardless of jump size");

// ---- config, migration, layout ----
var cfg = new AppConfig(); cfg.Normalize();
Check(cfg.Pages.Count == 6 && cfg.Version == 9, "fresh config has 6 default pages, version 9");
var tmp = Path.GetTempFileName();
File.WriteAllText(tmp, ConfigStore.Serialize(cfg));
var back = ConfigStore.LoadFrom(tmp);
Check(!back.RecoverTouchscreensOnStartup, "touchscreen recovery is opt-in on existing and new configurations");
back.RecoverTouchscreensOnStartup = true;
File.WriteAllText(tmp, ConfigStore.Serialize(back));
Check(ConfigStore.LoadFrom(tmp).RecoverTouchscreensOnStartup, "touchscreen recovery preference survives restart");
Check(back.Pages.Count == 6 && back.Pages[2].Buttons.Any(b => b.Widget == WidgetType.Mixer), "JSON round trip keeps widgets");
Check(back.Pages[2].Buttons.First(b => b.Widget == WidgetType.Visualizer).Prop("style") == "mirror", "widget props survive round trip");

var v1 = new AppConfig { Version = 1 };
v1.Pages.Add(new PageConfig { Name = "Mine" });
v1.Pages[0].Set(new ButtonConfig { Label = "X", Action = ActionType.Hotkey, Value = "F13" }, 0, 0);
File.WriteAllText(tmp, ConfigStore.Serialize(v1).Replace("\"Version\": 9", "\"Version\": 1"));
var mig = ConfigStore.LoadFrom(tmp);
Check(mig.Version == 9 && mig.Pages.Select(p => p.Name).SequenceEqual(new[] { "Mine", "Widgets", "Stream", "Scenes", "Live" }), "v0.1 config migrates, keeping user pages: " + string.Join(",", mig.Pages.Select(p => p.Name)));
mig.Normalize();
Check(mig.Pages.Count == 5, "migration doesn't run twice");

// v0.2 → v0.3: default OBS-only "Mute mic" keys become Windows-wide mic mute; custom OBS mutes untouched
var v2 = new AppConfig { Version = 2 };
v2.Pages.Add(new PageConfig { Name = "P" });
v2.Pages[0].Set(new ButtonConfig { Label = "Mute mic", Action = ActionType.ObsToggleMute, Value = "Mic/Aux" }, 0, 0);
v2.Pages[0].Set(new ButtonConfig { Label = "Mute game", Action = ActionType.ObsToggleMute, Value = "Game Audio" }, 0, 1);
File.WriteAllText(tmp, ConfigStore.Serialize(v2).Replace("\"Version\": 9", "\"Version\": 2"));
var m3 = ConfigStore.LoadFrom(tmp);
Check(m3.Pages[0].Get(0, 0)!.Action == ActionType.MicMute && m3.Pages[0].Get(0, 1)!.Action == ActionType.ObsToggleMute, "v0.2 'Mute mic' key becomes system-wide mic mute; other OBS mutes kept");
Check(cfg.Pages.SelectMany(p => p.Buttons).Where(b => b.Label == "Mute mic").All(b => b.Action == ActionType.MicMute), "default Mute mic keys use system-wide mute");

// ---- clip bookmarks ----
Check(cfg.Pages.SelectMany(p => p.Buttons).Count(b => b.Action == ActionType.ClipBookmark) == 1, "fresh config includes a local bookmark button");
var oldBookmarkConfig = new AppConfig { Version = 8, Pages = Defaults.CreatePages() };
var appsPage = oldBookmarkConfig.Pages.First(p => p.Name == "Apps");
appsPage.Buttons.RemoveAll(b => b.Action == ActionType.ClipBookmark);
appsPage.Set(new ButtonConfig { Label = "Keep me", Action = ActionType.Hotkey, Value = "F13" }, 1, 0);
oldBookmarkConfig.Normalize();
oldBookmarkConfig.Normalize();
Check(appsPage.Get(1, 0)?.Label == "Keep me" && appsPage.Buttons.Count(b => b.Action == ActionType.ClipBookmark) == 1 &&
    appsPage.Buttons.All(b => !appsPage.Overlaps(b.Row, b.Col, b.RowSpan, b.ColSpan, b)), "bookmark migration uses a free slot and preserves customised keys");
var active = System.Text.Json.Nodes.JsonNode.Parse("{\"outputActive\":true,\"outputTimecode\":\"01:02:03.456\"}");
Check(ClipBookmarkLog.ActiveTimecode(active) == "01:02:03.456" &&
    ClipBookmarkLog.ActiveTimecode(null) == null &&
    ClipBookmarkLog.ActiveTimecode(System.Text.Json.Nodes.JsonNode.Parse("{\"outputActive\":false,\"outputTimecode\":\"00:00:00.000\"}")) == null,
    "only active OBS outputs get timecodes");
var logFolder = Path.Combine(Path.GetTempPath(), "touchdeck-bookmarks-" + Guid.NewGuid().ToString("N"));
try
{
    var entry = new ClipBookmarkEntry(DateTimeOffset.Parse("2026-12-27T13:24:56+00:00"), "01:02:03.456", null, "Gameplay", null);
    await Task.WhenAll(ClipBookmarkLog.AppendAsync(logFolder, entry), ClipBookmarkLog.AppendAsync(logFolder, entry));
    var lines = File.ReadAllLines(Path.Combine(logFolder, "bookmarks.jsonl"));
    Check(lines.Length == 2 && lines.All(line => System.Text.Json.JsonSerializer.Deserialize<ClipBookmarkEntry>(line) == entry),
        "bookmark log appends intact entries, including simultaneous presses");
}
finally { if (Directory.Exists(logFolder)) Directory.Delete(logFolder, true); }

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

// ---- v0.3 → v0.4: default scene keys become role keys, Scenes page added ----
var v3 = new AppConfig { Version = 3 };
v3.Pages.Add(new PageConfig { Name = "Stream" });
v3.Pages[0].Set(new ButtonConfig { Label = "Gaming", Action = ActionType.ObsScene, Value = "Gaming" }, 0, 0);
v3.Pages[0].Set(new ButtonConfig { Label = "My scene", Action = ActionType.ObsScene, Value = "Gaming" }, 0, 1);
File.WriteAllText(tmp, ConfigStore.Serialize(v3).Replace("\"Version\": 9", "\"Version\": 3"));
var m4 = ConfigStore.LoadFrom(tmp);
Check(m4.Pages[0].Get(0, 0)!.Action == ActionType.SceneRole && m4.Pages[0].Get(0, 0)!.Value == "Gameplay" && m4.Pages[0].Get(0, 1)!.Action == ActionType.ObsScene,
      "v0.3 default Gaming key becomes a Gameplay role key; custom scene keys untouched");
Check(m4.Pages.Any(p => p.Name == "Scenes") && m4.SceneSets.Count == 1 && m4.SceneRoles.Count == 5, "v0.4 adds Scenes page, a Default set and 5 roles");

// ---- scene set rules ----
AppConfig SceneCfg()
{
    var c = new AppConfig(); c.Normalize();
    c.SceneSets[0].Scenes["Gameplay"] = "Gameplay"; c.SceneSets[0].Scenes["BRB"] = "BRB"; c.SceneSets[0].Scenes["Just Chatting"] = "Just Chatting";
    c.SceneSets[0].Scenes["Starting Soon"] = "Starting Soon";
    var apex = new SceneSet { Name = "Apex", SteamGames = { "Apex Legends" } };
    apex.Scenes["Gameplay"] = "Apex Gameplay"; apex.Scenes["BRB"] = "Apex BRB";
    var fn = new SceneSet { Name = "Fortnite", Apps = "FortniteClient-Win64-Shipping.exe" };
    fn.Scenes["Gameplay"] = "Fortnite Gameplay";
    c.SceneSets.Add(apex); c.SceneSets.Add(fn);
    return c;
}
var sc = SceneCfg();
var apexGame = new GameInfo("Apex Legends", 1172470, "");
var d1 = SceneLogic.OnGameStarted(sc, apexGame, "Just Chatting", true);
Check(d1.ActivateSet == "Apex" && d1.SwitchToScene == "Apex Gameplay", "Apex launch → Apex set + Apex Gameplay");
var d2 = SceneLogic.OnGameStarted(sc, apexGame, "BRB", true);
Check(d2.ActivateSet == "Apex" && d2.SwitchToScene == null, "Apex launch while on BRB → set changes, scene not interrupted");
var d3 = SceneLogic.OnGameStarted(sc, new GameInfo("Rocket League", 252950, ""), "Just Chatting", true);
Check(d3.ActivateSet == null && d3.SwitchToScene == null, "unlinked game → nothing happens");
var d4 = SceneLogic.OnGameStarted(sc, new GameInfo("FortniteClient-Win64-Shipping", 0, "FortniteClient-Win64-Shipping"), "Just Chatting", true);
Check(d4.SwitchToScene == "Fortnite Gameplay", "non-Steam game linked by program name works");
sc.AutoSwitchOnlyWhenLive = true;
Check(SceneLogic.OnGameStarted(sc, apexGame, "Just Chatting", false).SwitchToScene == null, "'only while live' respected");
sc.AutoSwitchOnlyWhenLive = false;
var d5 = SceneLogic.OnGameStopped(sc, apexGame, "Apex Gameplay", true);
Check(d5.ActivateSet == "Default" && d5.SwitchToScene == "Just Chatting", "Apex closes → Default set + Just Chatting");
Check(SceneLogic.OnGameStopped(sc, apexGame, "Apex BRB", true).SwitchToScene == null, "game closes while on BRB → stays on BRB");
sc.OnGameCloseRole = "";
Check(SceneLogic.OnGameStopped(sc, apexGame, "Apex Gameplay", true).SwitchToScene == null, "'stay on current scene' option respected");
Check(SceneLogic.SceneFor(sc, "Apex", "Just Chatting") == "Just Chatting" && SceneLogic.SceneFor(sc, "Apex", "BRB") == "Apex BRB", "empty role falls back to default set");

var sugg = SceneLogic.SuggestScenes(new SceneSet { Name = "Apex" }, new[] { "Apex Gameplay", "Apex BRB", "Fortnite BRB", "Apex Starting Soon", "Just Chatting" }, false);
Check(sugg["Gameplay"] == "Apex Gameplay" && sugg["BRB"] == "Apex BRB" && sugg["Starting Soon"] == "Apex Starting Soon" && !sugg.ContainsKey("Just Chatting"),
      "optional 'fill from names' only picks the set's own scenes");

// ---- cycle key states text format ----
var stText = "Quiet | glyph:E993 | #00B4FF\nvolume 20\n---\nLoud | glyph:E995\nvolume 85\nmedia mute";
var states = KeyStates.Parse(stText);
Check(states.Count == 2 && states[0].Label == "Quiet" && states[0].Color == "#00B4FF" && states[1].Icon == "glyph:E995" && states[1].Script == "volume 85\nmedia mute",
      "cycle-key states parse");
Check(KeyStates.Parse(KeyStates.ToText(states)).Select(x => x.Label + x.Icon + x.Color + x.Script).SequenceEqual(states.Select(x => x.Label + x.Icon + x.Color + x.Script)),
      "cycle-key states round-trip");
var liveP = cfg.Pages.First(p => p.Name == "Live");
Check(liveP.Buttons.First(b => b.Action == ActionType.Cycle).States.Count == 3, "Live page has the example cycle key");
var cl = liveP.Buttons.First(b => b.Action == ActionType.Cycle).Clone();
cl.States[0].Label = "changed";
Check(liveP.Buttons.First(b => b.Action == ActionType.Cycle).States[0].Label == "Quiet", "Clone deep-copies states");

// ---- Steam library files ----
var vdf = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"D:\\\\SteamLibrary\"\n\t}\n}";
var libs = SteamFiles.ParseLibraryFolders(vdf);
Check(libs.Count == 2 && libs[1] == @"D:\SteamLibrary", "libraryfolders.vdf parsed: " + string.Join(" | ", libs));
var acf = "\"AppState\"\n{\n\t\"appid\"\t\t\"1172470\"\n\t\"name\"\t\t\"Apex Legends\"\n\t\"installdir\"\t\t\"Apex Legends\"\n}";
var man = SteamFiles.ParseManifest(acf);
Check(man?.AppId == 1172470 && man?.Name == "Apex Legends" && man?.InstallDir == "Apex Legends", "appmanifest parsed");
Check(SteamFiles.IsTool(228980, "Steamworks Common Redistributables") && !SteamFiles.IsTool(1172470, "Apex Legends"), "Steam tools filtered out");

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

// v0.5 -> v0.6: the default "More" key on Main becomes the About tile
var v5 = new AppConfig(); v5.Normalize();
var mainP = v5.Pages.First(p => p.Name == "Main");
mainP.Buttons.RemoveAll(b => b.Row == 2 && b.Col == 5);
mainP.Buttons.Add(new ButtonConfig { Row = 2, Col = 5, Label = "More", Action = ActionType.PageNext });
File.WriteAllText(tmp, ConfigStore.Serialize(v5).Replace("\"Version\": 9", "\"Version\": 5"));
var m6 = ConfigStore.LoadFrom(tmp);
var at = m6.Pages.First(p => p.Name == "Main").Get(2, 5);
Check(m6.Version == 9 && at?.Widget == WidgetType.About && !m6.Pages.First(p => p.Name == "Main").Buttons.Any(b => b.Label == "More"), "v0.6 swaps the default More key for the About tile");
Check(new AppConfig { Pages = Defaults.CreatePages() }.Pages.First(p => p.Name == "Main").Get(2, 5)?.Widget == WidgetType.About, "fresh Main page ends with the About tile");
// v0.6.5: old OBS preview default (4 fps) is lifted to 15; a custom value is kept
var v6 = new AppConfig(); v6.Normalize();
var wp = v6.Pages.First();
wp.Buttons.Add(new ButtonConfig { Row = 0, Col = 0, Widget = WidgetType.ObsPreview, Props = new() { ["fps"] = "4" } });
wp.Buttons.Add(new ButtonConfig { Row = 1, Col = 0, Widget = WidgetType.ObsPreview, Props = new() { ["fps"] = "8" } });
File.WriteAllText(tmp, ConfigStore.Serialize(v6).Replace("\"Version\": 9", "\"Version\": 6"));
var m7 = ConfigStore.LoadFrom(tmp).Pages.First().Buttons.Where(b => b.Widget == WidgetType.ObsPreview).Select(b => b.Props["fps"]).ToList();
Check(m7.SequenceEqual(new[] { "15", "8" }), "v0.6.5 lifts OBS preview 4 fps default to 15, keeps custom values: " + string.Join(",", m7));

// v0.6.6: the default Scenes widget shows OBS's own scenes
var v7 = new AppConfig(); v7.Normalize();
v7.Pages.First(p => p.Name == "Scenes").Buttons.First(b => b.Widget == WidgetType.Scenes).Props["mode"] = "roles";
File.WriteAllText(tmp, ConfigStore.Serialize(v7).Replace("\"Version\": 9", "\"Version\": 7"));
var m8 = ConfigStore.LoadFrom(tmp);
Check(m8.Pages.First(p => p.Name == "Scenes").Buttons.First(b => b.Widget == WidgetType.Scenes).Props["mode"] == "all", "v0.6.6 switches the default Scenes widget to OBS's scene list");
Check(WidgetSchemas.Get(new ButtonConfig { Widget = WidgetType.Scenes }, "mode") == "all", "new Scenes widgets default to OBS's scene list");

// ---- automatic backups
var bdir = Path.Combine(Path.GetTempPath(), "td-backup-test-" + Guid.NewGuid().ToString("N"));
var oldFolder = ConfigStore.Folder; ConfigStore.Folder = bdir;
var bc = new AppConfig(); bc.Normalize();
ConfigStore.Save(bc); // first save: nothing to back up yet
Check(ConfigStore.ListBackups().Count == 0, "no backup before a config exists");
var t0 = new DateTime(2026, 12, 19, 12, 0, 0);
for (int k = 0; k < 14; k++) ConfigStore.BackupIfDue(t0.AddMinutes(11 * k));
ConfigStore.BackupIfDue(t0.AddMinutes(11 * 13 + 3)); // too soon after the last one: skipped
var bl = ConfigStore.ListBackups();
Check(bl.Count == ConfigStore.BackupsKept && bl[0].Time == t0.AddMinutes(11 * 13) && bl.All(b => b.Pages == 6), $"backups: one per 10 min, newest {ConfigStore.BackupsKept} kept ({bl.Count})");
Check(ConfigStore.LoadFrom(bl[^1].Path).Pages.Count == 6, "a backup can be restored");
ConfigStore.Folder = oldFolder;
try { Directory.Delete(bdir, true); } catch { }

// ---- night dimming schedule
Check(NightSchedule.IsNight(new DateTime(2026,1,1,23,30,0), 23, 7) && NightSchedule.IsNight(new DateTime(2026,1,1,3,0,0), 23, 7)
      && !NightSchedule.IsNight(new DateTime(2026,1,1,7,0,0), 23, 7) && !NightSchedule.IsNight(new DateTime(2026,1,1,12,0,0), 23, 7), "night schedule wraps midnight");
Check(NightSchedule.IsNight(new DateTime(2026,1,1,14,0,0), 13, 17) && !NightSchedule.IsNight(new DateTime(2026,1,1,17,0,0), 13, 17) && !NightSchedule.IsNight(DateTime.Now, 5, 5), "night schedule same-day range; from==to never");

// ---- Twitch chat parsing
var pm = TwitchIrc.Parse("@badge-info=;color=#FF4500;display-name=Cool\\sGuy;id=abc-123;mod=0 :coolguy!coolguy@coolguy.tmi.twitch.tv PRIVMSG #billy :hello there: friend");
Check(pm is { Kind: "msg", User: "coolguy", Color: "#FF4500", Id: "abc-123", Text: "hello there: friend" }, "chat PRIVMSG parsed: " + pm);
var me = TwitchIrc.Parse(":a!a@a.tmi.twitch.tv PRIVMSG #billy :\u0001ACTION waves\u0001");
Check(me?.Text == "waves" && me.Display == "a", "/me message unwrapped");
Check(TwitchIrc.Parse("@login=x;target-msg-id=abc-123 :tmi.twitch.tv CLEARMSG #billy :bad")?.Id == "abc-123", "CLEARMSG gives the deleted id");
Check(TwitchIrc.Parse("@ban-duration=600 :tmi.twitch.tv CLEARCHAT #billy :spammer")?.User == "spammer", "CLEARCHAT gives the user");
Check(TwitchIrc.Parse("PING :tmi.twitch.tv") == null && TwitchIrc.Parse(":tmi.twitch.tv 001 justinfan1 :Welcome") == null, "other lines ignored");

Console.WriteLine(fails == 0 ? "ALL PASSED" : $"{fails} FAILED");
return fails;
