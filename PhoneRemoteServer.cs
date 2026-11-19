using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace StrugglzMedia;

internal sealed class PhoneRemoteServer : IDisposable
{
    private TcpListener? listener;
    private CancellationTokenSource? cts;
    private int port;

    public Func<RemoteStateDto>? GetStateCallback { get; set; }
    public Action<string, string>? CommandCallback { get; set; }
    public Func<string, List<RemoteTrackDto>>? SearchTracksCallback { get; set; }

    public string RemoteUrl => $"http://{GetLocalLanIp()}:{port}/";

    public void Start()
    {
        try
        {
            listener = new TcpListener(IPAddress.Any, 0);
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
            cts = new CancellationTokenSource();
            _ = AcceptLoopAsync(cts.Token);
        }
        catch { }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        if (listener is null) return;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, leaveOpen: true);

                string? reqLine = await reader.ReadLineAsync(ct);
                if (string.IsNullOrEmpty(reqLine)) return;
                var parts = reqLine.Split(' ');
                if (parts.Length < 2) return;

                string rawUrl = parts[1];
                while (!string.IsNullOrEmpty(await reader.ReadLineAsync(ct))) { }

                if (rawUrl.StartsWith("/api/state", StringComparison.OrdinalIgnoreCase))
                {
                    var state = GetStateCallback?.Invoke() ?? new RemoteStateDto("Ready", "", "", "00:00 / 00:00", 75, false, false, "This PC");
                    string json = JsonSerializer.Serialize(state);
                    await SendResponseAsync(stream, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
                    return;
                }

                if (rawUrl.StartsWith("/api/tracks", StringComparison.OrdinalIgnoreCase))
                {
                    string q = GetQueryParam(rawUrl, "q");
                    var list = SearchTracksCallback?.Invoke(q) ?? new List<RemoteTrackDto>();
                    string json = JsonSerializer.Serialize(list);
                    await SendResponseAsync(stream, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
                    return;
                }

                if (rawUrl.StartsWith("/api/cmd", StringComparison.OrdinalIgnoreCase))
                {
                    string action = GetQueryParam(rawUrl, "a");
                    string val = GetQueryParam(rawUrl, "v");
                    CommandCallback?.Invoke(action, val);
                    var state = GetStateCallback?.Invoke() ?? new RemoteStateDto("Ready", "", "", "00:00 / 00:00", 75, false, false, "This PC");
                    string json = JsonSerializer.Serialize(state);
                    await SendResponseAsync(stream, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
                    return;
                }

                byte[] htmlBytes = Encoding.UTF8.GetBytes(BuildMobileHtml());
                await SendResponseAsync(stream, "text/html; charset=utf-8", htmlBytes);
            }
            catch { }
        }
    }

    private static string GetQueryParam(string rawUrl, string key)
    {
        int qIdx = rawUrl.IndexOf('?');
        if (qIdx < 0) return "";
        string query = rawUrl[(qIdx + 1)..];
        foreach (var pair in query.Split('&'))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length == 2 && string.Equals(kv[0], key, StringComparison.OrdinalIgnoreCase))
                return Uri.UnescapeDataString(kv[1]);
        }
        return "";
    }

    private static async Task SendResponseAsync(NetworkStream stream, string contentType, byte[] body)
    {
        string header =
            "HTTP/1.1 200 OK\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n\r\n";
        byte[] hBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(hBytes);
        await stream.WriteAsync(body);
    }

    public static string GetLocalLanIp()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            if (socket.LocalEndPoint is IPEndPoint ep)
                return ep.Address.ToString();
        }
        catch { }

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                        return ua.Address.ToString();
                }
            }
        }
        catch { }
        return "127.0.0.1";
    }

    private static string BuildMobileHtml() => """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8"/>
<meta name="viewport" content="width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no"/>
<title>Capsaicin — Couch Remote</title>
<style>
  :root { --bg:#0B1015; --panel:#121A22; --surface:#182430; --accent:#5CE1C6; --spice:#FF6B35; --text:#EAF1F6; --muted:#8EA2B2; }
  * { box-sizing:border-box; font-family:-apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; }
  body { margin:0; padding:16px; background:var(--bg); color:var(--text); }
  .header { display:flex; justify-content:space-between; align-items:center; margin-bottom:14px; }
  .brand { font-size:22px; font-weight:800; background:linear-gradient(90deg,#FFE066,#FF6B35,#E63946); -webkit-background-clip:text; -webkit-text-fill-color:transparent; }
  .zone { font-size:12px; padding:5px 10px; border-radius:99px; background:var(--surface); border:1px solid #355CE1C6; color:var(--accent); }
  .card { background:var(--panel); border:1px solid #26A6D8E8; border-radius:14px; padding:16px; margin-bottom:14px; box-shadow:0 8px 24px rgba(0,0,0,0.4); }
  .title { font-size:20px; font-weight:700; margin:0 0 4px 0; }
  .artist { font-size:14px; color:var(--muted); margin:0 0 10px 0; }
  .clock { font-family:monospace; font-size:13px; color:var(--accent); margin-bottom:14px; }
  .controls { display:flex; justify-content:center; align-items:center; gap:14px; margin:12px 0; }
  button { background:var(--surface); color:var(--text); border:1px solid #30A6D8E8; border-radius:10px; padding:10px 14px; font-size:15px; cursor:pointer; }
  button:active { opacity:0.7; }
  .play-btn { width:60px; height:60px; border-radius:30px; font-size:22px; background:radial-gradient(circle at 35% 30%, #FF7B47, #C8372D); border:2px solid #FFA07A; }
  .vol-row { display:flex; align-items:center; gap:10px; margin-top:10px; }
  input[type=range] { flex:1; accent-color:var(--spice); }
  input[type=search] { width:100%; padding:10px 12px; border-radius:8px; border:1px solid #30A6D8E8; background:var(--surface); color:var(--text); font-size:14px; margin-bottom:10px; }
  .track-list { max-height:340px; overflow-y:auto; }
  .track { padding:10px; border-bottom:1px solid #1C2B38; display:flex; justify-content:space-between; align-items:center; cursor:pointer; border-radius:7px; }
  .track:hover, .track:active { background:var(--surface); }
</style>
</head>
<body>
  <div class="header">
    <div class="brand">🌶 CAPSAICIN REMOTE</div>
    <div class="zone" id="zoneBadge">This PC</div>
  </div>
  <div class="card">
    <div class="title" id="songTitle">Ready</div>
    <div class="artist" id="songArtist">Choose a track below</div>
    <div class="clock" id="songClock">00:00 / 00:00</div>
    <div class="controls">
      <button onclick="cmd('like')">♥</button>
      <button onclick="cmd('prev')">⏮</button>
      <button class="play-btn" id="playBtn" onclick="cmd('playpause')">▶</button>
      <button onclick="cmd('next')">⏭</button>
      <button onclick="cmd('theme')">🎨</button>
    </div>
    <div class="vol-row">
      <span style="font-size:12px;color:var(--muted)">Vol</span>
      <input type="range" id="volSlider" min="0" max="100" value="75" onchange="cmd('vol', this.value)"/>
    </div>
  </div>
  <div class="card">
    <input type="search" id="searchBox" placeholder="Search your library from the couch..." oninput="loadTracks(this.value)"/>
    <div class="track-list" id="trackList"></div>
  </div>
<script>
  async function cmd(a, v='') {
    const r = await fetch(`/api/cmd?a=${encodeURIComponent(a)}&v=${encodeURIComponent(v)}`);
    updateUi(await r.json());
  }
  function updateUi(s) {
    document.getElementById('songTitle').textContent = s.Title || 'Ready';
    document.getElementById('songArtist').textContent = s.Artist || '';
    document.getElementById('songClock').textContent = s.Clock || '00:00 / 00:00';
    document.getElementById('playBtn').textContent = s.IsPlaying ? '⏸' : '▶';
    document.getElementById('zoneBadge').textContent = s.Zone || 'This PC';
    if (document.activeElement !== document.getElementById('volSlider')) {
      document.getElementById('volSlider').value = s.Volume;
    }
  }
  async function loadTracks(q='') {
    const r = await fetch(`/api/tracks?q=${encodeURIComponent(q)}`);
    const items = await r.json();
    const list = document.getElementById('trackList');
    list.innerHTML = items.map(t => `<div class="track" onclick="cmd('playindex', '${t.Index}')"><span>${t.Label}</span><span style="color:#8EA2B2;font-size:12px">${t.Artist}</span></div>`).join('');
  }
  setInterval(async () => {
    try { const r = await fetch('/api/state'); updateUi(await r.json()); } catch {}
  }, 1500);
  loadTracks('');
</script>
</body>
</html>
""";

    public void Dispose()
    {
        try { cts?.Cancel(); } catch { }
        try { listener?.Stop(); } catch { }
    }
}

public sealed record RemoteStateDto(
    string Title,
    string Artist,
    string Album,
    string Clock,
    int Volume,
    bool IsPlaying,
    bool IsLiked,
    string Zone);

public sealed record RemoteTrackDto(int Index, string Label, string Artist);
