using MonitorFusion.Core;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using MonitorFusion.Core.Models;
using MonitorFusion.Core.Services;

namespace MonitorFusion.App.Services;

/// <summary>
/// Remote control from a phone's browser: a small HTTP server on the home network that serves
/// one page and a JSON API. Only private (home-network) addresses are answered, every request
/// but the page and the sign-in needs the sign-in cookie, and wrong PINs are rate-limited.
/// Plain HTTP on purpose: it never leaves the local network and needs no certificate.
/// </summary>
internal sealed class RemoteControlService : IDisposable
{
    private readonly SettingsService _settingsService;
    private readonly Dispatcher _ui = System.Windows.Application.Current.Dispatcher;
    private TcpListener? _listener;
    private CancellationTokenSource? _stop;
    private string _token = string.Empty;
    private readonly Dictionary<IPAddress, (int Failures, DateTime BlockedUntil)> _failures = new();
    private readonly object _gate = new();

    /// <summary>Devices that used the remote recently (address → last request), newest first on the settings page.</summary>
    public Dictionary<string, DateTime> RecentDevices { get; } = new();

    /// <summary>Why the server could not start (port in use, …); empty while running or off.</summary>
    public string LastError { get; private set; } = string.Empty;

    public bool IsRunning => _listener != null;

    public RemoteControlService(SettingsService settingsService) => _settingsService = settingsService;

    /// <summary>Starts, restarts or stops the server to match the settings (creating a PIN the first time).</summary>
    public void Configure()
    {
        Stop();
        var all = _settingsService.Load();
        var settings = all.Remote;
        if (string.IsNullOrEmpty(settings.Pin) || string.IsNullOrEmpty(settings.TokenKey))
        {
            if (string.IsNullOrEmpty(settings.Pin)) settings.Pin = NewPin();
            settings.TokenKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            _settingsService.Save(all);
        }
        _token = TokenFor(settings);
        if (!settings.Enabled) return;

        try
        {
            _listener = new TcpListener(settings.LocalOnly ? IPAddress.Loopback : IPAddress.Any, settings.Port);
            _listener.Start();
            _stop = new CancellationTokenSource();
            _ = AcceptLoop(_listener, _stop.Token);
            LastError = string.Empty;
        }
        catch (Exception ex)
        {
            _listener = null;
            LastError = ex is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }
                ? Loc.F("Port {0} is already used by another program. Choose another port.", settings.Port)
                : ex.Message;
        }
    }

    /// <summary>Makes a new PIN; phones that signed in with the old one have to sign in again.</summary>
    public void NewPinAndSignOutAll()
    {
        var all = _settingsService.Load();
        all.Remote.Pin = NewPin();
        all.Remote.TokenKey = string.Empty;
        _settingsService.Save(all);
        Configure();
    }

    public void Stop()
    {
        _stop?.Cancel();
        try { _listener?.Stop(); } catch { }
        _listener = null;
    }

    public void Dispose() => Stop();

    /// <summary>The addresses a phone on the same network can open.</summary>
    public static List<string> Addresses(int port)
    {
        var result = new List<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var a in nic.GetIPProperties().UnicastAddresses)
                if (a.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a.Address))
                    result.Add($"http://{a.Address}:{port}");
        }
        return result.Distinct().ToList();
    }

    private static string NewPin() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    private static string TokenFor(RemoteSettings s)
    {
        using var hmac = new HMACSHA256(Convert.FromBase64String(s.TokenKey));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes("monitorfusion-remote:" + s.Pin)));
    }

    /// <summary>Home-network addresses only: loopback, 10/8, 172.16/12, 192.168/16, link-local, IPv6 ULA/link-local.</summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return address.IsIPv6LinkLocal || (address.GetAddressBytes()[0] & 0xFE) == 0xFC;
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    // ── HTTP ────────────────────────────────────────────────────────────────

    private async Task AcceptLoop(TcpListener listener, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(stop); }
            catch { break; }
            _ = Task.Run(() => Handle(client), stop);
        }
    }

    private async Task Handle(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = client.SendTimeout = 5000;
                var remote = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
                var stream = client.GetStream();
                if (!IsPrivate(remote)) return;   // never answer outside the home network

                var request = await ReadRequest(stream);
                if (request == null) return;
                var (status, type, body, cookie) = await Route(request, remote);
                await Write(stream, status, type, body, cookie);
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[Remote] {ex.Message}"); }
        }
    }

    private sealed record Request(string Method, string Path, Dictionary<string, string> Headers, string Body);

    private static async Task<Request?> ReadRequest(NetworkStream stream)
    {
        var buffer = new byte[16 * 1024];
        int read = 0, headerEnd = -1;
        while (headerEnd < 0)
        {
            if (read == buffer.Length) return null;
            int n = await stream.ReadAsync(buffer.AsMemory(read));
            if (n == 0) return null;
            read += n;
            headerEnd = IndexOf(buffer, read, "\r\n\r\n"u8);
        }

        var head = Encoding.ASCII.GetString(buffer, 0, headerEnd).Split("\r\n");
        var first = head[0].Split(' ');
        if (first.Length < 2) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in head.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        int length = headers.TryGetValue("Content-Length", out var cl) && int.TryParse(cl, out int l) ? Math.Clamp(l, 0, 8192) : 0;
        int bodyStart = headerEnd + 4;
        while (read - bodyStart < length)
        {
            if (read == buffer.Length) return null;
            int n = await stream.ReadAsync(buffer.AsMemory(read));
            if (n == 0) break;
            read += n;
        }
        string body = Encoding.UTF8.GetString(buffer, bodyStart, Math.Max(0, Math.Min(length, read - bodyStart)));
        return new Request(first[0].ToUpperInvariant(), first[1].Split('?')[0], headers, body);
    }

    private static int IndexOf(byte[] data, int count, ReadOnlySpan<byte> pattern)
        => data.AsSpan(0, count).IndexOf(pattern);

    private static async Task Write(NetworkStream stream, int status, string type, string body, string? cookie)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {status} {(status == 200 ? "OK" : status == 401 ? "Unauthorized" : status == 429 ? "Too Many Requests" : "Not Found")}\r\n");
        sb.Append($"Content-Type: {type}\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nReferrer-Policy: no-referrer\r\n");
        if (cookie != null) sb.Append($"Set-Cookie: {cookie}\r\n");
        sb.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()));
        await stream.WriteAsync(bytes);
    }

    private async Task<(int, string, string, string?)> Route(Request r, IPAddress remote)
    {
        const string json = "application/json; charset=utf-8";
        if (r.Method == "GET" && r.Path == "/")
            return (200, "text/html; charset=utf-8", Page(), null);

        if (r.Method == "POST" && r.Path == "/api/login")
        {
            lock (_gate)
                if (_failures.TryGetValue(remote, out var f) && f.BlockedUntil > DateTime.UtcNow)
                    return (429, json, "{\"ok\":false,\"message\":\"Too many wrong PINs. Wait a minute.\"}", null);

            string pin = ReadField(r.Body, "pin");
            var settings = _settingsService.Load().Remote;
            if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(pin), Encoding.UTF8.GetBytes(settings.Pin)))
            {
                lock (_gate) _failures.Remove(remote);
                return (200, json, "{\"ok\":true}", $"mf_token={_token}; Path=/; Max-Age=31536000; HttpOnly; SameSite=Strict");
            }
            lock (_gate)
            {
                var f = _failures.GetValueOrDefault(remote);
                f.Failures++;
                if (f.Failures >= 5) { f.BlockedUntil = DateTime.UtcNow.AddMinutes(1); f.Failures = 0; }
                _failures[remote] = f;
            }
            return (401, json, "{\"ok\":false,\"message\":\"Wrong PIN.\"}", null);
        }

        if (!Authorized(r)) return (401, json, "{\"ok\":false,\"message\":\"Sign in first.\"}", null);
        lock (_gate) RecentDevices[$"{remote} · {Shorten(r.Headers.GetValueOrDefault("User-Agent", ""))}"] = DateTime.Now;

        if (r.Method == "GET" && r.Path == "/api/state")
            return (200, json, await _ui.InvokeAsync(StateJson), null);

        if (r.Method == "POST" && r.Path == "/api/action")
        {
            string action = ReadField(r.Body, "action"), id = ReadField(r.Body, "id");
            string message = await _ui.InvokeAsync(() => RunAction(action, id));
            return (200, json, JsonSerializer.Serialize(new { ok = true, message }), null);
        }
        return (404, json, "{\"ok\":false}", null);
    }

    private bool Authorized(Request r)
    {
        if (!r.Headers.TryGetValue("Cookie", out var cookies)) return false;
        foreach (var part in cookies.Split(';'))
        {
            var kv = part.Trim().Split('=', 2);
            if (kv.Length == 2 && kv[0] == "mf_token")
                return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(kv[1]), Encoding.UTF8.GetBytes(_token));
        }
        return false;
    }

    /// <summary>Reads a field from a JSON body ({"pin":"…"}); anything malformed reads as empty.</summary>
    private static string ReadField(string body, string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            return doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        }
        catch { return string.Empty; }
    }

    private static string Shorten(string ua)
        => ua.Contains("iPhone") ? "iPhone" : ua.Contains("iPad") ? "iPad" : ua.Contains("Android") ? "Android" : ua.Length > 30 ? ua[..30] : ua;

    private static string? _page;
    private static string Page()
    {
        if (_page != null) return _page;
        var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/remote.html"));
        using var reader = new StreamReader(info!.Stream, Encoding.UTF8);
        return _page = reader.ReadToEnd();
    }

    // ── What the phone can see and do (UI thread) ───────────────────────────

    private static string StateJson()
    {
        var s = App.SettingsService.Load();
        return JsonSerializer.Serialize(new
        {
            pc = Environment.MachineName,
            profiles = s.MonitorProfiles.Select(p => p.Name),
            outputs = AudioDeviceService.GetOutputs().Select(o => new { id = o.Id, name = o.Name, current = o.IsDefault }),
            layouts = s.WindowProfiles.Select(p => p.Name),
            icons = s.DesktopIcons.Saved.Select(l => l.Name),
            triggers = s.Triggers.Rules.Where(r => r.Enabled).Select(r => new { id = r.Id, name = r.Name }),
            focus = s.Fading.Enabled,
        });
    }

    private static string RunAction(string action, string id)
    {
        var s = App.SettingsService.Load();
        switch (action)
        {
            case "profile":
                var (ok, msg) = App.MonitorProfileService.ApplyProfile(id);
                return ok ? $"Display profile “{id}” applied" : msg;
            case "sound":
                var output = AudioDeviceService.GetOutputs().FirstOrDefault(o => o.Id == id);
                return output != null && AudioDeviceService.SetDefaultOutput(output.Id) ? $"Sound: {output.Name}" : "That sound output is not available.";
            case "layout":
                var profile = s.WindowProfiles.FirstOrDefault(p => p.Name == id);
                if (profile == null) return "Layout not found.";
                _ = App.WindowService.RestorePositionsAsync(profile);
                return $"Window layout “{id}” restored";
            case "icons":
                var icons = s.DesktopIcons.Saved.FirstOrDefault(l => l.Name == id);
                if (icons == null) return "Arrangement not found.";
                var r = DesktopIconService.Restore(icons);
                return r.AutoArrange ? "Auto arrange is on, so icons cannot be placed." : $"Icons restored ({r.Moved} moved)";
            case "trigger":
                var rule = s.Triggers.Rules.FirstOrDefault(x => x.Id == id);
                if (rule == null) return "Trigger not found.";
                _ = App.TriggerService.RunNowAsync(rule);
                return $"“{rule.Name}” ran";
            case "focus":
                s.Fading.Enabled = !s.Fading.Enabled;
                App.SettingsService.Save(s);
                App.FadingService.ReloadSettings();
                return s.Fading.Enabled ? "Focus mode on" : "Focus mode off";
            case "monitorsOff":
                PostMessage(HWND_BROADCAST, WM_SYSCOMMAND, SC_MONITORPOWER, 2);
                return "Monitors off (move the mouse to wake them)";
            case "lock":
                LockWorkStation();
                return "PC locked";
            default:
                return "Unknown action.";
        }
    }

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    private static bool PostMessage(IntPtr hwnd, uint msg, int w, int l) => PostMessage(hwnd, msg, new IntPtr(w), new IntPtr(l));
    [DllImport("user32.dll")] private static extern bool LockWorkStation();
    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);
    private const uint WM_SYSCOMMAND = 0x0112;
    private const int SC_MONITORPOWER = 0xF170;
}
