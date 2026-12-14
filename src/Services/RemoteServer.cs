using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TouchDeck.Core;
using TouchDeck.UI;
using TouchDeck.UI.Widgets;

namespace TouchDeck.Services
{
    /// <summary>
    /// Phone remote: a tiny web server on your home network. Open http://&lt;pc-ip&gt;:8787 on your phone,
    /// enter the PIN, and you get your deck — keys are rendered by the real deck code, so they look identical.
    /// Uses a plain TcpListener (no admin rights / URL reservations needed). Windows asks once to allow it
    /// through the firewall.
    /// </summary>
    public sealed class RemoteServer
    {
        TcpListener? _listener;
        CancellationTokenSource? _cts;
        readonly ConcurrentDictionary<string, (int fails, DateTime until)> _lockout = new();
        readonly ConcurrentDictionary<string, byte[]> _pngCache = new();
        public bool Running => _listener != null;
        public string Status { get; private set; } = "Off";

        static AppConfig Cfg => AppHost.Config;

        public void Apply()
        {
            Stop();
            if (!Cfg.RemoteEnabled) { Status = "Off"; return; }
            try
            {
                _listener = new TcpListener(IPAddress.Any, Cfg.RemotePort);
                _listener.Start();
                _cts = new CancellationTokenSource();
                var ct = _cts.Token;
                _ = Task.Run(() => AcceptLoop(ct));
                Status = "Running";
            }
            catch (Exception ex)
            {
                _listener = null;
                Status = $"Couldn't start on port {Cfg.RemotePort}: {ex.Message}";
            }
        }

        public void Stop()
        {
            try { _cts?.Cancel(); } catch { }
            try { _listener?.Stop(); } catch { }
            _listener = null;
        }

        /// <summary>Addresses to type on the phone.</summary>
        public static List<string> Addresses()
        {
            var list = new List<string>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (var a in ni.GetIPProperties().UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254"))
                        list.Add($"http://{a.Address}:{AppHost.Config.RemotePort}");
            }
            return list;
        }

        async Task AcceptLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener != null)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(ct); }
                catch { break; }
                _ = Task.Run(() => Handle(client), ct);
            }
        }

        async Task Handle(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 5000;
                    var stream = client.GetStream();
                    var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
                    var requestLine = await reader.ReadLineAsync();
                    if (string.IsNullOrEmpty(requestLine)) return;
                    string? line;
                    while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync())) { } // ignore headers
                    var parts = requestLine.Split(' ');
                    if (parts.Length < 2) return;
                    string method = parts[0], target = parts[1];
                    int q = target.IndexOf('?');
                    string path = q < 0 ? target : target[..q];
                    var query = ParseQuery(q < 0 ? "" : target[(q + 1)..]);
                    string ip = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";

                    if (path == "/" || path == "/index.html") { await Send(stream, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Page)); return; }
                    if (path == "/favicon.ico") { await Send(stream, 404, "text/plain", Array.Empty<byte>()); return; }

                    if (!CheckPin(ip, query.GetValueOrDefault("pin", "")))
                    {
                        await Send(stream, 401, "application/json", Encoding.UTF8.GetBytes("{\"error\":\"pin\"}"));
                        return;
                    }
                    switch (path)
                    {
                        case "/api/state":
                            await Send(stream, 200, "application/json", Encoding.UTF8.GetBytes(await OnUi(() => StateJson(Int(query, "page")))));
                            break;
                        case "/api/tile":
                            var png = await OnUi(() => RenderTile(Int(query, "page"), Int(query, "row"), Int(query, "col")));
                            await Send(stream, png == null ? 404 : 200, "image/png", png ?? Array.Empty<byte>(), cache: true);
                            break;
                        case "/api/press" when method == "POST":
                            await OnUi(() => { Press(Int(query, "page"), Int(query, "row"), Int(query, "col")); return true; });
                            await Send(stream, 200, "application/json", Encoding.UTF8.GetBytes("{\"ok\":true}"));
                            break;
                        default:
                            await Send(stream, 404, "text/plain", Encoding.UTF8.GetBytes("not found"));
                            break;
                    }
                }
                catch (Exception ex) { AppHost.Log(ex); }
            }
        }

        bool CheckPin(string ip, string pin)
        {
            if (_lockout.TryGetValue(ip, out var l) && l.fails >= 5 && DateTime.Now < l.until) return false;
            if (pin == Cfg.RemotePin) { _lockout.TryRemove(ip, out _); return true; }
            var fails = (_lockout.TryGetValue(ip, out var f) ? f.fails : 0) + 1;
            _lockout[ip] = (fails, DateTime.Now.AddMinutes(1)); // 5 wrong PINs = locked out for a minute
            return false;
        }

        static Task<T> OnUi<T>(Func<T> f) => Application.Current.Dispatcher.InvokeAsync(f).Task;

        static int Int(Dictionary<string, string> q, string k) => int.TryParse(q.GetValueOrDefault(k), out var v) ? v : 0;

        static Dictionary<string, string> ParseQuery(string qs) =>
            qs.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
              .GroupBy(p => Uri.UnescapeDataString(p[0])).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First().ElementAtOrDefault(1) ?? ""));

        static async Task Send(NetworkStream s, int code, string type, byte[] body, bool cache = false)
        {
            var head = $"HTTP/1.1 {code} {(code == 200 ? "OK" : code == 401 ? "Unauthorized" : "Not Found")}\r\n" +
                       $"Content-Type: {type}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n" +
                       (cache ? "Cache-Control: max-age=60\r\n" : "Cache-Control: no-store\r\n") + "\r\n";
            await s.WriteAsync(Encoding.ASCII.GetBytes(head));
            await s.WriteAsync(body);
        }

        // ------------------------------------------------------------------ deck data
        /// <summary>Live tiles change their picture; give them a version that changes so the phone reloads them.</summary>
        static string Version(ButtonConfig b)
        {
            var baseV = JsonSerializer.Serialize(b).GetHashCode().ToString("x");
            bool live = b.IsWidget || b.Tile != TileKind.Normal || b.Action is ActionType.ObsScene or ActionType.ObsToggleStream or ActionType.ObsToggleRecord
                        or ActionType.ObsToggleMute or ActionType.MicMute or ActionType.SceneRole or ActionType.SceneSet or ActionType.ObsToggleReplay;
            return live ? baseV + "-" + (DateTime.Now.Ticks / (TimeSpan.TicksPerSecond * 2)) : baseV;
        }

        static string StateJson(int page)
        {
            var cfg = Cfg;
            page = Math.Clamp(page, 0, cfg.Pages.Count - 1);
            var p = cfg.Pages[page];
            var tiles = new List<object>();
            var covered = new bool[cfg.Rows, cfg.Cols];
            foreach (var b in p.Buttons.Where(b => b.Row < cfg.Rows && b.Col < cfg.Cols).OrderByDescending(b => b.RowSpan * b.ColSpan))
            {
                int rs = Math.Min(b.RowSpan, cfg.Rows - b.Row), cs = Math.Min(b.ColSpan, cfg.Cols - b.Col);
                bool clash = false;
                for (int r = b.Row; r < b.Row + rs; r++) for (int c = b.Col; c < b.Col + cs; c++) clash |= covered[r, c];
                if (clash) continue;
                for (int r = b.Row; r < b.Row + rs; r++) for (int c = b.Col; c < b.Col + cs; c++) covered[r, c] = true;
                tiles.Add(new { row = b.Row, col = b.Col, rs, cs, v = Version(b), key = !b.IsWidget });
            }
            return JsonSerializer.Serialize(new
            {
                rows = cfg.Rows, cols = cfg.Cols, page,
                pages = cfg.Pages.Select(x => new { name = x.Name, folder = x.IsFolder }),
                accent = cfg.Accent,
                tiles,
            });
        }

        byte[]? RenderTile(int page, int row, int col)
        {
            var cfg = Cfg;
            if (page < 0 || page >= cfg.Pages.Count) return null;
            var b = cfg.Pages[page].Get(row, col);
            if (b == null) return null;
            string key = $"{page}|{row}|{col}|{Version(b)}";
            if (_pngCache.TryGetValue(key, out var cached)) return cached;
            if (_pngCache.Count > 300) _pngCache.Clear();

            const double cell = 220;
            var tile = TileFactory.Create(b, row, col);
            tile.Apply(b, cfg);
            var live = new LiveContext { Stats = AppHost.Stats.Current, Media = AppHost.Media.Current, Obs = AppHost.Obs, Fps = AppHost.Fps, Now = DateTime.Now };
            try { tile.UpdateLive(live); } catch { }
            double w = cell * Math.Max(1, b.ColSpan), h = cell * Math.Max(1, b.RowSpan);
            var host = new System.Windows.Controls.Border { Width = w, Height = h, Background = Theme.Brush(Theme.Bg), Child = tile };
            host.Measure(new Size(w, h));
            host.Arrange(new Rect(0, 0, w, h));
            host.UpdateLayout();
            try { tile.UpdateLive(live); host.UpdateLayout(); } catch { } // second pass: sizes are known now
            var rtb = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(host);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var ms = new MemoryStream();
            enc.Save(ms);
            var bytes = ms.ToArray();
            _pngCache[key] = bytes;
            return bytes;
        }

        static void Press(int page, int row, int col)
        {
            var cfg = Cfg;
            if (page < 0 || page >= cfg.Pages.Count) return;
            var b = cfg.Pages[page].Get(row, col);
            if (b == null) return;
            if (b.IsWidget)
            {
                // widgets on the phone: a tap does the widget's main thing
                if (b.Widget == WidgetType.NowPlaying) _ = AppHost.Media.TogglePlayPauseAsync();
                else if (b.Widget == WidgetType.MicMeter) AppHost.Audio.MicMuted = !AppHost.Audio.MicMuted;
                return;
            }
            if (AppHost.PressItem(b)) AppHost.Deck?.Rebuild();
        }

        // ------------------------------------------------------------------ the phone page
        const string Page = """
<!doctype html><html><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no">
<meta name="theme-color" content="#0b0c12"><title>TouchDeck</title>
<style>
*{box-sizing:border-box;-webkit-tap-highlight-color:transparent;user-select:none}
body{margin:0;background:#0b0c12;color:#e9eaf2;font-family:system-ui,Segoe UI,sans-serif;height:100vh;display:flex;flex-direction:column}
header{display:flex;align-items:center;gap:8px;padding:8px 10px}
header select{flex:1;background:#1f2230;color:#e9eaf2;border:1px solid #33374a;border-radius:8px;padding:8px;font-size:16px}
header button{background:#1f2230;color:#e9eaf2;border:1px solid #33374a;border-radius:8px;padding:8px 14px;font-size:18px}
#grid{flex:1;display:grid;gap:0;padding:4px;touch-action:pan-y}
.t{position:relative;overflow:hidden}
.t img{width:100%;height:100%;object-fit:contain;display:block;transition:transform .08s}
.t.down img{transform:scale(.92)}
.e{margin:6%;border-radius:12%;background:rgba(255,255,255,.04)}
#login{position:fixed;inset:0;display:none;flex-direction:column;align-items:center;justify-content:center;gap:14px;background:#0b0c12}
#login input{font-size:28px;letter-spacing:6px;text-align:center;width:220px;padding:10px;border-radius:12px;border:1px solid #33374a;background:#1f2230;color:#fff}
#login button{font-size:18px;padding:10px 30px;border-radius:10px;border:0;background:#7c5cff;color:#fff}
#msg{opacity:.6;font-size:14px}
</style></head><body>
<header><button id="prev">‹</button><select id="pages"></select><button id="next">›</button></header>
<div id="grid"></div>
<div id="login"><div style="font-size:22px;font-weight:700">TouchDeck</div><div id="msg">Enter the PIN shown in TouchDeck → Settings → Phone remote</div>
<input id="pin" inputmode="numeric" maxlength="8"><button id="go">Connect</button></div>
<script>
let pin=localStorage.getItem('td_pin')||'',page=+(localStorage.getItem('td_page')||0),state=null,timer=null;
const $=id=>document.getElementById(id);
function showLogin(m){$('login').style.display='flex';if(m)$('msg').textContent=m;}
$('go').onclick=()=>{pin=$('pin').value.trim();localStorage.setItem('td_pin',pin);$('login').style.display='none';load();};
async function load(){
  try{
    const r=await fetch(`/api/state?pin=${encodeURIComponent(pin)}&page=${page}`,{cache:'no-store'});
    if(r.status==401){showLogin(pin?'Wrong PIN (or too many tries — wait a minute)':null);return;}
    state=await r.json();render();
  }catch(e){}
}
function render(){
  const sel=$('pages');
  if(sel.options.length!==state.pages.length){sel.innerHTML='';state.pages.forEach((p,i)=>{const o=document.createElement('option');o.value=i;o.textContent=(p.folder?'📁 ':'')+p.name;sel.appendChild(o);});}
  sel.value=state.page;page=state.page;
  const g=$('grid');
  const aspect=state.cols/state.rows, W=g.clientWidth, H=g.clientHeight;
  let cw=(W-10)/state.cols, ch=(H-10)/state.rows, c=Math.floor(Math.min(cw,ch));
  g.style.gridTemplateColumns=`repeat(${state.cols},${c}px)`;g.style.gridTemplateRows=`repeat(${state.rows},${c}px)`;
  g.style.justifyContent='center';g.style.alignContent='center';
  const want=new Map(state.tiles.map(t=>[`${t.row}_${t.col}`,t]));
  [...g.children].forEach(el=>{if(el.classList.contains('e'))return;const t=want.get(el.dataset.k);if(!t||el.dataset.span!==`${t.rs}x${t.cs}`)el.remove();});
  const have=new Set([...g.children].map(el=>el.dataset.k));
  // empty cells
  const covered=new Set();state.tiles.forEach(t=>{for(let r=t.row;r<t.row+t.rs;r++)for(let q=t.col;q<t.col+t.cs;q++)covered.add(`${r}_${q}`);});
  for(let r=0;r<state.rows;r++)for(let q=0;q<state.cols;q++){const k=`e${r}_${q}`;if(!covered.has(`${r}_${q}`)&&!have.has(k)){const d=document.createElement('div');d.className='e';d.dataset.k=k;d.style.gridRow=r+1;d.style.gridColumn=q+1;g.appendChild(d);}}
  [...g.children].forEach(el=>{if(el.classList.contains('e')){const [r,q]=el.dataset.k.slice(1).split('_').map(Number);if(covered.has(`${r}_${q}`))el.remove();}});
  state.tiles.forEach(t=>{
    const k=`${t.row}_${t.col}`;let el=[...g.children].find(e=>e.dataset.k===k);
    if(!el){el=document.createElement('div');el.className='t';el.dataset.k=k;el.dataset.span=`${t.rs}x${t.cs}`;
      el.style.gridRow=`${t.row+1}/span ${t.rs}`;el.style.gridColumn=`${t.col+1}/span ${t.cs}`;
      const img=document.createElement('img');el.appendChild(img);g.appendChild(el);
      el.onpointerdown=()=>el.classList.add('down');
      el.onpointerup=el.onpointerleave=()=>el.classList.remove('down');
      el.onclick=async()=>{if(navigator.vibrate)navigator.vibrate(15);await fetch(`/api/press?pin=${encodeURIComponent(pin)}&page=${page}&row=${t.row}&col=${t.col}`,{method:'POST'});setTimeout(load,150);};}
    const img=el.firstChild, src=`/api/tile?pin=${encodeURIComponent(pin)}&page=${page}&row=${t.row}&col=${t.col}&v=${t.v}`;
    if(img.dataset.src!==src){const n=new Image();n.onload=()=>{img.src=src;img.dataset.src=src;};n.src=src;}
  });
}
function go(p){page=p;localStorage.setItem('td_page',page);$('grid').innerHTML='';load();}
$('pages').onchange=e=>go(+e.target.value);
$('prev').onclick=()=>go(Math.max(0,page-1));
$('next').onclick=()=>go(Math.min((state?.pages.length||1)-1,page+1));
let sx=null;$('grid').addEventListener('touchstart',e=>sx=e.touches[0].clientX);
$('grid').addEventListener('touchend',e=>{if(sx===null)return;const dx=e.changedTouches[0].clientX-sx;sx=null;if(Math.abs(dx)>80)go(dx<0?Math.min((state?.pages.length||1)-1,page+1):Math.max(0,page-1));});
window.onresize=()=>state&&render();
if(!pin)showLogin();else load();
setInterval(load,1500);
</script></body></html>
""";
    }
}
