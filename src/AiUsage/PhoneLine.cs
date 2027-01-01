using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AiUsage;

/// <summary>A phone that has scanned the code, and where its door on the Wi-Fi was last.</summary>
public sealed class PhoneAt
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Ip { get; set; } = "";
    public int Port { get; set; }
    public DateTimeOffset SeenAt { get; set; }
}

/// <summary>Something the user tapped on the phone.</summary>
/// <param name="IsDirect">It came over the user's own Wi-Fi, and not through ntfy.sh.</param>
public sealed record PhoneAsk(string Id, string Do, DateTimeOffset At, JsonElement All, bool IsDirect)
{
    /// <summary>A page that the phone should open now, as part of the answer. Only ever sent over the Wi-Fi.</summary>
    public string? Open { get; set; }
    public string? Text(string name) => All.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    public double? Number(string name) => All.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    public bool? Flag(string name) => All.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
    public bool Has(string name) => All.TryGetProperty(name, out _);
}

/// <summary>
/// The way back from the phone, and a line to it over the user's own Wi-Fi. What the phone asks for comes through ntfy.sh, or
/// over that line while it is open. The phone opens a door and the PC goes there, and not the other way round, because Windows
/// asks the user about every program that lets others in. Both prove that they know the key before anything is shown.
/// See docs/phone.md. Everything here runs on the window's thread.
/// </summary>
public sealed class PhoneLine : IDisposable
{
    private const int Largest = 1 << 20, MostPhones = 6;
    private static readonly byte[] Hello = Encoding.ASCII.GetBytes("AIU1");
    private static readonly TimeSpan Sign = TimeSpan.FromSeconds(15), Gone = TimeSpan.FromSeconds(45), Again = TimeSpan.FromMinutes(10), Late = TimeSpan.FromHours(12), Forget = TimeSpan.FromDays(60);
    private static readonly HttpClient Stream = new() { Timeout = Timeout.InfiniteTimeSpan };

    private readonly string _key;
    private readonly Hub _hub;
    private readonly Settings _settings;
    private readonly Func<PhoneAsk, Task<string?>> _answer;
    private readonly CancellationTokenSource _end = new();
    private readonly Dictionary<string, Session> _open = new();
    private readonly HashSet<string> _trying = new();
    private List<(uint Net, uint Mask)> _nets = new();
    private DateTimeOffset _netsAt;

    /// <param name="answer">Does what the phone asked for. Returns what went wrong, or null.</param>
    public PhoneLine(string key, Hub hub, Settings settings, Func<PhoneAsk, Task<string?>> answer)
    {
        (_key, _hub, _settings, _answer) = (key, hub, settings, answer);
        _ = Listen();
        _ = Dial();
    }

    /// <summary>The phones on the line now.</summary>
    public IEnumerable<string> Names => _open.Keys.Select(id => _settings.Phones.Find(p => p.Id == id)?.Name).Where(n => n is { Length: > 0 }).Select(n => n!);
    public bool IsOpen => _open.Count > 0;

    public void Dispose()
    {
        _end.Cancel();
        foreach (var s in _open.Values) s.Dispose();
        _open.Clear();
    }

    // ---- what comes through ntfy.sh ----

    private async Task Listen()
    {
        while (!_hub.Ready) if (!await Pause(TimeSpan.FromMilliseconds(300))) return; // or a service it is about would not be known yet
        for (int wait = 2; !_end.IsCancellationRequested; wait = Math.Min(300, wait * 2))
        {
            var from = DateTimeOffset.Now;
            try
            {
                // What was tapped while this PC was off still waits there, for up to 12 hours.
                using var req = new HttpRequestMessage(HttpMethod.Get, Links.At($"{Phone.Relay}{Phone.Topic(_key, "asks-topic")}/json?since={_settings.PhoneSince ?? "12h"}"));
                req.Headers.TryAddWithoutValidation("User-Agent", Setup.UserAgent);
                using var res = await Stream.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, _end.Token);
                res.EnsureSuccessStatusCode();
                using var lines = new StreamReader(await res.Content.ReadAsStreamAsync(_end.Token));
                while (true)
                {
                    using var quiet = CancellationTokenSource.CreateLinkedTokenSource(_end.Token);
                    quiet.CancelAfter(TimeSpan.FromSeconds(150)); // ntfy.sh gives a sign of life more often than that
                    if (await lines.ReadLineAsync(quiet.Token) is not { } line) break;
                    await Take(line);
                }
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException) { }
            if (DateTimeOffset.Now - from > TimeSpan.FromMinutes(1)) wait = 2;
            if (!await Pause(TimeSpan.FromSeconds(wait))) return;
        }
    }

    private async Task Take(string line)
    {
        string json;
        try
        {
            using var doc = JsonDocument.Parse(line);
            if (Links.Text(doc.RootElement, "event") != "message" || Links.Text(doc.RootElement, "message") is not { } message) return;
            if (Links.Text(doc.RootElement, "id") is { } id && Regex.IsMatch(id, "^[A-Za-z0-9]{4,40}$")) _settings.PhoneSince = id;
            json = Phone.Open(message, _key, "asks");
        }
        catch (Exception e) when (e is JsonException or CryptographicException or FormatException or IOException or InvalidDataException or InvalidOperationException) { return; } // anyone could send there, but only the phone has the key
        await Do(json, false);
    }

    private async Task Do(string json, bool isDirect)
    {
        PhoneAsk ask;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var all = doc.RootElement.Clone();
            if (Links.Text(all, "id") is not { } id || !Regex.IsMatch(id, "^[A-Za-z0-9_-]{6,24}$") || Links.Text(all, "do") is not { } what
                || !DateTimeOffset.TryParse(Links.Text(all, "at"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at)) return;
            ask = new PhoneAsk(id, what, at, all, isDirect);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return; }

        var now = DateTimeOffset.Now;
        // Each is done once. ntfy.sh, or someone on the way, could hand it over again.
        if (_settings.PhoneHeard.Contains(ask.Id) || ask.At > now + Again || ask.At < now - (ask.Do == "refresh" ? Again : Late)) return;
        _settings.PhoneHeard.Add(ask.Id);
        if (_settings.PhoneHeard.Count > 200) _settings.PhoneHeard.RemoveRange(0, 100);
        if (ask.Do == "hello") { Meet(ask); _settings.Save(); return; }
        _settings.Save();
        string? wrong;
        // Whatever goes wrong with one thing that was asked for, the phone hears so, and the PC goes on listening.
        try { wrong = await _answer(ask); } catch (Exception) { wrong = "That didn\u2019t work on your PC."; }
        if (_end.IsCancellationRequested) return;
        Phone.Heard.Add((ask.Id, wrong, ask.Open, DateTimeOffset.Now));
        await Push();
        if (!isDirect) await Phone.Send(_hub, _key, true);
    }

    /// <summary>A phone says where its door is.</summary>
    private void Meet(PhoneAsk ask)
    {
        if (ask.Text("phone") is not { Length: >= 6 and <= 24 } id || ask.Number("port") is not (> 1023 and < 65536) || Ip(ask.Text("ip")) is null) return;
        string name = new((ask.Text("name") ?? "").Where(c => !char.IsControl(c)).Take(40).ToArray());
        _settings.Phones.RemoveAll(p => p.Id == id || DateTimeOffset.Now - p.SeenAt > Forget);
        _settings.Phones.Add(new PhoneAt { Id = id, Name = name, Ip = ask.Text("ip")!, Port = (int)ask.Number("port")!.Value, SeenAt = DateTimeOffset.Now });
        if (_settings.Phones.Count > MostPhones) _settings.Phones.RemoveAt(0);
        Knock(_settings.Phones[^1]);
    }

    // ---- the line over the Wi-Fi ----

    /// <summary>Knocks at the door of each phone every three seconds. The door is there only while the phone is in use.</summary>
    private async Task Dial()
    {
        while (!_hub.Ready) if (!await Pause(TimeSpan.FromMilliseconds(300))) return;
        do
        {
            foreach (var p in _settings.Phones.ToList())
                Knock(p);
        } while (await Pause(TimeSpan.FromSeconds(3)));
    }

    private void Knock(PhoneAt p) { if (!_open.ContainsKey(p.Id) && !_trying.Contains(p.Id) && IsNear(p.Ip)) _ = Visit(p); }

    private async Task Visit(PhoneAt p)
    {
        _trying.Add(p.Id);
        Session? s = null;
        try
        {
            using var tcp = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(_end.Token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(2.5));
                await tcp.ConnectAsync(IPAddress.Parse(p.Ip), p.Port, limit.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(5));
                s = await Session.Open(tcp.GetStream(), _key, limit.Token);
                // The first sealed words have to come from the phone, or this is someone else's door.
                using var hi = JsonDocument.Parse(await s.Read(limit.Token));
                if (Links.Text(hi.RootElement, "phone") != p.Id) return;
            }
            _open[p.Id] = s;
            Phone.IsDirect = true;
            p.SeenAt = DateTimeOffset.Now;
            s.Last = null;
            await Push();
            var signs = Signs(s);
            while (true)
            {
                using var quiet = CancellationTokenSource.CreateLinkedTokenSource(_end.Token, s.Ended);
                quiet.CancelAfter(Gone);
                string said = await s.Read(quiet.Token);
                if (!said.StartsWith("{\"ping\"", StringComparison.Ordinal)) await Do(said, true);
            }
        }
        catch (Exception e) when (e is SocketException or IOException or OperationCanceledException or CryptographicException or JsonException or InvalidDataException or ObjectDisposedException or InvalidOperationException) { }
        finally
        {
            _trying.Remove(p.Id);
            if (s is not null)
            {
                if (_open.TryGetValue(p.Id, out var mine) && mine == s) _open.Remove(p.Id);
                s.Dispose();
            }
            Phone.IsDirect = IsOpen;
        }
    }

    private static async Task Signs(Session s)
    {
        try { while (true) { await Task.Delay(Sign, s.Ended); await s.Write("{\"ping\":1}"); } }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    /// <summary>Hands every phone on the line what changed. Cheap when nothing did.</summary>
    public async Task Push()
    {
        if (!IsOpen || !_hub.Ready) return;
        var now = DateTimeOffset.Now;
        string figures = Phone.Json(_hub, now, false, 0, true);
        foreach (var s in _open.Values.ToList())
        {
            if (s.Last == figures && now - s.LastAt < Again) continue;
            (s.Last, s.LastAt) = (figures, now);
            try { await s.Write(Phone.Json(_hub, now, true, 0, true)); }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { s.Dispose(); }
        }
    }

    /// <summary>Tells the phones on the line that the user turned this off.</summary>
    public async Task Tell(string json)
    {
        foreach (var s in _open.Values.ToList())
            try { await s.Write(json); } catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
    }

    private async Task<bool> Pause(TimeSpan t)
    {
        try { await Task.Delay(t, _end.Token); return true; } catch (OperationCanceledException) { return false; }
    }

    // ---- only in the same network ----

    private static uint? Ip(string? s) => IPAddress.TryParse(s, out var a) && a.AddressFamily == AddressFamily.InterNetwork && a.ToString() == s ? BinaryPrimitives.ReadUInt32BigEndian(a.GetAddressBytes()) : null;

    private bool IsNear(string ip)
    {
        if (Ip(ip) is not { } a) return false;
        if (DateTimeOffset.Now - _netsAt > TimeSpan.FromSeconds(30))
        {
            _netsAt = DateTimeOffset.Now;
            try
            {
                _nets = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && (n.NetworkInterfaceType != NetworkInterfaceType.Loopback || Links.IsTest))
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses).Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && u.PrefixLength >= 8 && u.PrefixLength < 31)
                    .Select(u => (Mask: uint.MaxValue << (32 - u.PrefixLength), At: BinaryPrimitives.ReadUInt32BigEndian(u.Address.GetAddressBytes()))).Select(x => (x.At & x.Mask, x.Mask)).ToList();
            }
            catch (NetworkInformationException) { _nets = new(); }
        }
        return _nets.Any(n => (a & n.Mask) == n.Net);
    }

    /// <summary>
    /// One connection. Each side sends 16 random bytes, and both make two keys from them and the key in the code: one for each
    /// direction. Every message is its length, then AES-256-GCM of the squeezed text, numbered so that none can be repeated or left out.
    /// </summary>
    private sealed class Session : IDisposable
    {
        private readonly NetworkStream _wire;
        private readonly AesGcm _out, _in;
        private readonly SemaphoreSlim _turn = new(1);
        private readonly CancellationTokenSource _ended = new();
        private long _sent, _read;

        public string? Last;
        public DateTimeOffset LastAt;
        public CancellationToken Ended => _ended.Token;

        private Session(NetworkStream wire, byte[] mine, byte[] its) => (_wire, _out, _in) = (wire, new AesGcm(mine, 16), new AesGcm(its, 16));

        public static async Task<Session> Open(NetworkStream wire, string key, CancellationToken end)
        {
            byte[] mine = Hello.Concat(RandomNumberGenerator.GetBytes(16)).ToArray(), its = new byte[20];
            await wire.WriteAsync(mine, end);
            await wire.ReadExactlyAsync(its, end);
            if (!its.AsSpan(0, 4).SequenceEqual(Hello)) throw new InvalidDataException("not a phone");
            byte[] both = its[4..].Concat(mine[4..]).ToArray();
            return new Session(wire, Phone.Derive(_keyOf(key, "pc to phone ", both), 32), Phone.Derive(_keyOf(key, "phone to pc ", both), 32));
            static (string, byte[]) _keyOf(string key, string use, byte[] both) => (key, Encoding.ASCII.GetBytes(use).Concat(both).ToArray());
        }

        private static byte[] Number(ref long n)
        {
            byte[] nonce = new byte[12];
            BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4), n++);
            return nonce;
        }

        public async Task Write(string json)
        {
            byte[] text = Phone.Squeeze(json), all = new byte[4 + text.Length + 16];
            await _turn.WaitAsync(Ended);
            try
            {
                BinaryPrimitives.WriteInt32BigEndian(all, text.Length + 16);
                _out.Encrypt(Number(ref _sent), text, all.AsSpan(4, text.Length), all.AsSpan(4 + text.Length));
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ended);
                limit.CancelAfter(TimeSpan.FromSeconds(10));
                await _wire.WriteAsync(all, limit.Token);
            }
            finally { _turn.Release(); }
        }

        public async Task<string> Read(CancellationToken end)
        {
            byte[] head = new byte[4];
            await _wire.ReadExactlyAsync(head, end);
            int length = BinaryPrimitives.ReadInt32BigEndian(head);
            if (length is < 17 or > Largest) throw new InvalidDataException("length");
            byte[] sealedText = new byte[length], text = new byte[length - 16];
            await _wire.ReadExactlyAsync(sealedText, end);
            _in.Decrypt(Number(ref _read), sealedText.AsSpan(0, text.Length), sealedText.AsSpan(text.Length), text);
            return Phone.Unsqueeze(text);
        }

        public void Dispose()
        {
            if (_ended.IsCancellationRequested) return;
            _ended.Cancel();
            _wire.Dispose();
        }
    }
}
