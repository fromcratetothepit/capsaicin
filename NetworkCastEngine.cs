using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace Capsaicin;

public sealed record NetworkRenderer(
    string Id,
    string FriendlyName,
    string ModelName,
    string HostIp,
    string AvTransportUrl,
    string? RenderingControlUrl)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(ModelName) || FriendlyName.Contains(ModelName, StringComparison.OrdinalIgnoreCase)
        ? $"📡 {FriendlyName} ({HostIp})"
        : $"📡 {FriendlyName} · {ModelName} ({HostIp})";
}

internal sealed class NetworkCastEngine : IDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    // WiiM/LinkPlay renderers fetch and probe the media URL before answering SetAVTransportURI,
    // so control (SOAP) calls get a longer timeout than discovery.
    private static readonly HttpClient SoapHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    private int mediaRequestCount;

    /// <summary>Why the last cast failed, in plain words (empty when it succeeded).</summary>
    public string LastCastError { get; private set; } = "";

    private TcpListener? mediaServer;
    private CancellationTokenSource? serverCts;
    private int serverPort;
    private string? currentFilePath;
    private string currentMimeType = "audio/flac";
    private byte[]? currentCoverBytes;
    private readonly object fileLock = new();

    public NetworkRenderer? ActiveRenderer { get; set; }
    public bool IsCasting => ActiveRenderer is not null;

    public NetworkCastEngine()
    {
        StartMediaServer();
    }

    private void StartMediaServer()
    {
        try
        {
            mediaServer = new TcpListener(IPAddress.Any, 0);
            mediaServer.Start();
            serverPort = ((IPEndPoint)mediaServer.LocalEndpoint).Port;
            serverCts = new CancellationTokenSource();
            _ = AcceptLoopAsync(serverCts.Token);
        }
        catch { }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        if (mediaServer is null) return;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await mediaServer.AcceptTcpClientAsync(ct);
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
                using var netStream = client.GetStream();
                using var reader = new StreamReader(netStream, Encoding.ASCII, false, 1024, leaveOpen: true);

                string? requestLine = await reader.ReadLineAsync(ct);
                if (string.IsNullOrEmpty(requestLine)) return;

                var parts = requestLine.Split(' ');
                if (parts.Length < 2) return;
                string method = parts[0].ToUpperInvariant();
                string path = parts[1];

                long rangeStart = 0;
                long rangeEnd = -1;
                bool hasRange = false;

                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(ct)))
                {
                    if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                    {
                        var rVal = line["Range:".Length..].Trim();
                        if (rVal.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                        {
                            var rangeSpec = rVal["bytes=".Length..].Split('-');
                            if (long.TryParse(rangeSpec[0], out long rs))
                            {
                                rangeStart = rs;
                                hasRange = true;
                            }
                            if (rangeSpec.Length > 1 && long.TryParse(rangeSpec[1], out long re))
                            {
                                rangeEnd = re;
                            }
                        }
                    }
                }

                if (path.StartsWith("/cover.jpg", StringComparison.OrdinalIgnoreCase))
                {
                    byte[]? art;
                    lock (fileLock) art = currentCoverBytes;
                    if (art is null || art.Length == 0)
                    {
                        await WriteHeaderAsync(netStream, "404 Not Found", "text/plain", 0, false, 0, 0, 0);
                        return;
                    }
                    await WriteHeaderAsync(netStream, "200 OK", "image/jpeg", art.Length, false, 0, art.Length - 1, art.Length);
                    if (method != "HEAD")
                        await netStream.WriteAsync(art, ct);
                    return;
                }

                Interlocked.Increment(ref mediaRequestCount);

                string? filePath;
                string mime;
                lock (fileLock)
                {
                    filePath = currentFilePath;
                    mime = currentMimeType;
                }

                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                {
                    await WriteHeaderAsync(netStream, "404 Not Found", "text/plain", 0, false, 0, 0, 0);
                    return;
                }

                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                long totalLength = fs.Length;
                if (rangeEnd < 0 || rangeEnd >= totalLength)
                    rangeEnd = totalLength - 1;
                if (rangeStart >= totalLength)
                    rangeStart = 0;

                long contentLength = rangeEnd - rangeStart + 1;
                string status = hasRange ? "206 Partial Content" : "200 OK";

                await WriteHeaderAsync(netStream, status, mime, contentLength, hasRange, rangeStart, rangeEnd, totalLength);

                if (method != "HEAD")
                {
                    fs.Seek(rangeStart, SeekOrigin.Begin);
                    byte[] buffer = new byte[64 * 1024];
                    long remaining = contentLength;
                    while (remaining > 0 && !ct.IsCancellationRequested)
                    {
                        int toRead = (int)Math.Min(buffer.Length, remaining);
                        int read = await fs.ReadAsync(buffer.AsMemory(0, toRead), ct);
                        if (read <= 0) break;
                        await netStream.WriteAsync(buffer.AsMemory(0, read), ct);
                        remaining -= read;
                    }
                }
            }
            catch { }
        }
    }

    private static async Task WriteHeaderAsync(
        NetworkStream stream,
        string status,
        string contentType,
        long contentLength,
        bool isPartial,
        long start,
        long end,
        long total)
    {
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {status}\r\n");
        sb.Append($"Content-Type: {contentType}\r\n");
        sb.Append($"Content-Length: {contentLength}\r\n");
        sb.Append("Accept-Ranges: bytes\r\n");
        sb.Append("transferMode.dlna.org: Streaming\r\n");
        sb.Append("contentFeatures.dlna.org: DLNA.ORG_OP=01;DLNA.ORG_FLAGS=01700000000000000000000000000000\r\n");
        if (isPartial)
            sb.Append($"Content-Range: bytes {start}-{end}/{total}\r\n");
        sb.Append("Connection: close\r\n\r\n");
        byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(headerBytes);
    }

    public static async Task<List<NetworkRenderer>> DiscoverRenderersAsync(string? manualIpHint = null)
    {
        var locations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Send SSDP M-SEARCH across all active IPv4 LAN interfaces
        var localIps = GetLocalIPv4Addresses();
        var searchTargets = new[]
        {
            "urn:schemas-upnp-org:device:MediaRenderer:1",
            "urn:schemas-upnp-org:service:AVTransport:1"
        };

        var tasks = localIps.Select(ip => SearchFromInterfaceAsync(ip, searchTargets)).ToList();
        var results = await Task.WhenAll(tasks);
        foreach (var set in results)
        foreach (var loc in set)
            locations.Add(loc);

        // 2. If user typed a manual IP (e.g. WiiM Ultra IP), probe common UPnP description ports
        if (!string.IsNullOrWhiteSpace(manualIpHint))
        {
            string cleanIp = manualIpHint.Trim();
            int[] commonPorts = [49152, 49153, 49154, 1400, 8080, 8200, 50001];
            string[] commonPaths = ["/description.xml", "/xml/device_description.xml", "/ rootDesc.xml", "/dmr.xml"];
            foreach (int p in commonPorts)
            foreach (var path in commonPaths)
                locations.Add($"http://{cleanIp}:{p}{path.Trim()}");
        }

        var renderers = new List<NetworkRenderer>();
        var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var parseTasks = locations.Select(TryParseRendererDescriptionAsync).ToList();
        var parsedList = await Task.WhenAll(parseTasks);
        foreach (var r in parsedList)
        {
            if (r is not null && seenUrls.Add(r.AvTransportUrl))
                renderers.Add(r);
        }

        return renderers
            .OrderByDescending(r => r.FriendlyName.Contains("WiiM", StringComparison.OrdinalIgnoreCase))
            .ThenBy(r => r.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static async Task<HashSet<string>> SearchFromInterfaceAsync(IPAddress localIp, string[] targets)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var udp = new UdpClient(new IPEndPoint(localIp, 0));
            udp.Client.ReceiveTimeout = 2200;
            var multicastEp = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);

            foreach (var st in targets)
            {
                string req =
                    "M-SEARCH * HTTP/1.1\r\n" +
                    "HOST: 239.255.255.250:1900\r\n" +
                    "MAN: \"ssdp:discover\"\r\n" +
                    "MX: 2\r\n" +
                    $"ST: {st}\r\n\r\n";
                byte[] data = Encoding.ASCII.GetBytes(req);
                await udp.SendAsync(data, data.Length, multicastEp);
            }

            var stopAt = DateTime.UtcNow.AddMilliseconds(2300);
            while (DateTime.UtcNow < stopAt)
            {
                var waitMs = (int)Math.Max(50, (stopAt - DateTime.UtcNow).TotalMilliseconds);
                var receiveTask = udp.ReceiveAsync();
                var completed = await Task.WhenAny(receiveTask, Task.Delay(waitMs));
                if (completed != receiveTask) break;

                var packet = await receiveTask;
                string text = Encoding.UTF8.GetString(packet.Buffer);
                foreach (var rawLine in text.Split("\r\n"))
                {
                    if (rawLine.StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase))
                    {
                        string loc = rawLine["LOCATION:".Length..].Trim();
                        if (!string.IsNullOrEmpty(loc)) found.Add(loc);
                    }
                }
            }
        }
        catch { }
        return found;
    }

    private static async Task<NetworkRenderer?> TryParseRendererDescriptionAsync(string locationUrl)
    {
        try
        {
            if (!Uri.TryCreate(locationUrl, UriKind.Absolute, out var baseUri)) return null;
            using var resp = await Http.GetAsync(baseUri);
            if (!resp.IsSuccessStatusCode) return null;

            string xml = await resp.Content.ReadAsStringAsync();
            var doc = XDocument.Parse(xml);
            XNamespace ns = "urn:schemas-upnp-org:device-1-0";

            foreach (var device in doc.Descendants(ns + "device"))
            {
                string friendlyName = device.Element(ns + "friendlyName")?.Value ?? "";
                string modelName = device.Element(ns + "modelName")?.Value ?? "";
                string udn = device.Element(ns + "UDN")?.Value ?? locationUrl;

                string? avControl = null;
                string? rcControl = null;

                foreach (var svc in device.Descendants(ns + "service"))
                {
                    string svcType = svc.Element(ns + "serviceType")?.Value ?? "";
                    string ctrlUrl = svc.Element(ns + "controlURL")?.Value ?? "";
                    if (string.IsNullOrEmpty(ctrlUrl)) continue;

                    string fullCtrl = new Uri(baseUri, ctrlUrl).ToString();
                    if (svcType.Contains("AVTransport", StringComparison.OrdinalIgnoreCase))
                        avControl = fullCtrl;
                    else if (svcType.Contains("RenderingControl", StringComparison.OrdinalIgnoreCase))
                        rcControl = fullCtrl;
                }

                if (!string.IsNullOrEmpty(avControl))
                {
                    return new NetworkRenderer(
                        udn,
                        string.IsNullOrWhiteSpace(friendlyName) ? baseUri.Host : friendlyName,
                        modelName,
                        baseUri.Host,
                        avControl,
                        rcControl);
                }
            }
        }
        catch { }
        return null;
    }

    public async Task<bool> CastMediaAsync(
        string filePath,
        string title,
        string artist,
        string album,
        byte[]? coverJpegBytes)
    {
        if (ActiveRenderer is not { } renderer) return false;

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        string mime = ext switch
        {
            ".flac" => "audio/flac",
            ".mp3" => "audio/mpeg",
            ".wav" => "audio/wav",
            ".m4a" or ".aac" => "audio/mp4",
            ".ogg" => "audio/ogg",
            ".mp4" => "video/mp4",
            _ => "audio/flac"
        };

        lock (fileLock)
        {
            currentFilePath = filePath;
            currentMimeType = mime;
            currentCoverBytes = coverJpegBytes;
        }

        string localIp = GetBestLocalIpForTarget(renderer.HostIp);
        string mediaUrl = $"http://{localIp}:{serverPort}/track/{Guid.NewGuid():N}{ext}";
        string coverUrl = $"http://{localIp}:{serverPort}/cover.jpg";

        string didl = BuildDidlMetadata(mediaUrl, coverUrl, mime, title, artist, album, coverJpegBytes is not null);
        string escapedDidl = SecurityElement.Escape(didl);
        string escapedUrl = SecurityElement.Escape(mediaUrl);

        int requestsBefore = Volatile.Read(ref mediaRequestCount);
        bool ok = await SetUriAndPlayAsync(renderer, escapedUrl, escapedDidl);
        if (!ok && Volatile.Read(ref mediaRequestCount) == requestsBefore)
        {
            LastCastError = $"{renderer.FriendlyName} never connected to this PC to fetch the song " +
                            $"(port {serverPort}). Windows Firewall is most likely blocking Capsaicin. ({LastCastError})";
        }
        return ok;
    }

    /// <summary>Stop → SetAVTransportURI → Play, retrying once, because renderers often refuse
    /// commands for a moment while they switch away from what they were playing (e.g. radio).</summary>
    private async Task<bool> SetUriAndPlayAsync(NetworkRenderer renderer, string escapedUrl, string escapedDidl)
    {
        LastCastError = "";
        await SendSoapAsync(renderer.AvTransportUrl, "AVTransport", "Stop", "<InstanceID>0</InstanceID>");
        await Task.Delay(300);

        string setBody = $"<InstanceID>0</InstanceID><CurrentURI>{escapedUrl}</CurrentURI><CurrentURIMetaData>{escapedDidl}</CurrentURIMetaData>";
        bool setOk = await SendSoapAsync(renderer.AvTransportUrl, "AVTransport", "SetAVTransportURI", setBody);
        if (!setOk)
        {
            await Task.Delay(800);
            setOk = await SendSoapAsync(renderer.AvTransportUrl, "AVTransport", "SetAVTransportURI", setBody);
        }
        if (!setOk)
        {
            LastCastError = "Load failed: " + LastCastError;
            return false;
        }

        const string playBody = "<InstanceID>0</InstanceID><Speed>1</Speed>";
        if (await SendSoapAsync(renderer.AvTransportUrl, "AVTransport", "Play", playBody)) return true;
        await Task.Delay(800);
        if (await SendSoapAsync(renderer.AvTransportUrl, "AVTransport", "Play", playBody)) return true;

        LastCastError = "Play failed: " + LastCastError;
        return false;
    }

    /// <summary>
    /// Casts an internet radio / HTTP stream by handing its URL straight to the renderer.
    /// The WiiM (or other UPnP stereo) pulls the stream from the station itself, so the PC
    /// doesn't relay audio. The local media server only serves files, which is why radio
    /// must not go through <see cref="CastMediaAsync"/>.
    /// </summary>
    public async Task<bool> CastStreamUrlAsync(string streamUrl, string stationName, string? logoUrl = null)
    {
        if (ActiveRenderer is not { } renderer) return false;

        string mime = GuessStreamMime(streamUrl);
        lock (fileLock)
        {
            currentFilePath = null;
            currentCoverBytes = null;
        }

        string safeTitle = SecurityElement.Escape(string.IsNullOrWhiteSpace(stationName) ? "Internet Radio" : stationName);
        string artTag = string.IsNullOrWhiteSpace(logoUrl)
            ? ""
            : $"<upnp:albumArtURI>{SecurityElement.Escape(logoUrl)}</upnp:albumArtURI>";
        string didl =
            "<DIDL-Lite xmlns=\"urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:upnp=\"urn:schemas-upnp-org:metadata-1-0/upnp/\">" +
            "<item id=\"0\" parentID=\"-1\" restricted=\"1\">" +
            $"<dc:title>{safeTitle}</dc:title>" +
            $"<upnp:artist>{safeTitle}</upnp:artist>" +
            artTag +
            "<upnp:class>object.item.audioItem.audioBroadcast</upnp:class>" +
            $"<res protocolInfo=\"http-get:*:{mime}:*\">{SecurityElement.Escape(streamUrl)}</res>" +
            "</item></DIDL-Lite>";

        return await SetUriAndPlayAsync(renderer, SecurityElement.Escape(streamUrl), SecurityElement.Escape(didl));
    }

    /// <summary>Best guess at a radio stream's format from its URL (e.g. "metal-128-mp3", "nightride.mp3", "/flac").</summary>
    public static string GuessStreamMime(string url)
    {
        string u = url.ToLowerInvariant();
        if (u.Contains("flac")) return "audio/flac";
        if (u.Contains("aac") || u.Contains(".m4a")) return "audio/aac";
        if (u.Contains("ogg") || u.Contains("opus")) return "audio/ogg";
        return "audio/mpeg";
    }

    public static string DescribeStreamFormat(string url) => GuessStreamMime(url) switch
    {
        "audio/flac" => "FLAC (lossless)",
        "audio/aac" => "AAC (compressed)",
        "audio/ogg" => "Ogg/Opus (compressed)",
        _ => "MP3 (compressed)"
    };

    public async Task PauseAsync()
    {
        if (ActiveRenderer is { } r)
            await SendSoapAsync(r.AvTransportUrl, "AVTransport", "Pause", "<InstanceID>0</InstanceID>");
    }

    public async Task ResumeAsync()
    {
        if (ActiveRenderer is { } r)
            await SendSoapAsync(r.AvTransportUrl, "AVTransport", "Play", "<InstanceID>0</InstanceID><Speed>1</Speed>");
    }

    public async Task StopAsync()
    {
        if (ActiveRenderer is { } r)
            await SendSoapAsync(r.AvTransportUrl, "AVTransport", "Stop", "<InstanceID>0</InstanceID>");
    }

    public async Task SeekAsync(TimeSpan target)
    {
        if (ActiveRenderer is { } r)
        {
            string relTime = $"{(int)target.TotalHours:00}:{target.Minutes:00}:{target.Seconds:00}";
            await SendSoapAsync(
                r.AvTransportUrl,
                "AVTransport",
                "Seek",
                $"<InstanceID>0</InstanceID><Unit>REL_TIME</Unit><Target>{relTime}</Target>");
        }
    }

    public async Task SetVolumeAsync(int volume0To100)
    {
        if (ActiveRenderer?.RenderingControlUrl is { } rcUrl)
        {
            int vol = Math.Clamp(volume0To100, 0, 100);
            await SendSoapAsync(
                rcUrl,
                "RenderingControl",
                "SetVolume",
                $"<InstanceID>0</InstanceID><Channel>Master</Channel><DesiredVolume>{vol}</DesiredVolume>");
        }
    }

    public async Task<(TimeSpan Position, TimeSpan Duration)?> GetPositionAsync()
    {
        if (ActiveRenderer is not { } r) return null;
        try
        {
            string? respXml = await SendSoapWithResponseAsync(
                r.AvTransportUrl,
                "AVTransport",
                "GetPositionInfo",
                "<InstanceID>0</InstanceID>");
            if (string.IsNullOrEmpty(respXml)) return null;

            var doc = XDocument.Parse(respXml);
            string relTime = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "RelTime")?.Value ?? "";
            string trackDur = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "TrackDuration")?.Value ?? "";

            TimeSpan.TryParse(relTime, out var pos);
            TimeSpan.TryParse(trackDur, out var dur);
            return (pos, dur);
        }
        catch
        {
            return null;
        }
    }

    private static string BuildDidlMetadata(string mediaUrl, string coverUrl, string mime, string title, string artist, string album, bool hasCover)
    {
        string safeTitle = SecurityElement.Escape(string.IsNullOrWhiteSpace(title) ? "Track" : title);
        string safeArtist = SecurityElement.Escape(string.IsNullOrWhiteSpace(artist) ? "Unknown Artist" : artist);
        string safeAlbum = SecurityElement.Escape(string.IsNullOrWhiteSpace(album) ? "Capsaicin" : album);
        string safeMediaUrl = SecurityElement.Escape(mediaUrl);
        string artTag = hasCover ? $"<upnp:albumArtURI>{SecurityElement.Escape(coverUrl)}</upnp:albumArtURI>" : "";

        return $"<DIDL-Lite xmlns=\"urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:upnp=\"urn:schemas-upnp-org:metadata-1-0/upnp/\">" +
               $"<item id=\"0\" parentID=\"-1\" restricted=\"1\">" +
               $"<dc:title>{safeTitle}</dc:title>" +
               $"<upnp:artist>{safeArtist}</upnp:artist>" +
               $"<upnp:album>{safeAlbum}</upnp:album>" +
               artTag +
               $"<upnp:class>object.item.audioItem.musicTrack</upnp:class>" +
               $"<res protocolInfo=\"http-get:*:{mime}:*\">{safeMediaUrl}</res>" +
               $"</item></DIDL-Lite>";
    }

    private async Task<bool> SendSoapAsync(string url, string serviceType, string action, string innerBody)
    {
        string? res = await SendSoapWithResponseAsync(url, serviceType, action, innerBody);
        return res is not null;
    }

    private async Task<string?> SendSoapWithResponseAsync(string url, string serviceType, string action, string innerBody)
    {
        try
        {
            string fullService = $"urn:schemas-upnp-org:service:{serviceType}:1";
            string envelope =
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">" +
                "<s:Body>" +
                $"<u:{action} xmlns:u=\"{fullService}\">{innerBody}</u:{action}>" +
                "</s:Body></s:Envelope>";

            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Add("SOAPAction", $"\"{fullService}#{action}\"");
            req.Content = new StringContent(envelope, Encoding.UTF8, "text/xml");

            using var resp = await SoapHttp.SendAsync(req);
            string body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
            {
                LastCastError = $"{action} → HTTP {(int)resp.StatusCode}{DescribeUpnpError(body)}";
                return null;
            }
            return body;
        }
        catch (TaskCanceledException)
        {
            LastCastError = $"{action} → no answer within {SoapHttp.Timeout.TotalSeconds:0}s";
            return null;
        }
        catch (Exception ex)
        {
            LastCastError = $"{action} → {ex.Message}";
            return null;
        }
    }

    private static string DescribeUpnpError(string body)
    {
        try
        {
            var doc = XDocument.Parse(body);
            string code = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "errorCode")?.Value ?? "";
            string desc = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "errorDescription")?.Value ?? "";
            if (code.Length == 0 && desc.Length == 0) return "";
            return $" (UPnP error {code}{(desc.Length > 0 ? ": " + desc : "")})";
        }
        catch { return ""; }
    }

    private static List<IPAddress> GetLocalIPv4Addresses()
    {
        var list = new List<IPAddress>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                        list.Add(ua.Address);
                }
            }
        }
        catch { }
        if (list.Count == 0) list.Add(IPAddress.Loopback);
        return list;
    }

    private static string GetBestLocalIpForTarget(string targetHostIp)
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0);
            socket.Connect(targetHostIp, 80);
            if (socket.LocalEndPoint is IPEndPoint ep)
                return ep.Address.ToString();
        }
        catch { }
        return GetLocalIPv4Addresses().FirstOrDefault()?.ToString() ?? "127.0.0.1";
    }

    public void Dispose()
    {
        try { serverCts?.Cancel(); } catch { }
        try { mediaServer?.Stop(); } catch { }
    }
}
